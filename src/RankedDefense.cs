using System;
using System.Linq;

namespace MahjongAssistant
{
    internal enum MortalProfile { Original, Light530, ByMatch }

    // Shared by the two clients. The policy sees only the board and the immutable
    // S42 discard prediction. No second inference, simulation or hidden tiles.
    internal sealed class RankedDefense
    {
        private readonly DesktopForecast forecast;
        private readonly MatchPosition match;
        private readonly MortalSuggestion pick;
        private readonly DiscardOption first;
        private readonly OpponentModel behavior;
        private readonly bool split, east, serious, credible, good;
        private readonly int ready, open, left, turns;
        private readonly double scale, extra, gate;
        private readonly double[] direct = { 1, 1, 1 };

        internal static TileHint[] Rank(Advice a, MortalEvaluation evaluation, DesktopForecast forecast,
            MortalProfile profile, out string status)
        {
            status = "";
            var pick = evaluation == null ? null : evaluation.Suggestion;
            if (profile == MortalProfile.Original || pick == null || pick.Discard == null || pick.Call != null
                || a.SelfRiichi || !a.Table.CanDiscard || !a.CanDiscard(pick.Discard.Face)
                || (a.Call != null && (a.Call.Win || a.Call.Pending)))
                return DiscardHints.Rank(a,evaluation,PlayStyle.Auto);
            var t = a.Table.Match;
            if (t == null || t.Length == MatchLength.Unknown || a.Table.Remaining < 0 ||
                forecast == null || !forecast.Active || forecast.Players.Any(v => v.Input.Ready && !v.Reliable) ||
                !HasScore(pick,pick.Discard))
            {
                status = "沿用原选";
                return DiscardHints.Rank(a,evaluation,PlayStyle.Auto);
            }
            bool split = profile == MortalProfile.ByMatch;
            string number = !split ? "530" : t.Length == MatchLength.East ? "621" : "624";
            status = number + " 原选";
            if (split && (pick.Riichi || pick.Discard.Shanten <= 0))
                return DiscardHints.Rank(a,evaluation,PlayStyle.Auto);

            var policy = new RankedDefense(a,pick,forecast,split);
            var hints = policy.Compare(a);
            if (hints == null) return DiscardHints.Rank(a,evaluation,PlayStyle.Auto);
            status = number + (pick.Riichi ? " 不立直" : " 改切");
            return hints;
        }

        private static bool HasScore(MortalSuggestion pick, DiscardOption o)
        {
            var scores = pick.DiscardScores;
            return scores != null && o.Face >= 0 && o.Face < scores.Length &&
                !Single.IsNaN(scores[o.Face]) && !Single.IsInfinity(scores[o.Face]);
        }

        private RankedDefense(Advice advice, MortalSuggestion model, DesktopForecast f, bool byMatch)
        {
            forecast = f;
            pick = model;
            first = pick.Discard;
            behavior = advice.OpponentsFor(advice.Policy);
            match = advice.Table.Match;
            left = advice.Table.Remaining;
            turns = match.LastScheduledHand - match.ScheduledHand;
            east = match.Length == MatchLength.East;
            split = byMatch;
            bool useOpen = split && east;
            ready = f.Players.Count(v => v.Input.Ready);
            open = f.Players.Count(v => (useOpen ? v.Input.Open : v.Input.Groups) > 0);
            serious = open >= 2 || f.Players.Any(v => (useOpen ? v.Input.Open : v.Input.Groups) >= 2);
            credible = f.Players.Any(v => v.Reliable && v.Input.Open > 0 && v.Tenpai >= .43 &&
                (v.Input.ValueGroups > 0 || v.Input.ExposedBonus > 0 || v.Points >= 5200));
            gate = ready > 0 ? 104 : serious ? 124 : 155;
            good = first.Shanten == 1 && (first.Unseen >= 12 || first.Attack.Payout >= 5200);
            double mult = ready > 1 ? 1.32 : ready == 1 ? 1.08 : serious ? 1.05 : .89;
            if (left <= 18) mult *= 1.14;
            if (match.Place == 1 && (useOpen || !split || turns > 0)) mult *= turns <= 0 ? 1.38 : 1.09;
            if (match.Place == 4 && (useOpen || !split || turns > 0)) mult *= turns <= 0 ? .45 : .85;
            if (first.Attack.Payout >= 7700 && first.Shanten <= 1) mult *= .78;
            if (first.Shanten == 0 && first.WinningUnseen >= 4) mult *= .80;
            if (split && turns <= 1 && match.Place != 4)
            {
                for (int j = 0; j < 3; j++)
                {
                    var points = match.Scores.Select(x => (double)x).ToArray();
                    double cost = Math.Min(12000,Math.Max(2600,f.Players[j].Points)) + 300 * match.Honba;
                    points[0] -= cost;
                    points[j + 1] += cost + 1000 * match.Deposits;
                    int after = match.PlaceOfSelf(points);
                    double penalty = after == 4 ? .52 : after > match.Place ? (match.Place == 1 ? .26 : .17)
                        : match.Place == 2 ? -.15 : 0;
                    direct[j] += penalty * (east ? 1.12 : .86) * (turns <= 0 ? 1 : .46);
                }
            }
            if (useOpen)
            {
                int me = match.Scores[0], floor = match.Scores.Skip(1).Min(), top = match.Scores.Skip(1).Max();
                double power = turns <= 0 ? 1 : turns == 1 ? .53 : 0;
                if (match.Place == 3 && me - floor <= 8000 && !good) mult *= 1 + .43 * power;
                if (match.Place == 4 && floor - me <= Math.Max(8000,first.Attack.Payout + 1000)) mult *= 1 - .45 * power;
                if (match.Place == 2 && top - me <= 8000 && me - floor >= 9000) mult *= 1 - .36 * power;
                if (match.Place == 1 && me - top >= 10000 && !good) mult *= 1 + .21 * power;
                if (good) mult *= .66;
                if (ready == 0 && open > 0 && !serious && !credible && left >= 23) mult *= .74;
                scale = (ready > 0 ? 10200 : open > 0 ? 17400 : 6200) * mult;
                if (ready > 0 || credible || serious) extra = Math.Max(0,(ready > 0 ? 36200 : 42500) * mult - scale);
            }
            else scale = 9000 * mult;
        }

        // Cost proxy in policy units, not the probability displayed in the UI.
        private double Danger(DiscardOption o)
        {
            int k = Tiles.Kind(o.Face);
            double clear = 1, loss = 0;
            for (int j = 0; j < 3; j++)
            {
                var opp = forecast.Players[j];
                var v = opp.Input;
                if (v.Discards[k] != 0) continue;
                double rule = o.ByOpponent[j].Risk.Probability;
                double risk;
                if (split && east)
                {
                    if (v.Visible[k] >= 4 && v.Groups > 0 && (k >= 27 || v.Groups == 4)) continue;
                    risk = opp.Reliable ? .69 * opp.Ron[k] + .31 * rule : rule;
                    if (opp.Reliable && !v.Ready && v.Open > 0)
                    {
                        bool costly = v.ExposedBonus > 0 || v.ValueGroups > 0 || opp.Points >= 5200;
                        if (opp.Tenpai >= .43 && costly) risk *= 1.22;
                        else if (v.Open == 1 && opp.Tenpai < .23 && !costly) risk *= .78;
                    }
                }
                else
                {
                    double observed = forecast.Against(o,j).Probability;
                    risk = opp.Reliable ? .62 * opp.Ron[k] + .38 * observed : observed;
                }
                if (v.Ready && opp.Reliable)
                {
                    risk = .73 * opp.Ron[k] + .27 * rule;
                    // Screenshots lack the simulator's exact event sequence. Retain
                    // residual risk for inferred passes and never share it across seats.
                    if (behavior != null && behavior.PassedRiichi(j,o.Face)) risk *= .19;
                }
                if (!(split && east))
                {
                    if (k >= 27 && v.Visible[k] >= 4 && v.Own[k] <= 2 && v.Groups < 4) risk *= .18;
                    if (v.Groups >= 2 && !v.Ready) risk *= 1.12;
                }
                double q = Math.Max(0,Math.Min(.6,risk * direct[j]));
                clear *= 1 - q;
                loss += q * (split && east ? (!opp.Reliable ? 1 : Math.Min(1.8,Math.Max(.58,opp.Points / 6000)))
                    : Math.Min(1.6,Math.Max(.7,opp.Points / 6000)));
            }
            return split && east ? .72 * (1 - clear) + .28 * loss : .82 * (1 - clear) + .18 * loss;
        }

        private TileHint[] Compare(Advice a)
        {
            int early = split && east ? (credible ? 50 : open > 0 ? 43 : 34) : 39;
            if (ready == 0 && !serious && left > early) return null;
            double risk = Danger(first);
            bool dama = !split && pick.Riichi && scale >= 16500 && first.WinningUnseen > 0 && !first.Furiten &&
                (ready > 0 || (left <= 25 && first.WinningUnseen <= 3) || (turns <= 0 && match.Place == 1)) &&
                match.Place != 4 && (first.Attack.Payout >= 3900 || first.WinningUnseen <= 3) &&
                first.Draws.Any(d => d.Unseen > 0 && d.Win != null && d.Win.RonScore != null && d.Win.HasYaku);
            if (!split && risk * scale <= gate && !dama) return null;
            var legal = a.Options.Where(o => a.CanDiscard(o.Face) && HasScore(pick,o)).ToArray();
            int original = Array.IndexOf(legal,first);
            if (original < 0) return null;
            var weights = new double[legal.Length];
            int winner = original;
            for (int i = 0; i < legal.Length; i++)
            {
                if (i == original) continue;
                double gain = Gain(legal[i],risk);
                // 410 maps a one-unit difference in the S42 score to policy cost.
                weights[i] = gain / 410;
                if (weights[i] > weights[winner]) winner = i;
            }
            if (winner == original && !dama) return null;
            // A defensive substitution also declines a proposed riichi. Keep all
            // indices downstream of the same decision, without mutating S42.
            return DiscardHints.Indices(a.Table,legal,weights,winner,false);
        }

        private double Gain(DiscardOption o, double risk)
        {
            double price = Danger(o), diff = risk - price;
            int ds = Math.Max(0,o.Shanten - first.Shanten);
            int lost = ds == 0 ? Math.Max(0,first.Unseen - o.Unseen) : 0;
            double q = Math.Max(0,Math.Min(1.25,pick.DiscardScores[first.Face] - pick.DiscardScores[o.Face]));
            double atk = Math.Min(2700,Math.Max(0,first.Attack.ExpectedPoints - o.Attack.ExpectedPoints));
            double cost = gate + q * 410 + ds * (first.Shanten == 0 ? 620 : first.Shanten == 1 ? 295 : 164)
                + Math.Min(500,19 * lost) + 175 * Math.Max(0,o.LostDora - first.LostDora)
                + (o.Furiten && !first.Furiten && o.Shanten == 0 ? 430 : 0) + .45 * atk;
            if (first.Shanten == 0 && ds == 0) cost += 85 * Math.Max(0,first.WinningUnseen - o.WinningUnseen);
            if (pick.Riichi && ds > 0) cost += 190;
            if (ready > 0 && first.Shanten >= 2 && price < .008) cost *= .78;
            double factor = scale;
            if (split && east)
            {
                bool emergency = ready > 1 && diff >= .12;
                if (good && !emergency && (ds != 0 || 4 * lost > first.Unseen)) return -cost;
                if (first.Shanten == 1 && !emergency && ds == 0 && diff < .091 &&
                    first.Forecast.TwoDrawTsumo.HasValue && o.Forecast.TwoDrawTsumo.HasValue &&
                    o.Forecast.TwoDrawTsumo.Value < .75 * first.Forecast.TwoDrawTsumo.Value) return -cost;
                if (ds == 0 && lost <= 1 && o.LostDora <= first.LostDora && atk < 90 && q < .22) cost *= .68;
                if (first.Shanten == 1 && ds > 0) cost += Math.Max(0,first.Attack.DrawSettlement - o.Attack.DrawSettlement) + 120;
                if (q > .32) cost += 200;
                if (extra > 0) factor += extra * EastBlend(o,diff,q,lost,ds);
            }
            if (split) factor = AdjustScale(o,risk,price,diff,q,lost,ds,factor);
            if (diff <= 0 || diff * factor <= gate) return -cost;
            return diff * factor - cost;
        }

        private double EastBlend(DiscardOption o, double diff, double q, int lost, int ds)
        {
            bool equity = first.Shanten != 1 || first.Forecast.TwoDrawTsumo.GetValueOrDefault() <= 0 ||
                o.Forecast.TwoDrawTsumo.GetValueOrDefault() >= first.Forecast.TwoDrawTsumo.Value * .90;
            if (ds == 0 && lost <= 2 && q <= .22 && o.LostDora <= first.LostDora && equity &&
                o.Attack.ExpectedPoints >= first.Attack.ExpectedPoints - 125) return 1;
            bool severe = ready >= 2 || (ready == 1 && credible) || (credible && serious && left <= 19);
            double amount = 0;
            if (first.Shanten >= 2)
            {
                if (ready > 0 || credible || left <= 20 || severe && diff >= .05) amount = 1;
                if (first.Attack.Payout >= 7700 && left >= 18) amount *= .63;
            }
            else if (!good && ds == 0 && !o.Furiten && q <= .3 && lost <= 4 && diff >= .036)
                amount = equity ? .68 : .3;
            else if (severe && diff >= .12 && !good) amount = .50;
            if (turns <= 1)
            {
                if (match.Place == 4) amount *= turns == 0 ? .08 : .55;
                if (match.Place == 2 && !severe) amount *= .75;
                if (match.Place == 3 && !good) amount = Math.Min(1,amount * 1.24);
            }
            return amount;
        }

        private double AdjustScale(DiscardOption o, double risk, double price, double diff, double q,
            int lost, int ds, double factor)
        {
            bool strong = first.Shanten == 1 && (first.Attack.Payout >= 5200 || first.Unseen >= 14 ||
                first.Unseen >= 9 && first.Forecast.AverageWinningAfterProgress.GetValueOrDefault() >= 5);
            bool alert = ready >= 2 || (ready > 0 && credible);
            bool emergency = alert && diff >= .12 && price < .016;
            if (strong && !emergency)
            {
                if (ds > 0 || o.Furiten || 4 * lost > first.Unseen || o.LostDora > first.LostDora) return 0;
                double value = first.Forecast.TwoDrawTsumo.GetValueOrDefault();
                if (value > 0 && o.Forecast.TwoDrawTsumo.GetValueOrDefault() < value * .75) return 0;
            }
            bool cheap = ds == 0 && lost <= 2 && q <= .24 && first.LostDora >= o.LostDora &&
                o.Attack.ExpectedPoints >= first.Attack.ExpectedPoints - 150 && !o.Furiten;
            double openScale = east ? 3.1 : 4.4;
            double mult = ready > 0 ? (east ? 3.3 : 4.3) : credible ? openScale :
                serious ? openScale * .83 : open > 0 && left <= 28 ? openScale * .65 : 1;
            if (ready > 0)
            {
                mult *= ready >= 2 ? 1.20 : risk >= .08 ? 1.14 : risk < .024 ? .76 : 1;
                if (left <= 22 && !strong) mult *= 1.12;
            }
            double target = scale * Math.Max(1,mult);
            if (first.Shanten == 1)
            {
                if (ds > 0 && !emergency && (left > 28 || price > .018 || diff < .045 || first.Attack.Payout >= 3900))
                    return factor * .82;
                if (strong) target = cheap ? Math.Min(target,scale * 2.25) : scale * .74;
                else if (cheap) target *= 1.07;
                else target *= (east ? .72 : .88) * (ds > 0 ? .78 : 1);
            }
            else if (first.Attack.Payout >= 7700 && left > 18 && !cheap) target *= .64;
            if (east && q > .40 && !cheap && !alert) target *= .59;
            double result = strong && !emergency && !cheap ? Math.Min(factor * .82,target) : Math.Max(factor,target);
            if (turns <= 1)
            {
                double end = turns <= 0 ? 1 : .44;
                int gap = match.Scores[0] - match.Scores.Skip(1).Min();
                if (match.Place == 4)
                {
                    bool live = -gap <= Math.Max(8000,first.Attack.Payout + 1000) || first.Shanten <= 1;
                    result = Math.Min(result,factor * (1 - end * (live ? .72 : .48)));
                }
                else if (match.Place == 3 && gap <= 8500 && !strong && (ready > 0 || credible || serious || open > 0 && left <= 28))
                    result *= 1 + .27 * end * (east ? 1.12 : .86);
                else if (match.Place == 2 && match.Scores.Skip(1).Max() - match.Scores[0] <= 6500 && gap >= 9000 && !alert)
                    result *= Math.Max(.47,1 - .27 * end * (east ? 1.12 : .86));
            }
            return result;
        }
    }
}
