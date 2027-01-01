using System;

namespace ColonyLink
{
    internal static class SharedOrder
    {
        // Only these handlers implement a dry run. Never treat a caller's flag as proof of safety.
        internal static void Validate(string command, bool preview)
        {
            if (preview && command is not ("build" or "build-area" or "copy-area" or "install" or
                "floor" or "designate" or "harvest-nearest" or "slaughter-set"))
                throw new ArgumentException(command + " does not support preview in multiplayer");
        }
    }
}
