using System;

namespace MahjongAssistant
{
    // Per-opponent scratch space. Parameters are shared, inference buffers are not.
    internal sealed class ForecastNetwork
    {
        private readonly double[] first = new double[48], second = new double[24];
        private readonly double[] input = new double[54];
        private readonly OpponentFeatures state;
#if SELFPLAY
        // Only enabled during the paired replay of the previous desktop model.
        [ThreadStatic] internal static bool UseLinear;
        private static double Baseline(double[] x,double[] w)
        {
            double sum=0;
            for(int i=0;i<x.Length;i++) sum+=x[i]*w[i];
            return Logistic(sum);
        }
#endif

        internal ForecastNetwork(OpponentFeatures state)
        {
            this.state = state;
            Array.Copy(state.State,0,input,27,17);
        }

        private static double Dot(double[] x, int count, double[] w, int offset)
        {
            double total = w[offset+count];
            for (int j=0;j<count;j++) total += w[offset+j]*x[j];
            return total;
        }

        private static void Hidden(double[] x,int count,double[] w,double[] y,int size)
        {
            for (int i=0;i<size;i++) y[i]=Math.Max(0,Dot(x,count,w,i*(count+1)));
        }

        private static double Logistic(double value)
        {
            return 1/(1+Math.Exp(-value));
        }

        internal double Tenpai()
        {
#if SELFPLAY
            if(UseLinear) return Baseline(state.State,OpponentWeights.Tenpai);
#endif
            Hidden(state.State,17,ForecastParameters.ready0,first,24);
            Hidden(first,24,ForecastParameters.ready1,second,12);
            return Logistic(Dot(second,12,ForecastParameters.ready2,0));
        }

        internal void Tile(int k,out double held,out double ronGivenTenpai)
        {
#if SELFPLAY
            if(UseLinear)
            {
                var features=state.Tile(k);
                held=Baseline(features,OpponentWeights.Hold);
                ronGivenTenpai=Baseline(features,OpponentWeights.Ron);
                return;
            }
#endif
            Array.Copy(state.Tile(k),input,27);
            // Columns 44..52 contain three sums per distance, never crossing a suit boundary.
            Array.Clear(input,44,9);
            if (k<27)
            {
                int start = k/9*9;
                for (int j=Math.Max(start,k-3);j<=Math.Min(start+8,k+3);j++)
                {
                    if (j==k) continue;
                    int i=44+3*(Math.Abs(j-k)-1);
                    input[i]+=state.Visible[j];
                    input[i+1]+=state.Discards[j];
                    input[i+2]+=state.Last[j]/10.0;
                }
            }
            input[53]=state.Own[k];
            Hidden(input,54,ForecastParameters.tile0,first,48);
            Hidden(first,48,ForecastParameters.tile1,second,24);
            held=Logistic(Dot(second,24,ForecastParameters.tile2,0));
            ronGivenTenpai=Logistic(Dot(second,24,ForecastParameters.tile2,25));
        }
    }
}
