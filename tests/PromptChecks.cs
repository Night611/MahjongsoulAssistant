using System;
using System.Drawing;
using System.IO;
using System.Linq;

namespace MahjongAssistant
{
    internal static partial class Verify
    {
        // In-memory fixtures contain only colored wings, strokes and a turn lamp.
        // C and P are the measured chi/pon palettes. X has no encoded action:
        // the recognizer must disambiguate it using the supplied hand and target.
        private static CallOffer ReadRow(string row, RiverTile[] river, Seat seat, Size size, int dx, int dy,
            string localCrop = null, bool skip = true)
        {
            var bounds = BoardVision.FitBoard(new Rectangle(Point.Empty, size));
            using (var frame = new Bitmap(size.Width, size.Height))
            {
                using (Graphics g = Graphics.FromImage(frame))
                {
                    g.Clear(Color.FromArgb(36, 59, 97));
                    g.TranslateTransform(bounds.X, bounds.Y);
                    g.ScaleTransform(bounds.Width / 1468f, bounds.Height / 826f);
                    Rectangle[] lamps = { new Rectangle(696, 381, 78, 13), new Rectangle(637, 294, 16, 57),
                        new Rectangle(694, 256, 82, 13), new Rectangle(815, 294, 17, 57) };
                    g.FillRectangle(Brushes.Gold, lamps[(int)seat]);
                    g.TranslateTransform(dx, dy);
                    if (localCrop != null)
                    {
                        using (var crop = new Bitmap(localCrop))
                            g.DrawImage(crop, new Rectangle(415, 580, crop.Width, crop.Height));
                    }
                    else
                    {
                        for (int i = skip ? -1 : 0; i < row.Length; i++)
                        {
                            if (i >= 0 && row[i] == '-') continue;
                            int x = 769 - 222 * i;
                            Color color = i < 0 ? Color.FromArgb(68, 65, 65)
                                : row[i] == 'P' ? Color.FromArgb(6, 77, 108)
                                : row[i] == 'C' ? Color.FromArgb(29, 83, 55) : Color.FromArgb(133, 57, 29);
                            using (var brush = new SolidBrush(color))
                                g.FillRectangle(brush, x - 63, 619, 145, 43);
                            g.FillRectangle(Brushes.Black, x - 42, 598, 84, 43);
                            for (int stroke = -36; stroke < 40; stroke += 15)
                                g.FillRectangle(Brushes.AntiqueWhite, x + stroke, 601, 8, 37);
                        }
                    }
                }
                return CallVision.Read(new BoardView(new Pixels(frame), bounds), river, seat == Seat.Self);
            }
        }

        private static void CheckButtonRows(string root)
        {
            var tile = new RiverTile(Seat.Left, 4, false, new Rectangle(0, 0, 43, 60));
            var river = new[] { tile };
            int simulated = 0, local = 0;
            foreach (Size size in new[] { new Size(1280, 720), new Size(1920, 1080), new Size(2772, 1280), new Size(1600, 739) })
            {
                foreach (Point shift in new[] { Point.Empty, new Point(-18, -14), new Point(24, 16) })
                {
                    foreach (string row in new[] { "C", "P", "X", "CP", "PC", "PX", "XP", "XX", "CPX", "CXP",
                        "PCX", "PXC", "XCP", "XPC", "CPXX", "XXPC", "XCXP", "C-P", "C-X", "-PX", "" })
                    {
                        var offer = ReadRow(row, river, Seat.Left, size, shift.X, shift.Y);
                        CallActions expected = (row.Contains("C") ? CallActions.Chi : 0)
                            | (row.Contains("P") ? CallActions.Pon : 0) | (row.Contains("X") ? CallActions.Other : 0)
                            | (row.Contains("-") ? CallActions.Incomplete : 0);
                        Require(row == "" ? offer == null : offer != null && offer.Target == tile && offer.Actions == expected
                            && offer.OtherButtons == row.Count(c => c == 'X'), "按钮组合 " + row + " " + size + " " + shift
                            + "，识别 " + (offer == null ? "空" : offer.Actions.ToString()));
                        simulated++;
                    }
                    foreach (string sample in new[] { "chi", "pon", "no-prompt" })
                    {
                        string crop = Path.Combine(root, "build", "call-eval", sample + "-buttons.png");
                        if (!File.Exists(crop)) continue;
                        var offer = ReadRow("", river, Seat.Left, size, shift.X, shift.Y, crop);
                        Require(sample == "no-prompt" ? offer == null : offer != null
                            && offer.Actions == (sample == "chi" ? CallActions.Chi : CallActions.Pon),
                            "本地按钮 " + sample + " " + size + " " + shift + " " + (offer == null ? "空" : offer.Actions.ToString()));
                        local++;
                    }
                }
                Require(ReadRow("P", river, Seat.Left, size, 0, 0, skip: false) == null, "缺跳过按钮不推断鸣牌");
                simulated++;
                if (size.Width > size.Height * 2)
                {
                    var shifted = ReadRow("PX", river, Seat.Left, size, 160, 0);
                    Require(shifted != null && shifted.Actions == (CallActions.Pon | CallActions.Other),
                        "宽屏操作区横向偏移");
                    simulated++;
                }
            }
            Console.WriteLine("按钮识别通过　{0} 个模拟画面，{1} 个本地按钮裁片变体。", simulated, local);
        }

        private static Advice Prompt(int[] hand, string row, Seat seat = Seat.Self, int face = 31,
            int[] meld = null, RiverTile earlier = null, bool declared = false, int remaining = 45, int score = 25000)
        {
            bool self = seat == Seat.Self;
            var tile = new RiverTile(seat, face, false, new Rectangle(42, 0, 42, 60));
            var river = (earlier == null ? new RiverTile[0] : new[] { earlier })
                .Concat(self ? new RiverTile[0] : new[] { tile }).ToArray();
            CallOffer offer = ReadRow(row, river, seat, new Size(1600, 739), 0, 0);
            bool invalidChi = row.Contains("C") && seat != Seat.Left;
            Require(offer != null && (self || invalidChi ? offer.Target == null : offer.Target == tile),
                "读取动作目标 " + seat + " " + row);
            var match = new MatchPosition(0, 0, 0, 0, new[] { score, 25000, 25000, 50000 - score });
            var table = new TableReading(hand, new[] { 26 }, river, self ? hand.Length - 1 : -1,
                meld == null ? 0 : 1, meld ?? new int[0], offer: offer, roundWind: 27, seatWind: 27,
                riichiSeats: new[] { declared, false, false, false }, match: match, remaining: remaining);
            var tracker = new TurnTracker();
            Require(tracker.Accept(table) == null, "动画首帧不抢答");
            var advice = tracker.Accept(table);
            Require(advice != null && advice.Call != null && tracker.Accept(table) == null, "稳定动作只发布一次");
            return advice;
        }

        private static void CheckPrompts(string root, bool runModel)
        {
            CheckButtonRows(root);
            int[] hand = { 1, 2, 3, 4, 34, 5, 6, 10, 11, 12, 20, 21, 30 };
            Advice chi = Prompt(hand, "CP", Seat.Left, 4);
            Require(chi.Call.Choices.Count(c => c.Action == CallActions.Chi) == 3
                && chi.Call.Choices.Any(c => c.Action == CallActions.Pon && c.Used.Contains(34)),
                "三种吃法和含赤五的碰牌同时出现");
            int[] pair = { 31, 31, 0, 1, 2, 3, 4, 5, 9, 10, 11, 25, 25 };
            Advice pon = Prompt(new[] { 31, 31, 0, 1, 2, 3, 4, 5, 9, 10, 11, 25, 27 }, "P", Seat.Across);
            Require(pon.Call.Choices.Single().Name == "碰白", "对家可碰白");
            int[] set = { 31, 31, 31, 0, 3, 6, 9, 12, 15, 18, 20, 22, 29 };
            Advice open = Prompt(set, "PX", Seat.Right);
            Advice concealed = Prompt(set.Concat(new[] { 31 }).ToArray(), "X");
            Advice added = Prompt(set.Skip(3).Concat(new[] { 31 }).ToArray(), "X", meld: new[] { 31, 31, 31 });
            Require(open.Call.Choices.Any(c => c.Name == "明杠白") && open.Call.Choices.Any(c => c.Name == "碰白")
                && concealed.Call.Choices.Single().Name == "暗杠白" && added.Call.Choices.Single().Name == "加杠白",
                "碰与明杠同屏、暗杠、加杠");
            int[] ready = pair.Concat(new[] { 28 }).ToArray();
            Advice reach = Prompt(ready, "X");
            Require(reach.Call.Actions == CallActions.Riichi && DiscardHints.Rank(reach, null, PlayStyle.Auto).Length > 0,
                "可立直保留出牌候选");
            int[] quad = { 0, 0, 0, 3, 4, 5, 12, 13, 14, 24, 25, 27, 27, 0 };
            Advice both = Prompt(quad, "XX");
            Advice afterReach = Prompt(quad, "X", declared: true);
            Require(both.Call.Actions == (CallActions.Riichi | CallActions.Kan)
                && afterReach.Call.Actions == CallActions.Kan && afterReach.Call.Choices.Single().Name == "暗杠一万",
                "立直与暗杠同屏，已立直时只允许不改听口的暗杠");
            Advice ron = Prompt(pair, "PX", Seat.Across);
            Advice lastCopy = Prompt(pair, "X", Seat.Right, earlier: new RiverTile(Seat.Left, 31, false), declared: true);
            Advice tsumo = Prompt(pair.Concat(new[] { 31 }).ToArray(), "X");
            foreach (Advice win in new[] { ron, lastCopy, tsumo })
            {
                string reason;
                Require(win.Call.Win && win.Call.Prompt == (win.Table.CanDiscard ? "可自摸" : "可荣和")
                    && win.Call.Recommendation == null && MortalInput.From(win, out reason) == null && reason == null
                    && DiscardHints.Rank(win, null, PlayStyle.Attack).Length == 0, "和牌优先，不能提示跳过或切牌");
            }
            var furiten = Prompt(pair, "PX", Seat.Across, earlier: new RiverTile(Seat.Self, 25, false));
            foreach (Advice uncertain in new[] { furiten, Prompt(pair, "P", Seat.Across),
                Prompt(quad, "X"), Prompt(ready, "X", score: 900),
                Prompt(ready, "X", remaining: 3), Prompt(hand, "C", Seat.Right, 4) })
            {
                string reason;
                Require(uncertain.Call.Pending && !uncertain.Call.Win && uncertain.Call.Recommendation == null
                    && MortalInput.From(uncertain, out reason) == null, "振听、按钮歧义、点数不足、末巡、非上家吃牌不误报");
            }
            var chiRon = Prompt(new[] { 31, 31, 31, 0, 1, 2, 3, 4, 5, 10, 11, 25, 25 }, "CX", Seat.Left, 9);
            Require(chiRon.Call.Win && chiRon.Call.Choices.Any(c => c.Action == CallActions.Chi)
                && chiRon.Call.Recommendation == null, "吃与荣和同屏");
            int[] noYaku = { 3, 4, 5, 15, 16, 17, 22, 23, 11, 11 };
            int[] openGroup = { 0, 1, 2 };
            Require(Prompt(noYaku, "X", Seat.Right, 24, openGroup).Call.Pending
                && Prompt(noYaku, "X", Seat.Right, 24, openGroup, remaining: 0).Call.Win
                && Prompt(noYaku.Concat(new[] { 24 }).ToArray(), "X", meld: openGroup, remaining: 0).Call.Win,
                "副露无役不报和，河底与海底可和");
            var multiple = Prompt(new[] { 31, 31, 31, 31, 32, 32, 32, 32, 1, 3, 9, 14, 17, 21 }, "X");
            Require(multiple.Call.Choices.Count(c => c.Action == CallActions.Kan) == 2, "同一个杠按钮可选两个暗杠");
            var combined = CheckCombinedPrompts(both);
            CheckFadingMarker(pon.Table);
            Console.WriteLine("操作判断通过　吃、碰、明杠、暗杠、加杠、立直、荣和、自摸与按钮组合、振听和目标恢复。");
            if (!runModel) return;
            using (var model = new MortalAdvisor(root))
            foreach (var current in new[] { chi, pon, open, concealed, added, reach, both, afterReach, combined })
            {
                string reason;
                var input = MortalInput.From(current, out reason);
                Require(input != null, current.Call.Prompt + "模型输入 " + reason);
                if ((current.Call.Actions & CallActions.Pon) != 0)
                    Require(input.Allows(MortalInput.Pon), current.Call.Prompt + "模型允许碰");
                if ((current.Call.Actions & CallActions.Chi) != 0)
                    Require(Enumerable.Range(MortalInput.ChiLow, 3).Any(input.Allows), "模型允许吃");
                if ((current.Call.Actions & CallActions.Riichi) != 0)
                    Require(input.Allows(MortalInput.Reach), "模型允许立直");
                if ((current.Call.Actions & CallActions.Kan) != 0)
                    Require(input.Allows(MortalInput.Kan), current.Call.Prompt + "模型允许杠");
                var result = model.EvaluateAsync(current, 35000).GetAwaiter().GetResult();
                var pick = result.Suggestion;
                Require(pick != null && (pick.Call != null ? pick.Call == current.Call.Pass || current.Call.Choices.Contains(pick.Call)
                    : current.Table.CanDiscard && current.CanDiscard(pick.Discard.Face) && (!pick.Riichi || pick.Discard.Shanten == 0)),
                    current.Call.Prompt + "模型合法动作 " + result.Reason);
                Console.WriteLine("Mortal 响应　{0} → {1}", current.Call.Prompt, pick.Call != null ? pick.Call.Name
                    : (pick.Riichi ? "立直切" : "切") + Tiles.Name(pick.Discard.Face));
            }
        }

        private static Advice CheckCombinedPrompts(Advice both)
        {
            int[] many = { 2, 3, 4, 4, 34, 5, 6, 31, 31, 31, 9, 12, 20 };
            var all = Prompt(many, "CPX", Seat.Left, 4);
            var choices = all.Call.Choices;
            Require(!all.Call.Pending && choices.Length == 6 && choices.Select(c => c.Description).Distinct().Count() == 6
                && choices.Count(c => c.Action == CallActions.Chi) == 3 && choices.Count(c => c.Action == CallActions.Pon) == 2
                && choices.Count(c => c.Action == CallActions.Kan) == 1, "吃碰杠同屏的六种用牌方式");
            foreach (var choice in choices)
            {
                var rows = all.Call.OrderedChoices(choice).ToArray();
                Require(rows.First() == choice && rows.Length == 7 && rows.Distinct().Count() == 7, "优先列出建议并保留所有选项");
            }
            var reversed = Prompt(many, "XPC", Seat.Left, 4);
            Require(CallOffer.Same(all.Table.Offer, reversed.Table.Offer)
                && reversed.Call.Choices.Select(c => c.Description).SequenceEqual(choices.Select(c => c.Description)),
                "交换多个按钮位置不改变候选");
            var redChi = Prompt(new[] { 3,4,34,6,7,9,10,11,19,20,27,27,31 }, "C", Seat.Left, 5);
            Require(redChi.Call.Choices.Count(c => c.Used.Contains(34)) == 2
                && redChi.Call.Choices.Select(c => c.Description).Distinct().Count() == 5, "赤五与普通五的不同吃法不合并");
            string reason;
            int[] winning = { 2,3,4,4,34,31,31,31,9,10,11,25,25 };
            var four = Prompt(winning, "XPCX", Seat.Left, 4);
            Require(four.Call.Actions == (CallActions.Chi | CallActions.Pon | CallActions.Kan | CallActions.Ron)
                && four.Call.Win && four.Call.Recommendation == null && MortalInput.From(four, out reason) == null,
                "吃碰杠荣和四个按钮优先荣和");
            var obscured = Prompt(many, "C-P", Seat.Left, 4);
            var partial = Prompt(winning, "PCX", Seat.Left, 4);
            Require(obscured.Call.Pending && partial.Call.Pending && obscured.Call.Recommendation == null
                && partial.Call.Recommendation == null, "中间按钮遮挡或杠和荣和无法区分时不建议跳过");
            var turns = new TurnTracker();
            turns.Accept(obscured.Table);
            Require(turns.Accept(obscured.Table).Call.Pending && turns.Accept(all.Table) == null
                && turns.Accept(all.Table).Call.Choices.Length == 6 && turns.Accept(reversed.Table) == null,
                "同巡多按钮补全后重新分析一次");

            var input = MortalInput.From(both, out reason);
            var ready = both.Options.First(o => o.Shanten == 0);
            var wrong = both.Options.First(o => o.Shanten > 0);
            var reach = input.Resolve(both, MortalInput.Reach, ready.Face, "cpu", new float[MortalInput.Reach]);
            var kan = input.Resolve(both, MortalInput.Kan, 0, "cpu");
            var skip = input.Resolve(both, wrong.Face, -1, "cpu");
            Require(reach != null && reach.Riichi && kan.Call.Name == "暗杠一万" && skip.Discard == wrong && !skip.Riichi
                && input.Resolve(both, MortalInput.Reach, wrong.Face, "cpu") == null
                && input.Resolve(both, MortalInput.Kan, 1, "cpu") == null
                && both.Call.RiichiCuts(both).Contains(Tiles.Name(ready.Face)), "同屏可选立直、杠或普通弃牌，拒绝非法组合");
            foreach (PlayStyle style in Enum.GetValues(typeof(PlayStyle)))
            {
                var legal = DiscardHints.Rank(both, new MortalEvaluation(reach), style);
                Require(legal.Length > 0 && legal.All(h => h.Riichi && h.Option.Shanten == 0)
                    && DiscardHints.Rank(both, new MortalEvaluation(kan), style).Length == 0
                    && DiscardHints.Rank(both, new MortalEvaluation(skip), style).Single().Option == wrong,
                    "三种攻防偏好保留立直、杠、普通弃牌的决定");
            }
            Console.WriteLine("组合操作通过　六种吃碰杠用牌、赤五、四按钮和牌、立直与暗杠三种决定、残缺恢复。");
            return all;
        }

        private static void CheckFadingMarker(TableReading first)
        {
            var tracker = new TurnTracker();
            var tile = first.Offer.Target;
            var lost = new CallOffer(first.Offer.Actions, null);
            var faded = new TableReading(first.Hand, first.Indicators,
                new[] { new RiverTile(tile.Seat, tile.Face, false, tile.BoundsInRiver) }, -1, 0, new int[0],
                offer: lost, match: first.Match, remaining: first.Remaining);
            tracker.Accept(first);
            var kept = tracker.Accept(faded);
            Require(kept != null && kept.Table.Offer.Target == faded.River[0] && tracker.Accept(faded) == null,
                "标记消失时，在相同牌河中重新绑定弃牌");
            var moved = new TableReading(first.Hand, first.Indicators,
                new[] { new RiverTile(tile.Seat, 1, false, tile.BoundsInRiver) }, -1, 0, new int[0],
                offer: lost, match: first.Match, remaining: first.Remaining);
            Require(tracker.Accept(moved) == null && tracker.Accept(moved).Call.Pending, "牌河变化清除旧目标");
            var closed = moved.WithContext(moved.Match, null);
            Require(tracker.Accept(closed) == null && tracker.Accept(closed).Call == null && !tracker.CanAct,
                "提示关闭后退出鸣牌状态");
        }
    }
}
