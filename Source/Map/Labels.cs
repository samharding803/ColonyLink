using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace ColonyLink
{
    // Draws the name of every renamed plan on the map. Nothing is stored in the save.
    [StaticConstructorOnStartup]
    public static class Labels
    {
        sealed class Spot
        {
            public string Text;
            public Color Color;
            public IntVec3 Cell;
        }

        static readonly List<Spot> spots = new List<Spot>();
        static readonly Dictionary<Plan, (int count, IntVec3 first, IntVec3 last, IntVec3 middle)> middles = new Dictionary<Plan, (int, IntVec3, IntVec3, IntVec3)>();
        static Map spotsMap;
        static int nextRefresh;
        static bool broken;
        static Labels()
        {
            try
            {
                Type harmony = Find("HarmonyLib.Harmony"), wrapper = Find("HarmonyLib.HarmonyMethod");
                if (harmony == null || wrapper == null)
                {
                    Log.Message("[Colony Link] Harmony not found; plan names will not show on the map.");
                    return;
                }

                MethodInfo target = typeof(MapInterface).GetMethod(nameof(MapInterface.MapInterfaceOnGUI_BeforeMainTabs));
                object postfix = Activator.CreateInstance(wrapper, typeof(Labels).GetMethod(nameof(Draw)));
                MethodInfo patch = harmony.GetMethods().First(m => m.Name == "Patch" && m.GetParameters().Length > 2 && m.GetParameters()[2].Name == "postfix");
                var values = new object[patch.GetParameters().Length];
                values[0] = target;
                values[2] = postfix;
                patch.Invoke(Activator.CreateInstance(harmony, "sam.colonylink.labels"), values);
            }
            catch (Exception e)
            {
                Log.Warning("[Colony Link] Plan names will not show on the map: " + e);
            }
        }

        static Type Find(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name, false)).FirstOrDefault(t => t != null);
        public static void Forget() => nextRefresh = 0;
        public static void Leave()
        {
            spots.Clear();
            middles.Clear();
            spotsMap = null;
            nextRefresh = 0;
        }

        public static void Draw()
        {
            if (broken || Event.current.type != EventType.Repaint)
                return;
            try
            {
                Map map = Verse.Find.CurrentMap;
                if (map == null || WorldRendererUtility.WorldSelected || Verse.Find.UIRoot.screenshotMode.FiltersCurrentEvent)
                    return;
                if (map != spotsMap || Time.frameCount >= nextRefresh)
                    Refresh(map);
                CellRect view = Verse.Find.CameraDriver.CurrentViewRect;
                foreach (Spot s in spots)
                    if (view.Contains(s.Cell))
                        GenMapUI.DrawThingLabel(GenMapUI.LabelDrawPosFor(s.Cell), s.Text, s.Color);
            }
            catch (Exception e)
            {
                broken = true;
                Log.Warning("[Colony Link] Turned plan names off after an error: " + e);
            }
        }

        static void Refresh(Map map)
        {
            if (spotsMap != map)
                middles.Clear();
            spotsMap = map;
            nextRefresh = Time.frameCount + 60;
            spots.Clear();
            string unnamed = "NewPlan".Translate().ToString();
            foreach (Plan p in map.planManager.AllPlans)
            {
                if (p.Hidden || p.CellCount == 0 || string.IsNullOrEmpty(p.RenamableLabel) || p.RenamableLabel.StartsWith(unnamed + " "))
                    continue;
                List<IntVec3> cells = p.Cells;
                // The middle is only worked out again when the plan's cells changed.
                int n = cells.Count;
                IntVec3 first = cells[0], last = cells[n - 1];
                if (!middles.TryGetValue(p, out var m) || m.count != n || m.first != first || m.last != last)
                {
                    long x = 0, z = 0;
                    foreach (IntVec3 c in cells)
                    {
                        x += c.x;
                        z += c.z;
                    }

                    middles[p] = m = (n, first, last, new IntVec3((int)(x / n), 0, (int)(z / n)));
                }

                Color tint = p.Color != null ? Color.Lerp(p.Color.color, Color.white, 0.5f) : Color.white;
                tint.a = 1f;
                spots.Add(new Spot { Text = p.RenamableLabel, Color = tint, Cell = m.middle });
            }
        }
    }
}
