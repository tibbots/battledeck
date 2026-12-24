using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Battledeck.Backend.Automation;
using Xunit;
using TextReader = Battledeck.Backend.Automation.TextReader;

namespace Battledeck.Tests
{
    [Collection("ocr")]
    public class HeaderReaderTests
    {
        private const double FullSize = 1.0;
        private const double Window1080 = 0.75;
        private const int BadgeReach = 120;

        private static readonly Rect LootBadge = new(716, 15, 32, 31);

        [Theory]
        [InlineData("111", 1)]
        [InlineData("999", 9)]
        [InlineData("000", null)]
        [InlineData("55", null)]
        [InlineData("5555", null)]
        [InlineData("556", null)]
        [InlineData("5 55", null)]
        [InlineData("lll", null)]
        [InlineData("", null)]
        public void Only_three_equal_digits_from_1_to_9_are_a_count(string text, int? expected)
        {
            Assert.Equal(expected, HeaderReader.LoneDigit(text));
        }

        [Theory]
        [InlineData(10, 9, true)]
        [InlineData(2, 1, true)]
        [InlineData(10, null, true)]
        [InlineData(null, 8, true)]
        [InlineData(null, null, true)]
        [InlineData(9, 9, false)]
        public void A_round_opened_a_chest_unless_the_same_number_still_stands(
            int? before,
            int? now,
            bool moved
        )
        {
            Assert.Equal(moved, LootOpener.Moved(new LootCount(before, true), new LootCount(now, true)));
        }

        [Fact]
        public void A_badge_that_is_gone_means_the_last_chest_was_opened()
        {
            Assert.True(LootOpener.Moved(new LootCount(1, true), new LootCount(0, false)));
        }

        [Theory]
        [InlineData("5", FullSize, true)]
        [InlineData("1", FullSize, true)]
        [InlineData("5", Window1080, true)]
        [InlineData("1", Window1080, true)]
        [InlineData("", FullSize, false)]
        [InlineData("!", FullSize, false)]
        [InlineData("45", FullSize, false)]
        [InlineData("45", Window1080, false)]
        public void One_character_is_found_inside_the_border_and_nothing_else_is(
            string text,
            double scale,
            bool found
        )
        {
            var badge = new Rect(
                Math.Round(LootBadge.X * scale),
                Math.Round(LootBadge.Y * scale),
                Math.Round(LootBadge.Width * scale),
                Math.Round(LootBadge.Height * scale)
            );
            var window = ((int)(706 * scale), 0, (int)(80 * scale), (int)(80 * scale));

            var box = HeaderReader.FindBadgeDigit(NavBar(text, scale), window);

            Assert.Equal(found, box != null);
            if (box is not { } digit) return;
            Assert.True(badge.Contains(new Rect(digit.X, digit.Y, digit.Width, digit.Height)));
            Assert.True(digit.Width < badge.Width - 4 && digit.Height < badge.Height - 4);
        }

        [Fact]
        public void A_border_bleeding_onto_the_next_line_does_not_hide_the_digit()
        {
            var window = (706, 0, 80, 80);
            var clean = HeaderReader.FindBadgeDigit(NavBar("5", FullSize), window);

            Assert.NotNull(clean);
            Assert.Equal(clean, HeaderReader.FindBadgeDigit(NavBar("5", FullSize, bleeding: true), window));
        }

        [Theory]
        [Trait("needs", "ocr")]
        [MemberData(nameof(DigitsAtBothSizes))]
        public async Task A_lone_digit_is_read_right_or_not_at_all(int digit, double scale)
        {
            var count = await Count(digit.ToString(), scale);

            Assert.NotNull(count);
            Assert.True(count.AnyLeft);
            Assert.True(count.Number == null || count.Number == digit, $"{digit} was read as {count.Number}");
        }

        // The test above also passes when nothing is ever read.
        [Theory]
        [Trait("needs", "ocr")]
        [InlineData(FullSize)]
        [InlineData(Window1080)]
        public async Task A_lone_digit_is_read(double scale)
        {
            Assert.Equal(new LootCount(5, true), await Count("5", scale));
        }

        [Theory]
        [Trait("needs", "ocr")]
        [InlineData(FullSize)]
        [InlineData(Window1080)]
        public async Task No_badge_is_no_chest(double scale)
        {
            Assert.Equal(new LootCount(0, false), await Count(null, scale));
        }

        [Theory]
        [Trait("needs", "ocr")]
        [InlineData(FullSize)]
        [InlineData(Window1080)]
        public async Task Two_digits_are_read_as_before(double scale)
        {
            Assert.Equal(new LootCount(45, true), await Count("45", scale));
        }

        [Theory]
        [Trait("needs", "ocr")]
        [InlineData("!")]
        [InlineData("?")]
        [InlineData("+")]
        public async Task Something_else_in_the_badge_means_chests_of_unknown_number(string text)
        {
            Assert.Equal(new LootCount(null, true), await Count(text, FullSize));
        }

        public static TheoryData<int, double> DigitsAtBothSizes()
        {
            var data = new TheoryData<int, double>();
            for (var digit = 1; digit <= 9; digit++)
            {
                data.Add(digit, FullSize);
                data.Add(digit, Window1080);
            }

            return data;
        }

        private static Task<LootCount?> Count(string? badge, double scale)
        {
            Assert.True(TextReader.Available, "No text recognition on this machine.");
            var bar = NavBar(badge, scale);
            return HeaderReader.CountLootChestsAsync(
                bar,
                (0, 0, bar.Width, bar.Height),
                (int)Math.Round(BadgeReach * scale)
            );
        }

        // Positions and colors are those of the game at 3440x1440. No badge: null, empty badge: "".
        private static Screenshot NavBar(
            string? badge,
            double scale,
            bool bleeding = false
        )
        {
            var width = (int)Math.Round(1300 * scale);
            var height = (int)Math.Round(80 * scale);
            var pixels = new byte[width * height * 4];

            Sta.Run(() =>
            {
                var visual = new DrawingVisual();
                using (var context = visual.RenderOpen())
                {
                    context.PushTransform(new ScaleTransform(scale, scale));
                    context.DrawRectangle(Fill(28, 5, 59), null, new Rect(0, 0, 1300, 80));

                    foreach (var (word, x) in new[] { ("SPIELEN", 113), ("SAMMLUNG", 296), ("BEUTE", 594), ("REPLAYS", 798) })
                        context.DrawText(Text(word, 34, Fill(150, 140, 255)), new Point(x, 25));

                    if (badge != null) DrawBadge(context, badge);
                    if (bleeding)
                    {
                        context.DrawRectangle(Fill(82, 41, 156), null, new Rect(LootBadge.Left + 8, LootBadge.Bottom, 8, 1));
                        context.DrawRectangle(Fill(82, 41, 156), null, new Rect(LootBadge.Right, LootBadge.Top + 8, 1, 8));
                    }
                }

                var target = new RenderTargetBitmap(
                    width,
                    height,
                    96,
                    96,
                    PixelFormats.Pbgra32
                );
                target.Render(visual);
                target.CopyPixels(pixels, width * 4, 0);
            });

            return Screenshot.FromBgra(pixels, width, height);
        }

        private static void DrawBadge(DrawingContext context, string text)
        {
            var box = LootBadge;
            if (text.Length > 1) box.Width += 11;

            context.DrawRectangle(Fill(82, 41, 156), null, box);
            box.Inflate(-1, -1);
            context.DrawRectangle(Fill(158, 125, 254), null, box);
            box.Inflate(-2, -2);
            context.DrawRectangle(Fill(36, 6, 81), null, box);

            var digits = Text(text, 20, Fill(231, 235, 255));
            context.DrawText(
                digits,
                new Point(box.X + (box.Width - digits.Width) / 2, box.Y + (box.Height - digits.Height) / 2)
            );
        }

        private static FormattedText Text(
            string text,
            double size,
            Brush brush
        )
        {
            return new FormattedText(
                text,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface("Segoe UI Semibold"),
                size,
                brush,
                1.0
            );
        }

        private static SolidColorBrush Fill(byte r, byte g, byte b)
        {
            return new SolidColorBrush(Color.FromRgb(r, g, b));
        }
    }
}
