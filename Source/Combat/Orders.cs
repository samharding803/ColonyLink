using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    // Fighting: draft, move, shoot, and what the shooting tooltip shows.
    public static partial class CombatCommands
    {
        [Command("draft", "draft or undraft {id or ids or ids:['colonists'], on?: default true, fire?: fire at will true|false}", "Act")]
        public static object Draft(Args a)
        {
            bool on = Bool(a, "on") ?? true;
            var who = Kit.People(a).Select(Kit.Commanded).ToList();
            foreach (Pawn p in who)
                if (p.drafter == null || !p.drafter.ShowDraftGizmo)
                    throw new ArgumentException(p.LabelShort + " cannot be drafted");
            foreach (Pawn p in who)
            {
                p.drafter.Drafted = on;
                if (Has(a, "fire") && on)
                    p.drafter.FireAtWill = Bool(a, "fire").Value;
            }

            return new Row
            {
                [on ? "drafted" : "undrafted"] = who.Where(p => p.Drafted == on).Select(p => (object)p.LabelShort).ToList()
            };
        }

        [Command("move", "send drafted people to exact cells {id, x,z} or {moves:[{id,x,z}], draft?: true drafts them first, near?: true allows the closest free cell, queue?: true walks there after the current order}", "Act")]
        public static object Move(Args a)
        {
            var list = Has(a, "moves") ? Items(a["moves"]).Select(o => o as Args ?? throw new ArgumentException("moves are objects")).ToList() : new List<Args>
            {
                a
            };
            bool draft = Bool(a, "draft") ?? false, near = Bool(a, "near") ?? false;
            var plan = new List<(Pawn p, IntVec3 c)>();
            foreach (Args o in list)
            {
                Pawn p = Kit.Commanded(Kit.Pawn(o));
                IntVec3 want = Kit.Cell(o, p.Map);
                if (!p.Drafted && !draft)
                    throw new ArgumentException(p.LabelShort + " is not drafted; use draft:true");
                IntVec3 c = near ? RCellFinder.BestOrderedGotoDestNear(want, p) : want;
                var ok = FloatMenuOptionProvider_DraftedMove.PawnCanGoto(p, c);
                if (!c.IsValid || !ok.Accepted || !near && !c.Standable(p.Map))
                    throw new ArgumentException(p.LabelShort + " cannot stand at " + want.x + "," + want.z + ": " + (Kit.Report(ok) ?? "blocked"));
                if (plan.Any(x => x.c == c && x.p.Map == p.Map))
                    throw new ArgumentException("two people cannot stand at " + c.x + "," + c.z);
                plan.Add((p, c));
            }

            foreach (var(p, c)in plan)
            {
                if (!p.Drafted)
                    p.drafter.Drafted = true;
                Screens.Queued(Bool(a, "queue") ?? false, () => FloatMenuOptionProvider_DraftedMove.PawnGotoAction(c, p, c));
            }

            return new Row
            {
                ["going"] = plan.ToDictionary(x => x.p.LabelShort, x => Kit.At(x.c))
            };
        }

        [Command("attack", "order an attack {id or ids, target: thing id, melee?: true, sure?: true to attack one of your own}; people who cannot are listed with the reason", "Act")]
        public static object Attack(Args a)
        {
            Thing t = Kit.Get(Text(a, "target"));
            Coop.Check(t);
            bool melee = Bool(a, "melee") ?? false;
            var did = new List<object>();
            var not = new Row();
            if (Kit.Mine(t) && Bool(a, "sure") != true)
                throw new ArgumentException(t.LabelShort + " is yours; add sure:true if the player really wants this");
            foreach (Pawn p in Kit.People(a))
            {
                try
                {
                    Kit.Commanded(p);
                }
                catch (ArgumentException e)
                {
                    not[p.LabelShort] = e.Message;
                    continue;
                }

                if (!p.Drafted)
                {
                    not[p.LabelShort] = "not drafted";
                    continue;
                }

                string why;
                Action act = !melee && FloatMenuUtility.UseRangedAttack(p) ? FloatMenuUtility.GetRangedAttackAction(p, t, out why) : FloatMenuUtility.GetMeleeAttackAction(p, t, out why);
                if (act == null)
                    not[p.LabelShort] = (Kit.Clean(why) ?? "cannot") + (!melee && FloatMenuUtility.GetMeleeAttackAction(p, t, out _) != null ? "; melee:true works" : "");
                else
                {
                    act();
                    did.Add(p.LabelShort);
                }
            }

            if (did.Count == 0)
                throw new ArgumentException("nobody can: " + string.Join("; ", not.Select(x => x.Key + ": " + x.Value)));
            return new Row
            {
                ["attacking"] = did,
                ["cannot"] = not.Count > 0 ? not : null
            };
        }

        [Command("stop", "end what people are doing and clear their queue {id or ids}", "Act")]
        public static object Stop(Args a)
        {
            var who = Kit.People(a).Select(Kit.Commanded).ToList();
            foreach (Pawn p in who)
                if (!p.jobs.IsCurrentJobPlayerInterruptible())
                    throw new ArgumentException(p.LabelShort + " cannot be interrupted now");
            foreach (Pawn p in who)
            {
                p.jobs.ClearQueuedJobs();
                p.jobs.EndCurrentJob(JobCondition.InterruptForced);
            }

            return null;
        }
    }
}
