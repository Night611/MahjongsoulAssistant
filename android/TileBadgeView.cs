#nullable enable
using System;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Rectangle = System.Drawing.Rectangle;

namespace MahjongAssistant.Mobile;

internal static class HintSettings
{
    private const string DisplayKey = "above-tiles", StyleKey = "play-style";
    internal static bool Above(ISharedPreferences settings) => settings.GetBoolean(DisplayKey, false);
    internal static PlayStyle Style(ISharedPreferences settings) =>
        (PlayStyle)Math.Clamp(settings.GetInt(StyleKey, 0), 0, DiscardHints.Styles.Length - 1);

    internal static void SetAbove(ISharedPreferences settings, bool value)
    {
        if (Above(settings) == value) return;
        using var editor = settings.Edit()!;
        editor.PutBoolean(DisplayKey, value);
        editor.Apply();
    }

    internal static void SetStyle(ISharedPreferences settings, PlayStyle value)
    {
        if (Style(settings) == value) return;
        using var editor = settings.Edit()!;
        editor.PutInt(StyleKey, (int)value);
        editor.Apply();
    }
}

// Two small, non-interactive windows. The draggable panel remains separate.
internal sealed class TileBadgeView : View
{
    private readonly IWindowManager windows;
    private readonly WindowManagerLayoutParams layout;
    private readonly bool primary;
    private bool attached;
    private string label = "";

    internal TileBadgeView(Context context, IWindowManager windows, bool primary) : base(context)
    {
        this.windows = windows;
        this.primary = primary;
        layout = new WindowManagerLayoutParams(1, 1, WindowManagerTypes.ApplicationOverlay,
            WindowManagerFlags.NotFocusable | WindowManagerFlags.NotTouchable |
            WindowManagerFlags.LayoutInScreen | WindowManagerFlags.LayoutNoLimits, Format.Translucent)
        {
            Gravity = GravityFlags.Top | GravityFlags.Left,
            Alpha = .78f
        };
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
            layout.LayoutInDisplayCutoutMode = LayoutInDisplayCutoutMode.Always;
        else if (OperatingSystem.IsAndroidVersionAtLeast(28))
            layout.LayoutInDisplayCutoutMode = LayoutInDisplayCutoutMode.ShortEdges;
    }

    internal void Place(Rectangle bounds, string text)
    {
        if (bounds.IsEmpty) { HideBadge(); return; }
        bool move = layout.X != bounds.X || layout.Y != bounds.Y || layout.Width != bounds.Width || layout.Height != bounds.Height;
        layout.X = bounds.X;
        layout.Y = bounds.Y;
        layout.Width = bounds.Width;
        layout.Height = bounds.Height;
        if (label != text) { label = text; Invalidate(); }
        Visibility = ViewStates.Visible;
        if (!attached)
        {
            windows.AddView(this, layout);
            attached = true;
        }
        else if (move) windows.UpdateViewLayout(this, layout);
    }

    internal void HideBadge()
    {
        if (attached) Visibility = ViewStates.Gone;
    }

    internal void Detach()
    {
        if (attached) windows.RemoveViewImmediate(this);
        attached = false;
        layout.Dispose();
        Dispose();
    }

    protected override void OnDraw(Canvas canvas)
    {
        float w = Width, h = Height * .82f, r = w * .09f;
        using var paint = new Paint(PaintFlags.AntiAlias);
        using var pointer = new Path();
        pointer.MoveTo(w * .39f, h - 1);
        pointer.LineTo(w / 2, Height);
        pointer.LineTo(w * .61f, h - 1);
        pointer.Close();
        paint.Color = primary ? Color.Rgb(255, 203, 70) : Color.Rgb(28, 116, 215);
        canvas.DrawPath(pointer, paint);
        canvas.DrawRoundRect(0, 0, w, h, r, r, paint);
        paint.SetStyle(Paint.Style.Stroke);
        paint.StrokeWidth = Math.Max(1, w * .023f);
        paint.Color = primary ? Color.Rgb(255, 246, 185) : Color.Rgb(141, 218, 255);
        canvas.DrawRoundRect(1, 1, w - 1, h - 1, r, r, paint);
        paint.SetStyle(Paint.Style.Fill);
        paint.Color = primary ? Color.Rgb(53, 34, 3) : Color.White;
        paint.FakeBoldText = true;
        paint.TextAlign = Paint.Align.Center;
        paint.TextSize = h * .74f;
        paint.TextSize *= Math.Min(1f, w * .88f / paint.MeasureText(label));
        canvas.DrawText(label, w / 2, (h - paint.Ascent() - paint.Descent()) / 2, paint);
    }
}
