using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace MahjongAssistant
{
    internal sealed class OpponentPanel : Panel
    {
        private DesktopForecast forecast;
        private int line;

        internal OpponentPanel()
        {
            AccessibleName = "对手推测";
            AutoScroll = true;
            DoubleBuffered = true;
            ResizeRedraw = true;
            Dock = DockStyle.Fill;
            Margin = Padding.Empty;
            BackColor = AssistantUi.Background;
            AssistantUi.SetScrollTheme(this);
        }

        internal void ShowForecast(DesktopForecast value)
        {
            forecast = value;
            MeasureRows();
            Invalidate();
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            MeasureRows();
        }

        private void MeasureRows()
        {
            line = Font.Height + Math.Max(5, Font.Height/3);
            AutoScrollMinSize = new Size(0, forecast == null ? 0 : 13*line);
        }

        private static string TopTiles(double[] probabilities, bool holding)
        {
            var top = Enumerable.Range(0,34).Where(k => probabilities[k] > 0)
                .OrderByDescending(k => probabilities[k]).ThenBy(k => k).Take(3);
            return String.Join("     ", top.Select(k => Tiles.Name(k) + " " +
                (holding ? probabilities[k].ToString("0%") :
                probabilities[k] < .001 ? "<0.1%" : probabilities[k].ToString("0.0%"))));
        }

        private void Write(Graphics g, string label, Color color, int x, int y, int width, bool right = false)
        {
            TextRenderer.DrawText(g, label, Font, new Rectangle(x,y,Math.Max(1,width),line),color,
                AssistantUi.FieldText | (right ? TextFormatFlags.Right : TextFormatFlags.Left));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (forecast == null || line == 0) return;
            int y = AutoScrollPosition.Y, width = ClientSize.Width, pad = line/2;
            var g = e.Graphics;
            for (int i = 0; i < 3; i++, y += line*4)
            {
                var p = forecast.Players[i];
                AssistantUi.PaintSurface(g,new Rectangle(1,y+1,width-3,4*line-pad/2-2),9,AssistantUi.Surface,AssistantUi.Line);
                int top = y + line/3;
                string title = Advice.OpponentNames[i] + (p.Input.Wind == 27 ? " · 庄" : "");
                Write(g,title,AssistantUi.Accent,pad,top,4*line);
                if (!p.Reliable)
                {
                    Write(g,"牌河或副露信息不足，暂不参与推测",AssistantUi.Muted,pad,top+line,width-2*pad);
                    continue;
                }
                Write(g,p.Pattern,AssistantUi.Text,pad+3*line,top,4*line);
                string summary = "听牌 " + p.Tenpai.ToString("0%") + "   约 " + (Math.Round(p.Points/100)*100).ToString("#,0") + " 点";
                Write(g,summary,p.Tenpai >= .5 ? AssistantUi.Warning : AssistantUi.Text,
                    8*line,top,width-8*line-pad,true);
                Write(g,"可能持有",AssistantUi.Muted,pad,top+line,4*line);
                Write(g,TopTiles(p.Held,true),AssistantUi.Text,pad+4*line,top+line,width-5*line);
                Write(g,"荣和风险",AssistantUi.Muted,pad,top+2*line,4*line);
                Write(g,TopTiles(p.Ron,false),p.Tenpai >= .5 ? AssistantUi.Warning : AssistantUi.Text,
                    pad+4*line,top+2*line,width-5*line);
            }
            Write(g,"这里显示单家推测值。候选表会综合三家风险和安全牌规则。",AssistantUi.Muted,pad,y,width-2*pad);
        }
    }
}
