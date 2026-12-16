using System;
using System.Collections.Generic;
using System.Linq;

namespace MahjongAssistant
{
    internal enum DiscardPolicy
    {
        Efficiency, Value, Aggressive, Balanced, Cautious, Tempo, Adaptive, Selective,
        Endgame, CallGuard, MatchAware, RankAware, RankAttack, OpponentAware, OpponentGuard, OpponentTempo,
        Unified, UnifiedLate, YakuAware, YakuDefense, YakuProgress
    }

    internal struct DiscardRisk
    {
        internal readonly double Probability;
        internal readonly double ExpectedLoss;

        internal DiscardRisk(double probability, double expectedLoss)
        {
            Probability = probability;
            ExpectedLoss = expectedLoss;
        }

        internal static DiscardRisk Combine(Danger[] opponents)
        {
            double passes = 1;
            double loss = 0;
            foreach (Danger opponent in opponents)
            {
                passes *= 1 - opponent.Risk.Probability;
                loss += opponent.Risk.ExpectedLoss;
            }
            return new DiscardRisk(1 - passes, loss);
        }
    }

    internal sealed class OpponentThreat
    {
        // Ninth-turn anchors for an opponent already in tenpai, organized by tile rank.
        private static readonly double[] Unsuji = { .074, .086, .095, .131, .128, .131, .095, .086, .074 };
        private static readonly double[] AllSuji = { .018, .039, .055, .023, .022, .023, .055, .039, .018 };
        private static readonly double[] Honor = { .0002, .002, .018, .040, .040 };
        private static readonly double[] ValueHonor = { .0002, .003, .019, .046, .046 };
        private readonly HashSet<int> safe;
        private readonly int[] visible;
        private readonly int[] doras;
        private readonly int wind;
        private readonly int roundWind;
        private readonly int turn;
        private readonly bool riichi;
        private readonly int meldCount;

        internal OpponentThreat(TableReading table, Seat seat, HashSet<int> safe, int[] visible, int[] doras, bool riichi)
        {
            this.safe = safe;
            this.visible = visible;
            this.doras = doras;
            this.riichi = riichi;
            roundWind = table.RoundWind;
            wind = table.SeatWind < 0 ? -1 : 27 + (table.SeatWind - 27 - (int)seat + 4) % 4;
            turn = Math.Min(19, Math.Max(table.River.Length / 4, table.River.Count(tile => tile.Seat == seat)));
            meldCount = table.OpponentMeldCounts[(int)seat - 1];
        }

        internal DiscardRisk Estimate(int face)
        {
            int kind = Tiles.Kind(face);
            if (safe.Contains(kind)) return default(DiscardRisk);

            int left = Math.Max(0, 4 - visible[kind]);
            double turnScale = 0.55 + 0.05 * turn + 0.004 * Math.Max(0, turn - 9) * Math.Max(0, turn - 9);
            double hitIfReady = kind >= 27 ? (kind == wind || kind == roundWind || kind >= 31 ? ValueHonor : Honor)[left]
                : SuitedHit(kind, left);
            double tenpai = riichi ? 1 : Math.Min(.94, .01 + .013 * turn + meldCount * (.105 + .004 * turn));
            if (!riichi && meldCount == 4) tenpai = .98;

            double probability = Math.Min(.35, tenpai * hitIfReady * turnScale);
            int dora = doras.Count(tile => tile == kind) + (face >= Tiles.Kinds ? 1 : 0);
            double payment = riichi ? 5600 + 95 * turn : meldCount > 0 ? 3100 + 450 * meldCount : 3300 + 35 * turn;
            payment *= (wind == 27 ? 1.5 : 1) * (1 + .33 * dora);
            return new DiscardRisk(probability, probability * payment);
        }

        private double SuitedHit(int kind, int left)
        {
            int rank = kind % 9;
            bool lowPossible = rank >= 3 && visible[kind - 2] < 4 && visible[kind - 1] < 4;
            bool highPossible = rank <= 5 && visible[kind + 1] < 4 && visible[kind + 2] < 4;
            int liveTwoSided = (lowPossible && !safe.Contains(kind - 3) ? 1 : 0)
                + (highPossible && !safe.Contains(kind + 3) ? 1 : 0);
            int twoSided = rank >= 3 && rank <= 5 ? 2 : 1;
            bool hasOtherSequence = (rank >= 1 && rank <= 7 && visible[kind - 1] < 4 && visible[kind + 1] < 4)
                || (rank == 2 && visible[kind - 2] < 4 && visible[kind - 1] < 4)
                || (rank == 6 && visible[kind + 1] < 4 && visible[kind + 2] < 4);
            double residual = AllSuji[rank] * (hasOtherSequence ? .62 + .127 * left : .02 + .29 * left);
            return residual + (Unsuji[rank] - AllSuji[rank]) * liveTwoSided / twoSided;
        }
    }

    internal struct AttackValue
    {
        internal readonly double Payout;
        internal readonly double ExpectedPoints;
        internal readonly bool IncludesRiichi;
        internal readonly double ProgressValue;
        internal readonly bool UnderThreat;
        internal readonly double DrawSettlement;

        internal AttackValue(double payout, double expectedPoints, bool includesRiichi, double progressValue, bool underThreat,
            double drawSettlement = 0)
        {
            Payout = payout;
            ExpectedPoints = expectedPoints;
            IncludesRiichi = includesRiichi;
            ProgressValue = progressValue;
            UnderThreat = underThreat;
            DrawSettlement = drawSettlement;
        }
    }

    internal sealed class AttackModel
    {
        private readonly TableReading table;
        private readonly Shanten solver;
        private readonly int[] visible;
        private readonly int[] meldCopies;
        private readonly int unseen;
        private readonly int horizon;
        private readonly bool canDeclare;
        private readonly bool underThreat;
        private readonly int liveTiles;

        internal AttackModel(TableReading table, Shanten solver, int[] visible, int[] meldCopies, int unseen, bool selfRiichi)
        {
            this.table = table;
            this.solver = solver;
            this.visible = visible;
            this.meldCopies = meldCopies;
            this.unseen = unseen;
            int turn = Math.Max(table.River.Length / 4, table.River.Count(tile => tile.Seat == Seat.Self));
            horizon = Math.Max(1, Math.Min(7, (19 - turn) * 2 / 3));
            canDeclare = table.Closed && !selfRiichi && turn <= 16;
            underThreat = table.RiichiSeats.Skip(1).Any(riichi => riichi)
                || table.OpponentMeldCounts.Any(count => count >= 2);
            // Chi and pon add a discard and remove a previously called tile from the visible rivers.
            liveTiles = Math.Max(0, 70 - table.River.Count(tile => !tile.Claimed) - (table.CanDiscard ? 1 : 0));
        }

        internal bool CanDeclare { get { return canDeclare; } }

        internal AttackValue Evaluate(int[] counts, int shanten, YakuRoute route, Draw[] draws, DrawForecast forecast,
            bool furiten, int heldDora)
        {
            if (unseen == 0 || shanten < 0) return default(AttackValue);
            if (shanten == 0) return Ready(counts, draws, furiten);
            if (route == null || !forecast.NextDraw.HasValue) return default(AttackValue);

            double settlement = DrawSettlement(shanten, forecast.NextDraw.Value);
            int distance = Math.Max(shanten, route.Shanten);
            int routeHan = table.Closed ? 2 : route.Name == "混一色" || route.Name == "对对和" || route.Name == "三色同刻" ? 2 : 1;
            double payout = new HandScore("", routeHan + heldDora, 30, 0, table.SeatWind == 27, false).Points;
            double progressValue = Math.Max(0, 7 - distance) * 240 + forecast.NextDraw.Value * 620;
            double attainable = distance > 1 ? HonorAvailability(route.RequiredHonor, counts) : 1;
            if (distance >= horizon) return new AttackValue(payout, 0, canDeclare, progressValue * attainable, underThreat, settlement);
            double waiting = distance == 1 && forecast.AverageWinningAfterProgress.HasValue
                ? forecast.AverageWinningAfterProgress.Value : table.Closed ? 5.5 : 4.5;
            double winningPerCycle = Math.Min(.8, waiting / unseen * (table.Closed ? 2.3 : 1.9));
            var chance = new double[distance + 1];
            chance[distance] = 1;
            double win = 0;
            for (int step = 0; step < horizon; step++)
            {
                win += chance[0] * winningPerCycle;
                chance[0] *= 1 - winningPerCycle;
                for (int from = 1; from <= distance; from++)
                {
                    double advance = from == distance ? forecast.NextDraw.Value * (distance > shanten ? .5 : 1) : .24;
                    double improving = chance[from] * advance;
                    chance[from] -= improving;
                    chance[from - 1] += improving;
                }
            }
            return new AttackValue(payout, payout * win * attainable, canDeclare, progressValue * attainable, underThreat, settlement);
        }

        private double DrawSettlement(int shanten, double progress)
        {
            if (liveTiles >= 24 || shanten > 2) return 0;
            double drawChance = (24 - liveTiles) / 36.0 * (underThreat ? .8 : 1);
            int ownDraws = (liveTiles + 1) / 4;
            double tenpai = shanten == 0 ? 1 : 0;
            double still = 1 - tenpai;
            double oneAway = 0;
            for (int turn = 0; shanten > 0 && turn < ownDraws; turn++)
            {
                if (shanten == 1) tenpai += still * progress;
                else
                {
                    tenpai += oneAway * .24;
                    oneAway = oneAway * .76 + still * progress;
                }
                still *= 1 - progress;
            }
            return 1500 * drawChance * tenpai;
        }

        private double HonorAvailability(int kind, int[] counts)
        {
            if (kind < 0 || counts[kind] >= 3) return 1;
            int needed = 3 - counts[kind];
            int copies = Math.Max(0, 4 - visible[kind]);
            if (needed > copies) return 0;
            // Owning a pair also allows a pon. With no copies in hand, getting three is a distinct bottleneck.
            int attempts = Math.Min(unseen, counts[kind] == 2 ? 3 * horizon : horizon + counts[kind]);
            var chance = new double[needed + 1];
            chance[0] = 1;
            for (int i = 0; i < attempts; i++)
            {
                for (int hits = Math.Min(i, needed - 1); hits >= 0; hits--)
                {
                    double next = chance[hits] * (copies - hits) / (unseen - i);
                    chance[hits] -= next;
                    chance[hits + 1] += next;
                }
            }
            return chance[needed];
        }

        private AttackValue Ready(int[] counts, Draw[] draws, bool furiten)
        {
            double hits = 0, payoutWeight = 0;
            bool assumeRiichi = canDeclare && draws.Any(draw => draw.DeclaredWin != null);
            foreach (Draw draw in draws)
            {
                WinningTile win = assumeRiichi ? draw.DeclaredWin ?? draw.Win : draw.Win;
                if (win == null) continue;
                if (win.TsumoScore != null)
                {
                    hits += draw.Unseen;
                    payoutWeight += draw.Unseen * win.TsumoScore.Points;
                }
                if (!furiten && win.RonScore != null)
                {
                    // Three opposing discards supply fewer opportunities than three random draws.
                    double ronWeight = draw.Unseen * 1.1;
                    hits += ronWeight;
                    payoutWeight += ronWeight * win.RonScore.Points;
                }
            }
            double settlement = DrawSettlement(0, 0);
            if (settlement > 0 && draws.Length == 0
                && (table.FixedGroups == null || solver.CompletingKinds(counts, meldCopies) == 0)) settlement = 0;
            if (hits == 0) return new AttackValue(0, 0, false, 0, false, settlement);
            double payout = payoutWeight / hits;
            double winningChance = 1 - Math.Pow(1 - Math.Min(.9, hits / unseen), horizon);
            double progressValue = 7 * 240 + Math.Min(.16, hits / unseen) * 2300;
            return new AttackValue(payout, payout * winningChance, assumeRiichi, progressValue, underThreat, settlement);
        }
    }

    internal static class DiscardStrategy
    {
        internal const DiscardPolicy Automatic = DiscardPolicy.YakuAware;
        internal const DiscardPolicy Default = Automatic;

        internal static bool UsesProgressGuard(DiscardPolicy policy)
        {
            return policy == DiscardPolicy.Selective || UsesEndgame(policy) || UsesCallGuard(policy) || UsesPlacement(policy)
                || UsesOpponentModel(policy);
        }

        internal static bool UsesOpponentModel(DiscardPolicy policy)
        {
            return policy == DiscardPolicy.OpponentAware || policy == DiscardPolicy.OpponentGuard || policy == DiscardPolicy.OpponentTempo
                || UsesUnifiedModel(policy);
        }

        internal static bool UsesPlacement(DiscardPolicy policy)
        {
            return policy == DiscardPolicy.RankAware || policy == DiscardPolicy.RankAttack || UsesUnifiedModel(policy);
        }

        internal static bool UsesUnifiedModel(DiscardPolicy policy)
        {
            return policy == DiscardPolicy.Unified || policy == DiscardPolicy.UnifiedLate || ChecksCallYaku(policy);
        }

        internal static bool ChecksCallYaku(DiscardPolicy policy)
        {
            return policy == DiscardPolicy.YakuAware || policy == DiscardPolicy.YakuDefense || policy == DiscardPolicy.YakuProgress;
        }

        internal static bool UsesEndgame(DiscardPolicy policy)
        {
            return policy == DiscardPolicy.Endgame || policy == DiscardPolicy.MatchAware;
        }

        internal static bool UsesCallGuard(DiscardPolicy policy)
        {
            return policy == DiscardPolicy.CallGuard || policy == DiscardPolicy.MatchAware || policy == DiscardPolicy.OpponentGuard;
        }

        private static double RiskWeight(DiscardPolicy policy, bool underThreat)
        {
            switch (policy)
            {
                case DiscardPolicy.Value: return 0;
                case DiscardPolicy.Aggressive: return .55;
                case DiscardPolicy.Cautious: return 1.55;
                case DiscardPolicy.Tempo: return .65;
                case DiscardPolicy.Adaptive: return underThreat ? 1 : .38;
                case DiscardPolicy.Selective:
                case DiscardPolicy.Endgame:
                case DiscardPolicy.CallGuard:
                case DiscardPolicy.MatchAware:
                case DiscardPolicy.RankAware:
                case DiscardPolicy.RankAttack: return underThreat ? .80 : .45;
                default: return 1;
            }
        }

        internal static double Net(AttackValue attack, DiscardRisk risk, DiscardPolicy policy)
        {
            double progressWeight = policy == DiscardPolicy.Tempo ? 1
                : policy == DiscardPolicy.Adaptive ? (attack.UnderThreat ? .45 : 1.25)
                : UsesProgressGuard(policy) ? .25 : 0;
            return attack.ExpectedPoints + progressWeight * attack.ProgressValue + (UsesEndgame(policy) ? attack.DrawSettlement : 0)
                - RiskWeight(policy, attack.UnderThreat) * risk.ExpectedLoss;
        }

        internal static bool KeepsPracticalProgress(DiscardOption option, DiscardOption efficient, DiscardPolicy policy)
        {
            if (option == efficient) return true;
            // A concrete deal-in threat can justify giving up a step of progress.
            if (efficient.Shanten >= 1 && efficient.Risk.Probability >= .08
                && efficient.Risk.Probability - option.Risk.Probability >= .045) return true;

            if (UsesEndgame(policy) && efficient.Shanten == 0 && efficient.Risk.Probability >= .12
                && efficient.Risk.Probability - option.Risk.Probability >= .07
                && efficient.Risk.ExpectedLoss > efficient.Attack.ExpectedPoints + efficient.Attack.DrawSettlement + 150)
                return true;

            int distance = option.Route == null ? Int32.MaxValue : option.Route.Shanten;
            int efficientDistance = efficient.Route == null ? Int32.MaxValue : efficient.Route.Shanten;
            if (distance > efficientDistance || option.Shanten > efficient.Shanten) return false;
            if (distance < efficientDistance || option.Shanten < efficient.Shanten) return true;

            if (option.Shanten == 0) return option.WinningUnseen >= .72 * efficient.WinningUnseen;
            if (option.Shanten == 1 && option.Forecast.TwoDrawTsumo.HasValue && efficient.Forecast.TwoDrawTsumo.HasValue
                && efficient.Forecast.TwoDrawTsumo.Value > 0)
                return option.Forecast.TwoDrawTsumo.Value >= .90 * efficient.Forecast.TwoDrawTsumo.Value;
            return option.Unseen >= .92 * efficient.Unseen;
        }
    }
}
