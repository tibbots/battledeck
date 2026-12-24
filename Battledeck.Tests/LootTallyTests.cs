using Battledeck.Backend.Automation;
using Xunit;

namespace Battledeck.Tests
{
    public class LootTallyTests
    {
        private static readonly LootCount Unread = new(null, true);
        private static readonly LootCount Gone = new(0, false);

        [Fact]
        public void A_swallowed_key_behind_an_unread_badge_does_not_end_a_run_of_one_chest()
        {
            var tally = new LootTally(Chests(1));

            Assert.Equal(LootRound.Progress, tally.Record(Unread));
            Assert.Equal(0, tally.Opened);
            Assert.True(tally.GoesOn);

            Assert.Equal(LootRound.Progress, tally.Record(Gone));
            Assert.Equal(1, tally.Opened);
            Assert.False(tally.GoesOn);
        }

        [Fact]
        public void A_swallowed_key_in_an_unread_round_costs_a_round_and_no_chest()
        {
            var tally = new LootTally(Chests(5));

            foreach (var after in new[] { Chests(4), Unread, Chests(3), Chests(2), Chests(1), Gone })
            {
                Assert.True(tally.GoesOn);
                Assert.Equal(LootRound.Progress, tally.Record(after));
            }

            Assert.Equal(6, tally.Rounds);
            Assert.Equal(5, tally.Opened);
            Assert.False(tally.GoesOn);
        }

        [Fact]
        public void A_number_after_an_unread_round_is_compared_with_the_last_known_one()
        {
            var tally = new LootTally(Chests(10));

            Assert.Equal(LootRound.Progress, tally.Record(Unread));
            Assert.Equal(1, tally.Opened);
            Assert.Equal(LootRound.Progress, tally.Record(Chests(8)));
            Assert.Equal(2, tally.Opened);
        }

        [Fact]
        public void With_every_number_read_the_rounds_end_with_the_chests()
        {
            var tally = new LootTally(Chests(3));

            tally.Record(Chests(2));
            tally.Record(Chests(1));
            Assert.Equal(2, tally.Opened);
            Assert.Equal(3, tally.Ceiling);

            tally.Record(Gone);
            Assert.Equal(3, tally.Opened);
            Assert.False(tally.GoesOn);
        }

        [Fact]
        public void With_no_number_at_all_the_rounds_are_counted()
        {
            var tally = new LootTally(Unread);

            tally.Record(Unread);
            tally.Record(Unread);
            Assert.Equal(2, tally.Opened);

            tally.Record(Gone);
            Assert.Equal(3, tally.Opened);
            Assert.False(tally.GoesOn);
        }

        [Fact]
        public void A_run_without_any_number_ends_and_claims_no_more_than_fit_the_badge()
        {
            var tally = new LootTally(Unread);

            while (tally.GoesOn) tally.Record(Unread);

            Assert.Equal(15, tally.Rounds);
            Assert.Equal(8, tally.Opened);
        }

        [Fact]
        public void The_same_number_after_an_unread_round_is_a_counter_that_does_not_move()
        {
            var tally = new LootTally(Chests(5));

            tally.Record(Unread);
            Assert.Equal(LootRound.Stuck, tally.Record(Chests(5)));

            Assert.Equal(0, tally.Opened);
            Assert.Equal(5, tally.State.Number);
        }

        [Fact]
        public void A_counter_that_cannot_be_found_is_stuck()
        {
            Assert.Equal(LootRound.Stuck, new LootTally(Chests(5)).Record(null));
        }

        [Theory]
        [InlineData(0, 42, LootRound.Progress)]
        [InlineData(0, 41, LootRound.Jumped)]
        [InlineData(1, 40, LootRound.Progress)]
        [InlineData(1, 39, LootRound.Jumped)]
        public void A_drop_may_be_two_for_every_round_since_the_last_number(
            int unreadRounds,
            int now,
            object expected
        )
        {
            var tally = new LootTally(Chests(44));
            for (var i = 0; i < unreadRounds; i++) tally.Record(Unread);

            Assert.Equal(expected, tally.Record(Chests(now)));
        }

        private static LootCount Chests(int number)
        {
            return new LootCount(number, true);
        }
    }
}
