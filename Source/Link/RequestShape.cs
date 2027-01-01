using System;
using System.Collections.Generic;
using System.Linq;

namespace ColonyLink
{
    // Validate the entire envelope before enqueuing anything, including the last item of a batch.
    internal static class RequestShape
    {
        public static void Check(Dictionary<string, object> input, bool nested = false)
        {
            bool batch = !nested && input.ContainsKey("cmds");
            foreach (string field in input.Keys)
            {
                if (!nested && (field == "scope" || field == "lookOnly" || field == "noNews" || field == "stopOnError"))
                {
                    if (field == "scope")
                    {
                        if (!(input[field] is string scope) || string.IsNullOrWhiteSpace(scope) || scope.Length > 256)
                            throw new ArgumentException("scope must be a non-empty string up to 256 characters");
                    }
                    else if (!(input[field] is bool))
                        throw new ArgumentException(field + " must be true or false");
                    continue;
                }
                if (batch ? field != "cmds" : field != "cmd" && field != "args")
                    throw new ArgumentException("unexpected field " + field + "; use cmd and args, or cmds:[{cmd,args}]");
            }
            if (batch) return;
            if (!input.TryGetValue("cmd", out object c) || !(c is string cmd) || string.IsNullOrWhiteSpace(cmd))
                throw new ArgumentException("missing command name");
            if (!input.TryGetValue("args", out object a)) return;
            if (!(a is Dictionary<string, object> args))
                throw new ArgumentException("args must be an object");
            if (args.TryGetValue("requestId", out object key) &&
                (!(key is string id) || id.Length == 0 || id.Length > 64 ||
                 id.Any(x => !(x >= 'a' && x <= 'z' || x >= 'A' && x <= 'Z' || x >= '0' && x <= '9' || x == '-' || x == '_'))))
                throw new ArgumentException("requestId must be 1-64 ASCII letters, digits, - or _");
            if (args.TryGetValue("preview", out object p) && !(p is bool))
                throw new ArgumentException("preview must be true or false");
        }

        public static void RequireNew(string id, IEnumerable<string> used)
        {
            if (used.Contains(id))
                throw new InvalidOperationException("requestId already used; no repeat. Check order-status with receipt " + id);
        }

        internal static bool Fresh(string scope, string current, int tick, int now, int lifetime) =>
            scope == current && now >= tick && now - tick <= lifetime;

        public static void CheckScope(string requested, string current)
        {
            if (requested != null && requested != current)
                throw new InvalidOperationException("the colony or map changed; get fresh context before continuing");
        }
    }
}
