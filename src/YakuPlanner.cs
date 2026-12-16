using System;
using System.Collections.Generic;
using System.Linq;

namespace MahjongAssistant
{
    internal sealed class YakuRoute
    {
        internal readonly string Name;
        internal readonly int Shanten;
        internal readonly int RequiredHonor;
        internal readonly bool SupportsEarlyCall;

        internal YakuRoute(string name, int shanten, int requiredHonor = -1, bool supportsEarlyCall = false)
        {
            Name = name;
            Shanten = shanten;
            RequiredHonor = requiredHonor;
            SupportsEarlyCall = supportsEarlyCall;
        }
    }

    internal sealed class YakuPlanner
    {
        private sealed class Reservation
        {
            internal string Name;
            internal int RequiredHonor;
            internal int FixedCount;
            internal int[] RequiredKinds;
            internal int[] RequiredCopies;
        }

        private readonly TableReading table;
        private readonly int[] visible;
        private readonly Shanten[] solvers = Enumerable.Range(0, 5).Select(count => new Shanten(count)).ToArray();
        private readonly bool hasYakuhai;
        private readonly bool canTanyao;
        private readonly bool canToitoi;
        private readonly int flushSuits;
        private readonly List<Reservation> reservations = new List<Reservation>();
        private readonly int[] remaining = new int[Tiles.Kinds];

        internal YakuPlanner(TableReading table, int[] visible)
        {
            this.table = table;
            this.visible = visible;
            if (table.Closed || table.FixedGroups == null) return;
            MeldGroup[] groups = table.FixedGroups;
            hasYakuhai = groups.Any(group => !group.Sequence && YakuRules.ValueHonor(table, group.Kind));
            if (hasYakuhai) return;

            int[] fixedKinds = groups.SelectMany(group => group.Kinds).ToArray();
            canTanyao = fixedKinds.All(YakuRules.Simple);
            canToitoi = groups.All(group => !group.Sequence);
            for (int suit = 0; suit < 3; suit++)
            {
                int chosen = suit;
                if (fixedKinds.All(kind => kind >= 27 || kind / 9 == chosen)) flushSuits |= 1 << suit;
            }
            for (int kind = 27; kind < Tiles.Kinds; kind++)
                if (YakuRules.ValueHonor(table, kind)) AddReservation("役牌" + Tiles.Name(kind), false, new[] { kind }, kind);
            for (int rank = 0; rank < 9; rank++)
            {
                var suited = new[] { rank, 9 + rank, 18 + rank };
                if (rank <= 6) AddReservation("三色同顺", true, suited);
                AddReservation("三色同刻", false, suited);
            }
            for (int suit = 0; suit < 3; suit++)
                AddReservation("一气通贯", true, new[] { 9 * suit, 9 * suit + 3, 9 * suit + 6 });
        }

        internal YakuRoute Find(int[] counts, int shape, Draw[] waits)
        {
            if (table.Closed) return new YakuRoute("门前", shape);
            if (table.FixedGroups == null) return null;
            if (shape == 0 && waits != null)
            {
                Draw winning = waits.FirstOrDefault(draw => draw.Win != null && draw.Win.HasYaku);
                if (winning != null) return new YakuRoute(winning.Win.Ron ?? winning.Win.Tsumo, 0);
            }

            int floor = Math.Max(shape, shape == 0 && waits != null && waits.Length > 0 ? 1 : 0);
            YakuRoute best = null;
            if (hasYakuhai) return new YakuRoute("役牌", Math.Max(0, shape), supportsEarlyCall: true);

            bool supportsCall = false;
            int heldCount = counts.Sum();
            if (canTanyao)
            {
                int distance = Filtered(counts, YakuRules.Simple);
                supportsCall = shape <= 2 && distance <= shape && heldCount - remaining.Sum() <= 2;
                Consider(ref best, "断幺九", distance, floor);
            }

            for (int suit = 0; suit < 3; suit++)
            {
                int chosen = suit;
                if ((flushSuits & (1 << suit)) != 0)
                {
                    int distance = Filtered(counts, kind => kind >= 27 || kind / 9 == chosen);
                    supportsCall |= shape <= 2 && distance <= shape && heldCount - remaining.Sum() <= 2;
                    Consider(ref best, "混一色", distance, floor);
                }
            }
            if (canToitoi)
            {
                int distance = Triplets(counts);
                supportsCall |= shape <= 2 && distance <= shape;
                Consider(ref best, "对对和", distance, floor);
            }
            foreach (Reservation plan in reservations)
            {
                int distance = Reserve(counts, plan);
                bool hasRequiredGroups = plan.RequiredKinds.Length == 0;
                bool liveHonorPair = plan.RequiredHonor >= 0 && counts[plan.RequiredHonor] >= 2;
                supportsCall |= distance <= shape && (hasRequiredGroups || (shape <= 2 && liveHonorPair));
                Consider(ref best, plan.Name, distance, floor, plan.RequiredHonor);
            }
            return best == null || !supportsCall ? best : new YakuRoute(best.Name, best.Shanten, best.RequiredHonor, true);
        }

        private static void Consider(ref YakuRoute best, string name, int distance, int floor, int requiredHonor = -1)
        {
            if (distance == Int32.MaxValue) return;
            distance = Math.Max(floor, distance);
            if (best == null || distance < best.Shanten) best = new YakuRoute(name, distance, requiredHonor);
        }

        private int Filtered(int[] counts, Func<int, bool> allowed)
        {
            for (int kind = 0; kind < Tiles.Kinds; kind++) remaining[kind] = allowed(kind) ? counts[kind] : 0;
            return solvers[table.MeldCount].Calculate(remaining);
        }

        private int Triplets(int[] counts)
        {
            int needed = 4 - table.MeldCount;
            int best = Int32.MaxValue;
            int[] ordered = Enumerable.Range(0, Tiles.Kinds).Where(kind => Available(counts, kind) >= 3)
                .OrderByDescending(kind => counts[kind]).ToArray();
            for (int pair = 0; pair < Tiles.Kinds; pair++)
            {
                if (Available(counts, pair) < 2) continue;
                int[] triplets = ordered.Where(kind => kind != pair).Take(needed).ToArray();
                if (triplets.Length < needed) continue;
                int keep = Math.Min(2, counts[pair]) + triplets.Sum(kind => Math.Min(3, counts[kind]));
                best = Math.Min(best, 3 * needed + 1 - keep);
            }
            return best;
        }

        private void AddReservation(string name, bool sequence, int[] requiredGroups, int requiredHonor = -1)
        {
            int[] needed = requiredGroups.Where(kind => !table.FixedGroups.Any(group => group.Sequence == sequence && group.Kind == kind)).ToArray();
            int fixedCount = table.MeldCount + needed.Length;
            if (fixedCount > 4) return;
            var reserved = new int[Tiles.Kinds];
            foreach (int kind in needed)
            {
                if (sequence) { reserved[kind]++; reserved[kind + 1]++; reserved[kind + 2]++; }
                else reserved[kind] += 3;
            }

            int[] kinds = Enumerable.Range(0, Tiles.Kinds).Where(kind => reserved[kind] > 0).ToArray();
            reservations.Add(new Reservation { Name = name, RequiredHonor = requiredHonor, FixedCount = fixedCount,
                RequiredKinds = kinds, RequiredCopies = kinds.Select(kind => reserved[kind]).ToArray() });
        }

        private int Reserve(int[] counts, Reservation plan)
        {
            if (plan.RequiredKinds.Length == 0) return solvers[plan.FixedCount].Calculate(counts);
            Array.Copy(counts, remaining, Tiles.Kinds);
            int missing = 0;
            for (int i = 0; i < plan.RequiredKinds.Length; i++)
            {
                int kind = plan.RequiredKinds[i];
                int required = plan.RequiredCopies[i];
                if (required > Available(counts, kind)) return Int32.MaxValue;
                remaining[kind] = Math.Max(0, counts[kind] - required);
                missing += Math.Max(0, required - counts[kind]);
            }
            return solvers[plan.FixedCount].Calculate(remaining) + missing;
        }

        private int Available(int[] counts, int kind) { return counts[kind] + Math.Max(0, 4 - visible[kind]); }
    }
}
