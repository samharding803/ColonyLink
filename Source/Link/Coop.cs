using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using RimWorld;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;

    // Playing together through the Multiplayer mod. Every player's game must do exactly the same, so an order is not carried out
    // here alone: it is sent to all players, and each game carries it out at the same moment for the faction of the player who gave it.
    // The Multiplayer mod is reached by name, so Colony Link works without it.
    public static class Coop
    {
        // Orders that depend only on the map and on what was asked, never on this player's screen, files or settings.
        static readonly HashSet<string> Shared = new HashSet<string>
        {
            "draft", "move", "attack", "stop", "equip", "wear", "drop",
            "designate", "harvest-nearest", "build", "build-area", "copy-area", "floor", "install",
            "zone-create", "zone-edit", "zone-set", "area-edit", "plan-set",
            "bill-set", "bill-copy", "bill-move", "bill-remove", "storage-set", "storage-link",
            "work-set", "schedule-set", "assign-set", "pawn-set", "policy-set", "owner-set",
            "prisoner", "surgery-set", "slaughter-set", "research-set", "rename"
        };
        // These press the game's own buttons, which the Multiplayer mod shares by itself, just as when the player clicks.
        static readonly HashSet<string> Clicks = new HashSet<string> { "order", "gizmo", "target", "menu-choose" };
        // Notes of this player only; no other game needs to know.
        static readonly HashSet<string> Private = new HashSet<string> { "goal-set" };
        // Your own people may fight on the map of another player; everything else stays off it.
        static readonly HashSet<string> Anywhere = new HashSet<string> { "draft", "move", "attack", "stop" };
        static readonly Dictionary<string, string> Instead = new Dictionary<string, string>
        {
            ["play"] = "the time belongs to all players; ask the player to set the speed",
            ["pause"] = "the time belongs to all players; ask the player to pause",
            ["tick"] = "the time belongs to all players; use wait to follow what happens",
            ["hold"] = "the time belongs to all players; ask the player to pause",
            ["undo"] = "use designate with order cancel on the same cells",
            ["design-build"] = "use build, build-area and floor",
            ["station-go"] = "use draft and move",
            ["weapons-best"] = "use equip for each person",
            ["standing-set"] = "use bill-set with repeat until",
            ["crew-set"] = "use work-set"
        };
        // The Multiplayer mod reads at most 32767 bytes of text.
        const int MostBytes = 30000;

        static object api;
        static PropertyInfo inGame, ready, carrying, own;
        static readonly Dictionary<long, (object result, string error)> answers = new Dictionary<long, (object, string)>();
        static long last;

        /// <summary>Why orders cannot be shared although the Multiplayer mod is on, or null.</summary>
        static string broken;

        /// <summary>True while this game is played together with others.</summary>
        public static bool On => api != null && (bool)inGame.GetValue(api) || broken != null;

        /// <summary>True while an order that was sent to all players is carried out.</summary>
        public static bool Carrying { get; private set; }

        // Called once while the game starts, in the same place in every player's game, as the Multiplayer mod numbers what it shares.
        internal static void Register()
        {
            Type bridge = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Multiplayer.Common.MultiplayerAPIBridge", false)).FirstOrDefault(t => t != null);
            if (bridge == null)
            {
                if (ModsConfig.IsActive("rwmt.multiplayer"))
                    broken = "the Multiplayer mod was not found in the running game";
                return;
            }

            try
            {
                object found = bridge.GetField("Instance", BindingFlags.Static | BindingFlags.Public).GetValue(null);
                PropertyInfo Is(string name) => bridge.GetProperty(name) ?? throw new MissingMemberException(name);
                inGame = Is("IsInMultiplayer");
                ready = Is("InInterface");
                carrying = Is("IsExecutingSyncCommand");
                own = Is("IsExecutingSyncCommandIssuedBySelf");
                MethodInfo register = bridge.GetMethods().Single(m => m.Name == "RegisterSyncMethod" && m.GetParameters()[0].ParameterType == typeof(MethodInfo));
                object method = register.Invoke(found, new object[] { typeof(Coop).GetMethod(nameof(Carry), BindingFlags.Static | BindingFlags.Public), null });
                // Also sends whether the "add to the queue" key was down, so that no game looks at its own keyboard.
                MethodInfo context = register.ReturnType.GetMethod("SetContext");
                context.Invoke(method, new[] { Enum.Parse(context.GetParameters()[0].ParameterType, "QueueOrder_Down") });
                api = found;
                Log.Message("[Colony Link] Orders are shared through the Multiplayer mod.");
            }
            catch (Exception e)
            {
                broken = "this version of the Multiplayer mod works differently";
                Note.Warn("[Colony Link] Orders cannot be shared: " + e);
            }
        }

        /// <summary>The faction of another player, in a game where each has a colony of their own.</summary>
        public static bool Foreign(Faction f) => f != null && f.IsPlayer && f != Faction.OfPlayerSilentFail;
        public static bool Foreign(Map m) => m != null && Foreign(m.ParentFaction);
        public static bool Foreign(Thing t) => t != null && (Foreign(t.Faction) || t is Pawn p && p.IsPrisoner && Foreign(p.HostFaction));

        /// <summary>Stops an order that would touch what belongs to another player.</summary>
        public static void Check(Thing t)
        {
            if (Foreign(t))
                throw new ArgumentException(t.LabelShort + " belongs to another player (" + (Foreign(t.Faction) ? t.Faction : ((Pawn)t).HostFaction).Name + ")");
        }

        /// <summary>The same for a thing and the map it is on.</summary>
        public static void Check(Map m, Thing t)
        {
            Check(t);
            Check(m);
        }

        static void Check(Map m)
        {
            if (Foreign(m))
                throw new InvalidOperationException("this map belongs to another player (" + m.ParentFaction.Name + "); use map-switch to go to your own");
        }

        /// <summary>In words, what orders can be given on this map in multiplayer.</summary>
        internal static string Access()
        {
            string count = Registry.All.Count + " registered commands. ";
            if (broken != null) return count + "Multiplayer read-only: " + broken;
            if (LinkMod.Settings.readOnly) return count + "Look only is on.";
            if (!Watchers.Playing) return count + "Main menu. Colony orders need a loaded game.";
            if (!On) return count + "Single-player orders enabled, subject to game checks.";
            if (Find.CurrentMap == null) return count + "World view. Select your own map to issue orders.";
            var shared = Foreign(Find.CurrentMap) ? Anywhere : Shared;
            return count + "Multiplayer synchronized orders on this map: " + string.Join(", ",shared.OrderBy(s=>s)) +
                ". Orders still require valid targets and faction ownership. " +
                (Foreign(Find.CurrentMap) ? "Other faction's map." : "Game-synced controls: " + string.Join(", ", Clicks.OrderBy(s=>s))) +
                " Other actions may require manual input.";
        }

        internal static string Limits(Map m) => broken != null ? "only look: " + broken : Foreign(m)
            ? "this is the map of another player (" + m.ParentFaction.Name + "): here only " + string.Join(", ", Anywhere) + " for the player's own people; use map-switch for their own map"
            : "look, and give orders for the player's own faction, which go to all players. In multiplayer these do not work: " + string.Join(", ", Instead.Keys) + ", and the trade, caravan, design, stage, station and window commands";

        /// <summary>Sends an order to all players. Null: it concerns only this player and runs here.</summary>
        internal static Later Route(CommandAttribute info, string cmd, Args args)
        {
            if (broken != null && !info.Always)
                throw new InvalidOperationException("Colony Link only looks here: " + broken);
            if (Instead.TryGetValue(cmd, out string hint))
                throw new InvalidOperationException(cmd + " does not work in multiplayer; " + hint);
            SharedOrder.Validate(cmd, Bool(args, "preview") == true);
            if (info.Always || Private.Contains(cmd))
                return null;
            if (Clicks.Contains(cmd))
            {
                Check(Find.CurrentMap);
                return null;
            }

            if (!Shared.Contains(cmd))
                throw new InvalidOperationException(cmd + " does not work in multiplayer, as the other players' games would not follow; the player can do it by hand");
            Map map = CurrentMap();
            if (!Anywhere.Contains(cmd))
                Check(map);
            // Schedule previews on the same map clock as orders, even when factions run at different speeds.
            return Send(map, cmd, args);
        }

        static Later Send(Map map, string cmd, Args args)
        {
            if (!(bool)ready.GetValue(api))
                throw new InvalidOperationException("the game is busy; try again in a moment");
            long n = ++last;
            string order = Json.Write(new Dictionary<string, object> { ["n"] = n, ["cmd"] = cmd, ["args"] = args });
            if (Encoding.UTF8.GetByteCount(order) > MostBytes)
                throw new ArgumentException("too much at once for multiplayer; split it into smaller orders");
            Carry(map, order);
            return new Later(() =>
            {
                if (!answers.Remove(n, out var a))
                    return null;
                return a.error == null ? a.result : throw new InvalidOperationException(a.error);
            }, 20, () => answers.Remove(n));
        }

        /// <summary>Called here it is only sent on; the Multiplayer mod then calls it in every player's game.</summary>
        public static void Carry(Map map, string order)
        {
            if (!(bool)carrying.GetValue(api))
            {
                Note.Warn("[Colony Link] An order was not shared, so it was left out.");
                return;
            }

            bool mine = (bool)own.GetValue(api);
            long n = 0;
            object result = null;
            string error = null;
            Carrying = true;
            try
            {
                var o = (Args)Json.Read(order);
                n = Convert.ToInt64(o["n"]);
                string cmd = (string)o["cmd"];
                var args = (Args)o["args"];
                if (!Shared.Contains(cmd) || map == null || map != CurrentMap())
                    throw new InvalidOperationException("invalid shared order or map context");
                SharedOrder.Validate(cmd, Bool(args, "preview") == true);
                if (!Anywhere.Contains(cmd))
                    Check(map);
                result = Link.Carry(cmd, args, mine);
            }
            catch (Exception e)
            {
                // The same order fails in the same way in every game, so nothing is out of step.
                error = Link.Explain(e, "a shared order");
            }
            finally
            {
                Carrying = false;
            }

            if (mine)
                answers[n] = (result, error);
        }
    }

    [StaticConstructorOnStartup]
    static class CoopStart
    {
        static CoopStart() => Coop.Register();
    }
}
