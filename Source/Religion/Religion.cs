using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    // Roles and rituals, started through the game's own ritual window so all of its rules still apply.
    public static class ReligionCommands
    {
        const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.FlattenHierarchy;
        [Command("ideo", "the colony's religion: memes, roles and holders, rituals, wanted buildings with their room rules, relics", "Read")]
        public static object Ideo(IDictionary<string, object> args)
        {
            Map map = CurrentMap();
            Ideo ideo = Main();
            return new Dictionary<string, object>
            {
                ["name"] = ideo.name,
                ["temple"] = ideo.WorshipRoomLabel,
                ["memes"] = ideo.memes.Select(m => (object)m.defName).ToList(),
                ["followers"] = map.mapPawns.FreeColonistsSpawned.Select(p => (object)new Dictionary<string, object> { ["id"] = p.ThingID, ["name"] = p.LabelShort, ["ideo"] = p.Ideo?.name, ["slave"] = p.IsSlave, ["role"] = p.Ideo?.GetRole(p)?.LabelForPawn(p), ["certainty%"] = p.ideo == null ? (object)null : Kit.Pct(p.ideo.Certainty) }).ToList(),
                ["roles"] = ideo.RolesListForReading.Select(r => (object)new Dictionary<string, object> { ["def"] = r.def.defName, ["label"] = r.Label, ["active"] = r.Active, ["holders"] = r.ChosenPawns().Where(p => p != null).Select(p => (object)p.LabelShort).ToList(), ["canHold"] = map.mapPawns.FreeColonistsSpawned.Where(p => !p.IsSlave && p.Ideo == ideo && r.RequirementsMet(p)).Select(p => (object)p.LabelShort).ToList(), ["apparel"] = r.ApparelRequirements == null ? new List<object>() : r.AllApparelRequirementLabels(Gender.Female, null).Cast<object>().ToList() }).ToList(),
                ["rituals"] = ideo.PreceptsListForReading.OfType<Precept_Ritual>().Select(r => (object)new Dictionary<string, object> { ["def"] = r.def.defName, ["label"] = r.Label, ["waiting"] = r.activeObligations?.Count ?? 0 }).ToList(),
                ["buildings"] = ideo.PreceptsListForReading.OfType<Precept_Building>().Select(b => (object)new Dictionary<string, object> { ["thing"] = b.ThingDef?.defName, ["label"] = b.Label, ["wantedFrom"] = b.presenceDemand?.minExpectation?.label, ["present"] = b.presenceDemand?.BuildingPresent(map), ["room"] = b.presenceDemand?.roomRequirements?.Select(q => (object)q.LabelCap(null)).ToList() }).ToList(),
                ["relics"] = ideo.PreceptsListForReading.OfType<Precept_Relic>().Select(r => (object)new Dictionary<string, object> { ["label"] = r.Label, ["thing"] = r.ThingDef?.defName }).ToList()
            };
        }

        [Command("role-set", "give a colonist a religious role with the role change ceremony {pawn, role: name or def from ideo, or 'none' to step down, begin?: false only checks it}; needs a ritual spot, altar or ideogram", "Act")]
        public static object RoleSet(IDictionary<string, object> args)
        {
            Map map = CurrentMap();
            Pawn pawn = Mine(map, Text(args, "pawn") ?? throw new ArgumentException("missing pawn")) as Pawn;
            if (pawn == null || !pawn.IsFreeNonSlaveColonist || pawn.Ideo == null)
                throw new ArgumentException("only a free colonist can hold a role");
            string wanted = Text(args, "role") ?? throw new ArgumentException("missing role");
            Precept_Role now = pawn.Ideo.GetRole(pawn), role = null;
            if (wanted == "none")
            {
                if (now == null)
                    throw new ArgumentException(pawn.LabelShort + " has no role");
            }
            else
            {
                role = pawn.Ideo.RolesListForReading.FirstOrDefault(r => Same(r.def.defName, wanted) || Same(r.Label, wanted) || Same(r.LabelForPawn(pawn), wanted)) ?? throw new ArgumentException("no role " + wanted + "; see ideo");
                if (role == now)
                    throw new ArgumentException(pawn.LabelShort + " already has that role");
                if (!role.Active)
                    throw new ArgumentException(role.Label + " needs more followers first");
                if (!role.RequirementsMet(pawn))
                    throw new ArgumentException(pawn.LabelShort + " does not meet: " + role.GetFirstUnmetRequirement(pawn)?.GetLabel(role));
            }

            var ritual = pawn.Ideo.GetPrecept(PreceptDefOf.RoleChange) as Precept_Ritual ?? throw new InvalidOperationException("this religion has no role change");
            TargetInfo at = ritual.targetFilter.BestTarget(pawn, TargetInfo.Invalid);
            if (!at.IsValid)
                throw new ArgumentException("no usable ritual spot, altar or ideogram that " + pawn.LabelShort + " can reach");
            string stop = ritual.behavior.CanStartRitualNow(at, ritual, pawn, null);
            if (!string.IsNullOrEmpty(stop))
                throw new ArgumentException(stop);
            NoOpenRitual();
            var dialog = ritual.GetRitualBeginWindow(at, null, null, null, null, pawn) as Dialog_BeginRitual ?? throw new InvalidOperationException("the game did not open the ritual");
            Find.WindowStack.Add(dialog);
            return Finish(dialog, args, a =>
            {
                RitualRole changer = a.AllRolesForReading.OfType<RitualRoleIdeoRoleChanger>().FirstOrDefault() ?? throw new InvalidOperationException("the ceremony has no role changer");
                Put(a, changer, pawn);
                dialog.SetRoleToChangeTo(role);
                if (a.RoleChangeSelection != role)
                    throw new InvalidOperationException("the game did not accept the role");
            });
        }

        [Command("ritual", "start a ritual {ritual: name or def from ideo, at: thing id such as a ritual spot, parts?:{part: pawn id}, begin?: false only checks it}; the answer lists the parts", "Act")]
        public static object Ritual(IDictionary<string, object> args)
        {
            Map map = CurrentMap();
            string name = Text(args, "ritual") ?? throw new ArgumentException("missing ritual");
            Thing at = Mine(map, Text(args, "at") ?? throw new ArgumentException("missing at"));
            var parts = new List<KeyValuePair<string, Pawn>>();
            if (Has(args, "parts"))
                foreach (var p in args["parts"] as IDictionary<string, object> ?? throw new ArgumentException("parts must be an object"))
                    parts.Add(new KeyValuePair<string, Pawn>(p.Key, map.mapPawns.AllPawnsSpawned.FirstOrDefault(x => x.ThingID == p.Value?.ToString() && !x.Position.Fogged(map)) ?? throw new ArgumentException("no pawn " + p.Value)));
            Precept_Ritual ritual = Find.FactionManager.OfPlayer.ideos.AllIdeos.SelectMany(i => i.PreceptsListForReading).OfType<Precept_Ritual>().FirstOrDefault(r => Same(r.def.defName, name) || Same(r.Label, name)) ?? throw new ArgumentException("no ritual " + name + "; see ideo");
            if (ritual.def == PreceptDefOf.RoleChange)
                throw new ArgumentException("use role-set for a role change");
            Command_Ritual button = ritual.GetGizmoFor(at).OfType<Command_Ritual>().FirstOrDefault() ?? throw new ArgumentException(ritual.Label + " cannot be held at " + at.LabelShort);
            typeof(Command_Ritual).GetMethod("ValidateDisabledState", Hidden)?.Invoke(button, null);
            if (button.Disabled)
                throw new ArgumentException(button.disabledReason ?? "the ritual cannot start now");
            NoOpenRitual();
            var obligation = typeof(Command_Ritual).GetField("obligation", Hidden)?.GetValue(button) as RitualObligation;
            var forced = typeof(Command_Ritual).GetField("forcedForRole", Hidden)?.GetValue(button) as Dictionary<string, Pawn>;
            ritual.ShowRitualBeginWindow(at, obligation, null, forced);
            Dialog_BeginRitual dialog = Find.WindowStack.Windows.OfType<Dialog_BeginRitual>().LastOrDefault() ?? throw new InvalidOperationException("the game did not open the ritual");
            return Finish(dialog, args, a =>
            {
                foreach (var p in parts)
                {
                    RitualRole part = a.AllRolesForReading.FirstOrDefault(r => Same(r.id, p.Key) || Same(r.Label.Resolve(), p.Key)) ?? throw new ArgumentException("no part " + p.Key + "; parts: " + string.Join(", ", a.AllRolesForReading.Select(r => r.id)));
                    Put(a, part, p.Value);
                }
            });
        }

        static object Finish(Dialog_BeginRitual dialog, IDictionary<string, object> args, Action<RitualRoleAssignments> prepare)
        {
            bool started = false;
            try
            {
                var a = typeof(Dialog_BeginRitual).GetField("assignments", Hidden)?.GetValue(dialog) as RitualRoleAssignments ?? throw new InvalidOperationException("cannot read the ritual window");
                prepare(a);
                var issues = ((IEnumerable<string>)typeof(Dialog_BeginRitual).GetMethod("BlockingIssues", Hidden).Invoke(dialog, null)).ToList();
                var row = new Dictionary<string, object>
                {
                    ["ritual"] = a.Ritual.Label,
                    ["parts"] = a.AllRolesForReading.Select(r => (object)new Dictionary<string, object> { ["part"] = r.id, ["label"] = r.Label.Resolve(), ["required"] = r.required, ["pawns"] = a.AssignedPawns(r).Select(p => (object)p.LabelShort).ToList() }).ToList(),
                    ["watching"] = a.SpectatorsForReading.Select(p => (object)p.LabelShort).ToList(),
                    ["problems"] = issues.Cast<object>().ToList()
                };
                bool begin = Bool(args, "begin") != false;
                if (begin && issues.Count > 0)
                    throw new ArgumentException("the ritual cannot start: " + string.Join("; ", issues));
                if (begin)
                {
                    int before = Find.WindowStack.Windows.OfType<Dialog_MessageBox>().Count();
                    dialog.OnAcceptKeyPressed();
                    bool asks = Find.WindowStack.Windows.OfType<Dialog_MessageBox>().Count() > before;
                    started = asks || !Find.WindowStack.Windows.Contains(dialog);
                    if (!started)
                        throw new InvalidOperationException("the game did not start the ritual");
                    row["started"] = !asks;
                    if (asks)
                        row["asks"] = "the game wants a confirmation; see windows, then use window";
                }

                return row;
            }
            finally
            {
                if (!started)
                    dialog.Close(false);
            }
        }

        static void Put(RitualRoleAssignments a, RitualRole part, Pawn pawn)
        {
            if (a.RoleForPawn(pawn, true) == part)
                return;
            string why = a.PawnNotAssignableReason(pawn, part);
            if (!string.IsNullOrEmpty(why))
                throw new ArgumentException(why);
            if (part.maxCount > 0)
                foreach (Pawn old in a.AssignedPawns(part).ToList())
                    if (a.AssignedPawns(part).Count() >= part.maxCount && !a.Forced(old))
                    {
                        a.TryUnassignAnyRole(old);
                        if (a.CanEverSpectate(old))
                            a.TryAssignSpectate(old, null);
                    }

            if (!a.TryAssign(pawn, part, out _))
                throw new ArgumentException(pawn.LabelShort + " cannot take the part " + part.id);
        }

        static Ideo Main() => Find.FactionManager?.OfPlayer?.ideos?.PrimaryIdeo ?? throw new InvalidOperationException("the colony has no religion");
        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        static void NoOpenRitual()
        {
            if (Find.WindowStack.Windows.OfType<Dialog_BeginLordJob>().Any())
                throw new InvalidOperationException("a ritual window is already open");
        }
    }
}
