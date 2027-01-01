using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    // Query loaded defs (including patches) rather than assuming vanilla costs or growth.
    public static class Facts
    {
        [Command("mechanics", "loaded definition {what: exact defName or label, stuff?: material}: cost, skill and wind obstruction. Use exact IDs for modded items.", "Read", Menu = true)]
        public static object Mechanics(Args a)
        {
            string what = Text(a, "what") ?? throw new ArgumentException("missing what");
            var defs = DefDatabase<ThingDef>.AllDefsListForReading;
            ThingDef d = defs.FirstOrDefault(x => string.Equals(x.defName, what, StringComparison.OrdinalIgnoreCase));
            if (d == null)
            {
                var matches = defs.Where(x => string.Equals(x.label, what, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
                if (matches.Count != 1) throw new ArgumentException("unknown or ambiguous label, use the defName");
                d = matches[0];
            }
            ThingDef stuff = Has(a, "stuff") ? Kit.Def<ThingDef>(Text(a, "stuff")) : null;
            if (Current.ProgramState == ProgramState.Playing && (!Kit.Known(d) || stuff != null && !Kit.Known(stuff)))
                throw new ArgumentException("unknown definition");
            if (stuff != null && (!d.MadeFromStuff || !GenStuff.AllowedStuffsFor(d).Contains(stuff)))
                throw new ArgumentException("invalid material");
            var r = new Row { ["def"] = d.defName, ["label"] = d.label, ["blocksWind"] = d.blockWind,
                ["source"] = d.modContentPack?.Name, ["basis"] = "loaded definition, before runtime overrides" };
            if (d.BuildableByPlayer)
            {
                r["skill"] = d.constructionSkillPrerequisite;
                r["needsStuff"] = d.MadeFromStuff && stuff == null;
                if (!d.MadeFromStuff || stuff != null)
                    r["cost"] = d.CostListAdjusted(stuff).Select(c => (object)new Row {
                        ["item"] = c.thingDef.defName, ["name"] = c.thingDef.label, ["units"] = c.count
                    }).ToList();
            }
            return r;
        }

        [Command("resource-report", "count visible stock {what: exact item defName or label, need?: planned units}. Excludes forbidden stock and other factions, estimates availability conservatively.", "Read")]
        public static object Resources(Args a)
        {
            Map m = CurrentMap();
            var d = Kit.Def<ThingDef>(Text(a, "what"), "item");
            if (!Kit.Known(d) || d.category != ThingCategory.Item) throw new ArgumentException("choose an item");
            int stored = 0, held = 0, outside = 0, forbidden = 0;
            foreach (var t in m.listerThings.ThingsOfDef(d))
            {
                if (!Kit.Seen(t) || (t.Faction != null && t.Faction != Faction.OfPlayer)) continue;
                if (t.IsForbidden(Faction.OfPlayer)) forbidden += t.stackCount;
                else if (!t.IsInAnyStorage()) outside += t.stackCount;
                else
                {
                    stored += t.stackCount;
                    if (m.reservationManager.IsReserved(t)) held += t.stackCount;
                }
            }
            int need = Math.Max(0, Int(a, "need", 0));
            return new Row { ["item"] = d.defName, ["stored"] = stored, ["reservedStacksUnits"] = held,
                ["available"] = stored - held, ["outsideStorage"] = outside, ["forbidden"] = forbidden,
                ["shortfall"] = Math.Max(0, need - (stored - held)), ["tick"] = Find.TickManager.TicksGame,
                ["basis"] = "whole reserved stacks excluded; paths and future consumption not checked" };
        }

        [Command("construction-plan", "check site, stock, power and builder {what or list, count?, stuff?, x?, z?}; includes optional training if a builder lacks skill", "Read")]
        public static object Build(Args a)
        {
            var r = (Row)Readiness.Ready(a);
            int level = (int)r["skillNeeded"];
            if (level > 0 && ((List<object>)r["builders"]).Count == 0)
            {
                try { r["training"] = Training.Construction(new Row { ["level"] = level, ["limit"] = 3 }); }
                catch (ArgumentException e) { r["trainingUnavailable"] = e.Message; }
            }
            r["tick"] = Find.TickManager.TicksGame;
            return r;
        }

        [Command("train-skill", "skill progress {skill: name, id?: pawn, level?: target, material?: construction only, progressOnly?: skip build ranking}. Construction also ranks build options. Other skills report exact XP gap and learning factors.", "Read")]
        public static object Skill(Args a)
        {
            Map m = CurrentMap();
            SkillDef def = Kit.Def<SkillDef>(Text(a, "skill"), "skill");
            if (def == SkillDefOf.Construction && Bool(a, "progressOnly") != true) return Training.Construction(a);
            var people = m.mapPawns.FreeColonistsSpawned.Where(p => Kit.Mine(p) && p.skills != null).ToList();
            Pawn who = Has(a, "id") ? Kit.Pawn(a) : people.Count == 1 ? people[0] : null;
            if (who == null || !people.Contains(who)) throw new ArgumentException("choose a colonist on this map by id");
            var s = who.skills.GetSkill(def);
            if (s.TotallyDisabled) throw new ArgumentException("skill disabled");
            var goal = Int(a, "level", Math.Min(s.Level + 1, 20));
            if (goal < 0 || goal > 20) throw new ArgumentException("level must be 0 to 20");
            return new Row { ["person"] = who.LabelShort, ["skill"] = def.defName, ["level"] = s.Level,
                ["goal"] = goal, ["xpNeeded"] = Math.Ceiling(Training.Needed(s, goal)), ["xpToday"] = s.xpSinceMidnight,
                ["passion"] = s.passion.ToString(), ["rateNow"] = s.LearnRateFactor(), ["saturated"] = s.LearningSaturatedToday,
                ["basis"] = "current skill record; work speed and future learning rate may change" };
        }
    }
}
