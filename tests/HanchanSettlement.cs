using System;
using System.Linq;
using MatchState = MahjongAssistant.Hanchan.MatchState;
using PlayerState = MahjongAssistant.Hanchan.PlayerState;
using HandEnd = MahjongAssistant.Hanchan.HandEnd;
using Wall = MahjongAssistant.Hanchan.Wall;

namespace MahjongAssistant
{
    internal static class HanchanSettlement
    {
        private const int Seats = 4;
        private const int FirstTarget = 30000;

        internal static void Apply(MatchState state, Wall wall, HandEnd end)
        {
            if (wall != null) AssertTileConservation(state, wall);
            if (end.Abortive) state.Abortives++;
            else if (end.Exhaustive)
            {
                if (wall != null && wall.HasLive) throw new InvalidOperationException("Exhaustive draw with live tiles left.");
                ExhaustiveDraw(state, end);
            }
            else Wins(state, end);
            AssertPointConservation(state);
        }

        private static void AssertTileConservation(MatchState state, Wall wall)
        {
            var drawn = new int[Tiles.Faces];
            for (int index = 0; index < wall.Cursor; index++) drawn[wall.Faces[index]]++;
            for (int rinshan = 0; rinshan < wall.RinshanCount; rinshan++) drawn[wall.Faces[125 - rinshan]]++;
            foreach (PlayerState player in state.P)
            {
                foreach (int face in player.Hand) drawn[face]--;
                foreach (var meld in player.Melds)
                    foreach (int face in meld.Faces) drawn[face]--;
                foreach (var tile in player.River)
                    if (!tile.Claimed) drawn[tile.Face]--;
            }
            if (drawn.Any(copies => copies != 0))
                throw new InvalidOperationException("Drawn tiles, rivers and melds do not balance, seed " + state.Seed
                    + ", wall " + state.WallHandNo);
        }

        private static void ExhaustiveDraw(MatchState state, HandEnd end)
        {
            end.DealerTenpai = end.Tenpai[state.Dealer];
            int[] nagashi = Enumerable.Range(0, Seats).Where(seat => state.P[seat].River.Count > 0
                && state.P[seat].River.All(discard => !discard.Claimed && !YakuRules.Simple(Tiles.Kind(discard.Face)))).ToArray();
            end.Nagashi = nagashi.Length > 0;
            if (end.Nagashi)
            {
                state.NagashiWins += nagashi.Length;
                foreach (int winner in nagashi) PayTsumo(state, winner, 2000, 0);
                return;
            }

            state.TenpaiDraws++;
            int ready = end.Tenpai.Count(tenpai => tenpai);
            if (ready == 0 || ready == Seats) return;
            for (int seat = 0; seat < Seats; seat++)
                state.P[seat].Score += end.Tenpai[seat] ? 3000 / ready : -3000 / (Seats - ready);
        }

        private static void Wins(MatchState state, HandEnd end)
        {
            if (end.Winners.Count == 0 || end.Winners.Count != end.Winners.Distinct().Count())
                throw new InvalidOperationException("Winning hand without distinct winners.");
            if (end.Tsumo ? end.Winners.Count != 1 : end.Discarder < 0 || end.Winners.Contains(end.Discarder))
                throw new InvalidOperationException("The hand ended with incompatible winners.");

            int[] winners = end.Tsumo ? end.Winners.ToArray()
                : end.Winners.OrderBy(winner => (winner - end.Discarder + Seats) % Seats).ToArray();
            if (end.RiichiStickWinner >= 0 && end.RiichiStickWinner != winners[0])
                throw new InvalidOperationException("Deposits must go to the nearest winner after the discarder.");
            for (int i = 0; i < winners.Length; i++)
            {
                int winner = winners[i];
                PlayerState player = state.P[winner];
                HandScore score = end.Scores[winner];
                if (score == null) throw new InvalidOperationException("Missing scored hand for seat " + winner);
                player.Wins++;
                if (end.Tsumo) player.Tsumos++;
                else player.Rons++;

                int paoSeat = -1;
                int paoBase = 0;
                if (score.Yakuman > 0 && player.PaoDaisangen >= 0 && score.Yaku.Contains("大三元"))
                {
                    paoSeat = player.PaoDaisangen;
                    paoBase = 8000;
                }
                if (score.Yakuman > 0 && player.PaoDaisuushi >= 0 && score.Yaku.Contains("大四喜"))
                {
                    paoSeat = player.PaoDaisuushi;
                    paoBase = 16000;
                }
                PayWin(state, end, winner, score.BasePoints, paoSeat, paoBase, i == 0 ? state.Honba : 0);
            }

            if (!end.Tsumo) state.P[end.Discarder].DealIns++;
            AwardPotTo(state, winners[0]);
        }

        private static void PayWin(MatchState state, HandEnd end, int winner, int basePoints, int paoSeat, int paoBase, int honba)
        {
            int multiplier = winner == state.Dealer ? 6 : 4;
            int regular = basePoints - paoBase;
            if (paoSeat == winner || regular < 0) throw new InvalidOperationException("Incompatible responsibility payment.");
            if (end.Tsumo)
            {
                PayTsumo(state, winner, regular, paoSeat >= 0 ? 0 : honba);
                if (paoSeat >= 0) Transfer(state, paoSeat, winner, paoBase * multiplier + honba * 300);
                return;
            }

            int ron = HandScore.RoundPayment(regular * multiplier);
            if (paoSeat < 0)
            {
                Transfer(state, end.Discarder, winner, ron + honba * 300);
                return;
            }
            if (paoSeat == end.Discarder) Transfer(state, paoSeat, winner, ron + paoBase * multiplier + honba * 300);
            else
            {
                int half = paoBase * multiplier / 2;
                Transfer(state, end.Discarder, winner, ron + half);
                Transfer(state, paoSeat, winner, half + honba * 300);
            }
        }

        private static void PayTsumo(MatchState state, int winner, int basePoints, int honba)
        {
            for (int payer = 0; payer < Seats; payer++)
            {
                if (payer == winner) continue;
                int payment = HandScore.RoundPayment(basePoints * (winner == state.Dealer || payer == state.Dealer ? 2 : 1));
                Transfer(state, payer, winner, payment + honba * 100);
            }
        }

        private static void Transfer(MatchState state, int payer, int winner, int points)
        {
            state.P[payer].Score -= points;
            state.P[winner].Score += points;
        }

        internal static bool DealerContinues(MatchState state, HandEnd end)
        {
            return end.Abortive || (end.Exhaustive ? end.Tenpai[state.Dealer] : end.Winners.Contains(state.Dealer));
        }

        internal static int NextHonba(MatchState state, HandEnd end)
        {
            return end.Exhaustive || DealerContinues(state, end) ? state.Honba + 1 : 0;
        }

        internal static bool ShouldStop(MatchState state, HandEnd end, int scheduledHand)
        {
            if (state.P.Any(player => player.Score < 0)) return true;
            int firstStageEnd = state.Format == Hanchan.MatchFormat.Tonpu ? 3 : 7;
            int maxScheduled = state.Format == Hanchan.MatchFormat.Tonpu ? 7 : 11;
            if (scheduledHand < firstStageEnd || end.Abortive) return false;

            int first = Rank(state.P, state.StartingDealer)[0];
            bool targetMet = state.P[first].Score >= FirstTarget;
            bool dealerKeepsSeat = DealerContinues(state, end);
            if ((scheduledHand == firstStageEnd || scheduledHand == maxScheduled) && first == state.Dealer && targetMet && dealerKeepsSeat)
                return true;
            bool dealerMultiRon = !end.Exhaustive && !end.Tsumo && end.Winners.Count > 1 && dealerKeepsSeat;
            if (targetMet && !dealerMultiRon) return true;
            if (scheduledHand == firstStageEnd) return false;
            return scheduledHand == maxScheduled;
        }

        internal static int[] Rank(PlayerState[] players, int startingDealer)
        {
            return Enumerable.Range(0, Seats).OrderByDescending(seat => players[seat].Score)
                .ThenBy(seat => (seat - startingDealer + Seats) % Seats).ToArray();
        }

        internal static void AwardPot(MatchState state)
        {
            if (state.Pot != 0) AwardPotTo(state, Rank(state.P, state.StartingDealer)[0]);
        }

        private static void AwardPotTo(MatchState state, int winner)
        {
            state.P[winner].Score += state.Pot * 1000;
            state.Pot = 0;
        }

        internal static void AssertPointConservation(MatchState state)
        {
            if (state.Pot < 0 || state.P.Sum(player => player.Score) + state.Pot * 1000 != 100000)
                throw new InvalidOperationException("Points and deposits do not balance, seed " + state.Seed);
        }

        internal static void CheckRules()
        {
            var triple = new MatchState(1, 0, DiscardPolicy.Selective) { Dealer = 0, Honba = 2, Pot = 1 };
            triple.P[2].Score -= 1000;
            var ron = new HandEnd { Discarder = 2 };
            ron.Winners.AddRange(new[] { 0, 1, 3 });
            foreach (int winner in ron.Winners) ron.Scores[winner] = new HandScore("役牌", 1, 30, 0, winner == 0, false);
            Apply(triple, null, ron);
            Require(triple.P.Select(player => player.Score).SequenceEqual(new[] { 26500, 26000, 19900, 27600 })
                && triple.P[2].DealIns == 1 && DealerContinues(triple, ron), "triple ron and nearest winner's deposits/honba");

            var exhausted = new MatchState(2, 0, DiscardPolicy.Selective) { Dealer = 0, Honba = 2 };
            var draw = new HandEnd { Exhaustive = true };
            draw.Tenpai[1] = true;
            Apply(exhausted, null, draw);
            Require(exhausted.P.Select(player => player.Score).SequenceEqual(new[] { 24000, 28000, 24000, 24000 })
                && !DealerContinues(exhausted, draw) && NextHonba(exhausted, draw) == 3 && !ShouldStop(exhausted, draw, 7)
                && ShouldStop(exhausted, draw, 11), "draw settlement, accumulated honba, West extension and West cap");
            exhausted.P[0].Score += 6000;
            exhausted.P[3].Score -= 6000;
            draw.Tenpai[0] = true;
            Require(ShouldStop(exhausted, draw, 7) && DealerContinues(exhausted, draw), "dealer tenpai-yame at exactly 30000");

            var west = new MatchState(5, 0, DiscardPolicy.Selective) { Dealer = 0 };
            west.P[1].Score = 30000;
            west.P[2].Score = 0;
            west.P[3].Score = 45000;
            Require(!ShouldStop(west, draw, 1), "zero points alone do not end a hanchan");
            var multiWest = new HandEnd { Discarder = 2 };
            multiWest.Winners.AddRange(new[] { 0, 1 });
            Require(!ShouldStop(west, multiWest, 9), "dealer has continuation priority after multi-ron in West");
            multiWest.Winners.Remove(0);
            Require(ShouldStop(west, multiWest, 9), "West ends after a non-dealer reaches the target");

            var tonpu = new MatchState(6, 0, DiscardPolicy.Selective, "fast", Hanchan.MatchFormat.Tonpu) { Dealer = 0 };
            var normalWin = new HandEnd { Discarder = 1 };
            normalWin.Winners.Add(2);
            tonpu.P[0].Score = 31000;
            Require(ShouldStop(tonpu, normalWin, 3), "East ends after East 4 when the leader reached 30000");
            tonpu.P[0].Score = 29000;
            Require(!ShouldStop(tonpu, normalWin, 3) && ShouldStop(tonpu, normalWin, 7),
                "East-only mode enters South when below target and stops after South 4");

            var pao = new MatchState(3, 0, DiscardPolicy.Selective) { Dealer = 0, Honba = 1 };
            pao.P[1].PaoDaisangen = 0;
            var compound = new HandEnd { Discarder = 2 };
            compound.Winners.Add(1);
            compound.Scores[1] = new HandScore("大三元、字一色", 0, 0, 2, false, false);
            Apply(pao, null, compound);
            Require(pao.P.Select(player => player.Score).SequenceEqual(new[] { 8700, 89300, -23000, 25000 })
                && ShouldStop(pao, compound, 0), "split yakuman liability, honba and bust at a negative score");

            var nagashi = new MatchState(4, 0, DiscardPolicy.Selective) { Dealer = 0, Honba = 2, Pot = 1 };
            nagashi.P[1].Score -= 1000;
            nagashi.P[0].River.Add(new Hanchan.RiverEntry { Face = 0 });
            nagashi.P[3].River.Add(new Hanchan.RiverEntry { Face = 27 });
            var mangan = new HandEnd { Exhaustive = true };
            mangan.Tenpai[1] = true;
            Apply(nagashi, null, mangan);
            Require(nagashi.P.Select(player => player.Score).SequenceEqual(new[] { 33000, 18000, 19000, 29000 })
                && nagashi.Pot == 1 && nagashi.NagashiWins == 2 && nagashi.P.All(player => player.Wins == 0)
                && !DealerContinues(nagashi, mangan), "two nagashi mangan settle as a draw without claiming deposits");
            AwardPot(nagashi);
            AssertPointConservation(nagashi);
            Require(nagashi.P[0].Score == 34000 && Rank(new MatchState(0, 0, DiscardPolicy.Efficiency).P, 2)[0] == 2,
                "final deposits and starting-dealer tiebreak");
        }

        private static void Require(bool condition, string rule)
        {
            if (!condition) throw new InvalidOperationException("Settlement test failed: " + rule);
        }
    }
}
