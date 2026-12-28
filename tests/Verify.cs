using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace MahjongAssistant
{
    internal static partial class Verify
    {
        private const string FirstHand = "2m 0m 6m 7m 9m 1p 4p 7p 9p 7s 1z 2z 5z 5p";
        private const string OpenHand = "3m 4m 7m 7m 0p 6p 7p 4s 5s 6s";

        [STAThread]
        private static int Main(string[] args)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            string root = args[0];
            try
            {
                WindowCapture.InitializeDpi();
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                CheckOfflineDemo(root, args);
                CheckPrompts(root, args.Contains("--mortal"));
                if (!Directory.Exists(Path.Combine(root, "samples")))
                {
                    if (args.Any(a => a.StartsWith("--") && a != "--mortal" && a != "--yolo"))
                        throw new InvalidOperationException("此专项测试需要本地截图素材，发布包不含截图。");
                    CheckYaku();
                    CheckCallYakuPaths();
                    CheckScoring();
                    CheckSituationalScoring();
                    CheckDrawSettlementValue();
                    CheckDrawForecasts();
                    CheckKanOffers();
                    CheckRiichiKan();
                    return 0;
                }
                string firstPath = Path.Combine(root, "samples", "first-draw.png");
                string ponPath = Path.Combine(root, "samples", "after-pon.png");
                string riichiPath = Path.Combine(root, "samples", "riichi.png");
                using (var first = new Bitmap(firstPath))
                using (var pon = new Bitmap(ponPath))
                using (var riichi = new Bitmap(riichiPath))
                using (var called = PackDraw(pon))
                {
                    Advice firstAdvice = CheckFirst(Read(first));
                    Advice ponAdvice = CheckPon(Read(pon));
                    Advice riichiAdvice = CheckRiichi(Read(riichi));
                    CheckChiOffer(riichiAdvice);
                    CheckResized(first);
                    CheckDefense(firstAdvice.Table);
                    Advice opponentExample = CheckUnifiedModel(CheckOpponentModel(firstAdvice.Table));
                    CheckEastMatchPosition(firstAdvice.Table);
                    CheckMatchLength(root, first, args.Contains("--preview"));
                    CheckYaku();
                    CheckCallYakuPaths();
                    CheckScoring();
                    CheckSituationalScoring();
                    CheckDrawSettlementValue();
                    Advice oneAway = CheckDrawForecasts();
                    CheckDrawUpdates(riichiAdvice.Table, ponAdvice.Table, firstAdvice.Table);
                    Advice callAdvice = CheckCall(Read(called));
                    CheckCallUpdates(callAdvice.Table, ponAdvice.Table);
                    CheckKanOffers();
                    CheckRiichiKan();
                    if (args.Contains("--mortal")) CheckMortal(root, firstPath, args.Contains("--preview"), args.Contains("--window") ? pon : null,
                        riichi, called, firstAdvice, ponAdvice, callAdvice, riichiAdvice);
                    if (args.Contains("--window"))
                    {
                        CheckWindow(pon, riichi);
                        CheckWindow(called, riichi, afterCall: true, policy: DiscardStrategy.Automatic);
                    }
                    if (args.Contains("--yolo")) CheckYolo(root, first, args.Contains("--window"));
                    if (args.Contains("--preview")) Preview(root, firstPath, opponentExample, firstAdvice, ponAdvice, riichiAdvice, oneAway);
                    int promptSample = Array.IndexOf(args, "--call-sample");
                    if (promptSample >= 0) CheckPromptSample(root, args[promptSample + 1], args.Contains("--preview"));
                    int rulesSample = Array.IndexOf(args, "--rules-sample");
                    if (rulesSample >= 0) CheckRulesSample(root, args[rulesSample + 1]);
                    int mobileSample = Array.IndexOf(args, "--mobile-sample");
                    if (mobileSample >= 0) CheckMobileSample(root, args[mobileSample + 1], args.Contains("--mortal"));
                    int mobileLiveSample = Array.IndexOf(args, "--mobile-live-sample");
                    if (mobileLiveSample >= 0) CheckMobileLiveSample(root, args[mobileLiveSample + 1]);
                    int mobileMeldSample = Array.IndexOf(args, "--mobile-meld-sample");
                    if (mobileMeldSample >= 0) CheckMobileMeldSample(root, args[mobileMeldSample + 1]);
                    int mobileKanSample = Array.IndexOf(args, "--mobile-kan-sample");
                    if (mobileKanSample >= 0) CheckMobileKanSample(root, args[mobileKanSample + 1]);
                    int mobileRoundSamples = Array.IndexOf(args, "--mobile-round-samples");
                    if (mobileRoundSamples >= 0) CheckMobileRoundSamples(root, args[mobileRoundSamples + 1], args[mobileRoundSamples + 2]);
                    int mobileScoreSamples = Array.IndexOf(args, "--mobile-score-samples");
                    if (mobileScoreSamples >= 0) CheckMobileScoreSamples(root, args[mobileScoreSamples + 1], args[mobileScoreSamples + 2], args[mobileScoreSamples + 3]);
                    int meldCorpus = Array.IndexOf(args, "--meld-corpus");
                    if (meldCorpus >= 0) CheckMeldCorpus(args[meldCorpus + 1]);
                    if (meldCorpus >= 0 && args.Contains("--mortal")) CheckLateRecovery(root, args[meldCorpus + 1]);
                }
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowLong(IntPtr window, int index);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

        private static void CheckForecast(string root, string[] args)
        {
            CheckRankedDefense();
            var table = DesktopForecast.Example(MatchLength.South);
            var sample = new Advice(table);
            var forecast = new DesktopForecast(sample);
            Require(forecast.Players.All(p => p.Reliable) && forecast.Players[1].Tenpai == 1
                && forecast.Players[0].Tenpai < 1 && forecast.Players[2].Tenpai < 1, "对家立直独立于两侧");
            foreach (var player in forecast.Players)
            {
                Require(player.Tenpai >= 0 && player.Tenpai <= 1 && Enumerable.Range(0,34).All(k =>
                    player.Held[k] >= 0 && player.Held[k] <= 1 && player.Ron[k] >= 0
                    && player.Ron[k] <= player.Tenpai && (player.Input.Discards[k] == 0 || player.Ron[k] == 0)),
                    "网络输出在合法范围内且现物风险为零");
                var network = new ForecastNetwork(player.Input);
                foreach (int k in new[] { 0,8,9,17,18,26,27,33,0 })
                {
                    double held,ron;
                    network.Tile(k,out held,out ron);
                    Require((player.Input.Visible[k] == 4 || Math.Abs(player.Held[k]-held)<1e-9)
                        && (player.Input.Discards[k]>0 || player.Input.Visible[k]==4
                            || Math.Abs(player.Ron[k]-player.Tenpai*ron)<1e-9), "跨花色复用网络缓存不污染预测");
                }
            }
            var safe = sample.Options.Single(o => o.Face == 10);
            Require(forecast.Against(safe,1).Probability == 0 && forecast.Players[1].Ron[10] == 0
                && forecast.Against(safe,0).Probability > 0, "逐家现物");
            var partial = new TableReading(table.Hand,table.Indicators,
                table.River.Concat(new[] { new RiverTile(Seat.Left,10,false) }).ToArray(),
                13,0,new int[0],opponentMeldCounts:new[]{0,0,1});
            var guarded = new DesktopForecast(partial);
            Require(!guarded.Players[2].Reliable && guarded.Players[0].Held[10] == 0
                && guarded.Players[0].Input.Visible[10] == 4, "副露漏读隔离、四张已见不推测持有");
            Require(!new DesktopForecast(TableReading.Example(MatchLength.South)).Active, "空牌河不干预");
            var scores = Enumerable.Repeat(Single.NaN,MortalInput.Reach).ToArray();
            var dangerous = sample.Options.OrderByDescending(o => forecast.Risk(o).ExpectedLoss).First();
            scores[safe.Face] = scores[dangerous.Face] = 1;
            var fake = new MortalEvaluation(new MortalSuggestion(dangerous,null,false,"cpu",scores));
            Require(DiscardHints.Rank(sample,fake,PlayStyle.Auto)[0].Option == dangerous
                && DiscardHints.Rank(sample,fake,PlayStyle.Auto,forecast.Risk)[0].Option == safe, "融合打破同分且可切回");
            double gap = Math.Min(.45,forecast.Risk(dangerous).ExpectedLoss/2100.0)
                - Math.Min(.45,forecast.Risk(safe).ExpectedLoss/2100.0);
            scores[safe.Face] = (float)(1-gap*.05/8);
            var close = new MortalEvaluation(new MortalSuggestion(dangerous,null,false,"cpu",scores));
            Require(DiscardHints.Rank(sample,close,PlayStyle.Auto,forecast.Risk,.25)[0].Option == dangerous
                && DiscardHints.Rank(sample,close,PlayStyle.Auto,forecast.Risk,1)[0].Option == safe,
                "轻度融合保留略占优的原始首选，标准融合选更安全的牌");
            double? decision;
            int alternate;
            var dynamicHints = PushFold.Rank(sample,close,forecast,out decision,out alternate);
            Require(decision.HasValue && alternate == safe.Face && dynamicHints.Length == 2
                && dynamicHints[0].Option == (decision.Value > PushFoldWeights.Threshold ? safe : dangerous),
                "动态攻防仅在合法候选中选择，并按阈值切换");
            var unmodified = PushFold.Rank(sample,close,null,out decision,out alternate);
            Require(!decision.HasValue && unmodified[0].Option == dangerous, "无对手信息时保留原始首选");
            double[] probe = (double[])PushFoldWeights.Mean.Clone();
            Require(PushFold.Header.Split(',').Length == probe.Length
                && Math.Abs(PushFold.Advantage(probe)-PushFoldWeights.Bias)<1e-6, "动态攻防输入与参数对齐");
            probe[7] += 3*PushFoldWeights.Scale[7];
            probe[9] += 3*PushFoldWeights.Scale[9];
            Require(PushFold.Advantage(probe)<PushFoldWeights.Threshold, "损失高进张和高打点时保留进攻");
            probe = (double[])PushFoldWeights.Mean.Clone();
            probe[11] += 3*PushFoldWeights.Scale[11];
            probe[12] += 3*PushFoldWeights.Scale[12];
            Require(PushFold.Advantage(probe)>PushFoldWeights.Threshold, "显著降低风险和预计失点时转守");
            if (!args.Contains("--mortal")) return;
            using (var model = new MortalAdvisor(root))
            {
                var ev = model.EvaluateAsync(sample,35000).GetAwaiter().GetResult();
                Require(ev.Suggestion != null && ev.Suggestion.Discard != null,"推测示例接入 S42");
                foreach (PlayStyle style in Enum.GetValues(typeof(PlayStyle)))
                {
                    var hints = DiscardHints.Rank(sample,ev,style,forecast.Risk);
                    Require(hints.Length == 2 && hints.All(h => sample.CanDiscard(h.Option.Face)
                        && !Single.IsNaN(ev.Suggestion.DiscardScores[h.Option.Face])), "融合保留合法候选");
                }
                Console.WriteLine("对手推测通过　三家听牌、现物、可见张数、信息不足回退及 S42 融合。");
                if (!args.Contains("--preview")) return;
                using (var form = new AssistantForm(null,mortal:model) { ShowInTaskbar = false })
                {
                    form.Show();
                    form.ShowAdvice(sample,"示例牌局",ev);
                    var buttons = ControlsInside(form).OfType<AssistantButton>().ToArray();
                    buttons.Single(b => b.Text == "对手推测").PerformClick();
                    Require(ControlsInside(form).OfType<OpponentPanel>().Single().Visible,"可切换到推测面板");
                    SaveWindowPreview(root,form,"preview-opponents.png");
                    var toggle = ControlsInside(form).OfType<AssistantPicker>().Single(b => b.AccessibleName == "对手推测融合强度");
                    Require(toggle.Text == "轻防 530" && toggle.Items.Count == 6,"默认使用 530");
                    toggle.SelectedIndex = 5;
                    buttons.Single(b => b.Text == "防守").PerformClick();
                    buttons.Single(b => b.Text == "自动").PerformClick();
                    Require(toggle.Text == "分场攻防" && toggle.Items.Count == 6,"手动防守后恢复分场选择");
                    toggle.SelectedIndex = 4;
                    form.Size = form.MinimumSize;
                    SaveWindowPreview(root,form,"preview-530.png");
                    toggle.SelectedIndex = 0;
                    Require(ControlsInside(form).OfType<Label>().Any(label => label.Text.EndsWith("切 " + Tiles.Name(ev.Suggestion.Discard.Face))),"恢复原始 S42");
                    toggle.SelectedIndex = 2;
                    buttons.Single(b => b.Text == "防守").PerformClick();
                    Require(toggle.Items.Count == 2 && toggle.SelectedIndex == 1,"手动防守保持原有风险权重");
                    buttons.Single(b => b.Text == "自动").PerformClick();
                    Require(toggle.SelectedIndex == 2,"恢复自动模式的轻度融合");
                    toggle.SelectedIndex = 3;
                    Require(toggle.Text == "动态攻防","可以选择动态攻防");
                    buttons.Single(b => b.Text == "进攻").PerformClick();
                    Require(toggle.Items.Count == 2 && toggle.SelectedIndex == 1,"手动进攻优先于动态攻防");
                    buttons.Single(b => b.Text == "自动").PerformClick();
                    Require(toggle.SelectedIndex == 3,"恢复自动模式的动态攻防");
                    form.Size = form.MinimumSize;
                    SaveWindowPreview(root,form,"preview-dynamic.png");
                    toggle.SelectedIndex = 2;
                    SaveWindowPreview(root,form,"preview-opponents-narrow.png");
                    buttons.Single(b => b.Text == "候选比较").PerformClick();
                    SaveWindowPreview(root,form,"preview-blended.png");
                }
            }
        }

        private static void CheckRankedDefense()
        {
            foreach (var length in new[] { MatchLength.East, MatchLength.South })
            {
                var board = DesktopForecast.Example(length);
                var table = new TableReading(new[] { 0,2,5,7,9,10,10,12,14,18,20,23,29,16 },
                    board.Indicators,board.River,13,0,new int[0],roundWind:27,seatWind:27,match:board.Match,remaining:41);
                var sample = new Advice(table, policy:DiscardStrategy.Automatic);
                var f = new DesktopForecast(sample);
                var safe = sample.Options.Single(o => o.Face == 10);
                var original = sample.Options.Single(o => o.Face == 16);
                // Isolate the choice between a high-risk draw and the riichi player's genbutsu.
                foreach (var player in f.Players) Array.Clear(player.Ron,0,player.Ron.Length);
                f.Players[1].Ron[16] = .56;
                var scores = Enumerable.Repeat(Single.NaN,MortalInput.Reach).ToArray();
                scores[16] = 1; scores[10] = .98f;
                var ev = new MortalEvaluation(new MortalSuggestion(original,null,false,"cpu",scores));
                string status;
                foreach (var profile in new[] { MortalProfile.Light530, MortalProfile.ByMatch })
                {
                    var result = RankedDefense.Rank(sample,ev,f,profile,out status);
                    string number = profile == MortalProfile.Light530 ? "530" : length == MatchLength.East ? "621" : "624";
                    Require(status == number+" 改切" && result.Length == 2 && result[0].Option == safe &&
                        result[0].Slot == Array.LastIndexOf(table.Hand,10) && result[1].Slot == 13 &&
                        result[0].Index >= result[1].Index, "轻防改切、分场及角标 "+number+" "+status);
                    scores[10] = Single.NaN;
                    result = RankedDefense.Rank(sample,ev,f,profile,out status);
                    Require(result.Length == 1 && result[0].Option == original, "屏蔽动作不可改切");
                    scores[10] = .98f;
                    Require(RankedDefense.Rank(sample,ev,null,profile,out status)[0].Option == original &&
                        status == "沿用原选","缺少推测时保持 S42");
                }
                Require(RankedDefense.Rank(sample,ev,f,MortalProfile.Original,out status)[0].Option == original &&
                    scores[16] == 1 && scores[10] == .98f, "原始模型结果不被改写");
                Require(RankedDefense.Rank(sample,null,f,MortalProfile.Light530,out status)[0].Option == sample.Recommendation
                    && status.Length == 0, "本地规则不参与轻防");
            }
            var t = DesktopForecast.Example(MatchLength.East);
            var strong = new Advice(t);
            var guard = new DesktopForecast(strong);
            foreach (var player in guard.Players) Array.Clear(player.Ron,0,player.Ron.Length);
            guard.Players[1].Ron[16] = .56;
            var close = Enumerable.Repeat(Single.NaN,MortalInput.Reach).ToArray();
            close[16] = 1; close[10] = .98f;
            var originalPick = strong.Options.Single(o => o.Face == 16);
            var strongEval = new MortalEvaluation(new MortalSuggestion(originalPick,null,false,"cpu",close));
            string guardNote;
            Require(originalPick.Shanten == 1 &&
                RankedDefense.Rank(strong,strongEval,guard,MortalProfile.ByMatch,out guardNote)[0].Option == originalPick &&
                guardNote == "621 原选","东风 621 保留形状好的一向听");
            Require(RankedDefense.Rank(strong,strongEval,guard,MortalProfile.Light530,out guardNote)[0].Option.Face == 10,
                "相同牌面下 530 与 621 保留各自的防守阈值");
            var tenpai = new Advice(new TableReading(new[] { 0,1,2, 3,4,5, 9,10,11, 18,19,20, 27,29 },
                t.Indicators,t.River,13,0,new int[0],roundWind:27,seatWind:27,match:t.Match,remaining:41));
            var forecast = new DesktopForecast(tenpai);
            forecast.Players[1].Ron[27] = .55;
            var values = Enumerable.Repeat(Single.NaN,MortalInput.Reach).ToArray();
            values[27] = 1; values[29] = .99f;
            var reach = new MortalEvaluation(new MortalSuggestion(tenpai.Options.Single(o => o.Face == 27),null,true,"cpu",values));
            string note;
            var keep = RankedDefense.Rank(tenpai,reach,forecast,MortalProfile.ByMatch,out note);
            Require(keep[0].Option.Face == 27 && keep.All(h => h.Riichi),"分场保留立直");
            var change = RankedDefense.Rank(tenpai,reach,forecast,MortalProfile.Light530,out note);
            Require(change[0].Option.Face == 29 && change.All(h => !h.Riichi) && reach.Suggestion.Riichi,
                "530 改切后取消立直且保留原始模型选择 "+note);
            Console.WriteLine("轻防 530、东风 621、半庄 624 通过　改切、立直、动作屏蔽、角标及原版切换。");
        }

        private static void CheckDiscardHints(Advice example)
        {
            var table = example.Table;
            var local = DiscardHints.Rank(example, null, PlayStyle.Auto);
            Require(local.Length == 2 && local[0].Option == example.Recommendation, "自动保留规则首选");
            var locked = new Advice(new TableReading(table.Hand, table.Indicators,
                new[] { new RiverTile(Seat.Self, 27, true) }, 13, 0, new int[0]));
            var waiting = new Advice(new TableReading(table.Hand.Take(13).ToArray(), table.Indicators,
                new RiverTile[0], -1, 0, new int[0]));
            var open = new Advice(new TableReading(table.Hand.Take(11).ToArray(), table.Indicators,
                new RiverTile[0], -1, 1, new[] { 27, 27, 27 }, callRestrictedKinds: new[] { 10 }));
            var same = new Advice(new TableReading(table.Hand.Take(13).Concat(new[] { 10 }).ToArray(),
                table.Indicators, new RiverTile[0], 13, 0, new int[0]));
            var scores = Enumerable.Repeat(Single.NaN, MortalInput.Reach).ToArray();
            scores[10] = 1;
            scores[4] = .98f;
            var masked = new MortalEvaluation(new MortalSuggestion(same.Options.Single(o => o.Face == 10), null, false, "cpu", scores));
            var auto = DiscardHints.Rank(same, masked, PlayStyle.Auto);
            Require(auto.Length == 2 && auto[0].Slot == 13 && auto[1].Option.Face == 4, "重复牌优先摸牌位");
            foreach (PlayStyle style in Enum.GetValues(typeof(PlayStyle)))
            {
                var forced = DiscardHints.Rank(locked, null, style);
                Require(forced.Length == 1 && forced[0].Slot == 13 && forced[0].Index == 100, "立直只显示摸切");
                Require(DiscardHints.Rank(waiting, null, style).Length == 0, "等牌无弃牌标记");
                var choices = DiscardHints.Rank(open, null, style);
                Require(choices.Length == 2 && choices.All(h => h.Option.Face != 10), "鸣牌后遵守禁切");
                var pair = DiscardHints.Rank(same, masked, style);
                Require(pair.Length == 2 && pair.All(h => h.Slot == 13 || h.Slot == 2)
                    && pair[0].Index >= pair[1].Index && pair[0].Index <= 100 && pair[1].Index >= 0, "只在合法动作中重排");
            }

            var threat = new Advice(new TableReading(table.Hand, table.Indicators,
                new[] { new RiverTile(Seat.Left, 10, true) }, 13, 0, new int[0]), policy: DiscardStrategy.Automatic);
            var tie = Enumerable.Repeat(Single.NaN, MortalInput.Reach).ToArray();
            tie[29] = tie[10] = 1;
            var available = new MortalEvaluation(new MortalSuggestion(threat.Options.Single(o => o.Face == 10), null, false, "cpu", tie));
            var push = DiscardHints.Rank(threat, available, PlayStyle.Attack);
            var fold = DiscardHints.Rank(threat, available, PlayStyle.Defense);
            Require(push[0].Option.Face == 29 && fold[0].Option.Face == 10
                && DiscardHints.Rank(threat, available, PlayStyle.Auto)[0].Option.Face == 10, "同分时进攻保留对子、防守打立直家现物");
            var ready = new Advice(new TableReading(new[] { 0,1,2, 3,4,5, 9,10,11, 18,19,20, 27,28 },
                table.Indicators, new RiverTile[0], 13, 0, new int[0]));
            var reach = new MortalEvaluation(new MortalSuggestion(ready.Options.First(o => o.Shanten == 0), null, true,
                "cpu", new float[MortalInput.Reach]));
            Require(DiscardHints.Rank(ready, reach, PlayStyle.Defense).All(h => h.Riichi && h.Option.Shanten == 0),
                "立直宣言只重排听牌弃牌");

            var frame = new Pixels(BoardView.Width, BoardView.Height);
            var view = new BoardView(frame, new Rectangle(0, 0, frame.Width, frame.Height));
            var layout = BoardVision.LocateHand(view, 14, 13);
            var screen = new Rectangle(80, 30, 1468, 826);
            var fourth = layout.Badge(3, screen);
            Require(fourth.Right < layout.Badge(4, screen).Left && fourth.Bottom == 732, "牌上标记与相邻牌分离");
            Require(layout.Badge(13, screen).Left - layout.Badge(12, screen).Left >= 95, "独立摸牌位留空");
            Require(layout.Badge(13, new Rectangle(0, 0, 826, 1468)).IsEmpty, "旋转后旧坐标无效");
            for (int y = 688; y < 700; y++) for (int x = 386; x < 458; x++) frame.Data[y * frame.Width + x] = 0xffeeee;
            Require(BoardVision.LocateHand(view, 14, 13).Badge(3, screen).Bottom < fourth.Bottom, "悬停标记跟随上移");
            var mobile = BoardVision.LocateHand(new BoardView(new Pixels(1600, 739), new Rectangle(143, 0, 1314, 739)), 14, 13);
            var phone = new Rectangle(0, 0, 2772, 1280);
            var draw = mobile.Badge(13, phone);
            Require(Math.Abs(draw.Left + draw.Width / 2 - 2064) <= 4 && draw.Bottom < 1092, "K80 横屏独立摸牌居中");
            Console.WriteLine("牌上提示通过　合法候选、重复牌、立直、禁切、缩放与鼠标悬停。");
        }

        private static void PreviewBadges(string root, TableReading table, TileHint[] hints)
        {
            var frame = new Pixels(BoardView.Width, BoardView.Height);
            var view = new BoardView(frame, new Rectangle(0, 0, frame.Width, frame.Height));
            var layout = BoardVision.LocateHand(view, table.Hand.Length, table.DrawIndex);
            var target = new Rectangle(-145, -646, frame.Width, frame.Height);
            using (var result = new Bitmap(1090, 168))
            using (var graphics = Graphics.FromImage(result))
            using (var tile = new RecommendationTile { Size = new Size(72, 99), BackColor = AssistantUi.Decision })
            {
                graphics.Clear(AssistantUi.Decision);
                for (int i = 0; i < table.Hand.Length; i++)
                {
                    var rect = layout.Badge(i, target);
                    tile.SetFace(table.Hand[i]);
                    tile.DrawToBitmap(result, new Rectangle(rect.Left + rect.Width / 2 - 36, rect.Bottom + 2, 72, 99));
                }
                for (int i = 0; i < hints.Length; i++)
                {
                    var rect = layout.Badge(hints[i].Slot, target);
                    using (var badge = new Bitmap(rect.Width, rect.Height))
                    {
                        using (var paint = Graphics.FromImage(badge))
                        {
                            paint.Clear(AssistantUi.Decision);
                            TileBadgeWindow.DrawBadge(paint, rect.Size, i == 0, hints[i].Label);
                        }
                        graphics.DrawImageUnscaled(badge, rect.Location);
                    }
                }
                result.Save(Path.Combine(root, "build", "preview-badges.png"), ImageFormat.Png);
            }
        }

        private static void CheckOfflineDemo(string root, string[] args)
        {
            TableReading table = TableReading.Example(MatchLength.Unknown);
            Advice example = new Advice(table, policy: DiscardStrategy.Automatic);
            CheckDiscardHints(example);
            CheckForecast(root,args);
            Require(table.Hand.Length == 14 && table.DrawIndex == 13 && example.Recommendation != null,
                "模拟手牌可生成建议");
            if (args.Contains("--mortal"))
            using (var model = new MortalAdvisor(root))
            {
                var result = model.EvaluateAsync(example, 35000).GetAwaiter().GetResult();
                Require(result.Suggestion != null && result.Suggestion.Discard != null
                    && example.CanDiscard(result.Suggestion.Discard.Face), "模拟牌局 Mortal " + result.Reason);
                float[] snapshot = result.Suggestion.DiscardScores;
                Require(snapshot != null && snapshot.Count(s => !Single.IsNaN(s)) >= 2, "保留模型合法弃牌分数");
                var ranked = DiscardHints.Rank(example, result, PlayStyle.Auto);
                if (args.Contains("--preview")) PreviewBadges(root, table, ranked);
                Require(ranked.Length == 2 && ranked[0].Option == result.Suggestion.Discard
                    && ranked[0].Option.Face != ranked[1].Option.Face, "自动模式使用模型前两名");
                var expected = snapshot.Where(v => !Single.IsNaN(v)).OrderByDescending(v => v).Take(2);
                Require(expected.SequenceEqual(ranked.Select(h => snapshot[h.Option.Face])), "自动排序与 S42 一致");
                foreach (PlayStyle style in Enum.GetValues(typeof(PlayStyle)))
                    Console.WriteLine(DiscardHints.Styles[(int)style] + "　" + DiscardHints.Summary(DiscardHints.Rank(example, result, style)));
                var copy = (float[])snapshot.Clone();
                var next = model.EvaluateAsync(example, 35000).GetAwaiter().GetResult();
                Require(next.Suggestion != null && !Object.ReferenceEquals(next.Suggestion.DiscardScores, snapshot)
                    && copy.SequenceEqual(snapshot), "模型计算缓冲区不覆盖已显示的建议");
                Console.WriteLine("模拟牌局 Mortal 推理通过");
            }
            if (args.Contains("--yolo"))
            using (var detector = new YoloRiverDetector(Path.Combine(root, "models", "blue-river", "blue-river.onnx")))
            using (var blank = new Bitmap(1280, 720))
            {
                var board = new BoardView(new Pixels(blank), new Rectangle(Point.Empty, blank.Size));
                RectangleF[] boxes;
                Require(detector.TryDetect(board, out boxes) && boxes.Length == 0, detector.Failure ?? "空白输入误报");
                Console.WriteLine("YOLO 空白输入推理通过");
            }
        }

        private static TableReading Read(Bitmap bitmap, BoardVision vision = null)
        {
            vision = vision ?? new BoardVision();
            TableReading table = vision.Read(bitmap, null);
            Require(table != null, vision.Feedback);
            return table;
        }

        private static void CheckMobileSample(string root, string path, bool verifyMortal)
        {
            using (var screenshot = new Bitmap(path))
            using (var smaller = new Bitmap(screenshot, new Size(1600, (int)Math.Round(1600.0 * screenshot.Height / screenshot.Width))))
            using (var detector = new YoloRiverDetector(Path.Combine(root, "models", "blue-river", "blue-river.onnx")))
            using (var mortal = verifyMortal ? new MortalAdvisor(root) : null)
            {
                CheckSevenMan(screenshot, 6);
                foreach (Size size in new[] { new Size(1280, 720), new Size(1600, 720),
                    new Size(1600, 900), new Size(1440, 1080), new Size(1600, 1000) })
                using (var resized = new Bitmap(size.Width, size.Height))
                {
                    Rectangle board = BoardVision.FitBoard(new Rectangle(Point.Empty, size));
                    int width = (int)Math.Round(screenshot.Width * (double)board.Height / screenshot.Height);
                    using (var graphics = Graphics.FromImage(resized))
                    {
                        graphics.Clear(Color.Black);
                        graphics.SetClip(board);
                        graphics.DrawImage(screenshot, (size.Width - width) / 2, board.Y, width, board.Height);
                        // The mobile HUD is anchored independently of the centered play field.
                        double scale = (double)board.Height / screenshot.Height;
                        graphics.DrawImage(screenshot, new Rectangle(board.X, board.Y,
                            (int)Math.Round(405 * scale), (int)Math.Round(285 * scale)),
                            new Rectangle(75, 0, 405, 285), GraphicsUnit.Pixel);
                    }
                    var reader = new BoardVision();
                    var reading = reader.Read(new Pixels(resized), null);
                    Require(reading != null && reading.DrawIndex == 13 && reading.Indicators.SequenceEqual(new[] { 0 }) &&
                        String.Join(" ", reading.Hand.Select(Tiles.Code)) == "1m 1m 1m 3m 6m 7m 1p 8p 8p 2s 7s 8s 9s 6s",
                        "手机画面尺寸 " + size + " " + reader.Feedback);
                    Console.WriteLine("居中牌桌识别通过 " + size);
                }
                int? previousModelFace = null;
                foreach (Bitmap frame in new[] { screenshot, smaller })
                {
                    var vision = new BoardVision(detector);
                    var saved = new Pixels(frame);
                    int stride = saved.Width * 4 + 32;
                    int length = stride * (saved.Height - 1) + saved.Width * 4;
                    var rgba = new byte[length];
                    for (int y = 0, source = 0; y < saved.Height; y++)
                        for (int x = 0, target = y * stride; x < saved.Width; x++, target += 4)
                        {
                            int argb = saved.Data[source++];
                            rgba[target] = (byte)(argb >> 16);
                            rgba[target + 1] = (byte)(argb >> 8);
                            rgba[target + 2] = (byte)argb;
                            rgba[target + 3] = (byte)(argb >> 24);
                        }
                    var captured = new Pixels(saved.Width, saved.Height);
                    Require(captured.CopyRgba(rgba, length, stride, 4) && captured.Data.SequenceEqual(saved.Data),
                        "安卓 RGBA 录屏行填充解析与原图一致");
                    TableReading table = vision.Read(captured, null);
                    Require(table != null, "手机截图 " + frame.Width + " · " + vision.Feedback);
                    var screen = new Rectangle(0, 0, screenshot.Width, screenshot.Height);
                    var firstBadge = table.Layout.Badge(0, screen);
                    var lastBadge = table.Layout.Badge(13, screen);
                    Require(Math.Abs(firstBadge.Left + firstBadge.Width / 2 - 567) < 5
                        && Math.Abs(lastBadge.Left + lastBadge.Width / 2 - 2064) < 5
                        && lastBadge.Bottom <= 1092 && lastBadge.Bottom > 1080, "K80 实际录屏牌位映射");
                    Require(String.Join(" ", table.Hand.Select(Tiles.Code)) == "1m 1m 1m 3m 6m 7m 1p 8p 8p 2s 7s 8s 9s 6s"
                        && table.DrawIndex == 13, "手机截图手牌和摸牌 " + String.Join(" ", table.Hand.Select(Tiles.Code)));
                    Require(table.Indicators.SequenceEqual(new[] { 0 }) && Tiles.DoraAfter(table.Indicators[0]) == 1,
                        "手机指示牌一万，宝牌二万");
                    Require(table.DetectedLength == MatchLength.South && table.Remaining == 62 && table.Match != null
                        && table.Match.ScheduledHand == 0 && table.Match.Scores.All(score => score == 25000),
                        "手机截图半庄、余牌和点数 " + table.DetectedLength + " · 余 " + table.Remaining);
                    Require(table.UsesYoloRiver && table.River.Length == 7, "手机截图蓝桌牌河 " + table.River.Length + " 张");
                    Require(table.OpponentMeldCounts.SequenceEqual(new[] { 0, 0, 1 })
                        && MeldCodes(table.OpponentMelds[2]) == "7z 7z 7z", "K80 下家碰中，保持正确座位");
                    var tracker = new TurnTracker();
                    Require(tracker.Accept(table) == null, "手机摸牌首帧等待确认");
                    Advice advice = tracker.Accept(table, DiscardStrategy.Automatic);
                    Require(advice != null && advice.Recommendation != null && tracker.Accept(table) == null,
                        "同一手机摸牌画面只在读稳时发布一次");
                    string modelPick = "";
                    if (mortal != null)
                    {
                        CheckModelMelds(advice, 1, "C C C");
                        MortalEvaluation evaluation = mortal.EvaluateAsync(advice, 35000).GetAwaiter().GetResult();
                        DiscardOption cut = evaluation.Suggestion == null ? null : evaluation.Suggestion.Discard;
                        Require(cut != null && advice.CanDiscard(cut.Face), "手机截图的 Mortal 弃牌 " + evaluation.Reason);
                        Require(!previousModelFace.HasValue || cut.Face == previousModelFace, "原图与录屏尺寸的 Mortal 推荐一致");
                        previousModelFace = cut.Face;
                        modelPick = "　Mortal 切" + Tiles.Name(cut.Face) + "。";
                    }
                    Console.WriteLine("K80 截图 {0}×{1} 通过　14 张手牌、摸六索、指示牌一万、半庄、余 62、牌河 7 张。{2}",
                        frame.Width, frame.Height, modelPick);
                }
            }
        }

        private static void CheckMortal(string root, string sample, bool preview, Bitmap liveDraw, Bitmap liveOffer, Bitmap liveAfterCall,
            params Advice[] readings)
        {
            Require(readings[0].Table.Remaining == 68 && readings[1].Table.Remaining == 33 && readings[3].Table.Remaining == 10,
                "真实截图的余牌数字读数 " + String.Join(",", readings.Select(reading => reading.Table.Remaining)));
            using (var model = new MortalAdvisor(root))
            {
                var timer = Stopwatch.StartNew();
                foreach (Advice current in readings)
                {
                    MortalEvaluation result = model.EvaluateAsync(current, 35000).GetAwaiter().GetResult();
                    Require(result.Suggestion != null, "Mortal 样图推理失败 " + result.Reason + "，剩 " + current.Table.Remaining);
                    MortalSuggestion action = result.Suggestion;
                    if (current.Table.CanDiscard)
                        Require(action.Discard != null && current.CanDiscard(action.Discard.Face), "Mortal 只建议当巡可弃牌");
                    else
                        Require(action.Call != null && (action.Call == current.Call.Pass || current.Call.Choices.Contains(action.Call)),
                            "Mortal 给出已识别的鸣牌选择");
                    Console.WriteLine("Mortal {0} · 余 {1} · {2} · {3} ms", action.Device, current.Table.Remaining,
                        action.Discard == null ? action.Call.Name : "切" + Tiles.Name(action.Discard.Face), timer.ElapsedMilliseconds);
                    timer.Restart();
                }
                TableReading first = readings[0].Table;
                var missingScore = new TableReading(first.Hand, first.Indicators, first.River, first.DrawIndex, first.MeldCount, first.MeldTiles);
                MortalEvaluation fallback = model.EvaluateAsync(new Advice(missingScore)).GetAwaiter().GetResult();
                Require(fallback.Suggestion == null && fallback.Reason == "局数或点数待确认", "Mortal 缺局况时回到规则建议");
                using (var form = new AssistantForm(sample, null, model) { ShowInTaskbar = false })
                {
                    form.Show();
                    var controls = ControlsInside(form).ToArray();
                    var picker = controls.OfType<ComboBox>().Single(box => box.AccessibleName == "推荐策略");
                    Require((string)picker.SelectedItem == "Mortal-S42", "小窗默认使用 Mortal-S42");
                    controls.OfType<Button>().Single(button => button.Text == "样图").PerformClick();
                    timer.Restart();
                    var labels = controls.OfType<Label>().ToArray();
                    while (!labels.Any(label => label.Text.StartsWith("Mortal-S42 ")) && timer.ElapsedMilliseconds < 4000)
                    {
                        Application.DoEvents();
                        System.Threading.Thread.Sleep(10);
                    }
                    Require(labels.Any(label => label.Text.StartsWith("Mortal-S42 ")), "样图按钮显示模型来源和推荐");
                    var grid = controls.OfType<DataGridView>().Single();
                    Require(grid.Rows.Count == 14 && grid.CurrentRow != null, "模型建议保留逐牌比较");
                    var tile = controls.OfType<RecommendationTile>().Single();
                    Require(tile.Visible && tile.AccessibleName == grid.CurrentRow.Cells[1].Value.ToString(), "牌面卡对应模型实际推荐");
                    var original = tile.AccessibleName;
                    foreach (string mode in new[] { "牌上提示", "进攻", "防守", "自动", "面板" })
                    {
                        var button = controls.OfType<AssistantButton>().Single(b => b.Text == mode);
                        button.PerformClick();
                        Application.DoEvents();
                        Require(button.Primary && labels.Any(label => label.Text.Contains("推荐指数"))
                            && tile.AccessibleName == grid.CurrentRow.Cells[1].Value.ToString(), "切换模式 " + mode);
                    }
                    Require(tile.AccessibleName == original, "切回自动恢复 S42");
                    if (preview) SaveWindowPreview(root, form, "preview-mortal.png");
                    picker.SelectedItem = "自动攻守";
                    Require(labels.All(label => !label.Text.StartsWith("Mortal-S42 ")), "手动切换回规则策略");
                }
                if (liveDraw != null) CheckMortalWindow(sample, model, liveDraw, liveOffer, liveAfterCall);
            }
            CheckLiveModelRecovery(root, readings[0]);
            Console.WriteLine("Mortal 通过　截图摸牌、鸣牌、吃碰后禁切、缺局况回退和小窗默认策略。");
        }

        private static void CheckMobileLiveSample(string root, string path)
        {
            using (var raw = new Bitmap(path))
            using (var scaled = ScaleMobileCapture(raw))
            using (var detector = new YoloRiverDetector(Path.Combine(root, "models", "blue-river", "blue-river.onnx")))
            using (var mortal = new MortalAdvisor(root))
            {
                var vision = new BoardVision(detector);
                foreach (Bitmap frame in new[] { raw, scaled })
                {
                    TableReading table = Read(frame, vision);
                    Require(Codes(table.Hand) == "1m 2m 7m 2p 6p 6p 6p 8p 8p 5s 7s 8s 9s 2p"
                        && table.DrawIndex == 13 && Codes(table.Indicators) == "7m", "K80 东二局的手牌与指示牌");
                    CheckMatch(table, 1, new[] { 25000, 37000, 25000, 13000 }, "K80 实时回退截图 " + frame.Width);
                    var decision = mortal.EvaluateAsync(new Advice(table, policy: DiscardStrategy.Automatic), 35000).GetAwaiter().GetResult();
                    Require(decision.Suggestion != null && decision.Suggestion.Discard != null && decision.Suggestion.Discard.Face == 0,
                        "K80 实时缩放后仍得到 Mortal 弃牌建议 · " + decision.Reason);
                    Console.WriteLine("K80 东二局 {0}×{1} 通过　四家点数 25000/37000/25000/13000，Mortal 建议切一万。", frame.Width, frame.Height);
                }
            }
        }

        private static Bitmap ScaleMobileCapture(Bitmap raw, float shift = 0, InterpolationMode mode = InterpolationMode.Bilinear,
            int width = 1600)
        {
            var scaled = new Bitmap(width, (int)Math.Round(raw.Height * (double)width / raw.Width));
            using (Graphics graphics = Graphics.FromImage(scaled))
            {
                graphics.InterpolationMode = mode;
                graphics.PixelOffsetMode = PixelOffsetMode.Half;
                var destination = new[] { new PointF(shift, -shift), new PointF(scaled.Width + shift, -shift),
                    new PointF(shift, scaled.Height - shift) };
                graphics.DrawImage(raw, destination, new RectangleF(0, 0, raw.Width, raw.Height), GraphicsUnit.Pixel);
            }
            return scaled;
        }

        private static void CheckMobileMeldSample(string root, string path)
        {
            using (var raw = new Bitmap(path))
            using (var scaled = ScaleMobileCapture(raw))
            using (var detector = new YoloRiverDetector(Path.Combine(root, "models", "blue-river", "blue-river.onnx")))
            using (var mortal = new MortalAdvisor(root))
            {
                var vision = new BoardVision(detector);
                foreach (Bitmap frame in new[] { raw, scaled })
                {
                    TableReading table = Read(frame, vision);
                    Require(Codes(table.Hand) == "6m 7m 8m 7p 8p 3s 3s 3s 5s 7s 8p" && table.DrawIndex == 10
                        && Codes(table.Indicators) == "8p", "碰發截图的手牌、摸牌和指示牌");
                    Require(table.MeldCount == 1 && Codes(table.MeldTiles) == "6z 6z 6z" && table.FixedGroups != null
                        && table.CallRestrictedKinds != null && table.CallRestrictedKinds.SequenceEqual(new[] { 32 }),
                        "碰發截图的三张發及横置牌 · " + frame.Width + " · " + Codes(table.MeldTiles));
                    CheckMatch(table, 0, new[] { 25000, 25000, 25000, 25000 }, "K80 碰發截图 " + frame.Width);
                    Require(table.OpponentMeldCounts.SequenceEqual(new[] { 1, 0, 0 })
                        && MeldCodes(table.OpponentMelds[0]) == "1m 2m 3m", "K80 碰發时也能读到上家吃一二三万");

                    var obscured = new TableReading(table.Hand, table.Indicators, table.River, table.DrawIndex, table.MeldCount,
                        new[] { 32, 32 }, table.UsesYoloRiver, match: table.Match, remaining: table.Remaining);
                    var tracker = new TurnTracker();
                    Require(tracker.Accept(obscured) == null, "首帧副露不全先确认手牌");
                    Advice fallback = tracker.Accept(obscured);
                    string reason;
                    Require(fallback != null && MortalInput.From(fallback, out reason) == null && reason == "自家副露待确认",
                        "漏读一张發时仅提供规则建议");
                    Require(tracker.Accept(table) == null && tracker.Accept(obscured) == null && tracker.Accept(table) == null,
                        "只读稳一帧不重复发布");
                    Advice restored = tracker.Accept(table);
                    Require(restored != null && restored.Table == table && tracker.Accept(table) == null
                        && tracker.Accept(obscured) == null && tracker.Accept(obscured) == null,
                        "同巡两帧副露读稳后重发一次，短暂漏读不覆盖建议");
                    CheckModelMelds(restored, 3, "1m 2m 3m");
                    CheckOpponentMeldRecovery(table);

                    MortalEvaluation evaluation = mortal.EvaluateAsync(restored, 35000).GetAwaiter().GetResult();
                    DiscardOption discard = evaluation.Suggestion == null ? null : evaluation.Suggestion.Discard;
                    Require(discard != null && restored.CanDiscard(discard.Face), "碰發后 Mortal 提供合法弃牌建议 · " + evaluation.Reason);
                    Console.WriteLine("K80 碰發 {0}×{1} 通过　自家碰發、上家吃一二三万和同巡恢复，Mortal 建议切{2}。",
                        frame.Width, frame.Height, Tiles.Name(discard.Face));
                }
            }
        }

        private static void CheckOpponentMeldRecovery(TableReading table)
        {
            var missing = new TableReading(table.Hand, table.Indicators, table.River, table.DrawIndex, table.MeldCount,
                table.MeldTiles, fixedGroups: table.FixedGroups, match: table.Match, remaining: table.Remaining);
            var tracker = new TurnTracker();
            Require(tracker.Accept(missing) == null && tracker.Accept(missing) != null, "对手副露未确认时仍可发布建议");
            Require(tracker.Accept(table) == null && tracker.Accept(missing) == null && tracker.Accept(table) == null,
                "对手副露只出现一帧时保留建议");
            Advice restored = tracker.Accept(table);
            Require(restored != null && restored.Table == table && tracker.Accept(table) == null
                && tracker.Accept(missing) == null && tracker.Accept(missing) == null, "对手副露读稳后只重算一次");
        }

        private static string MeldCodes(VisibleMeld[] groups)
        {
            return String.Join("/", groups.Select(group => (group.Shape.Open ? "" : "暗杠 ")
                + String.Join(" ", group.Faces.Select(Tiles.Code).OrderBy(code => code, StringComparer.Ordinal))));
        }

        private static void CheckModelMelds(Advice advice, int seat, params string[] expected)
        {
            string reason;
            MortalInput input = MortalInput.From(advice, out reason);
            Require(input != null, "副露已确认的局面能编码 · " + reason);
            var payload = new JavaScriptSerializer().Deserialize<MortalBoard>(input.BoardJson());
            Require(payload.melds[seat].Select(group => (group.open ? "" : "暗杠 ")
                + String.Join(" ", group.tiles.OrderBy(code => code, StringComparer.Ordinal))).SequenceEqual(expected),
                "Mortal 收到正确座位的副露");
        }

        private static void CheckMobileKanSample(string root, string path)
        {
            using (var raw = new Bitmap(path))
            using (var detector = new YoloRiverDetector(Path.Combine(root, "models", "blue-river", "blue-river.onnx")))
            using (var mortal = new MortalAdvisor(root))
            {
                mortal.WarmUp();
                var vision = new BoardVision(detector);
                CheckMobileKanFrame(vision, mortal, raw, "原图");
                foreach (InterpolationMode mode in new[] { InterpolationMode.Bilinear, InterpolationMode.NearestNeighbor,
                    InterpolationMode.HighQualityBicubic })
                    foreach (float shift in new[] { 0f, .25f, .5f })
                        using (var frame = ScaleMobileCapture(raw, shift, mode))
                            CheckMobileKanFrame(vision, mortal, frame, mode + " " + shift);
                using (var covered = new Bitmap(raw))
                {
                    using (var g = Graphics.FromImage(covered)) g.FillRectangle(Brushes.Black, 1755, 1115, 104, 130);
                    TableReading partial = Read(covered, vision);
                    Require(partial.FixedGroups == null, "只看见一张牌背时不猜暗杠");
                    var tracker = new TurnTracker();
                    Require(tracker.Accept(partial) == null && tracker.Accept(partial) != null, "副露缺失时临时使用规则");
                    TableReading complete = Read(raw, vision);
                    Require(tracker.Accept(complete) == null, "暗杠恢复首帧待确认");
                    LiveMortalDiscard(mortal, tracker.Accept(complete, DiscardStrategy.Automatic));
                    Require(tracker.Accept(complete) == null, "暗杠读稳后同巡仅恢复一次");
                }
                Console.WriteLine("K80 暗杠二万和碰白通过　原图、9 种录屏缩放、遮挡后同巡恢复 Mortal。");
            }
        }

        private static void CheckMobileKanFrame(BoardVision vision, MortalAdvisor mortal, Bitmap frame, string label)
        {
            TableReading table = Read(frame, vision);
            Require(Codes(table.Hand) == "4m 5m 2p 3p 4p 0s 7s 4m" && table.DrawIndex == 7
                && Codes(table.Indicators) == "1p 5p", "暗杠后岭上摸四万及两张指示牌 · " + label);
            Require(table.MeldCount == 2 && table.FixedGroups != null && Codes(table.MeldTiles) == "2m 2m 2m 2m 5z 5z 5z",
                "暗杠二万与碰白同时识别 · " + label);
            CheckMatch(table, 3, new[] { 16300, 40000, 25400, 18300 }, label);
            var advice = new Advice(table, policy: DiscardStrategy.Automatic);
            CheckModelMelds(advice, 0, "P P P", "暗杠 2m 2m 2m 2m");
            CheckModelMelds(advice, 2, "5m 6m 7m", "3m 3m 3m");
            LiveMortalDiscard(mortal, advice);
        }

        private static void CheckLateRecovery(string root, string directory)
        {
            using (var detector = new YoloRiverDetector(Path.Combine(root, "models", "blue-river", "blue-river.onnx")))
            using (var mortal = new MortalAdvisor(root))
            using (var raw = new Bitmap(MeldImagePath(directory, "valid", "f009_jpg")))
            using (var frame = ScaleMobileCapture(raw, width: 1314))
            {
                var vision = new BoardVision(detector);
                using (var dense = new Bitmap(MeldImagePath(directory, "valid", "f0072_jpg")))
                using (var resized = ScaleMobileCapture(dense, width: 1314))
                    Require(Codes(Read(resized, vision).Indicators) == "7p 7m", "末巡密集图案的指示牌按两侧白边确认");
                using (var multi = new Bitmap(MeldImagePath(directory, "valid", "ff013_jpg")))
                using (var resized = ScaleMobileCapture(multi, width: 1314))
                {
                    TableReading table = Read(resized, vision);
                    Require(Codes(table.Indicators) == "4p" && table.FixedGroups.Length == 3, "缩放后交叉确认四筒指示牌");
                    LiveMortalDiscard(mortal, new Advice(table, policy: DiscardStrategy.Automatic));
                }
                TableReading late = Read(frame, vision);
                Require(late.River.Length >= 60 && late.Hand.Length == 13 && late.Match != null, "末巡牌河、手牌和点数");
                // Simulate two draws with the same recognized river and no readable wall count.
                var visible = late.Hand.Concat(late.Indicators).Concat(late.River.Select(tile => tile.Face))
                    .Concat(late.OpponentMelds.SelectMany(groups => groups).SelectMany(group => group.Faces));
                var draws = Enumerable.Range(0, Tiles.Kinds).Where(face => visible.Count(t => Tiles.Kind(t) == face) < 3)
                    .Take(2).Select(face => new TableReading(late.Hand.Concat(new[] { face }).ToArray(),
                        late.Indicators, late.River, 13, 0, new int[0], match: late.Match, opponentMelds: late.OpponentMelds)).ToArray();
                var tracker = new TurnTracker();
                Require(tracker.Accept(draws[0]) == null, "末巡首次确认");
                LiveMortalDiscard(mortal, tracker.Accept(draws[0], DiscardStrategy.Automatic));
                Require(tracker.Accept(null) == null && tracker.Accept(null) == null && tracker.CanAct
                    && tracker.Accept(draws[0]) == null && tracker.Accept(draws[0]) == null, "短暂漏帧不重复推理");
                for (int i = 0; i < 5; i++) Require(tracker.Accept(null) == null, "漏帧期间不发布");
                Require(!tracker.CanAct && tracker.Accept(draws[1]) == null, "中断后旧建议失效，新摸牌等待两帧");
                LiveMortalDiscard(mortal, tracker.Accept(draws[1], DiscardStrategy.Automatic));
                Require(tracker.Accept(draws[1]) == null, "恢复后同一巡不重复发布");
                Console.WriteLine("末巡恢复通过　真实牌河 {0} 张，模拟连续漏帧及余牌数缺失后 Mortal 重新给出合法弃牌。", late.River.Length);
            }
        }

        private static void CheckMeldCorpus(string directory)
        {
            var matcher = new TileMatcher();
            CheckMeldImage(directory, matcher, "valid", "ff004_jpg", "0p 5p 5p/9p 9p 9p 9p", "5z 5z 5z/6m 7m 8m/4m 5m 6m",
                "6s 6s 6s/2s 2s 2s", "2m 3m 4m/暗杠 8p 8p 8p 8p");
            CheckMeldImage(directory, matcher, "valid", "ff010_jpg", "2s 3s 4s/0s 6s 7s", "", "4s 5s 6s", "");
            CheckMeldImage(directory, matcher, "valid", "ff017_jpg", "7z 7z 7z/1p 1p 1p/2p 3p 4p", "", "", "");
            CheckMeldImage(directory, matcher, "valid", "ff019_jpg", "暗杠 7m 7m 7m 7m", "0m 5m 5m/8m 8m 8m/3z 3z 3z", "", "");
            CheckMeldImage(directory, matcher, "valid", "f0072_jpg", "0p 3p 4p", "4z 4z 4z", "7s 8s 9s/2p 3p 4p/6z 6z 6z 6z", "");
            CheckMeldImage(directory, matcher, "train", "ff085_jpg.rf.5308", "2s 2s 2s", "", "6z 6z 6z/3p 4p 5p", "1z 1z 1z/5s 6s 7s/0s 3s 4s/7s 7s 7s");
            CheckFourOwnMelds(directory, matcher);
            Console.WriteLine("副露图像回放通过　真实截图覆盖四家九组、单家四组、赤宝牌与各类杠，自家四组的组合画面也通过。");
        }

        private static void CheckMeldImage(string directory, TileMatcher matcher, string split, string image, params string[] expected)
        {
            string path = MeldImagePath(directory, split, image);
            using (var raw = new Bitmap(path))
            using (var scaled = ScaleMobileCapture(raw, .25f))
                foreach (Bitmap frame in new[] { raw, scaled })
                {
                    var saved = new Pixels(frame);
                    var board = new BoardView(saved, BoardVision.FitBoard(new Rectangle(0, 0, frame.Width, frame.Height)));
                    for (int seat = 0; seat < expected.Length; seat++)
                    {
                        MeldReading tray = MeldReading.Read(board, matcher, (Seat)seat, seat == 0 ? 360 : 0);
                        string actual = MeldCodes(tray.Groups);
                        Require(actual == expected[seat] && tray.Count == tray.Groups.Length,
                            image + " · " + frame.Width + " · " + (Seat)seat + " 副露应为 " + expected[seat] + "，实际 " + actual);
                    }
                }
        }

        private static string MeldImagePath(string directory, string split, string image)
        {
            return Directory.GetFiles(Path.Combine(directory, split, "images"), image + "*.jpg").OrderBy(file => file).First();
        }

        private static void CheckFourOwnMelds(string directory, TileMatcher matcher)
        {
            using (var opened = new Bitmap(MeldImagePath(directory, "valid", "ff017_jpg")))
            using (var kan = new Bitmap(MeldImagePath(directory, "valid", "ff019_jpg")))
            {
                var three = new BoardView(new Pixels(opened), new Rectangle(0, 0, opened.Width, opened.Height));
                var fourth = new BoardView(new Pixels(kan), new Rectangle(0, 0, kan.Width, kan.Height));
                var canvas = new Pixels(BoardView.Width, BoardView.Height);
                for (int y = 0; y < canvas.Height; y++)
                    for (int x = 0; x < canvas.Width; x++)
                        canvas.Data[y * canvas.Width + x] = three.Pixel(x, y);
                // Append the concealed kan from the second screenshot to the newest end of the existing three groups.
                for (int y = 719; y < 793; y++)
                    for (int x = 1155; x < 1383; x++)
                    {
                        int slanted = x + (y - 713) / 5;
                        canvas.Data[y * canvas.Width + slanted - 552] = fourth.Pixel(slanted, y);
                    }
                MeldReading tray = MeldReading.Read(new BoardView(canvas, new Rectangle(0, 0, canvas.Width, canvas.Height)),
                    matcher, Seat.Self, handEnd: 360);
                string actual = MeldCodes(tray.Groups);
                Require(tray.Count == 4 && actual == "7z 7z 7z/1p 1p 1p/2p 3p 4p/暗杠 7m 7m 7m 7m",
                    "自家四组副露拆组和暗杠方向 · " + actual);
            }
        }

        private static void CheckMobileRoundSamples(string root, string ponPath, string nextPath)
        {
            using (var pon = new Bitmap(ponPath))
            using (var next = new Bitmap(nextPath))
            using (var detector = new YoloRiverDetector(Path.Combine(root, "models", "blue-river", "blue-river.onnx")))
            using (var mortal = new MortalAdvisor(root))
            {
                var vision = new BoardVision(detector);
                CheckMobileRoundTransition(vision, mortal, pon, next, "原图");
                foreach (float shift in new[] { 0f, .25f, .5f })
                    using (var first = ScaleMobileCapture(pon, shift))
                    using (var second = ScaleMobileCapture(next, shift))
                        CheckMobileRoundTransition(vision, mortal, first, second, "录屏尺寸，采样偏移 " + shift);

                using (var first = ScaleMobileCapture(pon))
                using (var second = ScaleMobileCapture(next, .5f))
                    CheckNextRoundRecovery(Read(first, vision), Read(second, vision), mortal);
            }
        }

        private static void CheckMobileRoundTransition(BoardVision vision, MortalAdvisor mortal, Bitmap pon, Bitmap next, string variant)
        {
            TableReading before = Read(pon, vision);
            TableReading after = Read(next, vision);
            Require(before.MeldCount == 1 && Codes(before.MeldTiles) == "5p 0p 5p" && before.FixedGroups != null
                && before.OpenTriplets.SequenceEqual(new[] { 13 }) && before.CallRestrictedKinds != null
                && before.CallRestrictedKinds.SequenceEqual(new[] { 13 }), "识别横置五筒、赤五筒和最后一张五筒 · " + variant);
            CheckMatch(before, 0, new[] { 25000, 25000, 24000, 25000 }, "东一局 · " + variant);
            CheckMatch(after, 0, new[] { 23500, 23500, 25500, 26500 }, "东一局一本场 · " + variant);
            Require(after.MeldCount == 0 && after.Closed && after.DrawIndex == 13 && after.Remaining == 62
                && Codes(after.Hand) == "1m 3m 4m 7m 2p 6p 6p 8p 8p 9p 1s 8s 2z 9s" && Codes(after.Indicators) == "7p"
                && before.Match.HonbaKnown && before.Match.Honba == 0 && after.Match.HonbaKnown && after.Match.Honba == 1
                && before.Match.Deposits == 1 && after.Match.Deposits == 1, "连庄局况及新手牌 · " + variant);

            var tracker = new TurnTracker();
            Require(tracker.Accept(before) == null, "首次读牌待确认");
            Advice first = tracker.Accept(before, DiscardStrategy.Automatic);
            Require(tracker.Accept(after) == null, "一本场首帧不抢先刷新");
            Advice second = tracker.Accept(after, DiscardStrategy.Automatic);
            Require(second != null && second.Table == after && tracker.Accept(after) == null, "同局名连庄后发布一次新建议");
            DiscardOption cut = LiveMortalDiscard(mortal, first);
            DiscardOption nextCut = LiveMortalDiscard(mortal, second);
            Console.WriteLine("K80 碰五筒到一本场 {0} 通过　Mortal 先切{1}，下一手切{2}。", variant, Tiles.Name(cut.Face), Tiles.Name(nextCut.Face));
        }

        private static void CheckNextRoundRecovery(TableReading before, TableReading after, MortalAdvisor mortal)
        {
            var oldFallback = new TableReading(before.Hand, before.Indicators, before.River, before.DrawIndex, before.MeldCount,
                new[] { 13 }, match: before.Match, remaining: before.Remaining);
            var newFallback = new TableReading(after.Hand, after.Indicators, after.River, after.DrawIndex, after.MeldCount,
                after.MeldTiles, remaining: after.Remaining);
            var tracker = new TurnTracker();
            string reason;
            Require(tracker.Accept(oldFallback) == null, "副露不完整的首帧等待确认");
            Advice failedMeld = tracker.Accept(oldFallback);
            Require(failedMeld != null && MortalInput.From(failedMeld, out reason) == null && reason == "自家副露待确认", "复现第一手临时回退");

            Require(tracker.Accept(newFallback) == null, "跳过结算界面直接出现新手牌");
            Advice failedPoints = tracker.Accept(newFallback);
            Require(failedPoints != null && MortalInput.From(failedPoints, out reason) == null && reason == "局数或点数待确认", "新牌山清掉上一手建议");
            Require(tracker.Accept(after) == null, "一帧点数回升不刷新");
            LiveMortalDiscard(mortal, tracker.Accept(after));
            Require(tracker.Accept(after) == null && tracker.Accept(newFallback) == null && tracker.Accept(newFallback) == null,
                "点数恢复后只发布一次模型建议，短暂漏读不覆盖");

            var noWallCount = new TableReading(after.Hand, after.Indicators, after.River, after.DrawIndex, after.MeldCount,
                after.MeldTiles, match: after.Match);
            var repeat = new TurnTracker();
            Require(repeat.Accept(oldFallback) == null && repeat.Accept(oldFallback) != null && repeat.Accept(noWallCount) == null,
                "同局名连庄的本场数需要两帧确认");
            LiveMortalDiscard(mortal, repeat.Accept(noWallCount));
            Require(repeat.Accept(noWallCount) == null, "单凭已确认本场数也可以识别下一手");
            Console.WriteLine("换局恢复通过　副露漏读后连续回放下一手，点数恢复即继续用 Mortal，结算跳帧也可换局。");
        }

        private static void CheckSevenMan(Bitmap screenshot, int position)
        {
            using (var frame = ScaleMobileCapture(screenshot, .25f))
            {
                var vision = new BoardVision();
                TableReading expected = Read(frame, vision);
                Require(Tiles.Code(expected.Hand[position - 1]) == "7m", "七万回归样本位置");
                // Reproduce a small sampling offset at the separator and the desktop hover lift.
                // Only move this slot, leaving both neighbouring tiles and the table in place.
                int left = position == 4 ? 490 : 619;
                foreach (int lift in new[] { 0, 32 })
                {
                    var pixels = new Pixels(frame);
                    for (int y = 630; y < 735; y++)
                        Array.Copy(pixels.Data, y * pixels.Width + left, pixels.Data,
                            (y - lift) * pixels.Width + left + 3, 62);
                    for (int y = 735 - lift; y < 735; y++)
                        for (int x = left; x < left + 65; x++)
                            pixels.Data[y * pixels.Width + x] = pixels.Data[y * pixels.Width + 1300];
                    TableReading actual = vision.Read(pixels, null);
                    Require(actual != null && actual.Hand.SequenceEqual(expected.Hand) && actual.DrawIndex == expected.DrawIndex,
                        "第 " + position + " 张七万，抬高 " + lift + " 像素 · " + (actual == null ? vision.Feedback : Codes(actual.Hand)));
                }
                Console.WriteLine("第 {0} 张七万通过　平放、悬停、相邻牌和摸牌均正确。", position);
            }
        }

        private static void CheckMobileScoreSamples(string root, string waitingPath, string drawPath, string nextPath)
        {
            using (var waiting = new Bitmap(waitingPath))
            using (var draw = new Bitmap(drawPath))
            using (var next = new Bitmap(nextPath))
            using (var detector = new YoloRiverDetector(Path.Combine(root, "models", "blue-river", "blue-river.onnx")))
            using (var mortal = new MortalAdvisor(root))
            {
                var vision = new BoardVision(detector);
                CheckSevenMan(next, 4);
                CheckMobileScoreTransition(vision, mortal, waiting, draw, next, "原图");
                foreach (InterpolationMode mode in new[] { InterpolationMode.Bilinear, InterpolationMode.NearestNeighbor,
                    InterpolationMode.HighQualityBicubic })
                    foreach (float shift in new[] { 0f, .25f, .5f })
                        using (var first = ScaleMobileCapture(waiting, shift, mode))
                        using (var second = ScaleMobileCapture(draw, shift, mode))
                        using (var third = ScaleMobileCapture(next, shift, mode))
                            CheckMobileScoreTransition(vision, mortal, first, second, third, mode + " " + shift);
                using (var scaled = ScaleMobileCapture(draw, .5f, InterpolationMode.NearestNeighbor))
                    CheckMobileScoreReacquisition(vision, mortal, scaled);
            }
        }

        private static void CheckMobileScoreTransition(BoardVision vision, MortalAdvisor mortal, Bitmap waiting, Bitmap draw,
            Bitmap next, string variant)
        {
            TableReading waitingTable = Read(waiting, vision), drawTable = Read(draw, vision), nextTable = Read(next, vision);
            int[] eastThree = { 49600, 12100, 21900, 16400 };
            CheckMatch(waitingTable, 2, eastThree, "东三局等摸 · " + variant);
            CheckMatch(drawTable, 2, eastThree, "东三局摸北 · " + variant);
            CheckMatch(nextTable, 3, new[] { 48500, 11500, 24200, 15800 }, "东四局摸發 · " + variant);
            Require(waitingTable.Match.HonbaKnown && waitingTable.Match.Honba == 1 && !waitingTable.CanDiscard
                && drawTable.Match.HonbaKnown && drawTable.Match.Honba == 1 && drawTable.Match.DealerSeatIndex == 0
                && drawTable.Match.Deposits == 0 && drawTable.CanDiscard && drawTable.Remaining == 57
                && Codes(drawTable.Hand) == "1m 3m 7m 8m 7p 7p 8p 1s 3s 3s 0s 7s 7s 4z" && drawTable.DrawIndex == 13
                && nextTable.Match.HonbaKnown && nextTable.Match.Honba == 0 && nextTable.Match.DealerSeatIndex == 3
                && nextTable.Match.Deposits == 0 && nextTable.CanDiscard && nextTable.DrawIndex == 13
                && Codes(nextTable.Hand) == "3m 3m 4m 7m 9m 1p 2p 3p 1s 3s 7s 2z 2z 6z",
                "K80 东三局到东四局的本场、供托和摸牌 · " + variant);

            var tracker = new TurnTracker();
            Require(tracker.Accept(waitingTable) == null && tracker.Accept(waitingTable) == null
                && tracker.Accept(drawTable) == null, "等摸和摸牌首帧不发布建议");
            DiscardOption third = LiveMortalDiscard(mortal, tracker.Accept(drawTable, DiscardStrategy.Automatic));
            Require(tracker.Accept(drawTable) == null && tracker.Accept(nextTable) == null, "东四局首帧等待确认");
            DiscardOption fourth = LiveMortalDiscard(mortal, tracker.Accept(nextTable, DiscardStrategy.Automatic));
            Console.WriteLine("K80 点数 {0} 通过　Mortal 东三局切{1}，东四局切{2}。", variant, Tiles.Name(third.Face), Tiles.Name(fourth.Face));
        }

        private static void CheckMobileScoreReacquisition(BoardVision vision, MortalAdvisor mortal, Bitmap draw)
        {
            TableReading readable = Read(draw, vision);
            TableReading covered;
            using (var occluded = new Bitmap(draw))
            {
                Rectangle bounds = BoardVision.FitBoard(new Rectangle(Point.Empty, draw.Size));
                float scaleX = bounds.Width / (float)BoardView.Width, scaleY = bounds.Height / (float)BoardView.Height;
                using (Graphics graphics = Graphics.FromImage(occluded))
                    graphics.FillRectangle(Brushes.Black, bounds.Left + 654 * scaleX, bounds.Top + 282 * scaleY, 34 * scaleX, 74 * scaleY);
                covered = Read(occluded, vision);
            }

            var tracker = new TurnTracker();
            Require(covered.Match == null && covered.CanDiscard && tracker.Accept(covered) == null, "左家点数遮挡后等待确认");
            Advice fallback = tracker.Accept(covered, DiscardStrategy.Automatic);
            string reason;
            Require(fallback != null && MortalInput.From(fallback, out reason) == null && reason == "局数或点数待确认",
                "点数确实缺失时临时回退");
            Require(tracker.Accept(readable) == null, "东三局分数恢复首帧等待确认");
            LiveMortalDiscard(mortal, tracker.Accept(readable, DiscardStrategy.Automatic));
            Require(tracker.Accept(readable) == null, "同一手恢复后只发布一次 Mortal 建议");
            Console.WriteLine("K80 东三局恢复通过　点数短暂遮挡后，同一摸恢复 Mortal。");
        }

        private static DiscardOption LiveMortalDiscard(MortalAdvisor mortal, Advice advice)
        {
            Require(advice != null, "读稳后的牌局发布了建议");
            MortalEvaluation published = null;
            mortal.EvaluateLiveAsync(advice, evaluation => published = evaluation, CancellationToken.None).GetAwaiter().GetResult();
            DiscardOption option = published == null || published.Suggestion == null ? null : published.Suggestion.Discard;
            Require(option != null && advice.CanDiscard(option.Face), "实时流程返回 Mortal 合法弃牌 · " + (published == null ? "无结果" : published.Reason));
            return option;
        }

        private static void CheckLiveModelRecovery(string root, Advice advice)
        {
            string path = Path.Combine(root, "models", "mortal-s42", "weights", MortalAdvisor.ModelFile);
            using (var release = new ManualResetEventSlim(false))
            using (var model = new MortalAdvisor(() => WaitForCheckpoint(release, path)))
            {
                var updates = new System.Collections.Generic.List<MortalEvaluation>();
                model.EvaluateLiveAsync(advice, result =>
                {
                    updates.Add(result);
                    release.Set();
                }, CancellationToken.None).GetAwaiter().GetResult();
                Require(updates.Count == 2 && updates[0].Reason == "Mortal 正在计算" && updates[1].Suggestion != null,
                    "模型加载慢时先显示临时规则建议，仍是同一次操作时恢复 Mortal");
            }
            using (var turn = new CancellationTokenSource())
            using (var release = new ManualResetEventSlim(false))
            using (var model = new MortalAdvisor(() => WaitForCheckpoint(release, path)))
            {
                int published = 0;
                var abandoned = model.EvaluateLiveAsync(advice, _ => published++, turn.Token);
                turn.Cancel();
                release.Set();
                abandoned.GetAwaiter().GetResult();
                Require(published == 0, "上一巡的延迟模型结果不能覆盖下一巡");
            }
            Console.WriteLine("实时推理通过　慢加载先给规则建议，完成后恢复 Mortal，已过期的操作不发布。");
        }

        private static string WaitForCheckpoint(ManualResetEventSlim release, string path)
        {
            if (!release.Wait(5000)) throw new TimeoutException("模型加载用例超时");
            return path;
        }

        private static void CheckMortalWindow(string sample, MortalAdvisor model, Bitmap drawn, Bitmap offer, Bitmap called)
        {
            Rectangle work = Screen.PrimaryScreen.WorkingArea;
            int width = Math.Min(BoardView.Width, Math.Min(work.Width - 24, (work.Height - 24) * 16 / 9));
            Rectangle canvas = BoardVision.FitBoard(new Rectangle(Point.Empty, drawn.Size));
            using (Bitmap drawBoard = drawn.Clone(canvas, drawn.PixelFormat))
            using (Bitmap offerBoard = offer.Clone(canvas, offer.PixelFormat))
            using (Bitmap calledBoard = called.Clone(canvas, called.PixelFormat))
            using (var replay = new Form { Text = "雀魂本地回放", ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual, Location = new Point(work.Left + 4, work.Top + 4),
                FormBorderStyle = FormBorderStyle.None, AutoScaleMode = AutoScaleMode.None,
                ClientSize = new Size(width, (int)Math.Round((double)drawBoard.Height * width / drawBoard.Width)) })
            using (var player = new PictureBox { Image = drawBoard, Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.StretchImage })
            using (var assistant = new AssistantForm(sample, null, model) { ShowInTaskbar = false })
            using (var process = Process.GetCurrentProcess())
            {
                replay.Controls.Add(player);
                replay.Show();
                player.Refresh();
                Application.DoEvents();
                var target = new GameWindow(replay.Handle, (uint)process.Id, replay.Text);
                using (Bitmap frame = WindowCapture.Grab(target)) Read(frame);
                assistant.Show();
                var controls = ControlsInside(assistant).ToArray();
                var windows = controls.OfType<ComboBox>().Single(box => box.AccessibleName == "雀魂窗口");
                windows.SelectedIndex = windows.Items.Add(target);
                controls.OfType<Button>().Single(button => button.Text == "开始实时").PerformClick();
                var labels = controls.OfType<Label>().ToArray();
                var grid = controls.OfType<DataGridView>().Single();
                Action<int, string> expect = (count, prompt) =>
                {
                    var wait = Stopwatch.StartNew();
                    while (!(grid.Rows.Count == count && labels.Any(label => label.Text.StartsWith("Mortal-S42 "))
                        && labels.Any(label => label.Text.StartsWith(prompt))) && wait.ElapsedMilliseconds < 5000)
                    {
                        Application.DoEvents();
                        System.Threading.Thread.Sleep(10);
                    }
                    Require(grid.Rows.Count == count && labels.Any(label => label.Text.StartsWith("Mortal-S42 "))
                        && labels.Any(label => label.Text.StartsWith(prompt)), "实时 Mortal 窗口回放 " + prompt + " / "
                            + String.Join(" | ", labels.Select(label => label.Text).Where(text => text.Length > 0)));
                };
                expect(11, "建议切");
                assistant.Activate();
                Application.DoEvents();
                controls.OfType<Button>().Single(button => button.Text == "牌上提示").PerformClick();
                Application.DoEvents();
                Func<int> badgeCount = () => assistant.VisibleBadges;
                if (TileBadgeWindow.InFront(target, assistant.Handle))
                    Require(badgeCount() == 2, "实时显示两个推荐指数");
                assistant.Location = new Point(replay.Left + width * 65 / 100, replay.Top + replay.Height * 40 / 100);
                Require(!WindowCapture.CanCopyScreen(target, WindowCapture.Bounds(target)), "置顶助手和普通雀魂窗口重叠时拒绝桌面截图");
                player.Image = offerBoard;
                player.Refresh();
                expect(10, "建议跳过");
                Require(badgeCount() == 0, "鸣牌提示期间隐藏弃牌标记");
                if (TileBadgeWindow.InFront(target, assistant.Handle))
                    Require(assistant.ActionVisible, "牌上模式显示鸣牌建议");
                player.Image = calledBoard;
                player.Refresh();
                expect(11, "建议切");
                Require(!assistant.ActionVisible, "鸣牌结束收起动作提示");
                int repeated = 0;
                grid.RowsAdded += (_, __) => repeated++;
                var hold = Stopwatch.StartNew();
                while (hold.ElapsedMilliseconds < 750)
                {
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(10);
                }
                Require(repeated == 0, "持续抓到同一次出牌画面时不刷新 Mortal 建议");
                controls.OfType<Button>().Single(button => button.Text == "面板").PerformClick();
                Require(badgeCount() == 0, "切回面板关闭标记");
            }
            Console.WriteLine("实时 Mortal 窗口回放通过　助手覆盖牌桌时，鸣牌与碰后出牌仍各发布一次。");
        }

        private static Advice CheckFirst(TableReading table)
        {
            Require(Codes(table.Hand) == FirstHand, "首图手牌 " + Codes(table.Hand));
            Require(table.DrawIndex == 13 && Codes(table.Indicators) == "4p", "首图摸牌或宝牌指示牌");
            CheckMatch(table, 0, new[] { 25000, 25000, 25000, 25000 });
            Require(Tiles.DoraAfter(table.Indicators[0]) == 13, "四筒指向五筒");
            Require(table.River.Any(tile => tile.Seat == Seat.Left && tile.Face == 28 && !tile.Sideways), "首图上家南");
            var advice = new Advice(table);
            Require(advice.Recommendation.Face == 28 && advice.Recommendation.Shanten == 4, "首图建议切南，4 向听");
            Require(advice.Recommendation.Draws.Length == 19 && advice.Recommendation.Unseen == 69, "首图进张");
            Require(Math.Abs(advice.Recommendation.Forecast.NextDraw.Value - 69.0 / 120) < 1e-12
                && !advice.Recommendation.Forecast.TwoDrawTsumo.HasValue, "首图一摸进张概率扣除手牌、指示牌和牌河");
            Require(advice.Options.Single(option => option.Face == 13).Shanten == 5, "切五筒后 5 向听");
            Console.WriteLine("首图通过　14 张手牌，四筒 → 五筒，切南保持 4 向听，19 种进张。");
            return advice;
        }

        private static void CheckMatch(TableReading table, int scheduledHand, int[] scores, string label = "首图")
        {
            MatchPosition match = table.Match;
            Require(match != null && match.ScheduledHand == scheduledHand && match.Scores.SequenceEqual(scores),
                label + " 的牌桌局数和点数 " + (match == null ? "待确认" : match.CacheKey));
        }

        private static Advice CheckPon(TableReading table)
        {
            Require(Codes(table.Hand) == OpenHand + " 7z", "碰东截图手牌 " + Codes(table.Hand));
            Require(table.DrawIndex == 10 && table.MeldCount == 1 && Codes(table.MeldTiles) == "1z 1z 1z", "碰东截图的副露");
            Require(Codes(table.Indicators) == "4z" && Tiles.DoraAfter(table.Indicators[0]) == 27, "北指向东");
            var advice = new Advice(table);
            Require(advice.Recommendation.Face == 33 && advice.Recommendation.Shanten == 0, "建议切中并保留听牌");
            Require(Codes(advice.Recommendation.Draws.Select(draw => draw.Kind).ToArray()) == "2m 5m", "碰东截图进张");
            Console.WriteLine("碰东截图通过　11 张手牌和 3 张副露，北 → 东，切中听二万、五万。");
            return advice;
        }

        private static Bitmap PackDraw(Bitmap pon)
        {
            // Reuse the sample's own tiles and close the draw gap to replay the post-call layout.
            var drawn = new Rectangle(1142, 700, 75, 126);
            var handEnd = new Rectangle(drawn.X - 23, drawn.Y, drawn.Width + 23, drawn.Height);
            var background = new Rectangle(drawn.Right + 8, drawn.Y, handEnd.Width, handEnd.Height);
            var frame = new Bitmap(pon);
            using (Bitmap tile = pon.Clone(drawn, pon.PixelFormat))
            using (Graphics graphics = Graphics.FromImage(frame))
            {
                graphics.DrawImage(pon, handEnd, background, GraphicsUnit.Pixel);
                graphics.DrawImageUnscaled(tile, handEnd.Location);
            }
            return frame;
        }

        private static Advice CheckCall(TableReading table)
        {
            Require(table.DrawIndex < 0 && table.CanDiscard && table.MeldCount == 1, "副露后的连排手牌处于待打牌状态");
            Require(Codes(table.Hand) == OpenHand + " 7z" && Codes(table.MeldTiles) == "1z 1z 1z", "碰东后识别 11 张手牌和 3 张副露");
            Require(table.CallRestrictedKinds != null && table.CallRestrictedKinds.SequenceEqual(new[] { 27 }),
                "碰东当巡禁切东");
            var advice = new Advice(table);
            Require(advice.AfterCall && advice.Recommendation != null && advice.Recommendation.Face == 33
                && advice.Recommendation.Shanten == 0 && Codes(advice.Recommendation.Draws.Select(draw => draw.Kind).ToArray()) == "2m 5m",
                "碰后直接给建议切中、听二万五万");
            Console.WriteLine("碰牌画面通过　连排的 11 张手牌可直接计算弃牌建议。");
            return advice;
        }

        private static Advice CheckRiichi(TableReading table)
        {
            Require(Codes(table.Hand) == OpenHand && table.DrawIndex < 0, "立直截图手牌与摸牌区");
            Require(table.MeldCount == 1 && Codes(table.MeldTiles) == "1z 1z 1z", "立直截图的副露");
            Require(Codes(table.Indicators) == "4z", "立直截图的指示牌");
            Require(table.River.Any(tile => tile.Seat == Seat.Left && tile.Face == 24 && tile.Sideways), "上家横置七索");
            var advice = new Advice(table);
            Require(advice.Riichi.SequenceEqual(new[] { true, false, false }), "应识别上家立直");
            Require(advice.Recommendation == null && advice.Options.All(option => option.Danger != null), "等摸牌时仍显示危险度");
            Console.WriteLine("立直截图通过　上家横置七索，10 张手牌有危险度，未触发弃牌建议。");
            return advice;
        }

        private static void CheckChiOffer(Advice advice)
        {
            CallOffer offer = advice.Table.Offer;
            CallAdvice call = advice.Call;
            Require(offer != null && offer.Actions == CallActions.Chi && offer.Target != null
                && offer.Target.Seat == Seat.Left && offer.Target.Face == 24, "识别上家七索的吃牌提示");
            Require(call.Pass.Shanten == 0 && call.Choices.Length == 1 && call.Choices[0].Shanten == 1
                && call.Recommendation == call.Pass, "吃牌会降听牌进度时建议跳过");
            var tracker = new TurnTracker();
            var waiting = new TableReading(advice.Table.Hand, advice.Table.Indicators, advice.Table.River, -1, 0, new int[0]);
            tracker.Accept(waiting);
            tracker.Accept(waiting);
            Require(!tracker.NeedsConfirmation && tracker.Accept(advice.Table) == null && tracker.NeedsConfirmation,
                "手牌不变时出现吃牌提示也要加快确认");
            Require(tracker.Accept(advice.Table) != null && !tracker.NeedsConfirmation
                && tracker.Accept(advice.Table) == null && !tracker.NeedsConfirmation, "吃牌确认后恢复正常间隔，不重复发布");
            Console.WriteLine("吃牌提示通过　上家七索，跳过保留听牌，吃后需 1 向听。");
        }

        private static void CheckKanOffers()
        {
            var tile = new RiverTile(Seat.Right, 27, false);
            int[] hand = { 27, 27, 27, 0, 3, 6, 9, 12, 15, 18, 20, 22, 29 };
            var open = new TableReading(hand, new[] { 19 }, new[] { tile }, -1, 0, new int[0],
                offer: new CallOffer(CallActions.Pon | CallActions.Other, tile, 1));
            CallAdvice openAdvice = new Advice(open).Call;
            Require(openAdvice.Choices.Any(choice => choice.Action == CallActions.Kan && choice.Name == "明杠东"),
                "有三个东且出现额外按钮时比较明杠和跳过");

            var concealed = new TableReading(hand.Concat(new[] { 27 }).ToArray(), new[] { 19 }, new RiverTile[0], 13, 0,
                new int[0], offer: new CallOffer(CallActions.Other, null, 1));
            Require(new Advice(concealed).Call.Choices.Any(choice => choice.Name == "暗杠东"), "自摸四张东时比较暗杠");

            int[] addedHand = hand.Skip(2).ToArray();
            var added = new TableReading(addedHand, new[] { 19 }, new RiverTile[0], 10, 1, new[] { 27, 27, 27 },
                offer: new CallOffer(CallActions.Other, null, 1), openTriplets: new[] { 27 });
            Require(new Advice(added).Call.Choices.Any(choice => choice.Name == "加杠东"), "手牌补足已碰的东时比较加杠");
            Console.WriteLine("杠牌选项通过　模拟明杠、暗杠和加杠，比较补牌前的牌效。");
        }

        private static void CheckPromptSample(string root, string path, bool preview)
        {
            using (var detector = new YoloRiverDetector(Path.Combine(root, "models", "blue-river", "blue-river.onnx")))
            using (var bitmap = new Bitmap(path))
            {
                var vision = new BoardVision(detector);
                TableReading table = Read(bitmap, vision);
                Require(table.Hand.Length == 13 && table.UsesYoloRiver && table.Offer != null && table.Offer.Actions == CallActions.Pon,
                    "蓝桌浏览器截图上的碰牌提示和 13 张手牌");
                Require(table.OpponentMeldCounts.SequenceEqual(new[] { 0, 0, 1 }), "碰五万截图识别下家一组副露");
                Require(table.Offer.Target != null && table.Offer.Target.Seat == Seat.Right && table.Offer.Target.Face == 4,
                    "高亮的是下家的五万");
                var tracker = new TurnTracker();
                Require(tracker.Accept(table) == null, "鸣牌按钮出现时确认稳定帧");
                Advice published = tracker.Accept(Read(bitmap, vision));
                Require(published != null && published.Call != null && published.Call.Recommendation == published.Call.Pass,
                    "碰五万未缩短有役路线时保留门前");
                CallChoice pon = published.Call.Choices.Single();
                Require(published.Call.Pass.Shanten == 2 && pon.Discard != null && pon.Route.Shanten >= 2,
                    "碰五万后的弃牌无法把有役路线推进到 1 向听");
                Require(tracker.Accept(table) == null, "同一个鸣牌提示只更新一次");
                var dismissed = new TableReading(table.Hand, table.Indicators, table.River, table.DrawIndex, table.MeldCount,
                    table.MeldTiles, table.UsesYoloRiver);
                Require(tracker.Accept(dismissed) == null, "确认选择已经结束");
                Advice after = tracker.Accept(dismissed);
                Require(after != null && after.Call == null && tracker.Accept(dismissed) == null, "退出鸣牌比较后保持等牌状态");
                if (preview)
                {
                    using (var form = new AssistantForm(path, detector) { ShowInTaskbar = false })
                    {
                        form.Show();
                        ControlsInside(form).OfType<Button>().Single(button => button.Text == "样图").PerformClick();
                        var labels = ControlsInside(form).OfType<Label>().ToArray();
                        var timeout = Stopwatch.StartNew();
                        while (!labels.Any(label => label.Text == "建议跳过") && timeout.ElapsedMilliseconds < 2500)
                        {
                            Application.DoEvents();
                            System.Threading.Thread.Sleep(10);
                        }
                        Require(labels.Any(label => label.Text == "建议跳过"), "小窗从截图显示考虑有役路线的鸣牌建议");
                        Require(ControlsInside(form).OfType<TextBox>().Any(box => box.Text.Contains("碰五万后切" + Tiles.Name(pon.Discard.Face))
                            && box.Text.Contains("跳过")), "小窗显示碰牌与跳过的比较");
                        var grid = ControlsInside(form).OfType<DataGridView>().Single();
                        Require(!grid.Columns[3].Visible && grid.Columns.Cast<DataGridViewColumn>().Count(column =>
                            column.Visible && Advice.OpponentNames.Contains(column.HeaderText)) == 3, "鸣牌时手牌表列出三家的放铳估算");
                        SaveWindowPreview(root, form, "preview-call.png");
                        form.Size = form.MinimumSize;
                        SaveWindowPreview(root, form, "preview-call-narrow.png");
                    }
                }
                Console.WriteLine("第一张蓝桌截图通过　比较碰五万后切{0}和跳过，有役路线未推进，保留门前。", Tiles.Name(pon.Discard.Face));
            }
        }

        private static void CheckYaku()
        {
            // With 123m open, only the white dragon completes an ordinary yaku in this shanpon wait.
            int[] hand = { 1, 1, 10, 11, 12, 21, 22, 23, 31, 31 };
            int[] meld = { 0, 1, 2 };
            var doraWait = new TableReading(hand, new[] { 0 }, new RiverTile[0],
                -1, 1, meld, roundWind: 27, seatWind: 28);
            var ready = new Advice(doraWait);
            Require(ready.Shanten == 0 && ready.WaitingDraws.Length == 2, "双碰等待有两种牌形和牌");
            Draw dora = ready.WaitingDraws.Single(draw => draw.Kind == 1);
            Draw white = ready.WaitingDraws.Single(draw => draw.Kind == 31);
            Require(!dora.Win.HasYaku && white.Win.Ron == "役牌" && white.Win.Tsumo == "役牌",
                "宝牌不能单独成役，后付役牌能和");
            Require(Math.Abs(ready.WaitingForecast.NextDraw.Value - 2.0 / 122) < 1e-12
                && Math.Abs(ready.WaitingForecast.TwoDrawTsumo.Value - (1 - 120.0 * 119 / (122 * 121))) < 1e-12,
                "一摸和两摸自摸概率只计有役一侧");
            var furiten = new TableReading(hand, doraWait.Indicators, new[] { new RiverTile(Seat.Self, 1, false) },
                -1, 1, meld, roundWind: 27, seatWind: 28);
            var furitenAdvice = new Advice(furiten);
            Require(furitenAdvice.WaitingFuriten && Math.Abs(furitenAdvice.WaitingForecast.NextDraw.Value - 2.0 / 121) < 1e-12,
                "自己切过无役一侧的和牌时仍振听，有役自摸概率照常计算");
            var offered = new RiverTile(Seat.Right, 31, false);
            var furitenPrompt = new TableReading(hand, doraWait.Indicators, furiten.River.Concat(new[] { offered }).ToArray(),
                -1, 1, meld, offer: new CallOffer(CallActions.Pon, offered), roundWind: 27, seatWind: 28);
            CallChoice pass = new Advice(furitenPrompt).Call.Pass;
            Require(pass.Furiten && Math.Abs(pass.Forecast.NextDraw.Value - 1.0 / 120) < 1e-12,
                "跳过鸣牌时展示原听口振听和扣除鸣牌目标后的概率");

            var noYakuDrawn = new TableReading(hand.Concat(new[] { 1 }).ToArray(), doraWait.Indicators, new RiverTile[0],
                10, 1, meld, roundWind: 27, seatWind: 28);
            var complete = new Advice(noYakuDrawn);
            Require(complete.Shanten < 0 && complete.Completed != null && !complete.Completed.HasYaku
                && complete.Recommendation != null, "无役成形后仍能给出合法弃牌建议");

            var tanyao = new TableReading(new[] { 11, 12, 13, 21, 22, 23, 5, 5, 25, 25 }, new[] { 0 },
                new RiverTile[0], -1, 1, new[] { 1, 2, 3 }, roundWind: 27, seatWind: 28);
            var simple = new Advice(tanyao);
            Require(simple.WaitingDraws.Any(draw => draw.Kind == 5 && draw.Win.Ron == "断幺九"), "雀魂四麻允许食断");

            var withEast = new TableReading(hand.Select(face => face == 31 ? 27 : face).ToArray(), new[] { 0 }, new RiverTile[0],
                -1, 1, meld, roundWind: 27, seatWind: 28);
            var changeWind = new TableReading(withEast.Hand, withEast.Indicators, withEast.River, -1, 1, meld, roundWind: 28, seatWind: 29);
            Require(new Advice(withEast).WaitingDraws.Single(draw => draw.Kind == 27).Win.HasYaku
                && !new Advice(changeWind).WaitingDraws.Single(draw => draw.Kind == 27).Win.HasYaku,
                "同一风牌按场风和自风判定役牌");
            Console.WriteLine("雀魂常规役通过　宝牌无役、食断、后付役牌、场风自风和牌河振听。");
        }

        private static void CheckCallYakuPaths()
        {
            // East 2 from the Mahjong Soul throne replay 260101_0a838735, line 320.
            var offered = new RiverTile(Seat.Left, 16, false);
            var discards = new[]
            {
                new[] { 0, 31, 25, 24, 19 },
                new[] { 26, 27, 31, 2 },
                new[] { 28, 30, 17, 31, 30 },
                new[] { 18, 0, 31, 18 }
            };
            RiverTile[] river = discards.SelectMany((faces, seat) => faces.Select(face =>
                new RiverTile((Seat)seat, face, false))).Concat(new[] { offered }).ToArray();
            var noNearYaku = new TableReading(new[] { 2, 3, 5, 11, 35, 16, 16, 17, 29, 29 }, new[] { 28 }, river, -1, 1,
                new[] { 14, 14, 14 }, offer: new CallOffer(CallActions.Pon, offered), roundWind: 27, seatWind: 29,
                match: new MatchPosition(1, 1, 2, 3, new[] { 32200, 25500, 18800, 22500 }, 1));
            var old = new Advice(noNearYaku, policy: DiscardPolicy.UnifiedLate).Call;
            Require(old.Recommendation != null && old.Recommendation.Action == CallActions.Pon
                && old.Recommendation.Shanten == 1 && old.Recommendation.Forecast.TwoDrawTsumo == 0,
                "实谱中旧策略会把碰八筒后的牌形一向听当成进度");
            foreach (DiscardPolicy policy in new[] { DiscardPolicy.YakuAware, DiscardPolicy.YakuDefense, DiscardPolicy.YakuProgress })
            {
                var revised = new Advice(noNearYaku, policy: policy).Call;
                Require(revised.Recommendation == revised.Pass && revised.PassReason.Contains("有役"),
                    "只有一向听形状、两摸无法留下有役听口时建议跳过");
            }

            var white = new RiverTile(Seat.Right, 31, false);
            var yakuhai = new TableReading(new[] { 1, 2, 3, 4, 8, 10, 11, 12, 23, 24, 25, 31, 31 },
                new[] { 3 }, new[] { white }, -1, 0, new int[0],
                offer: new CallOffer(CallActions.Pon, white), roundWind: 27, seatWind: 27);
            var confirmed = new Advice(yakuhai, policy: DiscardPolicy.YakuAware).Call;
            Require(confirmed.Recommendation != null && confirmed.Recommendation.Action == CallActions.Pon
                && confirmed.Recommendation.Shanten == 0 && confirmed.Recommendation.WinningUnseen > 0,
                "确认役牌且碰后有活张时仍可推荐鸣牌");
            Console.WriteLine("鸣牌有役路线通过　保留可和的役牌，拒绝实谱中无近期有役听口的一向听吃碰。");
        }

        private static void CheckEastMatchPosition(TableReading source)
        {
            var scores = new[] { 35200, 29800, 19100, 15900 };
            var south = new TableReading(source.Hand, source.Indicators, source.River, source.DrawIndex,
                source.MeldCount, source.MeldTiles, match: new MatchPosition(3, 0, 1, 0, scores));
            TableReading east = south.WithLength(MatchLength.East);
            Require(south.Match.LastScheduledHand == 7 && east.Match.LastScheduledHand == 3
                && east.Hand == south.Hand && east.River == south.River && east.Match.Scores.SequenceEqual(scores)
                && east.WithLength(MatchLength.East) == east, "切换赛制保留公开牌面和点数");
            Require(new PlacementModel(south.Match).RespectsOpponentRiskBudget(.059, .055)
                && !new PlacementModel(east.Match).RespectsOpponentRiskBudget(.059, .055),
                "东风领先的东四已经进入终盘，半庄同一局仍有南场");
            Console.WriteLine("东风场通过　东四按终盘点差调整，不把它当作半庄中段。");
        }

        private static void CheckMatchLength(string root, Bitmap sample, bool preview)
        {
            // Apply a real East caption to the same hand and scoreboard so only the format differs.
            using (var caption = new Bitmap(Path.Combine(root, "samples", "match-length-east.png")))
            using (var eastFrame = new Bitmap(sample))
            using (var hiddenFrame = new Bitmap(sample))
            {
                Rectangle viewport = BoardVision.FitBoard(new Rectangle(Point.Empty, sample.Size));
                int left = viewport.X + 32, top = viewport.Y + 148;
                using (Graphics graphic = Graphics.FromImage(eastFrame)) graphic.DrawImageUnscaled(caption, left, top);
                using (Graphics graphic = Graphics.FromImage(hiddenFrame)) graphic.FillRectangle(Brushes.Black, left, top, caption.Width, caption.Height);
                var vision = new BoardVision();
                TableReading south = Read(sample, vision);
                TableReading east = Read(eastFrame, vision);
                TableReading hidden = Read(hiddenFrame, vision);
                Require(south.DetectedLength == MatchLength.South && south.Match.Length == MatchLength.South
                    && east.DetectedLength == MatchLength.East && east.Match.Length == MatchLength.East
                    && east.Hand.SequenceEqual(south.Hand) && east.Match.ScheduledHand == south.Match.ScheduledHand
                    && east.Match.Scores.SequenceEqual(south.Match.Scores), "同样是东一局，用真实标签区分东风和半庄");
                Require(hidden.DetectedLength == MatchLength.Unknown && hidden.Match.Length == MatchLength.Unknown
                    && new Advice(hidden).PlacementFor(DiscardStrategy.Automatic) == null
                    && new Advice(hidden.WithLength(MatchLength.East)).PlacementFor(DiscardStrategy.Automatic) != null,
                    "标签遮挡仍识别手牌，确认赛制后才使用终盘顺位评分");

                var formats = new MatchLengthTracker();
                Require(!formats.Accept(south, south.DetectedLength) && formats.Length == MatchLength.Unknown
                    && !formats.Accept(south, south.DetectedLength) && formats.Length == MatchLength.South,
                    "实时模式连续两帧读稳才确认赛制");
                Require(!formats.Accept(east, east.DetectedLength) && formats.Length == MatchLength.South
                    && !formats.Accept(south, south.DetectedLength) && formats.Length == MatchLength.South,
                    "单帧变化不会切换赛制");
                Require(!formats.Accept(east, east.DetectedLength) && formats.Accept(east, east.DetectedLength)
                    && formats.Length == MatchLength.East, "识别到新赛制后可以结束上一场的手动选择");
                for (int i = 0; i < 3; i++)
                    Require(!formats.Accept(hidden, hidden.DetectedLength) && formats.Length == MatchLength.East,
                        "短时遮挡保留已经确认的赛制");
                Require(!formats.Accept(hidden, hidden.DetectedLength) && formats.Length == MatchLength.Unknown, "持续遮挡回到待选赛制");

                var turns = new TurnTracker();
                Require(turns.Accept(hidden) == null && turns.Accept(hidden) != null && turns.Accept(hidden) == null
                    && turns.Accept(east) != null && turns.Accept(east) == null, "当前摸牌赛制确认后只重算一次");
                if (preview) CheckUnknownMatchLengthPreview(root, hiddenFrame);
            }
            Console.WriteLine("赛制识别通过　真实东风、半庄标签、短时和持续遮挡、手动回退及建议去重。");
        }

        private static void CheckUnknownMatchLengthPreview(string root, Bitmap hiddenFrame)
        {
            string path = Path.Combine(root, "build", "match-length-unreadable.png");
            hiddenFrame.Save(path, ImageFormat.Png);
            using (var form = new AssistantForm(path) { ShowInTaskbar = false })
            {
                form.Show();
                var controls = ControlsInside(form).ToArray();
                var picker = controls.OfType<ComboBox>().Single(box => box.AccessibleName == "对局长度");
                controls.OfType<Button>().Single(button => button.Text == "样图").PerformClick();
                var timer = Stopwatch.StartNew();
                while (!picker.AccessibleDescription.Contains("赛制未读稳") && timer.ElapsedMilliseconds < 2500)
                {
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(10);
                }
                Require(picker.AccessibleDescription.Contains("请选"), "画面无法确认赛制时提示选择");
                form.Size = form.MinimumSize;
                SaveWindowPreview(root, form, "preview-mode-unreadable.png");
                picker.SelectedItem = "东风";
                Require(picker.AccessibleDescription == "手动选择东风", "可手选东风");
                picker.SelectedItem = "半庄";
                Require(picker.AccessibleDescription == "手动选择半庄", "可手选半庄");
                picker.SelectedItem = "自动识别";
                Require(picker.AccessibleDescription.Contains("赛制未读稳"), "可恢复自动识别");
            }
        }

        private static Advice CheckDrawForecasts()
        {
            int[] hand = { 1, 1, 25, 31 };
            int[] melds = { 0, 1, 2, 11, 12, 13, 24, 25, 26 };
            var table = new TableReading(hand, new int[0], new RiverTile[0], -1, 3, melds, roundWind: 27, seatWind: 28);
            int[] counts = Enumerable.Range(0, Tiles.Kinds).Select(kind => hand.Count(face => face == kind)).ToArray();
            int[] meldCopies = Enumerable.Range(0, Tiles.Kinds).Select(kind => melds.Count(face => face == kind)).ToArray();
            int[] visible = Enumerable.Repeat(4, Tiles.Kinds).ToArray();
            visible[1] = 3;
            visible[27] = 3;
            visible[31] = 1;
            var solver = new Shanten(3);
            Require(solver.Calculate(counts) == 1, "概率验算手牌为一向听");
            string original = Shanten.CountsKey(counts);
            var projection = new DrawProjection(table, solver, visible, meldCopies);
            DrawForecast forecast = projection.Estimate(counts, 1, new[] { new Draw(1, 1), new Draw(31, 3) });
            // The first white leaves two white dragons as winning draws. The first 2m leaves only no-yaku waits.
            Require(Math.Abs(forecast.NextDraw.Value - 4.0 / 5) < 1e-12
                && Math.Abs(forecast.TwoDrawTsumo.Value - 6.0 / 20) < 1e-12
                && Math.Abs(forecast.AverageWinningAfterProgress.Value - 1.5) < 1e-12
                && Shanten.CountsKey(counts) == original, "两摸概率扣掉第一摸并过滤形听无役");

            // Q106 from the local reference readme: 3445m 5666p 677899s.
            int[] example = { 2, 3, 3, 4, 13, 14, 14, 14, 23, 24, 24, 25, 26, 26 };
            var clock = Stopwatch.StartNew();
            var advice = new Advice(new TableReading(example, new int[0], new RiverTile[0], 13, 0, new int[0]));
            clock.Stop();
            DiscardOption four = advice.Options.Single(option => option.Face == 3);
            DiscardOption seven = advice.Options.Single(option => option.Face == 24);
            Require(four.Shanten == 1 && seven.Shanten == 1 && four.Unseen == 30 && seven.Unseen == 34
                && four.Forecast.AverageWinningAfterProgress > seven.Forecast.AverageWinningAfterProgress
                && four.Forecast.TwoDrawTsumo > seven.Forecast.TwoDrawTsumo && advice.Recommendation == four,
                "参考牌例优先切四万，虽然少四张进张，但下一步听口更宽");
            Console.WriteLine("概率通过　五张未见牌示例一摸进张 80%，两摸有役自摸 30%。Q106 建议切四万，四万和七索的两摸自摸概率分别为 {0:P2}、{1:P2}，分析耗时 {2} ms。",
                four.Forecast.TwoDrawTsumo.Value, seven.Forecast.TwoDrawTsumo.Value, clock.ElapsedMilliseconds);
            return advice;
        }

        private static void CheckScoring()
        {
            // 123345m 45556p 678s, winning 8s. Riichi + pinfu + two dora is 4 han, 30 fu.
            int[] pinfu = { 0, 1, 2, 2, 3, 4, 12, 13, 13, 13, 14, 23, 24, 25 };
            WinningTile child = ScoreHand(pinfu, new[] { 0, 0 }, 25, 28, true);
            WinningTile parent = ScoreHand(pinfu, new[] { 0, 0 }, 25, 27, true);
            Require(child.RonScore.Han == 4 && child.RonScore.Fu == 30 && child.RonScore.Points == 7700
                && child.TsumoScore.Han == 5 && child.TsumoScore.Fu == 20 && child.TsumoScore.Points == 8000
                && parent.RonScore.Points == 11600, "雀魂不切上满贯，平和自摸 20 符，亲家按倍率结算");

            int[] pairs = { 0, 0, 2, 2, 3, 3, 13, 13, 15, 15, 21, 21, 26, 26 };
            WinningTile seven = ScoreHand(pairs, new int[0], 26, 28, false);
            Require(seven.RonScore.Han == 2 && seven.RonScore.Fu == 25 && seven.RonScore.Points == 1600
                && seven.TsumoScore.Points == 3200, "七对子固定 25 符且自摸分开结算");

            int[] eastPair = { 0, 0, 0, 3, 4, 5, 10, 11, 12, 22, 23, 24, 27, 27 };
            WinningTile doubleWind = ScoreHand(eastPair, new int[0], 24, 27, true);
            Require(doubleWind.RonScore.Fu == 50 && doubleWind.RonScore.Han == 1, "连风牌作雀头计 4 符");

            int[] doraHand = pinfu.Select((face, index) => index == 5 ? 34 : face).ToArray();
            WinningTile withRed = ScoreHand(doraHand, new[] { 0, 0 }, 25, 28, true);
            Require(withRed.RonScore.Han == 5 && withRed.RonScore.Points == 8000, "可见赤五在已有役的基础上加一番");
            Console.WriteLine("计分通过　平和、七对子、连风牌、赤宝牌、亲家和不切上满贯。");
        }

        private static WinningTile ScoreHand(int[] hand, int[] indicators, int last, int wind, bool riichi,
            WinContext context = default(WinContext))
        {
            var table = new TableReading(hand, indicators, new RiverTile[0], 13, 0, new int[0], roundWind: 27, seatWind: wind);
            int[] counts = Enumerable.Range(0, Tiles.Kinds).Select(kind => hand.Count(face => Tiles.Kind(face) == kind)).ToArray();
            return YakuRules.Check(table, counts, last, riichi, context: context);
        }

        private static void CheckSituationalScoring()
        {
            int[] pinfu = { 0, 1, 2, 2, 3, 4, 12, 13, 13, 13, 14, 23, 24, 25 };
            var context = new WinContext(WinSituation.DoubleRiichi | WinSituation.Ippatsu, new[] { 0 });
            WinningTile declared = ScoreHand(pinfu, new int[0], 25, 28, true, context);
            Require(declared.RonScore.Han == 5 && declared.RonScore.Yaku.Contains("双立直")
                && declared.RonScore.Yaku.Contains("一发") && declared.TsumoScore.Han == 6, "双立直、一发及里宝计分");
            Require(ScoreHand(pinfu, new int[0], 25, 28, false, context).RonScore.Han == 1, "默听时不计立直、一发和里宝");

            int[] hand = { 3, 4, 5, 15, 16, 17, 22, 23, 24, 11, 11 };
            var open = new TableReading(hand, new int[0], new RiverTile[0], 10, 1, new[] { 0, 1, 2 }, roundWind: 27, seatWind: 28);
            int[] counts = Enumerable.Range(0, Tiles.Kinds).Select(kind => hand.Count(face => face == kind)).ToArray();
            WinningTile rinshan = YakuRules.Check(open, counts, 24, false, context: new WinContext(WinSituation.Rinshan));
            WinningTile chankan = YakuRules.Check(open, counts, 24, false, context: new WinContext(WinSituation.Chankan));
            WinningTile last = YakuRules.Check(open, counts, 24, false, context: new WinContext(WinSituation.LastDiscard));
            WinningTile lastDraw = YakuRules.Check(open, counts, 24, false, context: new WinContext(WinSituation.LastDraw));
            Require(rinshan.RonScore == null && rinshan.TsumoScore.Yaku == "岭上开花" && rinshan.TsumoScore.Points == 1100
                && chankan.TsumoScore == null && chankan.RonScore.Yaku == "抢杠" && chankan.RonScore.Points == 1000
                && last.RonScore.Yaku == "河底捞鱼" && lastDraw.TsumoScore.Yaku == "海底摸月", "场况役只授予相应的和牌方式");

            int[] orphans = { 0, 8, 9, 17, 18, 26, 27, 28, 29, 30, 31, 32, 33, 27 };
            WinningTile heaven = ScoreHand(orphans, new int[0], 0, 27, false, new WinContext(WinSituation.Heavenly));
            Require(heaven.TsumoScore.Yakuman == 3 && heaven.TsumoScore.Points == 144000,
                "天和为国士无双保留最高计点的和牌选择");
            Console.WriteLine("半庄计分通过　双立直、一发、里宝、岭上、抢杠、海底、河底和天和复合役满。");
        }

        private static void CheckRiichiKan()
        {
            int[] sameWait = { 0, 0, 0, 3, 4, 5, 12, 13, 14, 24, 25, 27, 27, 0 };
            int[] nineGates = { 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8, 8, 8, 0 };
            var legal = new TableReading(sameWait, new int[0], new RiverTile[0], 13, 0, new int[0]);
            var illegal = new TableReading(nineGates, new int[0], new RiverTile[0], 13, 0, new int[0]);
            var wrongDraw = new TableReading(sameWait, new int[0], new RiverTile[0], 11, 0, new int[0]);
            Require(CallAdvisor.RiichiKanKeepsWaits(legal, 0) && !CallAdvisor.RiichiKanKeepsWaits(illegal, 0)
                && !CallAdvisor.RiichiKanKeepsWaits(wrongDraw, 0), "立直后暗杠不能改听口或使用与摸牌无关的四张");
            Console.WriteLine("立直暗杠通过　保留原听口，挡住改听口和送杠。");
        }

        private static void CheckDrawSettlementValue()
        {
            int[] hand = { 1, 1, 21, 22 };
            int[] melds = { 0, 1, 2, 12, 13, 14, 24, 25, 26 };
            const int indicator = 16;
            RiverTile[] lateRiver = Enumerable.Range(0, Tiles.Kinds).Where(kind => kind != 20 && kind != 23)
                .SelectMany(kind => Enumerable.Repeat(kind,
                    4 - hand.Count(face => face == kind) - melds.Count(face => face == kind) - (kind == indicator ? 1 : 0)))
                .Take(60).Select((kind, i) => new RiverTile((Seat)(i % 4), kind, false)).ToArray();
            var late = new TableReading(hand, new[] { indicator }, lateRiver, -1, 3, melds, roundWind: 28, seatWind: 29);
            var early = new TableReading(hand, new[] { indicator }, new RiverTile[0], -1, 3, melds, roundWind: 27, seatWind: 29);
            Advice nearDraw = new Advice(late);
            Advice earlyHand = new Advice(early);
            Require(nearDraw.Shanten == 0 && nearDraw.WaitingDraws.Length == 2 && nearDraw.WaitingForecast.NextDraw == 0
                && nearDraw.WaitingAttack.ExpectedPoints == 0 && nearDraw.WaitingAttack.DrawSettlement > 0
                && earlyHand.WaitingAttack.DrawSettlement == 0,
                "末巡形听无役计入形式听牌价值，常规和牌和早巡仍按原口径估算");
            Console.WriteLine("终盘候选通过　形式听牌的流局价值与有役和牌分开计算。");
        }

        private static void CheckRulesSample(string root, string path)
        {
            using (var detector = new YoloRiverDetector(Path.Combine(root, "models", "blue-river", "blue-river.onnx")))
            using (var screenshot = new Bitmap(path))
            {
                var vision = new BoardVision(detector);
                TableReading table = Read(screenshot, vision);
                Require(Codes(table.Hand) == "1m 1m 3m 2s 4s 6s 6s" && table.MeldCount == 2
                    && Codes(table.MeldTiles) == "3p 4p 0p 9s 9s 9s", "两组副露与七张手牌分开读取");
                Require(table.RoundWind == 27 && table.SeatWind == 28, "最新截图为东场、自风南");
                Require(table.OpponentMeldCounts[1] == 2, "两组自家副露的截图也识别出对家两组副露");
                Require(MeldCodes(table.OpponentMelds[1]) == "4z 4z 4z/1s 2s 3s", "对家碰北和吃一二三索分别识别");
                var tracker = new TurnTracker();
                Require(tracker.Accept(table) == null, "等候鸣牌提示稳定");
                Advice prompted = tracker.Accept(Read(screenshot, vision));
                Require(prompted != null && prompted.Call != null && prompted.Call.Recommendation == prompted.Call.Pass
                    && table.Offer.Target.Seat == Seat.Right && table.Offer.Target.Face == 0, "新的一万碰牌选择建议跳过");
                Require(prompted.Call.Choices.Single().Action == CallActions.Pon, "确实比较了一万碰牌");
                CheckModelMelds(prompted, 2, "N N N", "1s 2s 3s");
                var ponTable = new TableReading(table.Hand.Skip(2).ToArray(), table.Indicators,
                    table.River.Where(tile => tile != table.Offer.Target).ToArray(), -1, 3,
                    table.MeldTiles.Concat(new[] { 0, 0, 0 }).ToArray(), callRestrictedKinds: new[] { 0 },
                    roundWind: table.RoundWind, seatWind: table.SeatWind, opponentMeldCounts: table.OpponentMeldCounts);
                DiscardOption threeMan = new Advice(ponTable).Options.Single(option => option.Face == 2);
                Require(threeMan.Shanten == 0 && threeMan.WinningUnseen == 0 && threeMan.Draws.Length == 1 && threeMan.Draws[0].Kind == 20
                    && !threeMan.Draws[0].Win.HasYaku && threeMan.Forecast.NextDraw == 0 && threeMan.Forecast.TwoDrawTsumo == 0,
                    "碰一万后切三万只有无役的三索等待，有役自摸概率为零");

                using (var packed = new Bitmap(screenshot))
                {
                    // Replay eight adjacent concealed tiles with the same two real groups and the call prompt dismissed.
                    using (Graphics graphics = Graphics.FromImage(packed))
                    {
                        graphics.DrawImage(screenshot, new Rectangle(1186, 1028, 646, 135),
                            new Rectangle(1186, 937, 646, 85), GraphicsUnit.Pixel);
                        graphics.DrawImage(screenshot, new Rectangle(1194, 1198, 108, 182),
                            new Rectangle(656, 1198, 108, 182), GraphicsUnit.Pixel);
                    }
                    TableReading ready = Read(packed, vision);
                    Require(ready.Hand.Length == 8 && ready.DrawIndex < 0 && ready.MeldCount == 2 && ready.Offer == null
                        && ready.CanDiscard, "两组副露后的连排八张手牌处于待打牌状态");
                    Require(tracker.Accept(ready) == null, "确认连排手牌稳定");
                    Advice after = tracker.Accept(Read(packed, vision));
                    Require(after != null && after.AfterCall && after.Recommendation != null && tracker.Accept(ready) == null,
                        "连排手牌触发一次弃牌建议");
                }
                Console.WriteLine("新截图通过　七张手牌与两组副露，碰一万后等三索但常规无役，建议跳过。连排八张也可给弃牌建议。");
            }
        }

        private static void CheckResized(Bitmap first)
        {
            const int topBar = 65;
            const int width = 1280;
            int height = (int)Math.Round((double)first.Height * width / first.Width);
            using (var frame = new Bitmap(width, height + topBar))
            {
                using (Graphics graphics = Graphics.FromImage(frame))
                {
                    graphics.Clear(Color.FromArgb(38, 41, 43));
                    graphics.DrawImage(first, new Rectangle(0, topBar, width, height));
                }
                TableReading table = Read(frame);
                Require(Codes(table.Hand) == FirstHand && Codes(table.Indicators) == "4p", "缩小并加浏览器顶栏的截图");
            }
            Console.WriteLine("缩放截图通过　1280 像素宽，带模拟浏览器顶栏。");
        }

        private static void CheckDefense(TableReading source)
        {
            var river = source.River.Concat(new[] { new RiverTile(Seat.Left, 29, true) }).ToArray();
            var table = new TableReading(source.Hand, source.Indicators, river, source.DrawIndex, source.MeldCount, source.MeldTiles);
            var advice = new Advice(table);
            DiscardOption south = advice.Options.Single(option => option.Face == 28);
            Require(advice.Fold && advice.Recommendation == south, "有立直威胁时优先已确认的现物");
            Require(south.ByOpponent[0].Score == 0 && south.ByOpponent[1].Score > 0 && south.ByOpponent[2].Score > 0, "现物按对手计算");
            Require(south.ByOpponent[0].Risk.Probability == 0 && south.Risk.Probability > 0,
                "上家现物仍可能放铳给另外两家");

            var visible = new int[Tiles.Kinds];
            visible[4] = 1;
            int[] dora = { 4 };
            var empty = new System.Collections.Generic.HashSet<int>();
            var suji = new System.Collections.Generic.HashSet<int> { 1, 7 };
            DiscardRisk unsuji = new OpponentThreat(table, Seat.Left, empty, visible, dora, true).Estimate(4);
            DiscardRisk bothSuji = new OpponentThreat(table, Seat.Left, suji, visible, dora, true).Estimate(4);
            DiscardRisk withoutDora = new OpponentThreat(table, Seat.Left, empty, visible, new int[0], true).Estimate(4);
            Require(bothSuji.Probability < unsuji.Probability && unsuji.Probability == withoutDora.Probability
                && unsuji.ExpectedLoss > withoutDora.ExpectedLoss, "双筋降低命中估计，舍宝牌提高预计失点");
            Console.WriteLine("放铳模型通过　现物逐家计算，双筋降低估算概率，宝牌提高预计失点。");
        }

        private static Advice CheckOpponentModel(TableReading source)
        {
            Func<Seat, int, int[], RiverTile[]> section = (seat, sideways, faces) => faces.Select((face, index) =>
                new RiverTile(seat, face, index == sideways, new Rectangle(10 + index % 6 * 46, 10 + index / 6 * 62, 42, 48))).ToArray();
            RiverTile[] left = section(Seat.Left, 1, new[] { 8, 11, 27, 31 });
            RiverTile[] across = section(Seat.Across, -1, new[] { 30, 15, 17, 1, 8, 11 });
            RiverTile[] right = section(Seat.Right, -1, new[] { 3, 14, 5, 8, 16 });
            RiverTile[] river = left.Concat(across).Concat(right).Reverse().ToArray();
            Func<RiverTile[], CallOffer, TableReading> read = (tiles, offer) => new TableReading(source.Hand,
                source.Indicators, tiles, source.DrawIndex, source.MeldCount, source.MeldTiles, offer: offer,
                roundWind: source.RoundWind, seatWind: source.SeatWind, match: source.Match);
            var baseline = new Advice(read(river, null), policy: DiscardPolicy.Selective);
            var model = baseline.OpponentsFor(DiscardPolicy.OpponentAware);
            Require(model.Folding(1) > 0 && model.Folding(0) == 0 && model.Folding(2) == 0,
                "按实际牌河位置重建顺序，立直后连续打现物才提示对家疑似转守");
            DiscardOption twoMan = baseline.Options.Single(option => option.Face == 1);
            double adjusted = model.RiskAgainst(twoMan, 0).Probability;
            Require(model.PassedRiichi(0, 1) && adjusted > 0 && adjusted < twoMan.ByOpponent[0].Risk.Probability
                && model.RiskAgainst(twoMan, 2).Probability == twoMan.ByOpponent[2].Risk.Probability,
                "估算已通过的牌只调低对应立直家的风险，且保留视觉不确定性");

            var pending = new OpponentModel(read(river, new CallOffer(CallActions.Pon, right.Last())));
            Require(model.PassedRiichi(0, right.Last().Face) && !pending.PassedRiichi(0, right.Last().Face),
                "当前正等待处理的弃牌不能当成已通过");
            RiverTile[] pushed = river.Select(tile => tile == across.Last()
                ? new RiverTile(tile.Seat, 22, false, tile.BoundsInRiver) : tile).ToArray();
            Require(new OpponentModel(read(pushed, null)).Folding(1) == 0, "对手转打非现物后撤销转守判断");
            var ron = new WinningTile(new HandScore("断幺九", 1, 30, 0, false, false), null);
            var payout = new AttackValue(1000, 160, false, 0, true);
            var harderRon = new[] { new Draw(1, 2, ron) };
            Require(model.ExpectedPoints(payout, harderRon, false, 0) < payout.ExpectedPoints
                && model.ExpectedPoints(payout, new[] { new Draw(11, 2, ron) }, false, 0) == payout.ExpectedPoints
                && model.ExpectedPoints(payout, harderRon, true, 0) == payout.ExpectedPoints,
                "转守对手减少危险待牌的荣和机会，自摸和转守者会打的现物不作同样折减");
            Require(model.Score(payout, twoMan, harderRon, false, 1, DiscardPolicy.OpponentTempo)
                    > model.Score(payout, twoMan, harderRon, false, 1, DiscardPolicy.OpponentAware)
                && model.Score(payout, twoMan, harderRon, false, 2, DiscardPolicy.OpponentTempo)
                    == model.Score(payout, twoMan, harderRon, false, 2, DiscardPolicy.OpponentAware),
                "保护一向听时只降低近听候选的额外风险扣分");
            RiverTile[] missing = river.Select(tile => tile == left[1]
                ? new RiverTile(tile.Seat, tile.Face, true, new Rectangle(56, 72, 58, 41)) : tile).ToArray();
            var uncertain = new OpponentModel(read(missing, null));
            Require(!uncertain.PassedRiichi(0, 1) && uncertain.Folding(1) == 0, "牌河漏检不能把立直之前的弃牌算为已通过");
            Console.WriteLine("对手攻守通过　核对连续现物、逐家调风险、最新弃牌和牌河漏读。");
            return baseline;
        }

        private static Advice CheckUnifiedModel(Advice source)
        {
            TableReading table = source.Table;
            Func<MatchPosition, TableReading> withPosition = match => new TableReading(table.Hand, table.Indicators, table.River,
                table.DrawIndex, table.MeldCount, table.MeldTiles, roundWind: 28, seatWind: 29, match: match);
            var leader = new Advice(withPosition(new MatchPosition(7, 0, 2, 1, new[] { 37000, 34700, 16000, 12300 })),
                policy: DiscardPolicy.Selective);
            var chaser = new Advice(withPosition(new MatchPosition(7, 0, 2, 1, new[] { 16900, 32000, 37000, 14100 })),
                policy: DiscardPolicy.Selective);
            var unread = new Advice(withPosition(null), policy: DiscardPolicy.Selective);
            foreach (DiscardPolicy policy in new[] { DiscardPolicy.Unified, DiscardPolicy.UnifiedLate })
            {
                Require(leader.PlacementFor(policy).Place == 1 && chaser.PlacementFor(policy).Place == 3
                    && leader.OpponentsFor(policy).Folding(1) > 0, "自动攻守同场使用点差与逐家转守线索");
                DiscardOption leading = leader.Options.Single(option => option.Face == 1);
                DiscardOption trailing = chaser.Options.Single(option => option.Face == 1);
                Require(leader.DiscardRiskFor(leading, policy).Probability < leading.Risk.Probability
                    && leader.DiscardScore(leading, DiscardPolicy.OpponentTempo) == chaser.DiscardScore(trailing, DiscardPolicy.OpponentTempo)
                    && Math.Abs(leader.DiscardScore(leading, policy) - chaser.DiscardScore(trailing, policy)) > .01,
                    "相同牌面和逐家风险下，点数变化仍能改变推荐评分");
                Require(!leader.PlacementFor(policy).RespectsOpponentRiskBudget(.060, .055)
                    && chaser.PlacementFor(policy).RespectsOpponentRiskBudget(.060, .055),
                    "终盘领先时收紧额外的放铳风险");
                Require(unread.ChooseDiscard(policy) == unread.ChooseDiscard(DiscardPolicy.OpponentTempo)
                    && unread.Options.All(option => unread.DiscardScore(option, policy)
                        == unread.DiscardScore(option, DiscardPolicy.OpponentTempo)),
                    "读不到点数时继续使用对手攻守");
            }
            Console.WriteLine("自动攻守通过　同场使用顺位、点差和对手转守线索，保护终盘领先，点数漏读时按对手攻守。");
            return leader;
        }

        private static void CheckDrawUpdates(TableReading waiting, TableReading drawn, TableReading differentDraw)
        {
            var tracker = new TurnTracker();
            waiting = new TableReading(waiting.Hand, waiting.Indicators, waiting.River, waiting.DrawIndex, waiting.MeldCount,
                waiting.MeldTiles, waiting.UsesYoloRiver, waiting.CallRestrictedKinds);
            var river = drawn.River.Concat(new[] { new RiverTile(Seat.Across, 29, false) }).ToArray();
            var changedRiver = new TableReading(drawn.Hand, drawn.Indicators, river, drawn.DrawIndex, drawn.MeldCount,
                drawn.MeldTiles, drawn.UsesYoloRiver, match: drawn.Match);

            Require(tracker.Accept(waiting) == null && tracker.Accept(waiting) == null, "等牌时保留小窗");
            Require(!tracker.NeedsConfirmation, "等牌稳定后按所选间隔读牌");
            Require(tracker.Accept(drawn) == null && tracker.Accept(differentDraw) == null && tracker.Accept(drawn) == null,
                "两帧手牌一致才确认摸牌");
            Require(tracker.NeedsConfirmation && tracker.Accept(null) == null && !tracker.NeedsConfirmation
                && tracker.Accept(drawn) == null && tracker.NeedsConfirmation, "漏帧暂停加速，恢复后重新确认摸牌");
            Advice first = tracker.Accept(changedRiver);
            Require(first != null && first.Table == changedRiver && !tracker.NeedsConfirmation, "确认摸牌时用最新牌河，恢复所选间隔");
            Require(tracker.Accept(drawn) == null && tracker.Accept(changedRiver) == null, "同一次摸牌的牌河变化不刷新");
            Require(tracker.Accept(null) == null && tracker.Accept(drawn) == null, "画面暂时读不到时保留小窗");
            Require(tracker.Accept(waiting) == null && tracker.Accept(drawn) == null && tracker.Accept(drawn) == null,
                "一次摸牌区漏读不会重复刷新");
            Require(tracker.Accept(waiting) == null && tracker.Accept(waiting) == null && tracker.Accept(drawn) == null,
                "下一巡等牌和确认期间保留上一条建议");
            Require(tracker.Accept(drawn) != null && tracker.Accept(drawn) == null, "下一巡摸到相同的牌也只刷新一次");

            var replay = new TurnTracker();
            var east = new TableReading(drawn.Hand, drawn.Indicators, drawn.River, drawn.DrawIndex, drawn.MeldCount,
                drawn.MeldTiles, drawn.UsesYoloRiver, match: new MatchPosition(3, 0, 0, 1, new[] { 25000, 25000, 25000, 25000 }));
            var south = new TableReading(drawn.Hand, drawn.Indicators, drawn.River, drawn.DrawIndex, drawn.MeldCount,
                drawn.MeldTiles, drawn.UsesYoloRiver, match: new MatchPosition(6, 0, 1, 3, new[] { 28900, 33600, 17900, 19600 }));
            Require(replay.Accept(east) == null && replay.Accept(east) != null, "回放的第一个摸牌画面只发布一次");
            Require(replay.Accept(south) == null && replay.Accept(east) == null && replay.Accept(east) == null,
                "只读到一帧不同的局号时保留建议");
            Require(replay.Accept(drawn) == null && replay.Accept(south) == null
                && replay.Accept(south) != null && replay.Accept(south) == null, "回放跳到另一局的摸牌画面时重新发布一次");

            var missedWait = new TurnTracker();
            var nextDraw = new TableReading(east.Hand, east.Indicators, east.River.Concat(new[] { new RiverTile(Seat.Self, 0, false) }).ToArray(),
                east.DrawIndex, east.MeldCount, east.MeldTiles, match: east.Match);
            Require(missedWait.Accept(east) == null && missedWait.Accept(east) != null, "确认跳帧前的摸牌");
            Require(missedWait.Accept(nextDraw) == null && missedWait.Accept(east) == null, "一帧牌河误读不发布");
            Require(missedWait.Accept(nextDraw) == null && missedWait.Accept(nextDraw) != null && missedWait.Accept(nextDraw) == null,
                "漏过等牌画面时，确认自家牌河推进后刷新同样的手牌");

            var repaired = new TurnTracker();
            var missingPoints = new TableReading(east.Hand, east.Indicators, east.River, east.DrawIndex, east.MeldCount, east.MeldTiles);
            Require(repaired.Accept(missingPoints) == null && repaired.Accept(missingPoints) != null && repaired.Accept(east) == null
                && repaired.Accept(east) != null && repaired.Accept(east) == null,
                "一巡中稳定读出点数后重发一次，让 Mortal 恢复");
            Require(repaired.Accept(missingPoints) == null && repaired.Accept(missingPoints) == null, "同一巡临时丢失点数不覆盖已给出的建议");
            Console.WriteLine("摸牌刷新通过　等牌、牌河变化和暂时漏读时保留建议，每次确认摸牌只更新一次。");
        }

        private static void CheckCallUpdates(TableReading called, TableReading drawn)
        {
            var tracker = new TurnTracker();
            var closed = new TableReading(called.Hand.Concat(new[] { 27, 27 }).ToArray(), called.Indicators,
                called.River, -1, 0, new int[0]);
            Require(tracker.Accept(closed) == null && tracker.Accept(closed) == null, "鸣牌前等牌保持建议");
            var otherPlayerCalled = new TableReading(closed.Hand, closed.Indicators, closed.River.Skip(1).ToArray(),
                -1, 0, closed.MeldTiles);
            Require(tracker.Accept(otherPlayerCalled) == null && tracker.Accept(otherPlayerCalled) == null,
                "他家鸣牌改变牌河时保留建议");
            Require(tracker.Accept(called) == null, "先确认新副露稳定");
            Advice reopened = tracker.Accept(called);
            Require(reopened != null && reopened.AfterCall && reopened.Recommendation != null, "新副露触发一次可出牌建议");
            Require(tracker.Accept(called) == null && tracker.Accept(drawn) == null && tracker.Accept(drawn) == null,
                "同一次鸣牌中手牌间距变化不会重复刷新");

            int[] chiRestrictions = new VisibleMeld(new MeldGroup(21, true, true), new[] { 21, 22, 23 }, 0).Restrictions();
            Require(chiRestrictions != null && chiRestrictions.SequenceEqual(new[] { 21, 24 }), "吃四索用五六索时，四索、七索当巡禁切");
            var chi = new TableReading(new[] { 0, 1, 2, 9, 10, 11, 21, 24, 27, 27, 33 }, new[] { 3 },
                new RiverTile[0], -1, 1, new[] { 21, 22, 23 }, callRestrictedKinds: chiRestrictions);
            var chiAdvice = new Advice(chi);
            Require(chiAdvice.Recommendation != null && !chiAdvice.CanDiscard(21) && !chiAdvice.CanDiscard(24)
                && chiAdvice.CanDiscard(33), "吃牌后建议从客户端允许的牌中选择");

            var kan = new TurnTracker();
            var waitingForReplacement = new TableReading(drawn.Hand.Take(10).ToArray(), drawn.Indicators.Concat(new[] { 8 }).ToArray(),
                drawn.River, -1, 1, Enumerable.Repeat(27, 4).ToArray());
            var beforeKan = new TableReading(waitingForReplacement.Hand.Concat(new[] { 27, 27, 27 }).ToArray(), drawn.Indicators,
                drawn.River, -1, 0, new int[0]);
            Require(kan.Accept(beforeKan) == null && kan.Accept(beforeKan) == null && kan.Accept(waitingForReplacement) == null,
                "杠牌先确认新副露");
            Advice kanAdvice = kan.Accept(waitingForReplacement);
            Require(kanAdvice != null && kanAdvice.Recommendation == null && kan.Accept(waitingForReplacement) == null,
                "确认杠牌后更新一次，等待补牌");
            var replacement = new TableReading(drawn.Hand, waitingForReplacement.Indicators, drawn.River, drawn.DrawIndex,
                drawn.MeldCount, waitingForReplacement.MeldTiles);
            Require(kan.Accept(replacement) == null && kan.Accept(replacement) != null && kan.Accept(replacement) == null,
                "补牌后再刷新弃牌建议");

            var addedKan = new TurnTracker();
            var beforeAdding = new TableReading(waitingForReplacement.Hand.Concat(new[] { 27 }).ToArray(), drawn.Indicators,
                drawn.River, drawn.DrawIndex, 1, drawn.MeldTiles);
            Require(addedKan.Accept(beforeAdding) == null && addedKan.Accept(beforeAdding) != null,
                "加杠前先显示摸牌建议");
            Require(addedKan.Accept(waitingForReplacement) == null && addedKan.Accept(waitingForReplacement) != null
                && addedKan.Accept(waitingForReplacement) == null, "确认加杠时即使副露组数相同也更新一次");
            Console.WriteLine("鸣牌刷新通过　确认副露后更新一次，核对吃牌禁切和杠后补牌的建议。");
        }

        private static void CheckYolo(string root, Bitmap nonBlue, bool verifyWindow)
        {
            string model = Path.Combine(root, "models", "blue-river", "blue-river.onnx");
            string boards = Path.Combine(root, "build", "yolo-blue-eval", "boards");
            string[] names = { "cvmaj_ingame01.png", "cvmaj_ingame02.png", "cvmaj_ingame03.png", "qiita_early_four_player.png" };
            int[] boxCounts = { 0, 15, 38, 6 };
            int[] namedCounts = { 0, 15, 36, 6 };
            string[] indicators = { "9s", "8p", "5s", "1p" };
            using (var detector = new YoloRiverDetector(model))
            {
                var reader = new BoardVision(detector);
                Require(!Read(nonBlue, reader).UsesYoloRiver, "非蓝桌自动使用模板定位");
                for (int i = 0; i < names.Length; i++)
                {
                    using (var bitmap = new Bitmap(Path.Combine(boards, names[i])))
                    {
                        var board = new BoardView(new Pixels(bitmap), BoardVision.FitBoard(new Rectangle(Point.Empty, bitmap.Size)));
                        RectangleF[] boxes;
                        Require(detector.TryDetect(board, out boxes), detector.Failure ?? "ONNX 推理失败");
                        Require(boxes.Length == boxCounts[i], names[i] + " 的 YOLO 弃牌框数");
                        TableReading table = Read(bitmap, reader);
                        Require(table.UsesYoloRiver && Codes(table.Indicators) == indicators[i], names[i] + " 的 YOLO 牌河和宝牌");
                        Require(table.Offer == null, names[i] + " 无操作按钮时不显示鸣牌建议");
                        Require(table.River.Length >= namedCounts[i], names[i] + " 的可靠牌面数");
                        Require(table.Hand.Length == (i == 3 ? 14 : 13), names[i] + " 的手牌张数");
                        if (i == 1) CheckMatch(table, 2, new[] { 22300, 22600, 25500, 29600 }, names[i]);
                        else if (i == 2) CheckMatch(table, 3, new[] { 22300, 22600, 28100, 27000 }, names[i]);
                        else CheckMatch(table, 0, new[] { 25000, 25000, 25000, 25000 }, names[i]);
                        if (i == 3) Require(table.DrawIndex == 13 && table.Hand[13] == 21 && new Advice(table).Recommendation != null,
                            "蓝桌摸到四索后生成建议");
                    }
                }
                using (var drawn = new Bitmap(Path.Combine(boards, names[3])))
                {
                    using (var unavailable = new YoloRiverDetector(Path.Combine(root, "build", "missing-test-model.onnx")))
                    {
                        TableReading fallback = Read(drawn, new BoardVision(unavailable));
                        Require(!fallback.UsesYoloRiver && fallback.River.Length == 6 && unavailable.Failure != null,
                            "蓝桌模型不可用时回退到模板定位");
                    }
                    if (verifyWindow)
                        using (var waiting = new Bitmap(Path.Combine(boards, names[1]))) CheckWindow(drawn, waiting, detector);
                }
            }
            Console.WriteLine("蓝桌 YOLO 通过　四张样图共 59 个弃牌框，验证摸牌建议和模型缺失时的回退。");
        }

        private static void CheckWindow(Bitmap drawnFrame, Bitmap waitingFrame, YoloRiverDetector detector = null, bool afterCall = false,
            DiscardPolicy policy = DiscardStrategy.Default)
        {
            bool useYolo = detector != null;
            Rectangle workArea = Screen.PrimaryScreen.WorkingArea;
            int width = Math.Min(1380, Math.Min(workArea.Width - 24, (workArea.Height - 24) * drawnFrame.Width / drawnFrame.Height));
            int height = (int)Math.Round((double)drawnFrame.Height * width / drawnFrame.Width);
            using (var replay = new Form
            {
                Text = "麻将助手截图回放验证",
                ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual,
                Location = new Point(workArea.Left + (workArea.Width - width) / 2, workArea.Top + (workArea.Height - height) / 2),
                ClientSize = new Size(width, height),
                FormBorderStyle = FormBorderStyle.None,
                TopMost = true,
                AutoScaleMode = AutoScaleMode.None
            })
            using (var player = new PictureBox { Image = waitingFrame, Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.StretchImage })
            using (var process = Process.GetCurrentProcess())
            {
                replay.Controls.Add(player);
                replay.Show();
                player.Refresh();
                Application.DoEvents();
                var target = new GameWindow(replay.Handle, (uint)process.Id, replay.Text);
                var tracker = new TurnTracker();
                var vision = new BoardVision(detector);
                Func<TableReading> read = () =>
                {
                    using (Bitmap captured = WindowCapture.Grab(target))
                        return Read(captured, vision);
                };
                Func<Advice> step = () => tracker.Accept(read(), policy);
                TableReading waiting = read();
                Require(waiting.DrawIndex < 0 && waiting.UsesYoloRiver == useYolo, "抓屏识别等待摸牌状态");
                Require(useYolo ? waiting.River.Length == 15 : waiting.River.Any(tile => tile.Seat == Seat.Left && tile.Sideways),
                    "抓屏读取牌河和立直状态");
                Require(tracker.Accept(waiting, policy) == null, "先确认稳定帧");
                Advice waitingUpdate = step();
                Require(waiting.Offer == null ? waitingUpdate == null : waitingUpdate != null && waitingUpdate.Call != null,
                    "有鸣牌选择时显示建议，普通等牌时保留小窗");
                Require(step() == null, "同一等牌或鸣牌选择画面不重复更新");
                player.Image = drawnFrame;
                player.Refresh();
                Application.DoEvents();
                Require(step() == null, "确认摸牌期间保留上一条建议");
                Advice drawn = step();
                Require(drawn != null && drawn.Policy == policy && drawn.Recommendation != null
                    && drawn.Table.UsesYoloRiver == useYolo && drawn.AfterCall == afterCall,
                    "抓屏识别待打牌状态并刷新建议");
                Require(useYolo ? drawn.Table.Hand[drawn.Table.DrawIndex] == 21 : drawn.Recommendation.Face == 33,
                    "新摸牌或推荐弃牌正确");
                Require(step() == null, "相同摸牌不重复刷新");
                Console.WriteLine((useYolo ? "蓝桌 YOLO " : "") + "Windows 窗口回放通过　确认" + (afterCall ? "碰牌" : "摸牌") + "后发布一次建议。");

                Rectangle bounds = WindowCapture.Bounds(target);
                var cover = new Rectangle(bounds.Left + bounds.Width * 65 / 100, bounds.Top + bounds.Height * 74 / 100,
                    bounds.Width / 12, bounds.Height / 10);
                var coveredPixel = new Point(cover.Left - bounds.Left + cover.Width / 2, cover.Top - bounds.Top + cover.Height / 2);
                int cleanPixel;
                using (Bitmap frame = WindowCapture.Grab(target)) cleanPixel = frame.GetPixel(coveredPixel.X, coveredPixel.Y).ToArgb() & 0xFFFFFF;
                replay.Activate();
                replay.BringToFront();
                Application.DoEvents();
                using (var badge = new TileBadgeWindow(true))
                {
                    var h = DiscardHints.Rank(drawn, null, PlayStyle.Auto).First();
                    Rectangle marker = drawn.Table.Layout.Badge(h.Slot, bounds);
                    badge.Place(marker, h.Label);
                    badge.Refresh();
                    Application.DoEvents();
                    Require(badge.Bounds == marker && badge.Displayed && !badge.ContainsFocus, "牌上提示定位准确且不获取焦点");
                    Require((GetWindowLong(badge.Handle, -20) & 0x08080020) == 0x08080020, "鼠标穿透与禁止激活");
                    Require(DiscardHints.SameDecision(drawn.Table, read()), "牌上提示不改变截图识别");
                    badge.HideBadge();
                    Require(!badge.Displayed, "牌上提示可收起");
                }
                Console.WriteLine("牌上窗口通过　位置、焦点、鼠标穿透样式、独立抓屏与隐藏。");
                SetWindowPos(replay.Handle, new IntPtr(-1), 0, 0, 0, 0, 3);
                Require(WindowCapture.CanCopyScreen(target, bounds), "牌桌窗口位于最上方时可安全抓取桌面");
                using (var overlay = new Form
                {
                    ShowInTaskbar = false,
                    StartPosition = FormStartPosition.Manual,
                    Bounds = cover,
                    BackColor = Color.Magenta,
                    FormBorderStyle = FormBorderStyle.None,
                    TopMost = true
                })
                {
                    overlay.Show();
                    overlay.Refresh();
                    Application.DoEvents();
                    Require(!WindowCapture.CanCopyScreen(target, bounds), "小窗未盖住采样点时也必须识别为遮挡");
                    using (Bitmap frame = WindowCapture.Grab(target))
                        Require((frame.GetPixel(coveredPixel.X, coveredPixel.Y).ToArgb() & 0xFFFFFF) == cleanPixel,
                            "遮挡位置仍抓到牌桌原始像素");
                    TableReading covered = read();
                    Require(covered.DrawIndex == drawn.Table.DrawIndex && covered.Hand.SequenceEqual(drawn.Table.Hand)
                        && tracker.Accept(covered, policy) == null, "遮挡时独立抓屏保留同一次摸牌的建议");
                    Console.WriteLine("窗口遮挡回放通过　覆盖处像素与原牌桌一致，同一巡保持建议。");
                }
                player.Image = waitingFrame;
                player.Refresh();
                Application.DoEvents();
                Require(step() == null, "打出牌后确认当前画面");
                Advice nextWaiting = step();
                Require(waiting.Offer == null ? nextWaiting == null : nextWaiting != null && nextWaiting.Call != null,
                    "新鸣牌选项触发刷新，等牌画面保持建议");
                player.Image = drawnFrame;
                player.Refresh();
                Application.DoEvents();
                Require(step() == null && step() != null && step() == null, "下一次摸牌时再发布一次建议");
            }
        }

        private static void Preview(string root, string sample, Advice opponentExample, params Advice[] results)
        {
            using (var form = new AssistantForm(sample) { ShowInTaskbar = false })
            {
                form.Show();
                var policy = ControlsInside(form).OfType<ComboBox>().Single(box => box.AccessibleName == "推荐策略");
                string expectedMode = DiscardStrategy.Default == DiscardStrategy.Automatic ? "自动攻守" : "综合推荐";
                Require((string)policy.SelectedItem == expectedMode, "小窗启动时使用通过验收的默认策略");
                var startup = new Advice(results[0].Table, policy: DiscardStrategy.Default);
                string expectedAdvice = "建议切 " + Tiles.Name(startup.Recommendation.Face);
                ControlsInside(form).OfType<Button>().Single(button => button.Text == "样图").PerformClick();
                var timeout = Stopwatch.StartNew();
                var labels = ControlsInside(form).OfType<Label>().ToArray();
                while (!labels.Any(label => label.Text == expectedAdvice) && timeout.ElapsedMilliseconds < 2500)
                {
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(10);
                }
                Require(labels.Any(label => label.Text == expectedAdvice), "小窗的样图按钮按默认策略从文件生成建议");
                Require(labels.Any(label => label.Text.Contains("东1局") && label.Text.Contains("第 ")),
                    "小窗显示读到的局数和顺位");
                var matchLength = ControlsInside(form).OfType<ComboBox>().Single(box => box.AccessibleName == "对局长度");
                Require((string)matchLength.SelectedItem == "自动识别" && matchLength.AccessibleDescription == "自动识别为半庄",
                    "小窗默认自动识别样图的半庄赛制");
                matchLength.SelectedItem = "东风";
                Require(matchLength.AccessibleDescription == "手动选择东风" && labels.Any(label => label.Text.Contains("东1局")),
                    "手动切换东风赛制可重算已读到的对局");
                matchLength.SelectedItem = "自动识别";
                Require(matchLength.AccessibleDescription == "自动识别为半庄", "手动后可恢复自动识别");
                policy.SelectedItem = "顺位攻守";
                Require(labels.Any(label => label.Text.Contains("顺位攻守")), "小窗从已识别画面重算顺位攻守建议");
                policy.SelectedItem = "综合推荐";
                form.ShowAdvice(opponentExample, "截图");
                var riskGrid = ControlsInside(form).OfType<DataGridView>().Single();
                Func<string> shownRisk = () => riskGrid.Rows.Cast<DataGridViewRow>()
                    .Single(row => row.Cells[1].Value.ToString() == Tiles.Name(1)).Cells[2].Value.ToString();
                string before = shownRisk();
                policy.SelectedItem = "对手攻守";
                Require(labels.Any(label => label.Text.Contains("对家疑似转守")) && shownRisk() != before,
                    "切换对手攻守后重算并显示对手倾向与放铳估算");
                string opponentRisk = shownRisk();
                policy.SelectedItem = "自动攻守";
                Require(labels.Any(label => label.Text.Contains("南4局") && label.Text.Contains("领先 2,300")
                    && label.Text.Contains("对家疑似转守")) && shownRisk() == opponentRisk,
                    "自动攻守同时显示点差和转守迹象，并使用逐家调整后的放铳估算");
                policy.SelectedItem = "综合推荐";
                Require(shownRisk() == before, "切回综合推荐后恢复当前画面的基准估算");
                Console.WriteLine("小窗通过　验证样图建议、自动攻守及策略切换。");
                policy.SelectedItem = expectedMode;
                form.ShowAdvice(startup, "样图");
                Application.DoEvents();
                var chosen = riskGrid.CurrentCell;
                var first = riskGrid.Rows[0].Cells[1];
                riskGrid.CurrentCell = first;
                var riskDetails = ControlsInside(form).OfType<TextBox>().Single(box => box.AccessibleName == "弃牌的攻守估算");
                Require(first != chosen && riskDetails.Text.StartsWith(first.Value + "  上家"), "点选新候选时读取当前牌的逐家风险");
                string[] names = { "preview-first.png", "preview-pon.png", "preview-riichi.png", "preview-one-away.png" };
                for (int i = 0; i < results.Length; i++)
                {
                    form.ShowAdvice(results[i], "截图");
                    form.Refresh();
                    Application.DoEvents();
                    if (results[i].Recommendation != null && results[i].Recommendation.Forecast.AverageWinningAfterProgress.HasValue)
                    {
                        var controls = ControlsInside(form).ToArray();
                        DataGridView grid = controls.OfType<DataGridView>().Single();
                        TextBox details = controls.OfType<TextBox>().Single(box => box.AccessibleName == "摸牌概率与有效进张");
                        Require(grid.CurrentRow.Cells[grid.Columns.Cast<DataGridViewColumn>().Single(column => column.HeaderText == "下一摸").Index]
                            .Value.ToString().EndsWith("%") && grid.Columns[2].HeaderText == "放铳估算" && grid.Columns[3].HeaderText == "打点"
                            && details.Text.Contains("两摸内自摸") && details.Text.Contains("进张后平均可和"), "小窗显示两种摸牌概率与进张后的待牌张数");
                    }
                    SaveWindowPreview(root, form, names[i]);
                }
                form.Size = form.MinimumSize;
                form.ShowAdvice(results[0], "截图");
                form.Refresh();
                Application.DoEvents();
                var narrowGrid = ControlsInside(form).OfType<DataGridView>().Single();
                var narrowDetails = ControlsInside(form).OfType<TextBox>().Single(box => box.AccessibleName == "摸牌概率与有效进张");
                SaveWindowPreview(root, form, "preview-narrow.png");
                Require(narrowGrid.DisplayedRowCount(false) >= 7 && narrowGrid.Columns.Cast<DataGridViewColumn>()
                    .Where(column => column.Visible).All(column => column.Displayed),
                    "最窄窗口保留候选表和所有列 · " + narrowGrid.Size + " · " + narrowGrid.DisplayedRowCount(false) + " 行 · "
                    + String.Join(" / ", narrowGrid.Columns.Cast<DataGridViewColumn>().Where(column => column.Visible)
                        .Select(column => column.HeaderText + " " + column.Width + " " + column.Displayed)));
                Require(narrowDetails.ClientSize.Height >= 40, "最窄窗口保留进张详情");

                var windowPicker = ControlsInside(form).OfType<ComboBox>().Single(box => box.AccessibleName == "雀魂窗口");
                windowPicker.SelectedIndex = 0;
                ControlsInside(form).OfType<Button>().Single(button => button.Text == "开始实时").PerformClick();
                Require(ControlsInside(form).OfType<Label>().Any(label => label.Visible && label.Text == "请先选择雀魂窗口。"),
                    "等待读牌卡片显示当前操作提示");
                SaveWindowPreview(root, form, "preview-waiting.png");
            }
            CheckScaledText(root, sample, results[0].Table);
        }

        private static void CheckScaledText(string root, string sample, TableReading drawn)
        {
            var crowded = new Advice(new TableReading(drawn.Hand, new[] { 2, 10, 18, 27, 31 }, drawn.River,
                drawn.DrawIndex, drawn.MeldCount, drawn.MeldTiles, usesYoloRiver: true,
                riichiSeats: new[] { false, true, true, true }, match: drawn.Match));
            var offered = new RiverTile(Seat.Left, 4, false);
            var call = new Advice(new TableReading(new[] { 2, 3, 5, 6, 10, 10, 11, 12, 13, 20, 21, 23, 24 },
                new[] { 2, 10, 18, 27, 31 }, new[] { offered }, -1, 0, new int[0],
                offer: new CallOffer(CallActions.Chi, offered), match: drawn.Match));
            Require(call.Call.Choices.Length == 3, "长文字用例同时有三种吃法");
            foreach (int scale in new[] { 125, 150 })
                using (var form = new AssistantForm(sample) { ShowInTaskbar = false })
                {
                    form.Show();
                    float factor = scale / 100f;
                    var controls = new[] { (Control)form }.Concat(ControlsInside(form)).ToArray();
                    Font[] fonts = controls.Select(control => control.Font).ToArray();
                    Size narrow = form.MinimumSize;
                    form.Scale(new SizeF(factor, factor));
                    for (int i = 0; i < controls.Length; i++)
                        controls[i].Font = new Font(fonts[i].FontFamily, fonts[i].SizeInPoints * factor, fonts[i].Style);
                    form.MinimumSize = new Size((int)Math.Round(narrow.Width * factor), (int)Math.Round(narrow.Height * factor));
                    form.Size = form.MinimumSize;
                    form.PerformLayout();
                    SaveWindowPreview(root, form, "preview-waiting-" + scale + ".png");
                    form.ShowAdvice(crowded, "实时", new MortalEvaluation(null, "自家副露待确认"));
                    SaveWindowPreview(root, form, "preview-discard-" + scale + ".png");
                    form.ShowAdvice(new Advice(DesktopForecast.Example(MatchLength.South)),"示例牌局");
                    var tabs = ControlsInside(form).OfType<AssistantButton>().ToArray();
                    tabs.Single(b => b.Text == "对手推测").PerformClick();
                    SaveWindowPreview(root,form,"preview-opponents-" + scale + ".png");
                    tabs.Single(b => b.Text == "候选比较").PerformClick();
                    form.ShowAdvice(call, "实时");
                    SaveWindowPreview(root, form, "preview-chi-" + scale + ".png");
                }
            Console.WriteLine("界面通过　窄窗口、125% 和 150% 布局模拟，等待说明、多家立直和鸣牌长文字。");
        }

        private static void SaveWindowPreview(string root, Form form, string filename)
        {
            form.Activate();
            form.Refresh();
            Application.DoEvents();
            using (var process = Process.GetCurrentProcess())
            using (var preview = WindowCapture.Grab(new GameWindow(form.Handle, (uint)process.Id, form.Text)))
                preview.Save(Path.Combine(root, "build", filename), ImageFormat.Png);
            CheckPreviewText(form);
        }

        private static void CheckPreviewText(Form form)
        {
            foreach (Label label in ControlsInside(form).OfType<Label>().Where(item => item.Visible && item.Text.Length > 0))
            {
                Size need = label.GetPreferredSize(new Size(label.ClientSize.Width, 0));
                Rectangle bounds = form.RectangleToClient(label.RectangleToScreen(label.ClientRectangle));
                Require(label.ClientSize.Height >= need.Height && form.ClientRectangle.Contains(bounds),
                    "完整显示「" + label.Text + "」 · " + bounds + " / " + need + " · 窗口 " + form.ClientSize);
            }
            foreach (AssistantButton button in ControlsInside(form).OfType<AssistantButton>().Where(item => item.Visible))
            {
                Size need = TextRenderer.MeasureText(button.Text, button.Font, Size.Empty, AssistantUi.FieldText);
                Require(button.ClientSize.Width >= need.Width && button.ClientSize.Height >= need.Height,
                    "完整显示按钮「" + button.Text + "」 · " + button.ClientSize + " / " + need);
            }
            foreach (CheckBox box in ControlsInside(form).OfType<CheckBox>().Where(item => item.Visible))
                Require(box.Width >= box.GetPreferredSize(Size.Empty).Width, "完整显示复选框「" + box.Text + "」");
            foreach (TextBox box in ControlsInside(form).OfType<TextBox>().Where(item => item.Visible && item.TextLength > 0))
            {
                if (box.ScrollBars == ScrollBars.Vertical)
                {
                    box.SelectionStart = box.TextLength;
                    box.ScrollToCaret();
                }
                Point last = box.GetPositionFromCharIndex(box.TextLength - 1);
                Require(last.Y >= 0 && last.Y + box.Font.Height <= box.ClientSize.Height,
                    "详情最后一行可见 · " + box.AccessibleName + " · " + box.ClientSize + " / " + last);
                if (box.ScrollBars == ScrollBars.Vertical)
                {
                    box.SelectionStart = 0;
                    box.ScrollToCaret();
                }
            }
        }

        private static System.Collections.Generic.IEnumerable<Control> ControlsInside(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                yield return child;
                foreach (Control descendant in ControlsInside(child)) yield return descendant;
            }
        }

        private static string Codes(int[] faces) { return String.Join(" ", faces.Select(Tiles.Code)); }

        private static void Require(bool expected, string label)
        {
            if (!expected) throw new InvalidOperationException(label);
        }
    }
}
