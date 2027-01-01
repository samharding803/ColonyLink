using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RimWorld;
using Verse;
using static ColonyLink.Arguments;
using static ColonyLink.SettingsCommands;

namespace ColonyLink
{
    // Other options a player has in the Assign, Animals, Zone and policy windows. No cheats: every rule the game's own buttons check is checked here too.
    public static class PlayerCommands
    {
        [Command("pawn-set", "colonist and animal options {ids, hostility?: Ignore|Attack|Flee, selfTend?, master?: pawn id or 'none', followDrafted?, followField?, train?:{Obedience:true}}", "Act")]
        public static object PawnSet(IDictionary<string, object> args)
        {
            Map map = CurrentMap();
            List<Pawn> pawns = Ids(args).Select(id => Mine(map, id) as Pawn ?? throw new ArgumentException(id + " is not a pawn")).ToList();
            HostilityResponseMode? hostility = null;
            string mode = Text(args, "hostility");
            if (mode != null)
            {
                if (!Enum.TryParse(mode, true, out HostilityResponseMode h) || !Enum.IsDefined(typeof(HostilityResponseMode), h))
                    throw new ArgumentException("hostility must be Ignore, Attack or Flee");
                hostility = h;
            }

            bool? selfTend = Bool(args, "selfTend"), drafted = Bool(args, "followDrafted"), field = Bool(args, "followField");
            string masterId = Text(args, "master");
            Pawn master = masterId == null || masterId == "none" ? null : Mine(map, masterId) as Pawn ?? throw new ArgumentException(masterId + " is not a pawn");
            var train = new List<KeyValuePair<TrainableDef, bool>>();
            if (Has(args, "train"))
            {
                var wanted = args["train"] as IDictionary<string, object> ?? throw new ArgumentException("train must be an object");
                foreach (var w in wanted)
                    train.Add(new KeyValuePair<TrainableDef, bool>(DefDatabase<TrainableDef>.GetNamedSilentFail(w.Key) ?? throw new ArgumentException("no training named " + w.Key), Convert.ToBoolean(w.Value, CultureInfo.InvariantCulture)));
            }

            foreach (Pawn p in pawns)
            {
                if ((hostility != null || selfTend != null) && !p.IsColonist)
                    throw new ArgumentException(p.LabelShort + " is not a colonist");
                if (hostility != null && !p.playerSettings.UsesConfigurableHostilityResponse)
                    throw new ArgumentException(p.LabelShort + " has no hostility setting");
                if (hostility == HostilityResponseMode.Attack && p.WorkTagIsDisabled(WorkTags.Violent))
                    throw new ArgumentException(p.LabelShort + " cannot fight");
                if (selfTend == true && p.WorkTypeIsDisabled(WorkTypeDefOf.Doctor))
                    throw new ArgumentException(p.LabelShort + " cannot do doctor work");
                if ((masterId != null || drafted != null || field != null || train.Count > 0) && (!p.IsAnimal || p.training == null))
                    throw new ArgumentException(p.LabelShort + " is not a trainable animal");
                if ((masterId != null || drafted != null || field != null) && !p.training.HasLearned(TrainableDefOf.Obedience))
                    throw new ArgumentException(p.LabelShort + " has not learned to follow a master yet");
                if (master != null && !TrainableUtility.CanBeMaster(master, p, true))
                    throw new ArgumentException(master.LabelShort + " cannot be the master of " + p.LabelShort);
                foreach (var t in train)
                {
                    AcceptanceReport can = p.training.CanAssignToTrain(t.Key);
                    if (t.Value && !can.Accepted)
                        throw new ArgumentException(p.LabelShort + " cannot learn " + t.Key.defName + ": " + can.Reason);
                }
            }

            foreach (Pawn p in pawns)
            {
                if (hostility != null)
                    p.playerSettings.hostilityResponse = hostility.Value;
                if (selfTend != null)
                    p.playerSettings.selfTend = selfTend.Value;
                if (masterId != null)
                    p.playerSettings.Master = master;
                if (drafted != null)
                    p.playerSettings.followDrafted = drafted.Value;
                if (field != null)
                    p.playerSettings.followFieldwork = field.Value;
                foreach (var t in train)
                    p.training.SetWantedRecursive(t.Key, t.Value);
            }

            return pawns.Select(p => (object)new Dictionary<string, object> { ["id"] = p.ThingID, ["name"] = p.LabelShort, ["hostility"] = p.playerSettings.hostilityResponse.ToString(), ["selfTend"] = p.playerSettings.selfTend, ["master"] = p.playerSettings.Master?.ThingID, ["followDrafted"] = p.playerSettings.followDrafted, ["followField"] = p.playerSettings.followFieldwork }).ToList();
        }

        [Command("zone-set", "change a zone or plant pot {id: zone#number or hydroponics id, plant?, sow?, cut?, label?, delete?}", "Act")]
        public static object ZoneSet(IDictionary<string, object> args)
        {
            Map map = CurrentMap();
            string id = Text(args, "id") ?? throw new ArgumentException("missing id");
            Zone zone = null;
            object target;
            if (id.StartsWith("zone@"))
            {
                string[] p = id.Substring(5).Split(',');
                if (p.Length != 2 || !int.TryParse(p[0], out int x) || !int.TryParse(p[1], out int z))
                    throw new ArgumentException("use zone@x,z");
                var cell = new IntVec3(x, 0, z);
                if (!cell.InBounds(map))
                    throw new ArgumentException("cell is off the map: " + cell);
                target = zone = map.zoneManager.ZoneAt(cell) ?? throw new ArgumentException("no zone at " + p[0] + "," + p[1]);
            }
            else
                target = Mine(map, id);
            string plantName = Text(args, "plant"), label = Text(args, "label");
            bool? sow = Bool(args, "sow"), cut = Bool(args, "cut");
            ThingDef plant = null;
            if (plantName != null)
            {
                if (!(target is IPlantToGrowSettable))
                    throw new ArgumentException(id + " does not grow plants");
                plant = Kit.Plant(plantName);
                if (plant?.plant == null)
                    throw new ArgumentException("no plant named " + plantName);
                if (!PlantUtility.CanSowOnGrower(plant, target) || !Command_SetPlantToGrow.IsPlantAvailable(plant, map))
                    throw new ArgumentException(plantName + " cannot be planted there yet");
            }

            if ((sow != null || cut != null) && !(target is Zone_Growing))
                throw new ArgumentException(id + " is not a growing zone");
            if (label != null && (zone == null || label.Length > 40))
                throw new ArgumentException("only zones have a name, of at most 40 letters");
            if (Bool(args, "delete") == true)
            {
                if (zone == null)
                    throw new ArgumentException("only a zone can be deleted here");
                string gone = zone.label;
                zone.Delete(false);
                return new Dictionary<string, object>
                {
                    ["deleted"] = gone
                };
            }

            if (plant != null)
                ((IPlantToGrowSettable)target).SetPlantDefToGrow(plant);
            if (target is Zone_Growing g)
            {
                if (sow != null)
                    g.allowSow = sow.Value;
                if (cut != null)
                    g.allowCut = cut.Value;
            }

            if (label != null)
                zone.label = label;
            var row = new Dictionary<string, object>
            {
                ["id"] = id
            };
            if (zone != null)
            {
                row["label"] = zone.label;
                row["tiles"] = zone.CellCount;
            }

            if (target is IPlantToGrowSettable grower)
                row["plant"] = grower.GetPlantDefToGrow()?.defName;
            if (target is Zone_Growing now)
            {
                row["sow"] = now.allowSow;
                row["cut"] = now.allowCut;
            }

            return row;
        }

        [Command("owner-set", "choose who owns a bed, throne, grave or spot {id, pawns:[pawn ids]}; an empty list clears it", "Act")]
        public static object OwnerSet(IDictionary<string, object> args)
        {
            Map map = CurrentMap();
            Thing thing = Mine(map, Text(args, "id") ?? throw new ArgumentException("missing id"));
            CompAssignableToPawn comp = thing.TryGetComp<CompAssignableToPawn>();
            if (comp == null || !comp.PlayerCanSeeAssignments)
                throw new ArgumentException(thing.LabelShort + " has no owner setting");
            if (!Has(args, "pawns"))
                throw new ArgumentException("missing pawns");
            var wanted = new List<Pawn>();
            foreach (object o in Items(args["pawns"]))
            {
                Pawn p = comp.AssigningCandidates.FirstOrDefault(c => c.ThingID == o?.ToString()) ?? throw new ArgumentException(o + " cannot own this");
                AcceptanceReport can = comp.CanAssignTo(p);
                if (!can.Accepted || comp.IdeoligionForbids(p))
                    throw new ArgumentException(p.LabelShort + " cannot own this: " + can.Reason);
                wanted.Add(p);
            }

            if (wanted.Count > comp.TotalSlots)
                throw new ArgumentException("this has room for " + comp.TotalSlots);
            foreach (Pawn p in comp.AssignedPawnsForReading.ToList())
                if (!wanted.Contains(p))
                    comp.TryUnassignPawn(p);
            foreach (Pawn p in wanted)
                if (!comp.AssignedPawnsForReading.Contains(p))
                    comp.TryAssignPawn(p);
            return new Dictionary<string, object>
            {
                ["id"] = thing.ThingID,
                ["owners"] = comp.AssignedPawnsForReading.Select(p => (object)p.LabelShort).ToList()
            };
        }

        [Command("slaughter-set", "auto-slaughter limits {animal: e.g. Dromedary, total?, males?, youngMales?, females?, youngFemales?, pregnant?, bonded?, preview?: true only lists who would be killed}; -1 means no limit; pauses the game when it marks any animal, but not in multiplayer", "Act")]
        public static object SlaughterSet(IDictionary<string, object> args)
        {
            Map map = CurrentMap();
            string name = Text(args, "animal") ?? throw new ArgumentException("missing animal");
            AutoSlaughterConfig c = map.autoSlaughterManager.configs.FirstOrDefault(x => x.animal.defName == name) ?? throw new ArgumentException("no auto-slaughter setting for " + name);
            foreach (string k in new[]
            {
                "total",
                "males",
                "youngMales",
                "females",
                "youngFemales"
            }

            )
                if (Has(args, k) && (Int(args, k) < -1 || Int(args, k) > 9999))
                    throw new ArgumentException(k + " must be -1 to 9999");
            bool preview = Bool(args, "preview") == true;
            var old = (c.maxTotal, c.maxMales, c.maxMalesYoung, c.maxFemales, c.maxFemalesYoung, c.allowSlaughterPregnant, c.allowSlaughterBonded);
            c.maxTotal = Int(args, "total", c.maxTotal);
            c.maxMales = Int(args, "males", c.maxMales);
            c.maxMalesYoung = Int(args, "youngMales", c.maxMalesYoung);
            c.maxFemales = Int(args, "females", c.maxFemales);
            c.maxFemalesYoung = Int(args, "youngFemales", c.maxFemalesYoung);
            c.allowSlaughterPregnant = Bool(args, "pregnant") ?? c.allowSlaughterPregnant;
            c.allowSlaughterBonded = Bool(args, "bonded") ?? c.allowSlaughterBonded;
            c.uiMaxTotalBuffer = c.uiMaxMalesBuffer = c.uiMaxMalesYoungBuffer = c.uiMaxFemalesBuffer = c.uiMaxFemalesYoungBuffer = null;
            map.autoSlaughterManager.Notify_ConfigChanged();
            List<Pawn> marked = map.autoSlaughterManager.AnimalsToSlaughter.Where(p => p.def == c.animal).ToList();
            var row = new Dictionary<string, object>
            {
                ["animal"] = name,
                ["total"] = c.maxTotal,
                ["males"] = c.maxMales,
                ["youngMales"] = c.maxMalesYoung,
                ["females"] = c.maxFemales,
                ["youngFemales"] = c.maxFemalesYoung,
                ["pregnant"] = c.allowSlaughterPregnant,
                ["bonded"] = c.allowSlaughterBonded,
                ["preview"] = preview ? true : (object)null,
                ["killsNow"] = marked.Select(p => (object)(p.LabelShortCap + ", " + p.gender + ", age " + p.ageTracker.AgeBiologicalYears)).ToList()
            };
            if (preview)
            {
                (c.maxTotal, c.maxMales, c.maxMalesYoung, c.maxFemales, c.maxFemalesYoung, c.allowSlaughterPregnant, c.allowSlaughterBonded) = old;
                map.autoSlaughterManager.Notify_ConfigChanged();
            }
            else if (!Coop.On && marked.Count > 0 && args.Keys.Any(k => k == "total" || k == "males" || k == "youngMales" || k == "females" || k == "youngFemales" || k == "pregnant" || k == "bonded"))
            {
                SaveCommands.Pause(marked.Count + " " + c.animal.label + " marked for slaughter");
                row["paused"] = true;
            }

            return row;
        }

        [Command("policy-set", "create or change a policy {type: apparel|food|drug, name, create?, rename?, default?: new colonists start on it, all?, allow?:[], disallow?:[] (apparel and food), condition?:[min%,max%] (apparel: clothes outside it are taken off and replaced), drugs?:{Beer:{joy?,addiction?,scheduled?,days?,moodBelow?,joyBelow?,carry?}}}; use assign to give it to people", "Act")]
        public static object PolicySet(IDictionary<string, object> args)
        {
            CurrentMap();
            string type = Text(args, "type"), name = Text(args, "name") ?? throw new ArgumentException("missing name"), rename = Text(args, "rename");
            if (name.Length > 40 || rename?.Length > 40)
                throw new ArgumentException("names can have at most 40 letters");
            bool create = Bool(args, "create") == true, makeDefault = Bool(args, "default") == true;
            Game game = Current.Game;
            IEnumerable<Policy> all = type == "apparel" ? game.outfitDatabase.AllOutfits : type == "food" ? game.foodRestrictionDatabase.AllFoodRestrictions : type == "drug" ? (IEnumerable<Policy>)game.drugPolicyDatabase.AllPolicies : throw new ArgumentException("type must be apparel, food or drug");
            Policy policy = all.FirstOrDefault(p => p.label == name);
            if (create ? policy != null : policy == null)
                throw new ArgumentException(create ? "there already is a policy named " + name : "no " + type + " policy named " + name);
            if (rename != null && all.Any(p => p.label == rename))
                throw new ArgumentException("there already is a policy named " + rename);
            Change change = ReadChange(args);
            if (type == "drug" && change.Any)
                throw new ArgumentException("use drugs for a drug policy");
            var drugs = new List<KeyValuePair<ThingDef, IDictionary<string, object>>>();
            if (Has(args, "drugs"))
            {
                if (type != "drug")
                    throw new ArgumentException("drugs is only for a drug policy");
                foreach (var d in args["drugs"] as IDictionary<string, object> ?? throw new ArgumentException("drugs must be an object"))
                {
                    ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(d.Key);
                    if (def == null || !def.IsDrug)
                        throw new ArgumentException("no drug named " + d.Key);
                    var o = d.Value as IDictionary<string, object> ?? throw new ArgumentException(d.Key + " must be an object");
                    Fraction(o, "moodBelow");
                    Fraction(o, "joyBelow");
                    if (Has(o, "days") && (Number(o, "days") < 0.1f || Number(o, "days") > 30f))
                        throw new ArgumentException("days must be 0.1-30");
                    if (Has(o, "carry") && (Int(o, "carry") < 0 || Int(o, "carry") > 15))
                        throw new ArgumentException("carry must be 0-15");
                    drugs.Add(new KeyValuePair<ThingDef, IDictionary<string, object>>(def, o));
                }
            }

            if (create)
            {
                policy = type == "apparel" ? game.outfitDatabase.MakeNewOutfit() : type == "food" ? game.foodRestrictionDatabase.MakeNewFoodRestriction() : (Policy)game.drugPolicyDatabase.MakeNewDrugPolicy();
                policy.label = name;
            }

            if (rename != null)
                policy.label = rename;
            var row = new Dictionary<string, object>
            {
                ["type"] = type,
                ["name"] = policy.label
            };
            if (policy is ApparelPolicy a)
            {
                if (change.Any)
                    Apply(change, a.filter, ApparelFilter(), true);
                if (makeDefault)
                    game.outfitDatabase.SetDefault(a);
                DescribeFilter(row, a.filter, ApparelFilter());
                row["default"] = game.outfitDatabase.DefaultOutfit() == a;
            }
            else if (policy is FoodPolicy f)
            {
                if (change.Any)
                    Apply(change, f.filter, Dialog_ManageFoodPolicies.FoodGlobalFilter, true);
                if (makeDefault)
                    game.foodRestrictionDatabase.SetDefault(f);
                DescribeFilter(row, f.filter, Dialog_ManageFoodPolicies.FoodGlobalFilter);
                row["default"] = game.foodRestrictionDatabase.DefaultFoodRestriction() == f;
            }
            else if (policy is DrugPolicy g)
            {
                foreach (var d in drugs)
                {
                    DrugPolicyEntry e = g[d.Key];
                    e.allowedForJoy = Bool(d.Value, "joy") ?? e.allowedForJoy;
                    e.allowedForAddiction = Bool(d.Value, "addiction") ?? e.allowedForAddiction;
                    e.allowScheduled = Bool(d.Value, "scheduled") ?? e.allowScheduled;
                    if (Has(d.Value, "days"))
                        e.daysFrequency = Number(d.Value, "days");
                    if (Has(d.Value, "moodBelow"))
                        e.onlyIfMoodBelow = Number(d.Value, "moodBelow");
                    if (Has(d.Value, "joyBelow"))
                        e.onlyIfJoyBelow = Number(d.Value, "joyBelow");
                    if (Has(d.Value, "carry"))
                    {
                        e.takeToInventory = Int(d.Value, "carry");
                        e.takeToInventoryTempBuffer = null;
                    }
                }

                if (makeDefault)
                    game.drugPolicyDatabase.SetDefault(g);
                row["default"] = game.drugPolicyDatabase.DefaultDrugPolicy() == g;
                row["drugs"] = Enumerable.Range(0, g.Count).Select(i => g[i]).ToDictionary(e => e.drug.defName, e => (object)new Dictionary<string, object> { ["joy"] = e.allowedForJoy, ["addiction"] = e.allowedForAddiction, ["scheduled"] = e.allowScheduled, ["days"] = e.daysFrequency, ["moodBelow"] = e.onlyIfMoodBelow, ["joyBelow"] = e.onlyIfJoyBelow, ["carry"] = e.takeToInventory });
            }

            return row;
        }

        // The same list the game's own apparel window offers.
        static ThingFilter ApparelFilter()
        {
            var f = new ThingFilter();
            f.SetAllow(ThingCategoryDefOf.Apparel, true, null, null);
            return f;
        }

        static float Number(IDictionary<string, object> a, string k) => Convert.ToSingle(a[k], CultureInfo.InvariantCulture);
        static void Fraction(IDictionary<string, object> a, string k)
        {
            if (Has(a, k) && (Number(a, k) < 0f || Number(a, k) > 1f))
                throw new ArgumentException(k + " must be 0-1");
        }
    }
}
