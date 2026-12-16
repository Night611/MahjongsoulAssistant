using System;
using System.Drawing;

namespace MahjongAssistant
{
    internal static class CallVision
    {
        private const int ButtonSpacing = 222;

        internal static CallOffer Read(BoardView board, RiverTile[] river, bool canDiscard)
        {
            if (!HasSkip(board)) return null;
            CallActions actions = CallActions.None;
            int otherButtons = 0;
            for (int slot = 0; slot < 4; slot++)
            {
                CallActions action = ReadButton(board, slot * ButtonSpacing);
                if (action == CallActions.None) break;
                actions |= action;
                if (action == CallActions.Other) otherButtons++;
            }
            if (actions == CallActions.None) return null;

            RiverTile target = null;
            if (!canDiscard)
            {
                Seat? active = ActiveSeat(board);
                if (!active.HasValue && (actions & CallActions.Chi) != 0) active = Seat.Left;
                Point? marker = DiscardMarker(board);
                if (marker.HasValue) target = Rivers.MarkedDiscard(river, marker.Value, active);
                else if (active.HasValue && active != Seat.Self) target = Rivers.LatestDiscard(river, active.Value);
            }
            return new CallOffer(actions, target, otherButtons);
        }

        private static bool HasSkip(BoardView board)
        {
            // The Skip button has a neutral wing and large near-white strokes over a dark outline.
            int neutral = Count(board, new Rectangle(1027, 647, 40, 12), (r, g, b) =>
                r >= 29 && r < 122 && Math.Abs(r - g) < 16 && Math.Abs(g - b) < 16);
            int text = Count(board, new Rectangle(930, 597, 118, 47), (r, g, b) =>
                r >= 160 && g >= 153 && b >= 120 && Math.Abs(r - g) < 33 && Math.Abs(g - b) < 48);
            return neutral >= 57 && text >= 125;
        }

        private static CallActions ReadButton(BoardView board, int offset)
        {
            var wing = new Rectangle(820 - offset, 647, 38, 12);
            int blue = Count(board, wing, (r, g, b) => r < 56 && g >= 55 && g - r > 35 && b - g >= 21);
            int green = Count(board, wing, (r, g, b) => g >= 60 && g - r >= 30 && g - b >= 16);
            if (blue >= 53) return CallActions.Pon;
            if (green >= 53) return CallActions.Chi;

            // Other actions can use different colors. Check for the button edge and outlined strokes.
            int edge = 0;
            for (int x = wing.Left; x < wing.Right; x += 2)
            {
                int inside = board.Pixel(x, 653);
                int outside = board.Pixel(x, 670);
                if (ColorDistance(inside, outside) >= 36) edge++;
            }
            var letters = new Rectangle(732 - offset, 594, 90, 49);
            int bright = Count(board, letters, (r, g, b) => Math.Max(r, Math.Max(g, b)) >= 169
                && Math.Min(r, Math.Min(g, b)) >= 91);
            int dark = Count(board, letters, (r, g, b) => Math.Max(r, Math.Max(g, b)) <= 123);
            return edge >= 9 && bright >= 36 && dark >= 42 ? CallActions.Other : CallActions.None;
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
