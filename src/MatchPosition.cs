using System;
using System.Linq;

namespace MahjongAssistant
{
    internal enum MatchLength { Unknown, East, South }

    internal sealed class MatchPosition
    {
        internal readonly int ScheduledHand;
        internal readonly int Honba;
        internal readonly bool HonbaKnown;
        internal readonly int DealerSeatIndex;
        internal readonly int InitialDealerSeatIndex;
        internal readonly int[] Scores;
        internal readonly int Deposits;
        internal readonly MatchLength Length;
        internal readonly int Place;
        internal readonly string CacheKey;

        internal MatchPosition(int scheduledHand, int honba, int dealerSeatIndex, int initialDealerSeatIndex,
            int[] relativeScores, int deposits = 0, MatchLength length = MatchLength.South, bool honbaKnown = true)
        {
            ScheduledHand = scheduledHand;
            Honba = honba;
            HonbaKnown = honbaKnown;
            DealerSeatIndex = dealerSeatIndex;
            InitialDealerSeatIndex = initialDealerSeatIndex;
            Scores = (int[])relativeScores.Clone();
            Deposits = deposits;
            Length = length;
            Place = PlaceOfSelf(Scores.Select(score => (double)score).ToArray());
            CacheKey = scheduledHand + ":" + honba + ":" + dealerSeatIndex + ":" + initialDealerSeatIndex + ":" + deposits + ":" + length
                + ":" + String.Join(",", Scores);
        }

        internal int LastScheduledHand { get { return Length == MatchLength.East ? 3 : 7; } }
        internal int StrategicPhase
        {
            get
            {
                if (Length == MatchLength.South) return ScheduledHand;
                // Align East 4 with South 4, then count any extension by the same scale.
                return ScheduledHand < LastScheduledHand
                    ? (int)Math.Round(ScheduledHand * 7.0 / LastScheduledHand) : ScheduledHand + 4;
            }
        }

        internal int PlaceOfSelf(double[] scores)
        {
            int rank = 1;
            for (int seat = 1; seat < 4; seat++)
                if (scores[seat] > scores[0] || (scores[seat] == scores[0] && TieOrder(seat) < TieOrder(0))) rank++;
            return rank;
        }

        internal int TieOrder(int seat) { return (InitialDealerSeatIndex - seat + 4) % 4; }
    }

    internal sealed class PlacementModel
    {
        private readonly MatchPosition match;
        private readonly double scale;
        private readonly double baseline;
        private readonly double weight;

        internal PlacementModel(MatchPosition match)
        {
            this.match = match;
            scale = 2800 + 2400 * Math.Sqrt(Math.Max(0, match.LastScheduledHand - match.ScheduledHand));
            baseline = ExpectedPlace(match.Scores.Select(score => (double)score).ToArray());
            weight = Math.Max(.12, Math.Min(.78, .12 + .095 * match.StrategicPhase));
        }

        internal int Place { get { return match.Place; } }

        internal double Score(AttackValue attack, DiscardRisk risk, Danger[] opponents, Draw[] draws, bool furiten,
            DiscardPolicy policy)
        {
            double baseScore = DiscardStrategy.Net(attack, risk, DiscardPolicy.Selective);
            double win = attack.Payout > 0 ? attack.ExpectedPoints / attack.Payout : 0;
            double winUtility = win > 0 ? WinningUtility(attack, draws, furiten) : 0;
            double riskAdjustment = 0;
            if (opponents != null)
            {
                for (int i = 0; i < opponents.Length; i++)
                    riskAdjustment += CostAdjustment(i + 1, opponents[i].Risk);
            }

            double adjustment = win * (BoundUtility(winUtility, attack.Payout) - attack.Payout)
                - (attack.UnderThreat ? .80 : .45) * riskAdjustment;
            double speed = 0;
            if (policy == DiscardPolicy.RankAttack)
            {
                // Paying a little for a quick win is most useful when it improves an attainable placement.
                double attainable = attack.Payout > 0 ? Math.Min(1, winUtility / attack.Payout) : 0;
                double urgency = match.Place == 1 && match.StrategicPhase >= 5 ? .25
                    : match.Place >= 3 && match.StrategicPhase >= 4 ? .6 + .4 * Math.Max(0, attainable) : .65;
                speed = win * 950 * urgency * (attack.UnderThreat ? .55 : 1);
            }
            return baseScore + weight * adjustment + speed;
        }

        internal double OpponentAdjustment(AttackValue attack, DiscardOption discard, Draw[] draws, bool furiten, int shanten,
            OpponentModel opponents, DiscardPolicy policy)
        {
            double win = attack.Payout > 0 ? opponents.ExpectedPoints(attack, draws, furiten, shanten) / attack.Payout : 0;
            double gain = win > 0 ? win * (BoundUtility(WinningUtility(attack, draws, furiten, opponents), attack.Payout) - attack.Payout) : 0;
            double risk = 0;
            if (discard != null)
                for (int opponent = 0; opponent < 3; opponent++)
                    risk += CostAdjustment(opponent + 1, opponents.RiskAgainst(discard, opponent));

            // Favor the opponent-aware scoring until the remaining hands make rank transfers more decisive.
            double strength = policy == DiscardPolicy.Unified ? .52 : (match.StrategicPhase < 4 ? .20 : .72);
            return strength * weight * (gain - opponents.RiskWeight(attack, shanten, DiscardPolicy.OpponentTempo) * risk);
        }

        private double CostAdjustment(int winner, DiscardRisk risk)
        {
            if (risk.Probability <= 0) return 0;
            double loss = risk.ExpectedLoss / risk.Probability;
            double placementCost = Math.Max(0, -TransferUtility(winner, 0, loss, false));
            return risk.Probability * (BoundUtility(placementCost, loss) - loss);
        }

        internal bool RespectsOpponentRiskBudget(double optionRisk, double currentRisk)
        {
            double budget = match.Place == 1 && match.StrategicPhase >= 5 ? .002 : .006;
            return optionRisk - currentRisk <= budget;
        }

        internal bool ProtectsLateLead(DiscardOption option, DiscardOption current, double optionRisk, double currentRisk)
        {
            return match.Place == 1 && match.StrategicPhase >= 5 && current.Shanten >= 2 && option.Shanten <= current.Shanten + 1
                && currentRisk - optionRisk >= .04;
        }

        internal bool RespectsRiskBudget(DiscardOption option, DiscardOption current, DiscardPolicy policy)
        {
            if (option == current) return true;
            double budget = match.Place == 1 && match.StrategicPhase >= 5 ? .006 : .018;
            if (policy == DiscardPolicy.RankAttack) budget += .004;
            return option.Risk.Probability - current.Risk.Probability <= budget;
        }

        internal bool WorthTradingProgress(DiscardOption option, DiscardOption current)
        {
            return match.Place == 1 && match.StrategicPhase >= 5 && option.Shanten <= current.Shanten + 1
                && current.Risk.Probability - option.Risk.Probability >= .04;
        }

        private double WinningUtility(AttackValue attack, Draw[] draws, bool furiten, OpponentModel opponents = null)
        {
            double hits = 0;
            double total = 0;
            foreach (Draw draw in draws)
            {
                WinningTile score = attack.IncludesRiichi ? draw.DeclaredWin ?? draw.Win : draw.Win;
                if (score == null) continue;
                if (score.TsumoScore != null)
                {
                    hits += draw.Unseen;
                    total += draw.Unseen * TsumoUtility(score.TsumoScore.Points);
                }
                if (!furiten && score.RonScore != null)
                {
                    double weightPerOpponent = draw.Unseen * 1.1 / 3;
                    if (opponents == null) hits += 3 * weightPerOpponent;
                    for (int payer = 1; payer < 4; payer++)
                    {
                        double weightForPayer = weightPerOpponent;
                        if (opponents != null)
                        {
                            weightForPayer *= opponents.RonWeight(payer - 1, draw.Kind);
                            hits += weightForPayer;
                        }
                        total += weightForPayer * TransferUtility(0, payer, score.RonScore.Points, true);
                    }
                }
            }
            if (hits > 0) return Math.Max(0, total / hits);

            double utility = .45 * TsumoUtility(attack.Payout);
            for (int payer = 1; payer < 4; payer++) utility += .55 / 3 * TransferUtility(0, payer, attack.Payout, true);
            return Math.Max(0, utility);
        }

        private double TsumoUtility(double points)
        {
            var scores = match.Scores.Select(score => (double)score).ToArray();
            for (int seat = 1; seat < 4; seat++)
                scores[seat] -= points * (match.DealerSeatIndex == 0 ? 1.0 / 3 : match.DealerSeatIndex == seat ? .5 : .25) + match.Honba * 100;
            scores[0] += points + match.Honba * 300 + match.Deposits * 1000;
            return OutcomeUtility(scores, 0);
        }

        private double TransferUtility(int winner, int payer, double points, bool addHonba)
        {
            var scores = match.Scores.Select(score => (double)score).ToArray();
            double payment = points + (addHonba ? match.Honba * 300 : 0);
            scores[payer] -= payment;
            scores[winner] += payment + match.Deposits * 1000;
            return OutcomeUtility(scores, winner);
        }

        private double OutcomeUtility(double[] scores, int winner)
        {
            int first = 0;
            for (int seat = 1; seat < 4; seat++)
                if (scores[seat] > scores[first] || (scores[seat] == scores[first] && match.TieOrder(seat) < match.TieOrder(first))) first = seat;
            bool targetMet = scores[first] >= 30000;
            int lastHand = match.LastScheduledHand;
            bool final = scores.Any(score => score < 0) || (match.ScheduledHand > lastHand && targetMet)
                || (match.ScheduledHand == lastHand && targetMet && (winner != match.DealerSeatIndex || first == winner))
                || (match.ScheduledHand == lastHand + 4 && winner != match.DealerSeatIndex);
            double place = final ? .65 * match.PlaceOfSelf(scores) + .35 * ExpectedPlace(scores) : ExpectedPlace(scores);
            return (baseline - place) * scale;
        }

        private double ExpectedPlace(double[] scores)
        {
            double rank = 1;
            for (int seat = 1; seat < 4; seat++) rank += 1 / (1 + Math.Exp((scores[0] - scores[seat]) / scale));
            return rank;
        }

        private static double BoundUtility(double utility, double points)
        {
            return Math.Max(.25 * points, Math.Min(2.3 * points, utility));
        }
    }
}
