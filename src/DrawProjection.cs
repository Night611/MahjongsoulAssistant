using System;
using System.Collections.Generic;
using System.Linq;

namespace MahjongAssistant
{
    internal struct DrawForecast
    {
        internal readonly double? NextDraw;
        internal readonly double? TwoDrawTsumo;
        internal readonly double? AverageWinningAfterProgress;

        internal DrawForecast(double nextDraw, double? twoDrawTsumo = null, double? averageWinningAfterProgress = null)
        {
            NextDraw = nextDraw;
            TwoDrawTsumo = twoDrawTsumo;
            AverageWinningAfterProgress = averageWinningAfterProgress;
        }
    }

    internal sealed class DrawProjection
    {
        private readonly TableReading table;
        private readonly Shanten solver;
        private readonly int[] unseen;
        private readonly int[] meldCopies;
        private readonly int total;
        private readonly bool closed;
        private readonly Dictionary<string, int[]> winningKinds = new Dictionary<string, int[]>();

        internal int UnseenTotal { get { return total; } }

        internal DrawProjection(TableReading table, Shanten solver, int[] visible, int[] meldCopies)
        {
            this.table = table;
            this.solver = solver;
            this.meldCopies = meldCopies;
            unseen = visible.Select(count => Math.Max(0, 4 - count)).ToArray();
            total = unseen.Sum();
            closed = table.Closed;
        }

        internal DrawForecast Estimate(int[] counts, int shanten, Draw[] draws)
        {
            if (shanten < 0 || total == 0) return default(DrawForecast);
            if (shanten == 0)
            {
                if (table.FixedGroups == null) return default(DrawForecast);
                int winning = draws.Where(draw => draw.Win != null && draw.Win.Tsumo != null).Sum(draw => draw.Unseen);
                if (winning == 0 && draws.Any(draw => draw.Win != null && draw.Win.Uncertain)) return default(DrawForecast);
                double next = (double)winning / total;
                // If the first draw misses, keep the current wait and remove that miss from the pool.
                double? withinTwo = total > 1 ? next + (1 - next) * winning / (total - 1) : (double?)null;
                return new DrawForecast(next, withinTwo);
            }

            int improving = draws.Sum(draw => draw.Unseen);
            double progress = (double)improving / total;
            if (shanten != 1 || total < 2 || table.FixedGroups == null) return new DrawForecast(progress);

            int winningPairs = 0;
            foreach (Draw draw in draws)
            {
                counts[draw.Kind]++;
                winningPairs += draw.Unseen * BestWinningCopies(counts, draw.Kind);
                counts[draw.Kind]--;
            }
            return new DrawForecast(progress, (double)winningPairs / (total * (total - 1)),
                improving > 0 ? (double)winningPairs / improving : (double?)null);
        }

        private int BestWinningCopies(int[] counts, int drawn)
        {
            int best = 0;
            for (int discard = 0; discard < Tiles.Kinds; discard++)
            {
                if (counts[discard] == 0) continue;
                counts[discard]--;
                if (solver.Calculate(counts) == 0)
                {
                    int copies = 0;
                    foreach (int kind in WinningKinds(counts)) copies += unseen[kind] - (kind == drawn ? 1 : 0);
                    best = Math.Max(best, copies);
                }
                counts[discard]++;
            }
            return best;
        }

        private int[] WinningKinds(int[] counts)
        {
            string key = Shanten.CountsKey(counts);
            int[] cached;
            if (winningKinds.TryGetValue(key, out cached)) return cached;

            var waits = new List<int>();
            for (int kind = 0; kind < Tiles.Kinds; kind++)
            {
                if (unseen[kind] == 0 || counts[kind] + meldCopies[kind] >= 4) continue;
                counts[kind]++;
                if (solver.Calculate(counts) < 0 && (closed || YakuRules.Check(table, counts, kind, false).Tsumo != null))
                    waits.Add(kind);
                counts[kind]--;
            }
            int[] result = waits.ToArray();
            winningKinds.Add(key, result);
            return result;
        }
    }
}
