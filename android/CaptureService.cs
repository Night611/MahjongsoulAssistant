#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Hardware.Display;
using Android.Media;
using Android.Media.Projection;
using Android.OS;
using Android.Provider;
using Android.Runtime;
using Android.Views;

namespace MahjongAssistant.Mobile;

[Service(Exported = false, ForegroundServiceType = ForegroundService.TypeMediaProjection)]
public sealed class CaptureService : Service
{
    internal const string PermissionResult = "projection-result";
    internal const string PermissionData = "projection-data";
    internal const string SelectedMatchLength = "match-length";
    internal const string UseMortal = "use-mortal";
    internal const string SelectedProfile = "mortal-profile";
    private const string StopCapture = "stop-projection";
    private const string ChannelName = "game-capture";
    private const int NotificationId = 1;
    private const long CaptureStall = 3000;
    private const string Rechecking = "正在重新确认 · 上次建议";
    internal static string Status { get; private set; } = "等待开始实时识别";

    private Handler? ui;
    private Handler? worker;
    private CapturePoll poll = null!;
    private ISharedPreferences rateSettings = null!;
    private int interval;
    private long readStartedAt;
    private HandlerThread? thread;
    private MediaProjection? projection;
    private ProjectionCallback? callback;
    private VirtualDisplay? display;
    private ImageReader? reader;
    private Context? overlayContext;
    private CaptureOverlay? overlay;
    private TableReading? latestFrame;
    private MobileAnalysis? analysis;
    private Task? frameRead;
    private Pixels? pixels;
    private byte[] rgba = Array.Empty<byte>();
    private CancellationTokenSource? decision;
    private int decisionVersion;
    private int streamVersion;
    private int captureDensity;
    private long lastFrameAt;
    private long lastReadableAt;
    private bool captureRetried;
    private string? captureNotice;
    private int stopped;
    private bool gameVisible = true;

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        if (intent?.Action == StopCapture) { StopSelf(); return StartCommandResult.NotSticky; }
        if (worker != null) return StartCommandResult.NotSticky;
        var consent = OperatingSystem.IsAndroidVersionAtLeast(33)
            ? intent?.GetParcelableExtra(PermissionData, Java.Lang.Class.FromType(typeof(Intent))) as Intent
            : intent?.GetParcelableExtra(PermissionData) as Intent;
        int resultCode = intent?.GetIntExtra(PermissionResult, (int)Result.Canceled) ?? (int)Result.Canceled;
        var length = (MatchLength)(intent?.GetIntExtra(SelectedMatchLength, (int)MatchLength.Unknown) ?? (int)MatchLength.Unknown);
        bool useMortal = intent?.GetBooleanExtra(UseMortal, true) ?? true;
        var profile = (MortalProfile)(intent?.GetIntExtra(SelectedProfile, (int)MortalProfile.Light530) ?? (int)MortalProfile.Light530);
        if (consent == null || resultCode != (int)Result.Ok || !Settings.CanDrawOverlays(this))
        {
            StopSelf();
            return StartCommandResult.NotSticky;
        }

        ui = new Handler(Looper.MainLooper!);
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(29))
                StartForeground(NotificationId, ReadoutNotification(), ForegroundService.TypeMediaProjection);
            else StartForeground(NotificationId, ReadoutNotification());
        }
        catch (Exception error)
        {
            End("录屏启动失败 · " + error.Message);
            return StartCommandResult.NotSticky;
        }

        (int Width, int Height) screenSize;
        try
        {
            var displays = (DisplayManager)GetSystemService(DisplayService)!;
            var screen = displays.GetDisplay(Android.Views.Display.DefaultDisplay)
                ?? throw new InvalidOperationException("系统未返回主屏幕。");
            overlayContext = OperatingSystem.IsAndroidVersionAtLeast(31)
                ? CreateWindowContext(screen, (int)WindowManagerTypes.ApplicationOverlay, null)
                : CreateDisplayContext(screen);
            if (overlayContext == null) throw new InvalidOperationException("无法访问当前屏幕。");
            screenSize = CaptureOverlay.ScreenSize(overlayContext);
            captureDensity = (int)overlayContext.Resources!.DisplayMetrics!.DensityDpi;
        }
        catch (Exception error)
        {
            FailOverlay(error);
            return StartCommandResult.NotSticky;
        }

        Status = "正在实时识别 · 请进入横屏四麻牌桌";
        rateSettings = CaptureRate.Settings(this);
        poll = new CapturePoll(this);
        thread = new HandlerThread("麻将识牌");
        thread.Start();
        worker = new Handler(thread.Looper!);
        worker.Post(() => BeginProjection(resultCode, consent, length, useMortal, profile, screenSize));
        return StartCommandResult.NotSticky;
    }

    private Notification ReadoutNotification()
    {
        var manager = (NotificationManager)GetSystemService(NotificationService)!;
        manager.CreateNotificationChannel(new NotificationChannel(ChannelName, "雀魂实时识别", NotificationImportance.Low));
        using var stopIntent = new Intent(this, typeof(CaptureService)).SetAction(StopCapture);
        using var stop = PendingIntent.GetService(this, 0, stopIntent, PendingIntentFlags.Immutable);
        using var panelIntent = new Intent(this, typeof(MainActivity));
        using var panel = PendingIntent.GetActivity(this, 0, panelIntent, PendingIntentFlags.Immutable);
        return new Notification.Builder(this, ChannelName)
            .SetSmallIcon(Resource.Drawable.ic_riichi)
            .SetContentTitle("日麻助手正在识牌")
            .SetContentText("正在读取录屏画面，结束后请停止识别")
            .SetContentIntent(panel)
            .SetOngoing(true)
            .AddAction(new Notification.Action.Builder((Android.Graphics.Drawables.Icon?)null, "停止识别", stop).Build())
            .Build();
    }

    private void BeginProjection(int resultCode, Intent consent, MatchLength length, bool useMortal, MortalProfile profile, (int Width, int Height) screenSize)
    {
        if (Volatile.Read(ref stopped) != 0) return;
        try
        {
            var manager = (MediaProjectionManager)GetSystemService(MediaProjectionService)!;
            projection = manager.GetMediaProjection(resultCode, consent) ?? throw new InvalidOperationException("录屏授权已失效。");
            callback = new ProjectionCallback(this);
            projection.RegisterCallback(callback, worker);
            ResizeCapture(screenSize.Width, screenSize.Height);
            analysis = new MobileAnalysis(this, length, useMortal, profile);
            PollCapture();
        }
        catch (Exception error) { End("录屏初始化失败 · " + error.Message); }
    }

    private void ResizeCapture(int width, int height, bool recover = false)
    {
        if (Volatile.Read(ref stopped) != 0 || width <= 0 || height <= 0) return;
        var size = MobileAnalysis.CaptureSize(width, height);
        if (!recover && reader?.Width == size.Width && reader.Height == size.Height) return;
        var next = ImageReader.NewInstance(size.Width, size.Height, (ImageFormatType)Format.Rgba8888, 2);
        try
        {
            if (display == null)
                display = projection!.CreateVirtualDisplay("雀魂画面", size.Width, size.Height, captureDensity,
                    (DisplayFlags)VirtualDisplayFlags.AutoMirror, next.Surface, null, worker)
                    ?? throw new InvalidOperationException("无法创建录屏画面。");
            else
            {
                if (!recover) display.Resize(size.Width, size.Height, captureDensity);
                display.Surface = next.Surface;
            }
            CloseReader();
            reader = next;
            streamVersion++;
            ui?.Post(() => { latestFrame = null; overlay?.Observe(null); });
            CancelDecision();
            analysis?.ResetTurn();
            lastFrameAt = lastReadableAt = SystemClock.ElapsedRealtime();
            captureRetried = recover;
        }
        catch
        {
            next.Close();
            next.Dispose();
            throw;
        }
    }

    public override void OnConfigurationChanged(Android.Content.Res.Configuration? newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        overlay?.Dispose();
        overlay = null;
        // Older MediaProjection versions do not notify us when the display rotates.
        if (OperatingSystem.IsAndroidVersionAtLeast(34) || overlayContext == null) return;
        worker?.Post(() =>
        {
            if (projection == null || Volatile.Read(ref stopped) != 0) return;
            try
            {
                var size = CaptureOverlay.ScreenSize(overlayContext);
                ResizeCapture(size.Width, size.Height);
            }
            catch (Exception error) { End("屏幕尺寸更新失败 · " + error.Message); }
        });
    }

    private void PollCapture()
    {
        if (Volatile.Read(ref stopped) != 0) return;
        long now = SystemClock.ElapsedRealtime();
        try
        {
            ImageReader? source = reader;
            if (source == null) return;
            MobileAnalysis? current = analysis;
            Pixels? frame;
            using (Image? image = source.AcquireLatestImage())
            {
                if (image == null)
                {
                    RecoverCaptureIfStalled(source, now);
                    return;
                }
                try
                {
                    lastFrameAt = now;
                    captureRetried = false;
                    if (current == null || !gameVisible || image.Width <= image.Height) return;
                    // The analysis task owns the buffer until it returns. Always release the Android image here.
                    if (frameRead != null) return;
                    frame = ReadPixels(image);
                }
                finally { image.Close(); }
            }
            if (frame == null)
            {
                ApplyFrame(null, MatchLength.Unknown, streamVersion, "录屏画面");
                return;
            }
            readStartedAt = now;
            var reading = Task.Run(() => current.ReadFrame(frame));
            frameRead = reading;
            _ = CompleteFrameAsync(reading, streamVersion);
        }
        catch (Java.Lang.IllegalStateException error)
        {
            if (Volatile.Read(ref stopped) != 0) return;
            Android.Util.Log.Warn("日麻助手", error.Message ?? "读帧暂时失败");
            if (reader != null) RecoverCaptureIfStalled(reader, now);
        }
        catch (Exception error) { End("读取雀魂画面失败 · " + error.Message); }
        finally
        {
            if (Volatile.Read(ref stopped) == 0)
            {
                interval = CaptureRate.Read(rateSettings);
                worker?.PostDelayed(poll, interval);
            }
        }
    }

    private void RecoverCaptureIfStalled(ImageReader source, long now)
    {
        if (!gameVisible || now - lastFrameAt < CaptureStall) return;
        SetCaptureNotice("录屏暂未收到新帧 · 上次建议");
        if (captureRetried) return;
        captureRetried = true;
        try { ResizeCapture(source.Width, source.Height, recover: true); }
        catch (Exception error) { Android.Util.Log.Warn("日麻助手", error.ToString()); }
    }

    private async Task CompleteFrameAsync(Task<(TableReading? Table, MatchLength Length)> reading, int version)
    {
        try
        {
            var frame = await reading.ConfigureAwait(false);
            worker?.Post(() => ApplyFrame(frame.Table, frame.Length, version));
        }
        catch (Exception error)
        {
            Android.Util.Log.Warn("日麻助手", error.ToString());
            worker?.Post(() => ApplyFrame(null, MatchLength.Unknown, version, "画面解析"));
        }
    }

    private void ApplyFrame(TableReading? table, MatchLength length, int version, string? failure = null)
    {
        frameRead = null;
        MobileAnalysis? current = analysis;
        if (Volatile.Read(ref stopped) != 0 || version != streamVersion || current == null || !gameVisible) return;
        try
        {
            bool wasActing = current.CanAct;
            Advice? advice = current.AcceptFrame(table, length);
            table = current.Observed;
            ui?.Post(() =>
            {
                if (version != Volatile.Read(ref streamVersion) || Volatile.Read(ref stopped) != 0) return;
                latestFrame = table;
                overlay?.Observe(table);
            });
            long now = SystemClock.ElapsedRealtime();
            // Bring forward the one queued poll for a changed hand or call prompt.
            // The recognizer still needs two matching frames before it can act.
            if (current.NeedsConfirmation && interval > CaptureRate.Fast)
            {
                worker!.RemoveCallbacks(poll);
                worker.PostDelayed(poll, Math.Max(0L, CaptureRate.Fast - (now - readStartedAt)));
            }
            if (table == null)
            {
                if ((wasActing && !current.CanAct) || now - lastReadableAt >= CaptureStall)
                    SetCaptureNotice((failure ?? current.UnsteadyArea) + "未读稳 · 上次建议");
            }
            else
            {
                lastReadableAt = now;
                if (captureNotice != null) SetCaptureNotice(Rechecking);
            }
            if (advice == null)
            {
                if (!current.CanAct && decision != null) CancelDecision();
                return;
            }
            CancelDecision();
            decision = new CancellationTokenSource();
            _ = RecommendAsync(current, advice, decisionVersion, decision.Token);
        }
        catch (Exception error)
        {
            Android.Util.Log.Warn("日麻助手", error.ToString());
            CancelDecision();
            current.ResetTurn();
            SetCaptureNotice("这帧牌桌暂未读稳 · 上次建议");
        }
    }

    private async Task RecommendAsync(MobileAnalysis current, Advice advice, int version, CancellationToken turn)
    {
        try
        {
            await current.RecommendAsync(advice, view => ShowAdvice(view, version), turn).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            if (turn.IsCancellationRequested) return;
            Android.Util.Log.Warn("日麻助手", error.ToString());
            ShowAdvice(AdviceDisplay.From(advice, new MortalEvaluation(null, "Mortal 暂不可用")), version);
        }
    }

    private void ShowAdvice(AdviceDisplay view, int version)
    {
        ui?.Post(() =>
        {
            if (Volatile.Read(ref stopped) != 0 || Volatile.Read(ref decisionVersion) != version) return;
            try
            {
                overlay ??= new CaptureOverlay(overlayContext!, StopSelf);
                Interlocked.CompareExchange(ref captureNotice, null, Rechecking);
                overlay.SetCaptureNotice(Volatile.Read(ref captureNotice));
                overlay.Show(view, latestFrame);
            }
            catch (Exception error) { FailOverlay(error); }
        });
    }

    private void CancelDecision()
    {
        Interlocked.Increment(ref decisionVersion);
        decision?.Cancel();
        decision?.Dispose();
        decision = null;
    }

    private void SetCaptureNotice(string? message)
    {
        if (captureNotice == message) return;
        Volatile.Write(ref captureNotice, message);
        ui?.Post(() => overlay?.SetCaptureNotice(Volatile.Read(ref captureNotice)));
    }

    private Pixels? ReadPixels(Image image)
    {
        Image.Plane[]? planes = image.GetPlanes();
        if (planes?.Length != 1) return null;
        var plane = planes[0];
        var buffer = plane.Buffer!;
        buffer.Rewind();
        int length = buffer.Remaining();
        int width = image.Width, height = image.Height;
        if (rgba.Length < length) rgba = new byte[length];
        buffer.Get(rgba, 0, length);
        if (pixels?.Width != width || pixels.Height != height) pixels = new Pixels(width, height);
        return pixels.CopyRgba(rgba, length, plane.RowStride, plane.PixelStride) ? pixels : null;
    }

    private void ChangeVisibility(bool visible)
    {
        if (gameVisible == visible) return;
        gameVisible = visible;
        streamVersion++;
        CancelDecision();
        analysis?.ResetTurn();
        lastFrameAt = lastReadableAt = SystemClock.ElapsedRealtime();
        captureRetried = false;
        SetCaptureNotice(null);
        ui?.Post(() => { latestFrame = null; overlay?.SetVisible(visible); });
    }

    private void FailOverlay(Exception error)
    {
        Android.Util.Log.Error("日麻助手", error.ToString());
        End(Settings.CanDrawOverlays(this) ? "悬浮窗无法显示，请重新开始实时识别。"
            : "悬浮窗权限已关闭，请在系统设置中开启。");
    }

    private void End(string message)
    {
        ui?.Post(() =>
        {
            if (Volatile.Read(ref stopped) != 0) return;
            Status = message;
            StopSelf();
        });
    }

    private void CloseReader()
    {
        reader?.Close();
        reader?.Dispose();
        reader = null;
    }

    public override void OnDestroy()
    {
        Interlocked.Exchange(ref stopped, 1);
        overlay?.Dispose();
        overlay = null;
        overlayContext?.Dispose();
        overlayContext = null;
        StopForeground(StopForegroundFlags.Remove);
        if (Status.StartsWith("正在实时识别", StringComparison.Ordinal)) Status = "实时识别已停止";
        worker?.Post(() =>
        {
            worker.RemoveCallbacks(poll);
            poll.Dispose();
            CancelDecision();
            if (callback != null) projection?.UnregisterCallback(callback);
            display?.Release();
            display?.Dispose();
            CloseReader();
            projection?.Stop();
            projection?.Dispose();
            MobileAnalysis? closing = analysis;
            analysis = null;
            if (closing != null)
                _ = (frameRead ?? Task.CompletedTask).ContinueWith(_ => closing.Dispose(), TaskScheduler.Default);
            thread?.QuitSafely();
        });
        base.OnDestroy();
    }

    private sealed class CapturePoll(CaptureService owner) : Java.Lang.Object, Java.Lang.IRunnable
    {
        public void Run() => owner.PollCapture();
    }

    private sealed class ProjectionCallback(CaptureService owner) : MediaProjection.Callback
    {
        public override void OnStop() => owner.End("系统已结束录屏");

        public override void OnCapturedContentVisibilityChanged(bool isVisible) => owner.ChangeVisibility(isVisible);

        public override void OnCapturedContentResize(int width, int height)
        {
            try { owner.ResizeCapture(width, height); }
            catch (Exception error) { owner.End("录屏尺寸更新失败 · " + error.Message); }
        }
    }
}
