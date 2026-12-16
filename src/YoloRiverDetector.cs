using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
#if ANDROID
using System.Threading;
#endif
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace MahjongAssistant
{
    internal sealed class YoloRiverDetector : IDisposable
    {
        private readonly string modelPath;
        private readonly object gate = new object();
        private Session session;
        private bool disabled;
        internal string Failure { get; private set; }

        internal YoloRiverDetector(string modelPath) { this.modelPath = modelPath; }

        internal bool TryDetect(BoardView board, out RectangleF[] boxes)
        {
            lock (gate)
            {
                boxes = null;
                if (disabled) return false;
                try
                {
                    boxes = Detect(board);
                    return boxes != null;
                }
                catch (Exception error)
                {
                    Failure = error.GetBaseException().Message;
                    Disable();
                    return false;
                }
            }
        }

        // Keep runtime loading inside TryDetect's error boundary, including when a DLL is missing.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private RectangleF[] Detect(BoardView board)
        {
            if (session == null)
            {
                if (!File.Exists(modelPath)) throw new FileNotFoundException("找不到蓝桌 YOLO 模型。", modelPath);
                session = new Session(modelPath);
            }
            return session.Detect(board);
        }

        public void Dispose()
        {
            lock (gate) Disable();
        }

        private void Disable()
        {
            disabled = true;
            if (session == null) return;
            session.Dispose();
            session = null;
        }

        private sealed class Session : IDisposable
        {
            private const int Size = 640;
            private const int Plane = Size * Size;
            private const int Predictions = 8400;
            private const float Confidence = 0.80f;
            private const float NmsIou = 0.60f;
            private static readonly string[] InputNames = { "images" };
            private static readonly string[] OutputNames = { "output0" };

            private readonly InferenceSession engine;
            private readonly float[] input = new float[3 * Plane];
            private readonly float[] output = new float[5 * Predictions];
            private readonly int[] sourceColumns = new int[Size];
            private readonly float[] horizontalWeights = new float[Size];
            private readonly OrtValue[] inputValue;
            private readonly OrtValue[] outputValue;
            private GCHandle pinnedInput;
            private GCHandle pinnedOutput;

            internal Session(string path)
            {
                using (var options = new SessionOptions { IntraOpNumThreads = Math.Min(4, Environment.ProcessorCount) })
                {
#if ANDROID
                    options.IntraOpNumThreads = Math.Min(2, Environment.ProcessorCount);
                    options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
#endif
                    engine = new InferenceSession(path, options);
                }
                try
                {
                    inputValue = new[] { Tensor(input, new long[] { 1, 3, Size, Size }, out pinnedInput) };
                    outputValue = new[] { Tensor(output, new long[] { 1, 5, Predictions }, out pinnedOutput) };
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            // The .NET Framework compiler can bind the native-backed OrtValue overload.
            private static OrtValue Tensor(float[] data, long[] shape, out GCHandle pin)
            {
                pin = GCHandle.Alloc(data, GCHandleType.Pinned);
                return OrtValue.CreateTensorValueWithData(OrtMemoryInfo.DefaultInstance, TensorElementType.Float,
                    shape, pin.AddrOfPinnedObject(), data.LongLength * sizeof(float));
            }

            internal RectangleF[] Detect(BoardView board)
            {
                // The blue-river model was trained on this crop within the fitted game viewport.
                Rectangle viewport = board.Bounds;
                var crop = Rectangle.FromLTRB(
                    viewport.X + (int)Math.Round(0.25 * viewport.Width),
                    viewport.Y + (int)Math.Round(0.10 * viewport.Height),
                    viewport.X + (int)Math.Round(0.75 * viewport.Width),
                    viewport.Y + (int)Math.Round(0.73 * viewport.Height));
                double scale = Math.Min((double)Size / crop.Width, (double)Size / crop.Height);
                int width = (int)Math.Round(crop.Width * scale);
                int height = (int)Math.Round(crop.Height * scale);
                int padX = (Size - width) / 2;
                int padY = (Size - height) / 2;
                PrepareInput(board.Frame, crop, width, height, padX, padY);
#if ANDROID
                using (var deadline = new CancellationTokenSource(1200))
                using (var run = new RunOptions())
                using (deadline.Token.Register(() => run.Terminate = true))
                {
                    try { engine.Run(run, InputNames, inputValue, OutputNames, outputValue); }
                    catch (OnnxRuntimeException) when (deadline.IsCancellationRequested) { return null; }
                }
#else
                engine.Run(null, InputNames, inputValue, OutputNames, outputValue);
#endif

                var candidates = new List<int>();
                for (int i = 0; i < Predictions; i++)
                    if (output[4 * Predictions + i] > Confidence) candidates.Add(i);

                var accepted = new List<RectangleF>();
                foreach (int i in candidates.OrderByDescending(index => output[4 * Predictions + index]))
                {
                    float widthInModel = output[2 * Predictions + i];
                    float heightInModel = output[3 * Predictions + i];
                    var box = new RectangleF(output[i] - widthInModel / 2, output[Predictions + i] - heightInModel / 2,
                        widthInModel, heightInModel);
                    if (accepted.Any(other => Rivers.Overlap(box, other) > NmsIou)) continue;
                    accepted.Add(box);
                    if (accepted.Count == 160) break;
                }

                return accepted.Select(box => RectangleF.Intersect(crop, RectangleF.FromLTRB(
                    (float)(crop.X + (box.Left - padX) / scale), (float)(crop.Y + (box.Top - padY) / scale),
                    (float)(crop.X + (box.Right - padX) / scale), (float)(crop.Y + (box.Bottom - padY) / scale))))
                    .Where(box => box.Width > 0 && box.Height > 0).ToArray();
            }

            private void PrepareInput(Pixels frame, Rectangle crop, int width, int height, int padX, int padY)
            {
                for (int i = 0; i < input.Length; i++) input[i] = 114f / 255;
                for (int x = 0; x < width; x++)
                {
                    double sx = SourceCoordinate(x, width, crop.Width);
                    sourceColumns[x] = crop.X + (int)sx;
                    horizontalWeights[x] = (float)(sx - (int)sx);
                }

                for (int y = 0; y < height; y++)
                {
                    double sy = SourceCoordinate(y, height, crop.Height);
                    int sourceY = crop.Y + (int)sy;
                    float weightY = (float)(sy - (int)sy);
                    int row = sourceY * frame.Width;
                    int nextRow = Math.Min(sourceY + 1, crop.Bottom - 1) * frame.Width;
                    int target = (y + padY) * Size + padX;
                    for (int x = 0; x < width; x++, target++)
                    {
                        int column = sourceColumns[x];
                        int next = Math.Min(column + 1, crop.Right - 1);
                        int a = frame.Data[row + column];
                        int b = frame.Data[row + next];
                        int c = frame.Data[nextRow + column];
                        int d = frame.Data[nextRow + next];
                        float weightX = horizontalWeights[x];
                        input[target] = Interpolate(a >> 16 & 255, b >> 16 & 255, c >> 16 & 255, d >> 16 & 255, weightX, weightY);
                        input[target + Plane] = Interpolate(a >> 8 & 255, b >> 8 & 255, c >> 8 & 255, d >> 8 & 255, weightX, weightY);
                        input[target + 2 * Plane] = Interpolate(a & 255, b & 255, c & 255, d & 255, weightX, weightY);
                    }
                }
            }

            private static double SourceCoordinate(int pixel, int scaledSize, int originalSize)
            {
                return Math.Max(0, Math.Min(originalSize - 1, (pixel + 0.5) * originalSize / scaledSize - 0.5));
            }

            private static float Interpolate(int a, int b, int c, int d, float x, float y)
            {
                float top = a + (b - a) * x;
                float bottom = c + (d - c) * x;
                return (int)(top + (bottom - top) * y + 0.5f) / 255f;
            }

            public void Dispose()
            {
                if (outputValue != null) outputValue[0].Dispose();
                if (inputValue != null) inputValue[0].Dispose();
                if (pinnedOutput.IsAllocated) pinnedOutput.Free();
                if (pinnedInput.IsAllocated) pinnedInput.Free();
                engine.Dispose();
            }
        }
    }
}
