#nullable enable
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Android.Content;
using Android.Graphics;
using Path = System.IO.Path;

namespace MahjongAssistant.Mobile;

internal sealed class MobileAnalysis : IDisposable
{
    internal const int CaptureWidth = 1600;
    private static readonly DiscardPolicy Policy = DiscardStrategy.Automatic;
    private const string RiverModel = "blue-river.onnx";
    private static readonly object AssetLock = new();
    private readonly BoardVision vision;
    private readonly YoloRiverDetector detector;
    private readonly MortalAdvisor? mortal;
    private readonly MatchLengthTracker lengths = new();
    private readonly TurnTracker turns = new();
    private readonly MatchLength manualLength;
    private readonly MortalProfile profile;

    internal MobileAnalysis(Context context, MatchLength length, bool useMortal, MortalProfile profile)
    {
        this.profile = profile;
        string riverPath = Path.Combine(context.FilesDir!.AbsolutePath, RiverModel);
        try { ExtractAsset(context, RiverModel); }
        catch (IOException error) { Android.Util.Log.Warn("日麻助手", error.Message); }
        detector = new YoloRiverDetector(riverPath);
        vision = new BoardVision(detector);
        manualLength = length;
        if (useMortal)
        {
            mortal = new MortalAdvisor(() => ExtractAsset(context, MortalAdvisor.ModelFile));
            mortal.WarmUp();
        }
    }

    private static string ExtractAsset(Context context, string asset)
    {
        string path = Path.Combine(context.FilesDir!.AbsolutePath, asset);
        lock (AssetLock)
        {
            if (!File.Exists(path) || (context.ApplicationInfo?.SourceDir is string apk
                && File.GetLastWriteTimeUtc(path) < File.GetLastWriteTimeUtc(apk)))
            {
                using (Stream source = context.Assets!.Open(asset))
                using (FileStream copy = File.Create(path + ".new")) source.CopyTo(copy);
                File.Move(path + ".new", path, overwrite: true);
            }
        }
        return path;
    }

    internal (TableReading? Table, MatchLength Length) ReadFrame(Pixels pixels)
    {
        TableReading? reading = vision.Read(pixels, null);
        return (reading, vision.DetectedLength);
    }

    internal Advice? AcceptFrame(TableReading? reading, MatchLength length)
    {
        if (lengths.Accept(reading, length)) turns.Reset();
        return turns.Accept(reading?.WithLength(manualLength == MatchLength.Unknown ? lengths.Length : manualLength), Policy);
    }

    internal bool CanAct => turns.CanAct;
    internal TableReading? Observed => turns.Observed;
    internal bool NeedsConfirmation => turns.NeedsConfirmation;
    internal string UnsteadyArea => vision.UnsteadyArea;
    internal void ResetTurn() => turns.Reset();

    internal Task RecommendAsync(Advice advice, Action<AdviceDisplay> publish, CancellationToken turn)
    {
        if (mortal != null)
            return mortal.EvaluateLiveAsync(advice, evaluation => publish(AdviceDisplay.From(advice, evaluation, profile: profile)), turn);
        if (!turn.IsCancellationRequested) publish(AdviceDisplay.From(advice, null));
        return Task.CompletedTask;
    }

    internal AdviceDisplay AnalyzeImage(Stream stream)
    {
        using Bitmap bitmap = BitmapFactory.DecodeStream(stream) ?? throw new InvalidDataException("这张图片无法打开。");
        var size = CaptureSize(bitmap.Width, bitmap.Height);
        using Bitmap? scaled = size == (bitmap.Width, bitmap.Height) ? null
            : Bitmap.CreateScaledBitmap(bitmap, size.Width, size.Height, true);
        Bitmap image = scaled ?? bitmap;
        var frame = new Pixels(image.Width, image.Height);
        image.GetPixels(frame.Data, 0, frame.Width, 0, 0, frame.Width, frame.Height);
        TableReading? reading = vision.Read(frame, null);
        if (reading == null) throw new InvalidDataException(vision.Feedback);
        return AnalyzeTable(reading);
    }

    internal AdviceDisplay AnalyzeTable(TableReading reading)
    {
        if (manualLength != MatchLength.Unknown) reading = reading.WithLength(manualLength);
        var advice = new Advice(reading, policy: Policy);
        return AdviceDisplay.From(advice, mortal?.EvaluateAsync(advice, 35000).GetAwaiter().GetResult(), profile: profile);
    }

    internal static (int Width, int Height) CaptureSize(int width, int height)
    {
        double scale = Math.Min(1, (double)CaptureWidth / Math.Max(width, height));
        return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }

    public void Dispose()
    {
        mortal?.Dispose();
        detector.Dispose();
    }
}

internal sealed record AdviceDisplay(string Title, string Summary, string Progress, string Details, string? Notice,
    Advice Original, MortalEvaluation? Evaluation, PlayStyle Style, TileHint[] Hints, MortalProfile Profile)
{
    internal AdviceDisplay WithStyle(PlayStyle style) => Style == style ? this : From(Original, Evaluation, style, Profile);

    internal static AdviceDisplay From(Advice advice, MortalEvaluation? evaluation, PlayStyle style = PlayStyle.Auto,
        MortalProfile profile = MortalProfile.Original)
    {
        TableReading table = advice.Table;
        MortalSuggestion? suggestion = evaluation?.Suggestion;
        CallChoice? call = suggestion == null ? advice.Call?.Recommendation : suggestion.Call;
        string policyStatus = "";
        DesktopForecast? forecast = style == PlayStyle.Auto && profile != MortalProfile.Original
            && suggestion?.Discard != null && !advice.SelfRiichi ? new DesktopForecast(advice) : null;
        var hints = forecast == null ? DiscardHints.Rank(advice, evaluation, style)
            : RankedDefense.Rank(advice, evaluation, forecast, profile, out policyStatus);
        DiscardRisk ShownRisk(DiscardOption option) => forecast?.Active == true ? forecast.Risk(option)
            : advice.DiscardRiskFor(option, advice.Policy);
        DiscardOption? cut = call != null ? call.Discard : hints.FirstOrDefault()?.Option;
        string title = call != null ? "建议" + call.Name
            : cut != null ? (hints[0].Riichi ? "建议立直 · 切 " : "建议切 ") + Tiles.Name(cut.Face)
            : advice.Call != null ? advice.Call.Prompt
            : advice.Completed?.Tsumo != null ? "可自摸" : advice.Completed?.Uncertain == true ? "待确认役种"
            : table.CanDiscard ? "待出牌" : "等待摸牌";
        int shanten = call?.Shanten ?? cut?.Shanten ?? advice.Shanten;
        string risk = cut == null ? "" : "   放铳估算 " + Risk(ShownRisk(cut).Probability);
        string? notice = suggestion == null && evaluation?.Reason is string reason ? "Mortal-S42 · " + reason : null;
        string source = suggestion != null ? "Mortal-S42" : notice != null ? "临时规则" : "本地规则";
        if (policyStatus.Length > 0) source += " · " + policyStatus;
        if (style != PlayStyle.Auto && hints.Length > 0) source += " · " + DiscardHints.Styles[(int)style];
        string summary = source + "  ·  " + (shanten == 0 ? "听牌" : shanten < 0 ? "已成形" : shanten + " 向听") + risk;
        if (advice.Call != null && (call != null || cut != null)) summary = advice.Call.Prompt + "  ·  " + summary;
        if (hints.Length > 0) summary += "\n" + DiscardHints.Summary(hints);
        Draw[] effective = call?.Draws ?? cut?.Draws ?? advice.WaitingDraws;
        string progress = effective.Length > 0 ? "进张  " + String.Join("  ", effective.Select(draw => Tiles.Name(draw.Kind) + "×" + draw.Unseen))
            : (suggestion == null ? advice.Call?.PassReason : null) ?? (shanten < 0 ? "" : "当前没有可确认的进张");
        if (advice.Call?.Win == true)
        {
            progress = table.Offer?.Target is RiverTile target
                ? Advice.OpponentNames[(int)target.Seat - 1] + "打出" + Tiles.Name(target.Face)
                : advice.Completed?.Tsumo ?? "请核对游戏和牌按钮";
            if (advice.Call.OptionsText.Length > 0) progress += "  ·  另有 " + advice.Call.OptionsText;
        }
        else if (advice.Call?.Pending == true) progress = "请核对当前操作和牌面";
        else if (call != null && call.UsedText.Length > 0) progress = "使用 " + call.UsedText;
        string doras = "宝牌  " + String.Join("、", table.Indicators.Select(Tiles.DoraAfter).Select(Tiles.Name));
        MatchLength length = table.Match?.Length ?? table.DetectedLength;
        string mode = length == MatchLength.East ? "东风" : length == MatchLength.South ? "半庄" : "赛制待确认";
        string tableStatus = mode + "  ·  " + (table.UsesYoloRiver ? "YOLO 牌河" : "牌河") + " " + table.River.Length + " 张";
        string candidates = advice.Call == null || advice.Call.Win || advice.Call.Pending || advice.Call.Choices.Length == 0
            ? "" : String.Join("\n", advice.Call.OrderedChoices(call).Select(choice =>
            choice.Description + "  ·  " + (choice.Shanten == 0 ? "听牌" : choice.Shanten + " 向听")
            + (choice.Discard == null ? "" : "  ·  后切" + Tiles.Name(choice.Discard.Face)))) + "\n\n";
        string cuts = advice.Call?.RiichiCuts(advice) ?? "";
        if (cuts.Length > 0) candidates = cuts + "\n" + candidates;
        string rows = String.Join("\n", advice.Options.Select(option => Tiles.Name(option.Face) + "  ·  放铳 "
            + Risk(ShownRisk(option).Probability)
            + (table.CanDiscard && advice.CanDiscard(option.Face) ? "   " + option.Shanten + " 向听  ·  " + option.Unseen + " 张进张" : "")));
        return new AdviceDisplay(title, summary, progress, doras + "\n" + tableStatus + "\n\n" + candidates + rows, notice,
            advice, evaluation, style, hints, profile);
    }

    private static string Risk(double probability) => probability.ToString(probability is > 0 and < .001 ? "0.00%" : "0.0%", CultureInfo.InvariantCulture);
}
