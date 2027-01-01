using System;
using System.Collections.Generic;
using System.IO;

namespace ColonyLink
{
    // One small file for each colony, read once when the colony is opened.
    // what: the end of the file name, such as ".goals.json".
    public sealed class Store
    {
        readonly string what;
        readonly Action clear;
        readonly Action<Dictionary<string, object>> read;
        readonly Func<Dictionary<string, object>> write;
        string of;
        int session;
        public Store(string what, Action clear, Action<Dictionary<string, object>> read, Func<Dictionary<string, object>> write)
        {
            this.what = what;
            this.clear = clear;
            this.read = read;
            this.write = write;
        }

        string File => PathOf(of, what);

        public static string PathOf(string colony, string what) => Path.Combine(Link.Folder, "colonies", colony + what);
        public static Dictionary<string, object> ReadFile(string file) => (Dictionary<string, object>)Json.Read(System.IO.File.ReadAllText(file));
        /// <summary>Writes beside the old file first, so a crash never leaves half a file.</summary>
        public static void WriteFile(string file, object data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            System.IO.File.WriteAllText(file + ".new", Json.Write(data));
            System.IO.File.Move(file + ".new", file, true);
        }

        // False when no colony is open.
        public bool Ready()
        {
            string c = Memory.Colony;
            if (c == null)
                return false;
            if (of == c && session == Memory.Session)
                return true;
            of = c;
            session = Memory.Session;
            clear();
            if (!System.IO.File.Exists(File))
                return true;
            try
            {
                read(ReadFile(File));
            }
            catch (Exception e)
            {
                clear();
                Note.Warn("[Colony Link] " + Path.GetFileName(File) + " could not be read: " + e.Message);
                Kit.Try(() =>
                {
                    System.IO.File.Copy(File, File + ".damaged", true);
                    return null;
                });
            }

            return true;
        }

        public void Need()
        {
            if (!Ready())
                throw new InvalidOperationException("no colony is loaded");
        }

        public void Save() => WriteFile(File, write());

        public static List<object> List(Dictionary<string, object> d, string k) => d.TryGetValue(k, out object v) && v is List<object> l ? l : new List<object>();
        public static string Str(Dictionary<string, object> d, string k) => d.TryGetValue(k, out object v) ? v as string : null;
        public static int Int(Dictionary<string, object> d, string k, int or = 0) => d.TryGetValue(k, out object v) && v != null ? (int)Kit.Num(v) : or;
        public static bool Bool(Dictionary<string, object> d, string k) => d.TryGetValue(k, out object v) && v is bool b && b;
    }
}
