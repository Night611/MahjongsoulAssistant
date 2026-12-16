using System;
using System.Collections.Generic;
using System.Linq;

namespace MahjongAssistant
{
    [Flags]
    internal enum CallActions { None = 0, Chi = 1, Pon = 2, Kan = 4, Other = 8 }

    internal sealed class CallOffer
    {
        internal readonly CallActions Actions;
        internal readonly RiverTile Target;
        internal readonly int OtherButtons;

        internal CallOffer(CallActions actions, RiverTile target, int otherButtons = 0)
        {
            Actions = actions;
            Target = target;
            OtherButtons = otherButtons;
        }

        internal bool Has(CallActions action) { return (Actions & action) != 0; }

        internal static bool Same(CallOffer first, CallOffer second)
        {
            if (first == null || second == null) return first == second;
            if (first.Actions != second.Actions || first.OtherButtons != second.OtherButtons) return false;
            if (first.Target == null || second.Target == null) return first.Target == second.Target;
            if (first.Target.Seat != second.Target.Seat || first.Target.Face != second.Target.Face) return false;
            return first.Target.BoundsInRiver.IsEmpty || second.Target.BoundsInRiver.IsEmpty
                || (Math.Abs(first.Target.BoundsInRiver.X - second.Target.BoundsInRiver.X) <= 12
                    && Math.Abs(first.Target.BoundsInRiver.Y - second.Target.BoundsInRiver.Y) <= 12);
        }
    }

    internal sealed class CallChoice
    {
        internal readonly string Name;
        internal readonly CallActions Action;
        internal readonly int[] Used;
        internal readonly int Shanten;
        internal readonly DiscardOption Discard;
        internal readonly Draw[] Draws;
        internal readonly YakuRoute Route;
        internal readonly DrawForecast Forecast;
        internal readonly bool Furiten;
        internal readonly AttackValue Attack;

        internal CallChoice(string name, CallActions action, int[] used, int shanten, DiscardOption discard,
            Draw[] draws, YakuRoute route, DrawForecast forecast, bool furiten, AttackValue attack)
        {
            Name = name;
            Action = action;
            Used = used;
            Shanten = shanten;
            Discard = discard;
            Draws = draws;
            Route = route;
            Forecast = forecast;
            Furiten = furiten;
            Attack = attack;
        }

        internal double Net(Advice current)
        {
            return current.AttackScore(Attack, Discard, Draws, Furiten, Shanten, current.Policy);
        }
        internal int Unseen { get { return Draws.Sum(draw => draw.Unseen); } }
        internal int WinningUnseen { get { return Draws.Where(draw => draw.Win != null && draw.Win.HasYaku).Sum(draw => draw.Unseen); } }
    }

    internal sealed class CallAdvice
    {
        internal readonly CallChoice Pass;
        internal readonly CallChoice[] Choices;
        internal readonly CallChoice Recommendation;
        internal readonly CallActions Actions;
        internal readonly string PassReason;

        internal CallAdvice(CallChoice pass, CallChoice[] choices, CallChoice recommendation, CallActions actions,
            string passReason = null)
        {
            Pass = pass;
            Choices = choices;
            Recommendation = recommendation;
            Actions = actions;
            PassReason = passReason;
        }
    }

    internal static class CallAdvisor
    {
        internal static CallAdvice Evaluate(Advice current)
        {
            TableReading table = current.Table;
            DiscardOption discard = current.Recommendation;
            Draw[] passDraws = discard == null ? current.WaitingDraws : discard.Draws;
            var pass = new CallChoice(table.CanDiscard ? "不杠" : "跳过", CallActions.None, new int[0],
                discard == null ? current.Shanten : discard.Shanten, discard, passDraws, discard == null ? current.Route : discard.Route,
                discard == null ? current.WaitingForecast : discard.Forecast, discard == null ? current.WaitingFuriten : discard.Furiten,
                discard == null ? current.WaitingAttack : discard.Attack);
            CallActions actions = ResolveKan(current);
            CallChoice[] choices = (table.CanDiscard ? OwnKanChoices(current, actions) : Responses(current, actions))
                .OrderByDescending(choice => current.Policy == DiscardPolicy.Efficiency ? 0 : choice.Net(current))
                .ThenBy(choice => choice.Route == null ? Int32.MaxValue : choice.Route.Shanten)
                .ThenByDescending(choice => choice.WinningUnseen).ThenBy(choice => choice.Shanten)
                .ThenByDescending(choice => choice.Forecast.TwoDrawTsumo).ThenByDescending(choice => choice.Unseen)
                .ThenBy(choice => choice.Discard == null ? 0 : choice.Discard.Danger.Score).ToArray();

            // If another action is present, keep the comparison visible without overriding that choice.
            CallChoice recommendation = null;
            if (choices.Length > 0 && (actions & CallActions.Other) == 0
                && (current.Completed == null || (current.Completed.Tsumo == null && !current.Completed.Uncertain)))
                recommendation = choices.FirstOrDefault(choice => Improves(current, choice, pass)) ?? pass;
            string passReason = recommendation == pass && DiscardStrategy.ChecksCallYaku(current.Policy)
                ? ExplainPass(current, choices, pass) : null;
            return new CallAdvice(pass, choices, recommendation, actions, passReason);
        }

        private static CallActions ResolveKan(Advice current)
        {
            TableReading table = current.Table;
            CallOffer offer = table.Offer;
            CallActions actions = offer.Actions;
            int otherButtons = offer.OtherButtons;
            if (table.CanDiscard || (offer.Target != null && offer.Target.Seat != Seat.Left))
            {
                // A similar-looking button cannot be chi from a non-left seat, or a call from one's own draw.
                if (offer.Has(CallActions.Chi)) { actions = (actions & ~CallActions.Chi) | CallActions.Other; otherButtons++; }
                if (table.CanDiscard && offer.Has(CallActions.Pon))
                { actions = (actions & ~CallActions.Pon) | CallActions.Other; otherButtons++; }
            }
            if (otherButtons == 0 || offer.Has(CallActions.Kan)) return actions;

            int otherPossible = 0;
            bool canKan = HasKanShape(table.Hand, table.MeldCount, table.CanDiscard, table.OpenTriplets, offer.Target);
            if (table.CanDiscard)
            {
                if (current.Shanten < 0) otherPossible++;
                if (current.Shanten == 0 && table.Closed && !current.SelfRiichi) otherPossible++;
                if (table.MeldCount == 0 && table.Hand.Select(Tiles.Kind).Distinct()
                    .Count(kind => kind >= 27 || kind % 9 == 0 || kind % 9 == 8) >= 9) otherPossible++;
            }
            else
            {
                if (offer.Target == null || current.SelfRiichi || table.MeldCount >= 4) return actions;
                int called = Tiles.Kind(offer.Target.Face);
                if (current.Shanten == 0)
                {
                    var counts = new int[Tiles.Kinds];
                    foreach (int face in table.Hand) counts[Tiles.Kind(face)]++;
                    counts[called]++;
                    if (new Shanten(table.MeldCount).Calculate(counts) < 0) otherPossible++;
                }
            }
            // Identify a kan when there is a matching set and the extra button cannot all be explained by other legal actions.
            if (!canKan || otherButtons <= otherPossible) return actions;
            CallActions resolved = actions | CallActions.Kan;
            return otherButtons == 1 ? resolved & ~CallActions.Other : resolved;
        }

        internal static bool HasKanShape(IEnumerable<int> hand, int meldCount, bool canDiscard, int[] openTriplets, RiverTile target)
        {
            if (canDiscard)
                return (meldCount < 4 && hand.GroupBy(Tiles.Kind).Any(group => group.Count() == 4))
                    || hand.Select(Tiles.Kind).Any(kind => openTriplets.Contains(kind));
            return meldCount < 4 && target != null && target.Seat != Seat.Self
                && hand.Count(face => Tiles.Kind(face) == Tiles.Kind(target.Face)) == 3;
        }

        private static IEnumerable<CallChoice> Responses(Advice current, CallActions actions)
        {
            TableReading table = current.Table;
            CallOffer offer = table.Offer;
            RiverTile target = offer.Target;
            if (target == null || target.Seat == Seat.Self || table.MeldCount >= 4 || current.SelfRiichi) yield break;

            int kind = Tiles.Kind(target.Face);
            int[] copies = table.Hand.Where(face => Tiles.Kind(face) == kind).ToArray();
            if ((actions & CallActions.Pon) != 0)
            {
                foreach (int first in copies.Distinct())
                    foreach (int second in copies.Distinct())
                    {
                        if (second < first || (second == first && copies.Count(face => face == first) < 2)) continue;
                        CallChoice choice = Simulate(current, CallActions.Pon, "碰" + Tiles.Name(target.Face), new[] { first, second }, target);
                        if (choice != null) yield return choice;
                    }
            }
            if ((actions & CallActions.Kan) != 0 && copies.Length == 3)
                yield return Simulate(current, CallActions.Kan, "明杠" + Tiles.Name(target.Face), copies, target);

            if ((actions & CallActions.Chi) == 0 || target.Seat != Seat.Left || kind >= 27) yield break;
            int suit = kind / 9 * 9;
            for (int start = Math.Max(suit, kind - 2); start <= Math.Min(suit + 6, kind); start++)
            {
                int[] usedKinds = Enumerable.Range(start, 3).Where(tile => tile != kind).ToArray();
                foreach (int first in table.Hand.Where(face => Tiles.Kind(face) == usedKinds[0]).Distinct())
                    foreach (int second in table.Hand.Where(face => Tiles.Kind(face) == usedKinds[1]).Distinct())
                    {
                        CallChoice choice = Simulate(current, CallActions.Chi, "吃" + Tiles.Name(target.Face), new[] { first, second }, target);
                        if (choice != null) yield return choice;
                    }
            }
        }

        private static IEnumerable<CallChoice> OwnKanChoices(Advice current, CallActions actions)
        {
            TableReading table = current.Table;
            if ((actions & CallActions.Kan) == 0) yield break;
            foreach (var group in table.Hand.GroupBy(Tiles.Kind))
            {
                if (group.Count() == 4 && table.MeldCount < 4 && (!current.SelfRiichi || RiichiKanKeepsWaits(table, group.Key)))
                    yield return Simulate(current, CallActions.Kan, "暗杠" + Tiles.Name(group.Key), group.ToArray(), null);
                if (!current.SelfRiichi && table.OpenTriplets.Contains(group.Key))
                    yield return Simulate(current, CallActions.Kan, "加杠" + Tiles.Name(group.Key), new[] { group.First() }, null, true);
            }
        }

        internal static bool RiichiKanKeepsWaits(TableReading table, int kind)
        {
            if (table.MeldCount >= 4 || !table.CanDiscard || table.DrawIndex < 0 || Tiles.Kind(table.Hand[table.DrawIndex]) != kind)
                return false;
            var counts = new int[Tiles.Kinds];
            var fixedCounts = new int[Tiles.Kinds];
            foreach (int face in table.Hand) counts[Tiles.Kind(face)]++;
            if (counts[kind] != 4) return false;
            foreach (int face in table.MeldTiles) fixedCounts[Tiles.Kind(face)]++;
            counts[kind]--;
            ulong before = new Shanten(table.MeldCount).CompletingKinds(counts, fixedCounts);
            counts[kind] -= 3;
            fixedCounts[kind] += 4;
            return before != 0 && before == new Shanten(table.MeldCount + 1).CompletingKinds(counts, fixedCounts);
        }

        private static CallChoice Simulate(Advice current, CallActions action, string name, int[] used, RiverTile target,
            bool addedKan = false)
        {
            TableReading table = current.Table;
            var hand = table.Hand.ToList();
            foreach (int face in used) hand.Remove(face);
            var meldTiles = table.MeldTiles.Concat(used);
            RiverTile[] river = table.River;
            bool kan = action == CallActions.Kan;
            if (target != null)
            {
                meldTiles = meldTiles.Concat(new[] { target.Face });
                river = river.Where(tile => tile != target).ToArray();
            }
            int[] restricted = kan ? null : Tiles.CallRestrictions(target.Face, used[0], used[1]);
            MeldGroup[] groups = SimulatedGroups(table, action, used, target, addedKan);
            var after = new TableReading(hand.ToArray(), table.Indicators, river, -1,
                table.MeldCount + (addedKan ? 0 : 1), meldTiles.ToArray(), table.UsesYoloRiver, restricted,
                roundWind: table.RoundWind, seatWind: table.SeatWind, fixedGroups: groups, opponentMeldCounts: table.OpponentMeldCounts,
                riichiSeats: table.RiichiSeats, match: table.Match, opponentMelds: table.OpponentMelds);
            var result = new Advice(after, !kan, current.Policy);
            DiscardOption discard = result.Recommendation;
            if (!kan && discard == null) return null;
            return new CallChoice(name, action, used, kan ? result.Shanten : discard.Shanten, discard,
                kan ? result.WaitingDraws : discard.Draws, kan ? result.Route : discard.Route,
                kan ? result.WaitingForecast : discard.Forecast, kan ? result.WaitingFuriten : discard.Furiten,
                kan ? result.WaitingAttack : discard.Attack);
        }

        private static MeldGroup[] SimulatedGroups(TableReading table, CallActions action, int[] used, RiverTile target, bool addedKan)
        {
            if (table.FixedGroups == null) return null;
            int kind = action == CallActions.Chi ? Math.Min(Tiles.Kind(target.Face), used.Select(Tiles.Kind).Min()) : Tiles.Kind(used[0]);
            if (addedKan)
                return table.FixedGroups.Select(group => !group.Sequence && group.Open && group.Kind == kind && group.Size == 3
                    ? new MeldGroup(kind, false, true, 4) : group).ToArray();
            return table.FixedGroups.Concat(new[] { new MeldGroup(kind, action == CallActions.Chi, target != null,
                action == CallActions.Kan ? 4 : 3) }).ToArray();
        }

        private static bool Improves(Advice current, CallChoice choice, CallChoice pass)
        {
            if (choice.Route == null || pass.Route == null) return false;
            if (choice.Shanten == 0 && choice.WinningUnseen == 0) return false;
            if (current.Policy == DiscardPolicy.Efficiency) return ImprovesEfficiency(current, choice, pass);
            if (DiscardStrategy.ChecksCallYaku(current.Policy) && (LacksYakuPath(current, choice, pass)
                || CostsTooMuchAgainstThreat(current, choice, pass))) return false;
            bool opensHand = current.Table.Closed && (choice.Action != CallActions.Kan || current.Table.Offer.Target != null);
            if (opensHand && choice.Route.Shanten >= pass.Route.Shanten && choice.Attack.Payout < pass.Attack.Payout)
                return false;
            double minimumGain = 0;
            if (DiscardStrategy.UsesCallGuard(current.Policy))
            {
                if (opensHand && choice.Shanten > 0) minimumGain = Math.Min(110, 25 + .1 * pass.Attack.ExpectedPoints);
                if (choice.Action == CallActions.Kan && (current.Riichi.Any(value => value)
                    || current.Table.OpponentMeldCounts.Any(count => count >= 3))) minimumGain += 180;
            }
            return choice.Net(current) - pass.Net(current) > minimumGain;
        }

        internal static bool LacksYakuPath(Advice current, CallChoice choice, CallChoice pass)
        {
            if (current.Table.Closed && choice.Action == CallActions.Kan && current.Table.Offer.Target == null) return false;
            if (choice.Shanten == 0) return choice.WinningUnseen == 0;
            // A one-away hand must have an unseen draw and follow-up discard that leave a legal wait.
            if (choice.Shanten == 1) return choice.Forecast.TwoDrawTsumo.GetValueOrDefault() <= 0;
            if (choice.Route == null) return true;
            if (choice.Route.SupportsEarlyCall) return false;
            return current.Policy != DiscardPolicy.YakuProgress || choice.Route.Shanten > choice.Shanten
                || pass.Route == null || choice.Route.Shanten >= pass.Route.Shanten;
        }

        private static bool CostsTooMuchAgainstThreat(Advice current, CallChoice choice, CallChoice pass)
        {
            if (choice.Discard == null || (!current.Riichi.Any(value => value)
                && !current.Table.OpponentMeldCounts.Any(count => count >= 3))) return false;
            OpponentModel opponents = current.OpponentsFor(current.Policy);
            DiscardRisk risk = opponents.Risk(choice.Discard);
            if (risk.Probability < .035) return false;
            double newAttack = opponents.ExpectedPoints(choice.Attack, choice.Draws, choice.Furiten, choice.Shanten);
            double keptAttack = opponents.ExpectedPoints(pass.Attack, pass.Draws, pass.Furiten, pass.Shanten);
            return newAttack - keptAttack < risk.ExpectedLoss * (choice.Shanten == 0 ? .75 : 1);
        }

        private static string ExplainPass(Advice current, CallChoice[] choices, CallChoice pass)
        {
            CallChoice[] viable = choices.Where(choice => !LacksYakuPath(current, choice, pass)).ToArray();
            if (viable.Length == 0) return "鸣后缺少可确认的有役进张";
            if (viable.All(choice => CostsTooMuchAgainstThreat(current, choice, pass))) return "鸣后弃牌风险偏高";
            return null;
        }

        private static bool ImprovesEfficiency(Advice current, CallChoice choice, CallChoice pass)
        {
            if (pass.Route.Shanten >= 2 && current.Riichi.Any(value => value)
                && choice.Discard != null && choice.Discard.Danger.Score > 0) return false;
            if (choice.Route.Shanten < pass.Route.Shanten) return true;
            if (choice.Route.Shanten != pass.Route.Shanten) return false;
            if (choice.WinningUnseen > pass.WinningUnseen) return true;
            if (current.Table.Closed || choice.Shanten != pass.Shanten || choice.Shanten <= 0) return false;
            if (choice.Forecast.TwoDrawTsumo.HasValue && pass.Forecast.TwoDrawTsumo.HasValue
                && choice.Forecast.TwoDrawTsumo.Value != pass.Forecast.TwoDrawTsumo.Value)
                return choice.Forecast.TwoDrawTsumo.Value > pass.Forecast.TwoDrawTsumo.Value;
            return choice.Unseen > pass.Unseen;
        }
    }
}
