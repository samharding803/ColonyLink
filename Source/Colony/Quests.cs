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

    public static partial class ColonyCommands
    {
        [Command("factions", "factions: relation, goodwill, tech, leader, what they are to you", "Read")]
        public static object Factions(Args a) => Kit.Table(new[] { "name", "kind", "relation", "goodwill", "tech", "leader", "bases", "titles" }, Find.FactionManager.AllFactionsVisibleInViewOrder.Where(f => f != Faction.OfPlayer).Select(f => new object[] { f.Name, f.IsPlayer ? "another player" : f.def.label, f.defeated ? "defeated" : f.PlayerRelationKind.ToString(), f.def.permanentEnemy ? "always hostile" : (object)f.PlayerGoodwill, f.def.techLevel.ToString(), f.leader?.LabelShort, Find.WorldObjects.Settlements.Count(s => s.Faction == f), Kit.Try(() => string.Join(", ", CurrentMap().mapPawns.FreeColonists.Where(p => p.royalty?.HasAnyTitleIn(f) == true).Select(p => p.LabelShort + " " + p.royalty.GetCurrentTitle(f).label + " honor " + p.royalty.GetFavor(f)))) }));
        static IEnumerable<Quest> Shown() => Find.QuestManager.QuestsListForReading.Where(q => !q.hidden && !q.hiddenInUI && !q.dismissed);
        internal static string Reward(Reward r) => Kit.Try(() => Kit.Clean(r.GetDescription(default))) as string ?? r.GetType().Name;
        [Command("quests", "open quests: terms, rewards, time left {id?: one in full, text?: true descriptions, old?: true also ended ones}", "Read")]
        public static object Quests(Args a)
        {
            bool one = Has(a, "id"), text = one || (Bool(a, "text") ?? false);
            string id = Text(a, "id");
            var l = Shown().Where(q => one ? q.id.ToString() == id : Bool(a, "old") == true || q.State == QuestState.NotYetAccepted || q.State == QuestState.Ongoing).ToList();
            if (one && l.Count == 0)
                throw new ArgumentException("no quest " + id);
            return l.Select(q =>
            {
                var r = new Row
                {
                    ["id"] = q.id,
                    ["name"] = q.name,
                    ["state"] = q.State.ToString(),
                    ["stars"] = q.challengeRating < 0 ? null : (object)q.challengeRating,
                    ["expires"] = q.State == QuestState.NotYetAccepted ? Kit.Clock(q.TicksUntilExpiry) : null,
                    ["cannotAccept"] = q.State == QuestState.NotYetAccepted ? Kit.Report(QuestUtility.CanAcceptQuest(q)) : null,
                    ["needsPerson"] = q.RequiresAccepter ? (object)true : null,
                    ["charity"] = q.charity ? (object)true : null
                };
                if (text)
                    r["text"] = Kit.Clean(q.description);
                var c = q.PartsListForReading.OfType<QuestPart_Choice>().FirstOrDefault();
                if (c != null)
                    r["rewards"] = c.choices.Select((x, i) => (object)(i + ": " + string.Join(" + ", x.rewards.Select(Reward)))).ToList();
                if (one)
                    r["places"] = Kit.Try(() => q.QuestLookTargets.Where(t => t.IsValid).Select(t => (object)(t.Thing != null ? t.Thing.ThingID + " " + t.Thing.LabelShort : t.WorldObject != null ? "world " + t.WorldObject.ID + " " + t.WorldObject.Label : null)).Where(x => x != null).ToList());
                return (object)r;
            }).ToList();
        }

        [Command("quest-accept", "accept a quest {id, reward?: number from quests when there is a choice, by?: person who accepts, for quests that need one}", "Act")]
        public static object QuestAccept(Args a)
        {
            Quest q = Shown().FirstOrDefault(x => x.id == Int(a, "id")) ?? throw new ArgumentException("no quest " + Int(a, "id"));
            if (q.State != QuestState.NotYetAccepted)
                throw new InvalidOperationException("the quest is " + q.State);
            string no = Kit.Report(QuestUtility.CanAcceptQuest(q)) as string;
            if (no != null)
                throw new InvalidOperationException("cannot accept: " + no);
            var c = q.PartsListForReading.OfType<QuestPart_Choice>().FirstOrDefault(x => !x.choiceUsed);
            QuestPart_Choice.Choice pick = null;
            if (c != null && c.choices.Count > 0)
            {
                if (!Has(a, "reward") && c.choices.Count > 1)
                    throw new ArgumentException("choose a reward: " + string.Join("; ", c.choices.Select((x, i) => i + ": " + string.Join(" + ", x.rewards.Select(Reward)))));
                int n = Int(a, "reward", 0);
                pick = n >= 0 && n < c.choices.Count ? c.choices[n] : throw new ArgumentException("no reward " + n);
            }

            Pawn by = Has(a, "by") ? Kit.Pawn(a, "by") : null;
            if (by != null && !QuestUtility.CanPawnAcceptQuest(by, q))
                throw new ArgumentException(by.LabelShort + " cannot accept this quest");
            if (by == null && q.RequiresAccepter)
                throw new ArgumentException("choose who accepts: " + string.Join(", ", PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists_NoSuspended.Where(p => QuestUtility.CanPawnAcceptQuest(p, q)).Select(p => p.LabelShort)));
            if (pick != null)
                c.Choose(pick);
            q.Accept(by);
            return Screens.After(new Row { ["accepted"] = q.name, ["state"] = q.State.ToString() });
        }

        [Command("quest-people", "the person a quest offers as a reward, as its info card shows {id?: quest id, default all open quests}: skills, traits, health, work they cannot do", "Read")]
        public static object QuestPeople(IDictionary<string, object> args)
        {
            CurrentMap();
            int? id = Has(args, "id") ? Int(args, "id") : (int? )null;
            var rows = new List<object>();
            foreach (Quest q in Find.QuestManager.QuestsListForReading.Where(q => !q.hidden && !q.hiddenInUI && (id == null ? q.State == QuestState.NotYetAccepted : q.id == id)))
                foreach (QuestPart_Choice part in q.PartsListForReading.OfType<QuestPart_Choice>())
                    for (int i = 0; i < part.choices.Count; i++)
                        foreach (Reward_Pawn r in part.choices[i].rewards.OfType<Reward_Pawn>())
                        {
                            var row = new Dictionary<string, object>
                            {
                                ["quest"] = q.id,
                                ["name"] = q.name,
                                ["choice"] = i
                            };
                            if (r.detailsHidden || r.pawn == null)
                                row["person"] = "the quest keeps this person's details hidden";
                            else
                                row["person"] = Describe(r.pawn);
                            rows.Add(row);
                        }

            return rows;
        }

        static object Describe(Pawn p) => new Dictionary<string, object>
        {
            ["name"] = p.LabelShort,
            ["gender"] = p.gender.ToString(),
            ["age"] = p.ageTracker?.AgeBiologicalYears,
            ["kind"] = p.genes?.XenotypeLabel ?? p.def.label,
            ["skills"] = p.skills == null ? null : p.skills.skills.ToDictionary(s => s.def.defName, s => (object)(s.TotallyDisabled ? "cannot" : s.Level + (s.passion == Passion.Major ? " ++" : s.passion == Passion.Minor ? " +" : ""))),
            ["traits"] = p.story?.traits?.allTraits.Select(t => (object)t.LabelCap).ToList(),
            ["cannotDo"] = p.CombinedDisabledWorkTags.ToString(),
            ["health"] = p.health?.hediffSet?.hediffs.Where(h => h.Visible).Select(h => (object)(h.LabelCap + (h.Part == null ? "" : " (" + h.Part.Label + ")"))).ToList()
        };
    }
}
