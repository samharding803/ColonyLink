using System.Linq;
using RimWorld;
using Verse;

namespace ColonyLink
{
    // What the power nets of a map make, use and hold at this moment.
    public readonly struct PowerState
    {
        public readonly float Make, Use, Stored;
        public readonly int Nets, Dark, Deficits; // Dark counts machines that want power but get none.
        public readonly float WorstDeficitRisk;
        public readonly bool Batteries;
        public float Spare => Make - Use;

        PowerState(Map m)
        {
            var nets = m.powerNetManager.AllNetsListForReading.Where(n => n.batteryComps.Count > 0 || n.powerComps.Count > 0).ToList();
            var running = nets.SelectMany(n => n.powerComps).Where(c => c.PowerOn).ToList();
            Nets = nets.Count;
            Deficits = 0;
            WorstDeficitRisk = 0;
            foreach (PowerNet net in nets)
            {
                float gain = net.powerComps.Where(c => c.PowerOn).Sum(c => c.PowerOutput);
                if (gain >= 0) continue;
                Deficits++;
                WorstDeficitRisk = System.Math.Max(WorstDeficitRisk, net.CurrentStoredEnergy() > -gain / 2f ? 10f : 25f);
            }
            Make = running.Where(c => c.PowerOutput > 0f).Sum(c => c.PowerOutput);
            Use = -running.Where(c => c.PowerOutput < 0f).Sum(c => c.PowerOutput);
            Stored = nets.Sum(n => n.CurrentStoredEnergy());
            Dark = nets.Sum(n => n.powerComps.Count(Lookout.Wants));
            Batteries = nets.Any(n => n.batteryComps.Count > 0);
        }

        public static PowerState Of(Map m) => new PowerState(m);
    }
}
