using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    // The program itself: errors, mods, pictures, going to the menu and closing.
    public static class ProgramCommands
    {
        [Command("errors", "warnings and errors in the game log, newest last {last?: default 15, warnings?: true also warnings, trace?: true with details}", "Read", Menu = true)]
        public static object Errors(Args a)
        {
            bool warn = Bool(a, "warnings") ?? false, trace = Bool(a, "trace") ?? false;
            var l = Log.Messages.Where(m => m.type == LogMessageType.Error || warn && m.type == LogMessageType.Warning).ToList();
            return new Row
            {
                ["total"] = l.Count,
                ["list"] = l.Skip(Math.Max(0, l.Count - Mathf.Clamp(Int(a, "last", 15), 1, 100))).Select(m => (object)new Row { ["kind"] = m.type == LogMessageType.Error ? null : "warning", ["text"] = Short(m.text, 400), ["times"] = m.repeats > 1 ? (object)m.repeats : null, ["trace"] = trace ? Short(m.StackTrace, 1500) : null }).ToList()
            };
        }

        static string Short(string s, int n) => s == null ? null : s.Length > n ? s.Substring(0, n) + "…" : s;
        [Command("picture", "a picture of the game window as it is now {}; use it when text is not enough", "Read", Menu = true)]
        public static object Picture(Args a)
        {
            string dir = System.IO.Path.Combine(Link.Folder, "pictures");
            System.IO.Directory.CreateDirectory(dir);
            foreach (string old in System.IO.Directory.GetFiles(dir, "look-*").OrderByDescending(x => x).Skip(4))
                try
                {
                    System.IO.File.Delete(old);
                }
                catch (System.IO.IOException)
                {
                }

            string file = System.IO.Path.Combine(dir, "look-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".png");
            ScreenCapture.CaptureScreenshot(file);
            long size = -1;
            return new Later(() =>
            {
                if (!System.IO.File.Exists(file))
                    return null;
                long n = new System.IO.FileInfo(file).Length;
                if (n == 0 || n != size)
                {
                    size = n;
                    return null;
                } // still being written

                return new Row
                {
                    ["file"] = Smaller(file)
                };
            }, 15)
            {
                Park = true
            };
        }

        // A full-size picture is costly to send, so it is shrunk to at most 1280 wide.
        internal static string Smaller(string file)
        {
            try
            {
                var t = new Texture2D(2, 2);
                if (!t.LoadImage(System.IO.File.ReadAllBytes(file)))
                    return file;
                int k = (t.width + 1279) / 1280;
                Color32[] src = t.GetPixels32();
                int w = t.width / k, h = t.height / k;
                var dst = new Color32[w * h];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int r = 0, g = 0, b = 0;
                        for (int j = 0; j < k; j++)
                            for (int i = 0; i < k; i++)
                            {
                                Color32 c = src[(y * k + j) * t.width + x * k + i];
                                r += c.r;
                                g += c.g;
                                b += c.b;
                            }

                        int n = k * k;
                        dst[y * w + x] = new Color32((byte)(r / n), (byte)(g / n), (byte)(b / n), 255);
                    }

                var o = new Texture2D(w, h);
                o.SetPixels32(dst);
                o.Apply();
                string small = System.IO.Path.ChangeExtension(file, ".jpg");
                System.IO.File.WriteAllBytes(small, ImageConversion.EncodeToJPG(o, 75));
                UnityEngine.Object.Destroy(t);
                UnityEngine.Object.Destroy(o);
                System.IO.File.Delete(file);
                return small;
            }
            catch (Exception e)
            {
                Note.Warn("[Colony Link] picture was not shrunk: " + e.Message);
                return file;
            }
        }

        static int leaveAt = -1;
        static bool close;
        public static void EveryFrame()
        {
            if (leaveAt < 0 || Time.frameCount < leaveAt || LongEventHandler.AnyEventNowOrWaiting)
                return;
            leaveAt = -1;
            if (close)
                Root.Shutdown();
            else
                GenScene.GoToMainMenu();
        }

        [Command("quit", "save and close RimWorld, or go to the main menu {confirm: true, menu?: true, name?: save name outside commitment mode, unsaved?: true throws away what happened since the last save}", "Act", Menu = true)]
        public static object Quit(Args a)
        {
            if (Bool(a, "confirm") != true)
                throw new ArgumentException("add confirm:true if the player asked for this");
            bool menu = Bool(a, "menu") ?? false;
            object saved = null;
            if (Current.ProgramState == ProgramState.Playing)
            {
                if (!Practice.On && (Find.GameInfo.permadeathMode || Bool(a, "unsaved") != true))
                    saved = SaveCommands.Save(a);
            }
            else if (menu)
                throw new InvalidOperationException("the game is at the main menu already");
            close = !menu;
            leaveAt = Time.frameCount + 60;
            return new Row
            {
                ["saved"] = saved != null ? (object)true : null,
                ["next"] = menu ? "main menu" : "closing"
            };
        }

        [Command("select", "select things so the player sees which ones are meant {ids}", "Act", Always = true)]
        public static object Select(Args a)
        {
            var l = Kit.GetMany(Kit.Names(a)).Where(t => t.Spawned && t.Map == Find.CurrentMap).ToList();
            if (l.Count == 0)
                throw new ArgumentException("none of these are on this map");
            Find.Selector.ClearSelection();
            foreach (Thing t in l)
                Find.Selector.Select(t, false);
            return new Row
            {
                ["selected"] = l.Count
            };
        }
    }
}
