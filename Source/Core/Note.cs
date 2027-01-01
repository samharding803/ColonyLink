using Verse;

namespace ColonyLink
{
    // Writes to the game log. A problem while logging must never stop the link.
    public static class Note
    {
        public static void Warn(string text)
        {
            try
            {
                Log.Warning(text);
            }
            catch
            {
            }
        }

        public static void Once(string text, int key)
        {
            try
            {
                Log.WarningOnce(text, key);
            }
            catch
            {
            }
        }
    }
}
