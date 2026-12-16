using System;
using System.Collections.Generic;
using System.Linq;

namespace MahjongAssistant
{
    internal static partial class Hanchan
    {
        private static void CheckActionRules()
        {
            var chi = new MatchState(801, 0, DiscardPolicy.Efficiency);
            var chiWall = new Wall(801, 0);
            chi.P[1].Hand.AddRange(new[] { 3, 4, 5, 0, 0, 6, 7, 9, 10, 11, 18, 20, 31 });
            ApplyOpenSet(chi, chiWall, TestClaim(CallActions.Chi, 2, 3, 4));
            RequireAction(chi.P[1].Chi == 1 && chi.P[1].CallRestrictedKinds.SequenceEqual(new[] { 2, 5 })
                && !chi.P[1].CallRestrictedKinds.Contains(Tiles.Kind(FastOpponentDiscard(chi, chiWall, 1, -1, true, false))),
                "chi sets kuikae restrictions on both sides");
            chiWall.Cursor = chiWall.LiveEnd;
            RequireAction(LegalCalls(chi, chiWall, 1, 0, 2) == CallActions.None, "the last discard can only be won on");

            var pon = new MatchState(802, 0, DiscardPolicy.Efficiency);
            var ponWall = new Wall(802, 0);
            pon.P[1].Hand.AddRange(new[] { 27, 27, 27, 0, 1, 2, 5, 6, 7, 9, 12, 18, 20 });
            ApplyOpenSet(pon, ponWall, TestClaim(CallActions.Pon, 27, 27, 27));
            RequireAction(pon.P[1].Pon == 1 && pon.P[1].CallRestrictedKinds.SequenceEqual(new[] { 27 })
                && FastOpponentDiscard(pon, ponWall, 1, -1, true, false) != 27, "pon restricts discarding the called kind");

            var open = new MatchState(803, 0, DiscardPolicy.Efficiency);
            var openWall = new Wall(803, 0);
            open.P[1].Hand.AddRange(new[] { 27, 27, 27, 0, 1, 2, 5, 6, 7, 9, 12, 18, 20 });
            ApplyOpenKan(open, openWall, TestClaim(CallActions.Kan, 27, 27, 27, 27));
            RequireAction(open.P[1].OpenKan == 1 && open.PendingDora && openWall.DoraCount == 1
                && openWall.DrawRinshan() == openWall.Faces[125] && openWall.LiveEnd == 121,
                "open kan uses a replacement and delays its indicator");
            RevealKanDora(openWall);
            RequireAction(openWall.DoraCount == 2, "delayed kan dora can be revealed after a discard");

            var closed = new MatchState(804, 0, DiscardPolicy.Efficiency);
            var closedWall = new Wall(804, 0);
            closed.P[1].Hand.AddRange(new[] { 0, 0, 0, 0, 1, 2, 5, 6, 7, 9, 12, 18, 20, 22 });
            ApplyOwnKan(closed, closedWall, 1, TestChoice(CallActions.Kan, 0, 0, 0, 0), false, true);
            RequireAction(closed.P[1].ClosedKan == 1 && !closed.P[1].Melds[0].Group.Open && closedWall.DoraCount == 2
                && !closed.PendingDora, "closed kan keeps the hand closed and reveals the indicator immediately");

            var added = new MatchState(805, 0, DiscardPolicy.Efficiency);
            var addedWall = new Wall(805, 0);
            added.P[1].Melds.Add(new Meld { Group = new MeldGroup(33, false, true), Faces = new[] { 33, 33, 33 }, From = 0 });
            added.P[1].Hand.AddRange(new[] { 33, 0, 1, 2, 5, 6, 7, 9, 12, 18, 20 });
            ApplyOwnKan(added, addedWall, 1, TestChoice(CallActions.Kan, 33), true, false);
            RequireAction(added.P[1].AddedKan == 1 && added.P[1].Melds.Count == 1 && added.P[1].Melds[0].Group.Size == 4
                && added.PendingDora && addedWall.DoraCount == 1, "added kan extends an open pon and delays its indicator");

            var sharedKans = new Wall(806, 0);
            var singlePlayerKans = new Wall(807, 0);
            for (int kan = 0; kan < 4; kan++)
            {
                sharedKans.AddKan(kan % 2);
                singlePlayerKans.AddKan(0);
            }
            RequireAction(sharedKans.FourKanAbortive && !singlePlayerKans.FourKanAbortive,
                "four-kan abort only applies if more than one player used them");

            CheckMixedOpponentRoles();
        }

        private static void CheckMixedOpponentRoles()
        {
            var evenPatterns = new HashSet<string>();
            var oddPatterns = new HashSet<string>();
            foreach (long seed in new[] { 100L, 102L, 104L, 101L, 103L, 105L })
            {
                var mixed = new MatchState(seed, 2, DiscardPolicy.Selective, "mixed");
                int guarded = Enumerable.Range(0, Players).Where(seat => seat != mixed.FocalSeat)
                    .Count(seat => IsGuardedOpponent(mixed, seat));
                RequireAction(guarded == ((seed & 1) == 0 ? 1 : 2), "mixed profile keeps fast and guarded opponents and alternates the third by seed");
                string pattern = String.Concat(new[] { (mixed.FocalSeat + 3) % 4, (mixed.FocalSeat + 2) % 4, (mixed.FocalSeat + 1) % 4 }
                    .Select(seat => IsGuardedOpponent(mixed, seat) ? 'G' : 'F'));
                if ((seed & 1) == 0) evenPatterns.Add(pattern); else oddPatterns.Add(pattern);
            }
            RequireAction(evenPatterns.Count == 3 && oddPatterns.Count == 3,
                "mixed opponent roles rotate through left, across and right seats");
        }

        private static CallClaim TestClaim(CallActions action, int target, params int[] faces)
        {
            return new CallClaim { Caller = 1, Discard = new RiverEntry { Owner = 0, Face = target }, Choice = TestChoice(action, faces) };
        }

        private static CallChoice TestChoice(CallActions action, params int[] faces)
        {
            return new CallChoice("test", action, faces, 0, null, new Draw[0], null, default(DrawForecast), false, default(AttackValue));
        }

        private static void RequireAction(bool condition, string rule)
        {
            if (!condition) throw new InvalidOperationException("Hanchan action test failed: " + rule);
        }
    }
}
