// 깜빡이 공용 컨트롤 (V_2.13 리디자인)
//   PillButton : 단추 — 보통 / 주요(색 채움) / 조용한(테두리 없음) 세 가지. 아이콘 + 글자를 한 덩어리로 정확히 가운데에.
//   DarkCheck  : 체크박스 — 둥근 칸, 켜면 색 채움 + ✓ 선.
//   Segmented  : 여러 개 중 하나 고르기 (콤보 상자 대신).
//   Stepper    : − 값 + 조절기 (NumericUpDown 대신). 누르고 있으면 빠르게, 휠 · ↑↓ 키로도.
//   Windows 기본 컨트롤은 어두운 색을 반만 받아(흰 화살표 · 흰 목록 · 파란 선택) 직접 그린다.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SideMonitorSwitch
{
    enum ButtonKind { Normal, Primary, Quiet }

    static class Draw
    {
        // 아이콘 + 글자를 한 덩어리로 r 의 가운데에 그린다. 재는 것과 그리는 것을 같은 서식(GenericTypographic)으로 해 어긋나지 않게.
        public static void Label(Graphics g, string glyph, float glyphPx, Color glyphColor, string text, float textPx, FontStyle style, Color textColor, RectangleF r)
        {
            bool hasGlyph = !string.IsNullOrEmpty(glyph), hasText = !string.IsNullOrEmpty(text);
            float gw = hasGlyph ? glyphPx * 1.2f : 0;
            float gap = hasGlyph && hasText ? textPx * 0.45f : 0;
            using (var f = new Font(Theme.UiFont, textPx, style, GraphicsUnit.Pixel))
            using (var sf = (StringFormat)StringFormat.GenericTypographic.Clone())
            {
                sf.LineAlignment = StringAlignment.Center;
                sf.FormatFlags |= StringFormatFlags.NoWrap;
                float tw = hasText ? g.MeasureString(text, f, PointF.Empty, sf).Width : 0;
                float maxT = Math.Max(0, r.Width - gw - gap);
                if (tw > maxT) { tw = maxT; sf.Trimming = StringTrimming.EllipsisCharacter; }
                float x = r.X + (r.Width - (gw + gap + tw)) / 2;
                // 맑은 고딕은 위 여백이 커서 수학적 가운데보다 살짝 아래로 보인다 → 글자는 0.5px 정도 위로
                if (hasGlyph) Theme.DrawGlyph(g, glyph, glyphPx, glyphColor, new RectangleF(x, r.Y, gw, r.Height));
                if (hasText)
                    using (var b = new SolidBrush(textColor))
                        g.DrawString(text, f, b, new RectangleF(x + gw + gap, r.Y - textPx * 0.04f, tw + 1, r.Height), sf);
            }
        }

        // ✓ 선 (글꼴이 아니라 선으로 그려 어느 PC 에서나 같은 모양)
        public static void Check(Graphics g, RectangleF box, Color color, float width)
        {
            using (var p = new Pen(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(p, new[]
                {
                    new PointF(box.X + box.Width * 0.24f, box.Y + box.Height * 0.52f),
                    new PointF(box.X + box.Width * 0.43f, box.Y + box.Height * 0.70f),
                    new PointF(box.X + box.Width * 0.77f, box.Y + box.Height * 0.32f)
                });
        }
    }

    // 말풍선(툴팁)도 어둡게 (V_2.14): Windows 기본 말풍선은 밝은 색이라 위젯 · 큰 창 옆에서 튄다
    static class DarkTip
    {
        public static void Apply(ToolTip tip)
        {
            tip.OwnerDraw = true;
            tip.BackColor = Theme.Surface;
            tip.ForeColor = Theme.Text;
            tip.Popup += delegate (object s, PopupEventArgs e)
            {
                string text = ((ToolTip)s).GetToolTip(e.AssociatedControl);
                if (string.IsNullOrEmpty(text)) text = shown;   // tip.Show(text, …) 로 띄운 말풍선은 GetToolTip 이 비어 있다
                e.ToolTipSize = Measure(text);
            };
            tip.Draw += delegate (object s, DrawToolTipEventArgs e) { Paint(e.Graphics, e.Bounds, e.ToolTipText); };
        }

        public static Size Measure(string text)
        {
            using (var f = TipFont())
            {
                var sz = TextRenderer.MeasureText(text ?? "", f);
                int pad = (int)Math.Round(f.Height * 0.55f);
                return new Size(sz.Width + pad * 2, sz.Height + pad);
            }
        }

        public static void Paint(Graphics g, Rectangle b, string text)
        {
            using (var bg = new SolidBrush(Theme.Surface)) g.FillRectangle(bg, b);
            using (var p = new Pen(Theme.BorderHover)) g.DrawRectangle(p, b.X, b.Y, b.Width - 1, b.Height - 1);
            using (var f = TipFont())
            {
                int pad = (int)Math.Round(f.Height * 0.55f);
                TextRenderer.DrawText(g, text, f, new Rectangle(b.X + pad, b.Y, b.Width - pad, b.Height), Theme.Text,
                                      TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }

        static Font TipFont() { return new Font(Theme.UiFont, 9.5f); }

        static string shown;

        // 글자를 직접 넘겨 띄우는 말풍선 (위젯 단추 아래)
        public static void Show(ToolTip tip, string text, IWin32Window owner, int x, int y, int ms)
        {
            shown = text;
            tip.Show(text, owner, x, y, ms);
        }
    }

    // 단추: 아이콘 + 글자 (글자가 없으면 아이콘만, 아이콘이 없으면 글자만 — 어느 쪽이든 가운데)
    class PillButton : Control
    {
        string glyph;
        readonly Color accent;
        bool hot, pressed;
        ButtonKind kind;

        // 아이콘을 나중에 바꾸기 (화면 모양 단추, V_2.18)
        public string GlyphText { get { return glyph; } set { if (glyph == value) return; glyph = value; Invalidate(); } }

        public PillButton(string glyph, string text, Color accent) : this(glyph, text, accent, ButtonKind.Normal) { }

        public PillButton(string glyph, string text, Color accent, ButtonKind kind)
        {
            this.glyph = glyph; Text = text; this.accent = accent; this.kind = kind;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.Selectable, false);
            Cursor = Cursors.Hand;
        }

        public ButtonKind Kind { get { return kind; } set { kind = value; Invalidate(); } }

        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { pressed = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Prepare(g);
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            float H = Height, u = H / 38f;
            bool live = Enabled, h = hot && live;
            var box = new RectangleF(u * 0.75f, u * 0.75f, Width - 1.5f * u, H - 1.5f * u);
            float radius = 10 * u;

            Color fill, border, ic, tc;
            if (!live)
            {
                fill = kind == ButtonKind.Quiet ? Color.Empty : Theme.Surface;
                border = kind == ButtonKind.Quiet ? Color.Empty : Theme.Border;
                ic = tc = Theme.TextFaint;
            }
            else if (kind == ButtonKind.Primary)
            {
                fill = pressed ? Theme.Mix(accent, Color.Black, 0.18f) : h ? Theme.Mix(accent, Color.White, 0.14f) : accent;
                border = Color.Empty;
                ic = tc = Theme.Bg;
            }
            else if (kind == ButtonKind.Quiet)
            {
                fill = pressed ? Theme.SurfacePressed : h ? Theme.SurfaceHover : Color.Empty;
                border = Color.Empty;
                ic = h ? accent : Theme.TextDim;
                tc = h ? Theme.Text : Theme.TextDim;
            }
            else
            {
                fill = pressed ? Theme.Mix(Theme.Surface, accent, 0.20f) : h ? Theme.Mix(Theme.Surface, accent, 0.10f) : Theme.Surface;
                border = h ? Theme.Mix(Theme.Border, accent, 0.65f) : Theme.Border;
                ic = accent;
                tc = Theme.Text;
            }
            if (fill != Color.Empty) Theme.FillRound(g, box, radius, fill);
            if (border != Color.Empty) Theme.StrokeRound(g, box, radius, border, Math.Max(1f, u));

            var content = pressed && live ? new RectangleF(box.X, box.Y + 0.5f * u, box.Width, box.Height) : box;
            if (string.IsNullOrEmpty(Text)) Theme.DrawGlyph(g, glyph, 16 * u, ic, content);
            else Draw.Label(g, glyph, 14 * u, ic, Text, 13 * u, FontStyle.Bold, tc, content);
        }
    }

    // 체크박스: 둥근 칸 + 글자. 누르거나 Space 로 바꾼다.
    class DarkCheck : Control
    {
        bool isChecked, hot;
        readonly Color accent;
        public event EventHandler CheckedChanged;

        public DarkCheck(string text, bool on, Color accent)
        {
            Text = text; isChecked = on; this.accent = accent;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        public bool Checked
        {
            get { return isChecked; }
            set { if (isChecked == value) return; isChecked = value; Invalidate(); var h = CheckedChanged; if (h != null) h(this, EventArgs.Empty); }
        }

        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnClick(EventArgs e) { if (Enabled) { Focus(); Checked = !Checked; } base.OnClick(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space && Enabled) { Checked = !Checked; e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Prepare(g);
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            float px = Font.Size * g.DpiY / 72f;              // 글자 크기(픽셀)
            float s = Math.Max(14f, px * 1.25f);              // 칸 크기
            float u = s / 20f;
            var box = new RectangleF(1.5f * u, (Height - s) / 2f, s, s);
            bool live = Enabled;
            if (isChecked)
            {
                Theme.FillRound(g, box, 5 * u, live ? (hot ? Theme.Mix(accent, Color.White, 0.14f) : accent) : Theme.Border);
                Draw.Check(g, box, Theme.Bg, Math.Max(1.8f, 2.4f * u));
            }
            else
            {
                Theme.FillRound(g, box, 5 * u, Theme.Inset);
                Theme.StrokeRound(g, box, 5 * u, hot && live ? accent : Theme.BorderHover, Math.Max(1.2f, 1.5f * u));
            }
            if (Focused && ShowFocusCues)
            {
                var ring = RectangleF.Inflate(box, 3 * u, 3 * u);
                Theme.StrokeRound(g, ring, 7 * u, Theme.Mix(Theme.Bg, accent, 0.6f), Math.Max(1f, u));
            }
            var tr = new RectangleF(box.Right + 10 * u, 0, Width - box.Right - 10 * u, Height);
            using (var b = new SolidBrush(live ? Theme.Text : Theme.TextFaint))
            using (var sf = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(Text, Font, b, tr, sf);
        }
    }

    // 여러 개 중 하나 고르기: [ 왼쪽 | 오른쪽 | 사용 안 함 ]
    class Segmented : Control
    {
        readonly string[] items;
        readonly Color accent;
        int selected, hotIndex = -1;
        public event EventHandler SelectedIndexChanged;

        public Segmented(string[] items, int selected, Color accent)
        {
            this.items = items; this.selected = selected; this.accent = accent;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        public int SelectedIndex
        {
            get { return selected; }
            set
            {
                value = Math.Max(0, Math.Min(items.Length - 1, value));
                if (selected == value) return;
                selected = value; Invalidate();
                var h = SelectedIndexChanged; if (h != null) h(this, EventArgs.Empty);
            }
        }

        RectangleF Seg(int i)
        {
            float w = (Width - 6f) / items.Length;
            return new RectangleF(3 + i * w, 3, w, Height - 6);
        }

        int HitTest(Point p)
        {
            for (int i = 0; i < items.Length; i++) if (Seg(i).Contains(p)) return i;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e) { int i = HitTest(e.Location); if (i != hotIndex) { hotIndex = i; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { hotIndex = -1; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { Focus(); int i = HitTest(e.Location); if (i >= 0) SelectedIndex = i; base.OnMouseDown(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left) { SelectedIndex = selected - 1; e.Handled = true; }
            if (e.KeyCode == Keys.Right) { SelectedIndex = selected + 1; e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Prepare(g);
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            float u = Height / 34f;
            var outer = new RectangleF(0.75f, 0.75f, Width - 1.5f, Height - 1.5f);
            Theme.FillRound(g, outer, 9 * u, Theme.Inset);
            Theme.StrokeRound(g, outer, 9 * u, Focused && ShowFocusCues ? Theme.Mix(Theme.Border, accent, 0.6f) : Theme.Border, Math.Max(1f, u));
            for (int i = 0; i < items.Length; i++)
            {
                var r = Seg(i);
                bool sel = i == selected, h = i == hotIndex && !sel;
                if (sel)
                {
                    Theme.FillRound(g, r, 7 * u, Theme.Mix(Theme.Surface, accent, 0.22f));
                    Theme.StrokeRound(g, r, 7 * u, Theme.Mix(Theme.Border, accent, 0.75f), Math.Max(1f, u));
                }
                else if (h) Theme.FillRound(g, r, 7 * u, Theme.SurfaceHover);
                else if (i > 0 && i - 1 != selected)
                    using (var p = new Pen(Theme.Border, Math.Max(1f, u))) g.DrawLine(p, r.X, r.Y + r.Height * 0.25f, r.X, r.Bottom - r.Height * 0.25f);
                Draw.Label(g, null, 0, Color.Empty, items[i], 12.5f * u, sel ? FontStyle.Bold : FontStyle.Regular,
                           sel ? Theme.Text : h ? Theme.Text : Theme.TextDim, r);
            }
        }
    }

    // − 값 + 조절기
    class Stepper : Control
    {
        int value, min, max, step;
        readonly bool wrap;
        readonly Func<int, string> format;
        readonly Color accent;
        int hotPart, downPart;    // -1 = 빼기, 0 = 값, 1 = 더하기
        readonly Timer repeat = new Timer();
        public event EventHandler ValueChanged;

        public Stepper(int value, int min, int max, int step, bool wrap, Func<int, string> format, Color accent)
        {
            this.min = min; this.max = max; this.step = step; this.wrap = wrap; this.format = format; this.accent = accent;
            // 돌아가는 조절기(시각)는 마지막 단계와 한 바퀴 사이 값(예: 23:55)도 그대로 둔다. 누르면 그때 단계에 맞춘다 (V_2.17, Codex 리뷰 #14)
            this.value = wrap && value >= min && value < max + step ? value : Math.Max(min, Math.Min(max, value));
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            repeat.Tick += delegate { repeat.Interval = 60; Nudge(downPart); };
        }

        public int Value
        {
            get { return value; }
            set
            {
                int v = value;
                if (wrap) { int span = max - min + step; v = ((v - min) % span + span) % span + min; }
                else v = Math.Max(min, Math.Min(max, v));
                if (v == this.value) return;
                this.value = v; Invalidate();
                var h = ValueChanged; if (h != null) h(this, EventArgs.Empty);
            }
        }

        void Nudge(int dir)
        {
            if (dir == 0) return;
            // 단계에 맞지 않는 값(예: 07:05 에서 10분 단위)은 먼저 단계에 맞춘다
            int r = ((value - min) % step + step) % step;
            if (r != 0) Value = dir > 0 ? value + (step - r) : value - r;
            else Value = value + dir * step;
        }

        float BtnW { get { return Height; } }

        int PartAt(Point p)
        {
            if (p.X < BtnW) return -1;
            if (p.X > Width - BtnW) return 1;
            return 0;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int p = PartAt(e.Location);
            if (p != hotPart) { hotPart = p; Cursor = p == 0 ? Cursors.Default : Cursors.Hand; Invalidate(); }
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e) { hotPart = 0; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            if (e.Button == MouseButtons.Left)
            {
                downPart = PartAt(e.Location);
                if (downPart != 0) { Nudge(downPart); repeat.Interval = 420; repeat.Start(); }
                Invalidate();
            }
            base.OnMouseDown(e);
        }
        protected override void OnMouseUp(MouseEventArgs e) { repeat.Stop(); downPart = 0; Invalidate(); base.OnMouseUp(e); }
        protected override void OnMouseWheel(MouseEventArgs e) { Nudge(e.Delta > 0 ? 1 : -1); base.OnMouseWheel(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { repeat.Stop(); Invalidate(); base.OnLostFocus(e); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Up) { Nudge(1); e.Handled = true; }
            if (e.KeyCode == Keys.Down) { Nudge(-1); e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Prepare(g);
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            float u = Height / 34f, bw = BtnW;
            var outer = new RectangleF(0.75f, 0.75f, Width - 1.5f, Height - 1.5f);
            bool focus = Focused && ShowFocusCues;
            Theme.FillRound(g, outer, 9 * u, Theme.Inset);
            Theme.StrokeRound(g, outer, 9 * u, focus ? Theme.Mix(Theme.Border, accent, 0.7f) : Theme.Border, Math.Max(1f, u));

            for (int dir = -1; dir <= 1; dir += 2)
            {
                var r = dir < 0 ? new RectangleF(3 * u, 3 * u, bw - 6 * u, Height - 6 * u) : new RectangleF(Width - bw + 3 * u, 3 * u, bw - 6 * u, Height - 6 * u);
                bool can = wrap || (dir < 0 ? value > min : value < max);
                bool h = hotPart == dir && can;
                if (downPart == dir && can) Theme.FillRound(g, r, 7 * u, Theme.Mix(Theme.Surface, accent, 0.22f));
                else if (h) Theme.FillRound(g, r, 7 * u, Theme.SurfaceHover);
                Color c = !can ? Theme.Border : h ? accent : Theme.TextDim;
                float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2, len = 5.5f * u;
                using (var p = new Pen(c, Math.Max(1.6f, 2f * u)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawLine(p, cx - len, cy, cx + len, cy);
                    if (dir > 0) g.DrawLine(p, cx, cy - len, cx, cy + len);
                }
            }
            string t = format != null ? format(value) : value.ToString();
            Theme.DrawText(g, t, Theme.NumberFont, 16 * u, FontStyle.Regular, Theme.Text, new RectangleF(bw, 0, Width - 2 * bw, Height), StringAlignment.Center);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) repeat.Dispose();
            base.Dispose(disposing);
        }
    }
}
