using System;
using System.Collections.Generic;
using System.Text;

namespace ColonyLink
{
    // Coordinates are relative to the southwest outer corner. North is positive Z.
    public sealed class LayoutGeometry
    {
        public sealed class Part
        {
            public string Def;
            public int X, Z, Rot, Width, Height;
        }

        public readonly List<Part> Parts = new();
        readonly Dictionary<(int x,int z),char> occupied = new();
        public readonly int Width, Height, CoolerZ, RoomWidth, RoomHeight;
        public readonly bool Quad, Wind;
        public readonly List<(int x,int z)> Entries = new();

        void Add(string def, char mark, int x, int z, int w = 1, int h = 1, int rot = 0)
        {
            for (int i = x; i < x+w; i++)
                for (int j = z; j < z+h; j++)
                    if (!occupied.TryAdd((i,j), mark)) throw new ArgumentException("layout overlap");
            Parts.Add(new Part { Def=def, X=x, Z=z, Rot=rot, Width=w, Height=h });
        }

        public LayoutGeometry(string kind, int w, int h, bool wind)
        {
            if (kind != "pair" && kind != "quad") throw new ArgumentException("choose pair or quad");
            if (w < 4 || w > 9 || h < 4 || h > 9) throw new ArgumentException("room interiors must be 4 to 9 cells per side");
            RoomWidth=w; RoomHeight=h;
            Quad = kind == "quad";
            Wind = wind;
            if (wind && !Quad) throw new ArgumentException("wind option requires quad");
            Width = 2*w + (Quad ? 5 : 3);
            Height = Quad ? 2*h+3 : h+2;
            int east = Width-1, north = Height-1, hall = w+2;
            int mid = (w+1)/2, right = east-mid;
            CoolerZ = (h+1)/2;
            if (Quad)
            {
                foreach (int z in new[] { 0, north }) Add("Door",'+',hall,z);
                foreach (int z in new[] { CoolerZ, CoolerZ+h+1 })
                    foreach (int x in new[] { hall-1,hall+1 }) Add("Door",'+',x,z);
                Entries.Add((hall,-1));
                Entries.Add((hall,Height));
                Add("Cooler",'C',east,CoolerZ,rot:1);
                Add("SimpleResearchBench",'R',mid-1,north-2,3,2);
                Add("Bed",'B',east-1,north-2,1,2);
            }
            else
            {
                foreach (int x in new[] {mid,right})
                {
                    Add("Door",'+',x,0);
                    Entries.Add((x,-1));
                }
                Add("Bed",'B',1,north-2,1,2);
            }
            Add("Shelf",'S',right-1,h,2);
            for (int z=0; z<Height; z++)
                for (int x=0; x<Width; x++)
                {
                    bool wall = x==0 || x==east || z==0 || z==north || x==w+1 ||
                        Quad && (x==hall+1 || z==h+1 && x!=hall);
                    if (wall && !occupied.ContainsKey((x,z))) Add("Wall",'#',x,z);
                }

            if (Wind)
            {
                // Conduit alongside both generator footprints, two cells from the cooler.
                Add("WindTurbine",'T',east+3,CoolerZ,7,2);
                Add("WindTurbine",'T',east+3,CoolerZ+16,7,2,2);
                for (int z=CoolerZ; z<=CoolerZ+16; z++) Add("PowerConduit",'|',east+2,z);
            }
            if (Parts.Count>300) throw new ArgumentException("layout exceeds the build limit");
        }

        public string Drawing()
        {
            var text = new StringBuilder();
            for (int z = Math.Max(Height-1,Wind ? CoolerZ+17 : 0); z>=0; z--)
            {
                if (text.Length>0) text.Append('\n');
                for (int x=0; x<Width+(Wind ? 9 : 0); x++)
                    text.Append(occupied.TryGetValue((x,z),out var c) ? c : x<Width && z<Height ? '.' : ' ');
            }
            return text.ToString();
        }
    }
}
