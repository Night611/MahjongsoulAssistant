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
    private readonly ISharedPreferences settings;
    private readonly TextView displayButton, styleButton;
    private readonly TileBadgeView[] badges;
    private readonly System.Drawing.Rectangle screenBounds;
    private AdviceDisplay? current;
    private TableReading? observed;
    private bool above;
    private bool badgeFailure;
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
        settings = CaptureRate.Settings(context);
        badges = new[] { new TileBadgeView(context, windows, true), new TileBadgeView(context, windows, false) };
        int inset = MobileStyle.Dp(context, 10);
        dragThreshold = MobileStyle.Dp(context, 8);
        var screen = ScreenSize(context);
        screenBounds = new System.Drawing.Rectangle(0, 0, screen.Width, screen.Height);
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
        var controls = new LinearLayout(context) { Orientation = Orientation.Horizontal };
        displayButton = OverlayText(context, "", 13, MobileStyle.Accent);
        styleButton = OverlayText(context, "", 13, MobileStyle.Accent);
        foreach (var button in new[] { displayButton, styleButton })
        {
            button.Gravity = GravityFlags.Center;
            controls.AddView(button, new LinearLayout.LayoutParams(0, MobileStyle.Dp(context, 36), 1));
        }
        displayButton.Click += (_, _) =>
        {
            HintSettings.SetAbove(settings, !above);
            badgeFailure = false;
            Observe(observed);
        };
        styleButton.Click += (_, _) =>
        {
            HintSettings.SetStyle(settings, (PlayStyle)(((int)HintSettings.Style(settings) + 1) % DiscardHints.Styles.Length));
            Observe(observed);
        };
        card.AddView(controls);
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
            RefreshBadges();
        };
    }

    private static TextView OverlayText(Context context, string value, float size, Color color)
    {
        var label = MobileStyle.Text(context, value, size, color);
        float density = context.Resources!.DisplayMetrics!.Density;
        label.SetShadowLayer(1.5f * density, 0, .5f * density, Color.Black);
        return label;
    }

    internal void Show(AdviceDisplay advice, TableReading? latest)
    {
        observed = latest;
        above = HintSettings.Above(settings);
        current = advice = advice.WithStyle(HintSettings.Style(settings));
        styleButton.Text = "弃牌 · " + DiscardHints.Styles[(int)advice.Style] + " ↻";
        summary.Text = advice.Summary;
        progress.Text = advice.Progress;
        details.Text = advice.Details;
        adviceNotice = advice.Notice;
        UpdateNotice();
        comparison.ScrollTo(0, 0);
        RefreshBadges();
        if (attached) return;
        windows.AddView(card, layout);
        attached = true;
    }

    internal void Observe(TableReading? table)
    {
        observed = table;
        if (current != null && (HintSettings.Above(settings) != above || HintSettings.Style(settings) != current.Style))
            Show(current, table);
        else RefreshBadges();
    }

    private void RefreshBadges()
    {
        bool shown = false;
        bool pending = current != null && !DiscardHints.SameDecision(current.Original.Table, observed);
        bool active = above && card.Visibility == ViewStates.Visible && captureNotice == null && !pending
            && current != null && current.Hints.Length > 0 && observed?.Layout != null;
        try
        {
            for (int i = 0; i < badges.Length; i++)
            {
                if (!active || badgeFailure || i >= current!.Hints.Length) { badges[i].HideBadge(); continue; }
                var hint = current.Hints[i];
                var bounds = observed!.Layout.Badge(hint.Slot, screenBounds);
                badges[i].Place(bounds, hint.Label);
                shown |= !bounds.IsEmpty;
            }
        }
        catch (Exception error)
        {
            // Keep the original panel usable if the device denies extra overlay windows.
            Android.Util.Log.Warn("日麻助手", error.Message);
            badgeFailure = true;
            foreach (var badge in badges) badge.HideBadge();
            shown = false;
        }
        bool compact = above && ((shown && current?.Original.Call == null) || pending)
            && comparison.Visibility != ViewStates.Visible;
        summary.Visibility = progress.Visibility = compact ? ViewStates.Gone : ViewStates.Visible;
        string mode = !above ? "显示 · 面板 ↻" : active && !shown ? "牌上 · 暂用面板" : "显示 · 牌上 ↻";
        if (displayButton.Text != mode) displayButton.Text = mode;
        if (current == null) return;
        string heading = compact && pending
            ? (observed != null && !observed.CanDiscard && observed.Offer == null ? "等待摸牌" : "等待读牌")
            : compact && current.Evaluation?.Suggestion != null ? "S42 · " + current.Title.Replace("建议", "")
            : current.Title;
        if (title.Text != heading) title.Text = heading;
    }

    internal void SetVisible(bool visible)
    {
        card.Visibility = visible ? ViewStates.Visible : ViewStates.Gone;
        observed = null;
        RefreshBadges();
    }

    internal void SetCaptureNotice(string? message)
    {
        if (captureNotice == message) return;
        captureNotice = message;
        UpdateNotice();
        RefreshBadges();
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
        foreach (var badge in badges) badge.Detach();
        if (!attached) return;
        windows.RemoveViewImmediate(card);
        attached = false;
    }
}
