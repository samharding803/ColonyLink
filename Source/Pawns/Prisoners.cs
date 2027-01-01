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

    public static partial class AssignCommands
    {
        [Command("prisoner", "a prisoner or slave: mode, resistance, will, chance to break out {id}, or change it {id, mode?: e.g. AttemptRecruit, Convert, Enslave, Release, ReduceResistance, MaintainOnly, Suppress, Emancipate, Execution, also?:{def:true} for extra modes, belief?: name to convert to}", "Act")]
        public static object Prisoner(Args a)
        {
            Pawn p = Kit.Pawn(a);
            if (!p.IsPrisonerOfColony && !p.IsSlaveOfColony)
                throw new ArgumentException(p.LabelShort + " is not your prisoner or slave");
            var modes = DefDatabase<PrisonerInteractionModeDef>.AllDefsListForReading.Where(d => Allowed(p, d)).ToList();
            if (Has(a, "mode"))
            {
                if (p.IsSlaveOfColony)
                    p.guest.slaveInteractionMode = Kit.Def<SlaveInteractionModeDef>(Text(a, "mode"), "slave mode");
                else
                {
                    var d = Kit.Def<PrisonerInteractionModeDef>(Text(a, "mode"), "prisoner mode");
                    if (!modes.Contains(d) || d.isNonExclusiveInteraction)
                        throw new ArgumentException("the game does not offer " + d.defName + "; there are: " + string.Join(", ", modes.Where(x => !x.isNonExclusiveInteraction).Select(x => x.defName)));
                    p.guest.SetExclusiveInteraction(d);
                    if (d == PrisonerInteractionModeDefOf.Convert && p.guest.ideoForConversion == null)
                        p.guest.ideoForConversion = Faction.OfPlayer.ideos?.PrimaryIdeo;
                }
            }

            if (Has(a, "belief"))
                p.guest.ideoForConversion = Find.IdeoManager.IdeosListForReading.FirstOrDefault(i => Kit.Match(Text(a, "belief"), i.name)) ?? throw new ArgumentException("no belief " + Text(a, "belief"));
            if (Has(a, "also"))
                foreach (var x in a["also"] as Args ?? throw new ArgumentException("also is {def:true}"))
                {
                    var d = modes.FirstOrDefault(m => m.isNonExclusiveInteraction && m.defName == x.Key) ?? throw new ArgumentException("no extra mode " + x.Key);
                    p.guest.ToggleNonExclusiveInteraction(d, Convert.ToBoolean(x.Value));
                }

            Row r = PawnCommands.Sheet(p, new HashSet<string> { "bio" });
            if (p.IsPrisonerOfColony)
            {
                r["modes"] = modes.Select(d => (object)(d.defName + (d.isNonExclusiveInteraction ? p.guest.IsInteractionEnabled(d) ? " (extra, on)" : " (extra)" : ""))).ToList();
                r["breakoutEveryDays"] = Kit.Try(() => PrisonBreakUtility.InitiatePrisonBreakMtbDays(p));
            }
            else
                r["modes"] = DefDatabase<SlaveInteractionModeDef>.AllDefsListForReading.Select(d => (object)d.defName).ToList();
            return r;
        }

        static bool Allowed(Pawn p, PrisonerInteractionModeDef d)
        {
            if (!p.guest.Recruitable && d.hideIfNotRecruitable || Find.IdeoManager.classicMode && !d.allowInClassicIdeoMode)
                return false;
            if (d.hideIfNoBloodfeeders && !p.MapHeld.mapPawns.FreeColonistsSpawned.Any(c => c.IsBloodfeeder()))
                return false;
            if (d.hideOnHemogenicPawns && ModsConfig.BiotechActive && p.genes?.HasActiveGene(GeneDefOf.Hemogenic) == true)
                return false;
            return !d.hideIfNotStudiableAsPrisoner && !d.hideIfGrayFleshNotAppeared || ModsConfig.AnomalyActive;
        }

        [Command("banish", "ask the game to banish someone {id}; it opens the usual confirmation window", "Act")]
        public static object Banish(Args a)
        {
            Pawn p = Kit.Pawn(a);
            if (p.Faction != Faction.OfPlayer)
                throw new ArgumentException(p.LabelShort + " is not yours");
            PawnBanishUtility.ShowBanishPawnConfirmationDialog(p);
            return Screens.After();
        }

        [Command("rename", "rename one of your people or animals {id, nick}", "Act")]
        public static object Rename(Args a)
        {
            Pawn p = Kit.Pawn(a);
            if (p.Faction != Faction.OfPlayer)
                throw new ArgumentException(p.LabelShort + " is not yours");
            string n = Text(a, "nick") ?? throw new ArgumentException("missing nick");
            if (n.Length > 16)
                throw new ArgumentException("at most 16 letters");
            p.Name = p.Name is NameTriple t ? new NameTriple(t.First, n, t.Last) : (Name)new NameSingle(n);
            return new Row
            {
                ["name"] = p.Name.ToStringFull
            };
        }
    }
}
