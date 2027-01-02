using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace ColonyLink
{
    // What the chat helper passes along with each question, so the assistant does not have to ask for it first.
    public static class Snapshot
    {
        // Local UI metadata only. Never serialized into a multiplayer command.
        static readonly string Boot = Guid.NewGuid().ToString("N");
        static long revision;
        public static string Scope
        {
            get
            {
                string colony = Memory.Colony;
                return Boot + ":" + (colony ?? "menu") + ":" + Memory.Session + ":" +
                    (colony == null ? -1 : Find.CurrentMap?.uniqueID ?? -1);
            }
        }

        internal static void Stamp(Dictionary<string, object> r)
        {
            r["scope"] = Scope;
            r["revision"] = ++revision;
            r["mapId"] = Memory.Colony == null ? -1 : Find.CurrentMap?.uniqueID ?? -1;
            r["tick"] = Memory.Colony == null ? -1 : Find.TickManager.TicksGame;
            r["version"] = LinkMod.Version;
            r["multiplayer"] = Coop.On;
            r["nearBaseHarvest"] = true;
            r["readOnly"] = LinkMod.Settings.readOnly;
        }

        const int BestSkills = 5, LeastSkill = 4;

        /// <summary>The moment and what the assistant may do right now. The mod still checks every order by itself.</summary>
        public static string Now()
        {
            Map m = Current.ProgramState == ProgramState.Playing ? Find.CurrentMap : null;
            if (m == null)
                return "no map is open (main menu, world map or loading)";
            int enemies = m.mapPawns.AllPawnsSpawned.Count(p => !Kit.Mine(p) && !p.Downed && p.HostileTo(Faction.OfPlayer) && Kit.Seen(p));
            return GenDate.DateFullStringAt(GenTicks.TicksAbs, Find.WorldGrid.LongLatOf(m.Tile)) + ", " + GenLocalDate.HourOfDay(m) + "h, " + GenLocalDate.Season(m).Label() + ", " + m.weatherManager.curWeather.label + ", " + Math.Round(m.mapTemperature.OutdoorTemp) + " C, " + (Find.TickManager.Paused ? "paused" : "running")
                + "; map " + (m.Parent?.Label ?? "?") + " " + m.Size.x + "x" + m.Size.z + (enemies > 0 ? "; " + enemies + " enemies in sight" : "; no enemies in sight")
                + "\nYou may: " + Allowed(m);
        }

        static string Allowed(Map m)
        {
            if (LinkMod.Settings.readOnly)
                return "only look; the player has look only on in the mod settings";
            string s = "look and give orders";
            if (Coop.On)
                s = Coop.Limits(m);
            if (TestTools.On && !Find.GameInfo.permadeathMode)
                s += "; testing tools are on";
            if (Find.GameInfo.permadeathMode)
                s += "; commitment mode, so nothing can be taken back by loading";
            return s;
        }

        /// <summary>One line for each of the player's people; it changes seldom, so the helper sends it once and then only the changed lines.</summary>
        public static string People()
        {
            Map m = Current.ProgramState == ProgramState.Playing ? Find.CurrentMap : null;
            return m == null ? null : string.Join("\n", m.mapPawns.FreeColonistsSpawned.Concat(m.mapPawns.SlavesOfColonySpawned).Distinct().OrderBy(p => p.thingIDNumber).Select(Person));
        }

        static string Person(Pawn p)
        {
            string line = p.ThingID + " " + p.LabelShort + (p.IsSlaveOfColony ? " (slave)" : p.DevelopmentalStage.Adult() ? "" : " (child)");
            if (p.skills == null)
                return line;
            var best = p.skills.skills.Where(s => !s.TotallyDisabled && (s.Level >= LeastSkill || s.passion != Passion.None)).OrderByDescending(s => s.Level).Take(BestSkills).Select(s => s.def.label + " " + s.Level + (s.passion == Passion.Major ? "++" : s.passion == Passion.Minor ? "+" : ""));
            var never = p.skills.skills.Where(s => s.TotallyDisabled).Select(s => s.def.label).ToList();
            return line + ": " + string.Join(", ", best) + (never.Count > 0 ? "; never " + string.Join(", ", never) : "");
        }
    }
}
