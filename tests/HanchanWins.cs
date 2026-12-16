using System;
using System.Collections.Generic;
using System.Linq;

namespace MahjongAssistant
{
    internal static partial class Hanchan
    {
        private static WinningTile CheckTsumo(MatchState state, Wall wall, int actor, int face,
            bool rinshan, bool lastLive, bool heavenly)
        {
            PlayerState player = state.P[actor];
            if (player.Hand.Count + 3 * player.Melds.Count != 14) return null;
            int[] counts = TileCounts(player.Hand);
            if (new Shanten(player.Melds.Count).Calculate(counts) >= 0) return null;

            WinSituation situation = WinSituation.None;
            if (heavenly) situation = WinSituation.Heavenly;
            else if (rinshan) situation = WinSituation.Rinshan;
            else if (lastLive) situation = WinSituation.LastDraw;
            else if (actor != state.Dealer && player.River.Count == 0 && !state.AnyCall) situation = WinSituation.Earthly;
            WinningTile score = ScoreWin(state, wall, player, counts, face, situation, false);
            return score.TsumoScore != null ? score : null;
        }

        private static List<int> FindRonWinners(MatchState state, Wall wall, int source, int face, WinSituation situation,
            bool closedKan, Func<int, bool> acceptsRon = null)
        {
            var winners = new List<int>();
            for (int offset = 1; offset < Players; offset++)
            {
                int actor = (source + offset) % Players;
                PlayerState player = state.P[actor];
                if (CheckRon(state, wall, player, face, situation, closedKan) == null) continue;
                if (acceptsRon == null || acceptsRon(actor)) winners.Add(actor);
                else if (player.Riichi) player.RiichiFuriten = true;
                else player.TemporaryFuriten = true;
            }
            return winners;
        }

        private static void SetRonScores(MatchState state, Wall wall, HandEnd end, int source, int face,
            WinSituation situation, bool closedKan)
        {
            foreach (int winner in end.Winners)
            {
                WinningTile result = CheckRon(state, wall, state.P[winner], face, situation, closedKan);
                if (result == null) throw new InvalidOperationException("Accepted ron became illegal before settlement.");
                end.Scores[winner] = result.RonScore;
            }
            end.RiichiStickWinner = end.Winners.OrderBy(winner => (winner - source + Players) % Players).First();
        }

        private static WinningTile CheckRon(MatchState state, Wall wall, PlayerState player, int face,
            WinSituation situation, bool closedKan)
        {
            if (player.TemporaryFuriten || player.RiichiFuriten || player.Hand.Count + 3 * player.Melds.Count != 13
                || (closedKan && player.Melds.Count != 0)) return null;

            int kind = Tiles.Kind(face);
            if (player.Riichi && (player.RiichiWaitMask & (1UL << kind)) == 0) return null;
            int[] counts = TileCounts(player.Hand);
            int[] fixedCounts = TileCounts(player.Melds.SelectMany(meld => meld.Faces));
            if (counts[kind] + fixedCounts[kind] >= 4) return null;
            var solver = new Shanten(player.Melds.Count);
            counts[kind]++;
            if (solver.Calculate(counts) >= 0) return null;
            counts[kind]--;

            // A discarded structural winning tile makes the whole wait furiten, even on the no-yaku side.
            foreach (int own in player.OwnDiscards)
            {
                if (player.Riichi)
                {
                    if ((player.RiichiWaitMask & (1UL << own)) != 0) return null;
                    continue;
                }
                if (counts[own] + fixedCounts[own] >= 4) continue;
                counts[own]++;
                bool wait = solver.Calculate(counts) < 0;
                counts[own]--;
                if (wait) return null;
            }

            counts[kind]++;
            WinningTile score = ScoreWin(state, wall, player, counts, face, situation, true);
            if (score.RonScore == null || (closedKan && !score.RonScore.Yaku.Contains("国士无双"))) return null;
            return score;
        }

        private static WinningTile ScoreWin(MatchState state, Wall wall, PlayerState player, int[] counts, int face,
            WinSituation situation, bool ron)
        {
            int[] meldTiles = player.Melds.SelectMany(meld => meld.Faces).ToArray();
            var table = new TableReading(player.Hand.ToArray(), wall.Indicators, new RiverTile[0], -1,
                player.Melds.Count, meldTiles, roundWind: state.RoundWind, seatWind: player.SeatWind,
                fixedGroups: player.Melds.Select(meld => meld.Group).ToArray());
            if (player.DoubleRiichi) situation |= WinSituation.DoubleRiichi;
            if (player.Ippatsu) situation |= WinSituation.Ippatsu;
            int red = player.Hand.Count(tile => tile >= Tiles.Kinds) + meldTiles.Count(tile => tile >= Tiles.Kinds)
                + (ron && face >= Tiles.Kinds ? 1 : 0);
            return YakuRules.Check(table, counts, Tiles.Kind(face), player.Riichi, red,
                new WinContext(situation, player.Riichi ? wall.UraIndicators : null));
        }

        private static int[] TileCounts(IEnumerable<int> faces)
        {
            var counts = new int[Tiles.Kinds];
            foreach (int face in faces) counts[Tiles.Kind(face)]++;
            return counts;
        }

        private static ulong CompletionMask(PlayerState player)
        {
            if (player.Hand.Count + 3 * player.Melds.Count != 13) return 0;
            int[] counts = TileCounts(player.Hand);
            var solver = new Shanten(player.Melds.Count);
            if (solver.Calculate(counts) != 0) return 0;
            return solver.CompletingKinds(counts, TileCounts(player.Melds.SelectMany(meld => meld.Faces)));
        }

        private static bool IsTenpai(PlayerState player) { return CompletionMask(player) != 0; }

        // Counts only yaku-legal winning copies remaining from public information. Opponent
        // concealed hands are deliberately never inspected, by either strategy or telemetry.
        private static bool CalledTenpaiHasNoYakuOuts(MatchState state, Wall wall, PlayerState player)
        {
            int[] counts = TileCounts(player.Hand);
            var solver = new Shanten(player.Melds.Count);
            if (solver.Calculate(counts) != 0) return false;
            int[] fixedCounts = TileCounts(player.Melds.SelectMany(meld => meld.Faces));
            ulong waits = solver.CompletingKinds(counts, fixedCounts);
            int[] visible = new int[Tiles.Kinds];
            foreach (int face in player.Hand.Concat(player.Melds.SelectMany(meld => meld.Faces))
                .Concat(state.P.SelectMany(p => p.River.Where(tile => !tile.Claimed).Select(tile => tile.Face)))
                .Concat(state.P.Where(p => p != player).SelectMany(p => p.Melds.SelectMany(meld => meld.Faces))))
                visible[Tiles.Kind(face)]++;
            var table = new TableReading(player.Hand.ToArray(), wall.Indicators, new RiverTile[0], -1,
                player.Melds.Count, player.Melds.SelectMany(meld => meld.Faces).ToArray(),
                roundWind: state.RoundWind, seatWind: player.SeatWind,
                fixedGroups: player.Melds.Select(meld => meld.Group).ToArray());
            for (int kind = 0; kind < Tiles.Kinds; kind++)
            {
                if ((waits & (1UL << kind)) == 0 || visible[kind] >= 4) continue;
                counts[kind]++;
                WinningTile win = YakuRules.Check(table, counts, kind, false, 0, new WinContext(WinSituation.None, null));
                counts[kind]--;
                if (win != null && win.HasYaku) return false;
            }
            return true;
        }

        private static void DeclareRiichi(MatchState state, int actor, int discardFace)
        {
            PlayerState player = state.P[actor];
            ulong wait = CompletionMask(player);
            if (player.Riichi || player.Score < 1000 || player.Melds.Any(meld => meld.Group.Open)
                || wait == 0 || player.River.Count == 0 || player.River[player.River.Count - 1].Face != discardFace)
                throw new InvalidOperationException("Illegal riichi declaration.");
            player.Score -= 1000;
            state.Pot++;
            player.Riichi = true;
            player.DoubleRiichi = player.River.Count == 1 && !state.AnyCall;
            player.Ippatsu = true;
            player.RiichiWaitMask = wait;
            player.River[player.River.Count - 1].Riichi = true;
        }

        private static void CheckWinRules()
        {
            var state = new MatchState(1, 0, DiscardPolicy.Selective) { Dealer = 0, RoundWind = 27 };
            var wall = new Wall(1, 0);
            PlayerState player = state.P[1];
            player.SeatWind = 28;
            player.Hand.AddRange(new[] { 0, 1, 2, 2, 3, 4, 12, 13, 13, 13, 14, 23, 24 });
            if (!IsTenpai(player) || CheckRon(state, wall, player, 25, WinSituation.None, false) == null)
                throw new InvalidOperationException("Test hand must be a legitimate ron.");
            player.OwnDiscards.Add(22);
            if (CheckRon(state, wall, player, 25, WinSituation.None, false) != null)
                throw new InvalidOperationException("The discarded other side of a wait must block ron.");
            player.OwnDiscards.Clear();

            FindRonWinners(state, wall, 0, 25, WinSituation.None, false, actor => false);
            if (!player.TemporaryFuriten || CheckRon(state, wall, player, 25, WinSituation.None, false) != null)
                throw new InvalidOperationException("Passing on ron must trigger temporary furiten.");
            player.TemporaryFuriten = false;
            player.River.Add(new RiverEntry { Face = 28, Owner = 1 });
            DeclareRiichi(state, 1, 28);
            FindRonWinners(state, wall, 0, 25, WinSituation.None, false, actor => false);
            if (!player.DoubleRiichi || !player.RiichiFuriten || player.Score != 24000 || state.Pot != 1
                || CheckRon(state, wall, player, 25, WinSituation.None, false) != null)
                throw new InvalidOperationException("Riichi deposit, double riichi or permanent pass furiten is wrong.");

            PlayerState orphans = state.P[2];
            orphans.SeatWind = 29;
            orphans.Hand.AddRange(new[] { 0, 8, 9, 17, 18, 26, 27, 28, 29, 30, 31, 32, 33 });
            player.RiichiFuriten = false;
            if (CheckRon(state, wall, player, 25, WinSituation.Chankan, false) == null
                || CheckRon(state, wall, orphans, 33, WinSituation.Chankan, true) == null
                || CheckRon(state, wall, player, 25, WinSituation.Chankan, true) != null)
                throw new InvalidOperationException("Robbing a concealed kan is restricted to thirteen orphans.");
        }
    }
}
