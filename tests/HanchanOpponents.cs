using System;
using System.Collections.Generic;
using System.Linq;

namespace MahjongAssistant
{
    internal static partial class Hanchan
    {
        private struct OpponentDiscard
        {
            internal int Face;
            internal int Shanten;
            internal int Ukeire;
            internal int LostDora;
            internal bool SafeAgainstRiichi;
        }

        private static int FastOpponentDiscard(MatchState state, Wall wall, int actor, int drawIndex, bool called, bool guarded)
        {
            PlayerState player = state.P[actor];
            if (player.Riichi)
            {
                if (drawIndex < 0) throw new InvalidOperationException("A locked hand must discard its draw.");
                return player.Hand[drawIndex];
            }

            var counts = TileCounts(player.Hand);
            var ownMelds = TileCounts(player.Melds.SelectMany(meld => meld.Faces));
            int[] visible = (int[])counts.Clone();
            foreach (int indicator in wall.Indicators) visible[Tiles.Kind(indicator)]++;
            foreach (PlayerState opponent in state.P)
            {
                foreach (Meld meld in opponent.Melds)
                    foreach (int face in meld.Faces) visible[Tiles.Kind(face)]++;
                foreach (RiverEntry discarded in opponent.River)
                    if (!discarded.Claimed) visible[Tiles.Kind(discarded.Face)]++;
            }

            var solver = new Shanten(player.Melds.Count);
            var riichi = state.P.Where(opponent => opponent != player && opponent.Riichi).ToArray();
            int[] doras = wall.Indicators.Select(Tiles.DoraAfter).ToArray();
            var allowed = player.Hand.Distinct().Where(face => !called || player.CallRestrictedKinds == null
                || !player.CallRestrictedKinds.Contains(Tiles.Kind(face))).ToArray();
            if (allowed.Length == 0) throw new InvalidOperationException("No legal discard for an opponent after calling.");

            var options = new List<OpponentDiscard>(allowed.Length);
            foreach (int face in allowed)
            {
                int kind = Tiles.Kind(face);
                counts[kind]--;
                int after = solver.Calculate(counts);
                counts[kind]++;
                options.Add(new OpponentDiscard { Face = face, Shanten = after,
                    LostDora = doras.Count(dora => dora == kind) + (face >= Tiles.Kinds ? 1 : 0),
                    SafeAgainstRiichi = riichi.All(opponent => opponent.OwnDiscards.Contains(kind)) });
            }

            int closest = options.Min(option => option.Shanten);
            bool fold = riichi.Length > 0 && closest >= (guarded ? 1 : 2) && options.Any(option => option.SafeAgainstRiichi);
            if (fold) closest = options.Where(option => option.SafeAgainstRiichi).Min(option => option.Shanten);
            OpponentDiscard[] finalists = options.Where(option => option.Shanten == closest && (!fold || option.SafeAgainstRiichi)).ToArray();
            for (int i = 0; i < finalists.Length; i++)
            {
                int kind = Tiles.Kind(finalists[i].Face);
                counts[kind]--;
                int improving = 0;
                for (int draw = 0; draw < Tiles.Kinds; draw++)
                {
                    if (visible[draw] >= 4 || counts[draw] + ownMelds[draw] >= 4) continue;
                    counts[draw]++;
                    if (solver.Calculate(counts) < closest) improving += 4 - visible[draw];
                    counts[draw]--;
                }
                finalists[i].Ukeire = improving;
                counts[kind]++;
            }
            return finalists.OrderByDescending(option => option.Ukeire).ThenBy(option => option.LostDora)
                .ThenByDescending(option => drawIndex >= 0 && option.Face == player.Hand[drawIndex]).First().Face;
        }
    }
}
