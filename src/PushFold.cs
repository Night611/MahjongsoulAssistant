using System;
using System.Linq;

namespace MahjongAssistant
{
    internal static class PushFold
    {
        // Only public features from the moment before the choice. Keep order in sync with Header.
        internal const string Header = "threat,riichi,late,place,dealer,shanten,distance,outs,value,attack,gap,safer,loss,cheap";
        internal static double Advantage(double[] x)
        {
            double score=PushFoldWeights.Bias;
            for(int i=0;i<x.Length;i++)
            {
                double z=(x[i]-PushFoldWeights.Mean[i])/PushFoldWeights.Scale[i];
                score+=PushFoldWeights.Weight[i]*Math.Min(3,Math.Max(-3,z));
            }
            return score;
        }

        // Use the exact alternatives that produced the one-discard training rollouts.
        internal static TileHint[] Rank(Advice a,MortalEvaluation eval,DesktopForecast forecast,
            out double? advantage,out int alternative,bool cautious=false)
        {
            advantage=null;
            alternative=-1;
            var pick=eval==null ? null : eval.Suggestion;
            if(pick!=null && pick.Discard!=null && pick.DiscardScores!=null && forecast!=null && forecast.Active)
            {
                var guarded=DiscardHints.Rank(a,eval,PlayStyle.Auto,forecast.Risk,2);
                if(guarded.Length==0) return guarded;
                var safe=guarded[0].Option;
                if(safe.Face!=pick.Discard.Face)
                {
                    alternative=safe.Face;
                    advantage=Advantage(Features(a,pick,forecast,safe));
                    if(advantage>(cautious ? 0 : PushFoldWeights.Threshold)) return guarded;
                }
            }
            return DiscardHints.Rank(a,eval,PlayStyle.Auto);
        }
        internal static double[] Features(Advice a,MortalSuggestion pick,DesktopForecast forecast,DiscardOption safe)
        {
            var push=pick.Discard;
            var t=a.Table;
            var first=forecast.Risk(push);
            var second=forecast.Risk(safe);
            var scores=pick.DiscardScores;
            int remaining=t.Remaining>=0 ? t.Remaining : 69-t.River.Count(r=>!r.Claimed);
            return new double[] {
                forecast.Players.Where(p=>p.Reliable).Select(p=>p.Tenpai).DefaultIfEmpty().Max(),
                a.Riichi.Any(r=>r)?1:0,
                1-Math.Min(70,Math.Max(0,remaining))/70.0,
                t.Match==null?2.5:t.Match.Place,
                t.SeatWind==27?1:0,
                push.Shanten, safe.Shanten-push.Shanten,
                push.Unseen-safe.Unseen, Math.Log(1+Math.Max(0,push.Attack.Payout)/1000),
                Math.Max(-3000,Math.Min(3000,push.Attack.ExpectedPoints-safe.Attack.ExpectedPoints)),
                scores[push.Face]-scores[safe.Face],
                first.Probability-second.Probability,
                first.ExpectedLoss-second.ExpectedLoss,
                first.ExpectedLoss
            };
        }
    }
}
