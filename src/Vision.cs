using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;

namespace MahjongAssistant
{
    internal sealed partial class Pixels
    {
        internal readonly int Width;
        internal readonly int Height;
        internal readonly int[] Data;

        internal Pixels(int width, int height)
        {
            Width = width;
            Height = height;
            Data = new int[width * height];
        }

        internal bool CopyRgba(byte[] source, int length, int rowStride, int pixelStride)
        {
            int rowBytes = (Width - 1) * pixelStride + 4;
            if (pixelStride < 4 || rowStride < rowBytes || length > source.Length || length < (Height - 1) * rowStride + rowBytes)
                return false;
            for (int y = 0, target = 0; y < Height; y++)
                for (int x = 0, origin = y * rowStride; x < Width; x++, origin += pixelStride)
                    Data[target++] = source[origin + 3] << 24 | source[origin] << 16 | source[origin + 1] << 8 | source[origin + 2];
            return true;
        }

        internal static int MinChannel(int color)
        {
            return Math.Min(color & 255, Math.Min(color >> 8 & 255, color >> 16 & 255));
        }

        internal static int MaxChannel(int color)
        {
            return Math.Max(color & 255, Math.Max(color >> 8 & 255, color >> 16 & 255));
        }

        internal static bool IsPaper(int color)
        {
            int low = MinChannel(color);
            return low >= 161 && MaxChannel(color) - low <= 32;
        }
    }

    internal sealed class Features
    {
        private const int GridWidth = 18;
        private const int GridHeight = 24;
        private const int SampleWidth = GridWidth * 2;
        private const int SampleHeight = GridHeight * 2;
        internal readonly byte[] Cells;
        internal readonly double Aspect;
        internal readonly bool Blank;

        internal Features(byte[] cells, double aspect)
        {
            Cells = cells;
            Aspect = aspect;
            Blank = cells.All(value => value == 0);
        }

        internal static Features FromFace(Func<int, int, int> pixel, Rectangle face, int clockwise)
        {
            var raw = new int[SampleWidth * SampleHeight];
            var brightness = new int[256];
            for (int y = 0; y < SampleHeight; y++)
            {
                for (int x = 0; x < SampleWidth; x++)
                {
                    double u = (x + 0.5) / SampleWidth;
                    double v = (y + 0.5) / SampleHeight;
                    double sourceX = clockwise == 1 ? v : clockwise == 2 ? 1 - u : clockwise == 3 ? 1 - v : u;
                    double sourceY = clockwise == 1 ? 1 - u : clockwise == 2 ? 1 - v : clockwise == 3 ? u : v;
                    int color = pixel(face.X + (int)(sourceX * face.Width), face.Y + (int)(sourceY * face.Height));
                    raw[y * SampleWidth + x] = color;
                    brightness[Pixels.MinChannel(color)]++;
                }
            }

            int paper = 255;
            int above = brightness[paper];
            while (paper > 0 && above < raw.Length / 4) above += brightness[--paper];
            var ink = new double[raw.Length];
            var red = new double[raw.Length];
            var green = new double[raw.Length];
            var columns = new double[SampleWidth];
            var rows = new double[SampleHeight];
            double total = 0;
            for (int index = 0; index < raw.Length; index++)
            {
                int color = raw[index];
                int r = color >> 16 & 255;
                int g = color >> 8 & 255;
                int b = color & 255;
                double value = Unit((paper - Math.Min(r, Math.Min(g, b)) - 26) / 120.0);
                ink[index] = value;
                red[index] = value * Unit((r - Math.Max(g, b) - 12) / 58.0);
                green[index] = value * Unit((g - Math.Max(r, b) - 10) / 49.0);
                columns[index % SampleWidth] += value;
                rows[index / SampleWidth] += value;
                total += value;
            }

            var cells = new byte[GridWidth * GridHeight * 3];
            if (total < raw.Length * 0.019) return new Features(cells, 1);
            int left = Trim(columns, total * 0.012, false);
            int right = Trim(columns, total * 0.012, true);
            int top = Trim(rows, total * 0.012, false);
            int bottom = Trim(rows, total * 0.012, true);
            int spanX = Math.Max(1, right - left + 1);
            int spanY = Math.Max(1, bottom - top + 1);
            for (int y = 0; y < GridHeight; y++)
            {
                for (int x = 0; x < GridWidth; x++)
                {
                    int index = (y * GridWidth + x) * 3;
                    double sx = left - 0.5 + spanX * (x + 0.5) / GridWidth;
                    double sy = top - 0.5 + spanY * (y + 0.5) / GridHeight;
                    cells[index] = Sample(ink, sx, sy);
                    cells[index + 1] = Sample(red, sx, sy);
                    cells[index + 2] = Sample(green, sx, sy);
                }
            }
            return new Features(cells, (double)spanX * SampleHeight / (spanY * SampleWidth));
        }

        private static int Trim(double[] weights, double limit, bool fromEnd)
        {
            for (int step = 0; step < weights.Length; step++)
            {
                int index = fromEnd ? weights.Length - step - 1 : step;
                limit -= weights[index];
                if (limit < 0) return index;
            }
            return 0;
        }

        private static byte Sample(double[] channel, double x, double y)
        {
            x = Math.Max(0, Math.Min(SampleWidth - 1, x));
            y = Math.Max(0, Math.Min(SampleHeight - 1, y));
            int x0 = (int)x;
            int y0 = (int)y;
            int x1 = Math.Min(x0 + 1, SampleWidth - 1);
            int y1 = Math.Min(y0 + 1, SampleHeight - 1);
            double top = channel[y0 * SampleWidth + x0] * (1 - (x - x0)) + channel[y0 * SampleWidth + x1] * (x - x0);
            double bottom = channel[y1 * SampleWidth + x0] * (1 - (x - x0)) + channel[y1 * SampleWidth + x1] * (x - x0);
            return (byte)Math.Round(255 * (top * (1 - (y - y0)) + bottom * (y - y0)));
        }

        private static double Unit(double value) { return Math.Max(0, Math.Min(1, value)); }
    }

    internal sealed class TileMatch
    {
        internal readonly int Face;
        internal readonly double Error;
        internal readonly double Margin;
        internal TileMatch(int face, double error, double margin) { Face = face; Error = error; Margin = margin; }

        internal bool Reliable { get { return Face >= 0 && Error <= 0.46 && Margin >= (Error <= 0.25 ? 0.022 : 0.038); } }
        internal bool RiverReliable { get { return Face >= 0 && Error <= 0.49 && Margin >= 0.048; } }
        public override string ToString() { return (Face >= 0 ? Tiles.Code(Face) : "?") + " " + Error.ToString("F2") + " Δ" + Margin.ToString("F2"); }
    }

    internal sealed class TileMatcher
    {
        private readonly Features[] library = new Features[Tiles.Faces];

        internal TileMatcher()
        {
            using (var stream = typeof(TileMatcher).Assembly.GetManifestResourceStream("MahjongAssistant.TileModel"))
            {
                if (stream == null) throw new InvalidDataException("找不到牌面识别特征。");
                using (var reader = new StreamReader(stream))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        string[] columns = line.Split('\t');
                        int face = Int32.Parse(columns[0], System.Globalization.CultureInfo.InvariantCulture);
                        double aspect = Double.Parse(columns[1], System.Globalization.CultureInfo.InvariantCulture);
                        library[face] = new Features(Convert.FromBase64String(columns[2]), aspect);
                    }
                }
            }
            if (library.Any(feature => feature == null)) throw new InvalidDataException("牌面识别特征缺失。");
        }

        internal TileMatch Match(Func<int, int, int> pixel, Rectangle face, int clockwise = 0)
        {
            var features = Features.FromFace(pixel, face, clockwise);
            if (features.Blank) return new TileMatch(31, 0, 1);

            double best = Double.PositiveInfinity;
            double second = Double.PositiveInfinity;
            int bestFace = -1;
            for (int index = 0; index < library.Length; index++)
            {
                Features reference = library[index];
                if (reference.Blank) continue;
                double error = Distance(features, reference);
                if (error < best) { second = best; best = error; bestFace = index; }
                else if (error < second) second = error;
            }
            return new TileMatch(bestFace, best, second - best);
        }

        internal void Measure(Func<int, int, int> pixel, Rectangle face, int clockwise, double[] bestErrors)
        {
            Features sample = Features.FromFace(pixel, face, clockwise);
            if (sample.Blank)
            {
                bestErrors[31] = 0;
                return;
            }
            for (int i = 0; i < library.Length; i++)
                if (!library[i].Blank) bestErrors[i] = Math.Min(bestErrors[i], Distance(sample, library[i]));
        }

        private static double Distance(Features sample, Features reference)
        {
            int difference = 0;
            int mass = 0;
            for (int index = 0; index < sample.Cells.Length; index++)
            {
                int a = sample.Cells[index];
                int b = reference.Cells[index];
                int weight = index < 8 * 18 * 3 ? 3 : 1;
                difference += weight * Math.Abs(a - b);
                mass += weight * (a + b);
            }
            return (double)difference / Math.Max(1, mass) + 0.055 * Math.Abs(Math.Log(sample.Aspect / reference.Aspect));
        }
    }

    internal sealed class BoardView
    {
        internal const int Width = 1468;
        internal const int Height = 826;
        internal readonly Pixels Frame;
        internal readonly Rectangle Bounds;
        private readonly int[] rows = new int[Height];
        private readonly int[] columns = new int[Width];

        internal BoardView(Pixels pixels, Rectangle bounds)
        {
            Frame = pixels;
            Bounds = bounds;
            for (int x = 0; x < Width; x++) columns[x] = bounds.X + (int)((x + 0.5) * bounds.Width / Width);
            for (int y = 0; y < Height; y++) rows[y] = bounds.Y + (int)((y + 0.5) * bounds.Height / Height);
        }

        internal int Pixel(int x, int y)
        {
            return Frame.Data[rows[y] * Frame.Width + columns[x]];
        }

        internal int FilteredPixel(int x, int y)
        {
            double px = Math.Max(Bounds.Left, Math.Min(Bounds.Right - 1, Bounds.X + (x + .5) * Bounds.Width / Width - .5));
            double py = Math.Max(Bounds.Top, Math.Min(Bounds.Bottom - 1, Bounds.Y + (y + .5) * Bounds.Height / Height - .5));
            int left = (int)px, top = (int)py;
            int right = Math.Min(left + 1, Bounds.Right - 1), bottom = Math.Min(top + 1, Bounds.Bottom - 1);
            int topLeft = Frame.Data[top * Frame.Width + left], topRight = Frame.Data[top * Frame.Width + right];
            int bottomLeft = Frame.Data[bottom * Frame.Width + left], bottomRight = Frame.Data[bottom * Frame.Width + right];
            double xf = px - left, yf = py - top;
            int color = 0;
            for (int shift = 16; shift >= 0; shift -= 8)
            {
                double upper = ((topLeft >> shift) & 255) * (1 - xf) + ((topRight >> shift) & 255) * xf;
                double lower = ((bottomLeft >> shift) & 255) * (1 - xf) + ((bottomRight >> shift) & 255) * xf;
                color |= (int)(upper * (1 - yf) + lower * yf + .5) << shift;
            }
            return color;
        }
    }

    internal sealed partial class BoardVision
    {
        private const int HandStart = 169;
        private const double HandPitch = 72.45;
        private const int DrawGap = 23;
        private readonly TileMatcher matcher = new TileMatcher();
        private readonly YoloRiverDetector riverDetector;
        private Size lastFrameSize;
        private Rectangle lastViewport;
        internal string Feedback { get; private set; }
        internal string UnsteadyArea { get; private set; }
        internal MatchLength DetectedLength { get; private set; }

        internal BoardVision(YoloRiverDetector riverDetector = null)
        {
            this.riverDetector = riverDetector;
        }

        internal TableReading Read(Pixels pixels, RectangleF? calibration)
        {
            var size = new Size(pixels.Width, pixels.Height);
            if (size != lastFrameSize)
            {
                lastFrameSize = size;
                lastViewport = Rectangle.Empty;
            }
            Feedback = "请进入四人对局，或用「校准牌桌」选取游戏画面。";
            UnsteadyArea = "牌桌";
            DetectedLength = MatchLength.Unknown;
            bool conflictingCaptions = false;
            foreach (Rectangle bounds in Viewports(pixels, calibration).Distinct())
            {
                if (bounds.Width < 530 || bounds.Height < 300) continue;
                var board = new BoardView(pixels, bounds);
                BoardView hud = FindIndicatorPanel(board);
                MatchLength caption = ScoreReading.ReadMatchLength(hud, hud != board);
                TableReading table = ReadBoard(board, hud, caption);
                if (table == null)
                {
                    if (caption == MatchLength.Unknown) continue;
                    conflictingCaptions |= DetectedLength != MatchLength.Unknown && DetectedLength != caption;
                    DetectedLength = caption;
                    continue;
                }
                DetectedLength = caption;
                lastViewport = bounds;
                return table;
            }
            if (conflictingCaptions) DetectedLength = MatchLength.Unknown;
            return null;
        }

        internal static Rectangle FitBoard(Rectangle area)
        {
            int width = Math.Min(area.Width, (int)Math.Round(area.Height * (16.0 / 9)));
            int height = Math.Min(area.Height, (int)Math.Round(area.Width * (9.0 / 16)));
            return new Rectangle(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height);
        }

        private IEnumerable<Rectangle> Viewports(Pixels pixels, RectangleF? calibration)
        {
            var available = new Rectangle(0, 0, pixels.Width, pixels.Height);
            if (calibration.HasValue)
            {
                RectangleF fraction = calibration.Value;
                yield return Rectangle.Intersect(available, new Rectangle(
                    (int)Math.Round(fraction.X * pixels.Width), (int)Math.Round(fraction.Y * pixels.Height),
                    (int)Math.Round(fraction.Width * pixels.Width), (int)Math.Round(fraction.Height * pixels.Height)));
                yield break;
            }

            if (!lastViewport.IsEmpty && available.Contains(lastViewport)) yield return lastViewport;
            int browserTop = FindBrowserContentTop(pixels);
            if (browserTop > 0)
                yield return FitBoard(new Rectangle(0, browserTop, available.Width, available.Height - browserTop));
            yield return FitBoard(available);
            foreach (int chrome in new[] { 52, 65, 75, 87, 101, 114, 128, 145 })
            {
                if (available.Height - chrome >= 300)
                    yield return FitBoard(new Rectangle(0, chrome, available.Width, available.Height - chrome));
            }
        }

        private static int FindBrowserContentTop(Pixels pixels)
        {
            // A light browser toolbar can sit above the centered game viewport at any DPI.
            int previous = 0;
            for (int y = 32; y <= Math.Min(pixels.Height / 4, 250); y++)
            {
                int light = 0;
                for (int sample = 1; sample <= 9; sample++)
                {
                    int color = pixels.Data[y * pixels.Width + sample * pixels.Width / 12];
                    if (Pixels.MinChannel(color) >= 190 && Pixels.MaxChannel(color) - Pixels.MinChannel(color) <= 40) light++;
                }
                if (previous >= 8 && light <= 1) return y;
                previous = light;
            }
            return 0;
        }

        private static BoardView FindIndicatorPanel(BoardView board)
        {
            Rectangle bounds = board.Bounds;
            if (bounds.Left == 0 || PaperEdges(board, 23, 60, 46, 92) >= 5) return board;

            // In wide mobile layouts the indicator panel stays near the screen edge, outside the centered table.
            double scale = (double)bounds.Width / BoardView.Width;
            int row = (bounds.Top + (int)(43.5 * bounds.Height / BoardView.Height)) * board.Frame.Width;
            int start = 0;
            while (start < bounds.Left)
            {
                if (!Pixels.IsPaper(board.Frame.Data[row + start])) { start++; continue; }
                int end = start + 1;
                while (end < bounds.Left && Pixels.IsPaper(board.Frame.Data[row + end])) end++;
                int left = start - (int)Math.Round(22 * scale);
                if (left >= 0 && end - start >= 33 * scale && end - start <= 44 * scale)
                {
                    var candidate = new BoardView(board.Frame, new Rectangle(left, bounds.Top, bounds.Width, bounds.Height));
                    if (PaperEdges(candidate, 23, 60, 46, 92) >= 5) return candidate;
                }
                start = end;
            }
            return board;
        }

        private TableReading ReadBoard(BoardView board, BoardView hud, MatchLength detectedLength)
        {
            bool blueCloth = Rivers.HasBlueCloth(board);
            if (!HasHandBoundary(board, HandStart, blueCloth)) return null;

            var indicators = new List<int>();
            for (int slot = 0; slot < 5; slot++)
            {
                int offset = 42 * slot;
                var box = blueCloth ? new Rectangle(25 + offset, 46, 31, 47) : new Rectangle(24 + offset, 41, 37, 52);
                bool visibleIndicator = blueCloth ? PaperEdges(hud, 23 + offset, 60 + offset, 46, 92) >= 5
                    : PaperFraction(hud.Pixel, box) >= 0.55 || PaperEdges(hud, 23 + offset, 60 + offset, 46, 92) >= 8;
                if (!visibleIndicator) break;
                TileMatch match = matcher.Match(hud.Pixel, box);
                if (!match.Reliable && match.Error <= .32)
                {
                    // Resampling can move the border into the crop or clip the outer pips.
                    // Accept only if both nearby crops independently confirm the same face.
                    int delta = blueCloth ? 1 : -1;
                    TileMatch first = matcher.Match(hud.Pixel, Rectangle.Inflate(box, delta, delta));
                    TileMatch second = matcher.Match(hud.FilteredPixel, Rectangle.Inflate(box, 2 * delta, 2 * delta));
                    if (first.Reliable && second.Reliable && first.Face == match.Face && second.Face == match.Face
                        && Math.Max(first.Error, second.Error) <= .27) match = first;
                }
                if (!match.Reliable)
                {
                    UnsteadyArea = "第" + (slot + 1) + "张指示牌";
                    Feedback = "宝牌指示牌暂未读稳（" + match + "）。";
                    return null;
                }
                indicators.Add(match.Face);
            }
            if (indicators.Count == 0)
            {
                if (UnsteadyArea == "牌桌") UnsteadyArea = "宝牌区";
                return null;
            }

            // Concealed tiles form a run from HandStart. Open groups farther right must not extend this run.
            int handCount = 0;
            while (handCount < 14 && HasHandBoundary(board, HandStart + (int)Math.Round(handCount * HandPitch),
                blueCloth, checkFaceCoverage: false))
                handCount++;
            if (handCount % 3 == 0)
            {
                UnsteadyArea = "手牌张数";
                Feedback = "手牌张数暂未稳定，请保持游戏画面完整。";
                return null;
            }

            bool packedHand = handCount % 3 == 2;
            var hand = new List<int>(14);
            for (int slot = 0; slot < handCount; slot++)
            {
                int left = HandStart + (int)Math.Round(slot * HandPitch);
                TileMatch match = ReadHandTile(board, left, blueCloth || packedHand);
                if (!match.Reliable)
                {
                    UnsteadyArea = "第" + (slot + 1) + "张手牌";
                    Feedback = "手牌第 " + (slot + 1) + " 张暂未读稳（" + match + "）。";
                    return null;
                }
                hand.Add(match.Face);
            }
            int meldCount = (14 - hand.Count) / 3;
            int drawStart = HandStart + (int)Math.Round(hand.Count * HandPitch) + DrawGap;
            int draw = -1;
            if (!packedHand && HasHandBoundary(board, drawStart, blueCloth))
            {
                TileMatch match = ReadHandTile(board, drawStart, blueCloth);
                if (!match.Reliable)
                {
                    UnsteadyArea = "摸牌区";
                    Feedback = "摸牌区暂未读稳（" + match + "）。";
                    return null;
                }
                draw = hand.Count;
                hand.Add(match.Face);
            }
            var visible = hand.Concat(indicators).ToList();
            if (!Tiles.PhysicalTiles(visible))
            {
                UnsteadyArea = "重复牌数量";
                Feedback = "识别到重复牌超过规则上限，等待画面稳定。";
                return null;
            }
            MeldReading own = MeldReading.Read(board, matcher, Seat.Self, drawStart + 84, meldCount);
            if (meldCount > 0 && !own.HasTiles)
            {
                UnsteadyArea = "自家副露";
                Feedback = "缺少可核对的副露牌面，正在等待完整手牌。";
                return null;
            }
            VisibleMeld[] ownMelds = VerifyMelds(own.Groups, visible);
            int[] melds = ownMelds.Reverse().SelectMany(group => group.Faces.Reverse()).ToArray();
            MeldGroup[] groups = ownMelds.Length == meldCount ? ownMelds.Reverse().Select(group => group.Shape).ToArray() : null;
            var opponentCounts = new int[3];
            var opponentMelds = new VisibleMeld[3][];
            for (int i = 0; i < opponentMelds.Length; i++)
            {
                MeldReading opponent = MeldReading.Read(board, matcher, Advice.Opponents[i]);
                opponentCounts[i] = opponent.Count;
                opponentMelds[i] = VerifyMelds(opponent.Groups, visible);
            }
            RectangleF[] boxes = null;
            bool usesYolo = riverDetector != null && blueCloth && riverDetector.TryDetect(board, out boxes);
            RiverTile[] possibleRiver = (usesYolo ? Rivers.ReadDetections(board, matcher, boxes) : Rivers.Read(board, matcher)).ToArray();
            var totals = new int[Tiles.Kinds];
            var exact = new int[Tiles.Faces];
            foreach (int face in visible.Concat(possibleRiver.Select(tile => tile.Face)))
            {
                totals[Tiles.Kind(face)]++;
                exact[face]++;
            }
            RiverTile[] validRiver = possibleRiver.Where(tile => totals[Tiles.Kind(tile.Face)] <= 4
                && (tile.Face < Tiles.Kinds || exact[tile.Face] == 1)).ToArray();
            bool canDiscard = hand.Count + 3 * meldCount == 14;
            CallOffer offer = CallVision.Read(board, validRiver, canDiscard);
            int[] triplets = ownMelds.Select(meld => meld.Shape).Where(group => group.Open && !group.Sequence && group.Size == 3)
                .Select(group => group.Kind).ToArray();
            if (offer != null && offer.Actions == CallActions.Other
                && !CallAdvisor.HasKanShape(hand, meldCount, canDiscard, triplets, offer.Target)) offer = null;
            int roundWind = ReadRoundWind(board);
            int seatWind = ReadSeatWind(board);
            return new TableReading(hand.ToArray(), indicators.ToArray(), validRiver, draw, meldCount, melds,
                usesYolo, groups != null && groups.Length > 0 ? ownMelds[ownMelds.Length - 1].Restrictions() : null, offer, triplets,
                roundWind, seatWind, groups, opponentCounts,
                match: ScoreReading.Read(board, hud, roundWind, seatWind, detectedLength), detectedLength: detectedLength,
                remaining: ScoreReading.ReadRemaining(board, hud != board), opponentMelds: opponentMelds, completeMeldReading: groups != null,
                layout: LocateHand(board, hand.Count, draw));
        }

        internal static HandLayout LocateHand(BoardView board, int count, int draw)
        {
            var anchors = new Point[count];
            for (int i = 0; i < count; i++)
            {
                int left = HandStart + (int)Math.Round(i * HandPitch) + (i == draw ? DrawGap : 0);
                bool raised = PaperEdges(board, left + 5, left + 65, 689, 698) >= 2;
                anchors[i] = new Point(left + 36, raised ? 679 : 704);
            }
            return new HandLayout(board, anchors, HandPitch);
        }

        private static VisibleMeld[] VerifyMelds(IEnumerable<VisibleMeld> candidates, List<int> visible)
        {
            var confirmed = new List<VisibleMeld>();
            foreach (VisibleMeld group in candidates)
            {
                if (!Tiles.PhysicalTiles(visible.Concat(group.Faces))) continue;
                visible.AddRange(group.Faces);
                confirmed.Add(group);
            }
            return confirmed.ToArray();
        }

        private static readonly int[] EastWindShape = { 0x060, 0x7f0, 0x7fe, 0x7fc, 0xffe, 0xfee, 0x7fe, 0x7fc, 0x3fc, 0x76c, 0xe67, 0xc60 };
        private static readonly int[] SouthWindShape = { 0x060, 0xffc, 0xfff, 0x07e, 0x7f8, 0xede, 0xefe, 0x6fe, 0x7f2, 0x67e, 0x676, 0x600 };

        private static int ReadRoundWind(BoardView board)
        {
            var ink = new bool[25, 30];
            int left = 25, top = 30, right = 0, bottom = 0;
            for (int y = 0; y < 30; y++)
            {
                for (int x = 0; x < 25; x++)
                {
                    int color = board.Pixel(702 + x, 296 + y);
                    int r = color >> 16 & 255;
                    int g = color >> 8 & 255;
                    if (g < 105 || g - r < 35 || (color & 255) - r < 24) continue;
                    ink[x, y] = true;
                    left = Math.Min(left, x);
                    right = Math.Max(right, x + 1);
                    top = Math.Min(top, y);
                    bottom = Math.Max(bottom, y + 1);
                }
            }
            if (right - left < 12 || bottom - top < 12) return ScoreReading.ReadWind(board);

            int eastOverlap = 0, eastUnion = 0, southOverlap = 0, southUnion = 0;
            for (int y = 0; y < 12; y++)
            {
                for (int x = 0; x < 12; x++)
                {
                    int hits = 0;
                    for (int sy = 0; sy < 3; sy++)
                        for (int sx = 0; sx < 3; sx++)
                            if (ink[left + (int)((3 * x + sx + 0.5) * (right - left) / 36),
                                top + (int)((3 * y + sy + 0.5) * (bottom - top) / 36)]) hits++;
                    bool present = hits >= 4;
                    bool east = (EastWindShape[y] & (1 << x)) != 0;
                    bool south = (SouthWindShape[y] & (1 << x)) != 0;
                    if (present || east) eastUnion++;
                    if (present && east) eastOverlap++;
                    if (present || south) southUnion++;
                    if (present && south) southOverlap++;
                }
            }
            double eastScore = (double)eastOverlap / eastUnion;
            double southScore = (double)southOverlap / southUnion;
            if (eastScore >= 0.75 && eastScore > southScore + 0.12) return 27;
            if (southScore >= 0.75 && southScore > eastScore + 0.12) return 28;
            return ScoreReading.ReadWind(board);
        }

        private static int ReadSeatWind(BoardView board)
        {
            // The red East marker identifies the dealer; positions are ordered self, left, across, right.
            var markers = new[] { new Rectangle(615, 386, 24, 16), new Rectangle(629, 245, 21, 20),
                new Rectangle(818, 245, 25, 20), new Rectangle(824, 385, 26, 20) };
            int found = -1;
            for (int seat = 0; seat < markers.Length; seat++)
            {
                Rectangle marker = markers[seat];
                int red = 0;
                for (int y = marker.Top; y < marker.Bottom; y += 2)
                    for (int x = marker.Left; x < marker.Right; x += 2)
                    {
                        int color = board.Pixel(x, y);
                        int r = color >> 16 & 255;
                        int g = color >> 8 & 255;
                        if (r > 132 && g < 97 && r - g > 65) red++;
                    }
                if (red < 12) continue;
                if (found >= 0) return -1;
                found = seat;
            }
            return found < 0 ? -1 : 27 + found;
        }

        private static bool HasHandBoundary(BoardView board, int left, bool blueCloth, bool checkFaceCoverage = true)
        {
            if (blueCloth) return PaperEdges(board, left + 4, left + 67, 728, 807) >= 7;
            int leftPaper = 0;
            int rightPaper = 0;
            for (int y = 729; y <= 808; y += 5)
            {
                if (Pixels.IsPaper(board.Pixel(left + 6, y)) || Pixels.IsPaper(board.Pixel(left + 9, y))) leftPaper++;
                if (Pixels.IsPaper(board.Pixel(left + 62, y)) || Pixels.IsPaper(board.Pixel(left + 65, y))) rightPaper++;
            }
            return leftPaper >= 7 && rightPaper >= 7
                && (!checkFaceCoverage || PaperFraction(board.Pixel, new Rectangle(left + 5, 729, 62, 79)) >= 0.38);
        }

        private static int PaperEdges(BoardView board, int left, int right, int top, int bottom)
        {
            int hits = 0;
            for (int y = top; y <= bottom; y += 5)
                if ((Pixels.IsPaper(board.Pixel(left, y)) || Pixels.IsPaper(board.Pixel(left + 3, y)))
                    && (Pixels.IsPaper(board.Pixel(right, y)) || Pixels.IsPaper(board.Pixel(right - 2, y)))) hits++;
            return hits;
        }

        private TileMatch ReadHandTile(BoardView board, int left, bool compactFace)
        {
            if (compactFace)
            {
                // The narrow crop keeps dense artwork and the tile outline from interfering with one another.
                const int restingTop = 718;
                int faceTop = restingTop;
                for (int y = 689; y <= 704; y++)
                {
                    if (PaperEdges(board, left + 5, left + 65, y, y + 5) != 2) continue;
                    faceTop = y + 7;
                    break;
                }
                var face = new Rectangle(left + 5, faceTop, 62, 98);
                // A replay's orange discard label covers the entire bottom edge, including blank tiles.
                for (int y = face.Bottom - 29; y < face.Bottom - 4; y += 2)
                {
                    int orange = 0;
                    for (int x = face.Left + 2; x < face.Right; x += 6)
                    {
                        int color = board.Pixel(x, y);
                        int r = color >> 16 & 255, g = color >> 8 & 255, b = color & 255;
                        if (r > 185 && g > 64 && r - g > 75 && g - b > 30) orange++;
                    }
                    if (orange < 8) continue;
                    face.Height = y - face.Top - 3;
                    break;
                }
                TileMatch primary = matcher.Match(board.Pixel, face);
                if (primary.Reliable) return primary;
                var innerFace = new Rectangle(face.X + 1, face.Y + 2, face.Width - 2, face.Height - 6);
                TileMatch inset = matcher.Match(board.Pixel, innerFace);
                if (inset.Reliable && inset.Face == primary.Face) return inset;
                if (face.Height < 98) return primary;

                TileMatch aligned = RetryHandTile(board, face, inset);
                if (aligned != null) return aligned;

                // Review badges and an adjacent tile edge can distort the bottom of an otherwise readable face.
                // Require agreement across two crops and a strong match before discarding the lower strip.
                var candidates = new[] { 9, 17, 24 }.Select(trim => matcher.Match(board.Pixel,
                    new Rectangle(face.X, face.Y, face.Width, face.Height - trim)))
                    .Where(match => match.Reliable && match.Error <= .37 && match.Face != 31)
                    .GroupBy(match => match.Face).Where(group => group.Count() >= 2).SelectMany(group => group);
                return candidates.OrderBy(match => match.Error).FirstOrDefault() ?? primary;
            }
            int top = 711;
            for (int y = 689; y <= 738; y++)
            {
                if (!Pixels.IsPaper(board.Pixel(left + 7, y)) || !Pixels.IsPaper(board.Pixel(left + 64, y))) continue;
                if (!Pixels.IsPaper(board.Pixel(left + 7, y + 3)) || !Pixels.IsPaper(board.Pixel(left + 64, y + 3))) continue;
                top = y;
                break;
            }
            int bottom = 820;
            for (int y = 821; y >= top + 78; y--)
            {
                if (!Pixels.IsPaper(board.Pixel(left + 6, y)) || !Pixels.IsPaper(board.Pixel(left + 65, y))) continue;
                bottom = y;
                break;
            }
            Rectangle normal = Rectangle.FromLTRB(left + 3, top + 9, left + 68, Math.Min(822, bottom + 1));
            TileMatch result = matcher.Match(board.Pixel, normal);
            return result.Reliable ? result : RetryHandTile(board, normal) ?? result;
        }

        private TileMatch RetryHandTile(BoardView board, Rectangle face, TileMatch inset = null)
        {
            // A few pixels of the neighbouring edge can dominate the ink bounds.
            // On hover the bottom of the raised tile can also expose blue cloth.
            if (face.Top < 706 && PaperEdges(board, face.Left + 3, face.Right - 4, 787, 797) == 0)
            {
                int bottom = face.Bottom;
                while (bottom > face.Top + 76 && PaperEdges(board, face.Left + 3, face.Right - 4, bottom - 1, bottom - 1) == 0)
                    bottom--;
                face = Rectangle.FromLTRB(face.Left, face.Top - 6, face.Right, bottom);
                inset = null;
            }
            TileMatch clean = matcher.Match(board.FilteredPixel, Rectangle.Inflate(face, -3, -2));
            if (!clean.Reliable || clean.Error > .30 || clean.Face == 31) return null;
            TileMatch check = inset != null && inset.Reliable ? inset : matcher.Match(board.Pixel, Rectangle.Inflate(face, -4, -3));
            return check.Reliable && check.Error <= .30 && check.Face == clean.Face ? clean : null;
        }

        private static double PaperFraction(Func<int, int, int> pixel, Rectangle bounds)
        {
            int hits = 0;
            const int across = 8;
            const int down = 12;
            for (int y = 0; y < down; y++)
                for (int x = 0; x < across; x++)
                    if (Pixels.IsPaper(pixel(bounds.Left + (2 * x + 1) * bounds.Width / (2 * across),
                        bounds.Top + (2 * y + 1) * bounds.Height / (2 * down)))) hits++;
            return (double)hits / (across * down);
        }
    }
}
