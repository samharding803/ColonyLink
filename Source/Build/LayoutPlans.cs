using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string,object>;
    using Row = Dictionary<string,object>;

    internal static class LayoutPlans
    {
        static LayoutGeometry Shape(Args a)
        {
            PlanGate.Fields(a,"kind","w","h","wind","x","z");
            if (Has(a,"x") != Has(a,"z")) throw new ArgumentException("supply both x and z for the southwest corner");
            return new LayoutGeometry(Text(a,"kind"), Int(a,"w",5), Int(a,"h",6), Bool(a,"wind")==true);
        }

        static IEnumerable<IntVec3> Corners(Map m, LayoutGeometry shape, Args a)
        {
            if (Has(a,"x")) { yield return Kit.Cell(a,m); yield break; }
            var pawn = m.mapPawns.FreeColonistsSpawned.Where(Kit.Mine).OrderBy(p => p.thingIDNumber).FirstOrDefault();
            var center = pawn?.Position ?? m.Center;
            try { center = FoodPlan.Home(m); } catch (ArgumentException) { }
            var origin = center - new IntVec3(shape.Width/2,0,shape.Height/2);
            foreach (var offset in CellRect.CenteredOn(IntVec3.Zero,4).Cells.OrderBy(c=>c.LengthHorizontalSquared))
                yield return origin + new IntVec3(offset.x*5,0,offset.z*5);
        }

        static bool Empty(Map m, IntVec3 c) => c.InBounds(m) && !c.Fogged(m) && c.Standable(m) &&
            c.GetZone(m)==null && !c.GetThingList(m).Any(t=>t is Blueprint or Frame or Building);

        static bool Open(Map m, LayoutGeometry shape, IntVec3 corner)
        {
            var rect = new CellRect(corner.x,corner.z,shape.Width,shape.Height);
            if (!rect.InBounds(m) || !rect.Cells.All(c=>Empty(m,c))) return false;
            if (!shape.Entries.All(e=>Empty(m,corner+new IntVec3(e.x,0,e.z)))) return false;
            if (!shape.Quad) return true;
            var exhaust = corner + new IntVec3(shape.Width,0,shape.CoolerZ);
            return Empty(m,exhaust) && !exhaust.Roofed(m) && !m.areaManager.BuildRoof[exhaust] &&
                exhaust.GetRoom(m)?.UsesOutdoorTemperature==true;
        }

        static Row Check(Map m, LayoutGeometry shape, IntVec3 corner, out List<object> items)
        {
            items = new List<object>();
            var occupied = new HashSet<IntVec3>();
            var interactions = new List<IntVec3>();
            var paths = new List<HashSet<IntVec3>>();
            var blockers = new HashSet<IntVec3>();
            foreach (var p in shape.Parts)
            {
                var def = Kit.Def<ThingDef>(p.Def,"building");
                var rot = new Rot4(p.Rot);
                var rect = new CellRect(corner.x+p.X,corner.z+p.Z,p.Width,p.Height);
                if (!rect.InBounds(m)) throw new ArgumentException("layout crosses the map edge");
                var at = Draft.CenterFor(def,rot,rect);
                foreach (var c in rect.Cells)
                {
                    if (!occupied.Add(c) || !Empty(m,c)) throw new ArgumentException("blocked footprint");
                    if (def.blockWind || p.Def=="WindTurbine") blockers.Add(c);
                    if (p.Def=="WindTurbine" && (c.Roofed(m) || m.areaManager.BuildRoof[c]))
                        throw new ArgumentException("turbine footprint roofed");
                }
                if (def.hasInteractionCell) interactions.Add(ThingUtility.InteractionCellWhenAt(def,at,rot,m));
                if (p.Def=="WindTurbine")
                    paths.Add(WindTurbineUtility.CalculateWindCells(at,rot,def.Size).ToHashSet());
                var item = new Row { ["def"]=p.Def, ["rot"]=p.Rot, ["x"]=at.x, ["z"]=at.z };
                if (def.MadeFromStuff) item["stuff"]="WoodLog";
                items.Add(item);
            }
            if (interactions.Any(c=>occupied.Contains(c) || !Empty(m,c)))
                throw new ArgumentException("working spot blocked");
            int overlap=0;
            if (shape.Wind)
            {
                overlap=paths[0].Intersect(paths[1]).Count();
                if (overlap==0) throw new ArgumentException("wind paths do not overlap");
                foreach (var c in paths[0].Union(paths[1]))
                    if (!c.InBounds(m) || c.Fogged(m) || c.Roofed(m) || m.areaManager.BuildRoof[c] ||
                        blockers.Contains(c) || c.GetThingList(m).Any(t=>t.def.blockWind ||
                        t.def.entityDefToBuild is ThingDef planned && planned.blockWind))
                        throw new ArgumentException("wind path blocked, roofed or unexplored");
            }
            var preview = (Row)DesignateCommands.Build(new Row { ["items"]=items, ["preview"]=true });
            if (Int(preview,"would")!=items.Count) throw new ArgumentException("one or more placements refused");
            var recipe = new Row { ["kind"]=shape.Quad?"quad":"pair", ["w"]=shape.RoomWidth,
                ["h"]=shape.RoomHeight, ["wind"]=shape.Wind, ["x"]=corner.x, ["z"]=corner.z };
            var cost = preview["cost"] as Row ?? new Row();
            var signature = Json.Write(new object[]{recipe,items.Count,cost.OrderBy(x=>x.Key,StringComparer.Ordinal)
                .Select(x=>new object[]{x.Key,x.Value}).ToList()});
            return new Row { ["layout"]=recipe, ["expected"]=signature, ["count"]=items.Count,
                ["size"]=shape.Width+"x"+shape.Height, ["drawing"]=shape.Drawing(),
                ["cost"]=cost, ["shortages"]=preview["notEnough"], ["builders"]=preview["builders"],
                ["kinds"]=preview["kinds"], ["windOverlap"]=overlap, ["tick"]=Find.TickManager.TicksGame };
        }

        [Command("layout-plan","read-only shared-wall bedroom and store {kind: pair} or four rooms and 1-wide hall {kind: quad, wind?: true for two turbines and wiring}. w?,h? interior 4-9 each, default 5x6. x,z? southwest corner. Use /layout in game chat to request a buildable preview.","Read")]
        static object Preview(Args a)
        {
            var m=CurrentMap();
            var shape=Shape(a);
            int tried=0;
            string why="no open site with clear entrances and exhaust";
            foreach (var corner in Corners(m,shape,a))
            {
                if (!Open(m,shape,corner)) continue;
                try { return Check(m,shape,corner,out _); }
                catch (ArgumentException e)
                {
                    why=e.Message;
                    if (++tried>=8) break;
                }
            }
            throw new ArgumentException("No validated layout. "+why+". Try another southwest corner.");
        }

        // Rebuild only the pinned site, on the synchronized game clock. Never search for a substitute.
        internal static object Place(Args args)
        {
            PlanGate.Fields(args,"layout","expected","issued","requestId");
            if (!args.TryGetValue("layout",out var value) || value is not Args recipe || !Has(recipe,"x")) throw new ArgumentException("missing layout corner");
            var m=CurrentMap();
            if (Coop.Foreign(m)) throw new InvalidOperationException("choose your own map");
            var shape=Shape(recipe);
            var corner=Kit.Cell(recipe,m);
            int issued=Int(args,"issued",-1), now=Find.TickManager.TicksGame;
            if (issued<0 || issued>now || now-issued>PlanGate.Lifetime || !Open(m,shape,corner))
                throw new InvalidOperationException("layout expired or site changed");
            var check=Check(m,shape,corner,out var items);
            if ((string)check["expected"]!=Text(args,"expected"))
                throw new InvalidOperationException("layout or cost changed");
            var result=(Row)DesignateCommands.Build(new Row { ["items"]=items });
            result["verified"]=items.Cast<Row>().Count(it=>Kit.Cell(it,m).GetThingList(m).Any(t=>
                t.Faction==Faction.OfPlayer && t.Position==Kit.Cell(it,m) &&
                (t.def.entityDefToBuild??t.def).defName==Text(it,"def") && t.Rotation.AsInt==Int(it,"rot")));
            bool complete = Int(result,"verified")==items.Count && Int(result,"ordered")==items.Count;
            result["state"] = complete ? "accepted" : "partial";
            result["summary"] = result["verified"] + "/" + items.Count + " layout placements verified. Check construction separately.";
            return result;
        }
    }
}
