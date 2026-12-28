#nullable enable
using System;
using System.IO;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Media.Projection;
using Android.OS;
using Android.Provider;
using Android.Views;
using Android.Widget;

namespace MahjongAssistant.Mobile;

[Activity(Label = "日麻助手", MainLauncher = true, Exported = true)]
public sealed class MainActivity : Activity
{
    private const int ShareGame = 1;
    private const int SelectImage = 2;
    private TextView status = null!;
    private TextView result = null!;
    private Spinner format = null!;
    private Spinner strategy = null!;
    private Spinner displayMode = null!;
    private Spinner playStyle = null!;
    private AdviceDisplay? lastImage;
    private bool readingImage;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        var scroll = new ScrollView(this);
        scroll.SetFitsSystemWindows(true);
        scroll.SetBackgroundColor(MobileStyle.Background);
        var page = new LinearLayout(this) { Orientation = Orientation.Vertical };
        int inset = MobileStyle.Dp(this, 18);
        page.SetPadding(inset, inset, inset, inset);
        scroll.AddView(page);
        page.AddView(MobileStyle.Text(this, "日麻助手", 27, MobileStyle.Ink));
        status = MobileStyle.Text(this, "", 14, MobileStyle.Muted);
        status.SetPadding(0, inset / 2, 0, inset);
        page.AddView(status);

        format = new Spinner(this);
        var lengths = new ArrayAdapter<string>(this, Android.Resource.Layout.SimpleSpinnerItem,
            new[] { "自动识别赛制", "手选东风", "手选半庄" });
        lengths.SetDropDownViewResource(Android.Resource.Layout.SimpleSpinnerDropDownItem);
        format.Adapter = lengths;
        format.Id = View.GenerateViewId();
        format.SetSelection(savedInstanceState?.GetInt("match-format") ?? 0);
        page.AddView(format);

        strategy = new Spinner(this) { ContentDescription = "推荐策略" };
        var strategies = new ArrayAdapter<string>(this, Android.Resource.Layout.SimpleSpinnerItem,
            new[] { "Mortal-S42 · 轻防 530", "Mortal-S42 · 分场攻防", "Mortal-S42 · 原版", "本地规则" });
        strategies.SetDropDownViewResource(Android.Resource.Layout.SimpleSpinnerDropDownItem);
        strategy.Adapter = strategies;
        strategy.Id = View.GenerateViewId();
        strategy.SetSelection(savedInstanceState?.GetInt("strategy") ?? 0);
        page.AddView(strategy);

        var settings = CaptureRate.Settings(this);
        displayMode = Choice("实时显示", new[] { "显示 · 悬浮面板", "显示 · 牌上前两名" },
            HintSettings.Above(settings) ? 1 : 0, i => HintSettings.SetAbove(settings, i == 1));
        playStyle = Choice("弃牌偏好", new[] { "弃牌 · 自动", "弃牌 · 进攻", "弃牌 · 防守" },
            (int)HintSettings.Style(settings), i =>
            {
                HintSettings.SetStyle(settings, (PlayStyle)i);
                if (lastImage != null) DisplayImage(lastImage);
            });
        page.AddView(displayMode);
        page.AddView(playStyle);
        var intervals = new[] { CaptureRate.Default, CaptureRate.Slow, CaptureRate.Fast };
        var rate = new Spinner(this) { ContentDescription = "读牌间隔" };
        var rates = new ArrayAdapter<string>(this, Android.Resource.Layout.SimpleSpinnerItem,
            new[] { "省电 · 每 0.6 秒读牌", "更省电 · 每 1 秒读牌", "快速 · 每 0.23 秒读牌" });
        rates.SetDropDownViewResource(Android.Resource.Layout.SimpleSpinnerDropDownItem);
        rate.Adapter = rates;
        rate.SetSelection(Array.IndexOf(intervals, CaptureRate.Read(settings)));
        rate.ItemSelected += (_, e) => CaptureRate.Save(settings, intervals[e.Position]);
        page.AddView(rate);

        var live = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        AddAction(live, "开始实时", RequestProjection);
        AddAction(live, "停止实时", () => StopService(new Intent(this, typeof(CaptureService))));
        page.AddView(live);
        var photos = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        AddAction(photos, "示例牌局", () => _ = ReadImage(null));
        AddAction(photos, "打开图片", () =>
        {
            using var pick = new Intent(Intent.ActionOpenDocument);
            pick.AddCategory(Intent.CategoryOpenable);
            pick.SetType("image/*");
            StartActivityForResult(pick, SelectImage);
        });
        page.AddView(photos);
        result = MobileStyle.Text(this, OperatingSystem.IsAndroidVersionAtLeast(34)
            ? "录屏时优先选择「单个应用」并选择雀魂。如仅支持整个屏幕，请注意保护隐私。"
            : "授权后将录制整个屏幕，请隐藏敏感通知，切到雀魂横屏，结束后停止录屏。", 15, MobileStyle.Ink);
        result.SetPadding(inset, inset, inset, inset);
        result.Background = MobileStyle.Surface(this);
        var card = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
            { TopMargin = inset };
        page.AddView(result, card);
        SetContentView(scroll);
    }

    protected override void OnSaveInstanceState(Bundle outState)
    {
        outState.PutInt("match-format", format.SelectedItemPosition);
        outState.PutInt("strategy", strategy.SelectedItemPosition);
        base.OnSaveInstanceState(outState);
    }

    protected override void OnResume()
    {
        base.OnResume();
        status.Text = CaptureService.Status;
        var settings = CaptureRate.Settings(this);
        displayMode.SetSelection(HintSettings.Above(settings) ? 1 : 0);
        playStyle.SetSelection((int)HintSettings.Style(settings));
    }

    private Spinner Choice(string name, string[] values, int selected, Action<int> change)
    {
        var picker = new Spinner(this) { ContentDescription = name };
        var adapter = new ArrayAdapter<string>(this, Android.Resource.Layout.SimpleSpinnerItem, values);
        adapter.SetDropDownViewResource(Android.Resource.Layout.SimpleSpinnerDropDownItem);
        picker.Adapter = adapter;
        picker.SetSelection(selected);
        picker.ItemSelected += (_, e) => change(e.Position);
        return picker;
    }

    private void DisplayImage(AdviceDisplay image)
    {
        var advice = image.WithStyle(HintSettings.Style(CaptureRate.Settings(this)));
        lastImage = advice;
        result.Text = String.Join("\n", advice.Title, advice.Summary,
            advice.Notice == null ? advice.Progress : advice.Notice + "\n" + advice.Progress, "", advice.Details);
    }

    private void AddAction(LinearLayout row, string label, Action action)
    {
        var button = new Button(this) { Text = label };
        button.Click += (_, _) => action();
        row.AddView(button, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
    }

    private void RequestProjection()
    {
        if (!Settings.CanDrawOverlays(this))
        {
            status.Text = "请给日麻助手开启悬浮窗权限，返回后再次点「开始实时」。";
            using var settings = new Intent(Settings.ActionManageOverlayPermission, Android.Net.Uri.Parse("package:" + PackageName));
            StartActivity(settings);
            return;
        }
        StopService(new Intent(this, typeof(CaptureService)));
        var manager = (MediaProjectionManager)GetSystemService(MediaProjectionService)!;
        StartActivityForResult(manager.CreateScreenCaptureIntent(), ShareGame);
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (resultCode != Result.Ok || data == null) return;
        if (requestCode == ShareGame)
        {
            using var start = new Intent(this, typeof(CaptureService));
            start.PutExtra(CaptureService.PermissionResult, (int)resultCode);
            start.PutExtra(CaptureService.PermissionData, data);
            start.PutExtra(CaptureService.SelectedMatchLength, (int)MatchLengthFromPicker());
            start.PutExtra(CaptureService.UseMortal, strategy.SelectedItemPosition != 3);
            start.PutExtra(CaptureService.SelectedProfile, (int)ProfileFromPicker());
            try
            {
                StartForegroundService(start);
                status.Text = "录屏已授权，切到雀魂横屏四麻牌桌。";
            }
            catch (Exception error)
            {
                status.Text = "录屏启动失败 · " + error.Message;
            }
        }
        else if (requestCode == SelectImage && data.Data is Android.Net.Uri uri)
            _ = ReadImage(() => ContentResolver!.OpenInputStream(uri) ?? throw new IOException("无法打开图片。"));
    }

    private async Task ReadImage(Func<Stream>? open)
    {
        if (readingImage) return;
        readingImage = true;
        status.Text = open == null ? "正在分析示例牌局…" : "正在识别截图…";
        MatchLength length = MatchLengthFromPicker();
        bool useMortal = strategy.SelectedItemPosition != 3;
        var profile = ProfileFromPicker();
        try
        {
            AdviceDisplay advice = await Task.Run(() =>
            {
                using var analysis = new MobileAnalysis(this, length, useMortal, profile);
                if (open == null) return analysis.AnalyzeTable(TableReading.Example(length));
                using var stream = open();
                return analysis.AnalyzeImage(stream);
            });
            if (IsDestroyed) return;
            DisplayImage(advice);
            status.Text = open == null ? "示例牌局 · 模拟手牌" : "截图分析完成";
        }
        catch (Exception error)
        {
            if (!IsDestroyed) status.Text = error.Message;
        }
        finally { readingImage = false; }
    }

    private MortalProfile ProfileFromPicker() => strategy.SelectedItemPosition switch
    {
        0 => MortalProfile.Light530,
        1 => MortalProfile.ByMatch,
        _ => MortalProfile.Original
    };

    private MatchLength MatchLengthFromPicker() => format.SelectedItemPosition switch
    {
        1 => MatchLength.East,
        2 => MatchLength.South,
        _ => MatchLength.Unknown
    };
}

internal static class MobileStyle
{
    internal static readonly Color Background = Color.Rgb(17, 23, 31);
    internal static readonly Color Ink = Color.Rgb(239, 245, 247);
    internal static readonly Color Muted = Color.Rgb(165, 185, 196);
    internal static readonly Color Accent = Color.Rgb(132, 224, 195);

    internal static int Dp(Context context, int size) => (int)Math.Round(size * context.Resources!.DisplayMetrics!.Density);

    internal static TextView Text(Context context, string value, float size, Color color)
    {
        var label = new TextView(context) { Text = value, TextSize = size };
        label.SetTextColor(color);
        return label;
    }

    internal static GradientDrawable Surface(Context context)
    {
        var shape = new GradientDrawable();
        shape.SetColor(Color.Rgb(25, 40, 47));
        shape.SetCornerRadius(Dp(context, 12));
        shape.SetStroke(Dp(context, 1), Color.Rgb(48, 65, 76));
        return shape;
    }
}
