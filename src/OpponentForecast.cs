using System;
using System.Linq;

namespace MahjongAssistant
{
    // Separate marginal estimates: the three highest holdings need not form a single hand.
    internal sealed class OpponentForecast
    {
        internal readonly OpponentFeatures Input;
        internal readonly double Tenpai, Points;
        internal readonly double[] Held = new double[34], Ron = new double[34];
        internal readonly string Pattern;
        internal readonly bool Reliable;

        private static double Linear(double[] x, double[] weights)
        {
            double value = 0;
            for (int i = 0; i < x.Length; i++) value += x[i] * weights[i];
            return value;
        }

        internal OpponentForecast(TableReading table, int index)
        {
            var x = Input = new OpponentFeatures(table,index);
            Reliable = x.Groups == table.OpponentMelds[index].Length && x.Groups <= 4
                && !(x.Ready && x.Open > 0) && x.Visible.Max() <= 4 && table.FixedGroups != null
                && x.Turn > 0 && (table.Remaining < 0 || table.River.Length + 10 >= 70 - table.Remaining);
            if (!Reliable) return;

            var model = new ForecastNetwork(x);
            Tenpai = x.Ready || x.Groups == 4 ? 1 : model.Tenpai();
            Points = Math.Max(1000, Math.Min(16000, Linear(x.State,OpponentWeights.Points))) * (x.Wind == 27 ? 1.5 : 1);
            Pattern = DescribePattern(x);
            for (int k = 0; k < 34; k++)
            {
                double held,ron;
                model.Tile(k,out held,out ron);
                if (x.Visible[k] < 4) Held[k] = held;
                // A fourth copy in our hand can still deal in on a sequence.
                if (x.Discards[k] == 0 && (x.Visible[k] < 4 || x.Own[k] > 0))
                    Ron[k] = Tenpai * ron;
            }
            // With four fixed groups only a single concealed tile remains.
            if (x.Groups == 4)
            {
                double total = Held.Sum();
                if (total > 0) for (int k = 0; k < 34; k++)
                {
                    Held[k] /= total;
                    Ron[k] = x.Discards[k] == 0 ? Held[k] : 0;
                }
            }
        }

        // Public evidence only. Pattern labels are heuristic and do not certify a yaku.
        private static string DescribePattern(OpponentFeatures x)
        {
            if (x.Ready) return "立直";
            int suit = Array.IndexOf(x.SuitCalls, x.SuitCalls.Take(3).Max());
            if (x.SuitCalls[suit] >= 2 && x.SuitCalls[suit] + x.SuitCalls[3] == x.Groups
                && x.SuitDrops[suit] * 4 <= x.Turn) return "疑似染" + "万筒索"[suit];
            if (x.Groups >= 3 && x.Sequences == 0) return "疑似对对和";
            if (x.ValueGroups > 0) return "役牌刻子";
            if (x.Open >= 2 && Enumerable.Range(0,34).All(k => x.Calls[k] == 0 || YakuRules.Simple(k))) return "疑似断幺";
            return x.Open > 0 ? "副露 " + x.Open + " 组" : "门前";
        }
    }

    internal sealed class DesktopForecast
    {
        internal readonly OpponentForecast[] Players;
        private readonly OpponentModel behavior;
        internal bool Active { get { return Players.Any(p => p.Reliable); } }

        internal DesktopForecast(Advice advice) : this(advice.Table)
        {
            behavior = advice.OpponentsFor(advice.Policy);
        }

        internal DesktopForecast(TableReading table)
        {
            Players = Enumerable.Range(0,3).Select(i => new OpponentForecast(table,i)).ToArray();
        }

        internal static string PublicKey(TableReading table)
        {
            return String.Join("/", table.SeatWind,table.RoundWind,table.Remaining,
                String.Join(",",table.Hand),String.Join(",",table.Indicators),String.Join(",",table.MeldTiles),
                String.Join(",",table.RiichiSeats),String.Join(",",table.OpponentMeldCounts),
                String.Join(";",table.OpponentMelds.Select(set => String.Join("|",set.Select(m =>
                    m.Shape.Open + ":" + String.Join(",",m.Faces))))),
                String.Join(",",table.River.Select(t => (int)t.Seat*100 + t.Face + (t.Claimed ? 50 : 0))));
        }

        internal static TableReading Example(MatchLength length)
        {
            var start = TableReading.Example(length);
            var rivers = new[] {
                new[] { 30, 32, 9, 24, 18, 8, 11 },
                new[] { 27, 30, 17, 8, 1, 19, 12 },
                new[] { 29, 0, 31, 26, 23, 3, 10 },
                new[] { 28, 27, 26, 7, 9, 22, 15 }
            };
            var river = rivers.SelectMany((row, seat) => row.Select((face, i) =>
                new RiverTile((Seat)seat,face,seat == 2 && i == 6,
                    new System.Drawing.Rectangle(43*(i%6),62*(i/6),43,60)))).ToArray();
            var match = new MatchPosition(0,0,0,0,new[] {25000,25000,24000,25000},1,start.DetectedLength);
            return new TableReading(start.Hand,start.Indicators,river,13,0,new int[0],roundWind:27,seatWind:27,
                match:match,detectedLength:start.DetectedLength,remaining:41);
        }

        internal DiscardRisk Against(DiscardOption option, int index)
        {
            var original = behavior == null ? option.ByOpponent[index].Risk : behavior.RiskAgainst(option,index);
            var player = Players[index];
            int k = Tiles.Kind(option.Face);
            if (!player.Reliable || player.Input.Discards[k] > 0 || original.Probability == 0) return original;
            double chance = player.Ron[k];
            if (behavior != null)
                chance *= behavior.PassedRiichi(index,option.Face) ? .19 : 1 - .65 * behavior.Folding(index);
            double loss = chance * player.Points * (option.Face >= 34 ? 1.33 : 1);
            // Retain the existing suji, wall and dora heuristics alongside the fitted estimates.
            return new DiscardRisk(.5 * (original.Probability + chance), .5 * (original.ExpectedLoss + loss));
        }

        internal DiscardRisk Risk(DiscardOption option)
        {
            double pass = 1, loss = 0;
            for (int i = 0; i < Players.Length; i++)
            {
                var risk = Against(option,i);
                pass *= 1 - risk.Probability;
                loss += risk.ExpectedLoss;
            }
            return new DiscardRisk(1-pass,loss);
        }
    }
}
