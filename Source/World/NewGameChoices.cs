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

    // Choices on the new game pages that are pictures or sliders and so cannot be pressed by name.
    public static class NewGameChoices
    {
        const System.Reflection.BindingFlags Any = (System.Reflection.BindingFlags)52;
        static T Page<T>(string what)
            where T : Window => Find.WindowStack.WindowOfType<T>() ?? throw new InvalidOperationException(what + " is chosen on another page; windows shows which one is open");
        static void Set(object page, string field, object v) => page.GetType().GetField(field, Any).SetValue(page, v);
        [Command("new-game-options", "what can be chosen for a new game: scenarios, storytellers, difficulties, world settings", "Read", Menu = true)]
        public static object Options(Args a) => new Row
        {
            ["scenarios"] = ScenarioLister.AllScenarios().Where(s => s.showInUI).Select(s => (object)(s.name + ": " + Kit.Clean(s.summary))).ToList(),
            ["storytellers"] = DefDatabase<StorytellerDef>.AllDefsListForReading.Where(d => d.listVisible).OrderBy(d => d.listOrder).Select(d => (object)(d.label + ": " + Kit.Clean(d.description)?.Split((char)10)[0])).ToList(),
            ["difficulties"] = DefDatabase<DifficultyDef>.AllDefsListForReading.OrderBy(d => d.difficulty).Select(d => (object)(d.label + (d.isCustom ? "" : " (threats " + Kit.Pct(d.threatScale) + "%)"))).ToList(),
            ["world"] = "seed; coverage 0.05, 0.3, 0.5 or 1; rain and population AlmostNone, Little, LittleBitLess, Normal, LittleBitMore, High, VeryHigh; temperature VeryCold, Cold, LittleBitColder, Normal, LittleBitWarmer, Hot, VeryHot; landmarks " + string.Join(", ", Enum.GetNames(typeof(LandmarkDensity))) + "; pollution 0-1; mapSize 200-325"
        };
        [Command("new-game-set", "choose on the open new game page {scenario?} or {storyteller?, difficulty?, commitment?: true = no reloading} or {seed?, coverage?, rain?, temperature?, population?, landmarks?, pollution?, mapSize?}; press Next stays separate", "Act", Menu = true)]
        public static object Choose(Args a)
        {
            if (Current.ProgramState != ProgramState.Entry)
                throw new InvalidOperationException("this only works while a new game is set up");
            var did = new List<object>();
            if (Has(a, "scenario"))
            {
                var p = Page<Page_SelectScenario>("the scenario");
                string n = Text(a, "scenario");
                var s = ScenarioLister.AllScenarios().FirstOrDefault(x => x.showInUI && string.Equals(x.name, n, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException("no scenario " + n);
                Set(p, "curScen", s);
                did.Add(s.name);
            }

            if (Has(a, "storyteller"))
            {
                var p = Page<Page_SelectStoryteller>("the storyteller");
                var d = Kit.Def<StorytellerDef>(Text(a, "storyteller"), "storyteller");
                if (!d.listVisible)
                    throw new ArgumentException("not offered");
                Set(p, "storyteller", d);
                did.Add(d.label);
            }

            if (Has(a, "difficulty"))
            {
                var p = Page<Page_SelectStoryteller>("the difficulty");
                var d = Kit.Def<DifficultyDef>(Text(a, "difficulty"), "difficulty");
                Set(p, "difficulty", d);
                if (!d.isCustom)
                    Set(p, "difficultyValues", new Difficulty(d));
                did.Add(d.label);
            }

            if (Has(a, "commitment"))
            {
                Page<Page_SelectStoryteller>("commitment mode");
                Find.GameInitData.permadeathChosen = true;
                Find.GameInitData.permadeath = Bool(a, "commitment").Value;
                did.Add(Find.GameInitData.permadeath ? "commitment mode" : "reload anytime");
            }

            Window World() => Page<Page_CreateWorldParams>("the world");
            float Part(string k, float lo, float hi)
            {
                double v = Kit.Num(a[k]);
                return (float)v >= lo && (float)v <= hi ? (float)v : throw new ArgumentException(k + " is " + lo + " to " + hi);
            }

            if (Has(a, "seed"))
            {
                Set(World(), "seedString", Text(a, "seed"));
                did.Add("seed");
            }

            if (Has(a, "coverage"))
            {
                float v = Part("coverage", 0.05f, 1f);
                if (!new[]
                {
                    0.05f,
                    0.3f,
                    0.5f,
                    1f
                }.Any(x => Math.Abs(x - v) < 0.001f))
                    throw new ArgumentException("coverage is 0.05, 0.3, 0.5 or 1");
                Set(World(), "planetCoverage", v);
                did.Add("coverage");
            }

            if (Has(a, "rain"))
            {
                Set(World(), "rainfall", Kit.Enumerated<OverallRainfall>(Text(a, "rain")));
                did.Add("rain");
            }

            if (Has(a, "temperature"))
            {
                Set(World(), "temperature", Kit.Enumerated<OverallTemperature>(Text(a, "temperature")));
                did.Add("temperature");
            }

            if (Has(a, "population"))
            {
                Set(World(), "population", Kit.Enumerated<OverallPopulation>(Text(a, "population")));
                did.Add("population");
            }

            if (Has(a, "landmarks"))
            {
                Set(World(), "landmarkDensity", Kit.Enumerated<LandmarkDensity>(Text(a, "landmarks")));
                did.Add("landmarks");
            }

            if (Has(a, "pollution"))
            {
                Set(World(), "pollution", Part("pollution", 0f, 1f));
                did.Add("pollution");
            }

            if (Has(a, "mapSize"))
            {
                int n = Int(a, "mapSize");
                if (!new[]
                {
                    200,
                    225,
                    250,
                    275,
                    300,
                    325
                }.Contains(n))
                    throw new ArgumentException("mapSize is 200, 225, 250, 275, 300 or 325");
                (Find.GameInitData ?? throw new InvalidOperationException("choose a scenario first")).mapSize = n;
                did.Add("map size " + n);
            }

            if (did.Count == 0)
                throw new ArgumentException("nothing to choose was given");
            return Screens.After(new Row { ["chose"] = did });
        }
    }
}
