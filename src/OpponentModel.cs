using System;
using System.Linq;

namespace MahjongAssistant
{
    internal sealed class OpponentModel
    {
        private const double DangerousRonReduction = .68;
        private readonly double[] folding = new double[3];
        private readonly ulong[] safeAgainstThreat = new ulong[3];
        private readonly ulong[] passedAfterRiichi = new ulong[3];
        private readonly bool hasOpponentRiichi;
        private readonly double foldedOpponents;

        internal OpponentModel(TableReading table)
        {
            hasOpponentRiichi = table.RiichiSeats.Skip(1).Any(ready => ready);
            if (!table.RiichiSeats.Any(ready => ready)) return;

            RiverTile[][] rivers = Enumerable.Range(0, 4).Select(seat => OrderedRiver(table, (Seat)seat)).ToArray();
            int calls = table.MeldCount + table.OpponentMeldCounts.Sum();
            for (int readySeat = 0; readySeat < 4; readySeat++)
            {
                if (!table.RiichiSeats[readySeat]) continue;
                RiverTile[] threat = rivers[readySeat];
                int declaration = Array.FindIndex(threat, tile => tile.Sideways);
                if (declaration < 0 || threat.Count(tile => tile.Sideways) != 1) continue;
                ulong safe = 0;
                for (int i = 0; i <= declaration; i++) safe |= TileBit(threat[i].Face);

                // One call can skip a turn. The visible slot also accounts for unread tiles before the declaration.
                RiverTile marker = threat[declaration];
                int discardNumber = marker.BoundsInRiver.IsEmpty ? declaration : Math.Max(declaration, VisibleSlot(marker));
                int afterDeclaration = discardNumber + calls + 1;
                if (!marker.BoundsInRiver.IsEmpty) afterDeclaration++;
                for (int seat = 0; seat < 4; seat++)
                {
                    if (seat == readySeat) continue;
                    RiverTile[] discards = rivers[seat];
                    // The offered discard may still be awaiting calls or ron.
                    int passed = discards.Length - (!table.CanDiscard || table.Offer != null ? 1 : 0);
                    if (readySeat != 0)
                        for (int i = afterDeclaration; i < passed; i++)
                            passedAfterRiichi[readySeat - 1] |= TileBit(discards[i].Face);

                    if (seat == 0 || table.RiichiSeats[seat]) continue;
                    int streak = 0;
                    for (int i = discards.Length - 1; i >= afterDeclaration && streak < 4; i--)
                    {
                        if ((safe & TileBit(discards[i].Face)) == 0) break;
                        streak++;
                    }
                    if (streak < 2) continue;
                    folding[seat - 1] = Math.Max(folding[seat - 1], .42 + .17 * (streak - 2));
                    safeAgainstThreat[seat - 1] |= safe;
                }
            }
            foldedOpponents = folding.Sum();
        }

        internal double Folding(int opponent) { return folding[opponent]; }

        internal bool PassedRiichi(int opponent, int face)
        {
            return (passedAfterRiichi[opponent] & TileBit(face)) != 0;
        }

        internal DiscardRisk RiskAgainst(DiscardOption option, int opponent)
        {
            if (option == null) return default(DiscardRisk);
            DiscardRisk risk = option.ByOpponent[opponent].Risk;
            // The reconstructed order can be wrong when a river tile was missed. Preserve residual risk.
            double scale = PassedRiichi(opponent, option.Face) ? .19 : 1 - .65 * folding[opponent];
            return new DiscardRisk(risk.Probability * scale, risk.ExpectedLoss * scale);
        }

        internal DiscardRisk Risk(DiscardOption option)
        {
            if (option == null) return default(DiscardRisk);
            double passes = 1, loss = 0;
            for (int opponent = 0; opponent < folding.Length; opponent++)
            {
                DiscardRisk risk = RiskAgainst(option, opponent);
                passes *= 1 - risk.Probability;
                loss += risk.ExpectedLoss;
            }
            return new DiscardRisk(1 - passes, loss);
        }

        internal double Score(AttackValue attack, DiscardOption discard, Draw[] draws, bool furiten, int shanten, DiscardPolicy policy)
        {
            return ExpectedPoints(attack, draws, furiten, shanten) + .25 * attack.ProgressValue
                - RiskWeight(attack, shanten, policy) * Risk(discard).ExpectedLoss;
        }

        internal double RiskWeight(AttackValue attack, int shanten, DiscardPolicy policy)
        {
            bool guard = policy == DiscardPolicy.OpponentGuard;
            double riskWeight = attack.UnderThreat ? .80 : .45;
            if (hasOpponentRiichi)
            {
                double extra = guard ? .40 + .24 * foldedOpponents : .16 + .19 * foldedOpponents;
                if (policy == DiscardPolicy.OpponentTempo && shanten <= 1) extra = .045 + .075 * foldedOpponents;
                riskWeight += shanten == 0 && attack.Payout >= 3900 ? .55 * extra : extra;
            }
            else if (guard && attack.UnderThreat) riskWeight += .12;

            return riskWeight;
        }

        internal double ExpectedPoints(AttackValue attack, Draw[] draws, bool furiten, int shanten)
        {
            if (foldedOpponents == 0 || attack.ExpectedPoints <= 0 || furiten) return attack.ExpectedPoints;
            return attack.ExpectedPoints * (shanten == 0 ? RonAvailability(draws, attack.IncludesRiichi) : 1 - .075 * foldedOpponents);
        }

        internal bool WorthTradingProgress(DiscardOption option, DiscardOption current, DiscardPolicy policy)
        {
            if (!hasOpponentRiichi || option.Shanten > current.Shanten + 1) return false;
            if (policy == DiscardPolicy.OpponentTempo && current.Shanten <= 1) return false;
            double currentRisk = Risk(current).Probability;
            double saved = currentRisk - Risk(option).Probability;
            if (current.Shanten > 0) return currentRisk >= .072 && saved >= .039;
            return policy == DiscardPolicy.OpponentGuard && current.Attack.Payout < 3900 && currentRisk >= .13 && saved >= .083;
        }

        private double RonAvailability(Draw[] draws, bool riichi)
        {
            double weight = 0, reduction = 0;
            foreach (Draw draw in draws)
            {
                WinningTile value = riichi ? draw.DeclaredWin ?? draw.Win : draw.Win;
                if (value == null) continue;
                if (value.TsumoScore != null) weight += draw.Unseen;
                if (value.RonScore == null) continue;
                weight += 1.1 * draw.Unseen;
                for (int opponent = 0; opponent < folding.Length; opponent++)
                    if ((safeAgainstThreat[opponent] & (1UL << draw.Kind)) == 0)
                        reduction += folding[opponent] * DangerousRonReduction * 1.1 / 3 * draw.Unseen;
            }
            return weight > 0 ? 1 - reduction / weight : 1;
        }

        internal double RonWeight(int opponent, int kind)
        {
            return (safeAgainstThreat[opponent] & (1UL << kind)) == 0 ? 1 - folding[opponent] * DangerousRonReduction : 1;
        }

        private static ulong TileBit(int face) { return 1UL << Tiles.Kind(face); }

        private static RiverTile[] OrderedRiver(TableReading table, Seat seat)
        {
            return table.River.Where(tile => tile.Seat == seat)
                .OrderBy(tile => tile.RiverRow).ThenBy(tile => tile.BoundsInRiver.X).ToArray();
        }

        private static int VisibleSlot(RiverTile tile)
        {
            int column = (int)Math.Round((tile.BoundsInRiver.X - 10) / 46.0);
            return tile.RiverRow * 6 + Math.Max(0, Math.Min(5, column));
        }
    }
}
