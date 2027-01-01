using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    // Equipping, wearing, dropping.
    public static class GearOrders
    {
        static void Order(Pawn p, JobDef d, Thing t, bool queue)
        {
            t.SetForbidden(false, false);
            Job j = JobMaker.MakeJob(d, t);
            j.count = 1;
            if (!p.CanReach(t, PathEndMode.ClosestTouch, Danger.Deadly))
                throw new ArgumentException(p.LabelShort + " cannot get to " + t.LabelShort);
            if (!p.jobs.TryTakeOrderedJob(j, JobTag.Misc, queue))
                throw new InvalidOperationException(p.LabelShort + " cannot do that now");
        }

        [Command("equip", "take up a weapon {id, weapon: thing id, queue?} or several {items:[{id,weapon}]}", "Act")]
        public static object Equip(Args a) => Each(a, "weapon", (p, t, q) =>
        {
            if (!t.def.IsWeapon || !(t is ThingWithComps))
                throw new ArgumentException(t.LabelShort + " is not a weapon");
            if (p.WorkTagIsDisabled(WorkTags.Violent) || t.def.IsRangedWeapon && p.WorkTagIsDisabled(WorkTags.Shooting))
                throw new ArgumentException(p.LabelShort + " refuses that weapon");
            if (!EquipmentUtility.CanEquip(t, p, out string why))
                throw new ArgumentException(Kit.Clean(why));
            Order(p, JobDefOf.Equip, t, q);
        });
        [Command("wear", "put on clothes or armor {id, apparel: thing id, force?: true keeps it on whatever the policy, queue?} or {items:[{id,apparel}]}", "Act")]
        public static object Wear(Args a) => Each(a, "apparel", (p, t, q) =>
        {
            if (!(t is Apparel ap))
                throw new ArgumentException(t.LabelShort + " is not clothing");
            if (!ApparelUtility.HasPartsToWear(p, t.def) || !ap.PawnCanWear(p))
                throw new ArgumentException(p.LabelShort + " cannot wear " + t.LabelShort);
            if (!EquipmentUtility.CanEquip(t, p, out string why))
                throw new ArgumentException(Kit.Clean(why));
            if (p.apparel.WouldReplaceLockedApparel(ap))
                throw new ArgumentException("it would replace something locked");
            Order(p, JobDefOf.Wear, t, q);
        });
        static object Each(Args a, string key, Action<Pawn, Thing, bool> run)
        {
            var list = Has(a, "items") ? Items(a["items"]).Select(o => o as Args ?? throw new ArgumentException("items are objects")).ToList() : new List<Args>
            {
                a
            };
            bool queue = Bool(a, "queue") ?? false;
            var did = new List<object>();
            var no = new Row();
            foreach (Args o in list)
            {
                string who = Text(o, "id");
                try
                {
                    Pawn p = Kit.Commanded(Kit.Pawn(o));
                    Thing t = Kit.Get(Text(o, key));
                    if (!t.Spawned)
                        throw new ArgumentException(t.LabelShort + " is not lying on the map");
                    run(p, t, queue || did.Count > 0 && list.Count(x => Text(x, "id") == who) > 1);
                    did.Add(p.LabelShort + ": " + t.LabelShort);
                }
                catch (ArgumentException e)when (list.Count > 1)
                {
                    no[who ?? "?"] = e.Message;
                }
            }

            return new Row
            {
                ["ordered"] = did,
                ["refused"] = no.Count > 0 ? no : null
            };
        }

        [Command("drop", "take off or put down gear, or drop a carried item {id, item: thing id}", "Act")]
        public static object Drop(Args a)
        {
            Pawn p = Kit.Commanded(Kit.Pawn(a));
            string id = Text(a, "item") ?? throw new ArgumentException("missing item");
            if (p.equipment?.Primary?.ThingID == id)
            {
                p.jobs.TryTakeOrderedJob(JobMaker.MakeJob(JobDefOf.DropEquipment, p.equipment.Primary), JobTag.Misc);
                return new Row
                {
                    ["ordered"] = "drop weapon"
                };
            }

            Apparel w = p.apparel?.WornApparel.FirstOrDefault(x => x.ThingID == id);
            if (w != null)
            {
                if (p.apparel.IsLocked(w))
                    throw new ArgumentException("it is locked on");
                p.jobs.TryTakeOrderedJob(JobMaker.MakeJob(JobDefOf.RemoveApparel, w), JobTag.Misc);
                return new Row
                {
                    ["ordered"] = "take off " + w.LabelShort
                };
            }

            Thing c = p.inventory?.innerContainer.FirstOrDefault(x => x.ThingID == id) ?? throw new ArgumentException(p.LabelShort + " does not have " + id);
            p.inventory.innerContainer.TryDrop(c, p.Position, p.Map, ThingPlaceMode.Near, out Thing _);
            return new Row
            {
                ["dropped"] = c.LabelShort
            };
        }
    }
}
