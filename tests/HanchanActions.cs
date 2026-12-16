using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace MahjongAssistant
{
    internal static partial class Hanchan
    {
        private static void RunRuleTests()
        {
            HanchanSettlement.CheckRules();
            CheckWinRules();
            CheckActionRules();
        }

        private static int ChooseDiscard(MatchState state, Wall wall, int actor, int drawIndex, bool called,
            out bool declareRiichi, out double risk)
        {
            PlayerState player = state.P[actor];
            int discardFace;
            if (actor == state.FocalSeat || state.OpponentProfile == "exact")
            {
                TableReading table = MakeTable(state, wall, actor, drawIndex, null);
                DiscardPolicy policy = actor == state.FocalSeat ? state.Policy : DiscardPolicy.Efficiency;
                Advice advice = GetAdvice(state, table, called, policy);
                DiscardOption option = advice.ChooseDiscard(policy);
                if (option == null) option = advice.Options.FirstOrDefault(candidate => advice.CanDiscard(candidate.Face));
                if (option == null) throw new InvalidOperationException("No legal discard for focal seat.");
                discardFace = option.Face;
                risk = advice.DiscardRiskFor(option, policy).Probability;
            }
            else
            {
                discardFace = FastOpponentDiscard(state, wall, actor, drawIndex, called, IsGuardedOpponent(state, actor));
                risk = -1;
            }

            declareRiichi = false;
            if (!called && !player.Riichi && player.Melds.All(meld => !meld.Group.Open)
                && player.Score >= 1000 && wall.LiveRemaining >= 4)
            {
                int[] counts = CountHandWithout(player.Hand, discardFace);
                if (new Shanten(player.Melds.Count).Calculate(counts) == 0)
                {
                    ulong waits = WaitMask(player, counts);
                    if (waits != 0) declareRiichi = true;
                }
            }
            return discardFace;
        }

        private static CallChoice ChooseOwnKan(MatchState state, Wall wall, int actor, int drawIndex)
        {
            if (drawIndex < 0 || !wall.HasLive || wall.KanCount >= 4 || state.P[actor].Melds.Count >= 4) return null;
            PlayerState player = state.P[actor];
            bool hasAnkan = player.Hand.GroupBy(Tiles.Kind).Any(group => group.Count() == 4);
            bool hasKakan = !player.Riichi && player.Melds.Any(meld => meld.Group.Open
                && !meld.Group.Sequence && meld.Group.Size == 3
                && player.Hand.Any(face => Tiles.Kind(face) == meld.Group.Kind));
            if (!hasAnkan && !hasKakan) return null;
            var offer = new CallOffer(CallActions.Kan, null);
            TableReading table = MakeTable(state, wall, actor, drawIndex, offer);
            if (player.Riichi)
            {
                hasAnkan = hasAnkan && player.Hand.GroupBy(Tiles.Kind)
                    .Any(group => group.Count() == 4 && CallAdvisor.RiichiKanKeepsWaits(table, group.Key));
                if (!hasAnkan) return null;
            }
            DiscardPolicy policy = actor == state.FocalSeat ? state.Policy : DiscardPolicy.Efficiency;
            Advice advice = GetAdvice(state, table, false, policy);
            if (advice.Call == null || advice.Call.Recommendation == null
                || advice.Call.Recommendation.Action != CallActions.Kan) return null;
            return advice.Call.Recommendation;
        }

        private static Advice GetAdvice(MatchState state, TableReading table, bool called, DiscardPolicy policy)
        {
            string key = AdviceKey(table, called, policy);
            Dictionary<string, Advice> cache = state.AdviceCache;
            Advice advice;
            if (!cache.TryGetValue(key, out advice))
            {
                advice = new Advice(table, called, policy);
                if (cache.Count < 4096) cache.Add(key, advice);
            }
            return advice;
        }

        private static TableReading MakeTable(MatchState state, Wall wall, int actor, int drawIndex, CallOffer offer,
            RiverEntry offeredEntry = null)
        {
            PlayerState player = state.P[actor];
            var river = new List<RiverTile>();
            var riichiSeats = new bool[4];
            var meldTiles = new List<int>();
            var groups = player.Melds.Select(meld => meld.Group).ToArray();
            foreach (Meld meld in player.Melds) meldTiles.AddRange(meld.Faces);
            foreach (int p in Enumerable.Range(0, 4))
            {
                Seat seat = RelativeSeat(actor, p);
                riichiSeats[(int)seat] = state.P[p].Riichi;
                foreach (RiverEntry entry in state.P[p].River)
                {
                    if (Object.ReferenceEquals(entry, offeredEntry)) river.Add(offer.Target);
                    else river.Add(new RiverTile(seat, entry.Face, entry.Riichi, claimed: entry.Claimed));
                }
            }
            int[] opponentMeldCounts =
            {
                state.P[(actor + 3) % 4].Melds.Count,
                state.P[(actor + 2) % 4].Melds.Count,
                state.P[(actor + 1) % 4].Melds.Count
            };
            int[] openTriplets = player.Melds.Where(meld => meld.Group.Open && !meld.Group.Sequence && meld.Group.Size == 3)
                .Select(meld => meld.Group.Kind).ToArray();
            int[] relativeSeats = { actor, (actor + 3) % 4, (actor + 2) % 4, (actor + 1) % 4 };
            int[] relativeScores = relativeSeats.Select(seat => state.P[seat].Score).ToArray();
            MatchLength length = state.Format == MatchFormat.Tonpu
                && !(actor == state.FocalSeat && state.Policy == DiscardPolicy.UnifiedLate)
                ? MatchLength.East : MatchLength.South;
            var match = new MatchPosition(state.ScheduledHand, state.Honba,
                (actor - state.Dealer + 4) % 4, (actor - state.StartingDealer + 4) % 4,
                relativeScores, state.Pot, length);
            return new TableReading(player.Hand.ToArray(), wall.Indicators, river.ToArray(), drawIndex,
                player.Melds.Count, meldTiles.ToArray(), callRestrictedKinds: player.CallRestrictedKinds, offer: offer,
                openTriplets: openTriplets, roundWind: state.RoundWind, seatWind: player.SeatWind,
                fixedGroups: groups, opponentMeldCounts: opponentMeldCounts, riichiSeats: riichiSeats, match: match);
        }

        private static Seat RelativeSeat(int actor, int other)
        {
            if (actor == other) return Seat.Self;
            if (other == (actor + 3) % 4) return Seat.Left;
            if (other == (actor + 2) % 4) return Seat.Across;
            return Seat.Right;
        }

        private static bool IsGuardedOpponent(MatchState state, int actor)
        {
            if (state.OpponentProfile == "guarded") return true;
            if (state.OpponentProfile != "mixed") return false;
            int relative = (int)RelativeSeat(state.FocalSeat, actor) - 1;
            int rotation = (int)((state.Seed % 3 + 3) % 3);
            int role = (relative + rotation) % 3;
            if (role == 0) return false;
            if (role == 1) return true;
            return (state.Seed & 1) != 0;
        }

        private static string AdviceKey(TableReading table, bool called, DiscardPolicy policy)
        {
            var b = new StringBuilder();
            // Discard candidates are shared. A call also embeds the policy's recommendation for each resulting hand.
            b.Append(table.Offer == null ? -1 : (int)policy).Append(':').Append(called ? '1' : '0').Append(':').Append(table.DrawIndex).Append(':')
                .Append(table.RoundWind).Append(':').Append(table.SeatWind).Append('|');
            if (table.Match != null) b.Append(table.Match.CacheKey);
            b.Append('|');
            foreach (int face in table.Hand) b.Append(face).Append(',');
            b.Append('|');
            foreach (int indicator in table.Indicators) b.Append(indicator).Append(',');
            b.Append('|');
            foreach (RiverTile item in table.River)
                b.Append((int)item.Seat).Append(':').Append(item.Face).Append(':').Append(item.Sideways ? 1 : 0).Append(':')
                    .Append(item.Claimed ? 1 : 0).Append(',');
            b.Append('|');
            foreach (MeldGroup group in table.FixedGroups)
                b.Append(group.Kind).Append(':').Append(group.Sequence ? 1 : 0).Append(':').Append(group.Open ? 1 : 0).Append(':').Append(group.Size).Append(',');
            b.Append('|');
            foreach (int face in table.MeldTiles) b.Append(face).Append(',');
            b.Append('|');
            foreach (int count in table.OpponentMeldCounts) b.Append(count).Append(',');
            b.Append('|');
            if (table.CallRestrictedKinds != null) foreach (int kind in table.CallRestrictedKinds) b.Append(kind).Append(',');
            b.Append('|');
            if (table.Offer != null)
            {
                b.Append((int)table.Offer.Actions).Append(':').Append(table.Offer.OtherButtons);
                if (table.Offer.Target != null)
                    b.Append(':').Append((int)table.Offer.Target.Seat).Append(':').Append(table.Offer.Target.Face);
            }
            b.Append('|');
            foreach (bool riichi in table.RiichiSeats) b.Append(riichi ? '1' : '0');
            return b.ToString();
        }

        private static int[] CountHandWithout(IEnumerable<int> hand, int discard)
        {
            var counts = new int[Tiles.Kinds];
            bool removed = false;
            foreach (int face in hand)
            {
                if (!removed && face == discard) { removed = true; continue; }
                counts[Tiles.Kind(face)]++;
            }
            if (!removed) throw new InvalidOperationException("Chosen discard is not in hand.");
            return counts;
        }

        private static ulong WaitMask(PlayerState player, int[] counts)
        {
            var fixedCounts = new int[Tiles.Kinds];
            foreach (int face in player.Melds.SelectMany(meld => meld.Faces)) fixedCounts[Tiles.Kind(face)]++;
            var solver = new Shanten(player.Melds.Count);
            if (solver.Calculate((int[])counts.Clone()) != 0) return 0;
            return solver.CompletingKinds(counts, fixedCounts);
        }

        private static CallClaim FindCall(MatchState state, Wall wall, int source, RiverEntry discard)
        {
            if (!wall.HasLive) return null;
            CallClaim best = null;
            for (int offset = 1; offset < Players; offset++)
            {
                int caller = (source + offset) % Players;
                CallActions actions = LegalCalls(state, wall, caller, source, discard.Face);
                if (actions == CallActions.None) continue;
                var target = new RiverTile(RelativeSeat(caller, source), discard.Face, discard.Riichi, claimed: false);
                var offer = new CallOffer(actions, target);
                TableReading table = MakeTable(state, wall, caller, -1, offer, discard);
                DiscardPolicy policy = caller == state.FocalSeat ? state.Policy : DiscardPolicy.Efficiency;
                Advice advice = GetAdvice(state, table, false, policy);
                CallChoice choice = advice.Call == null ? null : advice.Call.Recommendation;
                if (choice == null || choice.Action == CallActions.None) continue;
                int priority = choice.Action == CallActions.Chi ? 1 : 2;
                var claim = new CallClaim { Caller = caller, Priority = priority, Distance = offset, Choice = choice, Discard = discard };
                if (best == null || claim.Priority > best.Priority
                    || (claim.Priority == best.Priority && claim.Distance < best.Distance)) best = claim;
            }
            return best;
        }

        private static CallActions LegalCalls(MatchState state, Wall wall, int caller, int source, int face)
        {
            if (!wall.HasLive) return CallActions.None;
            PlayerState player = state.P[caller];
            if (player.Riichi || player.Melds.Count >= 4 || caller == source) return CallActions.None;
            int kind = Tiles.Kind(face);
            int copies = player.Hand.Count(tile => Tiles.Kind(tile) == kind);
            CallActions actions = CallActions.None;
            if (copies >= 2) actions |= CallActions.Pon;
            if (copies >= 3 && wall.HasLive && wall.KanCount < 4) actions |= CallActions.Kan;
            if (RelativeSeat(caller, source) == Seat.Left && kind < 27 && CanChi(player.Hand, kind))
                actions |= CallActions.Chi;
            return actions;
        }

        private static bool CanChi(IEnumerable<int> hand, int calledKind)
        {
            if (calledKind >= 27) return false;
            int suit = calledKind / 9 * 9;
            for (int start = Math.Max(suit, calledKind - 2); start <= Math.Min(suit + 6, calledKind); start++)
            {
                int[] needed = Enumerable.Range(start, 3).Where(kind => kind != calledKind).ToArray();
                if (needed.All(kind => hand.Any(face => Tiles.Kind(face) == kind))) return true;
            }
            return false;
        }

        private static void ApplyOpenSet(MatchState state, Wall wall, CallClaim claim)
        {
            PlayerState player = state.P[claim.Caller];
            int called = claim.Discard.Face, calledKind = Tiles.Kind(called);
            int[] used = claim.Choice.Used;
            foreach (int face in used)
                if (!player.Hand.Remove(face)) throw new InvalidOperationException("Call used a tile absent from hand.");
            bool sequence = claim.Choice.Action == CallActions.Chi;
            int groupKind = sequence ? new[] { calledKind, Tiles.Kind(used[0]), Tiles.Kind(used[1]) }.Min() : calledKind;
            var meld = new Meld
            {
                Group = new MeldGroup(groupKind, sequence, true),
                Faces = used.Concat(new[] { called }).ToArray(),
                From = claim.Discard.Owner,
                CalledFace = called
            };
            SetPaoOnOpenCall(player, meld, calledKind, used.Length);
            player.Melds.Add(meld);
            player.CallRestrictedKinds = Tiles.CallRestrictions(called, used[0], used[1]);
            player.Nagashi = false; player.Calls++;
            if (sequence) player.Chi++; else player.Pon++;
            state.Calls++; state.AnyCall = true;
            foreach (PlayerState other in state.P) other.Ippatsu = false;
            CheckEffectiveSize(player, 14);
        }

        private static void ApplyOpenKan(MatchState state, Wall wall, CallClaim claim)
        {
            PlayerState player = state.P[claim.Caller];
            int called = claim.Discard.Face, kind = Tiles.Kind(called);
            int[] used = claim.Choice.Used;
            foreach (int face in used)
                if (!player.Hand.Remove(face)) throw new InvalidOperationException("Open kan used a tile absent from hand.");
            var meld = new Meld
            {
                Group = new MeldGroup(kind, false, true, 4),
                Faces = used.Concat(new[] { called }).ToArray(),
                From = claim.Discard.Owner,
                CalledFace = called
            };
            SetPaoOnOpenCall(player, meld, kind, used.Length);
            player.Melds.Add(meld);
            player.CallRestrictedKinds = null; player.Nagashi = false;
            player.Calls++; player.Kans++; player.OpenKan++;
            state.Calls++; state.Kans++; state.AnyCall = true; state.PendingDora = true;
            wall.AddKan(claim.Caller);
            foreach (PlayerState other in state.P) other.Ippatsu = false;
            CheckEffectiveSize(player, 13);
        }

        private static void ApplyOwnKan(MatchState state, Wall wall, int actor, CallChoice choice, bool added, bool closed)
        {
            PlayerState player = state.P[actor];
            int kind = Tiles.Kind(choice.Used[0]);
            if (added)
            {
                Meld pong = player.Melds.FirstOrDefault(meld => meld.Group.Open && !meld.Group.Sequence
                    && meld.Group.Size == 3 && meld.Group.Kind == kind);
                if (pong == null || !player.Hand.Remove(choice.Used[0])) throw new InvalidOperationException("Invalid added kan.");
                pong.Faces = pong.Faces.Concat(new[] { choice.Used[0] }).ToArray();
                pong.Group = new MeldGroup(kind, false, true, 4);
                player.AddedKan++; state.PendingDora = true;
            }
            else if (closed)
            {
                int[] used = player.Hand.Where(face => Tiles.Kind(face) == kind).ToArray();
                if (used.Length != 4) throw new InvalidOperationException("Invalid closed kan.");
                foreach (int face in used) player.Hand.Remove(face);
                player.Melds.Add(new Meld { Group = new MeldGroup(kind, false, false, 4), Faces = used, From = None, CalledFace = None });
                player.ClosedKan++;
                wall.DoraCount++;
            }
            else throw new InvalidOperationException("Unknown own kan type.");
            player.Calls++; player.Kans++; player.CallRestrictedKinds = null; player.Nagashi = false;
            state.Calls++; state.Kans++; state.AnyCall = true;
            wall.AddKan(actor);
            foreach (PlayerState other in state.P) other.Ippatsu = false;
            CheckEffectiveSize(player, 13);
        }

        private static void SetPaoOnOpenCall(PlayerState player, Meld newMeld, int kind, int usedCount)
        {
            if (newMeld.Group.Sequence) return;
            if (kind >= 31)
            {
                int otherDragons = 0;
                for (int dragon = 31; dragon <= 33; dragon++)
                    if (dragon != kind && HasTriplet(player, dragon)) otherDragons++;
                if (otherDragons == 2 && player.PaoDaisangen == None)
                { player.PaoDaisangen = newMeld.From; newMeld.PaoDaisangen = newMeld.From; }
            }
            if (kind >= 27 && kind <= 30)
            {
                int otherWinds = 0;
                for (int wind = 27; wind <= 30; wind++)
                    if (wind != kind && HasTriplet(player, wind)) otherWinds++;
                if (otherWinds == 3 && player.PaoDaisuushi == None)
                { player.PaoDaisuushi = newMeld.From; newMeld.PaoDaisuushi = newMeld.From; }
            }
        }

        private static bool HasTriplet(PlayerState player, int kind)
        {
            return player.Melds.Any(meld => !meld.Group.Sequence && meld.Group.Kind == kind && meld.Group.Size >= 3);
        }

        private static void RevealKanDora(Wall wall)
        {
            if (wall.DoraCount < wall.KanCount + 1) wall.DoraCount++;
        }

        private static void CheckEffectiveSize(PlayerState player, int expected)
        {
            int effective = player.Hand.Count + 3 * player.Melds.Count;
            if (effective != expected) throw new InvalidOperationException("Meld hand-size invariant: " + effective + " expected " + expected + ".");
        }
    }
}
