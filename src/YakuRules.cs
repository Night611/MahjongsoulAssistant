using System;
using System.Collections.Generic;
using System.Linq;

namespace MahjongAssistant
{
    [Flags]
    internal enum WinSituation
    {
        None = 0, DoubleRiichi = 1, Ippatsu = 2, LastDraw = 4, LastDiscard = 8,
        Rinshan = 16, Chankan = 32, Heavenly = 64, Earthly = 128
    }

    internal struct WinContext
    {
        internal readonly WinSituation Situation;
        internal readonly int[] UraIndicators;

        internal WinContext(WinSituation situation, int[] uraIndicators = null)
        {
            Situation = situation;
            UraIndicators = uraIndicators;
        }

        internal bool Has(WinSituation flag) { return (Situation & flag) != 0; }
    }

    internal sealed class HandScore
    {
        internal readonly string Yaku;
        internal readonly int Han;
        internal readonly int Fu;
        internal readonly int Yakuman;
        internal readonly int BasePoints;
        internal readonly int Points;

        internal HandScore(string yaku, int han, int fu, int yakuman, bool dealer, bool tsumo)
        {
            Yaku = yaku;
            Han = han;
            Fu = fu;
            Yakuman = yakuman;
            BasePoints = yakuman > 0 ? yakuman * 8000 : han >= 13 ? 8000 : han >= 11 ? 6000
                : han >= 8 ? 4000 : han >= 6 ? 3000 : han >= 5 ? 2000 : Math.Min(2000, fu << (han + 2));
            Points = tsumo ? RoundPayment(BasePoints * 2) + 2 * RoundPayment(BasePoints * (dealer ? 2 : 1))
                : RoundPayment(BasePoints * (dealer ? 6 : 4));
        }

        internal static int RoundPayment(int points) { return (points + 99) / 100 * 100; }

        internal string Summary
        {
            get { return Yakuman > 0 ? Yakuman == 1 ? "役满" : Yakuman + " 倍役满" : Han + " 番 " + Fu + " 符"; }
        }
    }

    internal sealed class WinningTile
    {
        internal readonly HandScore RonScore;
        internal readonly HandScore TsumoScore;
        internal readonly bool Uncertain;

        internal WinningTile(HandScore ron, HandScore tsumo, bool uncertain = false)
        {
            RonScore = ron;
            TsumoScore = tsumo;
            Uncertain = uncertain;
        }

        internal string Ron { get { return RonScore == null ? null : RonScore.Yaku; } }
        internal string Tsumo { get { return TsumoScore == null ? null : TsumoScore.Yaku; } }
        internal bool HasYaku { get { return RonScore != null || TsumoScore != null; } }
    }

    internal static class YakuRules
    {
        internal static bool Simple(int kind) { return kind < 27 && kind % 9 > 0 && kind % 9 < 8; }

        internal static bool ValueHonor(TableReading table, int kind) { return HonorHan(table, kind) > 0; }

        private static int HonorHan(TableReading table, int kind)
        {
            return kind < 27 ? 0 : kind >= 31 ? 1 : (kind == table.RoundWind ? 1 : 0) + (kind == table.SeatWind ? 1 : 0);
        }

        internal static WinningTile Check(TableReading table, int[] counts, int last, bool riichi, int redDora = -1,
            WinContext context = default(WinContext))
        {
            WinningTile result = ScoreCompletion(table, counts, last, riichi, redDora, context);
            if (!context.Has(WinSituation.Heavenly)) return result;

            HandScore best = result.TsumoScore;
            for (int kind = 0; kind < Tiles.Kinds; kind++)
            {
                if (counts[kind] == 0 || kind == last) continue;
                HandScore alternative = ScoreCompletion(table, counts, kind, riichi, redDora, context).TsumoScore;
                if (alternative != null && (best == null || alternative.Points > best.Points)) best = alternative;
            }
            return new WinningTile(result.RonScore, best, result.Uncertain);
        }

        private static WinningTile ScoreCompletion(TableReading table, int[] counts, int last, bool riichi, int redDora, WinContext context)
        {
            if (table.FixedGroups == null) return new WinningTile(null, null, true);
            var total = (int[])counts.Clone();
            foreach (MeldGroup meld in table.FixedGroups)
                foreach (int kind in meld.Kinds) total[kind]++;
            if (total.Any(number => number > 4)) return new WinningTile(null, null, true);

            bool closed = table.Closed;
            bool dealer = table.SeatWind == 27;
            int bonus = table.Indicators.Sum(indicator => total[Tiles.DoraAfter(indicator)])
                + (redDora >= 0 ? redDora : table.Hand.Count(face => face >= Tiles.Kinds) + table.MeldTiles.Count(face => face >= Tiles.Kinds));
            if (closed && riichi && context.UraIndicators != null)
                bonus += context.UraIndicators.Sum(indicator => total[Tiles.DoraAfter(indicator)]);
            var kinds = Enumerable.Range(0, Tiles.Kinds).Where(kind => total[kind] > 0).ToArray();
            HandScore ron = null, tsumo = null;
            bool uncertain = false;
            if (table.MeldCount == 0 && counts.Sum() == 14)
            {
                if (kinds.Length == 13 && kinds.All(kind => !Simple(kind)))
                    return Yakuman("国士无双", last >= 0 && counts[last] == 2 ? 2 : 1, dealer, context);
                if (NineGates(counts, kinds))
                {
                    bool pure = last >= 0 && counts[last] == (Simple(last) ? 2 : 4);
                    return Yakuman("九莲宝灯", pure ? 2 : 1, dealer, context);
                }
                if (counts.Count(number => number == 2) == 7)
                {
                    if (kinds.All(kind => kind >= 27)) return Yakuman("字一色", 1, dealer, context);
                    ron = SevenPairs(kinds, riichi, bonus, dealer, false, context);
                    tsumo = SevenPairs(kinds, riichi, bonus, dealer, true, context);
                }
            }

            int[] remaining = (int[])counts.Clone();
            var groups = new MeldGroup[4];
            Array.Copy(table.FixedGroups, groups, table.MeldCount);
            bool windsUnknown = table.RoundWind < 0 || table.SeatWind < 0;
            for (int pair = 0; pair < Tiles.Kinds; pair++)
            {
                if (remaining[pair] < 2) continue;
                remaining[pair] -= 2;
                int head = pair;
                Action<int> evaluate = completedGroup =>
                {
                    HandScore ronValue = Standard(table, groups, head, last, completedGroup, kinds, bonus, closed, riichi, dealer, false, context);
                    HandScore tsumoValue = Standard(table, groups, head, last, completedGroup, kinds, bonus, closed, riichi, dealer, true, context);
                    if (ronValue != null && (ron == null || ronValue.Points > ron.Points)) ron = ronValue;
                    if (tsumoValue != null && (tsumo == null || tsumoValue.Points > tsumo.Points)) tsumo = tsumoValue;
                };
                Complete(remaining, groups, table.MeldCount, () =>
                {
                    if (windsUnknown && groups.Any(group => !group.Sequence && group.Kind >= 27 && group.Kind < 31))
                        uncertain = true;
                    // A discard can complete only a group that was still concealed or the pair.
                    if (last < 0 || last == head) evaluate(-1);
                    if (last >= 0)
                        for (int group = table.MeldCount; group < groups.Length; group++)
                            if (groups[group].Kind == last || (groups[group].Sequence
                                && last > groups[group].Kind && last <= groups[group].Kind + 2)) evaluate(group);
                });
                remaining[pair] += 2;
            }
            return new WinningTile(ron, tsumo, uncertain);
        }

        private static HandScore SevenPairs(int[] kinds, bool riichi, int bonus, bool dealer, bool tsumo, WinContext context)
        {
            var yaku = new List<string>();
            int yakuman = AddBlessing(yaku, tsumo, context);
            if (yakuman > 0) return Score(yaku, 0, 0, yakuman, 0, dealer, tsumo);
            yaku.Add("七对子");
            int han = 2 + TileYaku(yaku, kinds, true) + AddSituational(yaku, true, riichi, tsumo, context);
            return Score(yaku, han, 25, 0, bonus, dealer, tsumo);
        }

        private static void Complete(int[] counts, MeldGroup[] groups, int index, Action found)
        {
            int first = Array.FindIndex(counts, number => number > 0);
            if (first < 0)
            {
                if (index == groups.Length) found();
                return;
            }
            if (index == groups.Length) return;

            if (counts[first] >= 3)
            {
                counts[first] -= 3;
                groups[index] = new MeldGroup(first, false, false);
                Complete(counts, groups, index + 1, found);
                counts[first] += 3;
            }
            if (first < 27 && first % 9 <= 6 && counts[first + 1] > 0 && counts[first + 2] > 0)
            {
                counts[first]--;
                counts[first + 1]--;
                counts[first + 2]--;
                groups[index] = new MeldGroup(first, true, false);
                Complete(counts, groups, index + 1, found);
                counts[first]++;
                counts[first + 1]++;
                counts[first + 2]++;
            }
        }

        private static HandScore Standard(TableReading table, MeldGroup[] groups, int pair, int last, int completedGroup,
            int[] kinds, int bonus, bool closed, bool riichi, bool dealer, bool tsumo, WinContext context)
        {
            MeldGroup[] sequences = groups.Where(group => group.Sequence).ToArray();
            MeldGroup[] triplets = groups.Where(group => !group.Sequence).ToArray();
            int concealed = triplets.Count(group => !group.Open);
            if (!tsumo && completedGroup >= 0 && !groups[completedGroup].Sequence) concealed--;
            int dragons = triplets.Count(group => group.Kind >= 31);
            int winds = triplets.Count(group => group.Kind >= 27 && group.Kind <= 30);
            int kans = triplets.Count(group => group.Size == 4);
            var yaku = new List<string>();
            int yakuman = AddBlessing(yaku, tsumo, context);
            if (dragons == 3) { yaku.Add("大三元"); yakuman++; }
            if (winds == 4) { yaku.Add("大四喜"); yakuman += 2; }
            if (winds == 3 && pair >= 27 && pair <= 30) { yaku.Add("小四喜"); yakuman++; }
            if (kans == 4) { yaku.Add("四杠子"); yakuman++; }
            if (concealed == 4) { yaku.Add("四暗刻"); yakuman += completedGroup < 0 && last >= 0 ? 2 : 1; }
            if (kinds.All(kind => kind >= 27)) { yaku.Add("字一色"); yakuman++; }
            if (kinds.All(kind => kind < 27 && !Simple(kind))) { yaku.Add("清老头"); yakuman++; }
            if (kinds.All(kind => kind == 19 || kind == 20 || kind == 21 || kind == 23 || kind == 25 || kind == 32))
            { yaku.Add("绿一色"); yakuman++; }
            if (yakuman > 0) return Score(yaku, 0, 0, yakuman, 0, dealer, tsumo);

            int han = TileYaku(yaku, kinds, closed);
            int honors = triplets.Sum(group => HonorHan(table, group.Kind));
            if (honors > 0) { yaku.Add("役牌"); han += honors; }
            if (dragons == 2 && pair >= 31) { yaku.Add("小三元"); han += 2; }
            if (triplets.Length == 4) { yaku.Add("对对和"); han += 2; }
            if (concealed >= 3) { yaku.Add("三暗刻"); han += 2; }
            if (kans == 3) { yaku.Add("三杠子"); han += 2; }
            if (HasThreeSuits(sequences)) { yaku.Add("三色同顺"); han += closed ? 2 : 1; }
            if (HasThreeSuits(triplets)) { yaku.Add("三色同刻"); han += 2; }
            if (sequences.GroupBy(group => group.Kind / 9)
                .Any(suit => suit.Where(group => group.Kind % 3 == 0).Select(group => group.Kind).Distinct().Count() == 3))
            { yaku.Add("一气通贯"); han += closed ? 2 : 1; }
            if (sequences.Length > 0 && !Simple(pair)
                && groups.All(group => group.Sequence ? group.Kind % 9 == 0 || group.Kind % 9 == 6 : !Simple(group.Kind)))
            {
                bool honorsPresent = kinds.Any(kind => kind >= 27);
                yaku.Add(honorsPresent ? "混全带幺九" : "纯全带幺九");
                han += (closed ? 3 : 2) - (honorsPresent ? 1 : 0);
            }

            int waitFu = WaitFu(groups, last, completedGroup);
            int pairFu = 2 * HonorHan(table, pair);
            bool pairWindUnknown = pair >= 27 && pair < 31 && (table.RoundWind < 0 || table.SeatWind < 0);
            bool pinfu = closed && sequences.Length == 4 && waitFu == 0 && last >= 0 && pairFu == 0 && !pairWindUnknown;
            if (pinfu) { yaku.Add("平和"); han++; }
            if (closed)
            {
                int identical = sequences.GroupBy(group => group.Kind).Sum(group => group.Count() / 2);
                if (identical > 0) { yaku.Add(identical == 2 ? "二杯口" : "一杯口"); han += identical == 2 ? 3 : 1; }
            }
            han += AddSituational(yaku, closed, riichi, tsumo, context);
            if (han == 0) return null;

            int fu = 20 + pairFu + waitFu + (tsumo ? (pinfu ? 0 : 2) : closed ? 10 : 0);
            for (int index = 0; index < groups.Length; index++)
            {
                MeldGroup group = groups[index];
                if (group.Sequence) continue;
                bool open = group.Open || (!tsumo && index == completedGroup);
                fu += (open ? 2 : 4) * (Simple(group.Kind) ? 1 : 2) * (group.Size == 4 ? 4 : 1);
            }
            if (!tsumo && fu == 20) fu = 30;
            fu = (fu + 9) / 10 * 10;
            return Score(yaku, han, fu, 0, bonus, dealer, tsumo);
        }

        private static int TileYaku(List<string> yaku, int[] kinds, bool closed)
        {
            int han = 0;
            int suits = kinds.Where(kind => kind < 27).Select(kind => kind / 9).Distinct().Count();
            if (suits == 1)
            {
                bool honors = kinds.Any(kind => kind >= 27);
                yaku.Add(honors ? "混一色" : "清一色");
                han += (closed ? 6 : 5) - (honors ? 3 : 0);
            }
            if (kinds.All(Simple)) { yaku.Add("断幺九"); han++; }
            if (kinds.All(kind => !Simple(kind))) { yaku.Add("混老头"); han += 2; }
            return han;
        }

        private static int WaitFu(MeldGroup[] groups, int last, int completedGroup)
        {
            if (last < 0) return 0;
            if (completedGroup < 0) return 2;
            MeldGroup group = groups[completedGroup];
            if (!group.Sequence) return 0;
            int offset = last - group.Kind;
            return offset == 1 || (offset == 0 && group.Kind % 9 == 6) || (offset == 2 && group.Kind % 9 == 0) ? 2 : 0;
        }

        private static bool HasThreeSuits(MeldGroup[] groups)
        {
            return groups.Where(group => group.Kind < 27).GroupBy(group => group.Kind % 9)
                .Any(rank => rank.Select(group => group.Kind / 9).Distinct().Count() == 3);
        }

        private static bool NineGates(int[] counts, int[] kinds)
        {
            return kinds.Length == 9 && kinds[8] < 27 && kinds[0] / 9 == kinds[8] / 9
                && counts[kinds[0]] >= 3 && counts[kinds[8]] >= 3;
        }

        private static HandScore Score(List<string> yaku, int han, int fu, int yakuman, int bonus, bool dealer, bool tsumo)
        {
            return new HandScore(String.Join("、", yaku), han + bonus, fu, yakuman, dealer, tsumo);
        }

        private static int AddSituational(List<string> yaku, bool closed, bool riichi, bool tsumo, WinContext context)
        {
            int han = 0;
            if (closed && riichi)
            {
                bool doubleRiichi = context.Has(WinSituation.DoubleRiichi);
                yaku.Add(doubleRiichi ? "双立直" : "立直");
                han += doubleRiichi ? 2 : 1;
                if (context.Has(WinSituation.Ippatsu) && !context.Has(WinSituation.Rinshan)) { yaku.Add("一发"); han++; }
            }
            if (tsumo)
            {
                if (closed) { yaku.Add("门前清自摸和"); han++; }
                if (context.Has(WinSituation.Rinshan)) { yaku.Add("岭上开花"); han++; }
                else if (context.Has(WinSituation.LastDraw)) { yaku.Add("海底摸月"); han++; }
            }
            else if (context.Has(WinSituation.Chankan)) { yaku.Add("抢杠"); han++; }
            else if (context.Has(WinSituation.LastDiscard)) { yaku.Add("河底捞鱼"); han++; }
            return han;
        }

        private static int AddBlessing(List<string> yaku, bool tsumo, WinContext context)
        {
            if (!tsumo) return 0;
            if (context.Has(WinSituation.Heavenly)) { yaku.Add("天和"); return 1; }
            if (context.Has(WinSituation.Earthly)) { yaku.Add("地和"); return 1; }
            return 0;
        }

        private static WinningTile Yakuman(string yaku, int count, bool dealer, WinContext context)
        {
            var names = new List<string> { yaku };
            int bonus = AddBlessing(names, true, context);
            return new WinningTile(new HandScore(yaku, 0, 0, count, dealer, false), Score(names, 0, 0, count + bonus, 0, dealer, true));
        }
    }
}
