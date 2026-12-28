using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MahjongAssistant
{
    internal sealed class AssistantForm : Form
    {
        private const int FirstOpponentColumn = 7;
        private static readonly DiscardPolicy[] PolicyChoices = {
            DiscardPolicy.Selective, DiscardPolicy.RankAttack, DiscardPolicy.OpponentTempo, DiscardStrategy.Automatic
        };
        private readonly AssistantPicker windows = new AssistantPicker();
        private readonly AssistantPicker matchLengthPicker = new AssistantPicker();
        private readonly AssistantPicker policyPicker = new AssistantPicker();
        private readonly Label statusDot = LabelFor(7, AssistantUi.Muted);
        private readonly Label status = LabelFor(8.5f, AssistantUi.Muted);
        private readonly Label headline = LabelFor(21, AssistantUi.Accent, FontStyle.Bold);
        private readonly Label metrics = LabelFor(9, AssistantUi.Text);
        private readonly Label nextDrawCaption = LabelFor(8.5f, AssistantUi.Muted);
        private readonly Label nextDrawValue = LabelFor(15, AssistantUi.Text, FontStyle.Bold);
        private readonly Label riskValue = LabelFor(15, AssistantUi.Text, FontStyle.Bold);
        private readonly Label pointsValue = LabelFor(15, AssistantUi.Text, FontStyle.Bold);
        private readonly Label doras = LabelFor(8.5f, AssistantUi.Muted);
        private readonly Label matchStatus = LabelFor(8.5f, AssistantUi.Muted);
        private readonly AssistantButton[] tabs = new AssistantButton[2];
        private readonly OpponentPanel opponentPanel = new OpponentPanel { Visible = false };
        private readonly AssistantPicker blend = new AssistantPicker { AccessibleName = "对手推测融合强度",
            Dock = DockStyle.None, Anchor = AnchorStyles.Left, Width = 98, Margin = Padding.Empty };
        private static readonly object[] AutoBlends = { "轻度融合", "动态攻防", "轻防 530", "分场攻防" };
        private int lastAutoBlend = 4;
        private bool switchingStyle;
        private DesktopForecast blended;
        private string waitingForecastKey;
        private bool showOpponents;
        private readonly RecommendationTile recommendationTile = new RecommendationTile { Visible = false };
        private readonly TableLayoutPanel layout;
        private readonly TableLayoutPanel readout;
        private readonly TableLayoutPanel card;
        private readonly TableLayoutPanel decision;
        private readonly TableLayoutPanel decisionStats;
        private readonly TableLayoutPanel comparison;
        private readonly AssistantCard selection;
        private readonly TextBox drawList = DetailBox();
        private readonly TextBox riskDetails = DetailBox();
        private readonly DataGridView grid = new DataGridView();
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 200 };
        private readonly AssistantButton play;
        private readonly string samplePath;
        private readonly YoloRiverDetector riverDetector;
        private readonly MortalAdvisor mortal;
        private BoardVision vision;
        private TurnTracker turns;
        private MatchLengthTracker matchLengths;
        private MatchLength detectedLength;
        private IntPtr matchWindow;
        private bool sawModeFrame;
        private bool resettingMatchLength;
        private Advice advice;
        private MortalSuggestion mortalSuggestion;
        private DiscardOption displayDiscard;
        private int recommendedRow = -1;
        private TableReading latestLiveTable;
        private TableReading badgeFrame;
        private MortalEvaluation shownEvaluation;
        private PlayStyle playStyle;
        private bool showBadges;
        private TileHint[] hints = DiscardHints.Empty;
        private readonly TileBadgeWindow[] badges = { new TileBadgeWindow(true), new TileBadgeWindow(false) };
        private readonly TileBadgeWindow actionBanner = new TileBadgeWindow(true, banner: true);
        private readonly AssistantButton[] displayButtons = new AssistantButton[2];
        private readonly AssistantButton[] styleButtons = new AssistantButton[3];
        private Advice latestAdvice;
        private string adviceSource;
        private string readoutText;
        private Color readoutColor;
        private int unreadableFrames;
        private RectangleF? calibration;
        private bool busy;
        private bool calibrating;
        private bool textLayoutPending;
        private int generation;
        private int presentation;

        internal AssistantForm(string samplePath, YoloRiverDetector riverDetector = null, MortalAdvisor mortal = null)
        {
            this.samplePath = samplePath;
            this.riverDetector = riverDetector;
            this.mortal = mortal;
            Text = "日麻助手";
            Font = new Font("Microsoft YaHei UI", 9);
            BackColor = AssistantUi.Background;
            ForeColor = AssistantUi.Text;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            ClientSize = new Size(560, 792);
            MinimumSize = new Size(514, 706);
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;

            layout = MakeLayout(1, 7, new Padding(13, 11, 13, 12));
            AddRows(layout, 36, 73, 0, 0, 0, -1, 0);
            Controls.Add(layout);

            var source = MakeLayout(3, 1);
            source.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            source.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 64));
            source.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108));
            windows.Margin = new Padding(0, 1, 7, 4);
            windows.TabIndex = 0;
            windows.AccessibleName = "雀魂窗口";
            windows.SelectedColor = index => index == 0 ? AssistantUi.Muted : AssistantUi.Text;
            windows.SelectedIndexChanged += (_, __) =>
            {
                calibration = null;
                if (timer.Enabled)
                {
                    StopLive();
                    ClearAdvice("窗口已切换，点击「开始实时」连接。");
                }
                var selected = windows.SelectedItem as GameWindow;
                if (selected != null && selected.Handle != matchWindow)
                {
                    if (matchWindow != IntPtr.Zero) SelectAutomaticLength();
                    matchWindow = selected.Handle;
                    ShowDetectedLength(MatchLength.Unknown, false);
                }
            };
            source.Controls.Add(windows, 0, 0);
            source.Controls.Add(Action("刷新", (_, __) => RefreshWindows()), 1, 0);
            play = Action("开始实时", (_, __) =>
            {
                if (timer.Enabled) { StopLive(); ClearAdvice("实时识别已暂停。"); }
                else StartLive();
            });
            play.Primary = true;
            play.Margin = new Padding(0, 1, 0, 6);
            play.TabIndex = 2;
            source.Controls.Add(play, 2, 0);
            layout.Controls.Add(source, 0, 0);

            var toolbar = MakeLayout(7, 1);
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 97));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 121));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int width in new[] { 70, 46, 70, 66 })
                toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width));
            matchLengthPicker.Margin = new Padding(0, 2, 6, 4);
            matchLengthPicker.TabIndex = 0;
            matchLengthPicker.AccessibleName = "对局长度";
            matchLengthPicker.AccessibleDescription = "从牌桌标签识别东风或半庄";
            matchLengthPicker.Items.AddRange(new object[] { "自动识别", "东风", "半庄" });
            matchLengthPicker.SelectedIndex = 0;
            matchLengthPicker.SelectedCaption = index => index != 0 ? "手动 " + matchLengthPicker.Items[index]
                : detectedLength != MatchLength.Unknown ? "自动 " + LengthName(detectedLength)
                : sawModeFrame ? "赛制待选" : "自动赛制";
            matchLengthPicker.SelectedColor = index => index == 0 && sawModeFrame && detectedLength == MatchLength.Unknown
                ? AssistantUi.Warning : AssistantUi.Text;
            matchLengthPicker.SelectedIndexChanged += async (_, __) =>
            {
                DescribeMatchLength();
                if (!resettingMatchLength) await RecalculateAdviceAsync();
            };
            toolbar.Controls.Add(matchLengthPicker, 0, 0);
            policyPicker.Margin = new Padding(0, 2, 0, 4);
            policyPicker.TabIndex = 1;
            policyPicker.AccessibleName = "推荐策略";
            policyPicker.Items.AddRange(new object[] { "综合推荐", "顺位攻守", "对手攻守", "自动攻守" });
            if (mortal != null) policyPicker.Items.Add("Mortal-S42");
            policyPicker.SelectedIndex = mortal == null ? Array.IndexOf(PolicyChoices, DiscardStrategy.Default) : PolicyChoices.Length;
            policyPicker.SelectedIndexChanged += async (_, __) => await RecalculateAdviceAsync();
            toolbar.Controls.Add(policyPicker, 1, 0);
            toolbar.Controls.Add(Action("校准牌桌", async (_, __) => await CalibrateAsync()), 3, 0);
            toolbar.Controls.Add(Action(samplePath == null ? "示例" : "样图", async (_, __) => await ReadImageAsync(samplePath)), 4, 0);
            toolbar.Controls.Add(Action("打开图片", async (_, __) => await OpenImageAsync()), 5, 0);
            var pin = new CheckBox { Text = "置顶", AutoSize = true, Checked = true, ForeColor = AssistantUi.Muted,
                Anchor = AnchorStyles.Left, Margin = new Padding(3, 0, 0, 5) };
            pin.CheckedChanged += (_, __) => TopMost = pin.Checked;
            toolbar.Controls.Add(pin, 6, 0);
            var controls = MakeLayout(1, 2);
            AddRows(controls, 37, -1);
            controls.Controls.Add(toolbar, 0, 0);
            controls.Controls.Add(HintControls(), 0, 1);
            layout.Controls.Add(controls, 0, 1);

            readout = MakeLayout(2, 1, new Padding(2, 0, 2, 4));
            readout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 15));
            readout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            statusDot.Text = "●";
            statusDot.AccessibleRole = AccessibleRole.None;
            readout.Controls.Add(statusDot, 0, 0);
            readout.Controls.Add(status, 1, 0);
            layout.Controls.Add(readout, 0, 2);

            card = MakeLayout(1, 4, new Padding(15, 9, 15, 9));
            card.BackColor = Color.Transparent;
            AddRows(card, 0, 0, 0, 0);
            decision = MakeLayout(2, 2);
            decision.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            decision.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            AddRows(decision, 0, -1);
            decision.Controls.Add(headline, 0, 0);
            decision.Controls.Add(metrics, 0, 1);
            recommendationTile.Size = new Size(52, 56);
            recommendationTile.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            recommendationTile.Margin = new Padding(8, 0, 0, 0);
            decision.Controls.Add(recommendationTile, 1, 0);
            decision.SetRowSpan(recommendationTile, 2);
            card.Controls.Add(decision, 0, 0);

            decisionStats = MakeLayout(3, 1, new Padding(3, 1, 3, 1));
            decisionStats.BackColor = AssistantUi.Field;
            decisionStats.Margin = new Padding(0, 0, 0, 2);
            decisionStats.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            for (int i = 0; i < 3; i++) decisionStats.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 3f));
            decisionStats.Controls.Add(DecisionMetric(nextDrawCaption, nextDrawValue), 0, 0);
            decisionStats.Controls.Add(DecisionMetric(Caption("放铳估算"), riskValue), 1, 0);
            decisionStats.Controls.Add(DecisionMetric(Caption("估算打点"), pointsValue), 2, 0);
            card.Controls.Add(decisionStats, 0, 1);
            card.Controls.Add(doras, 0, 2);
            drawList.AccessibleName = "摸牌概率与有效进张";
            drawList.BackColor = AssistantUi.Decision;
            AssistantUi.SetScrollTheme(drawList);
            card.Controls.Add(drawList, 0, 3);
            var decisionPanel = new AssistantCard(AssistantUi.Decision) { Dock = DockStyle.Fill, Margin = Padding.Empty };
            decisionPanel.Controls.Add(card);
            layout.Controls.Add(decisionPanel, 0, 3);

            comparison = MakeLayout(4, 1, new Padding(2, 4, 2, 2));
            comparison.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 82));
            comparison.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 82));
            comparison.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            comparison.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            tabs[0] = Action("候选比较", (_, __) => SwitchView(false));
            tabs[1] = Action("对手推测", (_, __) => SwitchView(true));
            for (int i = 0; i < tabs.Length; i++)
            {
                tabs[i].Margin = new Padding(0,1,5,1);
                comparison.Controls.Add(tabs[i],i,0);
            }
            blend.Items.AddRange(new object[] { "关闭融合", "标准融合" });
            blend.Items.AddRange(AutoBlends);
            blend.SelectedIndex = lastAutoBlend;
            blend.SelectedColor = i => i == 0 ? AssistantUi.Muted : AssistantUi.Accent;
            blend.SelectedIndexChanged += (_, __) =>
            {
                if (switchingStyle) return;
                if (playStyle == PlayStyle.Auto && blend.SelectedIndex > 0)
                    lastAutoBlend = blend.SelectedIndex;
                if (advice != null && advice == latestAdvice) ShowAdvice(advice,adviceSource,shownEvaluation);
            };
            comparison.Controls.Add(blend,2,0);
            matchStatus.TextAlign = ContentAlignment.MiddleRight;
            comparison.Controls.Add(matchStatus, 3, 0);
            layout.Controls.Add(comparison, 0, 4);
            SetupGrid();
            var pages = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            pages.Controls.Add(grid);
            pages.Controls.Add(opponentPanel);
            layout.Controls.Add(pages, 0, 5);
            riskDetails.AccessibleName = "弃牌的攻守估算";
            AssistantUi.SetScrollTheme(riskDetails);
            selection = new AssistantCard(AssistantUi.Surface) { Dock = DockStyle.Fill,
                Margin = new Padding(0, 4, 0, 0), Padding = new Padding(12, 4, 10, 3) };
            selection.Controls.Add(riskDetails);
            layout.Controls.Add(selection, 0, 6);

            timer.Tick += async (_, __) => await CaptureAsync();
            layout.SizeChanged += (_, __) => QueueTextLayout();
            DpiChanged += (_, __) => QueueTextLayout();
            Shown += (_, __) =>
            {
                QueueTextLayout();
                if (MortalSelected) mortal.WarmUp();
            };
            RefreshWindows();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            AssistantUi.SetCaption(Handle);
        }

        private static TableLayoutPanel MakeLayout(int columns, int rows, Padding padding = default(Padding))
        {
            var table = new TableLayoutPanel { ColumnCount = columns, RowCount = rows, Dock = DockStyle.Fill, Margin = Padding.Empty,
                Padding = padding };
            if (columns == 1) table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return table;
        }

        private static void AddRows(TableLayoutPanel layout, params int[] heights)
        {
            foreach (int height in heights)
                layout.RowStyles.Add(height < 0 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, height));
        }

        private static Label LabelFor(float size, Color color, FontStyle style = FontStyle.Regular)
        {
            return new Label
            {
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false,
                ForeColor = color,
                Font = new Font("Microsoft YaHei UI", size, style)
            };
        }

        private static Label Caption(string name)
        {
            var label = LabelFor(8.5f, AssistantUi.Muted);
            label.Text = name;
            return label;
        }

        private static Control DecisionMetric(Label name, Label value)
        {
            var panel = MakeLayout(1, 2, new Padding(10, 0, 4, 2));
            AddRows(panel, 0, -1);
            panel.Controls.Add(name, 0, 0);
            panel.Controls.Add(value, 0, 1);
            return panel;
        }

        private static TextBox DetailBox()
        {
            return new TextBox
            {
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                Multiline = true,
                ReadOnly = true,
                WordWrap = true,
                ScrollBars = ScrollBars.None,
                BorderStyle = BorderStyle.None,
                BackColor = AssistantUi.Surface,
                ForeColor = AssistantUi.Text
            };
        }

        private static AssistantButton Action(string text, EventHandler handler)
        {
            var button = new AssistantButton
            {
                Text = text,
                BackColor = AssistantUi.Background,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 1, 5, 6)
            };
            button.Click += handler;
            return button;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed)
            {
                generation++;
                timer.Stop();
                timer.Dispose();
                foreach (var badge in badges) badge.Dispose();
                actionBanner.Dispose();
            }
            base.Dispose(disposing);
        }

        private Control HintControls()
        {
            var row = MakeLayout(8, 1);
            foreach (int width in new[] { 41, 70, 88, -1, 41, 67, 67, 67 })
                row.ColumnStyles.Add(width < 0 ? new ColumnStyle(SizeType.Percent, 100) : new ColumnStyle(SizeType.Absolute, width));
            row.Controls.Add(Caption("显示"), 0, 0);
            row.Controls.Add(Caption("弃牌"), 4, 0);
            for (int i = 0; i < displayButtons.Length; i++)
            {
                bool above = i == 1;
                displayButtons[i] = Action(above ? "牌上提示" : "面板", (_, __) =>
                {
                    showBadges = above;
                    SelectButton(displayButtons, above ? 1 : 0);
                    RefreshBadges();
                });
                row.Controls.Add(displayButtons[i], i + 1, 0);
            }
            for (int i = 0; i < styleButtons.Length; i++)
            {
                int index = i;
                styleButtons[i] = Action(DiscardHints.Styles[i], (_, __) =>
                {
                    bool wasAuto = playStyle == PlayStyle.Auto;
                    playStyle = (PlayStyle)index;
                    SelectButton(styleButtons, index);
                    // Manual styles retain their own risk scales. Remember the last auto strength.
                    switchingStyle = true;
                    if (wasAuto && playStyle != PlayStyle.Auto)
                    {
                        if (blend.SelectedIndex >= 2) blend.SelectedIndex = 1;
                        while (blend.Items.Count > 2) blend.Items.RemoveAt(blend.Items.Count - 1);
                    }
                    else if (!wasAuto && playStyle == PlayStyle.Auto)
                    {
                        blend.Items.AddRange(AutoBlends);
                        if (blend.SelectedIndex != 0) blend.SelectedIndex = lastAutoBlend;
                    }
                    switchingStyle = false;
                    if (advice != null && advice == latestAdvice)
                        ShowAdvice(advice, adviceSource, shownEvaluation);
                });
                row.Controls.Add(styleButtons[i], i + 5, 0);
            }
            SelectButton(displayButtons, 0);
            SelectButton(styleButtons, 0);
            return row;
        }

        private static void SelectButton(AssistantButton[] buttons, int index)
        {
            for (int i = 0; i < buttons.Length; i++)
            {
                buttons[i].Primary = i == index;
                buttons[i].AccessibleDescription = i == index ? "已选择" : "";
                buttons[i].Invalidate();
            }
        }

        internal int VisibleBadges { get { return badges.Count(b => b.Displayed); } }
        internal bool ActionVisible { get { return actionBanner.Displayed; } }

        private void RefreshBadges()
        {
            var game = windows.SelectedItem as GameWindow;
            bool show = showBadges && timer.Enabled && advice != null && advice == latestAdvice
                && badgeFrame != null && badgeFrame.Layout != null && DiscardHints.SameDecision(advice.Table, badgeFrame)
                && TileBadgeWindow.InFront(game, Handle);
            Rectangle area = show ? WindowCapture.Bounds(game) : Rectangle.Empty;
            if (area.IsEmpty || (advice.Call == null && (advice.Completed == null || advice.Completed.Tsumo == null)))
                actionBanner.HideBadge();
            else
            {
                string text = headline.Text;
                if (advice.Call != null && !advice.Call.Win && !advice.Call.Pending)
                {
                    CallChoice pick = mortalSuggestion == null ? advice.Call.Recommendation : mortalSuggestion.Call;
                    text = advice.Call.Prompt + "  ·  " + text;
                    if (pick != null && pick.UsedText.Length > 0) text += "  " + pick.UsedText;
                }
                var board = BoardVision.FitBoard(area);
                int h = Math.Max(24, Math.Min(48, board.Height / 21));
                int w = Math.Min(board.Width - 8, (text.Length + 2) * h * 3 / 5);
                if (w <= 0) actionBanner.HideBadge();
                else actionBanner.Place(new Rectangle(board.Left + (board.Width - w) / 2,
                    board.Top + board.Height * 12 / 100, w, h), text);
            }
            for (int i = 0; i < badges.Length; i++)
            {
                if (area.IsEmpty || i >= hints.Length) badges[i].HideBadge();
                else badges[i].Place(badgeFrame.Layout.Badge(hints[i].Slot, area), hints[i].Label);
            }
        }

        private void SetupGrid()
        {
            grid.Dock = DockStyle.Fill;
            grid.Margin = Padding.Empty;
            grid.BackgroundColor = AssistantUi.Background;
            grid.GridColor = Color.FromArgb(39, 52, 62);
            grid.BorderStyle = BorderStyle.None;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            grid.EnableHeadersVisualStyles = false;
            grid.ColumnHeadersDefaultCellStyle.BackColor = AssistantUi.Surface;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = AssistantUi.Muted;
            grid.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False;
            grid.ColumnHeadersHeight = 28;
            grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            grid.DefaultCellStyle.BackColor = AssistantUi.Background;
            grid.DefaultCellStyle.ForeColor = AssistantUi.Text;
            grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(42, 59, 74);
            grid.DefaultCellStyle.SelectionForeColor = AssistantUi.Text;
            grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(21, 29, 38);
            grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCellsExceptHeaders;
            grid.RowHeadersVisible = false;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.AllowUserToResizeColumns = false;
            grid.ReadOnly = true;
            grid.MultiSelect = false;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.AccessibleName = "弃牌比较";

            AddColumn("位置", 46);
            AddColumn("牌", 65);
            AddColumn("放铳估算", 83, "切出该牌后，任一家荣和的估算概率");
            AddColumn("打点", 58, "和牌时的估算点数，听牌时按各待牌的番符加权");
            AddColumn("切后", 53);
            AddColumn("下一摸", 60, "未听牌时为一摸进张，听牌时为一摸有役自摸");
            AddColumn("有效进张", 0);
            AddColumn("上家", 74);
            AddColumn("对家", 74);
            AddColumn("下家", 0);
            grid.Columns[0].DefaultCellStyle.ForeColor = AssistantUi.Muted;
            for (int i = 2; i <= 5; i++)
            {
                grid.Columns[i].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
                grid.Columns[i].HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
            }
            ShowDiscardColumns(true);
            foreach (ScrollBar scroll in grid.Controls.OfType<ScrollBar>()) AssistantUi.SetScrollTheme(scroll);
            grid.CurrentCellChanged += (_, __) => UpdateDetails();
            grid.RowPostPaint += (_, row) =>
            {
                if (row.RowIndex == recommendedRow)
                    using (var stripe = new SolidBrush(AssistantUi.Accent))
                        row.Graphics.FillRectangle(stripe, row.RowBounds.Left, row.RowBounds.Top + 4, 3, row.RowBounds.Height - 8);
            };
        }

        private void SwitchView(bool opponents)
        {
            showOpponents = opponents;
            SelectButton(tabs,opponents ? 1 : 0);
            grid.Visible = !opponents;
            opponentPanel.Visible = opponents;
            selection.Visible = !opponents;
            QueueTextLayout();
        }

        private void ShowDiscardColumns(bool canDiscard)
        {
            tabs[0].Text = canDiscard ? "候选比较" : "手牌风险";
            for (int index = 3; index < grid.Columns.Count; index++)
                grid.Columns[index].Visible = (index < FirstOpponentColumn) == canDiscard;
        }

        private void AddColumn(string caption, int width, string explanation = "")
        {
            var column = new DataGridViewTextBoxColumn { HeaderText = caption, ToolTipText = explanation,
                SortMode = DataGridViewColumnSortMode.NotSortable };
            if (width == 0)
            {
                column.MinimumWidth = 74;
                column.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
                column.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            }
            else
            {
                column.MinimumWidth = width;
                column.AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells;
            }
            grid.Columns.Add(column);
        }

        private void RefreshWindows()
        {
            var previous = windows.SelectedItem as GameWindow;
            bool wasTracking = timer.Enabled;
            StopLive();
            windows.Items.Clear();
            windows.Items.Add("选择雀魂窗口");
            GameWindow[] found = WindowCapture.List();
            windows.Items.AddRange(found);
            int index = Array.FindIndex(found, window => previous != null && window.Handle == previous.Handle);
            if (index < 0) index = Array.FindIndex(found, window => WindowCapture.LooksLikeGame(window.Title));
            windows.SelectedIndex = index + 1;
            string message = index >= 0 ? "已选窗口 · 点击「开始实时」" : "从列表选择雀魂窗口，或打开本地图片。";
            if (wasTracking || advice == null) ClearAdvice(message);
        }

        private void StartLive()
        {
            var target = windows.SelectedItem as GameWindow;
            if (target == null)
            {
                ClearAdvice("请先选择雀魂窗口。");
                return;
            }
            StopLive();
            vision = new BoardVision(riverDetector);
            turns = new TurnTracker();
            matchLengths = new MatchLengthTracker();
            if (MortalSelected) mortal.WarmUp();
            ShowDetectedLength(MatchLength.Unknown, false);
            PlaceBeside(WindowCapture.Bounds(target));
            ClearAdvice("实时识别已开启，摸牌或出现鸣牌选项时给建议。");
            play.Text = "暂停实时";
            timer.Start();
        }

        private void StopLive()
        {
            generation++;
            latestLiveTable = null;
            badgeFrame = null;
            foreach (var badge in badges) badge.HideBadge();
            actionBanner.HideBadge();
            timer.Stop();
            play.Text = "开始实时";
        }

        private async Task CaptureAsync()
        {
            if (busy || !timer.Enabled) return;
            busy = true;
            int activeGeneration = generation;
            var target = windows.SelectedItem as GameWindow;
            BoardVision activeVision = vision;
            TurnTracker activeTurns = turns;
            MatchLengthTracker activeLengths = matchLengths;
            RectangleF? activeCalibration = calibration;
            DiscardPolicy policy = SelectedPolicy;
            MatchLength manualLength = ManualMatchLength;
            bool newMatch = false;
            try
            {
                bool unreadable = false;
                TableReading observed = null;
                Advice update = await Task.Run(() =>
                {
                    using (Bitmap frame = WindowCapture.Grab(target))
                    {
                        TableReading reading = activeVision.Read(frame, activeCalibration);
                        unreadable = reading == null;
                        newMatch = activeLengths.Accept(reading, activeVision.DetectedLength);
                        if (newMatch) activeTurns.Reset();
                        MatchLength length = newMatch || manualLength == MatchLength.Unknown ? activeLengths.Length : manualLength;
                        Advice decision = activeTurns.Accept(reading == null ? null : reading.WithLength(length), policy);
                        observed = activeTurns.Observed;
                        return decision;
                    }
                });
                if (activeGeneration != generation || IsDisposed) return;
                // Waiting turns don't trigger a fresh Mortal decision. Keep the public
                // forecast current without replacing the last discard or calling ONNX.
                if (observed != null && !observed.CanDiscard && observed.Offer == null && update == null
                    && !activeTurns.NeedsConfirmation && advice != null && showOpponents)
                {
                    string key = DesktopForecast.PublicKey(observed);
                    if (waitingForecastKey != key)
                    {
                        opponentPanel.ShowForecast(new DesktopForecast(observed));
                        waitingForecastKey = key;
                    }
                }
                if (observed != null) latestLiveTable = observed;
                badgeFrame = observed;
                if (newMatch && manualLength == ManualMatchLength) SelectAutomaticLength();
                ShowDetectedLength(activeLengths.Length, sawModeFrame || !unreadable || activeVision.DetectedLength != MatchLength.Unknown);
                if (update != null) PresentLive(WithSelectedPolicy(update));
                else UpdateReadout(!unreadable, activeVision.UnsteadyArea);
                RefreshBadges();
            }
            catch (Exception)
            {
                activeTurns.Accept(null);
                activeLengths.Accept(null, MatchLength.Unknown);
                if (activeGeneration == generation && !IsDisposed)
                {
                    ShowDetectedLength(activeLengths.Length, sawModeFrame);
                    badgeFrame = null;
                    RefreshBadges();
                    UpdateReadout(false);
                }
            }
            finally { busy = false; }
        }

        private void SetReadout(string message, Color color)
        {
            readoutText = message;
            readoutColor = color;
            ShowReadoutMessage(message, color);
            unreadableFrames = 0;
        }

        private void ShowReadoutMessage(string message, Color color)
        {
            bool waiting = latestAdvice == null;
            readout.Visible = !waiting;
            status.Text = waiting ? "" : message;
            statusDot.ForeColor = color;
            status.ForeColor = color == AssistantUi.Warning ? color : AssistantUi.Muted;
            if (waiting)
            {
                metrics.Text = message;
                metrics.ForeColor = color == AssistantUi.Warning ? color : AssistantUi.Muted;
            }
            QueueTextLayout();
        }

        private void UpdateReadout(bool readable, string area = null)
        {
            const int errorFrames = 3;
            if (readable)
            {
                if (unreadableFrames == errorFrames) SetReadout(readoutText, readoutColor);
                unreadableFrames = 0;
            }
            else if (unreadableFrames < errorFrames && ++unreadableFrames == errorFrames)
            {
                string reason = (area ?? "画面") + "暂未读稳";
                ShowReadoutMessage(reason + (advice == null ? " · 可校准牌桌" : " · 保留上次建议"), AssistantUi.Warning);
            }
        }

        private async Task CalibrateAsync()
        {
            var target = windows.SelectedItem as GameWindow;
            if (target == null)
            {
                ClearAdvice("请先选择需要校准的雀魂窗口。");
                return;
            }
            if (calibrating) return;
            bool resume = timer.Enabled;
            StopLive();
            int activeGeneration = generation;
            calibrating = true;
            try
            {
                using (Bitmap bitmap = await Task.Run(() => WindowCapture.Grab(target)))
                {
                    if (activeGeneration != generation || IsDisposed) return;
                    using (var picker = new BoardPicker(bitmap))
                        if (picker.ShowDialog(this) == DialogResult.OK) calibration = picker.Calibration;
                }
                if (resume) StartLive();
                else ClearAdvice("已返回窗口选择，点击「开始实时」读牌。");
            }
            catch (Exception error)
            {
                if (activeGeneration == generation && !IsDisposed) ClearAdvice(error.Message);
            }
            finally { calibrating = false; }
        }

        private async Task OpenImageAsync()
        {
            using (var dialog = new OpenFileDialog { Title = "打开雀魂截图", Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp" })
            {
                if (dialog.ShowDialog(this) == DialogResult.OK) await ReadImageAsync(dialog.FileName);
            }
        }

        private async Task ReadImageAsync(string path)
        {
            StopLive();
            int activeGeneration = generation;
            ClearAdvice(path == null ? "正在分析示例牌局…" : "正在识别截图…");
            ShowDetectedLength(MatchLength.Unknown, false);
            DiscardPolicy policy = SelectedPolicy;
            MatchLength manualLength = ManualMatchLength;
            MatchLength caption = MatchLength.Unknown;
            try
            {
                Advice result = await Task.Run(() =>
                {
                    if (path == null) return new Advice(DesktopForecast.Example(manualLength), policy: policy);
                    var reader = new BoardVision(riverDetector);
                    using (var bitmap = new Bitmap(path))
                    {
                        TableReading table = reader.Read(bitmap, null);
                        caption = reader.DetectedLength;
                        if (table == null) throw new InvalidDataException(reader.Feedback);
                        MatchLength length = manualLength == MatchLength.Unknown ? table.DetectedLength : manualLength;
                        return new Advice(table.WithLength(length), policy: policy);
                    }
                });
                if (activeGeneration == generation && !IsDisposed)
                {
                    ShowDetectedLength(result.Table.DetectedLength, true);
                    await PresentAsync(WithSelectedPolicy(result), path == null ? "示例牌局" : path == samplePath ? "样图" : "截图", false);
                }
            }
            catch (Exception error)
            {
                if (activeGeneration == generation && !IsDisposed)
                {
                    ShowDetectedLength(caption, caption != MatchLength.Unknown);
                    ClearAdvice(error.Message);
                }
            }
        }

        private DiscardPolicy SelectedPolicy
        {
            get { return policyPicker.SelectedIndex < 0 || MortalSelected ? DiscardStrategy.Default : PolicyChoices[policyPicker.SelectedIndex]; }
        }

        private bool MortalSelected { get { return mortal != null && policyPicker.SelectedIndex == PolicyChoices.Length; } }

        private MatchLength ManualMatchLength
        {
            get
            {
                if (matchLengthPicker.SelectedIndex == 1) return MatchLength.East;
                return matchLengthPicker.SelectedIndex == 2 ? MatchLength.South : MatchLength.Unknown;
            }
        }

        private static string LengthName(MatchLength length) { return length == MatchLength.East ? "东风" : "半庄"; }

        private void SelectAutomaticLength()
        {
            if (matchLengthPicker.SelectedIndex == 0) return;
            resettingMatchLength = true;
            try { matchLengthPicker.SelectedIndex = 0; }
            finally { resettingMatchLength = false; }
        }

        private void ShowDetectedLength(MatchLength length, bool foundBoard)
        {
            if (detectedLength == length && sawModeFrame == foundBoard) return;
            detectedLength = length;
            sawModeFrame = foundBoard;
            DescribeMatchLength();
            matchLengthPicker.Invalidate();
        }

        private void DescribeMatchLength()
        {
            MatchLength manual = ManualMatchLength;
            matchLengthPicker.AccessibleDescription = manual != MatchLength.Unknown ? "手动选择" + LengthName(manual)
                : detectedLength != MatchLength.Unknown ? "自动识别为" + LengthName(detectedLength)
                : sawModeFrame ? "赛制未读稳，请选择东风或半庄" : "从牌桌标签识别东风或半庄";
        }

        private async Task RecalculateAdviceAsync()
        {
            if (MortalSelected) mortal.WarmUp();
            Advice current = latestAdvice ?? advice;
            if (current != null && (!timer.Enabled || DiscardHints.SameDecision(current.Table, latestLiveTable)))
                await PresentAsync(WithSelectedPolicy(current), adviceSource, timer.Enabled);
        }

        private async void PresentLive(Advice current) { await PresentAsync(current, "实时", true); }

        private async Task PresentAsync(Advice current, string source, bool live)
        {
            latestAdvice = current;
            adviceSource = source;
            RefreshBadges();
            int version = ++presentation;
            int activeGeneration = generation;
            bool useMortal = MortalSelected;
            MortalEvaluation evaluation = null;
            if (useMortal)
            {
                try { evaluation = await mortal.EvaluateAsync(current, live ? 1800 : 35000); }
                catch (Exception error)
                {
                    System.Diagnostics.Debug.WriteLine(error);
                    evaluation = new MortalEvaluation(null, "Mortal 暂不可用");
                }
            }
            if (IsDisposed || version != presentation || activeGeneration != generation || useMortal != MortalSelected
                || (live && !DiscardHints.SameDecision(current.Table, latestLiveTable))) return;
            ShowAdvice(current, source, evaluation);
        }

        private Advice WithSelectedPolicy(Advice current)
        {
            DiscardPolicy policy = SelectedPolicy;
            MatchLength manual = ManualMatchLength;
            TableReading table = current.Table.WithLength(manual == MatchLength.Unknown ? detectedLength : manual);
            return current.Policy == policy && table == current.Table ? current : new Advice(table, current.AfterCall, policy);
        }

        private void PlaceBeside(Rectangle game)
        {
            if (game.IsEmpty) return;
            Rectangle screen = Screen.FromRectangle(game).WorkingArea;
            const int gap = 8;
            int x = screen.Right - Width - gap;
            if (game.Right + gap + Width <= screen.Right) x = game.Right + gap;
            else if (game.Left - gap - Width >= screen.Left) x = game.Left - gap - Width;
            int y = Math.Max(screen.Top + gap, Math.Min(game.Top + gap, screen.Bottom - Height - gap));
            Location = new Point(Math.Max(screen.Left, x), y);
        }

        private void ClearAdvice(string message)
        {
            presentation++;
            if (advice != null) grid.Rows.Clear();
            advice = null;
            latestAdvice = null;
            shownEvaluation = null;
            hints = DiscardHints.Empty;
            RefreshBadges();
            mortalSuggestion = null;
            displayDiscard = null;
            recommendedRow = -1;
            SetReadout(message, AssistantUi.Muted);
            headline.Text = "等待读牌";
            headline.ForeColor = AssistantUi.Text;
            recommendationTile.SetFace(null);
            doras.Text = "";
            decisionStats.Visible = false;
            matchStatus.Text = "";
            drawList.Text = "";
            riskDetails.Text = "";
            blended = null;
            opponentPanel.ShowForecast(null);
            opponentPanel.Visible = grid.Visible = comparison.Visible = selection.Visible = false;
        }

        internal void ShowAdvice(Advice current, string source, MortalEvaluation evaluation = null)
        {
            advice = null;
            latestAdvice = current;
            adviceSource = source;
            mortalSuggestion = evaluation == null ? null : evaluation.Suggestion;
            shownEvaluation = evaluation;
            var forecast = new DesktopForecast(current);
            waitingForecastKey = null;
            opponentPanel.ShowForecast(forecast);
            blend.Visible = mortalSuggestion != null;
            blend.Enabled = mortalSuggestion != null;
            blended = mortalSuggestion != null && blend.SelectedIndex > 0 && forecast.Active ? forecast : null;
            string dynamicStatus = "";
            if (blend.SelectedIndex >= 4 && playStyle == PlayStyle.Auto && mortalSuggestion != null)
            {
                var profile = blend.SelectedIndex == 4 ? MortalProfile.Light530 : MortalProfile.ByMatch;
                hints = RankedDefense.Rank(current,evaluation,blended,profile,out dynamicStatus);
            }
            else if (blend.SelectedIndex == 3 && playStyle == PlayStyle.Auto && blended != null)
            {
                double? advantage;
                int alternative;
                hints = PushFold.Rank(current,evaluation,blended,out advantage,out alternative);
                if (hints.Length > 0)
                    dynamicStatus = !advantage.HasValue ? "攻守一致" : advantage > PushFoldWeights.Threshold ? "动态防守" : "保留原选";
            }
            else
                hints = DiscardHints.Rank(current, evaluation, playStyle, blended == null ? null :
                    new Func<DiscardOption,DiscardRisk>(blended.Risk), blend.SelectedIndex == 2 ? .25 : 1);
            recommendedRow = -1;
            grid.Rows.Clear();
            TableReading table = current.Table;
            DiscardOption recommendation = hints.Length == 0 ? null : hints[0].Option;
            displayDiscard = recommendation;
            bool showingCall = current.Call != null && current.Call.Actions != CallActions.Riichi
                && (mortalSuggestion == null || mortalSuggestion.Call != null);
            OpponentModel opponents = current.OpponentsFor(current.Policy);
            string[] threats = Advice.OpponentNames.Where((name, i) => current.Riichi[i]).ToArray();
            string threatStatus = threats.Length > 0 ? String.Join("、", threats) + "立直  ·  " : "";
            string sourceText = mortalSuggestion != null ? "Mortal-S42 " + (mortalSuggestion.Device == "cuda" ? "GPU" : "CPU") + "  ·  "
                : evaluation != null && evaluation.Reason != null ? "临时规则  ·  " + evaluation.Reason + "  ·  " : "";
            if (playStyle != PlayStyle.Auto && hints.Length > 0) sourceText += DiscardHints.Styles[(int)playStyle] + "  ·  ";
            if (dynamicStatus.Length > 0) sourceText += dynamicStatus + "  ·  ";
            SetReadout(sourceText + threatStatus + source + "  ·  手牌 " + table.Hand.Length + " 张"
                + (showingCall ? "  ·  鸣牌选择" : "")
                + (table.MeldCount > 0 ? "  ·  副露 " + table.MeldCount + " 组" : "")
                + (table.UsesYoloRiver ? "  ·  YOLO 牌河 " : "  ·  已读牌河 ") + table.River.Length + " 张",
                threats.Length > 0 ? AssistantUi.Warning : AssistantUi.Accent);
            headline.Text = recommendation != null ? (hints[0].Riichi ? "建议立直 · 切 " : "建议切 ") + Tiles.Name(recommendation.Face)
                : current.Completed != null && current.Completed.Tsumo != null ? "可自摸 · " + current.Completed.Tsumo
                : current.Completed != null && current.Completed.Uncertain ? "待确认役种"
                : table.CanDiscard ? "待出牌" : "等待摸牌";
            headline.ForeColor = recommendation != null || showingCall || (current.Completed != null && current.Completed.Tsumo != null)
                ? AssistantUi.Accent : AssistantUi.Text;
            metrics.ForeColor = AssistantUi.Text;
            metrics.Text = recommendation == null
                ? ProgressText(current.Shanten, current.Route, current.WaitingDraws, current.WaitingFuriten)
                : "切后 " + ProgressText(recommendation.Shanten, recommendation.Route, recommendation.Draws, recommendation.Furiten)
                    + (current.SelfRiichi ? "  ·  立直摸切" : playStyle == PlayStyle.Auto && mortalSuggestion == null && current.Fold ? "  ·  防守优先" : "");
            if (hints.Length > 0) metrics.Text += "     " + DiscardHints.Summary(hints);
            if (current.Call != null && !showingCall) metrics.Text = current.Call.Prompt + "  ·  " + metrics.Text;
            bool showStats = recommendation != null && !showingCall;
            decisionStats.Visible = showStats;
            if (showStats)
            {
                DiscardRisk recommendedRisk = ShownRisk(current,recommendation);
                nextDrawCaption.Text = recommendation.Shanten == 0 ? "一摸自摸" : "一摸进张";
                nextDrawValue.Text = recommendation.Forecast.NextDraw.HasValue ? Percent(recommendation.Forecast.NextDraw.Value) : "—";
                riskValue.Text = Percent(recommendedRisk.Probability);
                riskValue.ForeColor = RiskColor(recommendedRisk.Probability);
                pointsValue.Text = recommendation.Attack.Payout > 0 ? Points(recommendation.Attack.Payout) : "—";
            }
            if (current.Completed != null && current.Completed.TsumoScore != null)
                metrics.Text = current.Completed.TsumoScore.Summary + "  ·  " + Points(current.Completed.TsumoScore.Points) + " 点";
            doras.Text = (table.Indicators.Length == 0 ? "指示牌待确认"
                : "指示牌 " + String.Join("、", table.Indicators.Select(Tiles.Name))
                    + " → 宝牌 " + String.Join("、", table.Indicators.Select(Tiles.DoraAfter).Select(Tiles.Name)))
                + (current.AfterCall ? "   /   鸣牌后出牌" : table.DrawIndex >= 0 ? "   /   摸牌 " + Tiles.Name(table.Hand[table.DrawIndex]) : "");
            matchStatus.Text = MatchText(table.Match, current.Policy);
            if (opponents != null)
            {
                string[] folding = Advice.OpponentNames.Where((name, i) => opponents.Folding(i) > 0).ToArray();
                if (folding.Length > 0) matchStatus.Text = (matchStatus.Text.Length > 0 ? matchStatus.Text + "  ·  " : "")
                    + String.Join("、", folding) + "疑似转守";
            }
            if (showingCall)
            {
                ShowCallHeading(current, mortalSuggestion == null ? current.Call.Recommendation : mortalSuggestion.Call);
                recommendationTile.SetFace(table.Offer.Target == null ? (int?)null : table.Offer.Target.Face);
            }
            else recommendationTile.SetFace(recommendation == null ? (int?)null : recommendation.Face);
            comparison.Visible = true;
            SwitchView(showOpponents);
            ShowDiscardColumns(table.CanDiscard);

            var byFace = current.Options.ToDictionary(option => option.Face);
            int selected = 0;
            for (int i = 0; i < table.Hand.Length; i++)
            {
                DiscardOption option = byFace[table.Hand[i]];
                DiscardRisk risk = ShownRisk(current,option);
                bool drawn = i == table.DrawIndex && !current.AfterCall;
                bool canDiscard = current.CanDiscard(option.Face) && (!current.SelfRiichi || drawn);
                int row = grid.Rows.Add(drawn ? "摸牌" : (i + 1).ToString(), Tiles.Name(option.Face),
                    Percent(risk.Probability), canDiscard && option.Attack.Payout > 0 ? Points(option.Attack.Payout) : "—",
                    canDiscard ? option.Shanten + " 向听" : "—",
                    canDiscard && option.Forecast.NextDraw.HasValue ? Percent(option.Forecast.NextDraw.Value) : "—",
                    canDiscard ? option.Shanten == 0 ? ReadyText(option.Draws, option.Furiten) : option.Unseen + " 张" : "—");
                var entry = grid.Rows[row];
                entry.Tag = option;
                entry.Cells[2].Style.ForeColor = RiskColor(risk.Probability);
                entry.Cells[2].ToolTipText = String.Join(Environment.NewLine, option.ByOpponent.Select((_, index) =>
                    RiskText(option, index, opponents, true)));
                if (!table.CanDiscard)
                    for (int opponent = 0; opponent < option.ByOpponent.Length; opponent++)
                    {
                        double probability = RiskAgainst(option, opponent, opponents);
                        var cell = entry.Cells[FirstOpponentColumn + opponent];
                        cell.Value = option.ByOpponent[opponent].Score == 0 ? "现物" : Percent(probability);
                        cell.Style.ForeColor = RiskColor(probability);
                    }
                if (option.LostDora > 0) entry.Cells[1].Style.ForeColor = Color.FromArgb(243, 187, 115);
                if (hints.Length > 0 && i == hints[0].Slot && !showingCall) selected = recommendedRow = row;
            }
            if (recommendedRow >= 0)
            {
                var preferred = grid.Rows[recommendedRow];
                preferred.DefaultCellStyle.BackColor = AssistantUi.Selection;
                preferred.DefaultCellStyle.SelectionBackColor = AssistantUi.Selection;
                if (recommendation.LostDora == 0)
                    preferred.Cells[1].Style.ForeColor = preferred.Cells[1].Style.SelectionForeColor = AssistantUi.Accent;
            }
            advice = current;
            RefreshBadges();
            if (grid.Rows.Count > 0) grid.CurrentCell = grid.Rows[selected].Cells[1];
            UpdateDetails();
        }

        private static string ShantenText(int distance)
        {
            return distance < 0 ? "已成形" : distance == 0 ? "听牌（0 向听）" : distance + " 向听";
        }

        private static string ReadyText(Draw[] draws, bool furiten)
        {
            if (draws.Length == 0) return "无未见和牌";
            int winning = draws.Where(draw => draw.Win != null && draw.Win.HasYaku).Sum(draw => draw.Unseen);
            if (winning == 0)
                return draws.Any(draw => draw.Win != null && draw.Win.Uncertain) ? "役种待确认" : "常规无役";
            bool selfDrawOnly = furiten || draws.All(draw => draw.Win == null || draw.Win.Ron == null);
            return (selfDrawOnly ? "可自摸 " : "有役可和 ") + winning + " 张" + (furiten ? "（振听）" : "");
        }

        private static string ProgressText(int shanten, YakuRoute route, Draw[] draws, bool furiten = false)
        {
            if (shanten == 0) return "牌形听牌 · " + ReadyText(draws, furiten);
            if (shanten < 0) return "牌形成形";
            string text = ShantenText(shanten);
            if (route == null) return text + " · 役种待确认";
            return text + " · " + route.Name + (route.Name == "门前" ? "" : " " + ShantenText(route.Shanten));
        }

        private static string DescribeDraw(Draw draw, bool furiten)
        {
            string name = Tiles.Name(draw.Kind) + "×" + draw.Unseen;
            if (draw.Win == null) return name;
            HandScore ron = draw.Win.RonScore;
            HandScore tsumo = draw.Win.TsumoScore;
            if (ron != null && !furiten) return name + "（" + ron.Summary + " · 荣和 " + Points(ron.Points) + "）";
            if (tsumo != null) return name + "（" + tsumo.Summary + " · 自摸 " + Points(tsumo.Points) + "）";
            return name + (draw.Win.Uncertain ? "（役种待确认）" : "（常规无役）");
        }

        private static string Percent(double probability)
        {
            return probability > 0 && probability < .00005 ? "<0.01%"
                : probability.ToString(probability > 0 && probability < .001 ? "0.00%" : "0.0%");
        }

        private static string Points(double points) { return points.ToString("#,0"); }

        private static string MatchText(MatchPosition match, DiscardPolicy policy)
        {
            if (match == null)
            {
                if (DiscardStrategy.UsesUnifiedModel(policy)) return "局数或点数待确认 · 按对手攻守";
                return DiscardStrategy.UsesPlacement(policy) ? "局数或点数待确认 · 综合推荐" : "";
            }
            int[] ordered = match.Scores.OrderByDescending(score => score).ToArray();
            string stage = "东南西"[match.ScheduledHand / 4] + (match.ScheduledHand % 4 + 1).ToString() + "局";
            int gapPoints = match.Place == 1 ? ordered[0] - ordered[1] : ordered[match.Place - 2] - ordered[match.Place - 1];
            string gap = match.Place == 1 ? (gapPoints == 0 ? "与次位同点" : "领先 " + Points(gapPoints) + " 点")
                : (gapPoints == 0 ? "与前位同点" : "距前一位 " + Points(gapPoints) + " 点");
            return stage + " · 第 " + match.Place + " 位 · " + gap
                + (policy == DiscardPolicy.RankAware || policy == DiscardPolicy.RankAttack ? "  ·  顺位攻守" : "");
        }

        private static string DescribeForecast(DrawForecast forecast, int shanten, bool full = false)
        {
            if (!forecast.NextDraw.HasValue) return "";
            string text = (shanten == 0 ? "一摸自摸 " : "一摸进张 ") + Percent(forecast.NextDraw.Value);
            if (forecast.TwoDrawTsumo.HasValue)
                text += "  ·  两摸内自摸 " + Percent(forecast.TwoDrawTsumo.Value) + (full && shanten == 0 ? "（原听口）" : "");
            if (full && forecast.AverageWinningAfterProgress.HasValue)
                text += "  ·  进张后平均可和 " + forecast.AverageWinningAfterProgress.Value.ToString("0.0") + " 张";
            return text;
        }

        private void ShowCallHeading(Advice advice, CallChoice recommendation)
        {
            CallAdvice call = advice.Call;
            RiverTile target = advice.Table.Offer.Target;
            headline.Text = recommendation == null ? call.Prompt : "建议" + recommendation.Name;
            if ((call.Actions & CallActions.Tsumo) != 0) return;
            if (target != null)
                metrics.Text = Advice.OpponentNames[(int)target.Seat - 1] + "打出" + Tiles.Name(target.Face);
            else
                metrics.Text = call.Pending ? "请核对当前操作和牌面" : call.Prompt;
            if (target != null && recommendation != null) metrics.Text += "  ·  " + call.Prompt;
            if (call.Win && call.OptionsText.Length > 0) metrics.Text += "  ·  另有 " + call.OptionsText;
            if (recommendation != null && recommendation.UsedText.Length > 0)
                metrics.Text += "  ·  使用 " + recommendation.UsedText;
            else if ((call.Actions & CallActions.Other) != 0) metrics.Text += "  ·  请核对其他可选操作";
            else if (recommendation == call.Pass && call.PassReason != null) metrics.Text += "  ·  " + call.PassReason;
            else if (recommendation == call.Pass && call.Choices.Any(choice => choice.Shanten == 0 && choice.WinningUnseen == 0))
                metrics.Text += "  ·  形听没有增加可确认的有役和牌";
        }

        private static string DescribeCallChoice(CallChoice choice, Advice current)
        {
            string name = choice.Description;
            if (choice.Discard != null) name += (choice.Action == CallActions.None ? "，切" : "后切") + Tiles.Name(choice.Discard.Face);
            else if (choice.Action == CallActions.Kan) name += " · 补牌前";
            bool behindOnYaku = choice.Route != null && choice.Route.Shanten > choice.Shanten;
            string value = choice.Attack.Payout > 0 && !behindOnYaku ? " · 估算打点 " + Points(choice.Attack.Payout) : "";
            string risk = choice.Discard != null ? " · 放铳 " + Percent(current.DiscardRiskFor(choice.Discard, current.Policy).Probability) : "";
            string progress = ShantenText(choice.Shanten);
            if (choice.Shanten > 0 && behindOnYaku)
                progress = "牌形 " + progress + " / " + choice.Route.Name + " " + ShantenText(choice.Route.Shanten);
            string forecast = choice.Forecast.NextDraw.HasValue
                ? (choice.Shanten == 0 ? " · 一摸有役自摸 " : " · 一摸牌形进张 ") + Percent(choice.Forecast.NextDraw.Value) : "";
            return name + "  ·  " + progress
                + (choice.Shanten == 0 ? " " + ReadyText(choice.Draws, choice.Furiten) : "")
                + value + risk + forecast;
        }

        private void UpdateDetails()
        {
            if (advice == null || grid.CurrentRow == null) return;
            var option = grid.CurrentRow.Tag as DiscardOption;
            if (option == null) return;
            if (advice.Call != null && advice.Call.Win)
                drawList.Text = advice.Call.Prompt + "  ·  请核对游戏和牌按钮";
            else if (advice.Call != null && advice.Call.Pending)
                drawList.Text = "请核对雀魂当前的操作按钮。";
            else if (advice.Call != null && advice.Call.Actions != CallActions.Riichi
                && (mortalSuggestion == null || mortalSuggestion.Call != null))
            {
                CallAdvice call = advice.Call;
                CallChoice recommendation = mortalSuggestion == null ? call.Recommendation : mortalSuggestion.Call;
                drawList.Text = String.Join(Environment.NewLine, call.OrderedChoices(recommendation)
                    .Select(choice => DescribeCallChoice(choice, advice)));
            }
            else if (!advice.Table.CanDiscard)
                drawList.Text = DrawDetails(advice.WaitingForecast, advice.Shanten, advice.WaitingDraws, advice.WaitingFuriten);
            else if (advice.SelfRiichi && grid.CurrentRow.Index != advice.Table.DrawIndex)
                drawList.Text = "自家已立直，当前应摸切。";
            else if (advice.AfterCall && advice.Table.CallRestrictedKinds == null)
                drawList.Text = "还未读清最新一组副露的牌面。";
            else if (!advice.CanDiscard(option.Face))
                drawList.Text = "这张牌在吃碰当巡禁切。";
            else
            {
                string details = DrawDetails(option.Forecast, option.Shanten, option.Draws, option.Furiten, option == displayDiscard);
                drawList.Text = option == displayDiscard ? details : "切 " + Tiles.Name(option.Face) + "  ·  " + details;
                if (advice.Call != null && advice.Call.Choices.Length > 0)
                    drawList.Text = String.Join("、", advice.Call.Choices.Select(c => c.Description))
                        + Environment.NewLine + drawList.Text;
            }
            string cuts = advice.Call == null ? "" : advice.Call.RiichiCuts(advice);
            if (cuts.Length > 0) drawList.Text = cuts + Environment.NewLine + drawList.Text;
            OpponentModel opponents = advice.OpponentsFor(advice.Policy);
            DiscardRisk estimated = ShownRisk(advice,option);
            double attack = opponents == null ? option.Attack.ExpectedPoints
                : opponents.ExpectedPoints(option.Attack, option.Draws, option.Furiten, option.Shanten);
            riskDetails.Text = Tiles.Name(option.Face) + "  " + String.Join("  /  ", option.ByOpponent.Select((_, index) =>
                RiskText(option, index, opponents, false)))
                + Environment.NewLine + (advice.CanDiscard(option.Face) ? "进攻期望 " + Points(attack)
                    + "  ·  预计失点 " + Points(estimated.ExpectedLoss)
                    + (mortalSuggestion == null ? "  ·  推荐评分 " : "  ·  规则评分 ")
                    + Points(advice.DiscardScore(option, advice.Policy)) : "预计失点 " + Points(estimated.ExpectedLoss))
                + Environment.NewLine + (blended == null ? "放铳按可见信息估算" : "放铳估算已融合对手推测")
                + (option.Attack.IncludesRiichi && advice.CanDiscard(option.Face) ? "。打点含立直估算。" : "。");
            QueueTextLayout();
        }

        private DiscardRisk ShownRisk(Advice current, DiscardOption option)
        {
            return blended == null ? current.DiscardRiskFor(option,current.Policy) : blended.Risk(option);
        }

        private string RiskText(DiscardOption option, int opponent, OpponentModel model, bool detail)
        {
            Danger original = option.ByOpponent[opponent];
            double probability = RiskAgainst(option, opponent, model);
            string risk = Advice.OpponentNames[opponent] + " " + (original.Score == 0 ? "现物" : Percent(probability));
            if (!detail || original.Score == 0) return risk;
            string reason = original.Reason;
            if (model != null && model.PassedRiichi(opponent, option.Face)) reason = "疑似立直后已通过";
            else if (model != null && model.Folding(opponent) > 0) reason += "，疑似转守";
            return risk + "（" + reason + "）";
        }

        private double RiskAgainst(DiscardOption option, int opponent, OpponentModel model)
        {
            if (blended != null) return blended.Against(option,opponent).Probability;
            return model == null ? option.ByOpponent[opponent].Risk.Probability : model.RiskAgainst(option, opponent).Probability;
        }

        private void QueueTextLayout()
        {
            if (textLayoutPending || !IsHandleCreated || IsDisposed) return;
            textLayoutPending = true;
            BeginInvoke((Action)delegate
            {
                textLayoutPending = false;
                if (!IsDisposed) FitTextRows();
            });
        }

        private void FitTextRows()
        {
            int width = layout.DisplayRectangle.Width;
            int cardWidth = width - card.Padding.Horizontal;
            int tileWidth = recommendationTile.Visible ? recommendationTile.Width + recommendationTile.Margin.Horizontal : 0;
            int labelWidth = cardWidth - tileWidth;
            int titleHeight = LabelHeight(headline, labelWidth);
            int decisionHeight = Math.Max(titleHeight + LabelHeight(metrics, labelWidth),
                recommendationTile.Visible ? recommendationTile.Height + recommendationTile.Margin.Vertical : 0);
            int statsHeight = decisionStats.Visible ? FitDecisionStats(cardWidth) : 0;
            int doraHeight = LabelHeight(doras, cardWidth);
            int detailLines = layout.DisplayRectangle.Height < 36 * Font.Height ? 2 : 4;
            int detailsHeight = FitDetails(drawList, cardWidth, detailLines);
            int statusWidth = width - readout.Padding.Horizontal - (int)readout.ColumnStyles[0].Width;
            int statusHeight = readout.Visible ? LabelHeight(status, statusWidth) + readout.Padding.Vertical : 0;
            int headingWidth = (int)(comparison.ColumnStyles[0].Width + comparison.ColumnStyles[1].Width)
                + (blend.Visible ? blend.Width : 0);
            int comparisonHeight = comparison.Visible ? comparison.Padding.Vertical + Math.Max(Math.Max(Font.Height + 12, blend.Height),
                LabelHeight(matchStatus, width - headingWidth - comparison.Padding.Horizontal)) : 0;
            int riskHeight = selection.Visible ? FitDetails(riskDetails, width - selection.Padding.Horizontal, detailLines)
                + selection.Padding.Vertical + selection.Margin.Vertical : 0;

            layout.SuspendLayout();
            card.SuspendLayout();
            decision.SuspendLayout();
            decision.RowStyles[0].Height = titleHeight;
            card.RowStyles[0].Height = decisionHeight;
            card.RowStyles[1].Height = statsHeight;
            card.RowStyles[2].Height = doraHeight;
            card.RowStyles[3].Height = detailsHeight;
            layout.RowStyles[2].Height = statusHeight;
            layout.RowStyles[3].Height = card.Padding.Vertical + decisionHeight + statsHeight + doraHeight + detailsHeight;
            layout.RowStyles[4].Height = comparisonHeight;
            layout.RowStyles[6].Height = riskHeight;
            layout.ResumeLayout(true);
            card.ResumeLayout(true);
            decision.ResumeLayout(true);
        }

        private static int LabelHeight(Label label, int width)
        {
            return label.Text.Length == 0 ? 0 : label.GetPreferredSize(new Size(Math.Max(1, width), 0)).Height + 2;
        }

        private int FitDecisionStats(int width)
        {
            int columnWidth = (width - decisionStats.Padding.Horizontal) / decisionStats.ColumnCount;
            int height = 0;
            foreach (TableLayoutPanel metric in decisionStats.Controls)
            {
                int textWidth = Math.Max(1, columnWidth - metric.Padding.Horizontal);
                int caption = ((Label)metric.GetControlFromPosition(0, 0)).GetPreferredSize(new Size(textWidth, 0)).Height;
                int value = ((Label)metric.GetControlFromPosition(0, 1)).GetPreferredSize(new Size(textWidth, 0)).Height;
                metric.RowStyles[0].Height = caption;
                height = Math.Max(height, caption + value + metric.Padding.Vertical);
            }
            return height + decisionStats.Padding.Vertical + decisionStats.Margin.Vertical;
        }

        private static int FitDetails(TextBox box, int width, int maxLines)
        {
            if (box.TextLength == 0) return 0;
            const TextFormatFlags format = TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl;
            Size area = new Size(Math.Max(1, width - 6), 0);
            int line = TextRenderer.MeasureText("中", box.Font, area, format).Height;
            int height = TextRenderer.MeasureText(box.Text, box.Font, area, format).Height;
            var scroll = height > maxLines * line ? ScrollBars.Vertical : ScrollBars.None;
            if (box.ScrollBars != scroll) box.ScrollBars = scroll;
            return Math.Min(height, maxLines * line) + 3;
        }

        private static string DrawDetails(DrawForecast forecast, int shanten, Draw[] draws, bool furiten, bool omitNext = false)
        {
            string chance = DescribeForecast(forecast, shanten, true);
            if (omitNext)
            {
                int separator = chance.IndexOf("  ·  ");
                chance = separator >= 0 ? chance.Substring(separator + 5) : "";
            }
            string tiles = draws.Length == 0 ? "暂无有效进张。" : (shanten == 0 ? "待牌  " : "进张  ")
                + String.Join("  ", draws.Select(draw => DescribeDraw(draw, furiten)));
            return chance.Length == 0 ? tiles : tiles + Environment.NewLine + chance;
        }

        private static Color RiskColor(double probability)
        {
            return probability == 0 ? AssistantUi.Accent : probability < .05 ? Color.FromArgb(155, 207, 225)
                : probability < .10 ? Color.FromArgb(239, 201, 129) : Color.FromArgb(252, 156, 141);
        }
    }
}

