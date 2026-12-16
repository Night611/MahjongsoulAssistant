using System.Linq;

namespace MahjongAssistant
{
    internal sealed class MatchLengthTracker
    {
        private MatchLength pending;
        private MatchLength lastKnown;
        private int missedFrames;
        private bool previousFrameAtOpening;
        private bool playedPastOpening;

        internal MatchLength Length { get; private set; }

        internal bool Accept(TableReading table, MatchLength observed)
        {
            MatchPosition position = table == null ? null : table.Match;
            bool atOpening = position != null && position.ScheduledHand == 0 && position.HonbaKnown && position.Honba == 0
                && position.Deposits == 0 && position.Scores.All(score => score == 25000);
            bool pastOpening = position != null && (position.ScheduledHand > 0 || position.Honba > 0);
            bool newMatch = playedPastOpening && previousFrameAtOpening && atOpening;
            previousFrameAtOpening = atOpening;
            if (newMatch) Length = lastKnown = MatchLength.Unknown;

            if (observed == MatchLength.Unknown)
            {
                if (missedFrames < 4 && ++missedFrames == 4) Length = MatchLength.Unknown;
            }
            else
            {
                missedFrames = 0;
                if (observed == pending)
                {
                    newMatch |= lastKnown != MatchLength.Unknown && observed != lastKnown;
                    Length = lastKnown = observed;
                }
            }

            pending = observed;
            playedPastOpening = pastOpening || (!newMatch && playedPastOpening);
            return newMatch;
        }
    }

    internal sealed class TurnTracker
    {
        private TableReading pending;
        private TableReading confirmed;
        private TableReading publishedDiscard;
        private int unreadableFrames;

        internal bool CanAct { get { return confirmed != null && (confirmed.CanDiscard || confirmed.Offer != null); } }
        internal bool NeedsConfirmation { get; private set; }

        internal void Reset()
        {
            pending = confirmed = publishedDiscard = null;
            unreadableFrames = 0;
            NeedsConfirmation = false;
        }

        internal Advice Accept(TableReading table, DiscardPolicy policy = DiscardStrategy.Default)
        {
            if (table == null)
            {
                pending = null;
                NeedsConfirmation = false;
                // A gap can hide the entire wait between draws. Late in a hand the
                // third river row and wall count may not establish that a turn passed.
                if (confirmed != null && ++unreadableFrames >= 3) Reset();
                return null;
            }
            unreadableFrames = 0;
            TableReading previous = pending;
            pending = table;
            NeedsConfirmation = previous == null || (table.MeldCount == 0 && previous.DrawIndex != table.DrawIndex)
                || previous.MeldCount != table.MeldCount || !previous.Hand.SequenceEqual(table.Hand)
                || !CallOffer.Same(previous.Offer, table.Offer) || DifferentRound(previous, table);
            if (NeedsConfirmation) return null;

            TableReading before = confirmed;
            TableReading lastAction = publishedDiscard ?? before;
            bool wallReset = NewWall(lastAction, previous, table);
            if (wallReset || DifferentRound(lastAction, table))
            {
                if (!wallReset && !DifferentRound(lastAction, previous)) return null;
                // A new hand can appear directly on a draw before the score display is readable.
                before = null;
                publishedDiscard = null;
            }
            if (table.Offer != null)
            {
                if (before != null && before.Offer != null && before.Hand.SequenceEqual(table.Hand))
                {
                    if (CallOffer.Same(before.Offer, table.Offer) && !ResolvedMatchLength(before, table)
                        && !RecoveredMatch(before, previous, table) && !RecoveredMelds(before, previous, table)
                        && !RecoveredOpponentMelds(before, previous, table)) return null;
                    // The glowing marker can fade during a prompt. Keep the verified target while the buttons stay visible.
                    if (before.Offer.Actions == table.Offer.Actions && before.Offer.OtherButtons == table.Offer.OtherButtons
                        && before.Offer.Target != null && table.Offer.Target == null) return null;
                }
                confirmed = table;
                if (!table.CanDiscard) publishedDiscard = null;
                return new Advice(table, policy: policy);
            }
            confirmed = table;
            bool newGroup = before != null && table.MeldCount > before.MeldCount;
            bool addedKan = before != null && table.MeldCount > 0 && table.MeldCount == before.MeldCount
                && table.MeldTiles.Length == before.MeldTiles.Length + 1 && table.Indicators.Length > before.Indicators.Length;
            bool calledForDiscard = newGroup && table.MeldTiles.Length == before.MeldTiles.Length + 3
                && table.Indicators.Length == before.Indicators.Length;
            if (!table.CanDiscard) publishedDiscard = null;

            // A new indicator and changed hand can confirm a replacement draw even if the kan animation hid the gap.
            bool replacementDraw = table.CanDiscard && publishedDiscard != null && table.MeldCount > 0
                && table.Indicators.Length > publishedDiscard.Indicators.Length && !table.Hand.SequenceEqual(publishedDiscard.Hand);
            bool newDiscard = table.CanDiscard && (publishedDiscard == null || replacementDraw || ResolvedMatchLength(publishedDiscard, table)
                || RecoveredMatch(publishedDiscard, previous, table) || RecoveredMelds(publishedDiscard, previous, table)
                || RecoveredOpponentMelds(publishedDiscard, previous, table)
                || AdvancedDraw(publishedDiscard, previous, table));
            bool promptClosed = before != null && before.Offer != null;
            bool callBecameReadable = table.CanDiscard && table.DrawIndex < 0 && table.MeldCount > 0
                && publishedDiscard != null && publishedDiscard.CallRestrictedKinds == null && table.CallRestrictedKinds != null
                && publishedDiscard.MeldCount == table.MeldCount && publishedDiscard.Hand.SequenceEqual(table.Hand);
            if (!newGroup && !addedKan && !newDiscard && !promptClosed && !callBecameReadable) return null;

            var advice = new Advice(table, calledForDiscard, policy);
            if (table.CanDiscard) publishedDiscard = table;
            return advice;
        }

        private static bool AdvancedDraw(TableReading issued, TableReading previous, TableReading current)
        {
            if (current.DrawIndex < 0) return false;
            // Dropping frames can skip the 13-tile interval between two draws.
            int discarded = issued.River.Count(tile => tile.Seat == Seat.Self);
            bool riverAdvanced = previous.River.Count(tile => tile.Seat == Seat.Self) > discarded
                && current.River.Count(tile => tile.Seat == Seat.Self) > discarded;
            if (riverAdvanced && (issued.Remaining < 0 || current.Remaining < 0 || current.Remaining < issued.Remaining)) return true;
            // A called discard can disappear from the river.
            return current.Remaining >= 0 && previous.Remaining == current.Remaining && issued.Remaining - current.Remaining >= 2
                && !issued.Hand.SequenceEqual(current.Hand);
        }

        private static bool RecoveredMatch(TableReading issued, TableReading previous, TableReading current)
        {
            return issued.Match == null && previous.Match != null && current.Match != null
                && previous.Match.ScheduledHand == current.Match.ScheduledHand
                && previous.Match.Honba == current.Match.Honba
                && previous.Match.DealerSeatIndex == current.Match.DealerSeatIndex
                && previous.Match.Scores.SequenceEqual(current.Match.Scores);
        }

        private static bool RecoveredMelds(TableReading issued, TableReading previous, TableReading current)
        {
            return issued.FixedGroups == null && issued.MeldCount == current.MeldCount
                && issued.Hand.SequenceEqual(current.Hand) && previous.DrawIndex == current.DrawIndex
                && previous.FixedGroups != null && current.FixedGroups != null && previous.MeldTiles.SequenceEqual(current.MeldTiles)
                && (!current.CanDiscard || current.DrawIndex >= 0 || (previous.CallRestrictedKinds != null
                    && current.CallRestrictedKinds != null && previous.CallRestrictedKinds.SequenceEqual(current.CallRestrictedKinds)));
        }

        private static bool RecoveredOpponentMelds(TableReading issued, TableReading previous, TableReading current)
        {
            if (!issued.Hand.SequenceEqual(current.Hand)) return false;
            int oldTiles = 0, newTiles = 0;
            for (int seat = 0; seat < current.OpponentMelds.Length; seat++)
            {
                VisibleMeld[] before = issued.OpponentMelds[seat], pending = previous.OpponentMelds[seat], now = current.OpponentMelds[seat];
                if (pending.Length != now.Length) return false;
                for (int group = 0; group < now.Length; group++)
                    if (pending[group].Shape.Open != now[group].Shape.Open || !pending[group].Faces.SequenceEqual(now[group].Faces)) return false;
                oldTiles += before.Sum(group => group.Shape.Size);
                newTiles += now.Sum(group => group.Shape.Size);
            }
            return newTiles > oldTiles;
        }

        private static bool NewWall(TableReading issued, TableReading previous, TableReading current)
        {
            return issued != null && issued.Remaining >= 0 && current.Remaining >= 55
                && previous.Remaining == current.Remaining && current.Remaining - issued.Remaining >= 12
                && !issued.Hand.SequenceEqual(current.Hand);
        }

        private static bool DifferentRound(TableReading first, TableReading second)
        {
            return first != null && first.Match != null && second.Match != null
                && (first.Match.ScheduledHand != second.Match.ScheduledHand || (first.Match.HonbaKnown && second.Match.HonbaKnown
                    && first.Match.Honba != second.Match.Honba));
        }

        private static bool ResolvedMatchLength(TableReading first, TableReading second)
        {
            return first.Match != null && second.Match != null && first.Match.Length == MatchLength.Unknown
                && second.Match.Length != MatchLength.Unknown && !DifferentRound(first, second);
        }
    }
}
