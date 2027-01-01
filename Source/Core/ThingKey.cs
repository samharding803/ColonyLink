using System.Collections.Generic;
using Verse;

namespace ColonyLink
{
    // Shared helpers. Anything the player cannot see (fog, invisible pawns, undiscovered items) is never returned.
    // Finds things by id without building the id text of every thing on the map: the number at the end is compared first.
    public readonly struct ThingKey
    {
        readonly string id;
        readonly long tail; // tail: the last digits of the id, -1 when it does not end in one
        public ThingKey(string id)
        {
            this.id = id;
            tail = -1;
            if (id == null)
                return;
            int start = id.Length;
            while (start > 0 && id.Length - start < 18 && id[start - 1] >= '0' && id[start - 1] <= '9')
                start--;
            if (start < id.Length)
            {
                tail = 0;
                for (int i = start; i < id.Length; i++)
                    tail = tail * 10 + (id[i] - '0');
            }
        }

        public bool Is(Thing t)
        {
            int n = t.thingIDNumber;
            if (n > 0 && tail >= 0)
            {
                long place = 10;
                while (place <= n)
                    place *= 10;
                if (tail % place != n)
                    return false;
            }
            else if (n > 0)
                return !t.def.HasThingIDNumber && t.def.defName == id;
            return t.ThingID == id;
        }

        // Many ids in one walk over the map. Every number an id could end in is known beforehand, so most things are passed over at once.
        public static void Many(List<Thing> all, HashSet<string> ids, Dictionary<string, Thing> found)
        {
            var ends = new HashSet<int>();
            foreach (string id in ids)
            {
                var k = new ThingKey(id);
                if (k.tail < 0)
                {
                    ends.Add(-1);
                    ends.Add(0);
                    continue;
                }

                for (long place = 10;; place *= 10)
                {
                    long n = k.tail % place;
                    if (n <= int.MaxValue)
                        ends.Add((int)n);
                    if (place > k.tail || place > int.MaxValue)
                        break;
                }
            }

            for (int i = 0; i < all.Count && found.Count < ids.Count; i++)
                if (ends.Contains(all[i].thingIDNumber))
                {
                    string id = all[i].ThingID;
                    if (ids.Contains(id) && !found.ContainsKey(id))
                        found.Add(id, all[i]);
                }
        }

        public static Thing In(List<Thing> all, string id)
        {
            var key = new ThingKey(id);
            for (int i = 0; i < all.Count; i++)
                if (key.Is(all[i]))
                    return all[i];
            return null;
        }
    }
}
