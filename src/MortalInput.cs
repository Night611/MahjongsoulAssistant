using System;
using System.Collections.Generic;
using System.Linq;
#if ANDROID
using System.Text.Json;
using System.Text.Json.Serialization;
#else
using System.Web.Script.Serialization;
#endif

namespace MahjongAssistant
{
    internal sealed class MortalSuggestion
    {
        internal readonly DiscardOption Discard;
        internal readonly CallChoice Call;
        internal readonly bool Riichi;
        internal readonly string Device;
        internal readonly float[] DiscardScores;

        internal MortalSuggestion(DiscardOption discard, CallChoice call, bool riichi, string device, float[] discardScores = null)
        {
            Discard = discard;
            Call = call;
            Riichi = riichi;
            Device = device;
            DiscardScores = discardScores;
        }
    }

    internal sealed class MortalInput
    {
        internal const int Reach = 37, ChiLow = 38, Pon = 41, Kan = 42, Pass = 45;
        private static readonly Seat[] ModelOrder = { Seat.Self, Seat.Right, Seat.Across, Seat.Left };
        private readonly Dictionary<int, CallChoice[]> calls;
        private readonly HashSet<int> actions;
        private readonly MortalBoard board;
        internal readonly int[] KanTiles;

        private MortalInput(MortalBoard board, HashSet<int> actions, Dictionary<int, CallChoice[]> calls)
        {
            this.board = board;
            this.actions = actions;
            this.calls = calls;
            CallChoice[] kan;
            KanTiles = calls.TryGetValue(Kan, out kan) ? kan.Select(choice => Tiles.Kind(choice.Used[0])).Distinct().ToArray() : new int[0];
        }

        internal bool Allows(int action) { return actions.Contains(action); }

        internal string BoardJson()
        {
#if ANDROID
            return JsonSerializer.Serialize(board, MortalJsonContext.Default.MortalBoard);
#else
            return new JavaScriptSerializer().Serialize(board);
#endif
        }

        internal static MortalInput From(Advice advice, out string reason)
        {
            reason = null;
            TableReading table = advice.Table;
            if (!table.CanDiscard && table.Offer == null) return null;
            if (advice.Completed != null && (advice.Completed.Tsumo != null || advice.Completed.Uncertain)) return null;
            CallAdvice call = advice.Call;
            // A confirmed win is handled by the scorer. Never submit a pass-only
            // mask for it, or for a prompt whose target has not yet been read.
            if (call != null && call.Win) return null;
            if (call != null && call.Pending) { reason = "操作选项待确认"; return null; }
            MatchPosition match = table.Match;
            if (match == null) { reason = "局数或点数待确认"; return null; }
            if (table.FixedGroups == null) { reason = "自家副露待确认"; return null; }
            if (table.Indicators.Length < 1 || table.Indicators.Length > 5 || match.ScheduledHand < 0 || match.ScheduledHand >= 12)
            { reason = "局面资料待确认"; return null; }

            RiverTile target = table.Offer == null ? null : table.Offer.Target;
            if (!table.CanDiscard && (call == null || target == null || target.Seat == Seat.Self || (call.Actions & CallActions.Other) != 0))
            { reason = "鸣牌选项待确认"; return null; }

            RiverTile[][] ordered = ModelOrder.Select(seat => table.River.Where(tile => tile.Seat == seat)
                .OrderBy(tile => tile.RiverRow).ThenBy(tile => tile.BoundsInRiver.X).ToArray()).ToArray();
            int? offerSeat = target == null || table.CanDiscard ? (int?)null : Array.IndexOf(ModelOrder, target.Seat);
            if (offerSeat.HasValue)
            {
                RiverTile last = ordered[offerSeat.Value].LastOrDefault();
                if (last == null || last.Claimed || last.Face != target.Face || last.BoundsInRiver != target.BoundsInRiver)
                { reason = "最新弃牌待确认"; return null; }
            }

            var ownMelds = new List<MortalMeld>();
            int used = 0;
            foreach (MeldGroup group in table.FixedGroups)
            {
                int[] faces = table.MeldTiles.Skip(used).Take(group.Size).ToArray();
                if (faces.Length != group.Size) { reason = "自家副露待确认"; return null; }
                ownMelds.Add(new MortalMeld { open = group.Open, tiles = faces.Select(TileName).ToArray() });
                used += group.Size;
            }
            if (used != table.MeldTiles.Length) { reason = "自家副露待确认"; return null; }
            ownMelds.Reverse();

            var visible = table.Hand.Concat(table.MeldTiles).Concat(table.Indicators)
                .Concat(table.River.Where(tile => !tile.Claimed).Select(tile => tile.Face)).ToList();
            if (!Tiles.PhysicalTiles(visible)) { reason = "可见牌张待确认"; return null; }
            var melds = new MortalMeld[4][];
            melds[0] = ownMelds.ToArray();
            int seenKans = table.FixedGroups.Count(group => group.Size == 4);
            for (int seat = 1; seat < melds.Length; seat++)
            {
                var known = new List<MortalMeld>();
                foreach (VisibleMeld group in table.OpponentMelds[(int)ModelOrder[seat] - 1])
                {
                    if (group.Shape.Size == 4 && seenKans >= 4) continue;
                    if (!Tiles.PhysicalTiles(visible.Concat(group.Faces))) continue;
                    known.Add(new MortalMeld { open = group.Shape.Open, tiles = group.Faces.Select(TileName).ToArray() });
                    visible.AddRange(group.Faces);
                    if (group.Shape.Size == 4) seenKans++;
                }
                melds[seat] = known.ToArray();
            }

            int remaining = table.Remaining >= 0 ? table.Remaining : Math.Max(0, 70 - table.River.Count(tile => !tile.Claimed)
                - Math.Max(table.Indicators.Length - 1, seenKans) - (table.CanDiscard ? 1 : 0));
            remaining = Math.Min(69, remaining);
            int? drawn = table.CanDiscard && !advice.AfterCall && table.DrawIndex >= 0 ? (int?)table.Hand[table.DrawIndex] : null;
            var legal = new HashSet<int>(advice.Options.Where(option => advice.CanDiscard(option.Face)).Select(option => option.Face));
            if (drawn.HasValue && table.Closed && !advice.SelfRiichi && remaining >= (table.Remaining < 0 ? 8 : 4)
                && match.Scores[0] >= 1000 && advice.Options.Any(option => legal.Contains(option.Face) && option.Shanten == 0)) legal.Add(Reach);
            var choices = new Dictionary<int, CallChoice[]>();
            if (call != null)
            {
                choices = call.Choices.Where(choice => !CallAdvisor.LacksYakuPath(advice, choice, call.Pass))
                    .GroupBy(choice => CallAction(choice, target)).ToDictionary(group => group.Key,
                        group => group.OrderByDescending(choice => choice.Used.Count(face => face >= Tiles.Kinds)).ToArray());
                legal.UnionWith(choices.Keys);
                if (offerSeat.HasValue)
                {
                    choices[Pass] = new[] { call.Pass };
                    legal.Add(Pass);
                }
            }
            if (legal.Count == 0) { reason = "可选动作待确认"; return null; }

            var board = new MortalBoard
            {
                seat = match.InitialDealerSeatIndex,
                dealer = Array.IndexOf(ModelOrder, (Seat)match.DealerSeatIndex),
                round = match.ScheduledHand,
                honba = match.Honba,
                deposits = match.Deposits,
                scores = ModelOrder.Select(seat => match.Scores[(int)seat]).ToArray(),
                remaining = remaining,
                hand = table.Hand.Select(TileName).ToArray(),
                indicators = table.Indicators.Select(TileName).ToArray(),
                rivers = ordered.Select(river => river.Select(tile => new MortalRiverTile
                    { tile = TileName(tile.Face), riichi = tile.Sideways, claimed = tile.Claimed }).ToArray()).ToArray(),
                melds = melds,
                riichi = ModelOrder.Select(seat => table.RiichiSeats[(int)seat]).ToArray(),
                discard = table.CanDiscard,
                draw = drawn.HasValue ? TileName(drawn.Value) : null,
                offer_seat = offerSeat,
                forbidden = advice.AfterCall ? table.CallRestrictedKinds ?? new int[0] : new int[0]
            };
            return new MortalInput(board, legal, choices);
        }

        private static int CallAction(CallChoice choice, RiverTile target)
        {
            if (choice.Action == CallActions.Pon) return Pon;
            if (choice.Action == CallActions.Kan) return Kan;
            int anchor = Tiles.Kind(target.Face);
            return ChiLow + anchor - Math.Min(anchor, choice.Used.Select(Tiles.Kind).Min());
        }

        internal static string TileName(int face)
        {
            int kind = Tiles.Kind(face);
            if (kind >= 27) return "ESWNPFC"[kind - 27].ToString();
            string code = (kind % 9 + 1).ToString() + "mps"[kind / 9];
            return face >= Tiles.Kinds ? code + "r" : code;
        }

        internal MortalSuggestion Resolve(Advice advice, int action, int tile, string device, float[] discardScores = null)
        {
            if (!actions.Contains(action) || (device != "cuda" && device != "cpu")) return null;
            if (action <= Reach)
            {
                int face = action == Reach ? tile : action;
                if (face < 0 || face >= Reach || !actions.Contains(face)) return null;
                DiscardOption discard = advice.Options.FirstOrDefault(option => option.Face == face);
                if (discard == null || (action == Reach && discard.Shanten != 0)) return null;
                return new MortalSuggestion(discard, null, action == Reach, device, discardScores);
            }
            CallChoice[] available;
            if (!calls.TryGetValue(action, out available)) return null;
            CallChoice call = action == Kan && advice.Table.CanDiscard
                ? available.FirstOrDefault(choice => Tiles.Kind(choice.Used[0]) == tile) : available[0];
            return call == null ? null : new MortalSuggestion(null, call, false, device);
        }
    }

    // Field names match the Rust public-board snapshot protocol.
    internal sealed class MortalBoard
    {
        public int seat, dealer, round, honba, deposits, remaining;
        public int[] scores, forbidden;
        public string[] hand, indicators;
        public MortalRiverTile[][] rivers;
        public MortalMeld[][] melds;
        public bool[] riichi;
        public bool discard;
        public string draw;
        public int? offer_seat;
    }

    internal sealed class MortalRiverTile
    {
        public string tile;
        public bool riichi, claimed;
    }

    internal sealed class MortalMeld
    {
        public bool open;
        public string[] tiles;
    }

#if ANDROID
    [JsonSourceGenerationOptions(IncludeFields = true)]
    [JsonSerializable(typeof(MortalBoard))]
    internal partial class MortalJsonContext : JsonSerializerContext { }
#endif

    internal sealed class MortalEvaluation
    {
        internal readonly MortalSuggestion Suggestion;
        internal readonly string Reason;
        internal MortalEvaluation(MortalSuggestion suggestion, string reason = null)
        {
            Suggestion = suggestion;
            Reason = reason;
        }
    }
}
