using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace ColonyLink
{
    // The same facts a player sees in the Gear and Assign tabs and on the alerts list. Read only.
    public static class GearCommands
    {
        [Command("gear", "worn clothes and weapon with condition, plus assigned policies {id?: one of your people or prisoners, default everyone}", "Read")]
        public static object Gear(IDictionary<string, object> args)
        {
            return SocialCommands.People(args).Select(p => (object)new Dictionary<string, object> { ["id"] = p.ThingID, ["name"] = p.LabelShort, ["worn"] = p.apparel == null ? new List<object>() : p.apparel.WornApparel.Select(a => Item(a, a.WornByCorpse)).ToList(), ["weapon"] = p.equipment?.Primary == null ? null : Item(p.equipment.Primary, false), ["apparelPolicy"] = p.outfits?.CurrentApparelPolicy?.label, ["foodPolicy"] = p.foodRestriction?.CurrentFoodPolicy?.label, ["drugPolicy"] = p.drugs?.CurrentPolicy?.label, ["medical"] = p.playerSettings?.medCare.ToString() }).ToList();
        }

        [Command("alert-info", "the alerts on the right of the screen with their full text and who or what they point at", "Read")]
        public static object AlertInfo(IDictionary<string, object> args)
        {
            AlertsReadout readout = (Find.UIRoot as UIRoot_Play)?.alerts ?? throw new InvalidOperationException("no game is being played");
            FieldInfo field = typeof(AlertsReadout).GetField("activeAlerts", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public) ?? throw new InvalidOperationException("this game version keeps its alerts somewhere else");
            return ((IEnumerable)field.GetValue(readout)).Cast<Alert>().ToList().Select(a =>
            {
                List<GlobalTargetInfo> at = a.GetReport().AllCulprits?.Where(t => t.IsValid).Take(30).ToList() ?? new List<GlobalTargetInfo>();
                return (object)new Dictionary<string, object>
                {
                    ["label"] = a.GetLabel(),
                    ["priority"] = a.Priority.ToString(),
                    ["text"] = a.GetExplanation().ToString(),
                    ["about"] = at.Select(t => (object)(t.HasThing ? t.Thing.LabelShort + " (" + t.Thing.ThingID + ")" : t.Label)).ToList()
                };
            }).ToList();
        }

        static object Item(Thing t, bool tainted)
        {
            var row = new Dictionary<string, object>
            {
                ["id"] = t.ThingID,
                ["label"] = t.LabelCap.ToString()
            };
            if (t.def.useHitPoints)
                row["condition"] = (int)Math.Round(100f * t.HitPoints / t.MaxHitPoints);
            if (tainted)
                row["tainted"] = true;
            return row;
        }
    }
}
