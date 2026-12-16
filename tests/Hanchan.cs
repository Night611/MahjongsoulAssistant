using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MahjongAssistant
{
    // Offline four-player ranked hanchan simulator, separate from the desktop app.
    internal static partial class Hanchan
    {
        private const int Players = 4, StartPoints = 25000, TargetPoints = 30000, None = -1;
        internal enum MatchFormat { Hanchan, Tonpu }

        internal sealed class Wall
        {
            internal readonly int[] Faces, DoraAt = { 135, 133, 131, 129, 127 }, UraAt = { 134, 132, 130, 128, 126 };
            internal readonly int[] KanOwners = new int[4];
            internal int Cursor, LiveEnd = 122, KanCount, RinshanCount, DoraCount = 1;
            internal bool HasLive { get { return Cursor < LiveEnd; } }
            internal int LiveRemaining { get { return Math.Max(0, LiveEnd - Cursor); } }
            internal int[] Indicators { get { return Enumerable.Range(0, DoraCount).Select(i => Faces[DoraAt[i]]).ToArray(); } }
            internal int[] UraIndicators { get { return Enumerable.Range(0, DoraCount).Select(i => Faces[UraAt[i]]).ToArray(); } }
            internal bool FourKanAbortive { get { return KanCount == 4 && KanOwners.Distinct().Count() > 1; } }
            internal Wall(long seed, int handIndex)
            {
                var tiles = Enumerable.Range(0, Tiles.Kinds).SelectMany(k => Enumerable.Repeat(k, 4)).ToList();
                tiles.Remove(4); tiles.Add(34); tiles.Remove(13); tiles.Add(35); tiles.Remove(22); tiles.Add(36);
                var random = new Random(unchecked((int)(seed * 397 + handIndex * 104729 + 0x41C6CE57)));
                for (int i = tiles.Count - 1; i > 0; i--)
                { int j = random.Next(i + 1), temp = tiles[i]; tiles[i] = tiles[j]; tiles[j] = temp; }
                Faces = tiles.ToArray();
            }
            internal int DrawLive() { return HasLive ? Faces[Cursor++] : None; }
            internal int DrawRinshan()
            {
                if (!HasLive || RinshanCount >= 4) return None;
                int face = Faces[125 - RinshanCount++]; LiveEnd--; return face;
            }
            internal void AddKan(int owner)
            {
                if (KanCount >= 4) throw new InvalidOperationException("A hand cannot contain more than four kans.");
                KanOwners[KanCount++] = owner;
            }
        }

        internal sealed class Meld
        {
            internal MeldGroup Group;
            internal int[] Faces;
            internal int From = None, CalledFace = None, PaoDaisangen = None, PaoDaisuushi = None;
        }

        internal sealed class RiverEntry
        {
            internal int Face, Owner;
            internal bool Riichi, Claimed, LastDraw;
        }

        internal sealed class PlayerState
        {
            internal readonly List<int> Hand = new List<int>();
            internal readonly List<Meld> Melds = new List<Meld>();
            internal readonly List<RiverEntry> River = new List<RiverEntry>();
            internal readonly HashSet<int> OwnDiscards = new HashSet<int>();
            internal int[] CallRestrictedKinds;
            internal int Score = StartPoints, SeatWind, FirstDiscard = None;
            internal ulong RiichiWaitMask;
            internal int Wins, Rons, Tsumos, DealIns, Calls, Kans, Chi, Pon, OpenKan, ClosedKan, AddedKan;
            internal int PaoDaisangen = None, PaoDaisuushi = None;
            internal bool Riichi, DoubleRiichi, Ippatsu, RiichiFuriten, TemporaryFuriten, Nagashi = true;
        }

        internal sealed class MatchState
        {
            internal readonly PlayerState[] P = Enumerable.Range(0, Players).Select(_ => new PlayerState()).ToArray();
            internal readonly Dictionary<string, Advice> AdviceCache;
            internal readonly long Seed;
            internal readonly int FocalSeat;
            internal readonly DiscardPolicy Policy;
            internal readonly string OpponentProfile;
            internal readonly MatchFormat Format;
            internal int StartingDealer, Dealer, ScheduledHand, WallHandNo, RoundWind = 27, Honba, Pot, Hands, Abortives, TenpaiDraws, NagashiWins, WestHands;
            internal int Calls, Kans, RiskCount, TurnNumber;
            internal int CalledNoYakuTenpaiOpportunities, CalledNoYakuTenpaiHands;
            internal double RiskSum;
            internal bool AnyCall, PendingDora;
            internal bool FocalNoYakuRecordedThisHand;
            internal MatchState(long seed, int focalSeat, DiscardPolicy policy, string opponentProfile = "fast", MatchFormat format = MatchFormat.Hanchan,
                Dictionary<string, Advice> adviceCache = null)
            {
                Seed = seed;
                FocalSeat = focalSeat;
                Policy = policy;
                OpponentProfile = opponentProfile;
                Format = format;
                AdviceCache = adviceCache ?? new Dictionary<string, Advice>();
            }
        }

        internal sealed class HandEnd
        {
            internal readonly List<int> Winners = new List<int>();
            internal int Discarder = None, WinFace = None;
            internal bool Tsumo, Abortive, Exhaustive, Nagashi, DealerTenpai;
            internal bool[] Tenpai = new bool[Players];
            internal readonly HandScore[] Scores = new HandScore[Players];
            internal int RiichiStickWinner = None;
            internal string Reason;
        }

        private sealed class CallClaim
        {
            internal int Caller, Priority, Distance;
            internal CallChoice Choice;
            internal RiverEntry Discard;
        }

        internal sealed class MatchResult
        {
            internal long Seed;
            internal int Seat, Place, Score, Hands, Wins, DealIns, Calls, Kans, Abortives, Nagashi;
            internal int Chi, Pon, OpenKan, ClosedKan, AddedKan, WestHands;
            internal int CalledNoYakuTenpaiOpportunities, CalledNoYakuTenpaiHands;
            internal string Policy;
            internal string Format;
        }

        private static int Main(string[] args)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            try
            {
                if (args.Contains("--test")) { RunRuleTests(); Console.WriteLine("Hanchan rule tests passed."); return 0; }
                string root = args.Length > 0 ? args[0] : Directory.GetCurrentDirectory();
                int seeds = args.Length > 1 ? Int32.Parse(args[1], CultureInfo.InvariantCulture) : 4;
                long firstSeed = args.Length > 2 ? Int64.Parse(args[2], CultureInfo.InvariantCulture) : 20310000;
                DiscardPolicy[] policies = (args.Length > 3 ? args[3] : "Efficiency,Selective").Split(',')
                    .Select(name => (DiscardPolicy)Enum.Parse(typeof(DiscardPolicy), name, true)).ToArray();
                string runName = args.Length > 4 ? args[4] : "smoke";
                int workers = args.Length > 5 ? Int32.Parse(args[5], CultureInfo.InvariantCulture) : 4;
                string profile = args.Length > 6 ? args[6] : "fast";
                MatchFormat format = args.Length > 7 ? (MatchFormat)Enum.Parse(typeof(MatchFormat), args[7], true) : MatchFormat.Hanchan;
                if (seeds < 1 || workers < 1 || policies.Length == 0 || policies.Distinct().Count() != policies.Length
                    || runName.Length == 0 || runName.Any(character => !Char.IsLetterOrDigit(character) && character != '-' && character != '_')
                    || (profile != "fast" && profile != "guarded" && profile != "mixed" && profile != "exact"))
                    throw new ArgumentException("Invalid match count, worker count, run name, policy list or opponent profile.");
                string dir = Path.Combine(root, "build", "hanchan", runName);
                Directory.CreateDirectory(dir);
                var results = new MatchResult[seeds * policies.Length * Players];
                var timer = Stopwatch.StartNew();
                int completed = 0;
                Parallel.For(0, seeds, new ParallelOptions { MaxDegreeOfParallelism = workers }, i =>
                {
                    for (int seat = 0; seat < Players; seat++)
                    {
                        var cache = new Dictionary<string, Advice>();
                        for (int policy = 0; policy < policies.Length; policy++)
                        {
                            int index = (i * policies.Length + policy) * Players + seat;
                            results[index] = PlayMatch(firstSeed + i, seat, policies[policy], profile, format, cache);
                        }
                    }
                    int done = Interlocked.Increment(ref completed);
                    if (done % 10 == 0) Console.WriteLine("seeds " + done + "/" + seeds + " elapsed " + timer.Elapsed);
                });
                string opponents = profile == "exact" ? "exact legacy Advice for discards and calls"
                    : (profile == "guarded" ? "public-information speed bots with earlier fold against riichi"
                    : profile == "mixed" ? "deterministic mixed public-information bots: one fast, one guarded, third alternates by seed; relative roles rotate by seed"
                    : "public-information shanten and ukeire bots") + ", legacy Advice for calls";
                HanchanReport.Write(dir, results, seeds, timer.Elapsed, opponents);
                Console.WriteLine("Hanchan results: " + dir);
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }

        private static MatchResult PlayMatch(long seed, int focalSeat, DiscardPolicy policy, string opponentProfile, MatchFormat format,
            Dictionary<string, Advice> cache)
        {
            var state = new MatchState(seed, focalSeat, policy, opponentProfile, format, cache);
            state.StartingDealer = state.Dealer = 0;
            bool stop = false;
            int scheduledHand = 0, wallHand = 0;
            while (!stop && wallHand < 200)
            {
                state.ScheduledHand = scheduledHand; state.WallHandNo = wallHand;
                state.RoundWind = 27 + Math.Min(2, scheduledHand / 4);
                if (scheduledHand >= (format == MatchFormat.Tonpu ? 8 : 12)) { stop = true; break; }
                ResetHand(state);
                var wall = new Wall(seed, wallHand++);
                if (scheduledHand >= 8) state.WestHands++;
                Deal(wall, state.P, state.Dealer); AssertWallConservation(wall, state.P);
                HandEnd end = PlayHand(state, wall);
                state.Hands++;
                HanchanSettlement.Apply(state, wall, end);
                if (HanchanSettlement.ShouldStop(state, end, scheduledHand)) stop = true;
                else
                {
                    state.Honba = HanchanSettlement.NextHonba(state, end);
                    if (!HanchanSettlement.DealerContinues(state, end))
                    {
                        state.Dealer = (state.Dealer + 1) % Players;
                        scheduledHand++;
                    }
                }
            }
            if (!stop) throw new InvalidOperationException("Hanchan did not reach a terminal condition at seed " + seed);
            HanchanSettlement.AwardPot(state); HanchanSettlement.AssertPointConservation(state);
            int[] rank = HanchanSettlement.Rank(state.P, state.StartingDealer);
            PlayerState focal = state.P[focalSeat];
            return new MatchResult { Seed = seed, Seat = focalSeat, Policy = policy.ToString(), Place = Array.IndexOf(rank, focalSeat) + 1,
                Score = focal.Score, Hands = state.Hands, Wins = focal.Wins, DealIns = focal.DealIns,
                Calls = focal.Calls, Kans = focal.Kans, Abortives = state.Abortives, Nagashi = state.NagashiWins,
                Chi = focal.Chi, Pon = focal.Pon, OpenKan = focal.OpenKan, ClosedKan = focal.ClosedKan,
                AddedKan = focal.AddedKan, WestHands = state.WestHands, Format = format.ToString(),
                CalledNoYakuTenpaiOpportunities = state.CalledNoYakuTenpaiOpportunities,
                CalledNoYakuTenpaiHands = state.CalledNoYakuTenpaiHands };
        }

        private static void ResetHand(MatchState state)
        {
            state.AnyCall = false; state.PendingDora = false; state.FocalNoYakuRecordedThisHand = false;
            state.TurnNumber = 0;
            foreach (PlayerState p in state.P)
            {
                p.Hand.Clear(); p.Melds.Clear(); p.River.Clear(); p.OwnDiscards.Clear();
                p.Riichi = p.DoubleRiichi = p.Ippatsu = p.RiichiFuriten = p.TemporaryFuriten = false;
                p.FirstDiscard = None; p.RiichiWaitMask = 0; p.Nagashi = true;
                p.CallRestrictedKinds = null;
                p.PaoDaisangen = p.PaoDaisuushi = None;
                p.SeatWind = 27 + ((Array.IndexOf(state.P, p) - state.Dealer + Players) % Players);
            }
        }

        private static void Deal(Wall wall, PlayerState[] players, int dealer)
        {
            for (int chunk = 0; chunk < 3; chunk++)
                for (int offset = 0; offset < Players; offset++)
                    for (int i = 0; i < 4; i++) players[(dealer + offset) % Players].Hand.Add(wall.DrawLive());
            for (int offset = 0; offset < Players; offset++) players[(dealer + offset) % Players].Hand.Add(wall.DrawLive());
            players[dealer].Hand.Add(wall.DrawLive());
            for (int p = 0; p < Players; p++)
                if (players[p].Hand.Count != (p == dealer ? 14 : 13)) throw new InvalidOperationException("Initial deal count mismatch.");
        }

        private static void AssertWallConservation(Wall wall, PlayerState[] players)
        {
            if (wall.Faces.Length != 136 || wall.Faces.Distinct().Count() != 34 + 3
                || wall.Faces.Count(face => face >= Tiles.Kinds) != 3)
                throw new InvalidOperationException("Invalid 136-tile wall.");
            int dealt = players.Sum(p => p.Hand.Count);
            if (dealt != 53 || wall.Cursor != 53) throw new InvalidOperationException("Deal did not consume 53 distinct tiles.");
        }

        private static HandEnd PlayHand(MatchState state, Wall wall)
        {
            var end = new HandEnd();
            int actor = state.Dealer;
            int pendingDrawIndex = None;
            bool forceDiscardWithoutDraw = false;
            int guard = 0;
            while (++guard <= 260)
            {
                PlayerState player = state.P[actor];
                int drawIndex = pendingDrawIndex;
                pendingDrawIndex = None;
                bool lastLive = false;
                int effective = player.Hand.Count + 3 * player.Melds.Count;
                if (forceDiscardWithoutDraw)
                {
                    if (effective != 14) throw new InvalidOperationException("Called hand is not ready to discard.");
                    forceDiscardWithoutDraw = false;
                }
                else if (drawIndex >= 0)
                {
                    if (effective != 14) throw new InvalidOperationException("Replacement draw hand-size invariant.");
                }
                else if (state.TurnNumber == 0 && actor == state.Dealer && effective == 14)
                {
                    drawIndex = player.Hand.Count - 1;
                    WinningTile firstWin = CheckTsumo(state, wall, actor, player.Hand[drawIndex], false, false, true);
                    if (firstWin != null)
                    { end.Tsumo = true; end.Winners.Add(actor); end.Scores[actor] = firstWin.TsumoScore; end.WinFace = player.Hand[drawIndex]; end.Reason = "heavenly"; break; }
                    if (HasNineKinds(player.Hand)) { end.Abortive = true; end.Reason = "nine-kinds"; break; }
                }
                else if (effective == 13)
                {
                    if (!wall.HasLive) { end.Exhaustive = true; end.Reason = "wall"; break; }
                    int face = wall.DrawLive();
                    if (face == None) { end.Exhaustive = true; end.Reason = "wall"; break; }
                    lastLive = !wall.HasLive;
                    player.Hand.Add(face); drawIndex = player.Hand.Count - 1;
                    player.TemporaryFuriten = false;
                    WinningTile win = CheckTsumo(state, wall, actor, face, false, lastLive, false);
                    if (win != null)
                    { end.Tsumo = true; end.Winners.Add(actor); end.Scores[actor] = win.TsumoScore; end.WinFace = face; end.Reason = lastLive ? "haitei" : "tsumo"; break; }
                    if (player.River.Count == 0 && !state.AnyCall && HasNineKinds(player.Hand))
                    { end.Abortive = true; end.Reason = "nine-kinds"; break; }
                }
                else if (effective != 14) throw new InvalidOperationException("Turn size invariant: " + effective);

                bool winByRinshan = false;
                while (drawIndex >= 0 && wall.HasLive)
                {
                    CallChoice ownKan = ChooseOwnKan(state, wall, actor, drawIndex);
                    if (ownKan == null || ownKan.Action != CallActions.Kan) break;
                    bool added = ownKan.Name.StartsWith("加杠", StringComparison.Ordinal);
                    bool closed = ownKan.Name.StartsWith("暗杠", StringComparison.Ordinal);
                    int kanFace = ownKan.Used[0];
                    if (state.PendingDora) { RevealKanDora(wall); state.PendingDora = false; }
                    List<int> robbers = FindRonWinners(state, wall, actor, kanFace, added ? WinSituation.Chankan : WinSituation.None, closed);
                    if (robbers.Count > 0)
                    {
                        end.Winners.AddRange(robbers); end.Discarder = actor; end.WinFace = kanFace; end.Reason = added ? "chankan" : "kokushi-ankan-rob";
                        SetRonScores(state, wall, end, actor, kanFace, WinSituation.Chankan, closed);
                        break;
                    }
                    ApplyOwnKan(state, wall, actor, ownKan, added, closed);
                    int replacement = wall.DrawRinshan();
                    if (replacement == None) { end.Exhaustive = true; end.Reason = "no-rinshan"; break; }
                    player.Hand.Add(replacement); drawIndex = player.Hand.Count - 1; lastLive = false;
                    player.TemporaryFuriten = false;
                    WinningTile win = CheckTsumo(state, wall, actor, replacement, true, false, false);
                    if (win != null)
                    { end.Tsumo = true; end.Winners.Add(actor); end.Scores[actor] = win.TsumoScore; end.WinFace = replacement; end.Reason = "rinshan"; winByRinshan = true; break; }
                }
                if (winByRinshan) break;
                if (end.Winners.Count > 0) break;
                if (end.Abortive || end.Exhaustive) break;

                bool declareRiichi;
                double risk;
                int discardFace = ChooseDiscard(state, wall, actor, drawIndex, drawIndex < 0, out declareRiichi, out risk);
                if (actor == state.FocalSeat && risk >= 0) { state.RiskSum += risk; state.RiskCount++; }
                player.Hand.RemoveAt(player.Hand.IndexOf(discardFace));
                var riverEntry = new RiverEntry { Face = discardFace, Owner = actor, LastDraw = lastLive };
                player.River.Add(riverEntry); player.OwnDiscards.Add(Tiles.Kind(discardFace));
                if (actor == state.FocalSeat && player.Melds.Any(meld => meld.Group.Open)
                    && CalledTenpaiHasNoYakuOuts(state, wall, player))
                {
                    state.CalledNoYakuTenpaiOpportunities++;
                    if (!state.FocalNoYakuRecordedThisHand)
                    { state.CalledNoYakuTenpaiHands++; state.FocalNoYakuRecordedThisHand = true; }
                }
                if (player.FirstDiscard == None) player.FirstDiscard = Tiles.Kind(discardFace);
                player.Nagashi &= IsTerminalOrHonor(discardFace);
                state.TurnNumber++;

                List<int> winners = FindRonWinners(state, wall, actor, discardFace, lastLive ? WinSituation.LastDiscard : WinSituation.None, false);
                if (winners.Count > 0)
                {
                    end.Winners.AddRange(winners); end.Discarder = actor; end.WinFace = discardFace; end.Reason = lastLive ? "houtei" : "ron";
                    SetRonScores(state, wall, end, actor, discardFace, lastLive ? WinSituation.LastDiscard : WinSituation.None, false);
                    break;
                }

                if (declareRiichi) { DeclareRiichi(state, actor, discardFace); riverEntry.Riichi = true; }
                else if (player.Riichi) player.Ippatsu = false;
                player.CallRestrictedKinds = null;
                if (state.PendingDora) { RevealKanDora(wall); state.PendingDora = false; }
                if (wall.FourKanAbortive) { end.Abortive = true; end.Reason = "four-kans"; break; }
                if (state.P.All(p => p.Riichi)) { end.Abortive = true; end.Reason = "four-riichi"; break; }
                if (!state.AnyCall && state.P.All(p => p.River.Count == 1))
                {
                    int[] first = state.P.Select(p => p.FirstDiscard).ToArray();
                    if (first.All(k => k >= 27 && k <= 30) && first.All(k => k == first[0]))
                    { end.Abortive = true; end.Reason = "four-winds"; break; }
                }

                CallClaim claim = FindCall(state, wall, actor, riverEntry);
                if (claim != null)
                {
                    riverEntry.Claimed = true; player.Nagashi = false;
                    foreach (PlayerState candidate in state.P) candidate.Ippatsu = false;
                    state.AnyCall = true;
                    if (claim.Choice.Action == CallActions.Kan)
                    {
                        if (state.PendingDora) { RevealKanDora(wall); state.PendingDora = false; }
                        ApplyOpenKan(state, wall, claim);
                        int replacement = wall.DrawRinshan();
                        if (replacement == None) { end.Exhaustive = true; end.Reason = "no-rinshan"; break; }
                        PlayerState caller = state.P[claim.Caller];
                        caller.Hand.Add(replacement);
                        WinningTile win = CheckTsumo(state, wall, claim.Caller, replacement, true, false, false);
                        if (win != null)
                        { end.Tsumo = true; end.Winners.Add(claim.Caller); end.Scores[claim.Caller] = win.TsumoScore; end.WinFace = replacement; end.Reason = "rinshan"; break; }
                        actor = claim.Caller; pendingDrawIndex = caller.Hand.Count - 1;
                        continue;
                    }
                    ApplyOpenSet(state, wall, claim);
                    actor = claim.Caller; forceDiscardWithoutDraw = true;
                    continue;
                }
                if (!wall.HasLive) { end.Exhaustive = true; end.Reason = "wall"; break; }
                actor = (actor + 1) % Players;
            }
            if (guard > 260) throw new InvalidOperationException("Hand turn guard exceeded.");
            if (end.Reason == null) { end.Exhaustive = true; end.Reason = "guard"; }
            if (end.Exhaustive)
            {
                end.Tenpai = state.P.Select(IsTenpai).ToArray();
                end.DealerTenpai = end.Tenpai[state.Dealer];
            }
            return end;
        }

        private static bool HasNineKinds(List<int> hand)
        {
            var types = new HashSet<int>();
            foreach (int face in hand)
            {
                int kind = Tiles.Kind(face);
                if (kind >= 27 || kind % 9 == 0 || kind % 9 == 8) types.Add(kind);
            }
            return types.Count >= 9;
        }

        private static bool IsTerminalOrHonor(int face)
        {
            int kind = Tiles.Kind(face);
            return kind >= 27 || kind % 9 == 0 || kind % 9 == 8;
        }
    }
}
