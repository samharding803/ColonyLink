using System;
using System.IO;
using System.Runtime.InteropServices;

namespace ColonyLink
{
    // Puts a file where the player can still get it back.
    internal static class RecycleBin
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Operation
        {
            public IntPtr Window;
            public uint Kind;
            public string From, To;
            public ushort Flags;
            [MarshalAs(UnmanagedType.Bool)] public bool Aborted;
            public IntPtr Names;
            public string Title;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
        static extern int SHFileOperation(ref Operation operation);

        const uint Delete = 3;
        // Undo allowed; no questions, progress or error windows, which would open behind the game.
        const ushort Quiet = 0x40 | 0x10 | 0x4 | 0x400;

        public static void Move(string file)
        {
            if (!OperatingSystem.IsWindows())
                throw new InvalidOperationException("this only works on Windows");
            var o = new Operation { Kind = Delete, From = Path.GetFullPath(file) + "\0", Flags = Quiet };
            int code = SHFileOperation(ref o);
            if (code != 0 || o.Aborted || File.Exists(file))
                throw new IOException(Path.GetFileName(file) + " could not be moved to the Recycle Bin" + (code == 0 ? "" : " (Windows error " + code + ")"));
        }
    }
}
