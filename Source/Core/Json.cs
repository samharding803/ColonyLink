using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace ColonyLink
{
    public static class Json
    {
        public static object Read(string s)
        {
            using JsonDocument d = JsonDocument.Parse(s);
            return Value(d.RootElement);
        }

        static object Value(JsonElement e) => e.ValueKind switch
        {
            JsonValueKind.Object => Obj(e),
            JsonValueKind.Array => e.EnumerateArray().Select(Value).ToList(),
            JsonValueKind.String => e.GetString(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => e.TryGetInt64(out long l) ? l : e.GetDouble(),
            _ => null
        };
        static object Obj(JsonElement e)
        {
            var d = new Dictionary<string, object>();
            foreach (JsonProperty p in e.EnumerateObject())
                d[p.Name] = Value(p.Value);
            return d;
        }

        public static string Write(object o)
        {
            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
                Put(w, o);
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        // Empty values are left out, which keeps answers short.
        static bool Empty(object o) => o == null || o is string s && s.Length == 0;
        static void Put(Utf8JsonWriter w, object o)
        {
            switch (o)
            {
                case null:
                    w.WriteNullValue();
                    break;
                case string s:
                    w.WriteStringValue(Plain(s));
                    break;
                case bool b:
                    w.WriteBooleanValue(b);
                    break;
                case int i:
                    w.WriteNumberValue(i);
                    break;
                case long l:
                    w.WriteNumberValue(l);
                    break;
                case float f:
                    Num(w, f);
                    break;
                case double d:
                    Num(w, d);
                    break;
                case IDictionary<string, object> m:
                    w.WriteStartObject();
                    foreach (var p in m)
                        if (!Empty(p.Value))
                        {
                            w.WritePropertyName(p.Key);
                            Put(w, p.Value);
                        }

                    w.WriteEndObject();
                    break;
                case System.Collections.IDictionary m:
                    w.WriteStartObject();
                    foreach (System.Collections.DictionaryEntry p in m)
                    {
                        w.WritePropertyName(p.Key.ToString());
                        Put(w, p.Value);
                    }

                    w.WriteEndObject();
                    break;
                case System.Collections.IEnumerable e:
                    w.WriteStartArray();
                    foreach (object x in e)
                        Put(w, x);
                    w.WriteEndArray();
                    break;
                default:
                    w.WriteStringValue(o.ToString());
                    break;
            }
        }

        // The game colors text with tags; they only cost tokens. Anything that is not such a tag is kept.
        static readonly System.Text.RegularExpressions.Regex Tags = new System.Text.RegularExpressions.Regex("</?(?:color|b|i|size)(?:=[^<>]*)?>", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        public static string Plain(string s) => s.IndexOf('<') < 0 ? s : Tags.Replace(s, "");
        static void Num(Utf8JsonWriter w, double d)
        {
            if (double.IsNaN(d) || double.IsInfinity(d))
            {
                w.WriteStringValue(double.IsPositiveInfinity(d) ? "unlimited" : "none");
                return;
            }

            d = Math.Round(d, Math.Abs(d) < 10 ? 2 : 1);
            if (d == Math.Floor(d) && Math.Abs(d) < 1e15)
                w.WriteNumberValue((long)d);
            else
                w.WriteNumberValue(d);
        }
    }
}
