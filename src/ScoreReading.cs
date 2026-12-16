using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;

namespace MahjongAssistant
{
    internal static class ScoreReading
    {
        private const int FarScoreHeight = 21; // Skip the turn highlight above the upside-down score.
        private static readonly Rectangle[] ScoreBoxes = {
            new Rectangle(690, 357, 90, 23), new Rectangle(654, 282, 34, 74),
            new Rectangle(690, 265, 90, 26), new Rectangle(782, 280, 30, 74)
        };
        private static readonly Rectangle DepositsBox = new Rectangle(62, 104, 70, 35);
        private static readonly Rectangle HonbaBox = new Rectangle(165, 104, 68, 35);
        private static readonly double[] ScorePitch = { 11.9, 8.3, 11.2, 8.1 };
        private static readonly double[] ScoreShear = { 0, .10, 0, -.11 };
        private static readonly int[] ColumnThresholds = { 2, 1, 3 };
        private static readonly double[] SpacingOffsets = { -1.2, -.6, 0, .6, 1.2 };
        private static readonly int[] BitCounts = Enumerable.Range(0, 1024).Select(BitCount).ToArray();
        private static readonly Dictionary<string, int[][][]> Templates = LoadTemplates();

        internal static int ReadWind(BoardView board)
        {
            var ink = new InkStrip(board, new Rectangle(702, 296, 25, 30), 0, Cyan);
            int[] glyph = ink.WholeGlyph(12);
            if (glyph == null) return -1;
            int[] wind = ReadDigits(new[] { glyph }, Templates["wind"], .62, .08);
            return wind == null ? -1 : 27 + wind[0];
        }

        internal static MatchLength ReadMatchLength(BoardView board, bool mobileLayout = false)
        {
            // The amber caption beneath the indicators gives the match format. The wind in the center gives the current round.
            var ink = new InkStrip(board, new Rectangle(32, 148, 189, 30), 0, Gold);
            int[][][] templates = Templates["mode"];
            MatchLength length = MatchLength.Unknown;
            for (int threshold = 1; threshold <= 2; threshold++)
            {
                int[][] glyphs = ink.Glyphs(threshold, 11, maxGap: 2);
                int first = glyphs.Length - 3;
                if (first < 0 || Similarity(glyphs[first + 1], templates)[1] < .57) continue;
                double[] prefix = Similarity(glyphs[first], templates);
                if (prefix[0] < (mobileLayout ? .46 : .60)
                    || (mobileLayout && prefix[0] - prefix.Skip(1).Max() < .12)) continue;
                double[] wind = Similarity(glyphs[first + 2], templates);
                if (Math.Max(wind[2], wind[3]) < .63 || Math.Abs(wind[2] - wind[3]) < .11) continue;
                MatchLength candidate = wind[2] > wind[3] ? MatchLength.East : MatchLength.South;
                if (length != MatchLength.Unknown && candidate != length) return MatchLength.Unknown;
                length = candidate;
            }
            return length;
        }

        internal static int ReadRemaining(BoardView board, bool mobileLayout = false)
        {
            int remaining = WallCounter(board, mobileLayout, false);
            return remaining >= 0 || !mobileLayout ? remaining : WallCounter(board, true, true);
        }

        private static int WallCounter(BoardView board, bool mobileLayout, bool filtered)
        {
            var ink = new InkStrip(board, new Rectangle(727, 326, 42, 25), 0, Cyan, filtered: filtered);
            int[][] glyphs = ink.Glyphs(1, 8, maxGap: 1);
            if (glyphs.Length != 2) return -1;
            int[] digits = ReadDigits(glyphs, Templates["wall"], .64, mobileLayout ? .065 : .11);
            if (digits == null) return -1;
            int remaining = 10 * digits[0] + digits[1];
            return remaining <= 70 ? remaining : -1;
        }

        internal static MatchPosition Read(BoardView board, BoardView hud, int roundWind, int seatWind, MatchLength length = MatchLength.Unknown)
        {
            if (roundWind < 27 || roundWind > 28 || seatWind < 27 || seatWind > 30) return null;
            bool mobileLayout = hud != board;
            int ordinal = RoundOrdinal(board, mobileLayout, false);
            if (ordinal < 0 && mobileLayout) ordinal = RoundOrdinal(board, true, true);
            if (ordinal < 0) return null;
            int hand = ordinal - 1;
            int pot = Counter(hud, DepositsBox, mobileLayout);
            if (pot > 30) return null;

            KeyValuePair<int, double>[][] candidates;
            int[] scores = ReadScores(board, pot, mobileLayout, false, out candidates);
            if (scores == null && mobileLayout)
            {
                // Interpolating the source pixels restores narrow gold strokes lost in the first sampling pass.
                KeyValuePair<int, double>[][] filtered;
                scores = ReadScores(board, pot, mobileLayout, true, out filtered);
                if (scores == null && pot >= 0)
                {
                    var agreeing = candidates.Select((seat, index) => seat.Join(filtered[index], reading => reading.Key,
                        reading => reading.Key, (a, b) => new KeyValuePair<int, double>(a.Key, (a.Value + b.Value) / 2)).ToArray()).ToArray();
                    scores = ResolveScores(agreeing, pot, ScoreMargin(board));
                    if (scores == null) scores = RecoverScores(board, pot, candidates, filtered);
                }
            }
            if (scores == null) return null;

            int honba = Counter(hud, HonbaBox, mobileLayout);
            int dealer = seatWind - 27;
            return new MatchPosition((roundWind - 27) * 4 + hand, Math.Max(0, honba), dealer,
                (dealer + hand) % 4, scores, (100000 - scores.Sum()) / 1000, length, honbaKnown: honba >= 0);
        }

        private static int RoundOrdinal(BoardView board, bool mobileLayout, bool filtered)
        {
            var ink = new InkStrip(board, new Rectangle(727, 296, 18, 26), 0, Cyan, filtered: filtered);
            int[][] glyphs = ink.Glyphs(1, 9);
            if (glyphs.Length != 1) return -1;
            double minimum = mobileLayout ? .55 : .64;
            int[] ordinal = ReadDigits(glyphs, Templates["ordinal"], minimum, .14)
                ?? ReadDigits(glyphs, Templates["round"], minimum, .12);
            return ordinal != null && ordinal[0] >= 1 && ordinal[0] <= 4 ? ordinal[0] : -1;
        }

        private static int[] ReadScores(BoardView board, int pot, bool mobileLayout, bool filtered,
            out KeyValuePair<int, double>[][] candidates)
        {
            var displays = ScoreBoxes.Select((box, seat) => new InkStrip(board, box, seat, Gold,
                seat == 2 ? FarScoreHeight : int.MaxValue, filtered: filtered)).ToArray();
            int[] scores = displays.Select(display => DirectScore(display, board.Bounds.Width)).ToArray();
            candidates = null;
            if (scores.All(score => score >= 0) && ValidTotal(100000 - scores.Sum(), pot)) return scores;

            candidates = displays.Select((display, seat) => ScoreCandidates(board, display, seat, filtered)).ToArray();
            double margin = ScoreMargin(board);
            int[] resolved = ResolveScores(candidates, pot, pot < 0 ? margin + .01 : margin);
            // On a scaled mobile frame the joint margin can be small even when two digit readers agree.
            if (resolved == null && mobileLayout && pot >= 0 && candidates.All(seat => seat.Length > 0)
                && ValidTotal(100000 - candidates.Sum(seat => seat[0].Key), pot))
            {
                bool[] confirmed = candidates.Select((seat, index) => seat[0].Key == scores[index]).ToArray();
                if (confirmed.Count(value => value) >= 2)
                    resolved = ResolveScores(candidates.Select((seat, index) => confirmed[index]
                        ? new[] { seat[0] } : seat).ToArray(), pot, margin);
            }
            return resolved;
        }

        private static double ScoreMargin(BoardView board) { return board.Bounds.Width < 1120 ? .015 : .008; }

        private static int[] RecoverScores(BoardView board, int pot, KeyValuePair<int, double>[][] nearest,
            KeyValuePair<int, double>[][] filtered)
        {
            // Normalizing the viewport can duplicate or drop columns in the narrow, rotated scores.
            // Read the pixels of each score directly before comparing the four-score totals again.
            var candidates = new KeyValuePair<int, double>[4][];
            for (int seat = 0; seat < candidates.Length; seat++)
            {
                int limit = seat == 2 ? FarScoreHeight : int.MaxValue;
                var original = InkStrip.FromSourcePixels(board, ScoreBoxes[seat], seat, Gold, limit, 0);
                var upright = ScoreShear[seat] == 0 ? original
                    : InkStrip.FromSourcePixels(board, ScoreBoxes[seat], seat, Gold, limit, ScoreShear[seat]);
                candidates[seat] = ScoreCandidates(original, upright, seat);
            }

            double required = ScoreMargin(board);
            double sourceMargin;
            int[] best = RankScores(candidates, pot, out sourceMargin);
            if (sourceMargin <= 0) return null;
            if (sourceMargin >= required) return best;

            // Combine smaller margins only when the samplings favor the same complete tuple.
            double filteredMargin;
            int[] filteredBest = RankScores(filtered, pot, out filteredMargin);
            if (filteredMargin <= 0 || !best.SequenceEqual(filteredBest)) return null;
            if (sourceMargin + filteredMargin >= required) return best;

            double nearestMargin;
            int[] nearestBest = RankScores(nearest, pot, out nearestMargin);
            return nearestMargin > 0 && best.SequenceEqual(nearestBest)
                && sourceMargin + filteredMargin + nearestMargin >= required ? best : null;
        }

        private static int DirectScore(InkStrip display, int viewportWidth)
        {
            int[][][] model = Templates["baseline"];
            double minimum = viewportWidth < 1120 ? .63 : .54;
            foreach (int threshold in ColumnThresholds)
            {
                int[][] glyphs = display.Glyphs(threshold, 8);
                if (glyphs.Length == 0 || glyphs.Length == 2 || glyphs.Length > 6) continue;
                int[] digits = ReadDigits(glyphs, model, minimum, .035);
                if (digits == null || (digits.Length > 1 && digits[0] == 0)) continue;
                int value = digits.Aggregate(0, (total, digit) => 10 * total + digit);
                if (value <= 100000 && value % 100 == 0) return value;
            }
            return -1;
        }

        private static KeyValuePair<int, double>[] ScoreCandidates(BoardView board, InkStrip original, int seat, bool filtered)
        {
            // The side digits lean after rotation.
            int limit = seat == 2 ? FarScoreHeight : int.MaxValue;
            var upright = ScoreShear[seat] == 0 ? original : new InkStrip(board, ScoreBoxes[seat], seat, Gold, limit, ScoreShear[seat], filtered);
            return ScoreCandidates(original, upright, seat);
        }

        private static KeyValuePair<int, double>[] ScoreCandidates(InkStrip original, InkStrip upright, int seat)
        {
            int[][][] model = Templates[seat % 2 == 0 ? "horizontal" : "vertical"];
            var candidates = new Dictionary<int, double>();
            foreach (int threshold in ColumnThresholds) AddScores(original.Glyphs(threshold, 8), model, candidates);
            foreach (int[][] glyphs in upright.SpacedGlyphs(ScorePitch[seat])) AddScores(glyphs, model, candidates);
            return candidates.OrderByDescending(item => item.Value).ThenByDescending(item => item.Key).Take(9).ToArray();
        }

        private static void AddScores(int[][] glyphs, int[][][] model, Dictionary<int, double> candidates)
        {
            int count = glyphs.Length;
            if (count == 0 || count == 2 || count > 6) return;
            var partial = new List<KeyValuePair<int, double>> { new KeyValuePair<int, double>(0, 0) };
            for (int i = 0; i < count; i++)
            {
                double[] similarity = Similarity(glyphs[i], model);
                double best = similarity.Max();
                // Legal point totals end in 00. Preserve near matches so all four readings can be checked together.
                IEnumerable<int> digits = i >= count - 2
                    ? (similarity[0] >= .48 && best - similarity[0] <= .13 ? new[] { 0 } : new int[0])
                    : Enumerable.Range(i == 0 ? 1 : 0, i == 0 ? 9 : 10)
                        .Where(digit => similarity[digit] >= .49 && best - similarity[digit] <= .12)
                        .OrderByDescending(digit => similarity[digit]).ThenByDescending(digit => digit).Take(3);
                partial = partial.SelectMany(prefix => digits.Select(digit =>
                    new KeyValuePair<int, double>(prefix.Key * 10 + digit, prefix.Value + similarity[digit]))).ToList();
                if (partial.Count == 0) return;
            }
            foreach (var points in partial)
            {
                if (points.Key > 100000) continue;
                double previous;
                double quality = points.Value / count;
                if (!candidates.TryGetValue(points.Key, out previous) || quality > previous) candidates[points.Key] = quality;
            }
        }

        private static int[] ResolveScores(KeyValuePair<int, double>[][] candidates, int pot, double margin)
        {
            double gap;
            int[] result = RankScores(candidates, pot, out gap);
            return gap >= margin ? result : null;
        }

        private static int[] RankScores(KeyValuePair<int, double>[][] candidates, int pot, out double gap)
        {
            int[] result = null;
            double best = 0, runnerUp = 0;
            foreach (var self in candidates[0])
                foreach (var left in candidates[1])
                    foreach (var across in candidates[2])
                        foreach (var right in candidates[3])
                        {
                            int missing = 100000 - self.Key - left.Key - across.Key - right.Key;
                            if (!ValidTotal(missing, pot)) continue;
                            double quality = (self.Value + left.Value + across.Value + right.Value) / 4;
                            if (quality > best)
                            {
                                runnerUp = best;
                                best = quality;
                                result = new[] { self.Key, left.Key, across.Key, right.Key };
                            }
                            else runnerUp = Math.Max(quality, runnerUp);
                        }
            gap = best - runnerUp;
            return result;
        }

        private static bool ValidTotal(int missing, int pot)
        {
            // A standard four-player table conserves 100,000 points including riichi sticks.
            return missing >= 0 && missing <= 30000 && missing % 1000 == 0 && (pot < 0 || missing == pot * 1000);
        }

        private static int Counter(BoardView board, Rectangle box, bool mobileLayout)
        {
            int count = CountDigits(new InkStrip(board, box, 0, Paper));
            return count >= 0 || !mobileLayout ? count : CountDigits(new InkStrip(board, box, 0, Paper, filtered: true));
        }

        private static int CountDigits(InkStrip ink)
        {
            int[][] glyphs = ink.Glyphs(1, 17);
            if (glyphs.Length == 0 || glyphs.Length > 2) return -1;
            int[] digits = ReadDigits(glyphs, Templates["counter"], .68, .09);
            if (digits == null || (digits.Length == 2 && digits[0] == 0)) return -1;
            return digits.Length == 1 ? digits[0] : digits[0] * 10 + digits[1];
        }

        private static int[] ReadDigits(int[][] glyphs, int[][][] templates, double minimum, double margin)
        {
            var digits = new int[glyphs.Length];
            for (int i = 0; i < glyphs.Length; i++)
            {
                double[] scores = Similarity(glyphs[i], templates);
                int[] order = Enumerable.Range(0, scores.Length).OrderByDescending(digit => scores[digit]).Take(2).ToArray();
                if (scores[order[0]] < minimum || scores[order[0]] - scores[order[1]] < margin) return null;
                digits[i] = order[0];
            }
            return digits;
        }

        private static double[] Similarity(int[] glyph, int[][][] templates)
        {
            var scores = new double[templates.Length];
            for (int digit = 0; digit < scores.Length; digit++)
                foreach (int[] template in templates[digit])
                {
                    int overlap = 0, union = 0;
                    for (int row = 0; row < glyph.Length; row++)
                    {
                        overlap += BitCounts[glyph[row] & template[row]];
                        union += BitCounts[glyph[row] | template[row]];
                    }
                    scores[digit] = Math.Max(scores[digit], (double)overlap / union);
                }
            return scores;
        }

        private static int BitCount(int bits)
        {
            int count = 0;
            while (bits != 0) { bits &= bits - 1; count++; }
            return count;
        }

        private static Dictionary<string, int[][][]> LoadTemplates()
        {
            var models = new Dictionary<string, List<int[]>[]>();
            using (var reader = new StreamReader(typeof(ScoreReading).Assembly.GetManifestResourceStream("MahjongAssistant.ScoreGlyphs")))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.Length == 0 || line[0] == '#') continue;
                    string[] fields = line.Split('\t');
                    string bank = fields[0];
                    List<int[]>[] digits;
                    if (!models.TryGetValue(bank, out digits))
                    {
                        digits = Enumerable.Range(0, 10).Select(_ => new List<int[]>()).ToArray();
                        models.Add(bank, digits);
                    }
                    string mask = fields[2];
                    digits[Int32.Parse(fields[1])].Add(Enumerable.Range(0, 14)
                        .Select(row => Convert.ToInt32(mask.Substring(3 * row, 3), 16)).ToArray());
                }
            }
            return models.ToDictionary(bank => bank.Key, bank => bank.Value.Select(digit => digit.ToArray()).ToArray());
        }

        private static bool Gold(int color)
        {
            int r = color >> 16 & 255, g = color >> 8 & 255, b = color & 255;
            return r >= 142 && g >= 92 && r - g >= 8 && g - b >= 22 && r - b >= 44;
        }

        private static bool Cyan(int color)
        {
            int r = color >> 16 & 255, g = color >> 8 & 255, b = color & 255;
            return g >= 106 && g - r >= 29 && b - r >= 22;
        }

        private static bool Paper(int color)
        {
            return Pixels.MinChannel(color) > 162 && Pixels.MaxChannel(color) - Pixels.MinChannel(color) < 60;
        }

        private sealed class InkStrip
        {
            private readonly bool[,] mask;
            private readonly int[] columnInk;
            private readonly int width;
            private readonly int height;
            private readonly double widthScale;
            private readonly double heightScale;

            internal static InkStrip FromSourcePixels(BoardView board, Rectangle box, int rotation, Func<int, bool> hasInk,
                int maxHeight, double shear)
            {
                Rectangle bounds = board.Bounds;
                double horizontal = (double)bounds.Width / BoardView.Width;
                double vertical = (double)bounds.Height / BoardView.Height;
                var crop = Rectangle.FromLTRB(bounds.Left + (int)Math.Round(box.Left * horizontal),
                    bounds.Top + (int)Math.Round(box.Top * vertical), bounds.Left + (int)Math.Round(box.Right * horizontal),
                    bounds.Top + (int)Math.Round(box.Bottom * vertical));
                Pixels frame = board.Frame;
                return new InkStrip(crop, rotation, (x, y) => frame.Data[y * frame.Width + x], hasInk,
                    maxHeight, shear, horizontal, vertical);
            }

            internal InkStrip(BoardView board, Rectangle box, int rotation, Func<int, bool> hasInk,
                int maxHeight = int.MaxValue, double shear = 0, bool filtered = false)
                : this(box, rotation, filtered ? (Func<int, int, int>)board.FilteredPixel : board.Pixel, hasInk, maxHeight, shear, 1, 1)
            {
            }

            private InkStrip(Rectangle box, int rotation, Func<int, int, int> pixel, Func<int, bool> hasInk,
                int maxHeight, double shear, double horizontal, double vertical)
            {
                bool sideways = rotation % 2 != 0;
                width = sideways ? box.Height : box.Width;
                height = sideways ? box.Width : box.Height;
                widthScale = sideways ? vertical : horizontal;
                heightScale = sideways ? horizontal : vertical;
                if (maxHeight != int.MaxValue) height = Math.Min(height, (int)Math.Round(maxHeight * heightScale));
                mask = new bool[width, height];
                columnInk = new int[width];
                for (int y = 0; y < height; y++)
                {
                    int shift = (int)Math.Round((y - 17 * heightScale) * shear * widthScale / heightScale);
                    for (int x = Math.Max(0, -shift); x < Math.Min(width, width - shift); x++)
                    {
                        int u = x + shift;
                        int left = rotation == 0 ? box.Left + u : rotation == 1 ? box.Right - 1 - y
                            : rotation == 2 ? box.Right - 1 - u : box.Left + y;
                        int top = rotation == 0 ? box.Top + y : rotation == 1 ? box.Top + u
                            : rotation == 2 ? box.Bottom - 1 - y : box.Bottom - 1 - u;
                        if (!hasInk(pixel(left, top))) continue;
                        mask[x, y] = true;
                        columnInk[x]++;
                    }
                }
            }

            internal int[][] Glyphs(int minColumnInk, int minHeight, int maxGap = 0)
            {
                minColumnInk = Math.Max(1, (int)Math.Round(minColumnInk * heightScale));
                var glyphs = new List<int[]>();
                int start = -1;
                int lastInk = -1;
                for (int x = 0; x <= width; x++)
                {
                    if (x < width && columnInk[x] >= minColumnInk)
                    {
                        if (start < 0) start = x;
                        lastInk = x;
                    }
                    else if (start >= 0 && (x == width || x - lastInk > maxGap))
                    {
                        int[] glyph = Stencil(start, lastInk + 1, minHeight);
                        if (glyph != null) glyphs.Add(glyph);
                        start = -1;
                    }
                }
                return glyphs.ToArray();
            }

            internal int[] WholeGlyph(int minHeight) { return Stencil(0, width, minHeight); }

            internal IEnumerable<int[][]> SpacedGlyphs(double pitch)
            {
                // Projecting whole columns can split a thin digit or join neighboring glyphs at low resolution.
                int start = Array.FindIndex(columnInk, count => count > 0);
                if (start < 0) yield break;
                int end = Array.FindLastIndex(columnInk, count => count > 0) + 1;
                pitch *= widthScale;
                int countDigits = (int)Math.Round((end - start + widthScale) / pitch);
                if (countDigits < 3 || countDigits > 6) yield break;
                foreach (double offset in SpacingOffsets)
                {
                    double spacing = (end - start + (1.4 + offset) * widthScale) / countDigits;
                    if (spacing < pitch * .72 || spacing > pitch * 1.14) continue;
                    var glyphs = new int[countDigits][];
                    int left = start;
                    for (int digit = 0; digit < countDigits; digit++)
                    {
                        int right = (int)Math.Round(end - (countDigits - 1 - digit) * spacing);
                        if (right <= left) break;
                        glyphs[digit] = Stencil(left, right, 8);
                        if (glyphs[digit] == null) break;
                        left = right;
                    }
                    if (glyphs[countDigits - 1] != null) yield return glyphs;
                }
            }

            private int[] Stencil(int start, int end, int minHeight)
            {
                int top = height, bottom = 0, left = end, right = start;
                for (int y = 0; y < height; y++)
                    for (int x = start; x < end; x++)
                        if (mask[x, y])
                        {
                            top = Math.Min(top, y);
                            bottom = y + 1;
                            left = Math.Min(left, x);
                            right = Math.Max(right, x + 1);
                        }
                if (bottom - top < Math.Round(minHeight * heightScale)) return null;

                int charWidth = right - left, charHeight = bottom - top;
                var stencil = new int[14];
                for (int y = 0; y < stencil.Length; y++)
                    for (int x = 0; x < 10; x++)
                    {
                        int hits = 0;
                        for (int dy = 0; dy < 3; dy++)
                            for (int dx = 0; dx < 3; dx++)
                                if (mask[left + (int)((3 * x + dx + .5) * charWidth / 30),
                                    top + (int)((3 * y + dy + .5) * charHeight / 42)]) hits++;
                        if (hits >= 5) stencil[y] |= 1 << x;
                    }
                return stencil;
            }
        }
    }
}
