using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace MahjongAssistant
{
    internal sealed class GameWindow
    {
        internal readonly IntPtr Handle;
        internal readonly uint ProcessId;
        internal readonly string Title;

        internal GameWindow(IntPtr handle, uint processId, string title)
        {
            Handle = handle;
            ProcessId = processId;
            Title = title;
        }

        public override string ToString() { return Title; }
    }

    internal static class WindowCapture
    {
        private const uint ClientOnly = 1;
        private const uint RenderFullContent = 2;
        private const uint PreviousWindow = 3;
        private const int CloakedAttribute = 14;

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { internal int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct Point { internal int X, Y; }

        private delegate bool EnumProc(IntPtr window, IntPtr state);

        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback, IntPtr state);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] private static extern bool IsHungAppWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Rect bounds);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect bounds);
        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref Point point);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int capacity);
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
        [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr window, IntPtr canvas, uint flags);
        [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

        internal static void InitializeDpi()
        {
            try { if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return; }
            catch (EntryPointNotFoundException) { }
            SetProcessDPIAware();
        }

        internal static GameWindow[] List()
        {
            var windows = new List<GameWindow>();
            int self;
            using (var process = Process.GetCurrentProcess()) self = process.Id;
            EnumWindows((handle, _) =>
            {
                uint processId;
                GetWindowThreadProcessId(handle, out processId);
                if (processId == self || !IsWindowVisible(handle)) return true;
                var title = new StringBuilder(512);
                if (GetWindowText(handle, title, title.Capacity) == 0) return true;
                Rect bounds;
                if (GetClientRect(handle, out bounds) && bounds.Right >= 400 && bounds.Bottom >= 250)
                    windows.Add(new GameWindow(handle, processId, title.ToString()));
                return true;
            }, IntPtr.Zero);
            return windows.OrderByDescending(window => LooksLikeGame(window.Title)).ThenBy(window => window.Title).ToArray();
        }

        internal static bool LooksLikeGame(string title)
        {
            return title.Contains("雀魂") || title.IndexOf("Mahjong Soul", StringComparison.OrdinalIgnoreCase) >= 0
                || title.IndexOf("Majsoul", StringComparison.OrdinalIgnoreCase) >= 0
                || title.IndexOf("Jantama", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        internal static Rectangle Bounds(GameWindow window)
        {
            uint owner;
            GetWindowThreadProcessId(window.Handle, out owner);
            if (owner != window.ProcessId || owner == 0 || IsIconic(window.Handle) || !IsWindowVisible(window.Handle)) return Rectangle.Empty;
            Point corner = new Point();
            Rect client;
            if (!GetClientRect(window.Handle, out client) || !ClientToScreen(window.Handle, ref corner)) return Rectangle.Empty;
            return new Rectangle(corner.X, corner.Y, client.Right - client.Left, client.Bottom - client.Top);
        }

        internal static Bitmap Grab(GameWindow window)
        {
            Rectangle bounds = Bounds(window);
            if (bounds.Width < 400 || bounds.Height < 250)
                throw new InvalidOperationException("请打开所选窗口并恢复到可见大小。");

            var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
            try
            {
                using (Graphics graphics = Graphics.FromImage(bitmap))
                {
                    if (!IsHungAppWindow(window.Handle))
                    {
                        graphics.Clear(Color.Black);
                        IntPtr canvas = graphics.GetHdc();
                        bool captured;
                        try { captured = PrintWindow(window.Handle, canvas, ClientOnly | RenderFullContent); }
                        finally { graphics.ReleaseHdc(canvas); }
                        if (captured && Bounds(window).Size == bounds.Size && HasFrame(bitmap)) return bitmap;
                    }

                    if (CanCopyScreen(window, bounds))
                    {
                        try
                        {
                            graphics.CopyFromScreen(bounds.Location, System.Drawing.Point.Empty, bounds.Size, CopyPixelOperation.SourceCopy);
                            if (CanCopyScreen(window, bounds) && HasFrame(bitmap)) return bitmap;
                        }
                        catch (Win32Exception) { }
                    }
                }
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }
            bitmap.Dispose();
            throw new InvalidOperationException("抓不到完整的雀魂窗口画面。请恢复游戏窗口或移开遮挡后重试。");
        }

        internal static bool CanCopyScreen(GameWindow window, Rectangle bounds)
        {
            if (bounds.IsEmpty || Bounds(window) != bounds || IsCloaked(window.Handle)) return false;
            long visibleArea = Screen.AllScreens.Sum(screen =>
            {
                Rectangle visible = Rectangle.Intersect(bounds, screen.Bounds);
                return (long)visible.Width * visible.Height;
            });
            if (visibleArea != (long)bounds.Width * bounds.Height) return false;

            // Walk only windows above the target. A window can move or disappear during traversal.
            var visited = new HashSet<IntPtr> { window.Handle };
            for (IntPtr front = GetWindow(window.Handle, PreviousWindow); front != IntPtr.Zero; front = GetWindow(front, PreviousWindow))
            {
                if (!visited.Add(front)) return false;
                if (!IsWindowVisible(front) || IsIconic(front)) continue;
                if (TileBadgeWindow.ExcludedFromCapture(front)) continue;
                Rect blocked;
                if (!GetWindowRect(front, out blocked)) return false;
                if (bounds.IntersectsWith(Rectangle.FromLTRB(blocked.Left, blocked.Top, blocked.Right, blocked.Bottom))
                    && !IsCloaked(front)) return false;
            }
            return true;
        }

        private static bool IsCloaked(IntPtr window)
        {
            int cloaked;
            return DwmGetWindowAttribute(window, CloakedAttribute, out cloaked, sizeof(int)) == 0 && cloaked != 0;
        }

        private static bool HasFrame(Bitmap bitmap)
        {
            int bright = 0;
            for (int y = 1; y <= 5; y++)
                for (int x = 1; x <= 7; x++)
                {
                    Color color = bitmap.GetPixel(bitmap.Width * x / 8, bitmap.Height * y / 6);
                    if (Math.Max(color.R, Math.Max(color.G, color.B)) > 19) bright++;
                }
            return bright >= 3;
        }
    }
}
