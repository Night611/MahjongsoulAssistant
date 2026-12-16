using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace MahjongAssistant
{
    internal static class Rivers
    {
        private const int SectionWidth = 297;
        private const int SectionHeight = 205;
        private static readonly Seat[] Seats = (Seat[])Enum.GetValues(typeof(Seat));
        private static readonly Point[] Origins =
        {
            new Point(252, 523), new Point(255, 231), new Point(544, 240), new Point(542, 524)
        };

        internal static IEnumerable<RiverTile> Read(BoardView board, TileMatcher matcher)
        {
            foreach (Seat seat in Seats)
            {
                Pixels section = Rectify(board, seat);
                Func<int, int, int> pixel = (x, y) => section.Data[y * section.Width + x];
                foreach (Rectangle bounds in FindRiverFaces(section))
                {
                    bool sideways = bounds.Width >= bounds.Height + 6;
                    TileMatch match = MatchFace(matcher, pixel, bounds, sideways);
                    if (match.RiverReliable) yield return new RiverTile(seat, match.Face, sideways, bounds);
                }
            }
        }

        internal static bool HasBlueCloth(BoardView board)
        {
            // Sample open cloth between the rivers and the walls, away from tile faces and the HUD.
            int blue = 0;
            foreach (int y in new[] { 255, 340, 425, 510 })
            {
                foreach (int x in new[] { 363, 417, 1050, 1104 })
                {
                    int color = board.Pixel(x, y);
                    int b = color & 255;
                    if (b >= (color >> 16 & 255) + 20 && b >= (color >> 8 & 255) + 9) blue++;
                }
            }
            return blue >= 12;
        }

        internal static IEnumerable<RiverTile> ReadDetections(BoardView board, TileMatcher matcher, RectangleF[] detections)
        {
            var proposals = Seats.ToDictionary(seat => seat, seat => new List<Rectangle>());
            var sectionBounds = new Rectangle(0, 0, SectionWidth, SectionHeight);
            foreach (RectangleF box in detections)
            {
                float midX = box.X + box.Width / 2;
                float midY = box.Y + box.Height / 2;
                PointF center = Unproject(board.Bounds, midX, midY);
                foreach (Seat seat in Seats)
                {
                    PointF local = SectionPoint(seat, center.X, center.Y);
                    if (local.X < 0 || local.X >= SectionWidth || local.Y < 0 || local.Y >= SectionHeight) continue;
                    // Use edge midpoints to avoid widening the crop when undoing perspective.
                    PointF near = SectionPoint(seat, Unproject(board.Bounds, box.Left, midY).X,
                        Unproject(board.Bounds, midX, box.Top).Y);
                    PointF far = SectionPoint(seat, Unproject(board.Bounds, box.Right, midY).X,
                        Unproject(board.Bounds, midX, box.Bottom).Y);
                    var bounds = Rectangle.Intersect(sectionBounds, Rectangle.FromLTRB(
                        (int)Math.Floor(Math.Min(near.X, far.X)), (int)Math.Floor(Math.Min(near.Y, far.Y)),
                        (int)Math.Ceiling(Math.Max(near.X, far.X)), (int)Math.Ceiling(Math.Max(near.Y, far.Y))));
                    if (bounds.Width >= 24 && bounds.Height >= 24) proposals[seat].Add(bounds);
                    break;
                }
            }

            foreach (Seat seat in Seats)
            {
                if (proposals[seat].Count == 0) continue;
                Pixels section = Rectify(board, seat);
                Rectangle[] faces = FindRiverFaces(section).ToArray();
                var used = new HashSet<Rectangle>();
                Func<int, int, int> pixel = (x, y) => section.Data[y * section.Width + x];
                foreach (Rectangle proposal in proposals[seat])
                {
                    foreach (Rectangle face in FacesForDetection(section, faces, proposal))
                    {
                        if (face.Width < 24 || face.Height < 24 || used.Contains(face)) continue;
                        bool sideways = face.Width >= face.Height + 6;
                        TileMatch match = MatchFace(matcher, pixel, face, sideways);
                        if (!match.RiverReliable) continue;
                        used.Add(face);
                        yield return new RiverTile(seat, match.Face, sideways, face);
                        break;
                    }
                }
            }
        }

        private static IEnumerable<Rectangle> FacesForDetection(Pixels section, Rectangle[] faces, Rectangle proposal)
        {
            // A contour can separate printed faces when adjacent tiles touch inside the proposal.
            foreach (Rectangle candidate in faces.Where(face => Overlap(face, proposal) >= 0.5f)
                .OrderByDescending(face => Overlap(face, proposal))) yield return candidate;
            yield return TightenFace(section, proposal);
        }

        private static IEnumerable<Rectangle> FindRiverFaces(Pixels section)
        {
            Rectangle[] shapes = FindFaces(section).Where(bounds =>
            {
                int rowTop = (bounds.Y + 14) / 62 * 62 + 10;
                return Math.Abs(bounds.Y - rowTop) <= 20;
            }).ToArray();
            return shapes.Concat(FindMissedFaces(section, shapes));
        }

        internal static float Overlap(RectangleF a, RectangleF b)
        {
            RectangleF intersection = RectangleF.Intersect(a, b);
            float area = intersection.Width * intersection.Height;
            return area == 0 ? 0 : area / (a.Width * a.Height + b.Width * b.Height - area);
        }

        private static Rectangle TightenFace(Pixels section, Rectangle proposal)
        {
            var columns = new int[proposal.Width];
            var rows = new int[proposal.Height];
            for (int y = 0; y < proposal.Height; y++)
            {
                int row = (proposal.Y + y) * section.Width + proposal.X;
                for (int x = 0; x < proposal.Width; x++)
                {
                    if (!Pixels.IsPaper(section.Data[row + x])) continue;
                    columns[x]++;
                    rows[y]++;
                }
            }
            int left = Array.FindIndex(columns, count => count >= proposal.Height / 4);
            int right = Array.FindLastIndex(columns, count => count >= proposal.Height / 4);
            int top = Array.FindIndex(rows, count => count >= proposal.Width / 4);
            int bottom = Array.FindLastIndex(rows, count => count >= proposal.Width / 4);
            if (left < 0 || top < 0) return Rectangle.Empty;
            return Rectangle.FromLTRB(proposal.X + left, proposal.Y + top, proposal.X + right + 1, proposal.Y + bottom + 1);
        }

        private static PointF Unproject(Rectangle viewport, float frameX, float frameY)
        {
            double screenX = (frameX - viewport.X) * BoardView.Width / viewport.Width;
            double screenY = (frameY - viewport.Y) * BoardView.Height / viewport.Height;
            double depth = (screenY - 93) / 554;
            return new PointF((float)(800 * (screenX - 400 + 128 * depth) / (668 + 256 * depth)),
                (float)(800 * 924 * depth / (668 + 256 * depth)));
        }

        private static PointF SectionPoint(Seat seat, float tableX, float tableY)
        {
            Point origin = Origins[(int)seat];
            float x = tableX - origin.X;
            float y = tableY - origin.Y;
            switch (seat)
            {
                case Seat.Self: return new PointF(x, y);
                case Seat.Left: return new PointF(y, -x);
                case Seat.Across: return new PointF(-x, -y);
                default: return new PointF(-y, x);
            }
        }

        internal static RiverTile MarkedDiscard(RiverTile[] river, Point marker, Seat? active)
        {
            var viewport = new Rectangle(0, 0, BoardView.Width, BoardView.Height);
            foreach (int offset in new[] { 32, 38, 26 })
            {
                PointF position = Unproject(viewport, marker.X, marker.Y + offset);
                foreach (RiverTile tile in river)
                {
                    if (tile.Seat == Seat.Self || (active.HasValue && tile.Seat != active.Value)) continue;
                    PointF local = SectionPoint(tile.Seat, position.X, position.Y);
                    if (tile.BoundsInRiver.Contains((int)local.X, (int)local.Y)) return tile;
                }
            }
            return null;
        }

        internal static RiverTile LatestDiscard(RiverTile[] river, Seat seat)
        {
            return river.Where(tile => tile.Seat == seat && !tile.BoundsInRiver.IsEmpty)
                .OrderByDescending(tile => tile.RiverRow)
                .ThenByDescending(tile => tile.BoundsInRiver.X).FirstOrDefault();
        }

        private static TileMatch MatchFace(TileMatcher matcher, Func<int, int, int> pixel, Rectangle bounds, bool sideways)
        {
            var face = Rectangle.Inflate(bounds, -2, -2);
            TileMatch match = matcher.Match(pixel, face, sideways ? 3 : 0);
            if (match.RiverReliable) return match;
            if (sideways)
            {
                TileMatch reversed = matcher.Match(pixel, face, 1);
                if (reversed.RiverReliable) return reversed;
            }
            var innerFace = Rectangle.Inflate(bounds, -4, -4);
            match = matcher.Match(pixel, innerFace, sideways ? 3 : 0);
            return sideways && !match.RiverReliable ? matcher.Match(pixel, innerFace, 1) : match;
        }

        private static IEnumerable<Rectangle> FindMissedFaces(Pixels section, Rectangle[] shapes)
        {
            const int pitch = 46;
            for (int row = 0; row < 3; row++)
            {
                Rectangle[] neighbors = shapes.Where(box => Math.Abs(box.Y - (10 + 62 * row)) <= 18).ToArray();
                if (neighbors.Length < 2 || neighbors.Any(box => box.Width >= box.Height + 6)) continue;
                int left = Median(neighbors.Select(box => box.X - pitch * (int)Math.Round((box.X - 10) / (double)pitch)));
                int top = Median(neighbors.Select(box => box.Y));
                int width = Median(neighbors.Select(box => box.Width));
                int height = Median(neighbors.Select(box => box.Height));
                for (int column = 0; column < 6; column++)
                {
                    var box = new Rectangle(left + column * pitch, top, width, height);
                    if (box.Left < 0 || box.Right > section.Width || box.Bottom > section.Height) continue;
                    if (neighbors.Any(neighbor => Math.Abs(neighbor.X - box.X) <= 15)) continue;
                    int leftPaper = 0;
                    int rightPaper = 0;
                    for (int y = box.Top + 5; y < box.Bottom - 4; y += 3)
                    {
                        if (Pixels.IsPaper(section.Data[y * section.Width + box.Left + 4])) leftPaper++;
                        if (Pixels.IsPaper(section.Data[y * section.Width + box.Right - 5])) rightPaper++;
                    }
                    if (leftPaper >= 8 && rightPaper >= 8) yield return box;
                }
            }
        }

        private static int Median(IEnumerable<int> values)
        {
            int[] sorted = values.OrderBy(value => value).ToArray();
            return sorted[sorted.Length / 2];
        }

        private static Pixels Rectify(BoardView board, Seat seat)
        {
            var output = new Pixels(SectionWidth, SectionHeight);
            Point origin = Origins[(int)seat];
            for (int y = 0; y < output.Height; y++)
            {
                for (int x = 0; x < output.Width; x++)
                {
                    int tableX = origin.X + (seat == Seat.Self ? x : seat == Seat.Right ? y : seat == Seat.Across ? -x : -y);
                    int tableY = origin.Y + (seat == Seat.Self ? y : seat == Seat.Right ? -x : seat == Seat.Across ? -y : x);
                    Point pixel = Project(tableX, tableY);
                    output.Data[y * output.Width + x] = board.Pixel(pixel.X, pixel.Y);
                }
            }
            return output;
        }

        internal static Point Project(int tableX, int tableY)
        {
            double u = tableX / 800.0;
            double v = tableY / 800.0;
            // Perspective of the playing surface, measured against the board viewport.
            double depth = 668 * v / (924 * (1 - v) + 668 * v);
            return new Point((int)Math.Round(400 - 128 * depth + (668 + 256 * depth) * u), (int)Math.Round(93 + 554 * depth));
        }

        internal static IEnumerable<Rectangle> FindFaces(Pixels pixels, double minPaperCoverage = 0.48,
            Func<int, bool> surface = null, int bottomExclusive = int.MaxValue)
        {
            int width = pixels.Width;
            int height = Math.Min(pixels.Height, bottomExclusive);
            var mask = new bool[width * height];
            var queue = new int[mask.Length];
            for (int index = 0; index < mask.Length; index++)
            {
                int color = pixels.Data[index];
                mask[index] = surface == null ? Pixels.MinChannel(color) >= 193 && Pixels.MaxChannel(color) - Pixels.MinChannel(color) <= 23
                    : surface(color);
            }

            for (int start = 0; start < mask.Length; start++)
            {
                if (!mask[start]) continue;
                int end = 0;
                Enqueue(mask, queue, start, ref end);
                int left = start % width;
                int right = left;
                int top = start / width;
                int bottom = top;
                for (int cursor = 0; cursor < end; cursor++)
                {
                    int point = queue[cursor];
                    int x = point % width;
                    int y = point / width;
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                    top = Math.Min(top, y);
                    bottom = Math.Max(bottom, y);
                    if (x > 0) Enqueue(mask, queue, point - 1, ref end);
                    if (x + 1 < width) Enqueue(mask, queue, point + 1, ref end);
                    if (y > 0) Enqueue(mask, queue, point - width, ref end);
                    if (y + 1 < height) Enqueue(mask, queue, point + width, ref end);
                }

                var bounds = Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
                if (bounds.Width < 32 || bounds.Height < 32 || bounds.Width > 83 || bounds.Height > 75) continue;
                if ((double)end / (bounds.Width * bounds.Height) < minPaperCoverage) continue;
                yield return bounds;
            }
        }

        private static void Enqueue(bool[] mask, int[] queue, int point, ref int end)
        {
            if (!mask[point]) return;
            mask[point] = false;
            queue[end++] = point;
        }
    }
}
