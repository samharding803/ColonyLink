using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    // Trading. The window opens the usual way: order a person to trade, use the comms console, or visit with a caravan.
    public static class TradeCommands
    {
        static TradeDeal Deal => TradeSession.Active && TradeSession.deal != null ? TradeSession.deal : throw new InvalidOperationException("no trade is open; use order on the trader or the comms console with someone social");

        static object Price(Tradeable t, TradeAction w) => t.IsCurrency || t.IsFavor || !t.TraderWillTrade ? null : Kit.Try(() => Math.Round(t.GetPriceFor(w), 1));
        [Command("traders", "who you could trade with now: people on the map and ships, what kind they are, how long they stay", "Read")]
        public static object Traders(Args a)
        {
            Map m = CurrentMap();
            return new Row
            {
                ["here"] = m.mapPawns.AllPawnsSpawned.Where(p => Kit.Seen(p) && p.CanTradeNow).Select(p => (object)new Row { ["id"] = p.ThingID, ["name"] = p.TraderName, ["kind"] = p.TraderKind?.label, ["at"] = Kit.At(p) }).ToList(),
                ["ships"] = m.passingShipManager.passingShips.Select(s => (object)(s.FullTitle + ", leaves in " + Kit.Clock(s.ticksUntilDeparture))).ToList(),
                ["console"] = m.listerBuildings.AllBuildingsColonistOfClass<Building_CommsConsole>().Select(c => (object)(c.ThingID + (c.CanUseCommsNow ? "" : " (not usable now)"))).ToList(),
                ["bestNegotiator"] = m.mapPawns.FreeColonistsSpawned.Where(p => !p.Downed && !p.WorkTagIsDisabled(WorkTags.Social)).OrderByDescending(p => p.GetStatValue(StatDefOf.TradePriceImprovement)).FirstOrDefault()?.LabelShort
            };
        }

        // What the assistant put on the table. The game forgets it when the window is closed and opened again, or someone presses Reset.
        static readonly Dictionary<string, int> put = new Dictionary<string, int>();
        static string with;
        static List<object> Gone(TradeDeal d) => with != TradeSession.trader.TraderName ? new List<object>() : put.Where(p => d.AllTradeables.Any(t => t.HasAnyThing && t.CountToTransfer == 0 && t.CountHeldBy(p.Value > 0 ? Transactor.Trader : Transactor.Colony) > 0 && Kit.Clean(t.Label) == p.Key)).Select(p => (object)(p.Value + " " + p.Key)).ToList();

        [Command("trade", "the open trade: stock and prices on both sides {find?, chosen?: true only what is on the table, side?: buy|sell}", "Read")]
        public static object Trade(Args a)
        {
            TradeDeal d = Deal;
            d.UpdateCurrencyCount();
            string f = Text(a, "find"), side = Text(a, "side");
            bool chosen = Bool(a, "chosen") ?? false;
            var l = d.AllTradeables;
            var r = Kit.Table(new[] { "n", "name", "yours", "theirs", "buyAt", "sellAt", "trade" }, l.Select((t, i) => (t, i)).Where(x => x.t.HasAnyThing || x.t.IsFavor).Where(x => Kit.Match(f, x.t.Label, x.t.ThingDef?.defName) && (!chosen || x.t.CountToTransfer != 0) && (side != "buy" || x.t.CountHeldBy(Transactor.Trader) > 0) && (side != "sell" || x.t.CountHeldBy(Transactor.Colony) > 0 && x.t.TraderWillTrade)).Select(x => new object[] { x.i, Kit.Clean(x.t.LabelCap), x.t.CountHeldBy(Transactor.Colony), x.t.CountHeldBy(Transactor.Trader), Price(x.t, TradeAction.PlayerBuys), Price(x.t, TradeAction.PlayerSells), x.t.CountToTransfer }), 250);
            Tradeable c = d.CurrencyTradeable;
            r["trader"] = TradeSession.trader.TraderName;
            Pawn speaker = TradeSession.playerNegotiator;
            r["negotiator"] = speaker.LabelShort;
            int talking = Kit.Pct(speaker.health.capacities.GetLevel(PawnCapacityDefOf.Talking)), hearing = Kit.Pct(speaker.health.capacities.GetLevel(PawnCapacityDefOf.Hearing));
            r["negotiatorWarning"] = talking < 95 || hearing < 95 ? "talking " + talking + "%, hearing " + hearing + "%: prices are worse than with a healthy negotiator" : null;
            r["gift"] = TradeSession.giftMode ? (object)true : null;
            r["currency"] = c == null ? null : new Row
            {
                ["yours"] = c.CountHeldBy(Transactor.Colony),
                ["theirs"] = c.CountHeldBy(Transactor.Trader),
                ["youGet"] = c.CountToTransfer
            };
            r["note"] = "trade > 0 buys, < 0 sells";
            var gone = Gone(d);
            r["noLongerOnTable"] = gone.Count > 0 ? gone : null;
            return r;
        }

        [Command("trade-set", "put things on the table {items:[{n or name, count: above 0 buys, below 0 sells}], reset?: true empties it first}; what was there stays there otherwise; the answer is everything on the table now, so check it before trade-accept", "Act")]
        public static object Set(Args a)
        {
            TradeDeal d = Deal;
            if (Bool(a, "reset") == true)
                foreach (Tradeable t in d.AllTradeables)
                    if (!t.IsCurrency && t.CountToTransfer != 0)
                        t.AdjustTo(0);
            var todo = new List<(Tradeable, int)>();
            foreach (object o in Has(a, "items") ? Items(a["items"]) : new List<object>())
            {
                var it = o as Args ?? throw new ArgumentException("items are objects");
                Tradeable t;
                if (Has(it, "n"))
                {
                    int n = Int(it, "n");
                    t = n >= 0 && n < d.AllTradeables.Count ? d.AllTradeables[n] : throw new ArgumentException("no item " + n);
                }
                else
                {
                    string s = Text(it, "name") ?? throw new ArgumentException("missing name");
                    var h = d.AllTradeables.Where(x => x.HasAnyThing && (string.Equals(Kit.Clean(x.Label), s, StringComparison.OrdinalIgnoreCase) || x.ThingDef?.defName == s)).ToList();
                    if (h.Count == 0)
                        h = d.AllTradeables.Where(x => x.HasAnyThing && Kit.Match(s, Kit.Clean(x.Label))).ToList();
                    t = h.Count == 1 ? h[0] : throw new ArgumentException(h.Count == 0 ? "no item " + s : "several items fit " + s + "; use n from trade");
                }

                int c = Int(it, "count");
                if (t.IsCurrency)
                    throw new ArgumentException("money is worked out by itself");
                if (!t.TraderWillTrade || !t.Interactive)
                    throw new ArgumentException("the trader does not deal in " + Kit.Clean(t.Label));
                var ok = t.CanAdjustTo(c);
                if (!ok.Accepted)
                    throw new ArgumentException(Kit.Clean(t.Label) + ": " + c + " is not possible (yours " + t.CountHeldBy(Transactor.Colony) + ", theirs " + t.CountHeldBy(Transactor.Trader) + ")");
                todo.Add((t, c));
            }

            if (Bool(a, "reset") == true || with != TradeSession.trader.TraderName)
                put.Clear();
            with = TradeSession.trader.TraderName;
            foreach (var(t, c)in todo)
            {
                t.AdjustTo(c);
                if (c == 0)
                    put.Remove(Kit.Clean(t.Label));
                else
                    put[Kit.Clean(t.Label)] = c;
            }

            d.UpdateCurrencyCount();
            return Trade(new Row { ["chosen"] = true });
        }

        [Command("trade-accept", "make the deal that is on the table {partial?: true goes on although things you put there are gone, short?: true takes what the trader can pay}; this cannot be undone", "Act")]
        public static object Accept(Args a)
        {
            TradeDeal d = Deal;
            d.UpdateCurrencyCount();
            var what = d.AllTradeables.Where(t => t.CountToTransfer != 0).Select(t => (object)(t.CountToTransfer + " " + Kit.Clean(t.Label))).ToList();
            if (what.Count == 0)
                throw new InvalidOperationException("nothing is on the table");
            var gone = Gone(d);
            if (gone.Count > 0 && Bool(a, "partial") != true)
                throw new InvalidOperationException("no deal was made: these are no longer on the table, because the trade was opened again or changed by hand: " + string.Join(", ", gone) + ". Put them back with trade-set, or add partial:true to leave them out");
            if (!TradeSession.giftMode && !d.DoesTraderHaveEnoughSilver() && Bool(a, "short") != true)
                throw new InvalidOperationException("the trader cannot pay for all of it; sell less, or add short:true to take what they have");
            Pawn who = TradeSession.playerNegotiator;
            if (!d.TryExecute(out bool traded))
                throw new InvalidOperationException("the game refused the deal; see events for the reason");
            if (traded)
            {
                put.Clear();
                who.GetCaravan()?.RecacheInventory();
                Find.WindowStack.WindowOfType<Dialog_Trade>()?.Close(false);
            }

            return Screens.After(new Row { ["traded"] = traded, ["deal"] = what });
        }

        [Command("trade-cancel", "close the trade without buying or selling", "Act")]
        public static object Cancel(Args a)
        {
            put.Clear();
            var w = Find.WindowStack.WindowOfType<Dialog_Trade>();
            if (w != null)
                w.Close();
            else
                TradeSession.Close();
            return null;
        }
    }
}
