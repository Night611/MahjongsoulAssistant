using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace MahjongAssistant
{
    // Closed-hand, single East hand simulator. Only the focal player uses Advice;
    // opponents use a cheap shanten/ukeire policy and cannot inspect hidden tiles.
    internal static class Simulate
    {
        private sealed class Player
        {
            internal readonly List<int> Hand = new List<int>();
            internal readonly List<int> River = new List<int>();
            internal readonly HashSet<int> OwnKindsDiscarded = new HashSet<int>();
            internal bool Riichi;
            internal int Score = 25000;
            internal int RiichiSticks;
        }

        private sealed class Result
        {
            internal long Seed;
            internal int Seat;
            internal string Policy;
            internal int Delta;
            internal string Outcome;
            internal bool Ron;
            internal bool Tsumo;
            internal bool Win;
            internal bool DealIn;
            internal int Turns;
            internal double MeanRisk;
            internal double Brier;
            internal int RiskN;
            internal double[] RiskProbabilities;
            internal bool[] RiskHits;
        }

        private static readonly int[] Rotations = { 0, 1, 2, 3 };
        private static int Main(string[] args)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            try
            {
                string root = args.Length > 0 ? args[0] : Directory.GetCurrentDirectory();
                int count = args.Length > 1 ? Int32.Parse(args[1], CultureInfo.InvariantCulture) : 4;
                long firstSeed = args.Length > 2 ? Int64.Parse(args[2], CultureInfo.InvariantCulture) : 20261211;
                var policies = args.Length > 3
                    ? args[3].Split(',').Select(name => (DiscardPolicy)Enum.Parse(typeof(DiscardPolicy), name, true)).ToArray()
                    : new[] { DiscardPolicy.Efficiency, DiscardPolicy.Value, DiscardPolicy.Aggressive,
                        DiscardPolicy.Balanced, DiscardPolicy.Cautious };
                string runName = args.Length > 4 ? args[4] : "round1";
                string outputDir = Path.Combine(root, "build", "simulation", runName);
                Directory.CreateDirectory(outputDir);
                var watch = Stopwatch.StartNew();
                var results = new Result[count * policies.Length * Rotations.Length];
                int completed = 0;
                Parallel.For(0, count, i =>
                {
                    long seed = firstSeed + i;
                    int offset = i * policies.Length * Rotations.Length;
                    var caches = Rotations.ToDictionary(seat => seat, seat => new Dictionary<string, Advice>());
                    for (int p = 0; p < policies.Length; p++)
                        for (int s = 0; s < Rotations.Length; s++)
                            results[offset + p * Rotations.Length + s] = Play(seed, Rotations[s], policies[p], caches[Rotations[s]]);
                    int done = System.Threading.Interlocked.Increment(ref completed);
                    if (done % 10 == 0) Console.WriteLine("seeds " + done + "/" + count + " elapsed " + watch.Elapsed);
                });
                string file = Path.Combine(outputDir, "runs.csv");
                File.WriteAllText(file, ToCsv(results), new UTF8Encoding(false));
                WriteRiskBins(outputDir, results);
                string summary = Summarize(results, count);
                File.WriteAllText(Path.Combine(outputDir, "summary.txt"), summary, new UTF8Encoding(false));
                Console.WriteLine(summary);
                Console.WriteLine("CSV: " + file);
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }

        private static Result Play(long seed, int focalSeat, DiscardPolicy policy, Dictionary<string, Advice> adviceCache)
        {
            var random = new Random(unchecked((int)(seed * 397)));
            var wall = Enumerable.Range(0, 34).SelectMany(k => Enumerable.Repeat(k, 4)).ToList();
            // Three red fives; face IDs 34, 35, 36 map to ordinary five kinds.
            wall.Remove(4); wall.Add(34); wall.Remove(13); wall.Add(35); wall.Remove(22); wall.Add(36);
            for (int i = wall.Count - 1; i > 0; i--) { int j = random.Next(i + 1); int t = wall[i]; wall[i] = wall[j]; wall[j] = t; }
            var players = Enumerable.Range(0, 4).Select(_ => new Player()).ToArray();
            int cursor = 0;
            for (int round = 0; round < 3; round++) for (int p = 0; p < 4; p++)
                for (int tile = 0; tile < 4; tile++) players[p].Hand.Add(wall[cursor++]);
            for (int p = 0; p < 4; p++) players[p].Hand.Add(wall[cursor++]);
            const int dealer = 0;
            int focalStart = players[focalSeat].Score;
            var indicators = new[] { wall[wall.Count - 1] };
            int turns = 0, riskN = 0; double riskSum = 0, brierSum = 0;
            var riskProbabilities = new List<double>(); var riskHits = new List<bool>();
            string outcome = "exhaustive"; bool ron = false, dealIn = false;
            while (cursor < wall.Count - 14 && turns < 70)
            {
                int actor = turns % 4;
                Player player = players[actor];
                player.Hand.Add(wall[cursor++]);
                int drawIndex = player.Hand.Count - 1;
                int discard;
                double chosenRisk = -1;
                int seatWind = SeatWind(actor);
                WinningTile selfWin = CheckTsumo(player, indicators, seatWind);
                if (selfWin != null && selfWin.TsumoScore != null)
                {
                    for (int other = 0; other < 4; other++) if (other != actor)
                    {
                        int amount = TsumoPayment(selfWin, actor == dealer, other == dealer);
                        players[other].Score -= amount; player.Score += amount;
                    }
                    int pot = players.Sum(p => p.RiichiSticks);
                    player.Score += pot * 1000;
                    foreach (Player p in players) p.RiichiSticks = 0;
                    outcome = "tsumo:" + actor; turns++;
                    break;
                }
                if (actor == focalSeat)
                {
                    TableReading table = MakeTable(players, actor, drawIndex, indicators, seatWind);
                    string key = AdviceKey(table);
                    Advice advice;
                    if (!adviceCache.TryGetValue(key, out advice))
                    {
                        advice = new Advice(table);
                        adviceCache.Add(key, advice);
                    }
                    DiscardOption option = advice.ChooseDiscard(policy);
                    if (option == null) option = advice.Options.FirstOrDefault(candidate => advice.CanDiscard(candidate.Face));
                    if (option == null) throw new InvalidOperationException("No legal discard at seed " + seed + ", turn " + turns
                        + ", hand=" + table.Hand.Length + ", draw=" + table.DrawIndex + ", tableCanDiscard=" + table.CanDiscard
                        + ", selfRiichi=" + advice.SelfRiichi + ", options=" + advice.Options.Length + ".");
                    discard = option.Face;
                    chosenRisk = option.Risk.Probability;
                }
                else discard = OpponentDiscard(player, indicators, seatWind);

                // Declare riichi only on a legal closed tenpai discard; keep the declaration
                // in the public river and lock future discards to the drawn tile.
                if (!player.Riichi && player.River.Count >= 3 && IsTenpai(player.Hand, discard))
                {
                    player.Riichi = true; player.Score -= 1000; player.RiichiSticks++;
                }
                player.Hand.RemoveAt(player.Hand.IndexOf(discard));
                player.River.Add(discard); player.OwnKindsDiscarded.Add(Tiles.Kind(discard));
                turns++;

                int winner = -1;
                for (int offset = 1; offset <= 3; offset++)
                {
                    int other = (actor + offset) % 4;
                    if (CanWinRon(players, other, discard, indicators, SeatWind(other))) { winner = other; break; }
                }
                if (winner >= 0)
                {
                    if (actor == focalSeat && chosenRisk >= 0)
                    {
                        riskSum += chosenRisk; brierSum += (chosenRisk - 1) * (chosenRisk - 1); riskN++;
                        riskProbabilities.Add(chosenRisk); riskHits.Add(true);
                    }
                    WinningTile win = CheckRon(players[winner], discard, indicators, SeatWind(winner));
                    int points = RonPoints(win, players[winner], SeatWind(winner));
                    players[winner].Score += points;
                    player.Score -= points;
                    players[winner].Score += 0; // sticks are awarded below, outside the hand transfer
                    int sticks = players.Sum(p => p.RiichiSticks);
                    players[winner].Score += sticks * 1000;
                    foreach (Player p in players) p.RiichiSticks = 0;
                    outcome = "ron:" + winner; ron = winner == focalSeat; dealIn = actor == focalSeat;
                    break;
                }
                if (actor == focalSeat && chosenRisk >= 0)
                {
                    riskSum += chosenRisk; brierSum += chosenRisk * chosenRisk; riskN++;
                    riskProbabilities.Add(chosenRisk); riskHits.Add(false);
                }
            }
            // Exhaustive draws conserve points and award the pot to no one.
            bool focalTsumo = outcome == "tsumo:" + focalSeat;
            int conserved = players.Sum(p => p.Score) + players.Sum(p => p.RiichiSticks) * 1000;
            if (conserved != 100000) throw new InvalidOperationException("Point conservation failed: " + conserved + " at seed " + seed + ".");
            return new Result { Seed = seed, Seat = focalSeat, Policy = policy.ToString(), Delta = players[focalSeat].Score - focalStart,
                Outcome = outcome, Ron = ron, Tsumo = focalTsumo, Win = ron || focalTsumo, DealIn = dealIn, Turns = turns, MeanRisk = riskN == 0 ? 0 : riskSum / riskN,
                Brier = riskN == 0 ? 0 : brierSum / riskN, RiskN = riskN,
                RiskProbabilities = riskProbabilities.ToArray(), RiskHits = riskHits.ToArray() };

        }

        private static int SeatWind(int p) { return 27 + p; }

        private static string AdviceKey(TableReading table)
        {
            var b = new StringBuilder();
            b.Append(table.DrawIndex).Append('|').Append(table.SeatWind).Append('|').Append(table.RoundWind).Append('|');
            foreach (int face in table.Hand) b.Append(face).Append(',');
            b.Append('|');
            foreach (int face in table.Indicators) b.Append(face).Append(',');
            b.Append('|');
            foreach (RiverTile tile in table.River) b.Append((int)tile.Seat).Append(':').Append(tile.Face).Append(':').Append(tile.Sideways ? '1' : '0').Append(',');
            return b.ToString();
        }

        private static TableReading MakeTable(Player[] players, int actor, int drawIndex, int[] indicators, int seatWind)
        {
            var rivers = new List<RiverTile>();
            for (int p = 0; p < 4; p++)
            {
                Seat relative = p == actor ? Seat.Self : (p == (actor + 1) % 4 ? Seat.Left : p == (actor + 2) % 4 ? Seat.Across : Seat.Right);
                for (int i = 0; i < players[p].River.Count; i++)
                    rivers.Add(new RiverTile(relative, players[p].River[i], players[p].Riichi && i == players[p].River.Count - 1));
            }
            return new TableReading(players[actor].Hand.ToArray(), indicators, rivers.ToArray(), drawIndex, 0, new int[0],
                roundWind: 27, seatWind: seatWind);
        }

        private static int OpponentDiscard(Player p, int[] indicators, int seatWind)
        {
            int[] counts = Count(p.Hand); var solver = new Shanten();
            int[] visible = (int[])counts.Clone();
            foreach (int f in p.River) visible[Tiles.Kind(f)]++;
            foreach (int f in indicators) visible[Tiles.Kind(f)]++;
            int chosen = p.Hand[p.Hand.Count - 1], bestShanten = Int32.MaxValue, bestWaits = -1;
            foreach (int face in p.Hand.Distinct())
            {
                int kind = Tiles.Kind(face); counts[kind]--; int sh = solver.Calculate(counts), waits = 0;
                for (int d = 0; d < 34; d++) if (counts[d] < 4 && visible[d] < 4)
                { counts[d]++; if (solver.Calculate(counts) < sh) waits += 4 - visible[d]; counts[d]--; }
                counts[kind]++;
                if (sh < bestShanten || (sh == bestShanten && waits > bestWaits)) { chosen = face; bestShanten = sh; bestWaits = waits; }
            }
            if (p.Riichi) return p.Hand[p.Hand.Count - 1];
            return chosen;
        }

        private static bool IsTenpai(List<int> hand, int discard)
        {
            int[] counts = Count(hand); counts[Tiles.Kind(discard)]--;
            return new Shanten().Calculate(counts) == 0;
        }
        private static int[] Count(IEnumerable<int> hand) { var c = new int[34]; foreach (int f in hand) c[Tiles.Kind(f)]++; return c; }

        private static WinningTile CheckRon(Player p, int face, int[] indicators, int seatWind)
        {
            int[] c = Count(p.Hand); c[Tiles.Kind(face)]++;
            int[] concealed = Count(p.Hand);
            var solver = new Shanten();
            for (int wait = 0; wait < 34; wait++)
            {
                if (concealed[wait] >= 4) continue;
                concealed[wait]++;
                bool isWait = solver.Calculate(concealed) == -1;
                concealed[wait]--;
                if (isWait && p.OwnKindsDiscarded.Contains(wait)) return null;
            }
            var table = new TableReading(p.Hand.ToArray(), indicators, new RiverTile[0], -1, 0, new int[0], roundWind: 27, seatWind: seatWind);
            int redDora = p.Hand.Count(value => value >= Tiles.Kinds) + (face >= Tiles.Kinds ? 1 : 0);
            return YakuRules.Check(table, c, Tiles.Kind(face), p.Riichi, redDora);
        }
        private static bool CanWinRon(Player[] players, int winner, int face, int[] indicators, int wind)
        { WinningTile w = CheckRon(players[winner], face, indicators, wind); return w != null && w.RonScore != null; }
        private static WinningTile CheckTsumo(Player p, int[] indicators, int wind)
        {
            if (p.Hand.Count != 14) return null;
            var table = new TableReading(p.Hand.ToArray(), indicators, new RiverTile[0], 13, 0, new int[0], roundWind: 27, seatWind: wind);
            int redDora = p.Hand.Count(value => value >= Tiles.Kinds);
            return YakuRules.Check(table, Count(p.Hand), Tiles.Kind(p.Hand[13]), p.Riichi, redDora);
        }
        private static int RonPoints(WinningTile w, Player winner, int wind)
        {
            int basePoints = w.RonScore.BasePoints;
            return Round100(basePoints * (wind == 27 ? 6 : 4));
        }
        private static int TsumoPayment(WinningTile w, bool dealerWinner, bool dealerPayer)
        {
            int mult = dealerWinner || dealerPayer ? 2 : 1;
            return Round100(w.TsumoScore.BasePoints * mult);
        }
        private static int Round100(int points) { return ((points + 99) / 100) * 100; }

        private static string ToCsv(Result[] rows)
        {
            var b = new StringBuilder("seed,seat,policy,delta,outcome,ron,tsumo,deal_in,turns,mean_risk,brier,risk_n\r\n");
            foreach (Result r in rows) b.Append(r.Seed).Append(',').Append(r.Seat).Append(',').Append(r.Policy).Append(',').Append(r.Delta).Append(',')
                .Append(r.Outcome).Append(',').Append(r.Ron).Append(',').Append(r.Tsumo).Append(',').Append(r.DealIn).Append(',').Append(r.Turns).Append(',')
                .Append(r.MeanRisk.ToString("0.000000", CultureInfo.InvariantCulture)).Append(',')
                .Append(r.Brier.ToString("0.000000", CultureInfo.InvariantCulture)).Append(',').Append(r.RiskN).Append("\r\n");
            return b.ToString();
        }

        private static void WriteRiskBins(string directory, Result[] rows)
        {
            double[] edges = { 0, .005, .01, .02, .05, .10, 1.0000001 };
            var b = new StringBuilder("policy,probability_bin,count,mean_predicted,observed_hit_rate,brier\r\n");
            foreach (string policy in rows.Select(r => r.Policy).Distinct())
            for (int bin = 0; bin < edges.Length - 1; bin++)
            {
                var observations = new List<Tuple<double, bool>>();
                foreach (Result row in rows.Where(r => r.Policy == policy))
                    for (int i = 0; i < row.RiskProbabilities.Length; i++)
                    {
                        double p = row.RiskProbabilities[i];
                        if (p >= edges[bin] && p < edges[bin + 1]) observations.Add(Tuple.Create(p, row.RiskHits[i]));
                    }
                if (observations.Count == 0) continue;
                double predicted = observations.Average(o => o.Item1);
                double observed = observations.Count(o => o.Item2) / (double)observations.Count;
                double brier = observations.Average(o => Math.Pow(o.Item1 - (o.Item2 ? 1 : 0), 2));
                string label = edges[bin].ToString("0.###", CultureInfo.InvariantCulture) + "-" + edges[bin + 1].ToString("0.###", CultureInfo.InvariantCulture);
                b.Append(policy).Append(',').Append(label).Append(',').Append(observations.Count).Append(',')
                    .Append(predicted.ToString("0.000000", CultureInfo.InvariantCulture)).Append(',')
                    .Append(observed.ToString("0.000000", CultureInfo.InvariantCulture)).Append(',')
                    .Append(brier.ToString("0.000000", CultureInfo.InvariantCulture)).Append("\r\n");
            }
            File.WriteAllText(Path.Combine(directory, "risk-bins.csv"), b.ToString(), new UTF8Encoding(false));
        }
        private static string Summarize(Result[] all, int seeds)
        {
            var b = new StringBuilder("Closed-hand East-only simulator; seeds=" + seeds + "; seat rotations=4\r\n");
            b.AppendLine("Rules: 13-tile start, one visible dora indicator, red fives, riichi, ron/tsumo, permanent discard furiten; first ron claim only.");
            b.AppendLine("One hand ends at first win or live-wall exhaustion; no calls, kans, honba, dealer continuation, or final rank.");
            b.AppendLine("Focal decisions use Advice on visible state. Opponents use a cheap shanten/ukeire policy from their own hand and public information; hidden tiles are not inspected.");
            b.AppendLine("Each seed shuffles one wall shared across policies and focal-seat rotations; every settlement checks score plus riichi-pot conservation.");
            b.AppendLine("Policy, mean net points, SD by run, win rate, deal-in rate, mean logged risk, Brier");
            foreach (string name in Enum.GetNames(typeof(DiscardPolicy)))
            {
                var r = all.Where(x => x.Policy == name).ToArray(); if (r.Length == 0) continue;
                double mean = r.Average(x => (double)x.Delta), sd = Math.Sqrt(r.Sum(x => Math.Pow(x.Delta - mean, 2)) / Math.Max(1, r.Length - 1));
                b.AppendLine(name + ", " + mean.ToString("0.0", CultureInfo.InvariantCulture) + ", " + sd.ToString("0.0", CultureInfo.InvariantCulture) + ", "
                    + (r.Count(x => x.Win) / (double)r.Length).ToString("0.000", CultureInfo.InvariantCulture) + ", "
                    + (r.Count(x => x.DealIn) / (double)r.Length).ToString("0.000", CultureInfo.InvariantCulture) + ", "
                    + r.Average(x => x.MeanRisk).ToString("0.000", CultureInfo.InvariantCulture) + ", "
                    + (r.Sum(x => x.Brier * x.RiskN) / Math.Max(1, r.Sum(x => x.RiskN))).ToString("0.000", CultureInfo.InvariantCulture));
            }
            long[] seedValues = all.Select(x => x.Seed).Distinct().OrderBy(x => x).ToArray();
            int trainingSeeds = (int)Math.Floor(seedValues.Length * 0.8);
            string selected = null;
            double bestTrainingMean = Double.NegativeInfinity;
            b.AppendLine("Paired score differences vs Efficiency, averaged across seats per seed; normal 95% CI.");
            foreach (string name in all.Select(x => x.Policy).Distinct().Where(n => n != DiscardPolicy.Efficiency.ToString()))
            {
                double[] values = PairedSeedDeltas(all, name, seedValues, 0, trainingSeeds);
                double mean = values.Length == 0 ? 0 : values.Average();
                b.AppendLine("train " + name + " vs Efficiency: " + FormatCi(values));
                if (mean > bestTrainingMean) { selected = name; bestTrainingMean = mean; }
            }
            if (selected != null)
                b.AppendLine("independent validation, selected on training: " + selected + " vs Efficiency: "
                    + FormatCi(PairedSeedDeltas(all, selected, seedValues, trainingSeeds, seedValues.Length)));
            int half = seedValues.Length / 2;
            if (selected != null && half > 1)
            {
                b.AppendLine("full sample (strategy fixed before this run): " + FormatCi(PairedSeedDeltas(all, selected, seedValues, 0, seedValues.Length)));
                b.AppendLine("stability, first half: " + FormatCi(PairedSeedDeltas(all, selected, seedValues, 0, half)));
                b.AppendLine("stability, second half: " + FormatCi(PairedSeedDeltas(all, selected, seedValues, half, seedValues.Length)));
                b.AppendLine("paired win-rate difference: " + FormatRateCi(PairedSeedMetric(all, selected, seedValues, x => x.Win ? 1 : 0)));
                b.AppendLine("paired deal-in-rate difference: " + FormatRateCi(PairedSeedMetric(all, selected, seedValues, x => x.DealIn ? 1 : 0)));
            }
            return b.ToString();
        }

        private static double[] PairedSeedDeltas(Result[] all, string policy, long[] seeds, int from, int to)
        {
            var values = new List<double>();
            for (int i = from; i < to; i++)
            {
                long seed = seeds[i];
                Result[] candidate = all.Where(x => x.Seed == seed && x.Policy == policy).ToArray();
                Result[] control = all.Where(x => x.Seed == seed && x.Policy == DiscardPolicy.Efficiency.ToString()).ToArray();
                if (candidate.Length != 4 || control.Length != 4) continue;
                var bySeat = control.ToDictionary(x => x.Seat, x => x.Delta);
                values.Add(candidate.Average(x => (double)x.Delta - bySeat[x.Seat]));
            }
            return values.ToArray();
        }

        private static string FormatCi(double[] values)
        {
            if (values.Length == 0) return "n=0";
            double mean = values.Average();
            double sd = Math.Sqrt(values.Sum(x => (x - mean) * (x - mean)) / Math.Max(1, values.Length - 1));
            double margin = values.Length < 2 ? Double.NaN : 1.96 * sd / Math.Sqrt(values.Length);
            return mean.ToString("0.0", CultureInfo.InvariantCulture) + " [" + (mean - margin).ToString("0.0", CultureInfo.InvariantCulture)
                + ", " + (mean + margin).ToString("0.0", CultureInfo.InvariantCulture) + "], n=" + values.Length;
        }

        private static double[] PairedSeedMetric(Result[] all, string policy, long[] seeds, Func<Result, double> metric)
        {
            var values = new List<double>();
            foreach (long seed in seeds)
            {
                Result[] candidate = all.Where(x => x.Seed == seed && x.Policy == policy).ToArray();
                Result[] control = all.Where(x => x.Seed == seed && x.Policy == DiscardPolicy.Efficiency.ToString()).ToArray();
                if (candidate.Length != 4 || control.Length != 4) continue;
                var bySeat = control.ToDictionary(x => x.Seat);
                values.Add(candidate.Average(x => metric(x) - metric(bySeat[x.Seat])));
            }
            return values.ToArray();
        }

        private static string FormatRateCi(double[] values)
        {
            if (values.Length == 0) return "n=0";
            double mean = values.Average();
            double sd = Math.Sqrt(values.Sum(x => (x - mean) * (x - mean)) / Math.Max(1, values.Length - 1));
            double margin = values.Length < 2 ? Double.NaN : 1.96 * sd / Math.Sqrt(values.Length);
            return (100 * mean).ToString("0.00", CultureInfo.InvariantCulture) + " pp ["
                + (100 * (mean - margin)).ToString("0.00", CultureInfo.InvariantCulture) + ", "
                + (100 * (mean + margin)).ToString("0.00", CultureInfo.InvariantCulture) + "], n=" + values.Length;
        }
    }
}
