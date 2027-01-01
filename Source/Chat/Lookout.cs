using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    // Watches the colony for trouble without any assistant, and hands it over only when something is wrong.
    public static class Lookout
    {
        // The order is the bit in LinkSettings.alertsOff, so new kinds go at the end.
        public static readonly (string key, string label, string tip)[] Kinds =
        {
            ("raids", "Raids", "Raids, manhunters, infestations and other threats"),
            ("bleeding", "Bleeding", "Someone bleeding out, or down with nobody helping"),
            ("sickness", "Sickness", "Sickness that is winning, heatstroke, frostbite and starving"),
            ("mental", "Mental breaks", "Someone close to a major or extreme break, or in a violent one"),
            ("food", "Food", "Low accessible food or a diet without matching stock"),
            ("medicine", "Medicine", "Hardly any medicine left"),
            ("power", "Power", "Batteries about to run empty, or machines without power"),
            ("fire", "Fire", "Fire in the home area"),
            ("fights", "After a fight", "A look back when a fight is over"),
            ("mods", "Mods", "Mods that are missing, new or updated since you last played this colony"),
            ("orders", "Standing orders", "A standing order that is stuck, or a limit you set that was passed"),
            ("base", "Base plan", "When the next stage of your base plan can start"),
            ("trade", "Traders", "When a trader comes who deals in something on your trade list"),
            ("work", "Work gaps", "When a job rests on one person or on nobody")
        };

        public static bool On(int kind) => LinkMod.Settings.speakUp && (LinkMod.Settings.alertsOff & 1 << kind) == 0;
        public static void Set(int kind, bool on)
        {
            if (on)
                LinkMod.Settings.alertsOff &= ~(1 << kind);
            else
                LinkMod.Settings.alertsOff |= 1 << kind;
        }

        sealed class Trouble
        {
            public int Kind, Seen, LastTick;
            public bool Urgent, Shown, Told, Once;
            public string Text;
        }

        static readonly Dictionary<string, Trouble> list = new Dictionary<string, Trouble>();
        static Game game;
        static int threats;
        static float lastWake, loaded;
        static bool helperFailed;
        // How long the same trouble stays quiet after it went away, in game ticks.
        static int Quiet(int kind) => kind == 1 || kind == 7 ? 5000 : kind == 3 || kind == 2 ? 60000 : 120000;

        static bool Reachable => LinkMod.Settings.advice && LinkMod.Settings.chatUsed && !helperFailed && (LinkMod.Settings.autoHelper || Chat.State != "Not connected");

        public static void Check()
        {
            float now = Time.realtimeSinceStartup;
            if (!Watchers.Playing)
            {
                Leave();
                return;
            }

            if (game != Current.Game)
            {
                Leave();
                game = Current.Game;
                threats = Events.Threats;
                loaded = now;
                lastWake = -9999f;
                Book.Arrived();
            }

            Fight.Watch();
            if (!LinkMod.Settings.enabled || !LinkMod.Settings.chat || !LinkMod.Settings.speakUp)
            {
                threats = Events.Threats;
                list.Clear();
                return;
            }

            int tick = Find.TickManager.TicksGame;
            if (Events.Threats != threats)
            {
                threats = Events.Threats;
                Happened("threat " + threats, 0, true, "A threat has just arrived: " + Events.LastThreat + ".");
            }

            foreach (Map m in Kit.OwnMaps().ToList())
                Look(m, tick);
            foreach (Pawn p in Kit.Pawns().Where(p => !p.Dead && !p.Suspended && p.RaceProps.Humanlike && (p.IsColonist || Kit.Slave(p))).Distinct().ToList())
                Look(p, tick);

            foreach (string k in list.Keys.ToList())
            {
                Trouble t = list[k];
                if (!On(t.Kind) || !t.Once && t.LastTick != tick && (!t.Told && !t.Shown || tick - t.LastTick > Quiet(t.Kind)) || t.LastTick > tick || t.Once && t.Told)
                    list.Remove(k);
                else if (t.Once && t.Shown && tick - t.LastTick > 30000)
                    list.Remove(k); // half a day old and nobody asked about it
            }

            if (now - loaded < 10f)
                return;
            bool ask = Reachable;
            foreach (Trouble t in list.Values.Where(t => !t.Shown && !t.Told && t.Seen >= 2 && (t.Once || t.LastTick == tick)).ToList())
            {
                // The game itself already announces a threat with a letter.
                if (t.Kind != 0 && t.Kind != 8 && (t.Urgent || !ask))
                    Chat.Warn(t.Text, t.Urgent);
                t.Shown = true;
            }

            if (ask && Ready && Chat.State == "Not connected" && !ChatHelper.Alive)
            {
                string problem = ChatHelper.Start();
                helperFailed = problem != null;
                Chat.Tell(problem);
            }
        }

        static bool Fresh(Trouble t) => !t.Told && t.Shown && (t.Once || t.LastTick == Find.TickManager.TicksGame || Find.TickManager.TicksGame - t.LastTick < 2500);
        static bool Ready
        {
            get
            {
                float since = Time.realtimeSinceStartup - lastWake;
                return since > 45f && list.Values.Any(t => Fresh(t) && (t.Urgent || since > 300f));
            }
        }

        /// <summary>There is trouble the assistant has not been asked about yet.</summary>
        public static bool Open => game != null && game == Current.Game && LinkMod.Settings.speakUp && list.Values.Any(Fresh);

        // What the assistant should hear about now, or null. Each thing is handed over once. It goes along with what the player
        // writes; by itself it goes only when the player turned that on.
        public static List<object> Take(bool written)
        {
            if (!Open || !written && !(Reachable && Ready))
                return null;
            var l = list.Values.Where(Fresh).OrderByDescending(t => t.Urgent).ToList();
            foreach (Trouble t in l)
                t.Told = true;
            lastWake = Time.realtimeSinceStartup;
            return l.Select(t => (object)((t.Urgent ? "URGENT: " : "") + t.Text)).ToList();
        }

        static void Leave()
        {
            game = null;
            list.Clear();
            helperFailed = false;
            Fight.Forget();
        }

        public static void Happened(string key, int kind, bool urgent, string text)
        {
            if (On(kind))
                list[key] = new Trouble { Kind = kind, Seen = 2, Once = true, Urgent = urgent, Text = text, LastTick = Find.TickManager.TicksGame };
        }

        static void Now(string key, int kind, bool urgent, string text, int tick)
        {
            if (!On(kind))
                return;
            if (!list.TryGetValue(key, out Trouble t))
                list[key] = t = new Trouble { Kind = kind };
            t.Seen++;
            t.LastTick = tick;
            t.Urgent = urgent;
            t.Text = text;
        }

        static string Where(Pawn p) => p.SpawnedOrAnyParentSpawned ? " at " + Kit.At(p) : p.GetCaravanName();
        static string GetCaravanName(this Pawn p) => RimWorld.Planet.CaravanUtility.GetCaravan(p) is RimWorld.Planet.Caravan c ? " in " + c.LabelCap : "";

        static Pawn Helper(Pawn p) => p.MapHeld?.mapPawns.FreeColonistsSpawned.Concat(p.MapHeld.mapPawns.SlavesOfColonySpawned).FirstOrDefault(d => d != p && d.CurJob != null && (d.CurJobDef == JobDefOf.TendPatient || d.CurJobDef == JobDefOf.Rescue) && d.CurJob.targetA.Thing == p);

        static void Look(Pawn p, int tick)
        {
            string id = p.ThingID, name = p.LabelShort;
            int left = HealthUtility.TicksUntilDeathDueToBloodLoss(p);
            Pawn by = null;
            if (left < 30000)
            {
                by = Helper(p);
                bool urgent = left < 12000;
                if (by == null || left < 5000)
                    Now((urgent ? "bleed! " : "bleed ") + id, 1, urgent, name + Where(p) + " is bleeding and dies in about " + Hours(left) + ". " + (by == null ? "Nobody is on the way to help." : by.LabelShort + " is on it."), tick);
            }

            if (p.Downed && p.Spawned && left >= 30000 && !p.Deathresting && !p.DevelopmentalStage.Baby() && p.CurrentBed() == null && (by ?? Helper(p)) == null)
                Now("down " + id, 1, false, name + " is down" + Where(p) + " and nobody is bringing them to a bed.", tick);

            foreach (Hediff h in p.health.hediffSet.hediffs)
            {
                if (!h.Visible || h.def == HediffDefOf.BloodLoss)
                    continue;
                var im = h.TryGetComp<HediffComp_Immunizable>();
                if (im != null)
                {
                    if (im.FullyImmune || h.def.lethalSeverity <= 0f || h.Severity < 0.2f)
                        continue;
                    var rec = p.health.immunity.GetImmunityRecord(h.def);
                    float up = ((HediffWithComps)h).comps.OfType<HediffComp_SeverityModifierBase>().Sum(c => c.SeverityChangePerDay());
                    float gain = rec == null ? 0f : rec.ImmunityChangePerTick(p, true, h) * 60000f;
                    if (up <= 0f)
                        continue;
                    float dies = (h.def.lethalSeverity - h.Severity) / up, safe = gain <= 0f ? 999f : (1f - im.Immunity) / gain;
                    if (dies < safe)
                        Now("sick " + h.def.defName + id, 2, dies < 0.6f, name + " is losing against " + h.LabelBase + ": " + Kit.Pct(h.Severity) + "% sick, " + Kit.Pct(im.Immunity) + "% immune, dead in about " + dies.ToString("0.#") + " days as it goes now" + (h.TendableNow() ? ", and it needs tending." : "."), tick);
                }
                else if ((h.def == HediffDefOf.Heatstroke || h.def == HediffDefOf.Hypothermia || h.def == HediffDefOf.Malnutrition) && h.Severity >= 0.35f || h.IsCurrentlyLifeThreatening && !(h is Hediff_Injury))
                    Now("ill " + h.def.defName + id, 2, h.IsCurrentlyLifeThreatening || h.Severity >= 0.6f, name + Where(p) + " has dangerous " + h.LabelCap.StripTags() + (h.def.lethalSeverity > 0f ? " (" + Kit.Pct(h.Severity / h.def.lethalSeverity) + "% of the way to death)." : "."), tick);
            }

            if (p.InAggroMentalState)
                Now("rage " + id, 3, true, name + Where(p) + " is in a violent mental break (" + p.MentalStateDef.label + ") and may attack others.", tick);
            MentalBreaker b = p.mindState?.mentalBreaker;
            if (b != null && p.needs?.mood != null && !p.Downed && b.CanDoRandomMentalBreaks && (b.BreakExtremeIsImminent || b.BreakMajorIsImminent))
                Now((b.BreakExtremeIsImminent ? "mood! " : "mood ") + id, 3, false, name + " is close to " + (b.BreakExtremeIsImminent ? "an extreme" : "a major") + " mental break: mood " + Kit.Pct(b.CurMood) + "%" + Worst(p) + ".", tick);
        }

        static string Worst(Pawn p)
        {
            var g = new List<Thought>();
            p.needs.mood.thoughts.GetDistinctMoodThoughtGroups(g);
            var bad = g.Select(t => (t, n: p.needs.mood.thoughts.MoodOffsetOfGroup(t))).Where(x => x.n < -1f).OrderBy(x => x.n).Take(3).Select(x => Kit.Clean(x.t.LabelCap) + " " + Mathf.RoundToInt(x.n)).ToList();
            return bad.Count == 0 ? "" : ", mostly from " + string.Join(", ", bad);
        }

        public static string Hours(int ticks) => ticks < 2500 ? Mathf.Max(1, Mathf.RoundToInt(ticks / 2500f * 60f)) + " minutes" : (ticks / 2500f).ToString("0.#") + " hours";

        public static float? FoodDays(Map m) => NutritionSnapshot.Read(m).Budget.Days;

        static List<ThingDef> medicines;
        public static int Medicine(Map m) => (medicines ??= DefDatabase<ThingDef>.AllDefsListForReading.Where(d => d.IsMedicine).ToList()).Sum(d => m.resourceCounter.GetCount(d));

        public static bool Wants(CompPowerTrader c) => !c.PowerOn && c.Props.PowerConsumption > 0f && FlickUtility.WantsToBeOn(c.parent) && c.parent.TryGetComp<CompBreakdownable>()?.BrokenDown != true;

        static void Look(Map m, int tick)
        {
            if (!m.mapPawns.AnyColonistSpawned)
                return;
            int burning = m.listerThings.ThingsOfDef(ThingDefOf.Fire).Count(f => m.areaManager.Home[f.Position]);
            if (burning >= 3)
                Now("fire " + m.uniqueID, 7, burning >= 8, burning + " fires are burning in the home area, one at " + Kit.At(m.listerThings.ThingsOfDef(ThingDefOf.Fire).First(f => m.areaManager.Home[f.Position])) + ".", tick);
            if (!m.IsPlayerHome || tick < 150000)
                return;
            var food = On(4) ? NutritionSnapshot.Read(m) : null;
            float? days = food?.Budget.Days;
            if (food != null && food.NoMatch.Count > 0 && days >= 3f)
                Now("diet " + m.uniqueID, 4, false, "No accessible matching food found for " +
                    string.Join(", ", food.NoMatch.Take(5)) + ". Check diet and feeding arrangements, including nursing.", tick);
            if (days < 3f)
                Now((days < 1f ? "food! " : "food ") + m.uniqueID, 4, days < 1f, "Only about " + days.Value.ToString("0.#") + " days of accessible food remain at current consumption.", tick);
            int med = Medicine(m), people = m.mapPawns.FreeColonistsSpawnedCount;
            if (med < Mathf.Max(3, people))
                Now("medicine " + m.uniqueID, 5, false, "Only " + med + " medicine is left in storage for " + people + " people.", tick);
            foreach (PowerNet n in m.powerNetManager.AllNetsListForReading)
            {
                if (n.batteryComps.Count == 0 && !n.powerComps.Any(c => c.Props.PowerConsumption < 0f))
                    continue;
                float gain = n.powerComps.Where(c => c.PowerOn).Sum(c => c.PowerOutput), have = n.CurrentStoredEnergy();
                int off = n.powerComps.Count(Wants);
                string at = Kit.At((n.powerComps.FirstOrDefault()?.parent ?? n.batteryComps[0].parent).Position).ToString();
                if (gain < 0f && have > 0f && have / (-gain / 60000f) < 10000f)
                    Now("power " + m.uniqueID, 6, false, "The batteries of the power grid near " + at + " run empty in about " + Hours((int)(have / (-gain / 60000f))) + "; it uses " + Mathf.RoundToInt(-gain) + "W more than it makes.", tick);
                else if (off > 0 && have <= 1f)
                    Now("power " + m.uniqueID, 6, false, off + " machines on the power grid near " + at + " want power and get none.", tick);
            }
        }

        [Command("speak-up", "which kinds of trouble the player is told about without asking {all?: bool, advice?: bool, off at first, true wakes you for each trouble and uses the player's plan, and any of raids bleeding sickness mental food medicine power fire fights mods orders base trade work: bool}; with nothing it shows the switches, which the player also has in the chat window under Alerts", "Act", Menu = true, Always = true)]
        public static object Switches(Args a)
        {
            foreach (string k in a.Keys)
                if (k != "all" && k != "advice" && !Kinds.Any(x => x.key == k))
                    throw new ArgumentException("no kind " + k + "; they are " + string.Join(" ", Kinds.Select(x => x.key)));
            LinkMod.Settings.speakUp = Bool(a, "all") ?? LinkMod.Settings.speakUp;
            LinkMod.Settings.advice = Bool(a, "advice") ?? LinkMod.Settings.advice;
            for (int i = 0; i < Kinds.Length; i++)
                if (Bool(a, Kinds[i].key) is bool on)
                    Set(i, on);
            if (a.Count > 0)
                LinkMod.Settings.Write();
            var r = new Row { ["all"] = LinkMod.Settings.speakUp, ["advice"] = LinkMod.Settings.advice };
            for (int i = 0; i < Kinds.Length; i++)
                r[Kinds[i].key] = (LinkMod.Settings.alertsOff & 1 << i) == 0;
            return r;
        }
    }
}
