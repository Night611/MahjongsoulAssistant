using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace MahjongAssistant
{
    internal sealed partial class Pixels
    {
        internal Pixels(Bitmap bitmap) : this(bitmap.Width, bitmap.Height)
        {
            var bits = bitmap.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                if (bits.Stride == Width * 4) Marshal.Copy(bits.Scan0, Data, 0, Data.Length);
                else for (int y = 0; y < Height; y++) Marshal.Copy(IntPtr.Add(bits.Scan0, y * bits.Stride), Data, y * Width, Width);
            }
            finally { bitmap.UnlockBits(bits); }
        }
    }

    internal sealed partial class BoardVision
    {
        internal TableReading Read(Bitmap bitmap, RectangleF? calibration)
        {
            return Read(new Pixels(bitmap), calibration);
        }
    }
}
