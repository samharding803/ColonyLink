using System;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;

namespace ColonyLink
{
    // Harmony is reached by name, so the mod still loads if Harmony is missing.
    public static class Hooks
    {
        static bool done;
        static object harmony;
        static Type wrapper;
        static MethodInfo patch;
        public static void Install()
        {
            if (done)
                return;
            Type h = Find("HarmonyLib.Harmony");
            wrapper = Find("HarmonyLib.HarmonyMethod");
            if (h == null || wrapper == null)
                throw new InvalidOperationException("the Harmony mod is needed");
            harmony = Activator.CreateInstance(h, "sam.colonylink");
            patch = h.GetMethods().First(m => m.Name == "Patch" && m.GetParameters().Length > 2 && m.GetParameters()[2].Name == "postfix");
            After(typeof(Root_Play).GetMethod("Update"), typeof(Link).GetMethod("Pump", Type.EmptyTypes));
            After(typeof(Root_Entry).GetMethod("Update"), typeof(Link).GetMethod("Pump", Type.EmptyTypes));
            done = true;
            After(typeof(TickManager).GetMethod("DoSingleTick"), typeof(Clock).GetMethod("AfterTick"));
            try
            {
                After(typeof(Pawn).GetMethod("Kill"), typeof(Events).GetMethod("OnKill"));
                After(typeof(UIRoot_Play).GetMethod("UIRootOnGUI"), typeof(Activity).GetMethod("Draw"));
            }
            catch (Exception e)
            {
                Note.Warn("[Colony Link] Deaths or the activity sign are off: " + e);
            }

            try
            {
                After(typeof(UIRoot_Entry).GetMethod("UIRootOnGUI"), typeof(ChatWindow).GetMethod("MenuButton"));
                After(typeof(UIRoot_Play).GetMethod("UIRootOnGUI"), typeof(ChatWindow).GetMethod("MenuButton"));
            }
            catch (Exception e)
            {
                Note.Warn("[Colony Link] No chat button at the main menu or over other windows: " + e);
            }
        }

        public static void After(MethodBase target, MethodInfo postfix) => Patch(target, postfix, 2);
        public static void Before(MethodBase target, MethodInfo prefix) => Patch(target, prefix, 1);
        static void Patch(MethodBase target, MethodInfo own, int slot)
        {
            if (target == null || own == null)
                throw new MissingMethodException("a game method was not found");
            var v = new object[patch.GetParameters().Length];
            v[0] = target;
            v[slot] = Activator.CreateInstance(wrapper, own);
            patch.Invoke(harmony, v);
        }

        static Type Find(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name, false)).FirstOrDefault(t => t != null);
    }
}
