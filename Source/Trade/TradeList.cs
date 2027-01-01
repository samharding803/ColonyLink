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

    // What the colony sells and buys whenever someone comes by. It only fills the table; the deal itself is always accepted by hand or on a yes.
    public static class TradeList
    {
        public sealed class Rule
        {
            public string Thing;
            public bool Sell;
            public int Count; // sell down to this many, or buy up to it
            public double Price; // the least to take, or the most to pay; 0 is any
        }

        static readonly List<Rule> rules = new List<Rule>();
        static readonly HashSet<int> told = new HashSet<int>();
        static readonly Store store = new Store(".trade.json", () =>
        {
            rules.Clear();
            told.Clear();
        }, d =>
        {
            foreach (var r in Store.List(d, "rules").Cast<Dictionary<string, object>>())
                rules.Add(new Rule { Thing = Store.Str(r, "thing"), Sell = Store.Bool(r, "sell"), Count = Store.Int(r, "count"), Price = r.TryGetValue("price", out object p) && p != null ? Kit.Num(p) : 0 });
        }, () => new Row { ["rules"] = rules.Select(r => (object)new Row { ["thing"] = r.Thing, ["sell"] = r.Sell, ["count"] = r.Count, ["price"] = r.Price }).ToList() });

        public static bool Any => store.Ready() && rules.Count > 0;
        static ThingDef Def(Rule r) => DefDatabase<ThingDef>.GetNamedSilentFail(r.Thing);
        static string Say(Rule r) => (r.Sell ? "sell all but " + r.Count : "buy up to " + r.Count) + (r.Price > 0 ? (r.Sell ? ", for at least " : ", for at most ") + r.Price : "");

        [Command("trade-list", "what the colony sells and buys whenever a trader comes, with what is spare or short now, and which traders here deal in it", "Read")]
        public static object Show(Args a)
        {
            store.Need();
            Map m = CurrentMap();
            var traders = Kinds(m).ToList();
            return rules.Select(r =>
            {
                ThingDef d = Def(r);
                int have = d == null ? 0 : Kit.Stock(d, m);
                return (object)new Row { ["thing"] = r.Thing, ["rule"] = Say(r), ["have"] = have, [r.Sell ? "spare" : "short"] = Mathf.Max(0, r.Sell ? have - r.Count : r.Count - have), ["tradersNow"] = d == null ? null : traders.Where(t => t.kind.WillTrade(d)).Select(t => (object)t.name).ToList() is List<object> l && l.Count > 0 ? l : null };
            }).ToList();
        }

        [Command("trade-list-set", "add or change what the colony sells or buys with every trader {items:[{thing: item def, sell?: keep this many and sell the rest, or buy?: buy up to this many, price?: least to take or most to pay for one, off?: true removes it}]}; for something made to sell, also set a standing order that makes it", "Act")]
        public static object Set(Args a)
        {
            store.Need();
            var todo = new List<(Rule r, bool off)>();
            foreach (object o in Has(a, "items") ? Items(a["items"]) : throw new ArgumentException("missing items"))
            {
                var i = o as Args ?? throw new ArgumentException("items are objects");
                ThingDef d = Kit.Def<ThingDef>(Text(i, "thing") ?? throw new ArgumentException("missing thing"), "item");
                bool off = Bool(i, "off") ?? false;
                if (!off && Has(i, "sell") == Has(i, "buy"))
                    throw new ArgumentException("give sell or buy for " + d.defName);
                if (d == ThingDefOf.Silver)
                    throw new ArgumentException("silver is what you pay with");
                int n = off ? 0 : Int(i, Has(i, "sell") ? "sell" : "buy");
                double price = Has(i, "price") ? Kit.Num(i["price"]) : 0;
                if (n < 0 || n > 100000 || price < 0)
                    throw new ArgumentException("numbers are 0 or more");
                todo.Add((new Rule { Thing = d.defName, Sell = Has(i, "sell"), Count = n, Price = price }, off));
            }

            foreach (var(r, off) in todo)
            {
                rules.RemoveAll(x => x.Thing == r.Thing);
                if (!off)
                    rules.Add(r);
            }

            told.Clear();
            store.Save();
            return Show(new Row());
        }

        [Command("trade-fill", "put the trade list on the table of the open trade, as far as prices and both sides allow {spend?: silver to keep at least, default 0}; nothing is traded before trade-accept", "Act")]
        public static object Fill(Args a)
        {
            store.Need();
            if (!TradeSession.Active || TradeSession.deal == null)
                throw new InvalidOperationException("no trade is open");
            if (TradeSession.giftMode)
                throw new InvalidOperationException("this is a gift, not a trade");
            TradeDeal d = TradeSession.deal;
            int keep = Int(a, "spend", 0);
            var items = new List<object>();
            var not = new List<object>();
            double silver = d.CurrencyTradeable == null ? 0 : d.CurrencyTradeable.CountHeldBy(Transactor.Colony) - keep, theirs = d.CurrencyTradeable == null ? 0 : d.CurrencyTradeable.CountHeldBy(Transactor.Trader);
            foreach (Rule r in rules.OrderByDescending(r => r.Sell))
            {
                // The same item comes in several rows, by material and quality; the worst is sold and the cheapest bought first.
                var rows = d.AllTradeables.Select((t, n) => (t, n)).Where(x => x.t.HasAnyThing && x.t.ThingDef?.defName == r.Thing && x.t.TraderWillTrade && x.t.Interactive && !x.t.IsCurrency).ToList();
                if (rows.Count == 0)
                    continue;
                int have = rows.Sum(x => x.t.CountHeldBy(Transactor.Colony)), left = r.Sell ? have - r.Count : r.Count - have;
                foreach (var x in rows.OrderBy(x => x.t.BaseMarketValue))
                {
                    if (left <= 0)
                        break;
                    double price = x.t.GetPriceFor(r.Sell ? TradeAction.PlayerSells : TradeAction.PlayerBuys);
                    int n = Mathf.Min(left, x.t.CountHeldBy(r.Sell ? Transactor.Colony : Transactor.Trader));
                    if (n <= 0)
                        continue;
                    if (r.Price > 0 && (r.Sell ? price < r.Price : price > r.Price))
                    {
                        not.Add(Kit.Clean(x.t.Label) + " at " + Math.Round(price, 1));
                        continue;
                    }

                    if (price > 0)
                        n = Mathf.Min(n, (int)Math.Max(0, (r.Sell ? theirs : silver) / price));
                    while (n > 0 && !x.t.CanAdjustTo(r.Sell ? -n : n).Accepted)
                        n--;
                    if (n <= 0)
                        continue;
                    left -= n;
                    silver += (r.Sell ? 1 : -1) * n * price;
                    theirs -= (r.Sell ? 1 : -1) * n * price;
                    items.Add(new Row { ["n"] = x.n, ["count"] = r.Sell ? -n : n });
                }
            }

            if (items.Count == 0)
                throw new InvalidOperationException("nothing on your list fits this trader now" + (not.Count > 0 ? "; the price is not right for " + string.Join(", ", not.Take(4)) : ""));
            var answer = (Row)TradeCommands.Set(new Row { ["items"] = items, ["reset"] = true });
            answer["priceNotRight"] = not.Count > 0 ? not : null;
            return answer;
        }

        static IEnumerable<(int id, string name, TraderKindDef kind)> Kinds(Map m) => m.passingShipManager.passingShips.OfType<TradeShip>().Select(s => (s.GetUniqueLoadID().GetHashCode(), s.FullTitle, s.def)).Concat(m.mapPawns.AllPawnsSpawned.Where(p => p.TraderKind != null && p.CanTradeNow && Kit.Seen(p)).Select(p => (p.thingIDNumber, p.TraderName, p.TraderKind)));

        // Tells once when a trader is here who deals in something on the list.
        public static void Check()
        {
            if (!Any)
                return;
            foreach (Map m in Find.Maps.Where(m => m.IsPlayerHome))
                foreach (var t in Kinds(m).ToList())
                {
                    if (!told.Add(t.id))
                        continue;
                    var sell = new List<string>();
                    var buy = new List<string>();
                    foreach (Rule r in rules)
                    {
                        ThingDef d = Def(r);
                        if (d == null || !t.kind.WillTrade(d))
                            continue;
                        int n = r.Sell ? Kit.Stock(d, m) - r.Count : r.Count - Kit.Stock(d, m);
                        if (n > 0)
                            (r.Sell ? sell : buy).Add(n + " " + d.label);
                    }

                    if (sell.Count + buy.Count > 0)
                        Lookout.Happened("trade " + t.id, 12, false, t.name + " is here" + (sell.Count > 0 ? " and may buy your spare " + string.Join(", ", sell) : "") + (buy.Count > 0 ? (sell.Count > 0 ? "; ask for " : "; ask for ") + string.Join(", ", buy) : "") + ". The trade window has a button that fills in your list.");
                }
        }
    }
}
