using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace MahjongAssistant
{
    internal sealed class VisibleMeld
    {
        internal readonly MeldGroup Shape;
        internal readonly int[] Faces;
        internal readonly int CalledIndex;

        internal VisibleMeld(MeldGroup shape, int[] faces, int calledIndex)
        {
            Shape = shape;
            Faces = faces;
            CalledIndex = calledIndex;
        }

        internal int[] Restrictions()
        {
            if (Shape.Size != 3 || CalledIndex < 0) return null;
            var used = Faces.Where((face, index) => index != CalledIndex).ToArray();
            return Tiles.CallRestrictions(Faces[CalledIndex], used[0], used[1]);
        }
    }

    internal sealed class MeldReading
    {
        private const int OpponentWidth = 775;
        private const int OpponentHeight = 147;
        private const int SelfRight = 1402;
        private static readonly int[] BottomEdges = { 97, 109, 101, 113 };
        private static readonly int[] RightMargins = { 21, 85, 24, 31 };
        private static readonly int[] Upright = { 0 };
        private static readonly int[] Sideways = { 1, 3 };
        private static readonly Point[][] OpponentMap = Enumerable.Range(1, 3).Select(seat => ProjectTray((Seat)seat)).ToArray();

        private sealed class Slot
        {
            internal readonly Rectangle Bounds;
            internal readonly bool Sideways;
            internal readonly bool Back;
            internal KeyValuePair<int, double>[] Candidates;
            internal KeyValuePair<int, double>[] Stacked;

            internal Slot(Rectangle bounds, bool back, int sidewaysWidth)
            {
                Bounds = bounds;
                Back = back;
                Sideways = !back && bounds.Width >= sidewaysWidth;
            }
        }

        private sealed class Layout
        {
            internal readonly VisibleMeld[] Groups;
            internal readonly int Used;

            internal Layout(VisibleMeld[] groups, int used) { Groups = groups; Used = used; }
        }

        internal readonly VisibleMeld[] Groups;
        internal readonly int Count;
        internal readonly bool HasTiles;

        private MeldReading(Layout layout, bool hasTiles)
        {
            Count = layout.Groups.Length;
            Groups = layout.Groups.Where(group => group != null).ToArray();
            HasTiles = hasTiles;
        }

        internal static MeldReading Read(BoardView board, TileMatcher matcher, Seat seat, int handEnd = 0, int groupLimit = 4)
        {
            var empty = new Layout(new VisibleMeld[0], 0);
            if (groupLimit == 0 || handEnd >= SelfRight) return new MeldReading(empty, false);
            if (seat != Seat.Self && !HasOpponentCorner(board, seat)) return new MeldReading(empty, false);
            Pixels region = Crop(board, seat, handEnd);
            int bottom = BottomEdges[(int)seat];
            Func<Rectangle, bool> onRow = face => Math.Abs(face.Bottom - bottom) <= 10;
            Rectangle[] bright = Rivers.FindFaces(region, .25).ToArray();
            // At capture resolution a green back can join the green feet of its neighbours.
            // Stop just above the baseline, keeping the two back surfaces separate.
            // The printed pattern then takes up more of the remaining area on our upright backs.
            Rectangle[] backs = (seat == Seat.Self ? Rivers.FindFaces(region, .50, IsBack, bottom - 3)
                : Rivers.FindFaces(region, .62, IsBack)).Where(onRow).ToArray();
            Rectangle[] occupied = bright.Where(onRow).ToArray();
            Rectangle[] shaded = Rivers.FindFaces(region, .25, Pixels.IsPaper)
                .Where(face => onRow(face) && !occupied.Any(other =>
                    Rectangle.Intersect(face, other).Width * 2 > Math.Min(face.Width, other.Width))).ToArray();
            MeldReading primary = ReadLayout(region, matcher, seat, bright, backs, onRow, groupLimit, empty);
            if (shaded.Length == 0) return primary;

            // The dimmer mask can recover a shaded face or pick up the white rim of a back. Keep the better verified layout.
            MeldReading alternate = ReadLayout(region, matcher, seat, bright.Concat(shaded).ToArray(), backs, onRow, groupLimit, empty);
            if (alternate.Groups.Length != primary.Groups.Length)
                return alternate.Groups.Length > primary.Groups.Length ? alternate : primary;
            return alternate.Groups.Sum(group => group.Shape.Size) > primary.Groups.Sum(group => group.Shape.Size) ? alternate : primary;
        }

        private static MeldReading ReadLayout(Pixels region, TileMatcher matcher, Seat seat, Rectangle[] paper, Rectangle[] backs,
            Func<Rectangle, bool> onRow, int groupLimit, Layout empty)
        {
            int bottom = BottomEdges[(int)seat];
            int sidewaysWidth = seat == Seat.Self ? 64 : 50;
            Slot[] slots = paper.Where(onRow).Select(face => new Slot(face, false, sidewaysWidth))
                .Concat(backs.Where(back => !paper.Any(face => onRow(face) && Rivers.Overlap(face, back) > .30f))
                    .Select(back => new Slot(back, true, sidewaysWidth))).OrderByDescending(tile => tile.Bounds.Right).ToArray();
            if (slots.Length == 0 || Math.Abs(region.Width - RightMargins[(int)seat] - slots[0].Bounds.Right) > 16)
                return new MeldReading(empty, false);

            // Walk inward from the fixed corner. The other end of the strip can contain the concealed hand or UI.
            int length = 1;
            while (length < slots.Length && length < 16 && slots[length - 1].Bounds.Left - slots[length].Bounds.Right <= 14)
                length++;
            var row = slots.Take(length).ToArray();
            foreach (Slot slot in row.Where(tile => !tile.Back))
            {
                slot.Candidates = Candidates(region, matcher, slot.Bounds, slot.Sideways, seat);
                if (!slot.Sideways) continue;
                Rectangle stacked = paper.Where(face => !onRow(face) && Math.Abs(face.Bottom - bottom) <= 58
                    && Math.Abs(face.Left + face.Right - slot.Bounds.Left - slot.Bounds.Right) <= 24
                    && Math.Abs(face.Width - slot.Bounds.Width) <= 15).OrderBy(face => Math.Abs(face.Bottom - bottom)).FirstOrDefault();
                if (!stacked.IsEmpty) slot.Stacked = Candidates(region, matcher, stacked, true, seat);
            }
            return new MeldReading(ReadGroups(row, 0, groupLimit), true);
        }

        private static Layout ReadGroups(Slot[] row, int start, int limit)
        {
            var best = new Layout(new VisibleMeld[0], start);
            if (limit == 0) return best;
            int remaining = row.Length - start;
            for (int size = 3; size <= Math.Min(4, remaining); size++)
            {
                Slot[] tiles = row.Skip(start).Take(size).ToArray();
                int called = Array.FindIndex(tiles, tile => tile.Sideways);
                bool closed = size == 4 && tiles[0].Back && tiles[3].Back && tiles.Count(tile => tile.Back) == 2;
                if (!closed && (tiles.Any(tile => tile.Back) || tiles.Count(tile => tile.Sideways) != 1)) continue;
                VisibleMeld group = ReadGroup(tiles, called, closed);
                if (group == null && size == 4 && !closed) continue;
                Layout rest = ReadGroups(row, start + size, limit - 1);
                var candidate = new[] { group }.Concat(rest.Groups).ToArray();
                // A pon can touch a chi with the fourth copy. Prefer the partition that also explains the rest of the row.
                if (rest.Used > best.Used || (rest.Used == best.Used
                    && candidate.Count(meld => meld != null) > best.Groups.Count(meld => meld != null)))
                    best = new Layout(candidate, rest.Used);
            }
            return best;
        }

        private static VisibleMeld ReadGroup(Slot[] tiles, int called, bool closed)
        {
            if (closed)
            {
                int[] centers = Identify(tiles.Skip(1).Take(2).Select(tile => tile.Candidates).ToArray(), true);
                if (centers == null) return null;
                int kind = Tiles.Kind(centers[0]);
                // The two matching faces establish the kind of both backs. A red marking is only read from a visible face.
                return new VisibleMeld(new MeldGroup(kind, false, false, 4), new[] { kind, centers[0], centers[1], kind }, -1);
            }

            KeyValuePair<int, double>[][] candidates = tiles.Select(tile => tile.Candidates).ToArray();
            KeyValuePair<int, double>[] stacked = tiles[called].Stacked;
            int[] faces = tiles.Length == 3 && stacked != null
                ? Identify(candidates.Concat(new[] { stacked }).ToArray(), true) : null;
            if (faces == null) faces = Identify(candidates, tiles.Length == 4);
            return faces == null ? null : new VisibleMeld(MeldGroup.Read(faces, 1)[0], faces, called);
        }

        private static int[] Identify(KeyValuePair<int, double>[][] choices, bool sameKind)
        {
            int[] bestFaces = null;
            var faces = new int[choices.Length];
            double best = double.PositiveInfinity, runnerUp = double.PositiveInfinity;
            Identify(choices, sameKind, faces, 0, 0, ref bestFaces, ref best, ref runnerUp);
            return best <= .43 * choices.Length && runnerUp - best >= .038 ? bestFaces : null;
        }

        private static void Identify(KeyValuePair<int, double>[][] choices, bool sameKind, int[] faces, int index,
            double error, ref int[] bestFaces, ref double best, ref double runnerUp)
        {
            if (index == faces.Length)
            {
                if (!sameKind && MeldGroup.Read(faces, 1) == null) return;
                if (error < best)
                {
                    runnerUp = best;
                    best = error;
                    bestFaces = (int[])faces.Clone();
                }
                else runnerUp = Math.Min(runnerUp, error);
                return;
            }
            foreach (var candidate in choices[index])
            {
                int face = candidate.Key;
                if (sameKind && index > 0 && Tiles.Kind(face) != Tiles.Kind(faces[0])) continue;
                if (face >= Tiles.Kinds && Array.IndexOf(faces, face, 0, index) >= 0) continue;
                faces[index] = face;
                Identify(choices, sameKind, faces, index + 1, error + candidate.Value, ref bestFaces, ref best, ref runnerUp);
            }
        }

        private static KeyValuePair<int, double>[] Candidates(Pixels region, TileMatcher matcher, Rectangle bounds, bool sideways, Seat seat)
        {
            // Highlights and tile backs can join the upper edge of a face. Its ink is on the band above the aligned bottom edge.
            int height = sideways ? 45 : 59;
            if (bounds.Height > height + 4)
                bounds = new Rectangle(bounds.X, bounds.Bottom - height, bounds.Width, height);
            double[] errors = Enumerable.Repeat(double.PositiveInfinity, Tiles.Faces).ToArray();
            Func<int, int, int> pixel = (x, y) => region.Data[y * region.Width + x];
            // The far tray has the smallest glyphs. A one-pixel crop shift can lose an entire stroke.
            int step = seat == Seat.Across ? 1 : 2;
            for (int inset = step; inset <= 6; inset += step)
            {
                var face = Rectangle.Inflate(bounds, -inset, -inset);
                foreach (int rotation in sideways ? Sideways : Upright)
                    matcher.Measure(pixel, face, rotation, errors);
            }
            double best = errors.Min();
            return errors.Select((error, face) => new KeyValuePair<int, double>(face, error))
                .Where(item => item.Value <= .50 && item.Value <= best + .085).OrderBy(item => item.Value).Take(4).ToArray();
        }

        private static bool IsBack(int color)
        {
            int r = color >> 16 & 255, g = color >> 8 & 255, b = color & 255;
            return (r >= 160 && r - g >= 29 && g - b >= 35) || (g >= 90 && g - r >= 16 && g - b >= 11);
        }

        private static bool HasOpponentCorner(BoardView board, Seat seat)
        {
            int right = OpponentWidth - RightMargins[(int)seat];
            int bottom = BottomEdges[(int)seat];
            Point[] map = OpponentMap[(int)seat - 1];
            int hits = 0;
            for (int y = bottom - 37; y < bottom - 5; y += 10)
                for (int x = right - 34; x < right - 2; x += 10)
                {
                    Point point = map[y * OpponentWidth + x];
                    if (point.X < 0) continue;
                    int value = board.Pixel(point.X, point.Y);
                    if ((Pixels.IsPaper(value) || IsBack(value)) && ++hits >= 2) return true;
                }
            return false;
        }

        private static Pixels Crop(BoardView board, Seat seat, int handEnd)
        {
            if (seat == Seat.Self)
            {
                var own = new Pixels(SelfRight - handEnd, 118);
                for (int y = 0; y < own.Height; y++)
                    for (int x = 0; x < own.Width; x++)
                        own.Data[y * own.Width + x] = board.Pixel(handEnd + x + (y - 28) / 5, 685 + y);
                return own;
            }
            var tray = new Pixels(OpponentWidth, OpponentHeight);
            Point[] map = OpponentMap[(int)seat - 1];
            for (int i = 0; i < map.Length; i++)
                if (map[i].X >= 0 && map[i].Y >= 0)
                    tray.Data[i] = seat == Seat.Across ? board.FilteredPixel(map[i].X, map[i].Y) : board.Pixel(map[i].X, map[i].Y);
            return tray;
        }

        private static Point[] ProjectTray(Seat seat)
        {
            var map = new Point[OpponentWidth * OpponentHeight];
            for (int y = 0; y < OpponentHeight; y++)
                for (int x = 0; x < OpponentWidth; x++)
                {
                    int along = x - OpponentWidth + 55, depth = y - 84;
                    int tableX = seat == Seat.Left ? -148 - depth : seat == Seat.Across ? -105 - along : 948 + depth;
                    int tableY = seat == Seat.Left ? 905 + along : seat == Seat.Across ? -123 - depth : -105 - along;
                    Point projected = Rivers.Project(tableX, tableY);
                    map[y * OpponentWidth + x] = projected.X >= 0 && projected.X < BoardView.Width
                        && projected.Y >= 0 && projected.Y < BoardView.Height ? projected : new Point(-1, -1);
                }
            return map;
        }
    }
}
