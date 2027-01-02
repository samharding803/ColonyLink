using System;

namespace ColonyLink
{
    // Stock on hand, unfinished construction and uncertain incoming yields must
    // stay separate. Delivered units already reduced ThingCountNeeded in-game.
    public sealed class ResourceBudget
    {
        public int Stored { get; private set; }
        public int Reserved { get; private set; }
        public int Loose { get; private set; }
        public int LooseReserved { get; private set; }
        public int Forbidden { get; private set; }
        public int Delivered { get; private set; }
        public int RemainingBuild { get; private set; }
        // Round the combined yield just once, otherwise tiny plants can disappear from the estimate.
        double harvest, mining;
        public int PendingHarvest => checked((int)Math.Floor(harvest));
        public int PendingMining => checked((int)Math.Floor(mining));

        public int Available => Stored - Reserved;
        public int AvailableLoose => Loose - LooseReserved;

        public void Stack(int units, bool stored, bool forbidden, bool reserved)
        {
            if (units <= 0) return;
            checked
            {
                if (forbidden) Forbidden += units;
                else if (stored)
                {
                    Stored += units;
                    if (reserved) Reserved += units;
                }
                else
                {
                    Loose += units;
                    if (reserved) LooseReserved += units;
                }
            }
        }

        public void Construction(int cost, int remaining)
        {
            remaining = Math.Max(0, remaining);
            checked
            {
                RemainingBuild += remaining;
                Delivered += Math.Max(0, cost - remaining);
            }
        }

        public void Harvest(double yield)
        {
            if (yield > 0) harvest += yield;
        }

        public static double MineEstimate(int yield, double chance) =>
            yield <= 0 || !(chance > 0) ? 0 : yield * Math.Min(1, chance);

        public void Mine(int yield, double chance) => mining += MineEstimate(yield, chance);

        public int Shortfall(int additional) => Math.Max(0, checked(RemainingBuild + additional) - Available);
        public int AfterLoose(int additional) => Math.Max(0, Shortfall(additional) - AvailableLoose);
        public int ProjectedGap(int additional) => Math.Max(0, Math.Max(0, AfterLoose(additional) - PendingHarvest) - PendingMining);
    }
}
