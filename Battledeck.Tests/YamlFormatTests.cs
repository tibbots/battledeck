using System.IO;
using System.Text.Json;
using Battledeck.Backend.Entity;
using Battledeck.Backend.Gateway;
using Battledeck.Backend.Update;
using Xunit;
using Settings = Battledeck.Backend.Entity.Settings;

namespace Battledeck.Tests
{
    /// <summary>
    ///     What a different YamlDotNet makes of files that already exist.
    ///     <para>
    ///         <b>The two files in <c>Fixtures/</c> were written by YamlDotNet 15.1.6</b>,
    ///         through the same gateways, from the values built below. Never regenerate them
    ///         with a newer version: they stand for the files users already have.
    ///     </para>
    /// </summary>
    public class YamlFormatTests
    {
        private static readonly string[] Awkward =
        [
            "", "null", "~", "Null", "true", "yes", "no", "0123", "1e5", "1_000", "0x1F", ".5", ".nan",
            "2026-01-01", "#abc", "a #b", "a: b", "- x", "@x", "`x", "%x", "!x", "&x", "*x", "'x'", "\"x\"",
            "it's \"x\"", "\\", "\\x", "a\\nb", " x", "x ", " ", "a\tb", "x\t", "äöüß", "a😀b",
            "line 1\nline 2\n", "line 1\n\n  line 3", "{x}", "[x]", "x, y", "|", ">", "?", "=", "<<", "---"
        ];

        /// <summary>15.1.6 wrote these unquoted and could not read the file again, so they are not in the fixture.</summary>
        private static readonly string[] UnreadableIn15 = ["\t", "\tx"];

        /// <summary>What was left of the values that 15.1.6 altered on the way to the file.</summary>
        private static readonly Dictionary<string, string?> AlteredBy15 = new()
        {
            ["null"] = null,
            ["~"] = null,
            ["Null"] = null,
            ["x\t"] = "x"
        };

        [Fact]
        public void An_existing_account_file_reads_into_the_same_values()
        {
            var folder = FreshFolder();
            File.Copy(Fixture("data.yaml"), Path.Combine(folder, "data.yaml"));

            var expected = Accounts(Awkward, value => AlteredBy15.GetValueOrDefault(value, value));

            Assert.Equal(Json(expected), Json(new BattlenetAccountGateway(folder).BattlenetAccounts));
        }

        [Fact]
        public void An_existing_app_file_reads_into_the_same_values()
        {
            var folder = FreshFolder();
            File.Copy(Fixture("app.yaml"), Path.Combine(folder, "app.yaml"));

            Assert.Equal(Json(App()), Json(new AppFile(folder).State));
        }

        [Fact]
        public void Every_awkward_value_survives_a_write_and_a_read()
        {
            var folder = FreshFolder();
            string[] values = [.. Awkward, .. UnreadableIn15];

            WriteAccounts(folder, Accounts(values, value => value));

            Assert.Equal(
                Json(Accounts(values, value => value)),
                Json(new BattlenetAccountGateway(folder).BattlenetAccounts)
            );
        }

        /// <summary>
        ///     Only quoting may differ. An older Battledeck reads both spellings alike, so a
        ///     new pair here has to be checked against that before it is added.
        /// </summary>
        [Fact]
        public void An_account_file_written_now_differs_from_an_existing_one_only_in_quoting()
        {
            var folder = FreshFolder();
            WriteAccounts(folder, Accounts(Awkward, value => value));

            var before = File.ReadAllLines(Fixture("data.yaml"));
            var now = File.ReadAllLines(Path.Combine(folder, "data.yaml"));

            Assert.Equal(before.Length, now.Length);
            Assert.Equal(
                new HashSet<(string, string)>
                {
                    ("null", "\"null\""), ("~", "\"~\""), ("Null", "\"Null\""), ("NULL", "\"NULL\""),
                    ("'\\'", "\\"), ("'\\x'", "\\x"), ("'\\X'", "\\X"), ("x\t", "'x\t'"), ("X\t", "'X\t'")
                },
                before.Zip(now)
                    .Where(pair => pair.First != pair.Second)
                    .Select(pair => (Value(pair.First), Value(pair.Second)))
                    .ToHashSet()
            );
        }

        [Fact]
        public void An_app_file_written_now_is_the_same_text()
        {
            var folder = FreshFolder();
            WriteApp(folder);

            Assert.Equal(
                File.ReadAllLines(Fixture("app.yaml")),
                File.ReadAllLines(Path.Combine(folder, "app.yaml"))
            );
        }

        /// <summary>Not in the fixture: the text depends on the time zone of the machine.</summary>
        [Fact]
        public void A_local_time_keeps_its_instant_and_its_fraction()
        {
            var folder = FreshFolder();
            var stamp = new DateTime(2026, 8, 21, 19, 40, 0, DateTimeKind.Local).AddTicks(1234567);
            var account = Account("local@example.com", "");
            account.LatestInteractionAt = stamp;
            WriteAccounts(folder, [account]);

            Assert.Equal(stamp, Assert.Single(new BattlenetAccountGateway(folder).BattlenetAccounts).LatestInteractionAt);

            File.WriteAllText(
                Path.Combine(folder, "data.yaml"),
                "accounts:\n- email: a@example.com\n  latestInteractionAt: 2026-08-21T19:40:00.1234567+02:00\n"
            );

            Assert.Equal(
                new DateTime(2026, 8, 21, 17, 40, 0, DateTimeKind.Utc).AddTicks(1234567),
                new BattlenetAccountGateway(folder).BattlenetAccounts[0].LatestInteractionAt.ToUniversalTime()
            );
        }

        private static List<BattlenetAccount> Accounts(string[] values, Func<string, string?> kept)
        {
            var full = Account("full@example.com", "demo-pass");
            full.Name = "SMURF";
            full.Discriminator = "0123";
            full.Inactive = true;
            full.LatestInteractionAt = new DateTime(2026, 8, 21, 19, 40, 0).AddTicks(1234567);
            full.SetRegions(Games.Hots, [BattlenetRegion.Europe, BattlenetRegion.Americas, BattlenetRegion.Asia]);
            full.SetRegions(Games.Overwatch, [BattlenetRegion.Americas]);
            full.HotsByRegion[BattlenetRegion.Europe] = new HotsRegionData
            {
                Tier = HotsRankTier.Platinum,
                Division = 2,
                RankPoints = 328,
                RankPointsMax = 1000,
                PenaltyGames = 3,
                PlacementsPending = true,
                Heroes = ["tracer", "muradin"],
                Gold = 12480,
                Shards = 0,
                Gems = 150,
                AccountLevel = 1234,
                LootChests = 6,
                ReadAt = new DateTime(2026, 8, 22, 7, 5, 9).AddTicks(1)
            };
            full.HotsByRegion[BattlenetRegion.Asia] = new HotsRegionData();

            return
            [
                full,
                .. values.Select((value, index) => Account($"awkward{index}@example.com", kept(value)))
            ];
        }

        private static BattlenetAccount Account(string email, string? value)
        {
            var account = new BattlenetAccount
            {
                Name = value!,
                Discriminator = value!,
                Email = email,
                Password = value!,
                Notes = value!,
                LatestInteractionAt = new DateTime(2026, 8, 21, 19, 40, 0)
            };
            account.SetRegions(Games.Hots, [BattlenetRegion.Europe]);
            return account;
        }

        private static AppState App() => new()
        {
            AppVersion = "1.10",
            Settings = new Settings
            {
                HotsPath = @"D:\Spiele\Ä #1: 😀\hots.exe",
                InputSpeed = InputSpeed.Fast,
                ClientLanguage = GameLanguage.SpanishLatin,
                AppLanguage = AppLanguage.French
            },
            Rotation = new HotsRotation { PeriodStart = "2026-08-22", Heroes = ["tracer", "muradin"] },
            Update = new UpdateState
            {
                LastCheck = new DateTimeOffset(2026, 8, 22, 18, 38, 3, TimeSpan.FromHours(2)).AddTicks(1234567),
                LatestVersion = "1_000"
            }
        };

        private static void WriteAccounts(string folder, List<BattlenetAccount> accounts)
        {
            var gateway = new BattlenetAccountGateway(folder);
            foreach (var account in accounts) gateway.BattlenetAccounts.Add(account);
            gateway.SetArchived(accounts[0], accounts[0].Inactive);
        }

        private static void WriteApp(string folder)
        {
            var file = new AppFile(folder);
            var state = App();
            file.SaveAppVersion(state.AppVersion);
            file.SaveSettings(state.Settings);
            file.SaveRotation(state.Rotation);
            file.SaveUpdate(state.Update);
        }

        /// <summary>Every property at once, so a field added later is compared without a line here.</summary>
        private static string Json(object value) =>
            JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true });

        private static string Value(string line) => line[(line.IndexOf(": ", StringComparison.Ordinal) + 2)..];

        private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

        private static string FreshFolder()
        {
            var folder = Path.Combine(TestHome.Path, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            return folder;
        }
    }
}
