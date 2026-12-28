using System;
using System.Drawing;

namespace MahjongAssistant
{
    internal static class CallVision
    {
        private const int ButtonSpacing = 222;

        internal static CallOffer Read(BoardView board, RiverTile[] river, bool canDiscard)
        {
            Point shift;
            if (!FindSkip(board, out shift)) return null;
            CallActions actions = CallActions.None;
            int otherButtons = 0;
            bool gap = false;
            for (int slot = 0; slot < 4; slot++)
            {
                CallActions action = ReadButton(board, shift.X - slot * ButtonSpacing, shift.Y);
                if (action == CallActions.None)
                {
                    if (gap) break;
                    gap = true;
                    continue;
                }
                if (gap) actions |= CallActions.Incomplete;
                gap = false;
                // The same color twice cannot mean two pon/chi buttons.
                if ((actions & action) != 0 || canDiscard) action = CallActions.Other;
                actions |= action;
                if (action == CallActions.Other) otherButtons++;
            }
            if (actions == CallActions.None) return null;

            RiverTile target = null;
            if (!canDiscard)
            {
                Seat? active = ActiveSeat(board);
                // The turn lamp can change before the discard marker disappears.
                bool chi = (actions & CallActions.Chi) != 0;
                if (!active.HasValue && chi) active = Seat.Left;
                Point? marker = DiscardMarker(board);
                if (marker.HasValue)
                    target = Rivers.MarkedDiscard(river, marker.Value, chi ? (Seat?)Seat.Left : null);
                else if (active.HasValue && active != Seat.Self && (!chi || active == Seat.Left))
                    target = Rivers.LatestDiscard(river, active.Value);
                if (target != null && (target.Claimed || target != Rivers.LatestDiscard(river, target.Seat)))
                    target = null;
            }
            return new CallOffer(actions, target, otherButtons);
        }

        private static bool FindSkip(BoardView board, out Point shift)
        {
            // Search only near the action row. Check the grey wing first so normal
            // frames without buttons don't pay for scanning all of the lettering.
            shift = Point.Empty;
            int best = 0;
            int margin = Math.Min(255, (int)Math.Round(board.Bounds.Left * (double)BoardView.Width / board.Bounds.Width));
            for (int anchor = 0; anchor <= (margin > 32 ? 1 : 0); anchor++)
            for (int y = -20; y <= 20; y += 5)
            for (int x = anchor * margin - 32; x <= anchor * margin + 32; x += 8)
            {
                int grey = 0;
                for (int i = 0; i < 8; i++)
                {
                    int color = board.Pixel(1028 + x + 5 * i, 653 + y);
                    int top = Pixels.MaxChannel(color);
                    if (top >= 31 && top < 128 && top - Pixels.MinChannel(color) < 21) grey++;
                }
                if (grey < 5) continue;
                var letters = new Rectangle(935 + x, 597 + y, 111, 48);
                int text = Count(board, letters, (r, g, b) =>
                    r >= 155 && g >= 145 && b >= 115 && Math.Abs(r - g) < 36 && Math.Abs(g - b) < 52);
                if (text < 95 || text > 920) continue;
                int shadow = Count(board, letters, (r, g, b) => r < 100 && g < 100 && b < 100);
                if (shadow < 110) continue;
                int edge = 0;
                for (int i = 0; i < 12; i++)
                {
                    int column = 995 + x + i * 6;
                    if (ColorDistance(board.Pixel(column, 658 + y), board.Pixel(column, 666 + y)) >= 24) edge++;
                }
                int score = Math.Min(text, 360) + grey * 12 + edge * 16 - Math.Abs(x - anchor * margin) - Math.Abs(y);
                if (score > best) { best = score; shift = new Point(x, y); }
            }
            if (best == 0) return false;
            // Align neighboring buttons to the lower edge of Skip. The player
            // nameplate can occupy the third slot but ends higher up.
            int bottom = shift.Y, strongest = 0;
            for (int dy = shift.Y - 10; dy <= shift.Y + 8; dy++)
            {
                int gradient = 0;
                for (int col = 1000 + shift.X; col <= 1056 + shift.X; col += 4)
                {
                    int inside = board.Pixel(col, 660 + dy);
                    if (Pixels.MaxChannel(inside) - Pixels.MinChannel(inside) <= 22 && Pixels.MaxChannel(inside) < 130)
                        gradient += Math.Min(90, ColorDistance(inside, board.Pixel(col, 663 + dy)));
                }
                if (gradient > strongest) { strongest = gradient; bottom = dy; }
            }
            shift.Y = bottom;
            return true;
        }

        private static CallActions ReadButton(BoardView board, int x, int y)
        {
            var letters = new Rectangle(723 + x, 593 + y, 101, 54);
            int bright = Count(board, letters, (r, g, b) => (Math.Max(r, Math.Max(g, b)) >= 158
                && Math.Min(r, Math.Min(g, b)) >= 78) || (r >= 206 && g >= 96 && r - b >= 90));
            if (bright < 30) return CallActions.None;
            int dark = Count(board, letters, (r, g, b) => Math.Max(r, Math.Max(g, b)) <= 123);
            if (dark < 36) return CallActions.None;

            var wing = new Rectangle(816 + x, 646 + y, 36, 13);
            int blue = Count(board, wing, (r, g, b) => r < 60 && g >= 49 && g - r > 32 && b - g >= 17);
            int green = Count(board, wing, (r, g, b) => g >= 55 && g - r >= 26 && g - b >= 14);
            if (blue >= 45 && blue > green) return CallActions.Pon;
            if (green >= 45) return CallActions.Chi;

            int edge = 0;
            for (int column = 723 + x; column < 843 + x; column += 4)
                if (ColorDistance(board.Pixel(column, 659 + y), board.Pixel(column, 665 + y)) >= 26) edge++;
            return edge >= 20 ? CallActions.Other : CallActions.None;
        }

        private static Seat? ActiveSeat(BoardView board)
        {
            int best = 0;
            Seat? active = null;
            var bars = new[] { new Rectangle(696, 381, 78, 13), new Rectangle(637, 294, 16, 57),
                new Rectangle(694, 256, 82, 13), new Rectangle(815, 294, 17, 57) };
            for (int seat = 0; seat < bars.Length; seat++)
            {
                int light = Count(board, bars[seat], (r, g, b) => r >= 232 && g >= 210 && r - b >= 40 && g - b >= 31);
                if (light > best && light >= 50) { best = light; active = (Seat)seat; }
            }
            return active;
        }

        private static Point? DiscardMarker(BoardView board)
        {
            // The current discard is marked by a small pale-green downward triangle.
            for (int y = 96; y < 552; y++)
            {
                for (int x = 405; x < 1080; x++)
                {
                    if (!MarkerColor(board.Pixel(x, y))) continue;
                    int start = x;
                    while (x + 1 < 1080 && MarkerColor(board.Pixel(x + 1, y))) x++;
                    int width = x - start + 1;
                    int center = (x + start) / 2;
                    if (width >= 14 && width <= 31 && MarkerColor(board.Pixel(center, y + 7))
                        && !MarkerColor(board.Pixel(start + 2, y + 7)) && !MarkerColor(board.Pixel(x - 2, y + 7)))
                        return new Point(center, y);
                }
            }
            return null;
        }

        private static bool MarkerColor(int color)
        {
            int r = color >> 16 & 255;
            int g = color >> 8 & 255;
            int b = color & 255;
            return r >= 113 && g >= 205 && g - r >= 20 && g - b >= 26;
        }

        private static int Count(BoardView board, Rectangle area, Func<int, int, int, bool> predicate)
        {
            int count = 0;
            for (int y = area.Top; y < area.Bottom; y += 2)
                for (int x = area.Left; x < area.Right; x += 2)
                {
                    int color = board.Pixel(x, y);
                    if (predicate(color >> 16 & 255, color >> 8 & 255, color & 255)) count++;
                }
            return count;
        }

        private static int ColorDistance(int a, int b)
        {
            return Math.Max(Math.Abs((a >> 16 & 255) - (b >> 16 & 255)),
                Math.Max(Math.Abs((a >> 8 & 255) - (b >> 8 & 255)), Math.Abs((a & 255) - (b & 255))));
        }
    }
}
