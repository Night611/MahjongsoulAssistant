#nullable enable
using System;
using Android.Content;
using Android.Graphics;
using Android.Runtime;
using Android.Text;
using Android.Views;
using Android.Widget;

namespace MahjongAssistant.Mobile;

internal sealed class CaptureOverlay : IDisposable
{
    private readonly IWindowManager windows;
    private readonly WindowManagerLayoutParams layout;
    private readonly LinearLayout card;
    private readonly TextView title;
    private readonly TextView summary;
    private readonly TextView notice;
    private readonly TextView progress;
    private readonly TextView details;
    private readonly ScrollView comparison;
    private readonly int dragThreshold;
    private bool attached;
    private bool dragging;
    private float touchX;
    private float touchY;
    private int initialX;
    private int initialY;
    private string? adviceNotice;
    private string? captureNotice;

    internal static (int Width, int Height) ScreenSize(Context context)
    {
        var manager = context.GetSystemService(Context.WindowService)!.JavaCast<IWindowManager>();
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            using Rect bounds = manager.MaximumWindowMetrics!.Bounds!;
            return (bounds.Width(), bounds.Height());
        }
        using var point = new Point();
        manager.DefaultDisplay!.GetRealSize(point);
        return (point.X, point.Y);
    }

    internal CaptureOverlay(Context context, Action stop)
    {
        windows = context.GetSystemService(Context.WindowService)!.JavaCast<IWindowManager>();
        int inset = MobileStyle.Dp(context, 10);
        dragThreshold = MobileStyle.Dp(context, 8);
        var screen = ScreenSize(context);
        int width = Math.Min(screen.Width - 2 * inset, Math.Clamp(screen.Width / 3,
            MobileStyle.Dp(context, 215), MobileStyle.Dp(context, 285)));
        layout = new WindowManagerLayoutParams(width, ViewGroup.LayoutParams.WrapContent,
            WindowManagerTypes.ApplicationOverlay, WindowManagerFlags.NotFocusable, Format.Translucent)
        {
            Gravity = GravityFlags.Top | GravityFlags.Right,
            X = inset, Y = inset
        };
        var background = MobileStyle.Surface(context);
        background.Alpha = 77; // 30% opacity for the background and border only.
        card = new LinearLayout(context) { Orientation = Orientation.Vertical, Background = background };
        card.SetPadding(inset, inset / 2, inset, inset);
        var top = new LinearLayout(context) { Orientation = Orientation.Horizontal };
        top.SetGravity(GravityFlags.CenterVertical);
        title = OverlayText(context, "", 21, MobileStyle.Accent);
        title.SetMinHeight(MobileStyle.Dp(context, 40));
        title.Gravity = GravityFlags.CenterVertical;
        title.ContentDescription = "推荐动作。轻触展开详情，拖动可移动悬浮窗。";
        title.Touch += Drag;
        top.AddView(title, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        var close = OverlayText(context, "停止", 13, MobileStyle.Ink);
        close.Gravity = GravityFlags.Center;
        close.Click += (_, _) => stop();
        top.AddView(close, MobileStyle.Dp(context, 44), MobileStyle.Dp(context, 42));
        card.AddView(top);
        summary = OverlayText(context, "", 15, MobileStyle.Ink);
        card.AddView(summary);
        notice = OverlayText(context, "", 13, MobileStyle.Ink);
        notice.SetPadding(0, inset / 2, 0, 0);
        notice.Visibility = ViewStates.Gone;
        card.AddView(notice);
        progress = OverlayText(context, "", 13, MobileStyle.Ink);
        progress.SetMaxLines(2);
        progress.Ellipsize = TextUtils.TruncateAt.End;
        progress.SetPadding(0, inset / 2, 0, 0);
        card.AddView(progress);
        details = OverlayText(context, "", 13, MobileStyle.Ink);
        details.SetPadding(0, inset, 0, 0);
        comparison = new ScrollView(context) { Visibility = ViewStates.Gone };
        comparison.AddView(details);
        card.AddView(comparison, ViewGroup.LayoutParams.MatchParent, Math.Min(screen.Height / 3, MobileStyle.Dp(context, 150)));
        title.Click += (_, _) =>
        {
            bool expand = comparison.Visibility != ViewStates.Visible;
            comparison.Visibility = expand ? ViewStates.Visible : ViewStates.Gone;
            progress.SetMaxLines(expand ? 6 : 2);
        };
    }

    private static TextView OverlayText(Context context, string value, float size, Color color)
    {
        var label = MobileStyle.Text(context, value, size, color);
        float density = context.Resources!.DisplayMetrics!.Density;
        label.SetShadowLayer(1.5f * density, 0, .5f * density, Color.Black);
        return label;
    }

    internal void Show(AdviceDisplay advice)
    {
        title.Text = advice.Title;
        summary.Text = advice.Summary;
        progress.Text = advice.Progress;
        details.Text = advice.Details;
        adviceNotice = advice.Notice;
        UpdateNotice();
        comparison.ScrollTo(0, 0);
        if (attached) return;
        windows.AddView(card, layout);
        attached = true;
    }

    internal void SetVisible(bool visible) => card.Visibility = visible ? ViewStates.Visible : ViewStates.Gone;

    internal void SetCaptureNotice(string? message)
    {
        if (captureNotice == message) return;
        captureNotice = message;
        UpdateNotice();
    }

    private void UpdateNotice()
    {
        string? message = captureNotice ?? adviceNotice;
        notice.Text = message ?? "";
        notice.Visibility = message == null ? ViewStates.Gone : ViewStates.Visible;
    }

    private void Drag(object? sender, View.TouchEventArgs args)
    {
        MotionEvent? touch = args.Event;
        if (touch == null) return;
        args.Handled = true;
        switch (touch.ActionMasked)
        {
            case MotionEventActions.Down:
                touchX = touch.RawX;
                touchY = touch.RawY;
                initialX = layout.X;
                initialY = layout.Y;
                dragging = false;
                break;
            case MotionEventActions.Move:
                int moveX = (int)(touch.RawX - touchX), moveY = (int)(touch.RawY - touchY);
                dragging |= Math.Abs(moveX) + Math.Abs(moveY) > dragThreshold;
                if (!dragging || !attached) break;
                var size = ScreenSize(card.Context!);
                layout.X = Math.Clamp(initialX - moveX, 0, Math.Max(0, size.Width - card.Width));
                layout.Y = Math.Clamp(initialY + moveY, 0, Math.Max(0, size.Height - card.Height));
                windows.UpdateViewLayout(card, layout);
                break;
            case MotionEventActions.Up:
                if (!dragging) title.PerformClick();
                break;
        }
    }

    public void Dispose()
    {
        if (!attached) return;
        windows.RemoveViewImmediate(card);
        attached = false;
    }
}
