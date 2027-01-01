using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    // Saved positions for a fight. One order sends everyone there, another one sends them back to work.
    public static class Stations
    {
        public sealed class Spot
        {
            public string Id, Name;
            public IntVec3 At;
        }

        public sealed class Plan
        {
            public string Name;
            public int Map;
            public List<Spot> Spots = new List<Spot>();
            public IntVec3 Safe = IntVec3.Invalid;
            public string Area, After; // where everyone may go while it is on, and after standing down
            public int Hours; // how long After holds before everyone gets their own area back; 0 for good
            public string End = "Stand down", Show = "always";
            public List<Row> Also = new List<Row>(), Then = new List<Row>(); // other orders the button gives
        }

        static readonly List<Plan> plans = new List<Plan>();
        static readonly HashSet<string> called = new HashSet<string>(); // drafted by the stations, so stand down lets go of them
        static readonly Dictionary<string, string> before = new Dictionary<string, string>(); // the area each person had; "" is unrestricted
        static string on; // the stations that are manned
        static int since, backAt; // ticks: when they were called, and when everyone gets their own area back
        static readonly string[] shows = { "danger", "always", "never" };
        // What a button may do besides: settings that can be set back, nothing that hurts or destroys.
        static readonly string[] extras = { "assign-set", "work-set", "schedule-set", "pawn-set", "zone-set", "storage-set", "area-edit", "standing-set", "designate", "build" };

        static readonly Store store = new Store(".stations.json", Forget, Read, Write);

        static void Forget()
        {
            plans.Clear();
            called.Clear();
            before.Clear();
            on = null;
            since = backAt = 0;
        }

        static void Read(Dictionary<string, object> d)
        {
            foreach (var p in Store.List(d, "plans").Cast<Dictionary<string, object>>())
                plans.Add(new Plan
                {
                    Name = Store.Str(p, "name"),
                    Map = Store.Int(p, "map"),
                    Safe = Store.Int(p, "sx", -1) < 0 ? IntVec3.Invalid : new IntVec3(Store.Int(p, "sx"), 0, Store.Int(p, "sz")),
                    Area = Store.Str(p, "area"),
                    After = Store.Str(p, "after"),
                    Hours = Store.Int(p, "hours"),
                    End = Store.Str(p, "end") ?? "Stand down",
                    Show = Store.Str(p, "show") ?? "always",
                    Also = Store.List(p, "also").Cast<Row>().ToList(),
                    Then = Store.List(p, "then").Cast<Row>().ToList(),
                    Spots = Store.List(p, "spots").Cast<Dictionary<string, object>>().Select(s => new Spot { Id = Store.Str(s, "id"), Name = Store.Str(s, "name"), At = new IntVec3(Store.Int(s, "x"), 0, Store.Int(s, "z")) }).ToList()
                });
            // An older save was loaded: what was called up later has not happened there.
            since = Store.Int(d, "since");
            if (since > Find.TickManager.TicksGame)
                return;
            on = Store.Str(d, "on");
            backAt = Store.Int(d, "backAt");
            called.UnionWith(Store.List(d, "called").Cast<string>());
            foreach (var b in Store.List(d, "before").Cast<Dictionary<string, object>>())
                before[Store.Str(b, "id")] = Store.Str(b, "area") ?? "";
        }

        static Row Write() => new Row
        {
            ["on"] = on,
            ["since"] = since,
            ["backAt"] = backAt,
            ["called"] = called.Cast<object>().ToList(),
            ["before"] = before.Select(b => (object)new Row { ["id"] = b.Key, ["area"] = b.Value }).ToList(),
            ["plans"] = plans.Select(p => (object)new Row
            {
                ["name"] = p.Name,
                ["map"] = p.Map,
                ["sx"] = p.Safe.IsValid ? p.Safe.x : -1,
                ["sz"] = p.Safe.IsValid ? p.Safe.z : -1,
                ["area"] = p.Area,
                ["after"] = p.After,
                ["hours"] = p.Hours,
                ["end"] = p.End,
                ["show"] = p.Show,
                ["also"] = p.Also.Cast<object>().ToList(),
                ["then"] = p.Then.Cast<object>().ToList(),
                ["spots"] = p.Spots.Select(s => (object)new Row { ["id"] = s.Id, ["name"] = s.Name, ["x"] = s.At.x, ["z"] = s.At.z }).ToList()
            }).ToList()
        };

        /// <summary>The stations whose button belongs on the small bar now.</summary>
        public static List<Plan> Shown(bool danger) => Here.Where(p => p.Show == "always" || p.Show == "danger" && (danger || p.Name == on)).ToList();
        public static string EndLabel => Here.FirstOrDefault(p => p.Name == on)?.End ?? "Stand down";

        static IEnumerable<Pawn> Zoned(Map m) => People(m).Where(p => p.playerSettings?.SupportsAllowedAreas == true);

        // Everyone to another area; what they had is kept the first time.
        static void Swap(Map m, string area)
        {
            Area to = Kit.AllowedArea(m, area);
            foreach (Pawn p in Zoned(m))
            {
                if (!before.ContainsKey(p.ThingID))
                    before[p.ThingID] = p.playerSettings.AreaRestrictionInPawnCurrentMap?.Label ?? "";
                p.playerSettings.AreaRestrictionInPawnCurrentMap = to;
            }
        }

        static void SwapBack(Map m)
        {
            foreach (Pawn p in Zoned(m))
                if (before.TryGetValue(p.ThingID, out string area))
                    p.playerSettings.AreaRestrictionInPawnCurrentMap = area == "" ? null : m.areaManager.AllAreas.FirstOrDefault(x => x.Label == area) ?? p.playerSettings.AreaRestrictionInPawnCurrentMap;
            before.Clear();
            backAt = 0;
        }

        /// <summary>True after standing down, while people are still kept on the area for afterwards.</summary>
        public static bool Held => store.Ready() && on == null && before.Count > 0;

        [Command("station-clear", "after standing down: everyone gets back the area they had before the battle stations were called, once it is safe; the player has a button Normal zones for it", "Act")]
        public static object Clear(Args a)
        {
            store.Need();
            if (!Held)
                throw new InvalidOperationException(on != null ? "the battle stations are still on; use station-end first" : "nobody is kept on another area");
            int n = before.Count;
            SwapBack(CurrentMap());
            store.Save();
            return new Row { ["people"] = n };
        }

        /// <summary>Gives everyone their own area back when the time set for it has passed.</summary>
        public static void Check()
        {
            if (!store.Ready() || backAt == 0 || on != null || Find.TickManager.TicksGame < backAt)
                return;
            Map m = Kit.HomeMap();
            if (m == null || m.dangerWatcher.DangerRating == StoryDanger.High)
                return;
            SwapBack(m);
            store.Save();
            Messages.Message("Everyone is back on the area they had before the fight.", MessageTypeDefOf.NeutralEvent, false);
        }

        static List<Row> Extras(object o)
        {
            var l = new List<Row>();
            foreach (object x in Items(o))
            {
                var r = x as Args ?? throw new ArgumentException("also and then are lists of {cmd, args}");
                string cmd = Text(r, "cmd");
                var args = r.TryGetValue("args", out object y) && y is Args z ? z : new Row();
                if (!extras.Contains(cmd))
                    throw new ArgumentException("a button cannot do " + cmd + "; it can do: " + string.Join(" ", extras));
                if (cmd == "designate" && !new[] { "forbid", "allow", "haul" }.Contains(Text(args, "order")))
                    throw new ArgumentException("with designate a button can only forbid, allow or haul");
                if (Bool(args, "delete") == true || Bool(args, "clear") == true)
                    throw new ArgumentException("a button cannot delete or clear things");
                l.Add(new Row { ["cmd"] = cmd, ["args"] = new Row(args) });
            }

            return l.Count <= 12 ? l : throw new ArgumentException("at most 12 orders");
        }

        static void Give(List<Row> orders, List<object> not)
        {
            foreach (Row o in orders)
                try
                {
                    // A fresh copy, because a command may change what it is given.
                    Link.Run((string)o["cmd"], (Row)Json.Read(Json.Write(o["args"])), false);
                }
                catch (Exception e)
                {
                    not.Add(o["cmd"] + ": " + (e.InnerException ?? e).Message);
                }
        }

        public static List<Plan> Here => store.Ready() && Find.CurrentMap != null ? plans.Where(p => p.Map == Find.CurrentMap.uniqueID).ToList() : new List<Plan>();
        public static bool Called => store.Ready() && (on != null || called.Count > 0);

        static Plan Named(string name) => Here.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException("no battle stations " + name + " on this map; see stations");
        static bool Free(Pawn p) => p.Spawned && !p.Downed && !p.Dead && !p.InMentalState && !p.Deathresting && p.drafter != null && p.drafter.ShowDraftGizmo;
        static bool Fights(Pawn p) => Free(p) && !p.WorkTagIsDisabled(WorkTags.Violent) && !p.DevelopmentalStage.Juvenile();
        static List<Pawn> People(Map m) => m.mapPawns.FreeColonistsSpawned.Concat(m.mapPawns.SlavesOfColonySpawned).Distinct().ToList();
        static bool Ranged(Pawn p) => p.equipment?.Primary?.def.IsRangedWeapon == true;
        static float Worth(Pawn p) => p.skills == null ? 0f : Ranged(p) ? p.skills.GetSkill(SkillDefOf.Shooting).Level + 2f : p.skills.GetSkill(SkillDefOf.Melee).Level;

        static bool Send(Pawn p, IntVec3 want, HashSet<IntVec3> taken, Row sent, List<object> not)
        {
            IntVec3 c = want;
            if (taken.Contains(c) || !c.Standable(p.Map) || !FloatMenuOptionProvider_DraftedMove.PawnCanGoto(p, c).Accepted)
                c = GenRadial.RadialCellsAround(want, 6f, true).FirstOrDefault(q => q.InBounds(p.Map) && !taken.Contains(q) && q.Standable(p.Map) && FloatMenuOptionProvider_DraftedMove.PawnCanGoto(p, q).Accepted);
            if (c == default(IntVec3) || !c.IsValid)
            {
                not.Add(p.LabelShort + " cannot get to " + Kit.At(want));
                return false;
            }

            if (!p.Drafted)
            {
                p.drafter.Drafted = true;
                called.Add(p.ThingID);
            }

            taken.Add(c);
            FloatMenuOptionProvider_DraftedMove.PawnGotoAction(c, p, c);
            sent[p.LabelShort] = Kit.At(c);
            return true;
        }

        [Command("stations", "saved battle stations of this map: who stands where, and the safe place for the others", "Read")]
        public static object List(Args a) => Here.Select(p => (object)new Row { ["name"] = p.Name, ["spots"] = p.Spots.Select(s => (object)(s.Name + " " + Kit.At(s.At))).ToList(), ["safe"] = p.Safe.IsValid ? Kit.At(p.Safe) : null, ["on"] = p.Name == on ? true : (object)null, ["button"] = Button(p), ["notInIt"] = People(Find.CurrentMap).Where(q => Fights(q) && !p.Spots.Any(s => s.Id == q.ThingID)).Select(q => (object)q.LabelShort).ToList() }).ToList();

        static Row Button(Plan p) => new Row { ["area"] = p.Area, ["after"] = p.After ?? (p.Area == null ? null : "what each had before"), ["hours"] = p.Hours > 0 ? p.Hours : (object)null, ["end"] = p.End, ["show"] = p.Show, ["also"] = p.Also.Count > 0 ? p.Also : null, ["then"] = p.Then.Count > 0 ? p.Then : null };

        [Command("station-set", "make or change battle stations and what their button does {name, spots?: [{id, x,z}] everyone's place, here?: true takes where drafted people stand now, add?: true keeps the other spots, safe?: {x,z} where people who do not fight go, rename?, area?: allowed area everyone gets while it is on, after?: area they get on standing down, such as one without a hot tunnel; without it each gets back what they had, hours?: after so many hours each gets back what they had, 0 waits for the button Normal zones or station-clear, end?: label of the button that ends it, show?: always (usual)|danger, only with enemies around|never, also?: [{cmd,args}] other orders when pressed, then?: the same on standing down; of assign-set work-set schedule-set pawn-set zone-set storage-set area-edit standing-set build, and designate forbid/allow/haul; null takes a part away}. Without spots but with area or also it is a button that only swaps zones or settings. Check places with cover and raid-routes first", "Act")]
        public static object Set(Args a)
        {
            store.Need();
            Map m = CurrentMap();
            string name = Text(a, "name") ?? throw new ArgumentException("missing name");
            if (name.Length > 24)
                throw new ArgumentException("the name is at most 24 letters, as it goes on a button");
            Plan old = Here.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            var spots = new List<Spot>();
            if (Bool(a, "here") == true)
                spots.AddRange(People(m).Where(p => p.Drafted).Select(p => new Spot { Id = p.ThingID, Name = p.LabelShort, At = p.Position }));
            foreach (object o in Has(a, "spots") ? Items(a["spots"]) : new List<object>())
            {
                var s = o as Args ?? throw new ArgumentException("spots are objects");
                Pawn p = Kit.Pawn(s);
                IntVec3 c = Kit.Cell(s, m);
                if (!p.IsColonist && !p.IsSlaveOfColony && !p.IsColonyMech)
                    throw new ArgumentException(p.LabelShort + " does not fight for you");
                if (!c.Standable(m))
                    throw new ArgumentException("nobody can stand at " + Kit.At(c));
                spots.RemoveAll(q => q.Id == p.ThingID);
                spots.Add(new Spot { Id = p.ThingID, Name = p.LabelShort, At = c });
            }

            if (old == null && spots.Count == 0 && !Has(a, "area") && !Has(a, "also"))
                throw new ArgumentException("give spots, or here:true with people drafted and in place, or area or also for a button without places");
            if (old != null && (spots.Count == 0 || Bool(a, "add") == true))
                spots.InsertRange(0, old.Spots.Where(s => !spots.Any(q => q.Id == s.Id)));
            var twice = spots.GroupBy(s => s.At).FirstOrDefault(g => g.Count() > 1);
            if (twice != null)
                throw new ArgumentException("two people have the place " + Kit.At(twice.Key));
            var n = new Plan { Name = Text(a, "rename") ?? old?.Name ?? name, Map = m.uniqueID, Spots = spots, Safe = old?.Safe ?? IntVec3.Invalid };
            if (Has(a, "safe"))
                n.Safe = Kit.Cell(a["safe"] as Args ?? throw new ArgumentException("safe is {x,z}"), m);
            string Choice(string k, string was) => a.ContainsKey(k) ? Text(a, k) : was;
            n.Area = Choice("area", old?.Area);
            n.After = Choice("after", old?.After);
            Kit.AllowedArea(m, n.Area);
            Kit.AllowedArea(m, n.After);
            n.Hours = a.ContainsKey("hours") ? Mathf.Clamp(Int(a, "hours"), 0, 240) : old?.Hours ?? 0;
            if (n.Hours > 0)
                n.After ??= n.Area; // the same area for a while longer
            n.End = Choice("end", old?.End) ?? "Stand down";
            n.Show = Choice("show", old?.Show) ?? "always";
            if (!shows.Contains(n.Show))
                throw new ArgumentException("show is " + string.Join(", ", shows));
            if (n.End.Length > 24)
                throw new ArgumentException("end is at most 24 letters, as it goes on a button");
            n.Also = a.ContainsKey("also") ? Has(a, "also") ? Extras(a["also"]) : new List<Row>() : old?.Also ?? n.Also;
            n.Then = a.ContainsKey("then") ? Has(a, "then") ? Extras(a["then"]) : new List<Row>() : old?.Then ?? n.Then;
            if (old != null && on == old.Name)
                on = n.Name;
            if (old != null)
                plans[plans.IndexOf(old)] = n;
            else if (plans.Count >= 12)
                throw new InvalidOperationException("there are 12 battle stations already");
            else
                plans.Add(n);
            store.Save();
            return new Row { ["name"] = n.Name, ["spots"] = n.Spots.Select(s => (object)(s.Name + " " + Kit.At(s.At))).ToList(), ["safe"] = n.Safe.IsValid ? Kit.At(n.Safe) : null, ["button"] = Button(n), ["note"] = "the button is also always under Colony in the chat window" };
        }

        [Command("station-go", "send everyone to the battle stations now: drafts them, fills places of people who cannot come, and sends the others to the safe place {name}", "Act")]
        public static object Go(Args a)
        {
            store.Need();
            Plan plan = Named(Text(a, "name") ?? (Here.Count == 1 ? Here[0].Name : throw new ArgumentException("missing name")));
            Map m = Find.CurrentMap;
            var all = m.mapPawns.AllPawnsSpawned.Where(p => p.IsColonist || p.IsSlaveOfColony || p.IsColonyMech).ToList();
            var taken = new HashSet<IntVec3>();
            var sent = new Row();
            var not = new List<object>();
            if (plan.Area != null)
                Swap(m, plan.Area);
            on = plan.Name;
            since = Find.TickManager.TicksGame;
            backAt = 0;
            var used = new HashSet<Pawn>();
            var empty = new List<Spot>();
            foreach (Spot s in plan.Spots)
            {
                Pawn p = all.FirstOrDefault(q => q.ThingID == s.Id);
                if (p == null || !(p.IsColonyMech ? Free(p) : Fights(p)))
                    empty.Add(s);
                else
                {
                    used.Add(p);
                    Send(p, s.At, taken, sent, not);
                }
            }

            // Someone else takes the place of who is hurt, away or gone.
            var spare = new Queue<Pawn>(all.Where(p => !p.IsColonyMech && !used.Contains(p) && Fights(p)).OrderByDescending(Worth));
            foreach (Spot s in empty)
            {
                if (spare.Count == 0)
                {
                    not.Add(s.Name + "'s place at " + Kit.At(s.At) + " stays empty");
                    continue;
                }

                Pawn p = spare.Dequeue();
                used.Add(p);
                if (Send(p, s.At, taken, sent, not))
                    not.Add(p.LabelShort + " stands in for " + s.Name);
            }

            var safe = new List<object>();
            if (plan.Safe.IsValid)
                foreach (Pawn p in all.Where(p => !p.IsColonyMech && !used.Contains(p) && !Fights(p) && Free(p)))
                    if (Send(p, plan.Safe, taken, new Row(), not))
                        safe.Add(p.LabelShort);
            Give(plan.Also, not);
            store.Save();
            return new Row { ["area"] = plan.Area, ["going"] = sent, ["safe"] = safe.Count > 0 ? safe : null, ["notes"] = not.Count > 0 ? not : null, ["withoutPlace"] = spare.Count > 0 && plan.Spots.Count > 0 ? spare.Select(p => (object)p.LabelShort).ToList() : null };
        }

        /// <summary>Who of these stations still has to get to their place.</summary>
        public static List<string> Late(string name)
        {
            Plan plan = Named(name);
            var people = People(Find.CurrentMap);
            return plan.Spots.Select(s => people.FirstOrDefault(p => p.ThingID == s.Id)).Where(p => p != null && Fights(p) && (p.pather?.Moving == true || !p.Drafted)).Concat(people.Where(p => p.Drafted && p.pather?.Moving == true)).Distinct().Select(p => p.LabelShort).ToList();
        }

        [Command("station-end", "stand down: undraft everyone the battle stations called up, and swap areas as the button is set {all?: true undrafts everybody}", "Act")]
        public static object End(Args a)
        {
            store.Need();
            Map m = CurrentMap();
            Plan plan = Here.FirstOrDefault(p => p.Name == on);
            var not = new List<object>();
            // The area first, so nobody walks off to a place they should keep out of.
            if (plan?.After != null)
            {
                Swap(m, plan.After);
                backAt = plan.Hours > 0 ? Find.TickManager.TicksGame + plan.Hours * GenDate.TicksPerHour : 0;
            }
            else
                SwapBack(m);
            var l = m.mapPawns.AllPawnsSpawned.Where(p => p.Drafted && p.drafter != null && (p.IsColonist || p.IsSlaveOfColony || p.IsColonyMech) && (called.Contains(p.ThingID) || Bool(a, "all") == true)).ToList();
            foreach (Pawn p in l)
                p.drafter.Drafted = false;
            called.Clear();
            on = null;
            if (plan != null)
                Give(plan.Then, not);
            store.Save();
            return new Row { ["undrafted"] = l.Select(p => (object)p.LabelShort).ToList(), ["area"] = plan?.After, ["backAfterHours"] = backAt > 0 ? plan.Hours : (object)null, ["notes"] = not.Count > 0 ? not : null };
        }

        [Command("station-remove", "delete battle stations {name}", "Act")]
        public static object Remove(Args a)
        {
            store.Need();
            plans.Remove(Named(Text(a, "name")));
            store.Save();
            return new Row { ["left"] = plans.Count };
        }
    }
}
