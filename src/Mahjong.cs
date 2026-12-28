using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace MahjongAssistant
{
    internal static class Tiles
    {
        internal const int Kinds = 34;
        internal const int Faces = 37;
        private static readonly string[] HonorNames = { "东", "南", "西", "北", "白", "发", "中" };
        private static readonly string[] SuitNames = { "万", "筒", "索" };
        private static readonly string[] RankNames = { "一", "二", "三", "四", "五", "六", "七", "八", "九" };

        internal static int Kind(int face)
        {
            return face < Kinds ? face : 4 + 9 * (face - Kinds);
        }

        internal static string Name(int face)
        {
            int kind = Kind(face);
            if (kind >= 27) return HonorNames[kind - 27];
            return (face >= Kinds ? "赤" : "") + RankNames[kind % 9] + SuitNames[kind / 9];
        }

        internal static string Code(int face)
        {
            int kind = Kind(face);
            return kind >= 27 ? (kind - 26) + "z" : (face >= Kinds ? 0 : kind % 9 + 1) + "mps"[kind / 9].ToString();
        }

        internal static int DoraAfter(int indicator)
        {
            int kind = Kind(indicator);
            if (kind < 27) return kind / 9 * 9 + (kind + 1) % 9;
            if (kind < 31) return 27 + (kind - 26) % 4;
            return 31 + (kind - 30) % 3;
        }

        internal static int[] CallRestrictions(int calledFace, int firstUsed, int secondUsed)
        {
            int called = Kind(calledFace);
            int first = Kind(firstUsed);
            int second = Kind(secondUsed);
            if (first == called && second == called) return new[] { called };

            // Kuikae forbids discarding another tile that completes the call with the same two tiles.
            int[] sequence = new[] { first, second, called }.OrderBy(kind => kind).ToArray();
            if (called >= 27 || sequence[0] / 9 != sequence[2] / 9
                || sequence[0] + 1 != sequence[1] || sequence[1] + 1 != sequence[2]) return null;
            int otherEnd = called == sequence[0] ? sequence[2] + 1 : called == sequence[2] ? sequence[0] - 1 : -1;
            return otherEnd >= 0 && otherEnd / 9 == called / 9 ? new[] { called, otherEnd } : new[] { called };
        }

        internal static bool PhysicalTiles(IEnumerable<int> visible)
        {
            var kinds = new int[Kinds];
            var red = new bool[Faces - Kinds];
            foreach (int face in visible)
            {
                if (face < 0 || face >= Faces || ++kinds[Kind(face)] > 4) return false;
                if (face < Kinds) continue;
                if (red[face - Kinds]) return false;
                red[face - Kinds] = true;
            }
            return true;
        }
    }

    internal enum Seat { Self, Left, Across, Right }

    internal sealed class RiverTile
    {
        internal readonly Seat Seat;
        internal readonly int Face;
        internal readonly bool Sideways;
        internal readonly Rectangle BoundsInRiver;
        internal readonly bool Claimed;
        internal int RiverRow { get { return (BoundsInRiver.Y + 14) / 62; } }

        internal RiverTile(Seat seat, int face, bool sideways, Rectangle boundsInRiver = default(Rectangle), bool claimed = false)
        {
            Seat = seat;
            Face = face;
            Sideways = sideways;
            BoundsInRiver = boundsInRiver;
            Claimed = claimed;
        }
    }

    internal sealed class MeldGroup
    {
        internal readonly int Kind;
        internal readonly bool Sequence;
        internal readonly bool Open;
        internal readonly int Size;

        internal MeldGroup(int kind, bool sequence, bool open, int size = 3)
        {
            Kind = kind;
            Sequence = sequence;
            Open = open;
            Size = size;
        }

        internal IEnumerable<int> Kinds
        {
            get { return Sequence ? Enumerable.Range(Kind, 3) : Enumerable.Repeat(Kind, Size); }
        }

        internal static MeldGroup[] Read(int[] faces, int count)
        {
            var groups = new MeldGroup[count];
            return ReadGroups(faces.Select(Tiles.Kind).ToArray(), 0, groups, 0) ? groups : null;
        }

        private static bool ReadGroups(int[] kinds, int start, MeldGroup[] groups, int index)
        {
            int left = groups.Length - index;
            if (left == 0) return start == kinds.Length;
            if (kinds.Length - start < 3 * left || kinds.Length - start > 4 * left) return false;

            int[] three = kinds.Skip(start).Take(3).OrderBy(kind => kind).ToArray();
            if (three[0] == three[2])
            {
                if (start + 3 < kinds.Length && kinds[start + 3] == three[0])
                {
                    groups[index] = new MeldGroup(three[0], false, true, 4);
                    if (ReadGroups(kinds, start + 4, groups, index + 1)) return true;
                }
                groups[index] = new MeldGroup(three[0], false, true);
                return ReadGroups(kinds, start + 3, groups, index + 1);
            }
            if (three[2] >= 27 || three[0] / 9 != three[2] / 9 || three[0] + 1 != three[1] || three[1] + 1 != three[2])
                return false;
            groups[index] = new MeldGroup(three[0], true, true);
            return ReadGroups(kinds, start + 3, groups, index + 1);
        }
    }

    internal sealed class VisibleMeld
    {
        internal readonly MeldGroup Shape;
        internal readonly int[] Faces;
        internal readonly int CalledIndex;

        internal VisibleMeld(MeldGroup shape, int[] faces, int calledIndex)
        {
            Shape = shape;
            Faces = faces;
            CalledIndex = calledIndex;
        }

        internal int[] Restrictions()
        {
            if (Shape.Size != 3 || CalledIndex < 0) return null;
            var used = Faces.Where((face, index) => index != CalledIndex).ToArray();
            return Tiles.CallRestrictions(Faces[CalledIndex], used[0], used[1]);
        }
    }

    // The rules-only simulator has no dependency on screen capture or inference.
    internal interface IHandLayout
    {
        Rectangle Badge(int slot, Rectangle target);
    }

    internal sealed class TableReading
    {
        internal readonly int[] Hand;
        internal readonly int[] Indicators;
        internal readonly RiverTile[] River;
        internal readonly int DrawIndex;
        internal readonly int MeldCount;
        internal readonly int[] MeldTiles;
        internal readonly bool UsesYoloRiver;
        internal readonly int[] CallRestrictedKinds;
        internal readonly CallOffer Offer;
        internal readonly int[] OpenTriplets;
        internal readonly MeldGroup[] FixedGroups;
        internal readonly int RoundWind;
        internal readonly int SeatWind;
        internal readonly int[] OpponentMeldCounts;
        internal readonly VisibleMeld[][] OpponentMelds;
        internal readonly bool[] RiichiSeats;
        internal readonly MatchPosition Match;
        internal readonly MatchLength DetectedLength;
        internal readonly int Remaining;

        internal readonly IHandLayout Layout;
        internal bool CanDiscard { get { return Hand.Length + 3 * MeldCount == 14; } }
        internal bool Closed { get { return FixedGroups == null ? MeldCount == 0 : FixedGroups.All(group => !group.Open); } }

        internal TableReading(int[] hand, int[] indicators, RiverTile[] river, int drawIndex, int meldCount, int[] meldTiles,
            bool usesYoloRiver = false, int[] callRestrictedKinds = null, CallOffer offer = null, int[] openTriplets = null,
            int roundWind = -1, int seatWind = -1, MeldGroup[] fixedGroups = null, int[] opponentMeldCounts = null,
            bool[] riichiSeats = null, MatchPosition match = null, MatchLength detectedLength = MatchLength.Unknown,
            int remaining = -1, VisibleMeld[][] opponentMelds = null, bool completeMeldReading = true, IHandLayout layout = null)
        {
            Layout = layout;
            Hand = hand;
            Indicators = indicators;
            River = river;
            DrawIndex = drawIndex;
            MeldCount = meldCount;
            MeldTiles = meldTiles;
            UsesYoloRiver = usesYoloRiver;
            CallRestrictedKinds = callRestrictedKinds;
            Offer = offer;
            FixedGroups = fixedGroups ?? (completeMeldReading ? MeldGroup.Read(meldTiles, meldCount) : null);
            OpenTriplets = openTriplets ?? (FixedGroups == null ? new int[0] : FixedGroups
                .Where(group => group.Open && !group.Sequence && group.Size == 3).Select(group => group.Kind).ToArray());
            RoundWind = roundWind;
            SeatWind = seatWind;
            OpponentMeldCounts = opponentMeldCounts ?? new int[3];
            OpponentMelds = opponentMelds ?? new[] { new VisibleMeld[0], new VisibleMeld[0], new VisibleMeld[0] };
            RiichiSeats = riichiSeats ?? Enumerable.Range(0, 4).Select(seat => river.Any(tile => (int)tile.Seat == seat && tile.Sideways)).ToArray();
            Match = match;
            DetectedLength = detectedLength;
            Remaining = remaining;
        }

        // Demonstrate analysis using only tile IDs, without packaging a captured screen.
        internal static TableReading Example(MatchLength length)
        {
            if (length == MatchLength.Unknown) length = MatchLength.South;
            var match = new MatchPosition(0, 0, 0, 0, new[] { 25000, 25000, 25000, 25000 }, length: length);
            return new TableReading(new[] { 1, 2, 4, 5, 6, 10, 10, 12, 13, 19, 20, 21, 29, 16 },
                new[] { 23 }, new RiverTile[0], 13, 0, new int[0], roundWind: 27, seatWind: 27,
                match: match, detectedLength: length, remaining: 69);
        }

        internal TableReading WithLength(MatchLength length)
        {
            if (Match == null || Match.Length == length) return this;
            var match = new MatchPosition(Match.ScheduledHand, Match.Honba, Match.DealerSeatIndex,
                Match.InitialDealerSeatIndex, Match.Scores, Match.Deposits, length, Match.HonbaKnown);
            return WithContext(match, Offer);
        }

        internal TableReading WithContext(MatchPosition match, CallOffer offer)
        {
            return new TableReading(Hand, Indicators, River, DrawIndex, MeldCount, MeldTiles, UsesYoloRiver,
                CallRestrictedKinds, offer, OpenTriplets, RoundWind, SeatWind, FixedGroups, OpponentMeldCounts, RiichiSeats,
                match, DetectedLength, Remaining, OpponentMelds, FixedGroups != null, Layout);
        }
    }

    internal sealed class Shanten
    {
        private const int Honors = 1 << 27;
        private static readonly int[] Orphans = { 0, 8, 9, 17, 18, 26, 27, 28, 29, 30, 31, 32, 33 };
        private static readonly ConcurrentDictionary<int, uint> GroupCache = new ConcurrentDictionary<int, uint>();
        private readonly Dictionary<string, int> cache = new Dictionary<string, int>();
        private readonly int fixedMelds;

        internal Shanten(int fixedMelds = 0) { this.fixedMelds = fixedMelds; }

        internal static string CountsKey(int[] counts)
        {
            var key = new char[Tiles.Kinds];
            for (int kind = 0; kind < key.Length; kind++) key[kind] = (char)('0' + counts[kind]);
            return new string(key);
        }

        internal int Calculate(int[] counts)
        {
            string key = CountsKey(counts);
            int best;
            if (cache.TryGetValue(key, out best)) return best;

            best = 8 - 2 * fixedMelds;
            if (fixedMelds == 0)
            {
                int kinds = counts.Count(count => count > 0);
                int pairs = counts.Count(count => count >= 2);
                int sevenPairs = 6 - pairs + Math.Max(0, 7 - kinds);
                int thirteenOrphans = 13 - Orphans.Count(kind => counts[kind] > 0)
                    - (Orphans.Any(kind => counts[kind] > 1) ? 1 : 0);
                best = Math.Min(sevenPairs, thirteenOrphans);
            }
            uint states = Combine(GroupStates(Encode(counts, 0, 9)), GroupStates(Encode(counts, 9, 9)));
            states = Combine(states, GroupStates(Encode(counts, 18, 9)));
            states = Combine(states, GroupStates(Encode(counts, 27, 7) | Honors));
            for (int melds = fixedMelds; melds <= 4; melds++)
            {
                for (int head = 0; head <= 1; head++)
                {
                    int partials = (int)((states >> ((2 * (melds - fixedMelds) + head) * 3)) & 7) - 1;
                    if (partials >= 0) best = Math.Min(best, 8 - 2 * melds - Math.Min(partials, 4 - melds) - head);
                }
            }
            cache.Add(key, best);
            return best;
        }

        internal ulong CompletingKinds(int[] counts, int[] fixedCounts)
        {
            ulong mask = 0;
            for (int kind = 0; kind < Tiles.Kinds; kind++)
            {
                if (counts[kind] + fixedCounts[kind] >= 4) continue;
                counts[kind]++;
                if (Calculate(counts) < 0) mask |= 1UL << kind;
                counts[kind]--;
            }
            return mask;
        }

        private static int Encode(int[] counts, int start, int length)
        {
            int code = 0;
            for (int i = 0; i < length; i++) code |= counts[start + i] << (3 * i);
            return code;
        }

        // For each meld count and possible pair, store the best partial-set count plus one.
        // Each combination needs three bits. Zero marks an unreachable combination.
        private static uint GroupStates(int key)
        {
            if (key == 0 || key == Honors) return 1;
            uint result;
            if (GroupCache.TryGetValue(key, out result)) return result;

            int shift = 0;
            while ((key >> shift & 7) == 0) shift += 3;
            int unit = 1 << shift;
            int copies = key >> shift & 7;
            result = GroupStates(key - unit);
            if (copies >= 3) AddStates(ref result, GroupStates(key - 3 * unit), 1, 0, 0);
            if (copies >= 2)
            {
                uint rest = GroupStates(key - 2 * unit);
                AddStates(ref result, rest, 0, 0, 1);
                AddStates(ref result, rest, 0, 1, 0);
            }
            if ((key & Honors) == 0)
            {
                bool adjacent = shift <= 21 && (key >> (shift + 3) & 7) != 0;
                bool gap = shift <= 18 && (key >> (shift + 6) & 7) != 0;
                if (adjacent) AddStates(ref result, GroupStates(key - 9 * unit), 0, 1, 0);
                if (gap) AddStates(ref result, GroupStates(key - 65 * unit), 0, 1, 0);
                if (adjacent && gap) AddStates(ref result, GroupStates(key - 73 * unit), 1, 0, 0);
            }
            GroupCache.TryAdd(key, result);
            return result;
        }

        private static void AddStates(ref uint target, uint source, int melds, int partials, int head)
        {
            for (int index = 0; source != 0 && index / 2 + melds <= 4; index++, source >>= 3)
            {
                uint value = source & 7;
                if (value == 0 || (index & 1) + head > 1) continue;
                value = Math.Min(5u, value + (uint)partials);
                int shift = (index + 2 * melds + head) * 3;
                if (value > (target >> shift & 7)) target = (target & ~(7u << shift)) | value << shift;
            }
        }

        private static uint Combine(uint first, uint second)
        {
            if (first == 1) return second;
            if (second == 1) return first;
            uint result = 0;
            for (int index = 0; first != 0; index++, first >>= 3)
            {
                int count = (int)(first & 7);
                if (count > 0) AddStates(ref result, second, index / 2, count - 1, index & 1);
            }
            return result;
        }
    }

    internal sealed class Danger
    {
        internal readonly int Score;
        internal readonly string Reason;
        internal readonly DiscardRisk Risk;

        internal Danger(int score, string reason, DiscardRisk risk)
        {
            Score = score;
            Reason = reason;
            Risk = risk;
        }

    }

    internal sealed class Draw
    {
        internal readonly int Kind;
        internal readonly int Unseen;
        internal readonly WinningTile Win;
        internal readonly WinningTile DeclaredWin;

        internal Draw(int kind, int unseen, WinningTile win = null, WinningTile declaredWin = null)
        {
            Kind = kind;
            Unseen = unseen;
            Win = win;
            DeclaredWin = declaredWin;
        }
    }

    internal sealed class DiscardOption
    {
        internal readonly int Face;
        internal readonly int Shanten;
        internal readonly Draw[] Draws;
        internal readonly Danger[] ByOpponent;
        internal readonly Danger Danger;
        internal readonly int LostDora;
        internal readonly YakuRoute Route;
        internal readonly bool Furiten;
        internal readonly DrawForecast Forecast;
        internal readonly AttackValue Attack;
        internal readonly DiscardRisk Risk;

        internal DiscardOption(int face, int shanten, Draw[] draws, Danger[] byOpponent, Danger danger, int lostDora,
            YakuRoute route, bool furiten, DrawForecast forecast, AttackValue attack)
        {
            Face = face;
            Shanten = shanten;
            Draws = draws;
            ByOpponent = byOpponent;
            Danger = danger;
            LostDora = lostDora;
            Route = route;
            Furiten = furiten;
            Forecast = forecast;
            Attack = attack;
            Risk = DiscardRisk.Combine(byOpponent);
        }

        internal int Unseen { get { return Draws.Sum(draw => draw.Unseen); } }
        internal int WinningUnseen { get { return Draws.Where(draw => draw.Win != null && draw.Win.HasYaku).Sum(draw => draw.Unseen); } }
    }

    internal sealed class Advice
    {
        internal static readonly Seat[] Opponents = { Seat.Left, Seat.Across, Seat.Right };
        internal static readonly string[] OpponentNames = { "上家", "对家", "下家" };
        internal readonly TableReading Table;
        internal readonly DiscardOption[] Options;
        internal readonly int Shanten;
        internal readonly bool[] Riichi;
        internal readonly bool Fold;
        internal readonly bool SelfRiichi;
        internal readonly bool AfterCall;
        internal readonly CallAdvice Call;
        internal readonly YakuRoute Route;
        internal readonly Draw[] WaitingDraws;
        internal readonly bool WaitingFuriten;
        internal readonly DrawForecast WaitingForecast;
        internal readonly WinningTile Completed;
        internal readonly AttackValue WaitingAttack;
        internal readonly DiscardPolicy Policy;
        private PlacementModel placement;
        private OpponentModel opponentModel;

        internal OpponentModel OpponentsFor(DiscardPolicy policy)
        {
            if (!DiscardStrategy.UsesOpponentModel(policy)) return null;
            if (opponentModel == null) opponentModel = new OpponentModel(Table);
            return opponentModel;
        }

        internal PlacementModel PlacementFor(DiscardPolicy policy)
        {
            if (Table.Match == null || Table.Match.Length == MatchLength.Unknown || !DiscardStrategy.UsesPlacement(policy)) return null;
            if (placement == null) placement = new PlacementModel(Table.Match);
            return placement;
        }

        internal DiscardOption Recommendation
        {
            get { return ChooseDiscard(Policy); }
        }

        internal DiscardOption ChooseDiscard(DiscardPolicy policy)
        {
            if (!AfterCall && Completed != null && (Completed.Tsumo != null || Completed.Uncertain)) return null;
            var legal = Options.Where(option => CanDiscard(option.Face));
            DiscardOption efficient = legal.FirstOrDefault();
            if (policy == DiscardPolicy.Efficiency || efficient == null) return efficient;
            var eligible = DiscardStrategy.UsesProgressGuard(policy)
                ? legal.Where(option => DiscardStrategy.KeepsPracticalProgress(option, efficient, policy)) : legal;
            PlacementModel model = PlacementFor(policy);
            OpponentModel behavior = OpponentsFor(policy);
            if (model != null && behavior == null)
            {
                DiscardOption current = eligible.OrderByDescending(option => DiscardStrategy.Net(option.Attack, option.Risk, DiscardPolicy.Selective)).First();
                eligible = legal.Where(option => model.RespectsRiskBudget(option, current, policy)
                    && (DiscardStrategy.KeepsPracticalProgress(option, efficient, policy) || model.WorthTradingProgress(option, current)));
            }
            if (behavior != null)
            {
                DiscardPolicy tempo = DiscardStrategy.UsesUnifiedModel(policy) ? DiscardPolicy.OpponentTempo : policy;
                DiscardOption current = eligible.OrderByDescending(option => DiscardScore(option, tempo)).First();
                eligible = eligible.Concat(legal.Where(option => behavior.WorthTradingProgress(option, current, tempo)));
                if (model != null)
                {
                    var choices = eligible.Distinct().ToArray();
                    DiscardOption anchor = choices.OrderByDescending(option => DiscardScore(option, tempo)).First();
                    double anchorRisk = behavior.Risk(anchor).Probability;
                    eligible = choices.Where(option => model.RespectsOpponentRiskBudget(behavior.Risk(option).Probability, anchorRisk))
                        .Concat(legal.Except(choices).Where(option => model.ProtectsLateLead(option, anchor,
                            behavior.Risk(option).Probability, anchorRisk)));
                }
            }
            DiscardOption preferred = eligible.OrderByDescending(option => DiscardScore(option, policy)).FirstOrDefault();
            return policy == DiscardPolicy.YakuDefense ? DefendAgainstThreat(preferred, legal, behavior) : preferred;
        }

        private DiscardOption DefendAgainstThreat(DiscardOption preferred, IEnumerable<DiscardOption> legal, OpponentModel opponents)
        {
            if (preferred == null || SelfRiichi || (!Riichi.Any(value => value)
                && !Table.OpponentMeldCounts.Any(count => count >= 3))) return preferred;
            if (preferred.Shanten == 0 && preferred.WinningUnseen >= 4 && preferred.Attack.Payout >= 3900 && !preferred.Furiten)
                return preferred;
            DiscardRisk currentRisk = opponents.Risk(preferred);
            if (currentRisk.Probability < (preferred.Shanten <= 1 ? .09 : .06)) return preferred;

            MatchPosition match = Table.Match;
            double safetyWeight = match != null && match.Place == 1 && match.StrategicPhase >= 5 ? 1.2 : .85;
            double currentAttack = opponents.ExpectedPoints(preferred.Attack, preferred.Draws, preferred.Furiten, preferred.Shanten);
            DiscardOption best = preferred;
            double bestTrade = 0;
            foreach (DiscardOption option in legal)
            {
                if (option == preferred || option.Shanten > preferred.Shanten + (preferred.Shanten <= 1 ? 1 : 2)) continue;
                DiscardRisk nextRisk = opponents.Risk(option);
                if (currentRisk.Probability - nextRisk.Probability < .035) continue;
                double attack = opponents.ExpectedPoints(option.Attack, option.Draws, option.Furiten, option.Shanten);
                double trade = safetyWeight * (currentRisk.ExpectedLoss - nextRisk.ExpectedLoss)
                    - Math.Max(0, currentAttack - attack) - .25 * Math.Max(0, preferred.Attack.ProgressValue - option.Attack.ProgressValue);
                if (trade <= bestTrade) continue;
                best = option;
                bestTrade = trade;
            }
            return best;
        }

        internal double DiscardScore(DiscardOption option, DiscardPolicy policy)
        {
            return AttackScore(option.Attack, option, option.Draws, option.Furiten, option.Shanten, policy);
        }

        internal DiscardRisk DiscardRiskFor(DiscardOption option, DiscardPolicy policy)
        {
            OpponentModel model = OpponentsFor(policy);
            return model == null ? option.Risk : model.Risk(option);
        }

        internal double AttackScore(AttackValue attack, DiscardOption discard, Draw[] draws, bool furiten, int shanten, DiscardPolicy policy)
        {
            OpponentModel behavior = OpponentsFor(policy);
            PlacementModel model = PlacementFor(policy);
            if (behavior != null)
            {
                DiscardPolicy tempo = DiscardStrategy.UsesUnifiedModel(policy) ? DiscardPolicy.OpponentTempo : policy;
                double score = behavior.Score(attack, discard, draws, furiten, shanten, tempo);
                return model == null ? score : score + model.OpponentAdjustment(attack, discard, draws, furiten, shanten, behavior, policy);
            }
            DiscardRisk risk = discard == null ? default(DiscardRisk) : discard.Risk;
            return model == null ? DiscardStrategy.Net(attack, risk, policy)
                : model.Score(attack, risk, discard == null ? null : discard.ByOpponent, draws, furiten, policy);
        }

        internal bool CanDiscard(int face)
        {
            return Table.CanDiscard
                && (!SelfRiichi || (Table.DrawIndex >= 0 && face == Table.Hand[Table.DrawIndex]))
                && (!AfterCall || (Table.CallRestrictedKinds != null && !Table.CallRestrictedKinds.Contains(Tiles.Kind(face))));
        }

        internal Advice(TableReading table, bool called = false, DiscardPolicy policy = DiscardStrategy.Default)
        {
            Table = table;
            Policy = policy;
            AfterCall = table.CanDiscard && (called || (table.DrawIndex < 0 && table.MeldCount > 0));
            var solver = new Shanten(table.MeldCount);
            int[] counts = CountHand(table);
            Shanten = solver.Calculate(counts);

            int[] visible = CountVisible(table, counts);
            int[] doras = table.Indicators.Select(Tiles.DoraAfter).ToArray();
            int red = table.Hand.Count(face => face >= Tiles.Kinds) + table.MeldTiles.Count(face => face >= Tiles.Kinds);
            int heldDora = doras.Sum(kind => counts[kind] + table.MeldTiles.Count(face => Tiles.Kind(face) == kind)) + red;
            var rivers = Opponents.Select(seat => new HashSet<int>(table.River
                .Where(tile => tile.Seat == seat).Select(tile => Tiles.Kind(tile.Face)))).ToArray();
            Riichi = Opponents.Select(seat => table.RiichiSeats[(int)seat]).ToArray();
            SelfRiichi = table.RiichiSeats[(int)Seat.Self];
            var threats = Opponents.Select((seat, index) => new OpponentThreat(table, seat, rivers[index], visible, doras, Riichi[index])).ToArray();
            var ownDiscards = new HashSet<int>(table.River.Where(tile => tile.Seat == Seat.Self).Select(tile => Tiles.Kind(tile.Face)));
            var meldCopies = new int[Tiles.Kinds];
            foreach (int face in table.MeldTiles) meldCopies[Tiles.Kind(face)]++;
            var projection = new DrawProjection(table, solver, visible, meldCopies);
            var attackModel = new AttackModel(table, solver, visible, meldCopies, projection.UnseenTotal, SelfRiichi);
            var planner = new YakuPlanner(table, visible);
            bool furiten = false;
            WaitingDraws = table.CanDiscard ? new Draw[0] : ImprovingDraws(table, solver, counts, visible,
                meldCopies, Shanten, SelfRiichi, attackModel.CanDeclare, red, ownDiscards, -1, out furiten);
            WaitingFuriten = furiten;
            if (!table.CanDiscard) WaitingForecast = projection.Estimate(counts, Shanten, WaitingDraws);
            Route = planner.Find(counts, Shanten, table.CanDiscard ? null : WaitingDraws);
            if (!table.CanDiscard) WaitingAttack = attackModel.Evaluate(counts, Shanten, Route, WaitingDraws, WaitingForecast, WaitingFuriten, heldDora);
            if (Shanten < 0 && table.CanDiscard && !AfterCall)
                Completed = YakuRules.Check(table, counts, table.DrawIndex < 0 ? -1 : Tiles.Kind(table.Hand[table.DrawIndex]), SelfRiichi,
                    context: new WinContext(table.Remaining == 0 ? WinSituation.LastDraw : WinSituation.None));
            int[] relevant = Enumerable.Range(0, Opponents.Length).Where(index => Riichi[index]).ToArray();
            if (relevant.Length == 0) relevant = Enumerable.Range(0, Opponents.Length).ToArray();

            var options = new List<DiscardOption>();
            foreach (int face in table.Hand.Distinct())
            {
                int kind = Tiles.Kind(face);
                var risks = rivers.Select((river, index) => EstimateDanger(kind, visible, river, threats[index].Estimate(face))).ToArray();
                Danger danger = relevant.Select(index => risks[index]).OrderByDescending(risk => risk.Score).First();
                int lostDora = doras.Count(dora => dora == kind) + (face >= Tiles.Kinds ? 1 : 0);
                int after = Shanten;
                Draw[] draws = new Draw[0];
                YakuRoute route = Route;
                bool discardFuriten = false;
                DrawForecast forecast = default(DrawForecast);
                AttackValue attack = default(AttackValue);
                if (CanDiscard(face))
                {
                    counts[kind]--;
                    after = solver.Calculate(counts);
                    draws = ImprovingDraws(table, solver, counts, visible, meldCopies, after, SelfRiichi,
                        attackModel.CanDeclare, red - (face >= Tiles.Kinds ? 1 : 0), ownDiscards, kind, out discardFuriten);
                    route = planner.Find(counts, after, draws);
                    forecast = projection.Estimate(counts, after, draws);
                    attack = attackModel.Evaluate(counts, after, route, draws, forecast, discardFuriten, heldDora - lostDora);
                    counts[kind]++;
                }
                options.Add(new DiscardOption(face, after, draws, risks, danger, lostDora, route, discardFuriten, forecast, attack));
            }

            bool legacyFold = !SelfRiichi && (Route == null ? Shanten : Route.Shanten) >= 2 && Riichi.Any(value => value)
                && options.Any(option => CanDiscard(option.Face) && option.Danger.Score == 0);
            Options = options.OrderBy(option => legacyFold ? option.Danger.Score : 0)
                .ThenBy(option => option.Route == null ? Int32.MaxValue : option.Route.Shanten)
                .ThenByDescending(option => option.Shanten == 0 ? option.WinningUnseen : 0)
                .ThenBy(option => option.Shanten)
                .ThenByDescending(option => option.Forecast.TwoDrawTsumo)
                .ThenByDescending(option => option.Unseen)
                .ThenBy(option => option.LostDora)
                .ThenBy(option => option.Danger.Score)
                .ThenByDescending(option => Array.IndexOf(table.Hand, option.Face))
                .ToArray();

            DiscardOption recommendation = Recommendation;
            DiscardOption offense = ChooseDiscard(DiscardPolicy.Value);
            Fold = recommendation != null && !SelfRiichi && (DiscardRiskFor(recommendation, policy).ExpectedLoss < DiscardRiskFor(offense, policy).ExpectedLoss
                || (legacyFold && recommendation.Danger.Score == 0));
            if (table.Offer != null) Call = CallAdvisor.Evaluate(this);
        }

        private static Draw[] ImprovingDraws(TableReading table, Shanten solver, int[] counts, int[] visible,
            int[] meldCopies, int shanten, bool riichi, bool mayDeclare, int reds, HashSet<int> ownDiscards, int discarded,
            out bool furiten)
        {
            var draws = new List<Draw>();
            furiten = false;
            for (int draw = 0; draw < Tiles.Kinds; draw++)
            {
                bool priorDiscard = shanten == 0 && (ownDiscards.Contains(draw) || draw == discarded);
                if ((visible[draw] >= 4 && !priorDiscard) || counts[draw] + meldCopies[draw] >= 4) continue;
                counts[draw]++;
                if (solver.Calculate(counts) < shanten)
                {
                    furiten |= priorDiscard;
                    if (visible[draw] < 4)
                        draws.Add(new Draw(draw, 4 - visible[draw], shanten == 0 ? YakuRules.Check(table, counts, draw, riichi, reds) : null,
                            shanten == 0 && mayDeclare ? YakuRules.Check(table, counts, draw, true, reds) : null));
                }
                counts[draw]--;
            }
            return draws.ToArray();
        }

        private static int[] CountHand(TableReading table)
        {
            var counts = new int[Tiles.Kinds];
            foreach (int face in table.Hand) counts[Tiles.Kind(face)]++;
            return counts;
        }

        private static int[] CountVisible(TableReading table, int[] counts)
        {
            var visible = (int[])counts.Clone();
            foreach (int face in table.Indicators) visible[Tiles.Kind(face)]++;
            foreach (int face in table.MeldTiles) visible[Tiles.Kind(face)]++;
            foreach (VisibleMeld meld in table.OpponentMelds.SelectMany(melds => melds))
                foreach (int face in meld.Faces) visible[Tiles.Kind(face)]++;
            foreach (RiverTile tile in table.River)
                if (!tile.Claimed) visible[Tiles.Kind(tile.Face)]++;
            return visible;
        }

        private static Danger EstimateDanger(int kind, int[] visible, HashSet<int> river, DiscardRisk risk)
        {
            if (river.Contains(kind)) return new Danger(0, "该家已舍", risk);
            int copies = visible[kind];
            if (kind >= 27)
            {
                return new Danger(copies >= 3 ? 14 : copies == 2 ? 26 : 37, "字牌已见 " + copies + " 张", risk);
            }

            int rank = kind % 9;
            int suitStart = kind - rank;
            int score = rank == 0 || rank == 8 ? 37 : rank >= 3 && rank <= 5 ? 66 : 54;
            int suji = 0;
            int kabe = 0;
            for (int first = Math.Max(0, rank - 2); first <= Math.Min(rank, 6); first++)
            {
                var needed = Enumerable.Range(first, 3).Select(value => suitStart + value).Where(value => value != kind);
                if (needed.Any(value => visible[value] >= 4))
                {
                    kabe++;
                    continue;
                }
                int otherWait = first == rank ? rank + 3 : first == rank - 2 ? rank - 3 : -1;
                if (otherWait >= 0 && otherWait < 9 && river.Contains(suitStart + otherWait)) suji++;
            }
            score -= suji * 13 + kabe * 9 + Math.Max(0, copies - 1) * 3;
            string reason = suji > 0 && kabe > 0 ? "筋、壁" : suji > 0 ? "筋" : kabe > 0 ? "壁" : "牌形与可见张数";
            return new Danger(Math.Max(8, score), reason, risk);
        }
    }
}
