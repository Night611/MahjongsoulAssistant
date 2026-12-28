using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace MahjongAssistant
{
    internal sealed class MortalAdvisor : IDisposable
    {
        internal const string ModelFile = "s42-inference.onnx";
        internal const int LiveStartupWait = 1800;
        private const int LiveFallbackWait = 900;
        private const int LiveEvaluationLimit = 3500;
        private readonly Func<string> modelPath;
        private readonly object lifecycle = new object();
        private readonly SemaphoreSlim scoring = new SemaphoreSlim(1, 1);
        private Task<Engine> loading;
        private Engine engine;
        private DateTime retryAfter;
        private bool disposed;

        internal MortalAdvisor(string root) : this(() => Path.Combine(root, "models", "mortal-s42", "weights", ModelFile)) { }

        internal MortalAdvisor(Func<string> modelPath) { this.modelPath = modelPath; }

        internal void WarmUp() { GetEngine(); }

        private Task<Engine> GetEngine()
        {
            lock (lifecycle)
            {
                if (disposed || DateTime.UtcNow < retryAfter) return Task.FromResult<Engine>(null);
                return loading ?? (loading = Task.Run(() => Load()));
            }
        }

        private Engine Load()
        {
            try
            {
                var opened = new Engine(modelPath());
                lock (lifecycle)
                {
                    if (!disposed) return engine = opened;
                }
                opened.Dispose();
            }
            catch (Exception error)
            {
                Debug.WriteLine(error);
                lock (lifecycle)
                {
                    loading = null;
                    retryAfter = DateTime.UtcNow.AddSeconds(8);
                }
            }
            return null;
        }

        internal async Task EvaluateLiveAsync(Advice advice, Action<MortalEvaluation> publish, CancellationToken turn)
        {
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(turn))
            {
                limit.CancelAfter(LiveEvaluationLimit);
                Task<MortalEvaluation> result = EvaluateAsync(advice, LiveEvaluationLimit, limit.Token);
                if (await Task.WhenAny(result, Task.Delay(LiveFallbackWait, limit.Token)).ConfigureAwait(false) != result
                    && !limit.IsCancellationRequested)
                    publish(new MortalEvaluation(null, "Mortal 正在计算"));
                try
                {
                    MortalEvaluation evaluation = await result.ConfigureAwait(false);
                    if (!turn.IsCancellationRequested) publish(evaluation);
                }
                catch (OperationCanceledException)
                {
                    if (!turn.IsCancellationRequested) publish(new MortalEvaluation(null, "Mortal 计算超时"));
                }
            }
        }

        internal async Task<MortalEvaluation> EvaluateAsync(Advice advice, int startupWait = LiveStartupWait,
            CancellationToken cancellation = default(CancellationToken))
        {
            cancellation.ThrowIfCancellationRequested();
            string reason;
            MortalInput input = MortalInput.From(advice, out reason);
            if (input == null) return new MortalEvaluation(null, reason);
            Task<Engine> starting = GetEngine();
            if (await Task.WhenAny(starting, Task.Delay(startupWait, cancellation)).ConfigureAwait(false) != starting)
            {
                cancellation.ThrowIfCancellationRequested();
                return new MortalEvaluation(null, "模型加载中");
            }
            Engine active = await starting.ConfigureAwait(false);
            if (active == null) return new MortalEvaluation(null, "Mortal 暂不可用");
            if (!await scoring.WaitAsync(cancellation.CanBeCanceled ? startupWait : 500, cancellation).ConfigureAwait(false))
                return new MortalEvaluation(null, "Mortal 正在计算");
            try
            {
                return await Task.Run(() =>
                {
                    lock (lifecycle)
                        if (disposed || engine != active) return new MortalEvaluation(null, "Mortal 暂不可用");
                    MortalSuggestion suggestion = active.Recommend(advice, input, cancellation);
                    cancellation.ThrowIfCancellationRequested();
                    return new MortalEvaluation(suggestion, suggestion == null ? "模型动作待核对" : null);
                }, cancellation).ConfigureAwait(false);
            }
            catch (Exception error)
            {
                cancellation.ThrowIfCancellationRequested();
                Debug.WriteLine(error);
                return new MortalEvaluation(null, "Mortal 暂不可用");
            }
            finally { scoring.Release(); }
        }

        public void Dispose()
        {
            Engine closing;
            lock (lifecycle)
            {
                disposed = true;
                closing = engine;
                engine = null;
            }
            if (closing == null) return;
            scoring.Wait();
            try { closing.Dispose(); }
            finally { scoring.Release(); }
        }

#if SELFPLAY
        internal sealed class Engine : IDisposable
#else
        private sealed class Engine : IDisposable
#endif
        {
            private const int ObservationChannels = 1012, TileKinds = 34, Actions = 46;
            private static readonly string[] InputNames = { "observation", "legal" };
            private static readonly string[] OutputNames = { "scores" };
            private readonly float[] observation = new float[ObservationChannels * TileKinds];
            private readonly byte[] mask = new byte[Actions];
            private readonly float[] scores = new float[Actions];
            private readonly GCHandle[] buffers = new GCHandle[3];
            private readonly OrtValue[] inputs = new OrtValue[2];
            private readonly OrtValue[] outputs = new OrtValue[1];
            private readonly InferenceSession model;
#if GPUARENA
            private ArenaGpuTicket ticket;
            private static int checks;
#endif

            [DllImport("riichi_encoder", CallingConvention = CallingConvention.Cdecl)]
            private static extern int riichi_encoder_warm_up();

            [DllImport("riichi_encoder", CallingConvention = CallingConvention.Cdecl)]
            private static extern int riichi_encode(byte[] json, UIntPtr length, byte stage,
                IntPtr observation, UIntPtr observationLength, IntPtr legal, UIntPtr legalLength);

            internal Engine(string path)
            {
                if (riichi_encoder_warm_up() != 0) throw new InvalidOperationException("Mortal encoder could not initialize.");
#if GPUARENA
                if (ArenaGpu.Instance != null)
                {
                    ticket = new ArenaGpuTicket { Observation=observation, Mask=mask, Scores=scores };
                    buffers[0] = GCHandle.Alloc(observation,GCHandleType.Pinned);
                    buffers[1] = GCHandle.Alloc(mask,GCHandleType.Pinned);
                    if (Interlocked.Increment(ref checks) != 1) return;
                    buffers[0].Free(); buffers[1].Free();
                }
#endif
                using (var options = new SessionOptions { IntraOpNumThreads = Math.Min(4, Environment.ProcessorCount) })
                {
#if SELFPLAY
                    options.IntraOpNumThreads = 1;
                    options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
#elif ANDROID
                    options.IntraOpNumThreads = Math.Min(2, Environment.ProcessorCount);
                    options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
#endif
                    model = new InferenceSession(path, options);
                }
                try
                {
                    inputs[0] = Tensor(observation, 0, TensorElementType.Float, observation.Length * sizeof(float), 1, ObservationChannels, TileKinds);
                    inputs[1] = Tensor(mask, 1, TensorElementType.Bool, mask.Length, 1, Actions);
                    outputs[0] = Tensor(scores, 2, TensorElementType.Float, scores.Length * sizeof(float), 1, Actions);
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            internal MortalSuggestion Recommend(Advice advice, MortalInput input, CancellationToken cancellation)
            {
                byte[] payload = Encoding.UTF8.GetBytes(input.BoardJson());
                using (var run = new RunOptions())
                using (cancellation.Register(() => run.Terminate = true))
                {
                    cancellation.ThrowIfCancellationRequested();
                    int action = Choose(payload, 0, input.Allows, run);
                    int tile = -1;
                    cancellation.ThrowIfCancellationRequested();
                    if (action == MortalInput.Reach)
                        tile = Choose(payload, 1, candidate => candidate < MortalInput.Reach && input.Allows(candidate), run);
                    else if (action == MortalInput.Kan && advice.Table.CanDiscard)
                        tile = Choose(payload, 2, candidate => Array.IndexOf(input.KanTiles, candidate) >= 0, run);
                    // The ONNX buffers are reused. Keep the final discard mask (stage 1
                    // after declaring riichi), never the call or kan-selection scores.
                    float[] discards = null;
                    if (action >= 0 && action <= MortalInput.Reach)
                    {
                        discards = new float[MortalInput.Reach];
                        for (int i = 0; i < discards.Length; i++)
                            discards[i] = mask[i] == 0 ? Single.NaN : scores[i];
                    }
                    return input.Resolve(advice, action, tile, "cpu", discards);
                }
            }

            private int Choose(byte[] payload, byte stage, Func<int, bool> allowed, RunOptions run)
            {
                if (riichi_encode(payload, (UIntPtr)(uint)payload.Length, stage,
                    buffers[0].AddrOfPinnedObject(), (UIntPtr)(uint)observation.Length,
                    buffers[1].AddrOfPinnedObject(), (UIntPtr)(uint)mask.Length) != 0) return -1;

                bool any = false;
                for (int action = 0; action < Actions; action++)
                {
                    mask[action] = mask[action] != 0 && allowed(action) ? (byte)1 : (byte)0;
                    any |= mask[action] != 0;
                }
                if (!any) return -1;
#if GPUARENA
                if (ticket != null)
                {
                    ArenaGpu.Instance.Evaluate(ticket);
                    if(model != null && checks < 170)
                    {
                        float[] gpu=(float[])scores.Clone();
                        model.Run(run, InputNames, inputs, OutputNames, outputs);
                        for(int k=0;k<Actions;k++)
                            if(mask[k]!=0 && !(Math.Abs(gpu[k]-scores[k]) < .00015))
                                throw new InvalidOperationException("GPU/CPU mismatch: "+gpu[k]+" / "+scores[k]);
                        Array.Copy(gpu,scores,scores.Length);
                        Interlocked.Increment(ref checks);
                    }
                }
                else
#endif
                model.Run(run, InputNames, inputs, OutputNames, outputs);

                int best = -1;
                for (int action = 0; action < Actions; action++)
                {
                    if (mask[action] == 0) continue;
                    float score = scores[action];
                    if (Single.IsNaN(score) || Single.IsInfinity(score)) return -1;
                    if (best < 0 || score > scores[best]) best = action;
                }
                return best;
            }

            private OrtValue Tensor(Array data, int index, TensorElementType type, int bytes, params long[] shape)
            {
                buffers[index] = GCHandle.Alloc(data, GCHandleType.Pinned);
                return OrtValue.CreateTensorValueWithData(OrtMemoryInfo.DefaultInstance, type, shape,
                    buffers[index].AddrOfPinnedObject(), bytes);
            }

            public void Dispose()
            {
#if GPUARENA
                if (ticket!=null) ticket.Ready.Dispose();
                if (model==null) { buffers[0].Free(); buffers[1].Free(); return; }
#endif
                foreach (OrtValue input in inputs) if (input != null) input.Dispose();
                foreach (OrtValue output in outputs) if (output != null) output.Dispose();
                for (int i = 0; i < buffers.Length; i++) if (buffers[i].IsAllocated) buffers[i].Free();
                model.Dispose();
            }
        }
    }
}
