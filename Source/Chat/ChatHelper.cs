using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace ColonyLink
{
    // Starts the chat helper (Tools/helper/chat.js) when the player first writes something, and closes it with the game.
    public static class ChatHelper
    {
        static Process running;
        static bool told;
        static volatile string lastProblem;
        public static bool Alive
        {
            get
            {
                try
                {
                    return running != null && !running.HasExited;
                }
                catch (InvalidOperationException)
                {
                    return false;
                }
            }
        }

        static string Node()
        {
            var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nodejs"));
            foreach (string d in dirs.Where(x => x.Trim().Length > 0 && Path.IsPathRooted(x.Trim())))
            {
                string f = Path.Combine(d.Trim(), OperatingSystem.IsWindows() ? "node.exe" : "node");
                if (File.Exists(f))
                    return f;
            }

            return null;
        }

        // Returns what the player should know if it cannot start, or null.
        public static string Start()
        {
            if (Alive)
                return null;
            string node = Node();
            if (node == null)
                return "The chat needs Node.js. Install it from nodejs.org, restart RimWorld and write again.";
            string tools = Path.Combine(LinkMod.Folder, "Tools"), script = Path.Combine(tools, "helper", "chat.js");
            if (!File.Exists(script))
                return "The chat helper is missing from the mod's Tools folder.";
            try
            {
                var i = new ProcessStartInfo(node)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WorkingDirectory = tools
                };
                i.ArgumentList.Add(script);
                i.ArgumentList.Add(Path.Combine(tools, "colony notes.md"));
                i.ArgumentList.Add("--parent");
                i.ArgumentList.Add(Environment.ProcessId.ToString());
                var p = new Process { StartInfo = i };
                p.OutputDataReceived += (o, e) => { };
                p.ErrorDataReceived += (o, e) =>
                {
                    if (!string.IsNullOrWhiteSpace(e.Data))
                        lastProblem = e.Data;
                };
                lastProblem = null;
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                running = p;
                told = false;
                return null;
            }
            catch (Exception e)
            {
                return "The chat helper could not start: " + e.Message;
            }
        }

        // Said once if the helper closed by itself.
        public static string Problem()
        {
            if (running == null || told || Alive)
                return null;
            told = true;
            return "The chat helper stopped" + (lastProblem != null ? ": " + lastProblem : ".") + " Write again to restart it.";
        }

        public static void Stop()
        {
            try
            {
                if (Alive)
                    running.Kill(true);
            }
            catch (Exception)
            {
            }

            running = null;
        }
    }
}
