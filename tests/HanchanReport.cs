using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace MahjongAssistant
{
    internal static class HanchanReport
    {
        private const int BootstrapSamples = 4000;
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        private struct Totals
        {
            internal int Matches, Hands, Place, First, Last, Points, Wins, DealIns;

            internal void Add(Hanchan.MatchResult match)
            {
                Matches++;
                Hands += match.Hands;
                Place += match.Place;
                First += match.Place == 1 ? 1 : 0;
                Last += match.Place == 4 ? 1 : 0;
                Points += match.Score - 25000;
                Wins += match.Wins;
                DealIns += match.DealIns;
            }

            internal void Add(Totals group)
            {
                Matches += group.Matches;
                Hands += group.Hands;
                Place += group.Place;
                First += group.First;
                Last += group.Last;
                Points += group.Points;
                Wins += group.Wins;
                DealIns += group.DealIns;
            }

            internal double AveragePlace { get { return (double)Place / Matches; } }
            internal double FirstRate { get { return (double)First / Matches; } }
            internal double LastRate { get { return (double)Last / Matches; } }
            internal double WinRate { get { return (double)Wins / Hands; } }
            internal double DealInRate { get { return (double)DealIns / Hands; } }
            internal double AveragePoints { get { return (double)Points / Matches; } }
        }

        internal static void Write(string directory, IList<Hanchan.MatchResult> results, int seeds, TimeSpan elapsed,
            string opponentProfile = "fixed public-information opponents")
        {
            string[] policies = results.Select(match => match.Policy).Distinct().ToArray();
            long[] wallSeeds = results.Select(match => match.Seed).Distinct().OrderBy(seed => seed).ToArray();
            if (seeds <= 0 || wallSeeds.Length != seeds || policies.Length == 0)
                throw new InvalidOperationException("The report needs a complete paired set of wall seeds.");

            var index = results.ToLookup(match => Tuple.Create(match.Policy, match.Seed));
            var grouped = new Dictionary<string, Totals[]>();
            foreach (string policy in policies)
            {
                var blocks = new Totals[seeds];
                for (int i = 0; i < wallSeeds.Length; i++)
                {
                    Hanchan.MatchResult[] block = index[Tuple.Create(policy, wallSeeds[i])].OrderBy(match => match.Seat).ToArray();
                    if (!block.Select(match => match.Seat).SequenceEqual(new[] { 0, 1, 2, 3 })
                        || block.Any(match => match.Place < 1 || match.Place > 4 || match.Hands < 1
                            || match.Wins < 0 || match.Wins > match.Hands || match.DealIns < 0 || match.DealIns > match.Hands))
                        throw new InvalidOperationException("Incomplete rotation or invalid result for " + policy + " seed " + wallSeeds[i]);
                    foreach (Hanchan.MatchResult match in block) blocks[i].Add(match);
                }
                grouped.Add(policy, blocks);
            }

            var summary = new StringBuilder();
            Add(summary, "Four-player Mahjong Soul {0}. Seeds {1} to {2}, {3} wall seeds, four seats, {4} matches, {5:N1}s.",
                results.Select(match => match.Format).Distinct().Single(), wallSeeds[0], wallSeeds[wallSeeds.Length - 1], seeds, results.Count, elapsed.TotalSeconds);
            Add(summary, "Opponents: {0}.", opponentProfile);
            Add(summary, "Each wall seed fixes a wall stream indexed by the hand played, including dealer repeats. Strategies share that stream and starting seat.");
            Add(summary, "Win and deal-in rates use focal-player wins and deal-ins divided by all hands played. A multi-ron deal-in is counted once.");
            Add(summary, "Policy, Matches, Hands, Avg place, First %, Fourth %, Win %, Deal-in %, Avg net points");
            foreach (string policy in policies)
            {
                Totals value = Combine(grouped[policy]);
                Add(summary, "{0}, {1}, {2}, {3:F4}, {4:F2}, {5:F2}, {6:F2}, {7:F2}, {8:F1}", policy,
                    value.Matches, value.Hands, value.AveragePlace, 100 * value.FirstRate, 100 * value.LastRate,
                    100 * value.WinRate, 100 * value.DealInRate, value.AveragePoints);
            }

            string reference = grouped.ContainsKey("UnifiedLate") ? "UnifiedLate" : policies[0];
            Add(summary, "Paired differences use a seed-cluster bootstrap (all four seats kept together, {0} replicates, percentile 95% interval).", BootstrapSamples);
            foreach (string policy in policies)
            {
                if (policy == reference) continue;
                AppendComparison(summary, reference, policy, grouped[reference], grouped[policy]);
                if (reference != "Selective" && policy != "Selective" && grouped.ContainsKey("Selective"))
                    AppendComparison(summary, "Selective", policy, grouped["Selective"], grouped[policy]);
            }

            Add(summary, "Focal-player call counts: Policy, Chi, Pon, Open kan, Closed kan, Added kan. Last columns count all hands in the played matches.");
            Add(summary, "Policy, Chi, Pon, Open kan, Closed kan, Added kan, Table abortive draws, Table nagashi, West hands");
            foreach (string policy in policies)
            {
                var rows = results.Where(match => match.Policy == policy).ToArray();
                Add(summary, "{0}, {1}, {2}, {3}, {4}, {5}, {6}, {7}, {8}", policy,
                    rows.Sum(match => match.Chi), rows.Sum(match => match.Pon), rows.Sum(match => match.OpenKan),
                    rows.Sum(match => match.ClosedKan), rows.Sum(match => match.AddedKan), rows.Sum(match => match.Abortives),
                    rows.Sum(match => match.Nagashi), rows.Sum(match => match.WestHands));
            }
            Add(summary, "Policy, called tenpai opportunities with zero publicly available yaku-winning copies, affected hands");
            foreach (string policy in policies)
            {
                var rows = results.Where(match => match.Policy == policy).ToArray();
                Add(summary, "{0}, {1}, {2}", policy, rows.Sum(match => match.CalledNoYakuTenpaiOpportunities),
                    rows.Sum(match => match.CalledNoYakuTenpaiHands));
            }
            Directory.CreateDirectory(directory);
            string csv = Path.Combine(directory, "runs.csv");
            WriteMatches(csv, results);
            File.WriteAllText(Path.Combine(directory, "summary.txt"), summary.ToString(), new UTF8Encoding(false));
            Console.Write(summary.ToString());
            Console.WriteLine("CSV: " + csv);
        }

        private static void AppendComparison(StringBuilder summary, string reference, string policy, Totals[] baseline, Totals[] candidate)
        {
            double[] observed = Differences(Combine(baseline), Combine(candidate));
            var samples = observed.Select(value => new double[BootstrapSamples]).ToArray();
            var random = new Random(591027);
            for (int replicate = 0; replicate < BootstrapSamples; replicate++)
            {
                var left = new Totals();
                var right = new Totals();
                for (int draw = 0; draw < baseline.Length; draw++)
                {
                    int i = random.Next(baseline.Length);
                    left.Add(baseline[i]);
                    right.Add(candidate[i]);
                }
                double[] changes = Differences(left, right);
                for (int i = 0; i < changes.Length; i++) samples[i][replicate] = changes[i];
            }
            Add(summary, "{0} minus {1}:", policy, reference);
            string[] names = { "Average place", "First rate (pp)", "Fourth rate (pp)", "Win rate (pp)", "Deal-in rate (pp)", "Net points per match" };
            for (int i = 0; i < observed.Length; i++)
            {
                Array.Sort(samples[i]);
                Add(summary, "  {0}: {1:+0.000;-0.000;0.000} [{2:+0.000;-0.000;0.000}, {3:+0.000;-0.000;0.000}]",
                    names[i], observed[i], samples[i][(int)(.025 * BootstrapSamples)], samples[i][(int)(.975 * BootstrapSamples) - 1]);
            }
        }

        private static Totals Combine(Totals[] values)
        {
            var result = new Totals();
            foreach (Totals value in values) result.Add(value);
            return result;
        }

        private static double[] Differences(Totals reference, Totals value)
        {
            return new[] { value.AveragePlace - reference.AveragePlace, 100 * (value.FirstRate - reference.FirstRate),
                100 * (value.LastRate - reference.LastRate), 100 * (value.WinRate - reference.WinRate),
                100 * (value.DealInRate - reference.DealInRate), value.AveragePoints - reference.AveragePoints };
        }

        private static void WriteMatches(string path, IEnumerable<Hanchan.MatchResult> results)
        {
            var csv = new StringBuilder("seed,seat,format,policy,place,final_score,hands,wins,deal_ins,calls,kans,chi,pon,open_kan,closed_kan,added_kan,abortive_draws,nagashi,west_hands,called_no_yaku_tenpai_opportunities,called_no_yaku_tenpai_hands\r\n");
            foreach (Hanchan.MatchResult match in results.OrderBy(row => row.Seed).ThenBy(row => row.Seat).ThenBy(row => row.Policy))
            {
                csv.AppendFormat(Invariant, "{0},{1},{2},{3},{4},{5},{6},{7},{8},{9},{10},{11},{12},{13},{14},{15},{16},{17},{18},{19},{20}\r\n",
                    match.Seed, match.Seat, match.Format, match.Policy, match.Place, match.Score, match.Hands, match.Wins, match.DealIns,
                    match.Calls, match.Kans, match.Chi, match.Pon, match.OpenKan, match.ClosedKan, match.AddedKan,
                    match.Abortives, match.Nagashi, match.WestHands, match.CalledNoYakuTenpaiOpportunities,
                    match.CalledNoYakuTenpaiHands);
            }
            File.WriteAllText(path, csv.ToString(), new UTF8Encoding(false));
        }

        private static void Add(StringBuilder text, string format, params object[] arguments)
        {
            text.AppendFormat(Invariant, format, arguments).AppendLine();
        }
    }
}
