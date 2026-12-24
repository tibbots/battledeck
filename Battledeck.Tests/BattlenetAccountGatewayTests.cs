using System.ComponentModel;
using System.IO;
using System.Linq;
using Battledeck.Backend.Entity;
using Battledeck.Backend.Gateway;
using Battledeck.UI.MVVM;
using Xunit;

namespace Battledeck.Tests
{
    /// <summary>
    ///     The account list through a full write and read.
    ///     <para>
    ///         <b>The failure this is aimed at does not throw.</b> If YamlDotNet writes a
    ///         field it then does not recognise on reading, nothing goes wrong visibly - the
    ///         value is simply gone, and an empty list looks exactly like one that was never
    ///         read. Until it was deleted, a <c>VerifyMigration</c> guarded that at run time
    ///         for the one migration that existed. As a test it costs nothing and covers
    ///         every change to the entity, not one migration.
    ///     </para>
    ///     <para>
    ///         Every case gets a folder of its own. The gateway rewrites the whole file on
    ///         every mutation and holds no lock, so two cases sharing a folder would be a
    ///         coin flip.
    ///     </para>
    /// </summary>
    public class BattlenetAccountGatewayTests
    {
        [Fact]
        public void An_account_survives_a_write_and_a_read()
        {
            var folder = FreshFolder();

            var written = Account("smurf@example.com");
            written.SetRegions(Games.Hots, [BattlenetRegion.Europe, BattlenetRegion.Americas]);
            written.SetRegions(Games.Overwatch, [BattlenetRegion.Europe]);

            var europe = written.HotsFor(BattlenetRegion.Europe);
            europe.Tier = HotsRankTier.Platinum;
            europe.Division = 2;
            europe.RankPoints = 328;
            europe.RankPointsMax = 1000;
            europe.Heroes = ["tracer", "muradin"];
            europe.Gold = 12480;
            europe.LootChests = 6;

            new BattlenetAccountGateway(folder).AddOrUpdate(written);

            // A SECOND gateway, not a Reload on the first: reading back through the same
            // instance would be answered out of the list it still holds in memory, and the
            // file - the thing under test - would never be touched.
            var read = Assert.Single(new BattlenetAccountGateway(folder).BattlenetAccounts);

            Assert.Equal("smurf@example.com", read.Email);
            Assert.Equal(new[] { BattlenetRegion.Europe, BattlenetRegion.Americas },
                read.RegionsFor(Games.Hots));
            Assert.Equal(new[] { BattlenetRegion.Europe }, read.RegionsFor(Games.Overwatch));

            var back = read.HotsFor(BattlenetRegion.Europe);
            Assert.Equal(HotsRankTier.Platinum, back.Tier);
            Assert.Equal(2, back.Division);
            Assert.Equal(328, back.RankPoints);
            Assert.Equal(1000, back.RankPointsMax);
            Assert.Equal(new[] { "muradin", "tracer" }, back.Heroes.Order());
            Assert.Equal(12480, back.Gold);
            Assert.Equal(6, back.LootChests);

            // The other region was never touched, so it must not have appeared out of the
            // round trip - "played there" and "has something in it" are two different things.
            Assert.Null(read.HotsIn(BattlenetRegion.Americas));
        }

        /// <summary>
        ///     The point of the folder being a constructor argument: two gateways in one
        ///     process work on two files. Before that it was a static resolved once, and this
        ///     test could not be written at all.
        /// </summary>
        [Fact]
        public void Two_gateways_on_different_folders_do_not_see_each_other()
        {
            var here = FreshFolder();
            var there = FreshFolder();

            new BattlenetAccountGateway(here).AddOrUpdate(Mail("here@example.com"));
            new BattlenetAccountGateway(there).AddOrUpdate(Mail("there@example.com"));

            Assert.Equal("here@example.com",
                Assert.Single(new BattlenetAccountGateway(here).BattlenetAccounts).Email);
            Assert.Equal("there@example.com",
                Assert.Single(new BattlenetAccountGateway(there).BattlenetAccounts).Email);
        }

        /// <summary>
        ///     An account with no game in any region has no row - and could then never be
        ///     repaired by hand either, because the edit button sits in the row that does not
        ///     exist. A hand-edited file is how it happens.
        /// </summary>
        [Fact]
        public void An_account_without_a_region_is_repaired_on_read()
        {
            var folder = FreshFolder();
            File.WriteAllText(Path.Combine(folder, "data.yaml"),
                """
                - name: ORPHAN
                  discriminator: '1234'
                  email: orphan@example.com
                  password: whatever
                  notes: ''
                  latestInteractionAt: 2026-08-21T19:40:00
                  inactive: false
                """);

            var read = Assert.Single(new BattlenetAccountGateway(folder).BattlenetAccounts);

            Assert.Equal(new[] { BattlenetRegion.Europe }, read.RegionsFor(Games.Hots));

            // Repaired in memory and NOT written back: a start that rewrites the file it was
            // only asked to read changes data nobody asked it to change. The next edit to
            // that account saves it anyway.
            Assert.DoesNotContain("regionsByGame",
                File.ReadAllText(Path.Combine(folder, "data.yaml")));
        }

        /// <summary>
        ///     The demo accounts the README images are taken against, read through the real
        ///     gateway.
        ///     <para>
        ///         <b>Where it would otherwise fail is expensive.</b> `tools/demo-data.yaml` is
        ///         generated by `tools/gen-demo-data.py` and used by `tools/test-home.ps1`; the
        ///         moment it no longer loads, that shows up as an app that will not start in
        ///         the middle of a capture run - with the real account list already moved
        ///         aside. Thirteen accounts, because a file that parses to nothing also parses.
        ///     </para>
        /// </summary>
        [Fact]
        public void The_demo_accounts_load()
        {
            var folder = FreshFolder();
            File.Copy("demo-data.yaml", Path.Combine(folder, "data.yaml"));

            var accounts = new BattlenetAccountGateway(folder).BattlenetAccounts;

            Assert.Equal(13, accounts.Count);
            Assert.All(accounts, account => Assert.EndsWith("@example.com", account.Email));
        }

        [Fact]
        public void The_written_file_says_which_layout_it_is_in()
        {
            var folder = FreshFolder();

            new BattlenetAccountGateway(folder).AddOrUpdate(Mail("smurf@example.com"));

            var written = File.ReadAllText(Path.Combine(folder, "data.yaml"));
            Assert.StartsWith($"schemaVersion: {BattlenetAccountGateway.CurrentSchema}", written);
            Assert.Contains("accounts:", written);
        }

        /// <summary>
        ///     The layout before 1.3.0: a bare sequence, no version in front of it. Every
        ///     installation up to that release has one, and it has to be read without a word
        ///     from the human.
        /// </summary>
        [Fact]
        public void A_file_of_the_older_layout_is_read_and_upgraded_by_the_next_save()
        {
            var folder = FreshFolder();
            File.WriteAllText(Path.Combine(folder, "data.yaml"),
                """
                # A comment before the first item, as the demo data has one.
                - name: OLDTIMER
                  discriminator: '1234'
                  email: oldtimer@example.com
                  password: whatever
                  notes: ''
                  latestInteractionAt: 2026-08-21T19:40:00
                  inactive: false
                """);

            var gateway = new BattlenetAccountGateway(folder);
            Assert.Equal("oldtimer@example.com", Assert.Single(gateway.BattlenetAccounts).Email);

            // Reading leaves the file alone; the upgrade rides along with the next change.
            Assert.StartsWith("#", File.ReadAllText(Path.Combine(folder, "data.yaml")));

            gateway.AddOrUpdate(Mail("second@example.com"));

            var written = File.ReadAllText(Path.Combine(folder, "data.yaml"));
            Assert.StartsWith($"schemaVersion: {BattlenetAccountGateway.CurrentSchema}", written);
            Assert.Contains("oldtimer@example.com", written);
            Assert.Contains("second@example.com", written);
        }

        [Fact]
        public void A_file_from_a_newer_schema_is_never_overwritten()
        {
            var folder = FreshFolder();
            var path = Path.Combine(folder, "data.yaml");
            File.WriteAllText(path,
                $"""
                 schemaVersion: {BattlenetAccountGateway.CurrentSchema + 1}
                 accounts: []
                 somethingFromTomorrow: tomorrow
                 """);

            var gateway = new BattlenetAccountGateway(folder);

            // Deserialising drops every key this build does not know. Writing the file back
            // would delete them - and this is the file with the passwords in it.
            Assert.Throws<InvalidOperationException>(() => gateway.AddOrUpdate(Mail("smurf@example.com")));
            Assert.Contains("tomorrow", File.ReadAllText(path));
        }

        [Fact]
        public void A_save_reads_the_file_again_and_does_not_answer_out_of_memory()
        {
            var folder = FreshFolder();
            var gateway = new BattlenetAccountGateway(folder);
            gateway.AddOrUpdate(Mail("first@example.com"));

            // Somebody else rewrites the file - another Battledeck, or an editor. This save
            // still overwrites it, deliberately: refusing would lock the human out of their
            // own edit. What must not happen is that it goes unnoticed, and the read below is
            // what notices.
            File.WriteAllText(Path.Combine(folder, "data.yaml"),
                $"schemaVersion: {BattlenetAccountGateway.CurrentSchema}{Environment.NewLine}accounts: []");

            gateway.AddOrUpdate(Mail("second@example.com"));

            var read = new BattlenetAccountGateway(folder).BattlenetAccounts;
            Assert.Equal(2, read.Count);
        }

        [Fact]
        public void An_empty_file_is_not_a_file_from_an_unknown_layout()
        {
            var folder = FreshFolder();

            // ensureConfigFileExists creates an empty one on the first read of a fresh
            // installation. Nothing about it says "older layout", and treating it as such
            // would make the first save log an upgrade that never happened.
            File.WriteAllText(Path.Combine(folder, "data.yaml"), "");

            Assert.Empty(new BattlenetAccountGateway(folder).BattlenetAccounts);
        }

        /// <summary>
        ///     The distinction the ring hangs on: an account at the start of its division
        ///     has zero points, an unread one has none. Both draw an untouched medal, so the
        ///     only place the difference survives is the file - and a round trip that turned
        ///     null into 0 would put a reading on screen that nobody took.
        /// </summary>
        [Fact]
        public void Unread_rank_points_come_back_as_null_and_not_as_zero()
        {
            var folder = FreshFolder();

            var written = Mail("nopoints@example.com");
            var europe = written.HotsFor(BattlenetRegion.Europe);
            europe.Tier = HotsRankTier.Gold;
            europe.Division = 3;

            new BattlenetAccountGateway(folder).AddOrUpdate(written);

            var back = Assert.Single(new BattlenetAccountGateway(folder).BattlenetAccounts)
                .HotsFor(BattlenetRegion.Europe);

            Assert.Null(back.RankPoints);
            Assert.Null(back.RankPointsMax);
            Assert.Null(back.RankProgress);
        }

        /// <summary>
        ///     Zero points ARE a reading, and one that has to survive - it is what the first
        ///     game of a new division writes.
        /// </summary>
        [Fact]
        public void Zero_rank_points_survive_as_zero()
        {
            var folder = FreshFolder();

            var written = Mail("freshdivision@example.com");
            var europe = written.HotsFor(BattlenetRegion.Europe);
            europe.Tier = HotsRankTier.Gold;
            europe.Division = 3;
            europe.RankPoints = 0;
            europe.RankPointsMax = 1000;

            new BattlenetAccountGateway(folder).AddOrUpdate(written);

            var back = Assert.Single(new BattlenetAccountGateway(folder).BattlenetAccounts)
                .HotsFor(BattlenetRegion.Europe);

            Assert.Equal(0, back.RankPoints);
            Assert.Equal(0.0, back.RankProgress);
        }

        /// <summary>
        ///     "Unranked" in the filter covers both cases the row itself doesn't tell apart:
        ///     never read at all (<c>HotsByRegion</c> has no entry, <c>Hots</c> is null) and
        ///     read once with no tier ever set. Both must match a filter narrowed to
        ///     <see cref="HotsRankTier.None" />, and neither must match a filter narrowed to a
        ///     real tier.
        /// </summary>
        [Fact]
        public void Rank_filter_matches_the_effective_tier_including_both_unranked_cases()
        {
            var folder = FreshFolder();
            var gateway = new BattlenetAccountGateway(folder);

            var gold = Mail("gold@example.com");
            gold.HotsFor(BattlenetRegion.Europe).Tier = HotsRankTier.Gold;
            gateway.AddOrUpdate(gold);

            // Never touches HotsFor - HotsByRegion stays empty, Hots is null.
            gateway.AddOrUpdate(Mail("neverread@example.com"));

            var readNoRank = Mail("readnorank@example.com");
            readNoRank.HotsFor(BattlenetRegion.Europe).ReadAt = DateTime.Now;
            gateway.AddOrUpdate(readNoRank);

            gateway.FilterBy("", Games.Hots, BattlenetRegion.Europe, [], [], [HotsRankTier.None], false);
            var unranked = gateway.AccountRegionsFiltered.Cast<AccountRegion>()
                .Select(row => row.Account.Email).ToList();

            Assert.Contains("neverread@example.com", unranked);
            Assert.Contains("readnorank@example.com", unranked);
            Assert.DoesNotContain("gold@example.com", unranked);

            gateway.FilterBy("", Games.Hots, BattlenetRegion.Europe, [], [], [HotsRankTier.Gold], false);
            Assert.Equal(["gold@example.com"],
                gateway.AccountRegionsFiltered.Cast<AccountRegion>().Select(row => row.Account.Email));
        }

        /// <summary>
        ///     A never-read row has no gold to compare, so it has to sort as if it had less
        ///     than any account that HAS a reading - including one that read zero.
        /// </summary>
        [Fact]
        public void Sorting_by_gold_puts_a_never_read_account_below_every_real_amount()
        {
            var folder = FreshFolder();
            var gateway = new BattlenetAccountGateway(folder);

            var rich = Mail("rich@example.com");
            rich.HotsFor(BattlenetRegion.Europe).Gold = 5000;
            gateway.AddOrUpdate(rich);

            var broke = Mail("broke@example.com");
            broke.HotsFor(BattlenetRegion.Europe).Gold = 0;
            gateway.AddOrUpdate(broke);

            gateway.AddOrUpdate(Mail("neverread2@example.com"));

            gateway.SortBy(AccountSortField.Gold, ListSortDirection.Descending);

            Assert.Equal(
                ["rich@example.com", "broke@example.com", "neverread2@example.com"],
                gateway.AccountRegionsFiltered.Cast<AccountRegion>().Select(row => row.Account.Email));
        }

        /// <summary>
        ///     The one thing <see cref="BattlenetAccountGateway.FindByBattletag" /> cannot say
        ///     on its own - it answers "zero" and "more than one" identically with <c>null</c>.
        ///     This is what <c>RunGuideViewModel</c> asks instead, so an ambiguous battletag
        ///     fails the running-client read instead of getting a third account created on top
        ///     of the two that already collide.
        /// </summary>
        [Fact]
        public void Ambiguous_battletag_is_reported_and_a_unique_one_is_not()
        {
            var folder = FreshFolder();
            var gateway = new BattlenetAccountGateway(folder);

            var first = Account("first@example.com");
            first.Name = "PITAPAN";
            first.Discriminator = "2523";
            gateway.AddOrUpdate(first);

            Assert.False(gateway.IsAmbiguousBattletag("PITAPAN#2523"));
            Assert.NotNull(gateway.FindByBattletag("PITAPAN#2523"));

            var second = Account("second@example.com");
            second.Name = "PITAPAN";
            second.Discriminator = "2523";
            gateway.AddOrUpdate(second);

            Assert.True(gateway.IsAmbiguousBattletag("PITAPAN#2523"));
            Assert.Null(gateway.FindByBattletag("PITAPAN#2523"));
        }

        [Fact]
        public void An_unseen_battletag_is_not_ambiguous()
        {
            var folder = FreshFolder();
            var gateway = new BattlenetAccountGateway(folder);
            gateway.AddOrUpdate(Mail("known@example.com"));

            Assert.False(gateway.IsAmbiguousBattletag("NOBODY#1111"));
        }

        /// <summary>
        ///     The season button: placements pending and points gone where a rank was read,
        ///     nothing created where none was - and the file, not only the list in memory,
        ///     carries it.
        /// </summary>
        [Fact]
        public void A_new_season_marks_placements_and_clears_points_but_keeps_the_rank()
        {
            var folder = FreshFolder();
            var gateway = new BattlenetAccountGateway(folder);

            var active = Account("active@example.com");
            active.SetRegions(Games.Hots, [BattlenetRegion.Europe, BattlenetRegion.Americas]);
            var europe = active.HotsFor(BattlenetRegion.Europe);
            europe.Tier = HotsRankTier.Gold;
            europe.Division = 3;
            europe.RankPoints = 497;
            europe.RankPointsMax = 1000;
            gateway.AddOrUpdate(active);

            var archived = Account("archived@example.com");
            archived.SetRegions(Games.Hots, [BattlenetRegion.Europe]);
            archived.Inactive = true;
            var old = archived.HotsFor(BattlenetRegion.Europe);
            old.Tier = HotsRankTier.Diamond;
            old.Division = 1;
            old.RankPoints = 12;
            old.RankPointsMax = 1000;
            gateway.AddOrUpdate(archived);

            Assert.Equal(2, gateway.StartNewSeason());

            // A second gateway, as above: the file is under test, not the list in memory.
            var read = new BattlenetAccountGateway(folder).BattlenetAccounts;
            var back = read.Single(a => a.Email == "active@example.com");
            var backEurope = back.HotsFor(BattlenetRegion.Europe);
            Assert.Equal(HotsRankTier.Gold, backEurope.Tier);
            Assert.Equal(3, backEurope.Division);
            Assert.True(backEurope.PlacementsPending);
            Assert.Null(backEurope.RankPoints);
            Assert.Null(backEurope.RankPointsMax);

            // Played in the Americas, never read there: still no entry.
            Assert.Null(back.HotsIn(BattlenetRegion.Americas));

            var backArchived = read.Single(a => a.Email == "archived@example.com");
            var backOld = backArchived.HotsFor(BattlenetRegion.Europe);
            Assert.True(backArchived.Inactive);
            Assert.Equal(HotsRankTier.Diamond, backOld.Tier);
            Assert.True(backOld.PlacementsPending);
            Assert.Null(backOld.RankPoints);
        }

        [Fact]
        public void Removing_an_archived_account_deletes_only_that_one_and_persists()
        {
            var folder = FreshFolder();
            var gateway = new BattlenetAccountGateway(folder);
            gateway.AddOrUpdate(Mail("active@example.com"));
            gateway.AddOrUpdate(Archived("other@example.com"));

            var doomed = Archived("doomed@example.com");
            doomed.SetRegions(Games.Hots, [BattlenetRegion.Europe, BattlenetRegion.Americas]);
            gateway.AddOrUpdate(doomed);

            gateway.Remove(doomed);

            Assert.DoesNotContain(gateway.AccountRegions, row => row.Account.Equals(doomed));
            Assert.Equal(["active@example.com", "other@example.com"],
                new BattlenetAccountGateway(folder).BattlenetAccounts.Select(a => a.Email).Order());
        }

        [Fact]
        public void Removing_an_account_that_is_not_archived_is_refused()
        {
            var folder = FreshFolder();
            var gateway = new BattlenetAccountGateway(folder);
            gateway.AddOrUpdate(Mail("active@example.com"));

            Assert.Throws<InvalidOperationException>(() => gateway.Remove(gateway.BattlenetAccounts[0]));

            // Equality is the e-mail alone: a stale object that says "archived" must not
            // delete the stored one that does not.
            Assert.Throws<InvalidOperationException>(() => gateway.Remove(Archived("active@example.com")));

            Assert.Single(gateway.BattlenetAccounts);
            Assert.Single(new BattlenetAccountGateway(folder).BattlenetAccounts);
        }

        [Fact]
        public void A_delete_that_cannot_be_saved_leaves_the_account_where_it_was()
        {
            var folder = FreshFolder();
            var gateway = new BattlenetAccountGateway(folder);
            gateway.AddOrUpdate(Mail("first@example.com"));
            gateway.AddOrUpdate(Archived("doomed@example.com"));
            gateway.AddOrUpdate(Mail("last@example.com"));

            FailingSave(folder, () => gateway.Remove(gateway.BattlenetAccounts[1]));

            Assert.Equal(["first@example.com", "doomed@example.com", "last@example.com"], Emails(gateway));
            gateway.AddOrUpdate(Mail("next@example.com"));
            Assert.Contains("doomed@example.com", Emails(new BattlenetAccountGateway(folder)));
        }

        [Fact]
        public void A_new_email_replaces_the_account_in_its_place()
        {
            var folder = FreshFolder();
            var gateway = new BattlenetAccountGateway(folder);
            var old = Mail("old@example.com");
            gateway.AddOrUpdate(old);
            gateway.AddOrUpdate(Mail("other@example.com"));

            gateway.Replace(old, Mail("new@example.com"));

            Assert.Equal(["new@example.com", "other@example.com"], Emails(gateway));
            Assert.Equal(["new@example.com", "other@example.com"], Emails(new BattlenetAccountGateway(folder)));
            Assert.DoesNotContain(gateway.AccountRegions, row => row.Account.Equals(old));

            gateway.Replace(gateway.BattlenetAccounts[0], Mail("NEW@example.com").LinkedTo("SMURF", "1234"));
            Assert.Equal(2, gateway.BattlenetAccounts.Count);
            Assert.Equal("SMURF#1234", gateway.BattlenetAccounts[0].Battletag());
        }

        [Fact]
        public void A_new_email_that_belongs_to_another_account_is_refused()
        {
            var gateway = new BattlenetAccountGateway(FreshFolder());
            var edited = Mail("edited@example.com");
            gateway.AddOrUpdate(edited);
            gateway.AddOrUpdate(Mail("active@example.com"));
            gateway.AddOrUpdate(Archived("archived@example.com"));

            foreach (var taken in new[] { "active@example.com", "Archived@example.com" })
                Assert.Throws<InvalidOperationException>(() => gateway.Replace(edited, Mail(taken)));

            Assert.Equal(
                ["edited@example.com", "active@example.com", "archived@example.com"],
                Emails(gateway)
            );
        }

        [Fact]
        public void A_new_email_that_cannot_be_saved_leaves_the_old_account()
        {
            var folder = FreshFolder();
            var gateway = new BattlenetAccountGateway(folder);
            var old = Mail("old@example.com");
            gateway.AddOrUpdate(old);
            gateway.AddOrUpdate(Mail("other@example.com"));

            FailingSave(folder, () => gateway.Replace(old, Mail("new@example.com")));

            Assert.Equal(["old@example.com", "other@example.com"], Emails(gateway));
        }

        [Theory]
        [InlineData("NAME#1234", true)]
        [InlineData("name#", true)]
        [InlineData("#12", true)]
        [InlineData("name#1234 smurf@", true)]
        [InlineData("name 1234", true)]
        [InlineData("name#9", false)]
        public void The_search_finds_a_battletag_as_it_is_written(string search, bool found)
        {
            var account = Mail("smurf@example.com").LinkedTo("NAME", "1234");

            Assert.Equal(found, BattlenetAccountGateway.Contains(account, search));
        }

        [Theory]
        [InlineData("SMURF#12340", true)]
        [InlineData("smurf#123499", true)]
        [InlineData("SMURF#1234", false)]
        [InlineData("SMURF#5678", false)]
        [InlineData("OTHER#12340", false)]
        public void Only_the_stored_battletag_with_more_digits_counts_as_misread(string seen, bool misread)
        {
            var account = BattlenetAccount.FromClient(
                "SMURF#1234",
                "",
                ""
            );

            Assert.Equal(misread, HotsReadout.HasExtraDigits(account, seen));
        }

        [Fact]
        public void An_account_without_a_battletag_is_not_found_by_a_hash()
        {
            Assert.False(BattlenetAccountGateway.Contains(Mail("smurf@example.com"), "#"));
        }

        [Fact]
        public void Link_candidates_start_without_a_battletag_and_end_with_the_archive()
        {
            var gateway = new BattlenetAccountGateway(FreshFolder());
            gateway.AddOrUpdate(Archived("archived-untagged@example.com"));
            gateway.AddOrUpdate(Archived("archived-tagged@example.com").LinkedTo("ZORRO", "1111"));
            gateway.AddOrUpdate(Mail("tagged-b@example.com").LinkedTo("BERTA", "2222"));
            gateway.AddOrUpdate(Mail("tagged-a@example.com").LinkedTo("ANTON", "3333"));
            gateway.AddOrUpdate(Mail("untagged@example.com"));

            Assert.Equal(
                [
                    "untagged@example.com", "tagged-a@example.com", "tagged-b@example.com",
                    "archived-untagged@example.com", "archived-tagged@example.com"
                ],
                gateway.LinkCandidates().Select(account => account.Email));
        }

        [Fact]
        public void Linking_changes_only_the_battletag_and_replaces_the_stored_account()
        {
            var folder = FreshFolder();
            var gateway = new BattlenetAccountGateway(folder);
            var stored = Archived("smurf@example.com").LinkedTo("OLDNAME", "1234");
            stored.Notes = "a note";
            stored.SetRegions(Games.Hots, [BattlenetRegion.Europe, BattlenetRegion.Americas]);
            stored.SetRegions(Games.Wow, [BattlenetRegion.Europe]);
            var europe = stored.HotsFor(BattlenetRegion.Europe);
            europe.Tier = HotsRankTier.Gold;
            europe.Division = 3;
            europe.Heroes = ["muradin"];
            gateway.AddOrUpdate(stored);

            gateway.AddOrUpdate(stored.LinkedTo("NEWNAME", "5678"));

            var read = Assert.Single(new BattlenetAccountGateway(folder).BattlenetAccounts);
            Assert.Equal("NEWNAME#5678", read.Battletag());
            Assert.Equal("smurf@example.com", read.Email);
            Assert.Equal("demo-pass", read.Password);
            Assert.Equal("a note", read.Notes);
            Assert.True(read.Inactive);
            Assert.Equal(stored.LatestInteractionAt, read.LatestInteractionAt);
            Assert.Equal([BattlenetRegion.Europe, BattlenetRegion.Americas], read.RegionsFor(Games.Hots));
            Assert.Equal([BattlenetRegion.Europe], read.RegionsFor(Games.Wow));
            var back = read.HotsIn(BattlenetRegion.Europe)!;
            Assert.Equal(HotsRankTier.Gold, back.Tier);
            Assert.Equal(3, back.Division);
            Assert.Equal(["muradin"], back.Heroes);
        }

        /// <summary>
        ///     What a cancelled run hangs on: everything it does to the linked copy - region,
        ///     values, archive flag - must be invisible in the account the list shows.
        /// </summary>
        [Fact]
        public void Working_on_a_linked_copy_leaves_the_original_alone()
        {
            var original = Archived("smurf@example.com").LinkedTo("OLDNAME", "1234");
            original.HotsFor(BattlenetRegion.Europe).Heroes = ["muradin"];

            var linked = original.LinkedTo("NEWNAME", "5678");
            linked.Inactive = false;
            linked.SetRegions(Games.Hots, [BattlenetRegion.Asia]);
            linked.HotsFor(BattlenetRegion.Europe).Gold = 100;
            linked.HotsFor(BattlenetRegion.Europe).Heroes.Add("tracer");
            linked.HotsFor(BattlenetRegion.Asia);

            Assert.Equal("OLDNAME#1234", original.Battletag());
            Assert.True(original.Inactive);
            Assert.Equal([BattlenetRegion.Europe], original.RegionsFor(Games.Hots));
            Assert.Null(original.HotsIn(BattlenetRegion.Europe)!.Gold);
            Assert.Equal(["muradin"], original.HotsIn(BattlenetRegion.Europe)!.Heroes);
            Assert.Null(original.HotsIn(BattlenetRegion.Asia));
        }

        [Theory]
        [InlineData("", "", "newname.5678@change.me")]
        [InlineData("   ", "typed-pass", "newname.5678@change.me")]
        [InlineData(" New@Example.com ", "", "new@example.com")]
        [InlineData("new@example.com", " typed pass ", "new@example.com")]
        public void An_account_from_the_client_takes_what_was_typed_and_fills_the_rest(
            string email,
            string password,
            string expectedEmail
        )
        {
            var account = BattlenetAccount.FromClient(
                "NEWNAME#5678",
                email,
                password
            );

            Assert.Equal("NEWNAME#5678", account.Battletag());
            Assert.Equal(expectedEmail, account.Email);
            Assert.Equal(password, account.Password);
        }

        /// <summary>A file of a newer schema is refused by the save, and only by the save.</summary>
        private static void FailingSave(string folder, Action change)
        {
            var path = Path.Combine(folder, "data.yaml");
            var content = File.ReadAllText(path);
            File.WriteAllText(path, $"schemaVersion: {BattlenetAccountGateway.CurrentSchema + 1}");

            Assert.Throws<InvalidOperationException>(change);

            File.WriteAllText(path, content);
        }

        private static IEnumerable<string> Emails(BattlenetAccountGateway gateway)
        {
            return gateway.BattlenetAccounts.Select(account => account.Email);
        }

        private static string FreshFolder()
        {
            var folder = Path.Combine(TestHome.Path, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            return folder;
        }

        private static BattlenetAccount Mail(string email)
        {
            var account = Account(email);
            account.SetRegions(Games.Hots, [BattlenetRegion.Europe]);
            return account;
        }

        private static BattlenetAccount Archived(string email)
        {
            var account = Mail(email);
            account.Inactive = true;
            return account;
        }

        private static BattlenetAccount Account(string email) => new()
        {
            Name = "",
            Discriminator = "",
            Email = email,
            Password = "demo-pass",
            Notes = "",
            LatestInteractionAt = new DateTime(2026, 8, 21, 19, 40, 0)
        };
    }
}
