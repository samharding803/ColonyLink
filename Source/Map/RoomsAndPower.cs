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

    public static partial class MapCommands
    {
        [Command("rooms", "indoor rooms: role, size, impressiveness, beauty, cleanliness, wealth, temperature, owners {find?, id?: a room number, x,z?: the room there}", "Read")]
        public static object Rooms(Args a)
        {
            Map m = CurrentMap();
            string find = Text(a, "find");
            var all = m.regionGrid.AllRooms.Where(r => !r.PsychologicallyOutdoors && !r.Fogged && !r.IsDoorway && r.CellCount > 1);
            if (Has(a, "id"))
            {
                int id = Int(a, "id");
                all = all.Where(r => r.ID == id);
            }
            else if (Has(a, "x"))
            {
                Room at = Kit.Cell(a, m).GetRoom(m);
                all = all.Where(r => r == at);
            }

            var stats = new[]
            {
                RoomStatDefOf.Impressiveness,
                RoomStatDefOf.Beauty,
                RoomStatDefOf.Cleanliness,
                RoomStatDefOf.Wealth,
                RoomStatDefOf.Space
            };
            return Kit.Table(new[] { "id", "role", "box", "cells", "impressive", "beauty", "clean", "wealth", "space", "C", "openRoof", "owners" }, all.Where(r => Kit.Match(find, r.GetRoomRoleLabel())).OrderBy(r => r.Role?.defName).Select(r =>
            {
                CellRect b = r.ExtentsClose;
                return new object[]
                {
                    r.ID,
                    r.GetRoomRoleLabel(),
                    b.minX + "," + b.minZ + " to " + b.maxX + "," + b.maxZ,
                    r.CellCount
                }.Concat(stats.Select(s => (object)r.GetStat(s))).Concat(new object[] { r.Temperature, r.OpenRoofCount == 0 ? null : (object)r.OpenRoofCount, string.Join(" ", r.Owners.Select(o => o.LabelShort)) }).ToArray();
            }), 80);
        }

        [Command("power", "each power grid: making, using, stored, days left, what is off or broken", "Read")]
        public static object Power(Args a) => CurrentMap().powerNetManager.AllNetsListForReading.Where(n => n.powerComps.Count + n.batteryComps.Count > 0).Select(n =>
        {
            float make = n.powerComps.Where(c => c.PowerOn && c.PowerOutput > 0).Sum(c => c.PowerOutput), use = -n.powerComps.Where(c => c.PowerOn && c.PowerOutput < 0).Sum(c => c.PowerOutput), have = n.CurrentStoredEnergy();
            return (object)new Row
            {
                ["at"] = Kit.At((n.powerComps.FirstOrDefault()?.parent ?? n.batteryComps[0].parent)),
                ["making"] = make,
                ["using"] = use,
                ["stored"] = have,
                ["canStore"] = n.batteryComps.Sum(b => b.Props.storedEnergyMax),
                ["emptyIn"] = use > make && have > 0 ? Kit.Clock((int)(have / ((use - make) / 60000f))) : null,
                ["sources"] = n.powerComps.Where(c => c.Props.PowerConsumption < 0 || c.PowerOutput > 0).GroupBy(c => c.parent.def.label).Select(g => (object)(g.Count() + " " + g.Key + " " + Mathf.RoundToInt(g.Sum(c => c.PowerOutput)) + "W")).ToList(),
                ["users"] = n.powerComps.Where(c => c.PowerOutput < 0).GroupBy(c => c.parent.def.label).OrderBy(g => g.Sum(c => c.PowerOutput)).Take(15).Select(g => (object)(g.Count() + " " + g.Key + " " + Mathf.RoundToInt(-g.Sum(c => c.PowerOutput)) + "W")).ToList(),
                ["off"] = n.powerComps.Where(c => !c.PowerOn).Select(c => (object)(c.parent.ThingID + " " + Kit.At(c.parent) + (c.parent.TryGetComp<CompBreakdownable>()?.BrokenDown == true ? " broken" : c.parent.TryGetComp<CompFlickable>()?.SwitchIsOn == false ? " switched off" : ""))).Take(30).ToList()
            };
        }).ToList();
    }
}
