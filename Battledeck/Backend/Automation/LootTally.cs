namespace Battledeck.Backend.Automation
{
    internal enum LootRound
    {
        Progress,
        Stuck,
        Jumped
    }

    /// <summary>
    ///     The bookkeeping of one <see cref="LootOpener" /> run. Rounds and opened chests are two
    ///     numbers: an unread badge hides whether the game swallowed the key.
    /// </summary>
    internal sealed class LootTally
    {
        /// <summary>Only a lone digit goes unread, see <see cref="HeaderReader" />.</summary>
        private const int HighestUnread = 9;

        /// <summary>Room for swallowed keys that no number gave away.</summary>
        private const int UnreadSlack = 6;

        private readonly int? _start;
        private int _openedAtLastKnown;
        private int _roundsSinceKnown;
        private bool _sawUnread;

        public LootTally(LootCount start)
        {
            State = start;
            _start = start.Number;
            LastKnown = start.Number;
            _sawUnread = start.Number == null;
        }

        public LootCount State { get; private set; }

        public int? LastKnown { get; private set; }

        public int Rounds { get; private set; }

        public int Ceiling => (_start ?? HighestUnread) + (_sawUnread ? UnreadSlack : 0);

        public bool GoesOn => State.AnyLeft && Rounds < Ceiling;

        /// <summary>
        ///     Exact at every read number. In between one per round, but a badge that is still
        ///     there means at least one chest is left.
        /// </summary>
        public int Opened => _openedAtLastKnown + Assumed(1);

        public bool Moved(LootCount now)
        {
            return LootOpener.Moved(new LootCount(LastKnown, true), now);
        }

        /// <summary>Books one round. <c>null</c> means the counter could not be found at all.</summary>
        public LootRound Record(LootCount? after)
        {
            if (after == null) return LootRound.Stuck;

            if (!Moved(after))
            {
                // The old number standing there again takes back what unread rounds assumed.
                if (after.Number == LastKnown)
                {
                    _roundsSinceKnown = 0;
                    State = after;
                }

                return LootRound.Stuck;
            }

            // A round opens one chest, two if the retry carries one along. More is a misread.
            if (LastKnown - after.Number > LootOpener.Attempts * (_roundsSinceKnown + 1))
                return LootRound.Jumped;

            Rounds++;
            _roundsSinceKnown++;
            State = after;

            if (after.Number is { } now)
            {
                _openedAtLastKnown += LastKnown - now ?? Assumed(now);
                LastKnown = now;
                _roundsSinceKnown = 0;
            }
            else
            {
                _sawUnread = true;
            }

            return LootRound.Progress;
        }

        private int Assumed(int left)
        {
            return Math.Clamp(_roundsSinceKnown, 0, Math.Max(0, (LastKnown ?? HighestUnread) - left));
        }
    }
}
