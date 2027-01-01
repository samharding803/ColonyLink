using System;

namespace ColonyLink
{
    // A result that is ready some frames later.
    public sealed class Later
    {
        public readonly Func<object> Poll;
        public readonly int Seconds;
        public readonly Action Abandon;
        public bool Park; // Park: other requests may run while this one waits
        public Later(Func<object> poll, int seconds = 20, Action abandon = null)
        {
            Poll = poll;
            Seconds = seconds;
            Abandon = abandon;
        }
    }
}
