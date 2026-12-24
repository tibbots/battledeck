using Serilog;

namespace Battledeck.Backend.Automation
{
    /// <summary>
    ///     The stats of the header bar. Each value individually <c>null</c> if it was not
    ///     read reliably - a half-read set is better than a guessed one.
    /// </summary>
    /// <param name="ChestsPresent">
    ///     Whether the loot tab carries at least one unopened chest - <c>true</c>/<c>false</c>
    ///     from <see cref="LootCount.AnyLeft" /> even when <paramref name="LootChests" /> itself
    ///     is <c>null</c>, <c>null</c> only when the loot tab was not found at all.
    ///     <para>
    ///         Exists because <paramref name="LootChests" /> alone cannot say "at least one, exact
    ///         count unreadable" - the digit of a badge showing 1 to 9 is only taken when it is read
    ///         beyond doubt (see <c>HeaderReader.ReadLoneDigitAsync</c>), and otherwise
    ///         <c>CountLootChestsAsync</c> falls back to a pixel check for presence alone. Collapsing that down to a bare <c>int?</c> here
    ///         would throw the one bit of information that check exists to produce - and it did,
    ///         until 25.08.2026: <c>HotsReadout.ReadHeader</c> only ever saw <c>null</c> for a 1-9
    ///         count and, correctly by its own rule ("don't overwrite on uncertainty"), left
    ///         <c>data.yaml</c> standing at whatever it said before - typically a confident 0 from
    ///         an earlier read, silently wrong from then on.
    ///     </para>
    /// </param>
    public sealed record HeaderReading(
        int? Gold, int? Shards, int? Gems, int? LootChests, bool? ChestsPresent, string Note);

    /// <summary>
    ///     What the loot tab says. <c>Number</c> is the count when it could be read, and
    ///     <c>null</c> when it could not - which is <b>not</b> the same as none, and that
    ///     distinction is the whole reason this is a record and not an <c>int?</c>.
    ///     <c>AnyLeft</c> answers the question the opener actually has, and it is answered
    ///     even in the range where the number is unreadable.
    /// </summary>
    public sealed record LootCount(int? Number, bool AnyLeft);

    /// <summary>
    ///     Reads gold, shards, gems, and the number of unopened loot chests from the
    ///     main menu's header bar.
    ///     <para>
    ///         All four appear on every screen that the sign-in leaves behind anyway - one
    ///         capture is enough for all of them. The chest counter is therefore <b>free</b>: it hangs
    ///         as a badge on the BEUTE tab and needs neither a click nor its own
    ///         screen.
    ///     </para>
    ///     <para>
    ///         <b>The account level used to be included here and is out.</b> It stands as a
    ///         small number in the portrait frame at the far right, and the crop cut its
    ///         leading digit right in half: 145 became 45, and sometimes nothing came at all. The
    ///         error sat unnoticed in the data.yaml for months. It now comes from the
    ///         profile overlay, where it is written out in full - see <see cref="ProfileReader" />.
    ///     </para>
    ///     <para>
    ///         Read with magnification: the digits are small, and "30" instead of "305" would go
    ///         unnoticed by anyone. Hence additional plausibility limits - whatever lies
    ///         outside is discarded instead of saved.
    ///     </para>
    /// </summary>
    public static class HeaderReader
    {
        private const int CurrencyUpscale = 2;

        /// <summary>
        ///     Magnification for the badge on the loot tab, and it is not a matter of taste.
        ///     <para>
        ///         <b>Measured on 23.08.2026</b>, German client at 3440x1440, an account with 44
        ///         unopened chests: the badge is 24x15 points, and text recognition does not see
        ///         it <b>at all</b> at scale 1 and 2 - the line is simply missing from the result,
        ///         not misread. From 3 on it comes back as "44" reliably.
        ///     </para>
        ///     <para>
        ///         <b>Why nobody noticed for so long</b>: the badge next to it on SAMMLUNG had
        ///         three digits (129, 33 points wide) and reads even at scale 1, and so did the
        ///         chest counter while it stood at 138 or 65. Two narrow digits are exactly on the
        ///         edge. Below this the count silently read 0 - and 0 is also the honest answer
        ///         for an account with nothing to open, which is what made it invisible.
        ///     </para>
        /// </summary>
        private const int BadgeUpscale = 3;

        /// <summary>
        ///     One step higher, on the <b>same</b> capture, before the badge is given up. A
        ///     different magnification rasterizes the digits differently and is therefore a
        ///     genuine second attempt; the same one on the same pixels would inevitably give the
        ///     same answer. Same trick and same reasoning as in <c>CollectionReader</c>, and it
        ///     costs no second capture - the capture is the expensive part.
        /// </summary>
        private const int BadgeUpscaleRetry = 4;

        /// <summary>
        ///     What counts as a pixel of the badge border: clearly blue, clearly bluer than it
        ///     is green, and not green-dominated. Measured against the violet of the tab
        ///     lettering next to it, which is lighter and less saturated - and against the
        ///     empty bar, which has nothing above these values at all.
        /// </summary>
        private const int BadgeBlue = 140;

        private const int BadgeBlueOverGreen = 40;

        /// <summary>
        ///     Share of such pixels in the window from which a badge counts as present.
        ///     Measured: 5.7% with a badge, 0.0% without. One percent sits between the two
        ///     with room on both sides.
        /// </summary>
        private const double BadgePixelShare = 0.01;

        /// <summary>
        ///     What counts as a pixel of the digit inside the badge: near-white, blended edges
        ///     included. Green separates it from the interior (below 20), the distance of blue
        ///     to green from the blended edges of the violet border.
        /// </summary>
        private const int InkGreen = 96;

        private const int InkBlueOverGreen = 60;

        /// <summary>
        ///     How many times a lone digit is put side by side before it is read. Measured on
        ///     badge digits: once is never read, twice unreliably, three times always.
        /// </summary>
        private const int DigitCopies = 3;

        public static async Task<HeaderReading> ReadAsync(GameSession session,
            CancellationToken token = default)
        {
            if (!TextReader.Available)
                return new HeaderReading(null, null, null, null, null,
                    "Without text recognition gold, shards, gems and chests stay unread.");

            var shot = session.Capture();
            var numbers = await Currencies(session, shot, token);
            var chests = await CountLootChestsAsync(session, shot);

            int? Take(int index, int limit)
            {
                if (index >= numbers.Count) return null;
                return numbers[index] <= limit ? numbers[index] : null;
            }

            // Order in the bar, from left to right. It is fixed; making the assignment
            // via the symbols next to it would be three more comparison images for
            // information that the position already provides.
            var reading = new HeaderReading(
                Take(0, 10_000_000), Take(1, 1_000_000), Take(2, 1_000_000),
                chests?.Number, chests?.AnyLeft,
                numbers.Count >= 3
                    ? "Header bar read."
                    : $"Only {numbers.Count} of 3 header numbers read.");

            Log.Information("Header: gold {Gold}, shards {Shards}, gems {Gems}, chests {Chests} " +
                             "(present {Present})",
                reading.Gold, reading.Shards, reading.Gems, reading.LootChests, reading.ChestsPresent);
            return reading;
        }

        private static async Task<List<int>> Currencies(GameSession session, Screenshot shot,
            CancellationToken token)
        {
            var (x, y, width, height) = session.Layout.Area(session.Map.Menu.HeaderCurrencies);
            var lines = await TextReader.ReadAsync(shot, x, y, width, height, CurrencyUpscale);
            token.ThrowIfCancellationRequested();

            return lines.OrderBy(line => line.X)
                .Select(line => Number(line.Text))
                .Where(value => value.HasValue)
                .Select(value => value!.Value)
                .ToList();
        }

        /// <summary>
        ///     The number of unopened loot chests, from the badge on the BEUTE tab.
        ///     <para>
        ///         It is the <b>sum over all chest types</b> - the carousel on the
        ///         loot page shows them per type individually, the badge together. Cross-checked:
        ///         "Seltene Truhe 1" plus "Beutetruhe 28" at a badge of 29.
        ///     </para>
        ///     <para>
        ///         <b>The word is searched for, not a box.</b> The bar reflows: if
        ///         SAMMLUNG gets its own badge - which happens exactly when one has opened a chest
        ///         -, BEUTE shifts to the right, at 1920x1080 a measured 33 points
        ///         further than calculated from the height. A fixed crop would have pointed into
        ///         nothing there.
        ///     </para>
        ///     <para>
        ///         Three answers, and the distinction between the last two is the
        ///         point: number found - <c>0</c> when BEUTE stands there with no number next to it
        ///         (cross-checked on BUBU, where the badge is then missing entirely) - and <c>null</c> when
        ///         not even the word BEUTE was read. Then the screen is a different one,
        ///         and "no chests" would be a statement we do not have.
        ///     </para>
        /// </summary>
        public static Task<LootCount?> CountLootChestsAsync(GameSession session, Screenshot shot)
        {
            var map = session.Map.Loot;
            return CountLootChestsAsync(
                shot,
                session.Layout.Area(map.NavBar),
                session.Layout.Length(map.BadgeReach)
            );
        }

        internal static async Task<LootCount?> CountLootChestsAsync(
            Screenshot shot,
            (int X, int Y, int Width, int Height) area,
            int reach
        )
        {
            var (x, y, width, height) = area;

            var lines = await TextReader.ReadAsync(shot, x, y, width, height, BadgeUpscale);
            var read = BadgeIn(lines, reach);
            if (read.Tab == null) return null;
            if (read.Badge is { } number) return new LootCount(number, number > 0);

            // The tab is there and no number beside it. The same capture once more at a
            // higher magnification - see BadgeUpscaleRetry.
            var again = BadgeIn(
                await TextReader.ReadAsync(shot, x, y, width, height, BadgeUpscaleRetry), reach);

            if (again.Badge is { } retried)
            {
                Log.Debug("Loot: the badge read only at scale {Scale}: {Count}",
                    BadgeUpscaleRetry, retried);
                return new LootCount(retried, retried > 0);
            }

            // STILL NO NUMBER, and now it is decided on pixels rather than on text: whether
            // the badge is there at all, and where its digit stands. Text recognition does
            // not return a lone character - see HasBadgeBox and ReadLoneDigitAsync.
            var window = BadgeWindow(area, read.Tab, read.Next, reach);
            if (!HasBadgeBox(shot, window)) return new LootCount(0, false);

            return new LootCount(await ReadLoneDigitAsync(shot, window), true);
        }

        /// <summary>
        ///     The one digit of a badge showing 1 to 9, or <c>null</c> when there is any doubt.
        ///     <para>
        ///         Put side by side three times it is no longer a lone character, and the
        ///         recognition returns it. The copies also vote: only three equal digits count.
        ///     </para>
        /// </summary>
        internal static async Task<int?> ReadLoneDigitAsync(
            Screenshot shot,
            (int X, int Y, int Width, int Height) window
        )
        {
            if (FindBadgeDigit(shot, window) is not { } box) return null;

            var row = shot.Crop(box.X, box.Y, box.Width, box.Height).Repeat(DigitCopies);

            foreach (var upscale in new[] { BadgeUpscale, BadgeUpscaleRetry })
            {
                var text = await TextReader.ReadTextAsync(row, 0, 0, row.Width, row.Height, upscale);
                Log.Debug("Loot: lone digit at scale {Scale} read as {Text}", upscale, text);
                if (LoneDigit(text) is { } digit) return digit;
            }

            return null;
        }

        /// <summary>Exactly three equal digits from 1 to 9 - a badge never shows 0.</summary>
        internal static int? LoneDigit(string text)
        {
            return text.Length == DigitCopies && text[0] is >= '1' and <= '9' && text.All(c => c == text[0])
                ? text[0] - '0'
                : null;
        }

        /// <summary>
        ///     Where the digit stands inside the badge, with a little of the interior around it
        ///     and without the border. <c>null</c> when there is no closed border in the window
        ///     or not exactly one character in it.
        /// </summary>
        internal static (int X, int Y, int Width, int Height)? FindBadgeDigit(
            Screenshot shot,
            (int X, int Y, int Width, int Height) window
        )
        {
            if (FindBadgeInterior(shot, window) is not { } inner) return null;

            var columns = Enumerable.Range(inner.X, inner.Width)
                .Where(x => Enumerable.Range(inner.Y, inner.Height).Any(y => IsInk(shot[x, y])))
                .ToList();
            var rows = Enumerable.Range(inner.Y, inner.Height)
                .Where(y => Enumerable.Range(inner.X, inner.Width).Any(x => IsInk(shot[x, y])))
                .ToList();
            if (columns.Count == 0) return null;

            // A gap means two digits or something like "!", and no digit is wider than tall.
            var width = columns[^1] - columns[0] + 1;
            var height = rows[^1] - rows[0] + 1;
            if (columns.Count != width || rows.Count != height || width > height) return null;

            var margin = Math.Max(1, height / 5);
            var left = Math.Max(inner.X, columns[0] - margin);
            var top = Math.Max(inner.Y, rows[0] - margin);
            var right = Math.Min(inner.X + inner.Width, columns[^1] + 1 + margin);
            var bottom = Math.Min(inner.Y + inner.Height, rows[^1] + 1 + margin);
            return (left, top, right - left, bottom - top);
        }

        /// <summary>
        ///     The area enclosed by the badge border: the box around the largest connected
        ///     patch of border pixels, with every mostly violet edge line peeled off.
        /// </summary>
        private static (int X, int Y, int Width, int Height)? FindBadgeInterior(
            Screenshot shot,
            (int X, int Y, int Width, int Height) window
        )
        {
            var (left, top, right, bottom) = LargestBorderPatch(shot, window);

            bool Column(int x) => Enumerable.Range(top, bottom - top + 1)
                .Count(y => IsBorder(shot[x, y])) * 2 > bottom - top + 1;
            bool Row(int y) => Enumerable.Range(left, right - left + 1)
                .Count(x => IsBorder(shot[x, y])) * 2 > right - left + 1;

            if (InsideOf(left, right, Column) is not { } innerLeft ||
                InsideOf(right, left, Column) is not { } innerRight ||
                InsideOf(top, bottom, Row) is not { } innerTop ||
                InsideOf(bottom, top, Row) is not { } innerBottom)
                return null;

            return innerRight > innerLeft && innerBottom > innerTop
                ? (innerLeft, innerTop, innerRight - innerLeft + 1, innerBottom - innerTop + 1)
                : null;
        }

        /// <summary>
        ///     The first line behind the border, coming from one edge of its box. The border
        ///     may start a little further in: at an uneven scale it bleeds onto a part of the
        ///     next line, and that line belongs to the box without being mostly violet.
        /// </summary>
        private static int? InsideOf(int edge, int opposite, Func<int, bool> isBorderLine)
        {
            var step = Math.Sign(opposite - edge);
            var depth = Math.Abs(opposite - edge) / 4;

            var line = edge;
            while (!isBorderLine(line))
            {
                if (Math.Abs(line - edge) >= depth) return null;
                line += step;
            }

            while (line != opposite && isBorderLine(line)) line += step;
            return line == opposite ? null : line;
        }

        private static (int Left, int Top, int Right, int Bottom) LargestBorderPatch(
            Screenshot shot,
            (int X, int Y, int Width, int Height) window
        )
        {
            var best = (Left: 0, Top: 0, Right: -1, Bottom: -1);
            var most = 0;
            var seen = new HashSet<(int X, int Y)>();
            var open = new Queue<(int X, int Y)>();

            void Visit(int x, int y)
            {
                if (x < window.X || y < window.Y) return;
                if (x >= window.X + window.Width || y >= window.Y + window.Height) return;
                if (IsBorder(shot[x, y]) && seen.Add((x, y))) open.Enqueue((x, y));
            }

            for (var startY = window.Y; startY < window.Y + window.Height; startY++)
            for (var startX = window.X; startX < window.X + window.Width; startX++)
            {
                Visit(startX, startY);
                var box = (Left: startX, Top: startY, Right: startX, Bottom: startY);
                var size = 0;

                while (open.TryDequeue(out var point))
                {
                    size++;
                    box = (Math.Min(box.Left, point.X), Math.Min(box.Top, point.Y),
                        Math.Max(box.Right, point.X), Math.Max(box.Bottom, point.Y));
                    for (var dy = -1; dy <= 1; dy++)
                    for (var dx = -1; dx <= 1; dx++)
                        Visit(point.X + dx, point.Y + dy);
                }

                if (size <= most) continue;
                most = size;
                best = box;
            }

            return best;
        }

        private static bool IsBorder((byte R, byte G, byte B) color)
        {
            return color.B >= BadgeBlue && color.B > color.G + BadgeBlueOverGreen && color.R > color.G;
        }

        private static bool IsInk((byte R, byte G, byte B) color)
        {
            return color.G >= InkGreen && color.B <= color.G + InkBlueOverGreen;
        }

        /// <summary>
        ///     The strip beside the loot tab in which its badge can stand, in points of the
        ///     capture - see <see cref="HasBadgeBox" /> for why it ends where it does.
        /// </summary>
        private static (int X, int Y, int Width, int Height) BadgeWindow(
            (int X, int Y, int Width, int Height) area,
            TextLine tab,
            TextLine? next,
            int reach
        )
        {
            var from = tab.X + tab.Width;
            var to = Math.Min(Math.Min(next?.X ?? int.MaxValue, from + reach), area.Width);
            return (area.X + from, area.Y, Math.Max(0, to - from), area.Height);
        }

        /// <summary>
        ///     Picks the loot tab, its badge and the next line to the right out of one reading.
        ///     <c>Tab</c> null means the word was not there at all - a different screen, and
        ///     then "no chests" would be a statement we do not have.
        /// </summary>
        private static (TextLine? Tab, int? Badge, TextLine? Next) BadgeIn(
            IReadOnlyList<TextLine> lines, int reach)
        {
            // The word and not a box: the bar reflows, SAMMLUNG gets its
            // own badge, the tab shifts to the right. Which word stands there depends
            // on the client language and is therefore in GameVocabulary.
            // Accent-insensitive, since there are versions in which the tab carries one:
            // in Spanish it is called BOTIN with an accent on the I, and whether the recognition
            // reads that along is not reliable.
            var tab = lines.FirstOrDefault(line =>
                TextNormalisation.ContainsWord(line.Text, GameVocabulary.Current.LootTab));
            if (tab == null) return (null, null, null);

            // Right of the word start and within reach - so that the badge
            // of SAMMLUNG, which stands to its left, falls away, and the divider behind it too.
            var limit = tab.X + tab.Width + reach;
            var badge = lines.FirstOrDefault(line =>
                line.X > tab.X && line.X < limit &&
                line.Text.Length > 0 && line.Text.All(char.IsAsciiDigit));

            var next = lines
                .Where(line => line.X >= tab.X + tab.Width)
                .OrderBy(line => line.X)
                .FirstOrDefault();

            var value = badge != null && int.TryParse(badge.Text, out var parsed)
                        && parsed is >= 0 and <= 999
                ? parsed
                : (int?)null;

            return (tab, value, next);
        }

        /// <summary>
        ///     Whether a badge stands beside the loot tab - decided on the pixels, because
        ///     text recognition cannot answer it.
        ///     <para>
        ///         <b>Why this exists at all.</b> <c>Windows.Media.Ocr</c> does not return a
        ///         character that stands on its own. Measured on 23.08.2026 at 3440x1440: a
        ///         badge reading <c>9</c> comes back from no magnification between 1 and 12,
        ///         from no crop - not even from one holding <c>BEUTE</c>, the badge and
        ///         <c>REPLAYS</c> at once, which returns the two words and skips the digit
        ///         between them. Two digits read from magnification 3 on. The digit is read by
        ///         a detour (<see cref="ReadLoneDigitAsync" />) that may decline, and "no
        ///         number" must not be allowed to mean "no chests" - that is the false zero
        ///         this check exists to prevent.
        ///     </para>
        ///     <para>
        ///         <b>Where it looks</b>: from the end of the word to the start of the next
        ///         recognised line, at most <c>badgeReach</c> beyond it. The next line is the
        ///         following tab exactly when the badge was not read - which is the case this
        ///         is for - so the window closes before the neighbouring word, whose letters
        ///         are violet too. It also survives the bar reflowing, because both edges come
        ///         out of the same reading.
        ///     </para>
        ///     <para>
        ///         <b>What it counts</b>: the badge has a bright violet border, the empty bar
        ///         has nothing of the sort. Measured in that window: <b>379</b> such pixels of
        ///         6640 with a badge, and <b>0</b> of 3760 beside a tab without one - the
        ///         divider between the tabs included. The threshold sits at one percent, five
        ///         times below the measurement and infinitely above the counter-measurement.
        ///     </para>
        /// </summary>
        private static bool HasBadgeBox(
            Screenshot shot,
            (int X, int Y, int Width, int Height) window
        )
        {
            var violet = 0;
            var total = 0;

            for (var px = window.X; px < window.X + window.Width; px++)
            for (var py = window.Y; py < window.Y + window.Height; py++)
            {
                if (px < 0 || py < 0 || px >= shot.Width || py >= shot.Height) continue;

                total++;
                if (IsBorder(shot[px, py])) violet++;
            }

            var share = total == 0 ? 0 : (double)violet / total;
            Log.Debug("Loot: badge box {Violet} of {Total} pixels = {Share:P1} in {From}..{To}",
                violet, total, share, window.X, window.X + window.Width);

            return share >= BadgePixelShare;
        }

        /// <summary>
        ///     All digits of a line into one number. Separators are thrown out - the game
        ///     writes "3.835", and the recognition occasionally turns that into "17,4" for 174. A
        ///     period is never a comma here: HotS shows no decimal places.
        /// </summary>
        private static int? Number(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;

            var digits = new string(text.Where(char.IsAsciiDigit).ToArray());
            return digits.Length is > 0 and <= 9 && int.TryParse(digits, out var value) ? value : null;
        }
    }
}
