using System;
using System.Collections.Generic;
using System.Linq;
using Verse;

namespace ColonyLink
{
    // A room as a drawing on the map. Nothing is ordered until the player says build.
    public sealed class Draft
    {
        public sealed class Part
        {
            public BuildableDef Def;
            public ThingDef Stuff;
            public IntVec3 At; // from the lower left corner of the drawing
            public Rot4 Rot;
            public string Bad; // why the game refuses it here
            public bool There, Rock;
            public Part Copy() => (Part)MemberwiseClone();
        }

        public string Name = "Design";
        public List<Part> Parts = new List<Part>();
        public IntVec3 Origin;
        public int W, H;
        public Map Map;
        public string Stage; // its name in the base plan
        public List<CellRect> From = new List<CellRect>(); // old rooms whose furniture moves in

        public IntVec3 Cell(Part p) => p.At + Origin;
        public static CellRect Covers(BuildableDef d, IntVec3 c, Rot4 rot) => GenAdj.OccupiedRect(c, rot, d.Size);
        public CellRect Rect => new CellRect(Origin.x, Origin.z, W, H);
        public static bool Wall(BuildableDef d) => d is ThingDef t && t.Fillage == FillCategory.Full && t.holdsRoof;
        public static bool Door(BuildableDef d) => d is ThingDef t && t.IsDoor;

        // The corner moves to where the drawing now begins.
        public void Fit()
        {
            if (Parts.Count == 0)
                throw new ArgumentException("the design is empty");
            var r = Parts.Select(p => Covers(p.Def, p.At, p.Rot)).ToList();
            int x = r.Min(q => q.minX), z = r.Min(q => q.minZ);
            W = r.Max(q => q.maxX) - x + 1;
            H = r.Max(q => q.maxZ) - z + 1;
            if (W > 60 || H > 60)
                throw new ArgumentException("a design is at most 60 by 60");
            foreach (Part p in Parts)
                p.At -= new IntVec3(x, 0, z);
            Origin += new IntVec3(x, 0, z);
        }

        // Where a thing of this size must stand to cover just this rectangle.
        public static IntVec3 CenterFor(BuildableDef d, Rot4 rot, CellRect want)
        {
            foreach (IntVec3 c in want.ExpandedBy(1).Cells)
                if (Covers(d, c, rot) == want)
                    return c;
            throw new InvalidOperationException(d.label + " does not fit when turned");
        }

        public void Turn()
        {
            var turned = Parts.Select(p =>
            {
                CellRect r = Covers(p.Def, p.At, p.Rot);
                var to = new CellRect(r.minZ, W - 1 - r.maxX, r.Height, r.Width);
                bool can = !(p.Def is ThingDef t) || t.rotatable;
                Rot4 rot = p.Def is ThingDef && can ? p.Rot.Rotated(RotationDirection.Clockwise) : p.Rot;
                if (!can && r.Width != r.Height)
                    throw new InvalidOperationException(p.Def.label + " cannot be turned");
                return new Part { Def = p.Def, Stuff = p.Stuff, At = CenterFor(p.Def, rot, to), Rot = rot };
            }).ToList();
            Parts = turned;
            Fit();
        }
    }
}
