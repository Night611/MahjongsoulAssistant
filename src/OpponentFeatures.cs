using System;
using System.Linq;

namespace MahjongAssistant
{
    // This is the only input to training and inference. No concealed opponent tiles or future events.
    internal sealed class OpponentFeatures
    {
        internal readonly int[] Visible = new int[34], Own = new int[34], Dora = new int[34];
        internal readonly int[] Discards = new int[34], Last = new int[34], Calls = new int[34];
        internal readonly int[] SuitDrops = new int[4], SuitCalls = new int[4];
        internal readonly int Turn, Wind, Round, Groups, Open, ValueGroups, ExposedBonus, Sequences;
        internal readonly bool Ready;
        internal readonly double[] State;

        internal OpponentFeatures(TableReading table, int index)
        {
            var seat = Advice.Opponents[index];
            Wind = table.SeatWind < 27 ? -1 : 27 + (table.SeatWind - 27 + 4 - (int)seat) % 4;
            Round = table.RoundWind;
            Ready = table.RiichiSeats[(int)seat];
            Groups = Math.Max(table.OpponentMeldCounts[index], table.OpponentMelds[index].Length);
            foreach (int face in table.Hand) Own[Tiles.Kind(face)]++;
            foreach (int face in table.Indicators) Dora[Tiles.DoraAfter(face)]++;
            foreach (int face in table.Hand.Concat(table.Indicators).Concat(table.MeldTiles)
                .Concat(table.OpponentMelds.SelectMany(set => set).SelectMany(group => group.Faces)))
                Visible[Tiles.Kind(face)]++;
            foreach (var tile in table.River)
                if (!tile.Claimed) Visible[Tiles.Kind(tile.Face)]++;
            foreach (var group in table.OpponentMelds[index])
            {
                if (group.Shape.Open) Open++;
                if (group.Shape.Sequence) Sequences++;
                else if (Value(group.Shape.Kind)) ValueGroups++;
                SuitCalls[group.Shape.Kind / 9]++;
                foreach (int face in group.Faces)
                {
                    int k = Tiles.Kind(face);
                    Calls[k]++;
                    ExposedBonus += Dora[k] + (face >= 34 ? 1 : 0);
                }
            }
            int central = 0, recent = 0, bonus = 0;
            foreach (var tile in table.River.Where(t => t.Seat == seat)
                .OrderBy(t => t.RiverRow).ThenBy(t => t.BoundsInRiver.X))
            {
                int k = Tiles.Kind(tile.Face);
                Last[k] = ++Turn;
                Discards[k]++;
                SuitDrops[k / 9]++;
                bool middle = k < 27 && k % 9 >= 2 && k % 9 <= 6;
                if (middle) central++;
                recent = (recent >> 1) + (middle ? 4 : 0);
                bonus += Dora[k] + (tile.Face >= 34 ? 1 : 0);
            }
            double turns = Math.Min(20, Turn) / 10.0;
            State = new double[] { 1, turns, turns*turns, Groups, Groups*turns, Groups*Groups/4.0, Open > 0 ? 1 : 0,
                Sequences, ValueGroups, ExposedBonus, central/4.0, recent/7.0, bonus, SuitDrops[3]/4.0,
                SuitDrops.Take(3).Min()/3.0, Wind == 27 ? 1 : 0, Ready ? 1 : 0 };
        }

        private bool Value(int k) { return k >= 31 || k == Wind || k == Round; }

        internal double[] Tile(int k)
        {
            bool suit = k < 27;
            int rank = k % 9, s = k / 9, near = 0, suji = 0, live = 0, adjacent = 0, other = 0;
            if (suit)
            {
                for (int d = -1; d <= 1; d += 2)
                {
                    if (rank+d < 0 || rank+d > 8) continue;
                    near += Discards[k+d];
                    adjacent += Visible[k+d];
                    if (rank+2*d < 0 || rank+2*d > 8) continue;
                    near += Discards[k+2*d];
                    if (Visible[k+d] >= 4 || Visible[k+2*d] >= 4) continue;
                    if (rank+3*d < 0 || rank+3*d > 8) other++;
                    else if (Discards[k+3*d] > 0) suji++;
                    else live++;
                }
                if (rank > 0 && rank < 8 && Visible[k-1] < 4 && Visible[k+1] < 4) other++;
            }
            return new double[] { 1, Visible[k], Visible[k] >= 3 ? 1 : 0, Discards[k], Last[k] / 10.0,
                Dora[k], Calls[k], suit ? Math.Min(rank, 8-rank)/4.0 : 0, suit ? 0 : 1, Value(k) ? 1 : 0,
                suit ? 0 : Visible[k], suit ? 0 : Visible[k] >= 3 ? 1 : 0, near, adjacent/4.0,
                live, suji, other, suit ? SuitDrops[s]/4.0 : 0, suit ? SuitCalls[s] : 0,
                suit ? Groups - SuitCalls[s] - SuitCalls[3] : 0, Groups, Turn/10.0, Ready ? 1 : 0,
                Groups > 0 ? 1 : 0, Groups > 0 && YakuRules.Simple(k) ? 1 : 0,
                suit && YakuRules.Simple(k) ? 1 : 0, suit && Visible[k] >= 3 && live+suji+other == 0 ? 1 : 0 };
        }
    }
}
