using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    // The same facts a player sees in a person's Social tab and Needs tab. Read only.
    public static class SocialCommands
    {
        [Command("social", "relationships from the Social tab {id?: one of your people or prisoners, default everyone}: couples, family, opinions both ways, bed owned", "Read")]
        public static object Social(IDictionary<string, object> args)
        {
            List<Pawn> people = People(args);
            var couples = new List<object>();
            var done = new HashSet<string>();
            foreach (Pawn p in people.Where(p => p.relations != null))
                foreach (Pawn other in LovePartnerRelationUtility.ExistingLovePartners(p, false).Select(r => r.otherPawn).Where(o => o != null).ToList())
                {
                    string key = string.CompareOrdinal(p.ThingID, other.ThingID) < 0 ? p.ThingID + other.ThingID : other.ThingID + p.ThingID;
                    if (!done.Add(key))
                        continue;
                    couples.Add(new Dictionary<string, object> { ["pawns"] = new List<object> { p.LabelShort, other.LabelShort }, ["relation"] = Relations(p, other), ["here"] = other.Spawned && other.Map == p.Map, ["shareBed"] = p.ownership?.OwnedBed != null && p.ownership.OwnedBed == other.ownership?.OwnedBed });
                }

            return new Dictionary<string, object>
            {
                ["couples"] = couples,
                ["people"] = people.Select(p => (object)new Dictionary<string, object> { ["id"] = p.ThingID, ["name"] = p.LabelShort, ["status"] = Status(p), ["bed"] = p.ownership?.OwnedBed?.ThingID, ["knows"] = p.relations == null ? new List<object>() : SocialCardUtility.PawnsForSocialInfo(p).Where(o => o != null && o != p && o.relations != null).ToList().Select(o => (object)Entry(p, o)).ToList() }).ToList()
            };
        }

        [Command("mood", "what is raising and lowering mood, from the Needs tab {id?: one of your people or prisoners, default everyone}", "Read")]
        public static object Mood(IDictionary<string, object> args)
        {
            return People(args).Where(p => p.needs?.mood != null).Select(p =>
            {
                ThoughtHandler thoughts = p.needs.mood.thoughts;
                var groups = new List<Thought>();
                PawnNeedsUIUtility.GetThoughtGroupsInDisplayOrder(p.needs.mood, groups);
                return (object)new Dictionary<string, object>
                {
                    ["id"] = p.ThingID,
                    ["name"] = p.LabelShort,
                    ["mood%"] = Kit.Pct(p.needs.mood.CurLevel),
                    ["heading%"] = Kit.Pct(p.needs.mood.CurInstantLevel),
                    ["breaksUnder%"] = p.mindState?.mentalBreaker == null ? (object)null : Kit.Pct(p.mindState.mentalBreaker.BreakThresholdMinor),
                    ["reasons"] = groups.Select(g =>
                    {
                        var same = new List<Thought>();
                        thoughts.GetMoodThoughts(g, same);
                        Thought lead = same.Count == 0 ? g : PawnNeedsUIUtility.GetLeadingThoughtInGroup(same);
                        return (object)new Dictionary<string, object>
                        {
                            ["label"] = lead.LabelCap,
                            ["mood"] = (float)Math.Round(thoughts.MoodOffsetOfGroup(g), 1),
                            ["count"] = Math.Max(1, same.Count)
                        };
                    }).ToList()
                };
            }).ToList();
        }

        static Dictionary<string, object> Entry(Pawn me, Pawn other)
        {
            var row = new Dictionary<string, object>
            {
                ["id"] = other.ThingID,
                ["name"] = other.LabelShort,
                ["relation"] = Relations(me, other)
            };
            if (other.Dead)
            {
                row["dead"] = true;
                return row;
            }

            row["opinion"] = me.relations.OpinionOf(other);
            row["theirOpinion"] = other.relations.OpinionOf(me);
            if (!other.Spawned || other.Map != me.Map)
                row["away"] = true;
            return row;
        }

        static List<object> Relations(Pawn me, Pawn other) => me.GetRelations(other).OrderByDescending(r => r.importance).Select(r => (object)r.GetGenderSpecificLabel(other)).ToList();
        static string Status(Pawn p) => p.IsPrisonerOfColony ? "prisoner" : p.IsSlaveOfColony ? "slave" : "colonist";
        internal static List<Pawn> People(IDictionary<string, object> args)
        {
            Map map = CurrentMap();
            List<Pawn> all = map.mapPawns.FreeColonistsSpawned.Concat(map.mapPawns.SlavesOfColonySpawned).Concat(map.mapPawns.PrisonersOfColonySpawned).Distinct().ToList();
            string id = Text(args, "id");
            if (id == null)
                return all;
            Pawn one = all.FirstOrDefault(p => p.ThingID == id) ?? throw new ArgumentException(id + " is not one of your people or prisoners");
            return new List<Pawn>
            {
                one
            };
        }
    }
}
