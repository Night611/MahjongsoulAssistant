using System;
using System.Drawing;
using System.Linq;

namespace MahjongAssistant
{
    internal enum PlayStyle { Auto, Attack, Defense }

    internal sealed class TileHint
    {
        internal readonly DiscardOption Option;
        internal readonly int Slot, Index;
        internal readonly bool Riichi;
        internal string Label { get { return (Riichi ? "立 " : "打 ") + Index; } }

        internal TileHint(DiscardOption option, int slot, int index, bool riichi)
        {
            Option = option;
            Slot = slot;
            Index = index;
            Riichi = riichi;
        }
    }

    internal static class DiscardHints
    {
        internal static readonly string[] Styles = { "自动", "进攻", "防守" };
        internal static readonly TileHint[] Empty = new TileHint[0];

        internal static string Summary(TileHint[] hints)
        {
            return hints.Length == 0 ? "" : "推荐指数  " + String.Join("   ·   ",
                hints.Select(h => Tiles.Name(h.Option.Face) + " " + h.Index));
        }

        internal static TileHint[] Rank(Advice advice, MortalEvaluation evaluation, PlayStyle style,
            Func<DiscardOption, DiscardRisk> forecast = null, double strength = 1)
        {
            var model = evaluation == null ? null : evaluation.Suggestion;
            var table = advice.Table;
            if (!table.CanDiscard || (advice.Call != null && (advice.Call.Win || advice.Call.Pending))
                || (model == null ? advice.Call != null && advice.Call.Actions != CallActions.Riichi : model.Call != null)) return Empty;
            var preferred = model == null ? advice.Recommendation : model.Discard;
            if (preferred == null) return Empty;
            bool riichi = model != null && model.Riichi;
            float[] scores = model == null ? null : model.DiscardScores;
            var legal = advice.Options.Where(o => advice.CanDiscard(o.Face) && (!riichi || o.Shanten == 0)
                && (model == null || (scores == null ? o == preferred
                    : o.Face < scores.Length && !Single.IsNaN(scores[o.Face]) && !Single.IsInfinity(scores[o.Face])))).ToArray();
            if (legal.Length == 0) return Empty;

            // Map different scales (S42 Q values or local point estimates) to comparable
            // log weights. Do not amplify nearly equal scores into a strong preference.
            var raw = legal.Select(o => model != null ? (scores == null ? 0d : scores[o.Face])
                : advice.DiscardScore(o, advice.Policy)).ToArray();
            double best = raw.Max();
            double span = Math.Max(model != null ? .05 : 500, best - raw.Min());
            var weights = raw.Select(value => 4 * (value - best) / span).ToArray();
            // The local policy may use tie-breakers outside DiscardScore.
            int first = Array.IndexOf(legal, preferred);
            if (first >= 0 && model == null) weights[first] = 0;
            for (int i = 0; i < legal.Length; i++)
            {
                var option = legal[i];
                if (style == PlayStyle.Attack)
                {
                    weights[i] += -2.5 * option.Shanten + .04 * option.Unseen - .45 * option.LostDora
                        + Math.Log(1 + Math.Max(0, option.Attack.ExpectedPoints) / 300);
                }
                else if (style == PlayStyle.Defense)
                {
                    var risk = forecast == null ? advice.DiscardRiskFor(option, advice.Policy) : forecast(option);
                    weights[i] -= 55 * risk.Probability + risk.ExpectedLoss / 350.0;
                }
                // Keep S42's action mask and reach decision. Only nudge close discards,
                // with much less influence during an explicit push.
                if (model != null && forecast != null && style != PlayStyle.Defense)
                {
                    var risk = forecast(option);
                    weights[i] -= Math.Min(.45, risk.ExpectedLoss / 2100.0) * (style == PlayStyle.Attack ? .2 : strength);
                }
            }

            return Indices(table,legal,weights,first,riichi);
        }

        internal static TileHint[] Indices(TableReading table, DiscardOption[] legal, double[] weights,
            int first, bool riichi)
        {
            // Relative indices over ALL legal faces, not win percentages. Prefer the
            // separated draw, then the last copy. Red and ordinary fives are distinct.
            double peak = weights.Max();
            double total = weights.Sum(w => Math.Exp(w - peak));
            return Enumerable.Range(0, legal.Length).OrderByDescending(i => weights[i])
                .ThenByDescending(i => i == first).ThenBy(i => legal[i].Face).Take(2).Select(i =>
            {
                int face = legal[i].Face;
                int slot = table.DrawIndex >= 0 && table.Hand[table.DrawIndex] == face
                    ? table.DrawIndex : Array.LastIndexOf(table.Hand, face);
                int index = (int)Math.Round(100 * Math.Exp(weights[i] - peak) / total, MidpointRounding.AwayFromZero);
                return new TileHint(legal[i], slot, index, riichi);
            }).ToArray();
        }

        internal static bool SameDecision(TableReading first, TableReading second)
        {
            if (first == null || second == null || first.CanDiscard != second.CanDiscard || first.MeldCount != second.MeldCount
                || first.DrawIndex != second.DrawIndex || !first.Hand.SequenceEqual(second.Hand)
                || !first.MeldTiles.SequenceEqual(second.MeldTiles) || !first.Indicators.SequenceEqual(second.Indicators)) return false;
            if (first.Match != null && second.Match != null && (first.Match.ScheduledHand != second.Match.ScheduledHand
                || first.Match.Honba != second.Match.Honba || first.Match.DealerSeatIndex != second.Match.DealerSeatIndex)) return false;
            return CallOffer.Same(first.Offer, second.Offer);
        }
    }

    // Store geometry only. Holding a BoardView here would retain the entire captured frame.
    internal sealed class HandLayout : IHandLayout
    {
        private readonly Point[] anchors;
        private readonly Rectangle board;
        private readonly int width, height;
        private readonly double pitch;

        internal HandLayout(BoardView view, Point[] anchors, double pitch)
        {
            this.anchors = anchors;
            this.pitch = pitch;
            board = view.Bounds;
            width = view.Frame.Width;
            height = view.Frame.Height;
        }

        public Rectangle Badge(int slot, Rectangle target)
        {
            if (slot < 0 || slot >= anchors.Length || target.Width <= 0 || target.Height <= 0
                || Math.Abs((double)target.Width * height / (width * (double)target.Height) - 1) > .035)
                return Rectangle.Empty;
            double sx = (double)target.Width / width, sy = (double)target.Height / height;
            double scaleX = board.Width * sx / BoardView.Width;
            double scaleY = board.Height * sy / BoardView.Height;
            int x = target.Left + (int)Math.Round(board.Left * sx + anchors[slot].X * scaleX);
            int y = target.Top + (int)Math.Round(board.Top * sy + (anchors[slot].Y - 2) * scaleY);
            int w = (int)Math.Floor(pitch * .96 * scaleX);
            int h = (int)Math.Round(w * .58);
            if (w < 24) return Rectangle.Empty;
            return new Rectangle(x - w / 2, y - h, w, h);
        }
    }
}
