// 깜빡이 화면(UI): 어두운 카드형 단계 선택 창 (전원 / 밝기 / 소리 + 최대 절전)
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Threading;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace SideMonitorSwitch
{
    static class Theme
    {
        // 창 제목의 버전은 SideMonitorSwitch.cs 의 AssemblyVersion 하나에서 만든다: 1.2.0.0 → "깜빡이 V_1.2", 2.0.0.0 → "깜빡이 V_2"
        public static readonly string AppTitle = MakeTitle();

        static string MakeTitle()
        {
            var v = typeof(Theme).Assembly.GetName().Version;
            return "깜빡이 V_" + v.Major + (v.Minor > 0 ? "." + v.Minor : "");
        }

        public static readonly Color Bg = Color.FromArgb(20, 22, 27);
        public static readonly Color Surface = Color.FromArgb(32, 35, 43);
        public static readonly Color SurfaceHover = Color.FromArgb(40, 44, 54);
        public static readonly Color SurfacePressed = Color.FromArgb(27, 30, 37);
        public static readonly Color SurfaceDisabled = Color.FromArgb(25, 27, 33);
        public static readonly Color Border = Color.FromArgb(52, 57, 68);
        public static readonly Color Divider = Color.FromArgb(40, 44, 53);
        public static readonly Color Text = Color.FromArgb(240, 242, 246);
        public static readonly Color TextDim = Color.FromArgb(172, 178, 190);   // 보조 글자: 배경 대비 약 9:1
        public static readonly Color TextFaint = Color.FromArgb(118, 124, 136); // 비활성 글자: 약 4.6:1
        public static readonly Color On = Color.FromArgb(82, 204, 145);
        public static readonly Color Off = Color.FromArgb(244, 112, 112);
        public static readonly Color Idle = Color.FromArgb(128, 134, 146);      // 꺼짐(대기) 상태 점
        public static readonly Color Warn = Color.FromArgb(240, 184, 86);

        // 기능별 강조색
        public static readonly Color Power = Color.FromArgb(122, 162, 247);
        public static readonly Color Light = Color.FromArgb(246, 210, 120);
        public static readonly Color Sound = Color.FromArgb(182, 152, 248);

        public const string UiFont = "Malgun Gothic";
        public const string NumberFont = "Segoe UI Semibold";

        // 상태는 색만으로 구분하지 않고 항상 글자와 함께 쓴다 (초록=켜짐, 회색=꺼짐, 주황=응답 없음)
        public static Color StateColor(int power)
        {
            if (power == 1) return On;
            if (power < 0) return Warn;
            return Idle;
        }

        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Prepare(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        }

        // 창·작업 표시줄 아이콘: 실행 파일 안에 넣은 app.ico (make_icon.ps1 이 만들고 build.ps1 이 넣는다)를 그대로 쓴다.
        // V_1.1 까지는 실행 중에만 그림으로 만들어 붙여서, 작업 표시줄에 고정하면(실행 파일 아이콘을 읽음) 기본 아이콘으로 깨져 보였다.
        public static Icon LoadAppIcon()
        {
            // 1순위: 함께 넣은 app.ico 원본 (모든 크기가 들어 있어 고해상도 화면에서도 선명)
            try
            {
                using (var s = typeof(Theme).Assembly.GetManifestResourceStream("app.ico"))
                    if (s != null) return new Icon(s);
            }
            catch { }
            // 2순위: 실행 파일 아이콘 (32px)
            try
            {
                var icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (icon != null) return icon;
            }
            catch { }
            return SystemIcons.Application;
        }
    }

    // 화면에 보이는 장치 이름은 모두 여기서 만든다 (V_1.1 이름 통일)
    //   왼쪽 모니터 / 노트북 / 오른쪽 모니터  — 전원·밝기·소리·상태 줄 어디서나 같은 이름
    static class Names
    {
        public const string Laptop = "노트북";
        public static string Monitor(int side) { return MonitorControl.SideName(side) + " 모니터"; }
        // 밝기 대상 번호: 1 왼쪽, 2 오른쪽, 3 노트북 (내부 번호. 화면 순서와는 따로)
        public static string Target(int key) { return key == 3 ? Laptop : Monitor(key); }

        // 받침에 맞춰 "로/으로" 를 붙인다: 노트북으로, 왼쪽 모니터로
        public static string Ro(string word)
        {
            if (string.IsNullOrEmpty(word)) return "(으)로";
            char c = word[word.Length - 1];
            if (c < 0xAC00 || c > 0xD7A3) return "(으)로";
            int jong = (c - 0xAC00) % 28;
            return jong == 0 || jong == 8 ? "로" : "으로";   // 받침 없음 또는 ㄹ 받침 → 로
        }
    }

    // 선택 카드
    //   큰 숫자(= 누를 키) / 제목 / 상태 줄(점 + 글자) / 보조 줄(모델명 등)
    //   처리 중에는 숫자 자리에 도는 표시가 나온다.
    class ChoiceCard : Control
    {
        string number = "", caption = "", status = "", detail = "";
        Color accent = Theme.TextDim, statusColor = Theme.TextDim;
        bool statusDot, hover, pressed, busy, blocked;
        float spin;
        readonly Timer flashTimer = new Timer { Interval = 140 };
        readonly Timer spinTimer = new Timer { Interval = 30 };
        // 거부 반응: 좌우로 짧게 흔들기 (카드 너비 대비 비율)
        static readonly float[] ShakeSteps = { -0.05f, 0.05f, -0.035f, 0.035f, -0.018f, 0.018f, 0f };
        readonly Timer shakeTimer = new Timer { Interval = 32 };
        int shakeIndex = -1, shakeOrigin;

        public ChoiceCard()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            Cursor = Cursors.Hand;
            flashTimer.Tick += delegate { flashTimer.Stop(); pressed = false; Invalidate(); };
            spinTimer.Tick += delegate { spin = (spin + 14) % 360; Invalidate(); };
            shakeTimer.Tick += delegate
            {
                shakeIndex++;
                if (shakeIndex >= ShakeSteps.Length) { shakeTimer.Stop(); shakeIndex = -1; Left = shakeOrigin; return; }
                Left = shakeOrigin + (int)Math.Round(Width * ShakeSteps[shakeIndex]);
            };
        }

        public void Set(string number, string caption, string status, Color statusColor, bool statusDot,
                        string detail, Color accent, bool enabled)
        {
            this.number = number; this.caption = caption;
            this.status = status; this.statusColor = statusColor; this.statusDot = statusDot;
            this.detail = detail; this.accent = accent;
            Enabled = enabled;
            Cursor = blocked ? Cursors.No : enabled ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        public bool Busy
        {
            get { return busy; }
            set
            {
                busy = value;
                if (busy) spinTimer.Start(); else spinTimer.Stop();
                Cursor = busy ? Cursors.WaitCursor : blocked ? Cursors.No : (Enabled ? Cursors.Hand : Cursors.Default);
                Invalidate();
            }
        }

        // 이미 그 상태라 실행할 수 없는 카드: 누를 수는 있지만 거부 반응(흔들림 + 안내)만 한다
        public bool Blocked
        {
            get { return blocked; }
            set
            {
                if (blocked == value) return;
                blocked = value;
                Cursor = blocked ? Cursors.No : (Enabled ? Cursors.Hand : Cursors.Default);
                Invalidate();
            }
        }

        public void Shake()
        {
            if (shakeIndex < 0) shakeOrigin = Left;
            shakeIndex = -1;
            shakeTimer.Stop();
            shakeTimer.Start();
        }

        // 키보드로 골랐을 때도 눌린 느낌을 잠깐 보여준다
        public void Flash()
        {
            pressed = true;
            Invalidate();
            flashTimer.Stop();
            flashTimer.Start();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { flashTimer.Dispose(); spinTimer.Dispose(); shakeTimer.Dispose(); }
            base.Dispose(disposing);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Prepare(g);
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);

            bool live = Enabled || busy;
            bool active = busy || (Enabled && (hover || pressed));
            bool dim = blocked && !busy;   // 거부 카드: 숫자 흐리게, 가리키면 주황 테두리
            Color fill = !live ? Theme.SurfaceDisabled
                       : pressed ? Theme.SurfacePressed
                       : (hover || busy) ? Theme.SurfaceHover
                       : Theme.Surface;
            Color border = active ? (dim ? Theme.Warn : accent) : Theme.Border;
            float H = Height, W = Width;
            float stroke = Math.Max(1f, H / (active ? 90f : 150f));

            var r = new RectangleF(stroke / 2, stroke / 2, W - stroke, H - stroke);
            using (var path = Theme.RoundRect(r, H * 0.075f))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                using (var p = new Pen(border, stroke)) g.DrawPath(p, path);
            }

            var numArea = new RectangleF(0, H * 0.05f, W, H * 0.38f);
            if (busy) DrawSpinner(g, numArea, H);

            using (var fNum = new Font(Theme.NumberFont, H * 0.26f, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var fCap = FitFont(g, caption, H * 0.112f, H * 0.075f, W - H * 0.12f))
            using (var fStatus = new Font(Theme.UiFont, H * 0.08f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var fDetail = new Font(Theme.UiFont, H * 0.068f, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var center = new StringFormat())
            {
                center.Alignment = StringAlignment.Center;
                center.LineAlignment = StringAlignment.Center;
                center.FormatFlags = StringFormatFlags.NoWrap;
                center.Trimming = StringTrimming.EllipsisCharacter;

                if (!busy)
                    using (var b = new SolidBrush(live && !dim ? accent : Theme.TextFaint))
                        g.DrawString(number, fNum, b, numArea, center);
                using (var b = new SolidBrush(live ? Theme.Text : Theme.TextFaint))
                    g.DrawString(caption, fCap, b, new RectangleF(0, H * 0.44f, W, H * 0.17f), center);

                float padX = H * 0.06f;
                if (!string.IsNullOrEmpty(status))
                    DrawDotLine(g, fStatus, status, live ? statusColor : Theme.TextFaint,
                                statusDot ? (live ? statusColor : Theme.TextFaint) : Color.Empty,
                                new RectangleF(padX, H * 0.62f, W - padX * 2, H * 0.12f));
                if (!string.IsNullOrEmpty(detail))
                    using (var b = new SolidBrush(live ? Theme.TextDim : Theme.TextFaint))
                        g.DrawString(detail, fDetail, b, new RectangleF(padX, H * 0.75f, W - padX * 2, H * 0.12f), center);
            }
        }

        // 제목이 카드 너비를 넘으면 글자를 줄여서 맞춘다 (장치 이름처럼 긴 제목용). 최소 크기 아래로는 말줄임.
        static Font FitFont(Graphics g, string text, float size, float minSize, float width)
        {
            var f = new Font(Theme.UiFont, size, FontStyle.Bold, GraphicsUnit.Pixel);
            float w = g.MeasureString(text ?? "", f, PointF.Empty, StringFormat.GenericTypographic).Width;
            if (w <= width || w <= 0) return f;
            float fitted = Math.Max(minSize, size * width / w * 0.97f);
            f.Dispose();
            return new Font(Theme.UiFont, fitted, FontStyle.Bold, GraphicsUnit.Pixel);
        }

        void DrawSpinner(Graphics g, RectangleF area, float H)
        {
            float d = H * 0.17f;
            var box = new RectangleF(area.X + (area.Width - d) / 2, area.Y + (area.Height - d) / 2, d, d);
            float w = Math.Max(2f, H * 0.022f);
            using (var track = new Pen(Theme.Border, w))
                g.DrawEllipse(track, box);
            using (var arc = new Pen(accent, w) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawArc(arc, box, spin, 100);
        }

        // 점(있으면) + 글자를 가운데 정렬로 그린다
        static void DrawDotLine(Graphics g, Font font, string text, Color color, Color dotColor, RectangleF area)
        {
            var fmt = StringFormat.GenericTypographic;
            bool hasDot = !dotColor.IsEmpty;
            float dot = hasDot ? font.Height * 0.45f : 0;
            float gap = hasDot ? font.Height * 0.35f : 0;
            float textW = Math.Min(g.MeasureString(text, font, PointF.Empty, fmt).Width, area.Width - dot - gap);
            float x = area.X + (area.Width - (dot + gap + textW)) / 2;
            float cy = area.Y + area.Height / 2;

            if (hasDot)
                using (var b = new SolidBrush(dotColor))
                    g.FillEllipse(b, x, cy - dot / 2, dot, dot);

            using (var b = new SolidBrush(color))
            using (var f = new StringFormat(fmt))
            {
                f.LineAlignment = StringAlignment.Center;
                f.Trimming = StringTrimming.EllipsisCharacter;
                f.FormatFlags |= StringFormatFlags.NoWrap;
                g.DrawString(text, font, b, new RectangleF(x + dot + gap, area.Y, textW + 2, area.Height), f);
            }
        }
    }

    // 고급 설정의 드래그 막대: 왼쪽 위 제목, 오른쪽 위 큰 숫자, 아래 막대
    class LevelSlider : Control
    {
        string title = "";
        int value, max = 100;
        Color accent = Theme.Light;
        bool dragging;
        public event Action<int> ValueChanging;

        public LevelSlider()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Cursor = Cursors.Hand;
        }

        public void Set(string title, int value, int max, Color accent)
        {
            this.title = title; this.max = Math.Max(1, max); this.accent = accent;
            this.value = Math.Max(0, Math.Min(this.max, value));
            Invalidate();
        }

        public int Value
        {
            get { return value; }
            set { this.value = Math.Max(0, Math.Min(max, value)); Invalidate(); }
        }

        float Pad { get { return Height * 0.2f; } }
        float X0 { get { return Pad + Height * 0.06f; } }
        float X1 { get { return Width - Pad - Height * 0.06f; } }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Prepare(g);
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            float H = Height, W = Width;

            using (var path = Theme.RoundRect(new RectangleF(0.5f, 0.5f, W - 1, H - 1), H * 0.12f))
            {
                using (var b = new SolidBrush(Theme.Surface)) g.FillPath(b, path);
                using (var p = new Pen(Focused ? accent : Theme.Border, 1)) g.DrawPath(p, path);
            }

            using (var fTitle = new Font(Theme.UiFont, H * 0.15f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var fValue = new Font(Theme.NumberFont, H * 0.32f, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var left = new StringFormat { LineAlignment = StringAlignment.Center })
            using (var right = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
            {
                using (var b = new SolidBrush(Theme.TextDim))
                    g.DrawString(title, fTitle, b, new RectangleF(Pad, H * 0.06f, W / 2, H * 0.44f), left);
                using (var b = new SolidBrush(Theme.Text))
                    g.DrawString(value.ToString(), fValue, b, new RectangleF(W / 2, H * 0.02f, W / 2 - Pad, H * 0.5f), right);
            }

            float y = H * 0.72f, th = Math.Max(4f, H * 0.075f);
            float x0 = X0, x1 = X1, pos = x0 + (x1 - x0) * value / max;
            using (var path = Theme.RoundRect(new RectangleF(x0, y - th / 2, x1 - x0, th), th / 2))
            using (var b = new SolidBrush(Theme.Border)) g.FillPath(b, path);
            if (pos - x0 > 1)
                using (var path = Theme.RoundRect(new RectangleF(x0, y - th / 2, pos - x0, th), th / 2))
                using (var b = new SolidBrush(accent)) g.FillPath(b, path);
            float d = H * 0.2f;
            using (var b = new SolidBrush(Theme.Text)) g.FillEllipse(b, pos - d / 2, y - d / 2, d, d);
            using (var p = new Pen(accent, Math.Max(2f, H * 0.03f))) g.DrawEllipse(p, pos - d / 2, y - d / 2, d, d);
        }

        void SetFromX(int x)
        {
            float t = (x - X0) / Math.Max(1f, X1 - X0);
            int v = (int)Math.Round(Math.Max(0, Math.Min(1, t)) * max);
            Change(v);
        }

        void Change(int v)
        {
            v = Math.Max(0, Math.Min(max, v));
            if (v == value) return;
            value = v;
            Invalidate();
            if (ValueChanging != null) ValueChanging(v);
        }

        protected override void OnMouseDown(MouseEventArgs e) { Focus(); dragging = true; Capture = true; SetFromX(e.X); base.OnMouseDown(e); }
        protected override void OnMouseMove(MouseEventArgs e) { if (dragging) SetFromX(e.X); base.OnMouseMove(e); }
        protected override void OnMouseUp(MouseEventArgs e) { dragging = false; Capture = false; base.OnMouseUp(e); }
        protected override void OnMouseWheel(MouseEventArgs e) { Change(value + (e.Delta > 0 ? 1 : -1)); base.OnMouseWheel(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    }

    // 아래쪽 상태 표시: ● 왼쪽  켜짐   (상태 글자도 상태색)
    class StatusChip : Control
    {
        string title = "", state = "";
        Color color = Theme.TextFaint;
        readonly bool alignRight;

        public StatusChip(bool alignRight)
        {
            this.alignRight = alignRight;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
        }

        public void Set(string title, string state, Color color)
        {
            this.title = title; this.state = state; this.color = color;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Prepare(g);
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);

            using (var fTitle = new Font(Theme.UiFont, 10.5f, FontStyle.Bold))
            using (var fState = new Font(Theme.UiFont, 10.5f, FontStyle.Regular))
            using (var fmt = new StringFormat(StringFormat.GenericTypographic))
            {
                fmt.LineAlignment = StringAlignment.Center;
                fmt.FormatFlags |= StringFormatFlags.NoWrap;
                float d = fState.Height * 0.42f;
                float gap = fState.Height * 0.42f;
                float wTitle = g.MeasureString(title, fTitle, PointF.Empty, fmt).Width;
                float wState = g.MeasureString(state, fState, PointF.Empty, fmt).Width;
                float total = d + gap + wTitle + gap + wState;
                float x = alignRight ? Width - total - 1 : 1;
                float cy = Height / 2f;

                using (var b = new SolidBrush(color)) g.FillEllipse(b, x, cy - d / 2, d, d);
                x += d + gap;
                using (var b = new SolidBrush(Theme.Text))
                    g.DrawString(title, fTitle, b, new RectangleF(x, 0, wTitle + 2, Height), fmt);
                x += wTitle + gap;
                Color stateText = color == Theme.Idle || color == Theme.TextFaint ? Theme.TextDim : color;
                using (var b = new SolidBrush(stateText))
                    g.DrawString(state, fState, b, new RectangleF(x, 0, wState + 2, Height), fmt);
            }
        }
    }

    // 밝기·음량처럼 0~100 값을 가진 대상 하나 (읽기/쓰기 방법과 3단계 값)
    class LevelTarget
    {
        public string Title;           // "왼쪽 모니터 밝기"
        public string Kind;            // "밝기" / "음량"
        public Color Accent;
        public int[] Presets;          // 3단계 값
        public string[] PresetNames;   // 낮게/보통/밝게
        public Func<int> Read;         // 백그라운드에서 호출
        public Func<int, bool> Write;  // 백그라운드에서 호출
        public Func<int> Current;      // 화면이 알고 있는 마지막 값 (UI 스레드)
        public Action<int> Store;      // 새 값을 화면 쪽 기록에 반영 (UI 스레드)
        // 이 대상에 쓸 값 / 이미 쓴 값 (MainForm.levelLock 으로 보호). 대상마다 따로 둔다 (V_1.5:
        // 예전에는 모든 대상이 함께 써서, 쓰는 중에 대상을 바꾸면 새 값이 이전 모니터에 들어갔다 — Codex 검토 1번)
        public int Pending, Written;
    }

    enum Screen { Mode, PowerAction, PowerSide, BrightTarget, BrightLevel, SoundKind, VolumeLevel, Output, Advanced, Scene }

    partial class MainForm : Form
    {
        static readonly int[] BrightPresets = { 20, 50, 80 };
        static readonly string[] BrightNames = { "낮게", "보통", "밝게" };
        static readonly int[] VolumePresets = { 10, 30, 60 };
        static readonly string[] VolumeNames = { "작게", "보통", "크게" };
        // 밝기 화면의 카드 순서 → 대상 번호 (왼쪽 · 노트북 · 오른쪽, 실제 책상 배치와 같은 순서)
        static readonly int[] BrightOrder = { 1, 3, 2 };

        readonly float scale;
        Screen screen = Screen.Mode, advancedFrom = Screen.BrightLevel;
        bool turnOn, busy, refreshing, loaded;

        // 마지막으로 읽은 상태
        Dictionary<int, SideMonitor> sides = new Dictionary<int, SideMonitor>();
        Dictionary<int, int> powers = new Dictionary<int, int>();
        Dictionary<int, int> brights = new Dictionary<int, int>();   // 1 왼쪽, 2 오른쪽, 3 노트북
        int volume = -1;
        bool muted;
        List<AudioDevice> outputs = new List<AudioDevice>();

        // 밝기·음량 쓰기: 연속으로 눌러도 마지막 값만 쓰도록 "원하는 값"을 따로 둔다
        LevelTarget level;
        int shownLevel, stepSize = 10;
        bool writing;
        readonly object levelLock = new object();

        readonly Label lblStep, lblQuestion, lblMessage, lblBack, lblHome, lblAdvanced, lblMute;
        readonly ChoiceCard[] cards = new ChoiceCard[3];
        readonly StatusChip chipLeft, chipRight;
        readonly Timer messageTimer = new Timer { Interval = 5000 };

        // 고급 설정
        readonly LevelSlider slider;
        readonly TextBox txtValue, txtStep;
        readonly Button btnApply, btnMinus, btnPlus, btnHibernate, btnScene;
        SceneState sceneSaved;   // 장면 화면에 보여 줄 마지막 저장 (장면 화면을 열 때·장면을 실행한 뒤 다시 읽는다)
        readonly Label lblValueCap, lblStepCap;
        readonly List<Control> advancedControls = new List<Control>();

        public MainForm()
        {
            using (var g = CreateGraphics()) scale = g.DpiX / 96f;

            Text = Theme.AppTitle;
            Icon = Theme.LoadAppIcon();
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = new Font(Theme.UiFont, 10f);
            ClientSize = new Size(S(470), S(376));
            KeyPreview = true;
            DoubleBuffered = true;

            // 위쪽 줄: 왼쪽 = 뒤로, 오른쪽 = "n / 3 단계 이름" + 진행 막대 (막대는 OnPaint 에서 그린다)
            lblBack = AddLink("←  뒤로", 14, 13, 90, 28, delegate { GoBack(); });
            lblBack.TextAlign = ContentAlignment.MiddleLeft;
            // 처음으로 (V_1.11): 2단계 이상 들어간 화면에서 한 번에 첫 화면으로. Home 키와 같다
            lblHome = AddLink("⌂  처음", 104, 13, 84, 28, delegate { GoHome(); });
            lblHome.TextAlign = ContentAlignment.MiddleLeft;
            lblStep = AddLabel("", 10f, FontStyle.Regular, Theme.TextDim, 196, 15, 166, 24, ContentAlignment.MiddleRight);
            lblQuestion = AddLabel("", 17f, FontStyle.Bold, Theme.Text, 17, 42, 436, 44, ContentAlignment.MiddleLeft);

            for (int i = 0; i < 3; i++)
            {
                int n = i + 1;
                cards[i] = new ChoiceCard();
                cards[i].Click += delegate { Choose(n, false); };
                Controls.Add(cards[i]);
            }

            lblMessage = AddLabel("", 10f, FontStyle.Regular, Theme.TextDim, 20, 286, 430, 28, ContentAlignment.MiddleCenter);
            lblMute = AddLink("음소거", 186, 286, 144, 28, delegate { ToggleMute(); });
            lblAdvanced = AddLink("고급 설정  ›", 340, 286, 110, 28, delegate { if (screen == Screen.Output) NextOutputPage(); else OpenAdvanced(); });
            // 첫 화면 전용: 누르면 바로 최대 절전 모드 (확인 없이 한 번에)
            btnHibernate = AddButton("최대 절전 모드", 316, 284, 134, 32, 10f, delegate { Hibernate(); });
            btnHibernate.ForeColor = Theme.Power;
            // 첫 화면 전용: 장면 (작업 시작 · 퇴근) — 4 키와 같다 (V_1.7)
            btnScene = AddButton("장면  (4)", 222, 284, 86, 32, 10f, delegate { OpenScene(); });
            btnScene.ForeColor = Theme.On;
            lblMessage.AutoEllipsis = true;   // 아래 줄이 좁아도 글자가 잘리지 않고 … 로 끝나게

            chipLeft = new StatusChip(false) { Bounds = R(20, 332, 210, 32) };
            chipRight = new StatusChip(true) { Bounds = R(240, 332, 210, 32) };
            chipLeft.Set(Names.Monitor(1), "확인 중…", Theme.TextFaint);
            chipRight.Set(Names.Monitor(2), "확인 중…", Theme.TextFaint);
            Controls.Add(chipLeft);
            Controls.Add(chipRight);

            // ---- 고급 설정 컨트롤 ----
            slider = new LevelSlider { Bounds = R(20, 100, 430, 98) };
            slider.ValueChanging += delegate (int v) { SetLevel(v); };
            lblValueCap = AddLabel("값", 10f, FontStyle.Regular, Theme.TextDim, 20, 214, 30, 40, ContentAlignment.MiddleLeft);
            txtValue = AddTextBox(52, 218, 72);
            txtValue.KeyDown += delegate (object s, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ApplyTypedValue(); } };
            btnApply = AddButton("적용", 130, 214, 60, 40, 10f, delegate { ApplyTypedValue(); });
            btnMinus = AddButton("−", 256, 214, 46, 40, 15f, delegate { Nudge(-1); });
            lblStepCap = AddLabel("단위", 10f, FontStyle.Regular, Theme.TextDim, 306, 214, 40, 40, ContentAlignment.MiddleCenter);
            txtStep = AddTextBox(348, 218, 50);
            txtStep.Text = stepSize.ToString();
            txtStep.KeyDown += delegate (object s, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ApplyStep(); slider.Focus(); } };
            txtStep.Leave += delegate { ApplyStep(); };
            btnPlus = AddButton("+", 404, 214, 46, 40, 15f, delegate { Nudge(+1); });
            Controls.Add(slider);
            advancedControls.AddRange(new Control[] { slider, lblValueCap, txtValue, btnApply, btnMinus, lblStepCap, txtStep, btnPlus });

            messageTimer.Tick += delegate { messageTimer.Stop(); if (!busy) ShowHint(); };

            ShowScreen(Screen.Mode);
            Activated += delegate { RefreshAll(); };
        }

        // ================= 화면 구성 도우미 =================

        int S(float v) { return (int)Math.Round(v * scale); }
        Rectangle R(int x, int y, int w, int h) { return new Rectangle(S(x), S(y), S(w), S(h)); }

        Label AddLabel(string text, float size, FontStyle style, Color color, int x, int y, int w, int h, ContentAlignment align)
        {
            var l = new Label
            {
                Text = text,
                Font = new Font(Theme.UiFont, size, style),
                ForeColor = color,
                BackColor = Color.Transparent,
                AutoSize = false,
                Bounds = R(x, y, w, h),
                TextAlign = align,
                UseMnemonic = false
            };
            Controls.Add(l);
            return l;
        }

        Label AddLink(string text, int x, int y, int w, int h, EventHandler click)
        {
            var l = AddLabel(text, 10f, FontStyle.Regular, Theme.TextDim, x, y, w, h, ContentAlignment.MiddleRight);
            l.Cursor = Cursors.Hand;
            l.MouseEnter += delegate { l.ForeColor = Theme.Text; };
            l.MouseLeave += delegate { l.ForeColor = Theme.TextDim; };
            l.Click += click;
            return l;
        }

        TextBox AddTextBox(int x, int y, int w)
        {
            var t = new TextBox
            {
                Font = new Font(Theme.NumberFont, 12f),
                BackColor = Theme.Surface,
                ForeColor = Theme.Text,
                BorderStyle = BorderStyle.FixedSingle,
                TextAlign = HorizontalAlignment.Center,
                MaxLength = 3,
                Location = new Point(S(x), S(y)),
                Width = S(w)
            };
            t.KeyPress += delegate (object s, KeyPressEventArgs e) { if (!char.IsDigit(e.KeyChar) && !char.IsControl(e.KeyChar)) e.Handled = true; };
            Controls.Add(t);
            return t;
        }

        Button AddButton(string text, int x, int y, int w, int h, float size, EventHandler click)
        {
            var b = new Button
            {
                Text = text,
                Font = new Font(Theme.UiFont, size, FontStyle.Bold),
                ForeColor = Theme.Text,
                BackColor = Theme.Surface,
                FlatStyle = FlatStyle.Flat,
                Bounds = R(x, y, w, h),
                Cursor = Cursors.Hand,
                TabStop = false,
                UseMnemonic = false
            };
            b.FlatAppearance.BorderColor = Theme.Border;
            b.FlatAppearance.MouseOverBackColor = Theme.SurfaceHover;
            b.FlatAppearance.MouseDownBackColor = Theme.SurfacePressed;
            b.Click += click;
            Controls.Add(b);
            return b;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { int dark = 1; Native.DwmSetWindowAttribute(Handle, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int)); }
            catch { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) messageTimer.Dispose();
            base.Dispose(disposing);
        }

        // ================= 그리기 =================

        int StepIndex
        {
            get
            {
                switch (screen)
                {
                    case Screen.Mode: return 0;
                    case Screen.PowerAction: case Screen.BrightTarget: case Screen.SoundKind: return 1;
                    default: return 2;
                }
            }
        }

        Color FlowColor
        {
            get
            {
                switch (screen)
                {
                    case Screen.Mode: return Theme.Text;
                    case Screen.PowerAction: return Theme.Power;
                    case Screen.PowerSide: return turnOn ? Theme.On : Theme.Off;
                    case Screen.BrightTarget: case Screen.BrightLevel: return Theme.Light;
                    case Screen.Advanced: return level != null ? level.Accent : Theme.Text;
                    case Screen.Scene: return Theme.On;
                    default: return Theme.Sound;
                }
            }
        }

        // 단계 진행 막대 3칸 + 상태 줄 위 구분선
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            Theme.Prepare(g);

            float segW = S(22), segH = S(4), gap = S(6), x = S(372), y = S(27) - segH / 2;   // 372 + 22·3 + 6·2 = 450 (오른쪽 여백 20)
            for (int i = 0; i < 3; i++)
            {
                Color c = i <= StepIndex ? FlowColor : Theme.Border;
                using (var path = Theme.RoundRect(new RectangleF(x + i * (segW + gap), y, segW, segH), segH / 2))
                using (var b = new SolidBrush(c))
                    g.FillPath(b, path);
            }

            using (var p = new Pen(Theme.Divider, Math.Max(1, S(1))))
                g.DrawLine(p, S(20), S(322), ClientSize.Width - S(20), S(322));
        }

        // ================= 키보드 =================

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { GoBack(); return true; }
            if (ActiveControl is TextBox) return base.ProcessCmdKey(ref msg, keyData);   // 숫자 입력 중에는 글자로
            if (keyData == Keys.Home) { GoHome(); return true; }

            if (screen == Screen.Advanced)
            {
                switch (keyData)
                {
                    case Keys.D1: case Keys.NumPad1: case Keys.Left: case Keys.Down: Nudge(-1); return true;
                    case Keys.D2: case Keys.NumPad2: case Keys.Right: case Keys.Up: Nudge(+1); return true;
                    case Keys.Back: GoBack(); return true;
                }
                return base.ProcessCmdKey(ref msg, keyData);
            }

            switch (keyData)
            {
                case Keys.D1: case Keys.NumPad1: Choose(1, true); return true;
                case Keys.D2: case Keys.NumPad2: Choose(2, true); return true;
                case Keys.D3: case Keys.NumPad3: Choose(3, true); return true;
                case Keys.D0: case Keys.NumPad0: if (IsLevelScreen) OpenAdvanced(); else if (screen == Screen.Output) NextOutputPage(); return true;
                case Keys.D4: case Keys.NumPad4: if (screen == Screen.Mode) OpenScene(); return true;
                case Keys.M: if (screen == Screen.VolumeLevel) ToggleMute(); return true;
                case Keys.Back: GoBack(); return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        bool IsLevelScreen { get { return screen == Screen.BrightLevel || screen == Screen.VolumeLevel; } }

        void GoBack()
        {
            if (busy) return;
            switch (screen)
            {
                case Screen.PowerAction: case Screen.BrightTarget: case Screen.SoundKind: case Screen.Scene: ShowScreen(Screen.Mode); break;
                case Screen.PowerSide: ShowScreen(Screen.PowerAction); break;
                case Screen.BrightLevel: ShowScreen(Screen.BrightTarget); break;
                case Screen.VolumeLevel: case Screen.Output: ShowScreen(Screen.SoundKind); break;
                case Screen.Advanced: ShowScreen(advancedFrom); break;
            }
        }

        // 2단계 이상 깊은 화면 (밝기 단계 · 음량 단계 · 출력 장치 · 고급 · 모니터 고르기). 1단계 화면은 뒤로 = 처음이라 처음 단추를 숨긴다
        bool IsDeepScreen { get { return screen != Screen.Mode && screen != Screen.Scene && StepIndex >= 2; } }

        void GoHome()
        {
            if (busy || screen == Screen.Mode) return;
            ShowScreen(Screen.Mode);
        }

        // ================= 화면 전환 =================

        void ShowScreen(Screen s)
        {
            screen = s;
            if (s != Screen.Advanced) ActiveControl = null;
            Render();
            ShowHint();
            Invalidate(new Rectangle(0, 0, ClientSize.Width, S(42)));
        }

        string Hint
        {
            get
            {
                switch (screen)
                {
                    case Screen.Mode: return "1 · 2 · 3 선택  ·  4 장면";
                    case Screen.PowerAction: case Screen.PowerSide: case Screen.SoundKind: case Screen.Scene:
                        return "숫자 키 1 · 2 로 선택  ·  Esc 로 뒤로";
                    case Screen.Output:
                        if (OutputPages > 1) return "1 · 2 · 3 선택  ·  0 다른 장치  ·  Esc 뒤로";
                        return "숫자 키 1 · 2 · 3 으로 선택  ·  Esc 로 뒤로";
                    case Screen.BrightTarget: return "숫자 키 1 · 2 · 3 으로 선택  ·  Esc 로 뒤로";
                    case Screen.BrightLevel: return "1 · 2 · 3 단계   ·   0 고급";
                    case Screen.VolumeLevel: return "1 · 2 · 3 단계  ·  0 고급";
                    case Screen.Advanced: return "1 · ← 내리기   2 · → 올리기   ·   막대를 끌어도 돼요   ·   Esc 뒤로";
                }
                return "";
            }
        }

        void ShowHint()
        {
            if (!messageTimer.Enabled) { lblMessage.Text = Hint; lblMessage.ForeColor = Theme.TextDim; }
        }

        void ShowMessage(string text, Color color, bool autoClear)
        {
            lblMessage.Text = text;
            lblMessage.ForeColor = color;
            messageTimer.Stop();
            if (autoClear) messageTimer.Start();
        }

        // 카드 개수에 맞게 가로로 나눈다
        void ArrangeCards(int n)
        {
            int total = 430, gap = 12, w = n > 0 ? (total - gap * (n - 1)) / n : 0;
            for (int i = 0; i < 3; i++)
            {
                cards[i].Visible = i < n;
                if (i < n) cards[i].Bounds = R(20 + i * (w + gap), 100, w, 178);
            }
        }

        // 지금 화면에 맞게 글자·카드·컨트롤을 다시 채운다 (상태가 새로 들어올 때도 호출)
        void Render()
        {
            bool adv = screen == Screen.Advanced;
            foreach (var c in advancedControls) c.Visible = adv;
            lblBack.Visible = screen != Screen.Mode && !busy;
            lblHome.Visible = IsDeepScreen && !busy;
            bool morePages = screen == Screen.Output && OutputPages > 1;
            lblAdvanced.Visible = IsLevelScreen || morePages;
            lblAdvanced.Text = morePages ? "다른 장치  ›" : "고급 설정  ›";
            lblMute.Visible = screen == Screen.VolumeLevel;
            lblMute.Text = muted ? "음소거 끄기 (M)" : "음소거 (M)";
            if (screen != Screen.PowerAction && screen != Screen.PowerSide)
                foreach (var c in cards) c.Blocked = false;
            btnHibernate.Visible = screen == Screen.Mode;
            btnHibernate.Enabled = !busy;
            btnScene.Visible = screen == Screen.Mode;
            btnScene.Enabled = !busy;

            bool links = IsLevelScreen || screen == Screen.Mode || morePages;
            lblMessage.Bounds = !links ? R(20, 286, 430, 28)
                              : R(20, 286, screen == Screen.VolumeLevel ? 166 : screen == Screen.Mode ? 196 : 310, 28);
            lblMessage.TextAlign = links ? ContentAlignment.MiddleLeft : ContentAlignment.MiddleCenter;

            switch (screen)
            {
                case Screen.Mode: RenderMode(); break;
                case Screen.PowerAction: RenderPowerAction(); break;
                case Screen.PowerSide: RenderPowerSide(); break;
                case Screen.BrightTarget: RenderBrightTarget(); break;
                case Screen.SoundKind: RenderSoundKind(); break;
                case Screen.Output: RenderOutput(); break;
                case Screen.BrightLevel: case Screen.VolumeLevel: RenderLevel(); break;
                case Screen.Advanced: RenderAdvanced(); break;
                case Screen.Scene: RenderScene(); break;
            }
        }

        void RenderMode()
        {
            lblStep.Text = "1 / 3   기능";
            lblQuestion.Text = "무엇을 할까요?";
            ArrangeCards(3);

            string power = "확인 중…";
            if (loaded)
            {
                int on = 0, off = 0;
                foreach (var kv in powers) { if (kv.Value == 1) on++; else if (kv.Value > 1) off++; }
                power = sides.Count == 0 ? "모니터 없음" : "켜짐 " + on + " · 꺼짐 " + off;
            }
            string sound = !loaded ? "확인 중…" : volume < 0 ? "응답 없음" : muted ? "음소거" : "음량 " + volume;

            cards[0].Set("1", "전원", "켜기 · 끄기", Theme.TextDim, false, power, Theme.Power, !busy);
            cards[1].Set("2", "밝기", "3단계 · 고급", Theme.TextDim, false, "화면 " + (sides.Count + (brights.ContainsKey(3) ? 1 : 0)) + "개", Theme.Light, !busy);
            cards[2].Set("3", "소리", sound, Theme.TextDim, false, loaded ? "출력: " + DefaultOutputShort() : "", Theme.Sound, !busy);
        }

        void RenderPowerAction()
        {
            lblStep.Text = "2 / 3   전원";
            lblQuestion.Text = "켤까요, 끌까요?";
            ArrangeCards(2);
            cards[0].Set("1", "켜기", PowerSummary(false), Theme.TextDim, false, PowerSummarySides(false), Theme.On, !busy);
            cards[1].Set("2", "끄기", PowerSummary(true), Theme.TextDim, false, PowerSummarySides(true), Theme.Off, !busy);
            cards[0].Blocked = NothingToDo(true);
            cards[1].Blocked = NothingToDo(false);
        }

        void RenderPowerSide()
        {
            lblStep.Text = "3 / 3   모니터";
            lblQuestion.Text = turnOn ? "어느 모니터를 켤까요?" : "어느 모니터를 끌까요?";
            ArrangeCards(2);
            Color accent = turnOn ? Theme.On : Theme.Off;
            for (int side = 1; side <= 2; side++)
            {
                var card = cards[side - 1];
                if (card.Busy) continue;
                SideMonitor m;
                if (!sides.TryGetValue(side, out m))
                {
                    card.Set(side.ToString(), Names.Monitor(side), loaded ? "연결 안 됨" : "확인 중…", Theme.TextFaint, false, "", accent, false);
                    card.Blocked = false;
                    continue;
                }
                int p;
                if (!powers.TryGetValue(side, out p)) { card.Set(side.ToString(), Names.Monitor(side), "확인 중…", Theme.TextDim, false, m.Model, accent, !busy); card.Blocked = false; continue; }
                string state = MonitorControl.PowerText(p);
                if (p == 1 && turnOn) state = "이미 켜져 있음";
                else if (p > 1 && !turnOn) state = "이미 꺼져 있음";
                card.Set(side.ToString(), Names.Monitor(side), state, Theme.StateColor(p), true, m.Model, accent, !busy);
                card.Blocked = MonitorControl.AlreadyInState(p, turnOn);
            }
        }

        void RenderBrightTarget()
        {
            lblStep.Text = "2 / 3   화면";
            lblQuestion.Text = "어느 화면 밝기를 바꿀까요?";
            ArrangeCards(3);
            for (int i = 0; i < 3; i++)
            {
                int key = BrightOrder[i];          // 카드 1 왼쪽, 2 노트북, 3 오른쪽
                string num = (i + 1).ToString();
                string caption = Names.Target(key);
                string detail = key == 3 ? "내장 화면" : (sides.ContainsKey(key) ? sides[key].Model : "");
                int b;
                bool known = brights.TryGetValue(key, out b);
                bool present = key == 3 ? known : sides.ContainsKey(key);
                if (!loaded) cards[i].Set(num, caption, "확인 중…", Theme.TextDim, false, detail, Theme.Light, false);
                else if (!present) cards[i].Set(num, caption, "연결 안 됨", Theme.TextFaint, false, detail, Theme.Light, false);
                else if (!known || b < 0) cards[i].Set(num, caption, "응답 없음", Theme.Warn, false, detail, Theme.Light, false);
                else cards[i].Set(num, caption, "밝기 " + b, Theme.Text, false, detail, Theme.Light, !busy);
            }
        }

        void RenderSoundKind()
        {
            lblStep.Text = "2 / 3   소리";
            lblQuestion.Text = "무엇을 바꿀까요?";
            ArrangeCards(2);
            string vol = volume < 0 ? "응답 없음" : muted ? "음소거 · " + volume : "지금 " + volume;
            cards[0].Set("1", "음량", vol, Theme.TextDim, false, DefaultOutputShort(), Theme.Sound, !busy && volume >= 0);
            cards[1].Set("2", "출력 장치", DefaultOutputShort(), Theme.TextDim, false, "장치 " + outputs.Count + "개", Theme.Sound, !busy && outputs.Count > 0);
        }

        // 출력 장치가 3개보다 많으면 3개씩 나눠 보여 준다 (0 키 / '다른 장치 ›'). V_1.4 까지는 네 번째부터 고를 수 없었다 (Codex 검토 4번)
        int outputPage;
        int OutputPages { get { return Math.Max(1, (outputs.Count + 2) / 3); } }
        List<AudioDevice> PageOutputs()
        {
            if (outputPage >= OutputPages) outputPage = 0;
            int start = outputPage * 3;
            return outputs.GetRange(start, Math.Min(3, Math.Max(0, outputs.Count - start)));
        }
        void NextOutputPage()
        {
            if (busy || OutputPages < 2) return;
            outputPage = (outputPage + 1) % OutputPages;
            Render();
            ShowHint();
        }

        void RenderOutput()
        {
            int pages = OutputPages;
            var shown = PageOutputs();
            lblStep.Text = "3 / 3   출력 장치" + (pages > 1 ? "  " + (outputPage + 1) + "/" + pages : "");
            lblQuestion.Text = "어디로 소리를 낼까요?";
            int n = Math.Max(1, shown.Count);
            ArrangeCards(n);
            for (int i = 0; i < n; i++)
            {
                if (cards[i].Busy) continue;
                if (i >= shown.Count) { cards[i].Set((i + 1).ToString(), "장치 없음", "", Theme.TextFaint, false, "", Theme.Sound, false); continue; }
                var d = shown[i];
                cards[i].Set((i + 1).ToString(), OutputName(d),
                             d.IsDefault ? "사용 중" : "", Theme.On, d.IsDefault, OutputDetail(d), Theme.Sound, !busy);
            }
        }

        void RenderLevel()
        {
            bool isVol = screen == Screen.VolumeLevel;
            lblStep.Text = isVol ? "3 / 3   음량" : "3 / 3   밝기";
            int cur = shownLevel;   // 쓰는 중에도 고른 값을 바로 보여준다
            string now = cur < 0 ? "" : (isVol && muted ? "  ·  음소거 중" : "  ·  지금 " + cur);
            lblQuestion.Text = level.Title + now;
            ArrangeCards(3);
            for (int i = 0; i < 3; i++)
            {
                int v = level.Presets[i];
                bool isNow = cur == v && !(isVol && muted);
                cards[i].Set((i + 1).ToString(), level.PresetNames[i], level.Kind + " " + v,
                             isNow ? level.Accent : Theme.TextDim, isNow, isNow ? "지금 이 값" : "", level.Accent, !busy);
            }
        }

        void RenderAdvanced()
        {
            lblStep.Text = "3 / 3   고급 설정";
            lblQuestion.Text = level.Title;
            ArrangeCards(0);
            slider.Set(level.Kind, Math.Max(0, shownLevel), 100, level.Accent);
            if (!txtValue.Focused) txtValue.Text = Math.Max(0, shownLevel).ToString();
        }

        // ================= 요약 글자 =================

        List<int> SidesIn(bool wantOn)
        {
            var list = new List<int>();
            foreach (var kv in powers)
                if (kv.Value > 0 && (kv.Value == 1) == wantOn) list.Add(kv.Key);
            list.Sort();
            return list;
        }

        string PowerSummary(bool forOff)
        {
            if (!loaded) return "상태 확인 중…";
            if (sides.Count == 0) return "연결된 모니터 없음";
            int n = SidesIn(forOff).Count;   // 끄기 → 켜진 모니터, 켜기 → 꺼진 모니터
            if (n == 0) return forOff ? "모두 꺼져 있음" : "모두 켜져 있음";
            return (forOff ? "켜진 모니터 " : "꺼진 모니터 ") + n + "대";
        }

        // 켜기(on=true): 연결된 모니터가 모두 켜져 있으면 할 일 없음. 끄기: 모두 꺼져 있으면 할 일 없음.
        // 상태를 못 읽은 모니터가 하나라도 있으면 막지 않는다.
        bool NothingToDo(bool on)
        {
            if (!loaded || sides.Count == 0) return false;
            foreach (var side in sides.Keys)
            {
                int p;
                if (!powers.TryGetValue(side, out p) || !MonitorControl.AlreadyInState(p, on)) return false;
            }
            return true;
        }

        string PowerSummarySides(bool forOff)
        {
            if (!loaded) return "";
            var names = new List<string>();
            foreach (int side in SidesIn(forOff)) names.Add(Names.Monitor(side));
            return string.Join(" · ", names);
        }

        string DefaultOutputShort()
        {
            if (!loaded) return "";
            foreach (var d in outputs) if (d.IsDefault) return OutputName(d);
            return "출력 장치 없음";
        }

        // 출력 장치가 어느 모니터의 스피커인지: Windows 장치 이름 앞부분이 모니터 모델명과 같으면 그 모니터 (0 = 모니터 아님)
        int OutputSide(AudioDevice d)
        {
            string head = HeadName(d.Name);
            foreach (var kv in sides)
            {
                string model = kv.Value.Model ?? "";
                if (model.Length == 0) continue;
                if (head.IndexOf(model, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    model.IndexOf(head, StringComparison.OrdinalIgnoreCase) >= 0) return kv.Key;
            }
            return 0;
        }

        static bool IsLaptopSpeaker(AudioDevice d)
        {
            string head = HeadName(d.Name);
            return head.StartsWith("Speaker", StringComparison.OrdinalIgnoreCase) || head.StartsWith("스피커");
        }

        // 화면에 보이는 출력 장치 이름: 왼쪽 모니터 / 노트북 / 오른쪽 모니터 / 헤드폰 / 그 밖은 Windows 이름
        string OutputName(AudioDevice d)
        {
            int side = OutputSide(d);
            if (side > 0) return Names.Monitor(side);
            if (IsLaptopSpeaker(d)) return Names.Laptop;
            string head = HeadName(d.Name);
            if (head.StartsWith("Headphone", StringComparison.OrdinalIgnoreCase) || head.StartsWith("헤드폰")) return "헤드폰";
            return head;
        }

        // 보조 줄: 모니터는 모델명(전원·밝기 화면과 같은 글자), 노트북은 "내장 스피커", 그 밖은 드라이버 이름
        string OutputDetail(AudioDevice d)
        {
            int side = OutputSide(d);
            if (side > 0) return sides[side].Model;
            if (IsLaptopSpeaker(d)) return "내장 스피커";
            return DriverName(d.Name);
        }

        // 출력 장치 카드도 밝기와 같은 순서: 왼쪽 모니터 · 노트북 · 오른쪽 모니터 · 그 밖
        void SetOutputs(List<AudioDevice> list)
        {
            var ranked = new List<KeyValuePair<int, AudioDevice>>();
            for (int i = 0; i < list.Count; i++)
            {
                var d = list[i];
                int side = OutputSide(d);
                int rank = side == 1 ? 0 : IsLaptopSpeaker(d) ? 1 : side == 2 ? 2 : 3;
                ranked.Add(new KeyValuePair<int, AudioDevice>(rank * 1000 + i, d));   // 같은 순위 안에서는 Windows 순서 유지
            }
            ranked.Sort(delegate (KeyValuePair<int, AudioDevice> a, KeyValuePair<int, AudioDevice> b) { return a.Key.CompareTo(b.Key); });
            outputs = new List<AudioDevice>();
            foreach (var kv in ranked) outputs.Add(kv.Value);
        }

        // "ZEUSLAP-HDMI(NVIDIA High Definition Audio)" → "ZEUSLAP-HDMI"
        static string HeadName(string name)
        {
            int p = name.IndexOf('(');
            return (p > 0 ? name.Substring(0, p) : name).Trim();
        }

        static string DriverName(string name)
        {
            int a = name.IndexOf('('), b = name.LastIndexOf(')');
            return a >= 0 && b > a ? name.Substring(a + 1, b - a - 1) : "";
        }

        // ================= 선택 =================

        void Choose(int n, bool fromKeyboard)
        {
            if (busy || n < 1 || n > 3) return;
            var card = cards[n - 1];
            if (!card.Visible || !card.Enabled) return;
            if (card.Blocked) { Refuse(n); return; }
            if (fromKeyboard) card.Flash();

            switch (screen)
            {
                case Screen.Mode:
                    ShowScreen(n == 1 ? Screen.PowerAction : n == 2 ? Screen.BrightTarget : Screen.SoundKind);
                    break;
                case Screen.PowerAction:
                    turnOn = n == 1;
                    ShowScreen(Screen.PowerSide);
                    break;
                case Screen.PowerSide:
                    ExecutePower(n, turnOn);
                    break;
                case Screen.BrightTarget:
                    EnterLevel(BrightnessTarget(BrightOrder[n - 1]), Screen.BrightLevel);
                    break;
                case Screen.SoundKind:
                    if (n == 1) EnterLevel(VolumeTarget(), Screen.VolumeLevel);
                    else { outputPage = 0; ShowScreen(Screen.Output); }
                    break;
                case Screen.BrightLevel: case Screen.VolumeLevel:
                    SetLevel(level.Presets[n - 1]);
                    break;
                case Screen.Output:
                    SwitchOutput(n - 1);
                    break;
                case Screen.Scene:
                    if (n <= 2) RunScene(n == 1);
                    break;
            }
        }

        // ================= 밝기·음량 =================

        LevelTarget BrightnessTarget(int n)
        {
            var t = new LevelTarget
            {
                Kind = "밝기", Accent = Theme.Light, Presets = BrightPresets, PresetNames = BrightNames,
                Current = delegate { int b; return brights.TryGetValue(n, out b) ? b : -1; },
                Store = delegate (int v) { brights[n] = v; }
            };
            if (n == 3)
            {
                t.Title = Names.Laptop + " 밝기";
                t.Read = MonitorControl.ReadLaptopBrightness;
                t.Write = MonitorControl.SetLaptopBrightness;
            }
            else
            {
                SideMonitor m = sides[n];
                t.Title = Names.Monitor(n) + " 밝기";
                t.Read = delegate { int max; return MonitorControl.ReadBrightness(m, out max); };
                t.Write = delegate (int v) { return MonitorControl.SetBrightness(m, v); };
            }
            return t;
        }

        LevelTarget VolumeTarget()
        {
            return new LevelTarget
            {
                Title = "음량", Kind = "음량", Accent = Theme.Sound, Presets = VolumePresets, PresetNames = VolumeNames,
                Read = AudioControl.GetVolume,
                // 음량을 고르면 음소거도 푼다 (Windows 음량 키와 같은 동작)
                Write = delegate (int v) { bool ok = AudioControl.SetVolume(v); AudioControl.SetMute(false); return ok; },
                Current = delegate { return volume; },
                Store = delegate (int v) { volume = v; muted = false; }
            };
        }

        void EnterLevel(LevelTarget t, Screen s)
        {
            level = t;
            shownLevel = t.Current();
            lock (levelLock) { t.Pending = shownLevel; t.Written = shownLevel; }
            ShowScreen(s);
        }

        void OpenAdvanced()
        {
            if (!IsLevelScreen || level == null) return;
            advancedFrom = screen;
            ShowScreen(Screen.Advanced);
            slider.Focus();
        }

        void Nudge(int dir)
        {
            SetLevel(Math.Max(0, shownLevel) + dir * stepSize);
            if (screen == Screen.Advanced && !slider.Focused && !(ActiveControl is TextBox)) slider.Focus();
        }

        void ApplyTypedValue()
        {
            int v;
            if (int.TryParse(txtValue.Text, out v) && v >= 0 && v <= 100) { SetLevel(v); slider.Focus(); }
            else ShowMessage("0 ~ 100 사이 숫자를 넣어 주세요", Theme.Warn, true);
        }

        void ApplyStep()
        {
            int v;
            if (int.TryParse(txtStep.Text, out v) && v >= 1 && v <= 100) stepSize = v;
            else ShowMessage("단위는 1 ~ 100 사이로 넣어 주세요", Theme.Warn, true);
            txtStep.Text = stepSize.ToString();
        }

        // 화면은 바로 바꾸고, 모니터에는 백그라운드에서 마지막 값만 쓴다
        void SetLevel(int v)
        {
            if (level == null) return;
            v = Math.Max(0, Math.Min(100, v));
            shownLevel = v;
            if (screen == Screen.Advanced)
            {
                slider.Value = v;
                if (!txtValue.Focused) txtValue.Text = v.ToString();
            }
            else if (IsLevelScreen) RenderLevel();   // 고른 단계를 바로 표시
            lock (levelLock) level.Pending = v;
            if (!writing) StartWriter(level);
        }

        // 한 번에 하나의 대상만 쓴다 (DDC 명령이 겹치지 않도록). 끝나면 지금 화면의 대상에 남은 값이 있는지 보고 이어서 쓴다.
        void StartWriter(LevelTarget t)
        {
            writing = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool failed = false;
                int last = -1;
                while (true)
                {
                    int want;
                    lock (levelLock) { want = t.Pending; if (want == t.Written) break; }
                    if (!t.Write(want)) { failed = true; break; }
                    lock (levelLock) t.Written = want;
                    last = want;
                    // DDC/CI 는 명령 사이에 50ms 이상 쉬어야 한다. 바로 다음 명령을 보내면 모니터가 성공이라 답하고도 무시할 수 있다.
                    Thread.Sleep(120);
                }
                int read = failed ? -1 : t.Read();
                // 쓴 값과 읽은 값이 다르면(명령이 묻힌 경우) 한 번 더 쓴다
                if (!failed && last >= 0 && read >= 0 && read != last)
                {
                    Thread.Sleep(150);
                    t.Write(last);
                    Thread.Sleep(150);
                    read = t.Read();
                }

                OnUi(delegate
                {
                    writing = false;
                    bool here = level == t;   // 쓰는 동안 다른 대상으로 옮겨 갔으면 이 대상의 결과는 화면 값에 섞지 않는다
                    if (failed)
                    {
                        lock (levelLock) { t.Pending = t.Written; }
                        ShowMessage(t.Title + " — 응답이 없어요. 다시 시도해 주세요.", Theme.Warn, true);
                    }
                    else if (last >= 0)
                    {
                        t.Store(read >= 0 ? read : last);
                        if (here && screen != Screen.Advanced)
                            ShowMessage("✓  " + t.Kind + " " + (read >= 0 ? read : last), t.Accent, true);
                    }

                    bool more = false;
                    if (level != null) lock (levelLock) more = level.Pending != level.Written;
                    if (more) { StartWriter(level); return; }
                    if (here && !failed && read >= 0) shownLevel = read;
                    if (screen != Screen.Advanced || !slider.Capture) Render();
                });
            });
        }

        void ToggleMute()
        {
            if (busy || volume < 0) return;
            bool target = !muted;
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool ok = AudioControl.SetMute(target);
                OnUi(delegate
                {
                    if (ok) { muted = target; ShowMessage(target ? "음소거했어요" : "✓  음소거를 풀었어요", Theme.Sound, true); }
                    else ShowMessage("음소거를 바꾸지 못했어요", Theme.Warn, true);
                    Render();
                });
            });
        }

        // ================= 출력 장치 =================

        void SwitchOutput(int index)   // index: 지금 보이는 쪽에서의 카드 번호 (0~2)
        {
            var shown = PageOutputs();
            if (index >= shown.Count) return;
            var d = shown[index];
            string dname = OutputName(d);
            if (d.IsDefault) { ShowMessage("이미 " + dname + Names.Ro(dname) + " 나오고 있어요", Theme.TextDim, true); return; }

            busy = true;
            var card = cards[index];
            for (int i = 0; i < 3; i++) if (i != index) cards[i].Enabled = false;
            card.Busy = true;
            lblBack.Visible = false; lblHome.Visible = false;

            ThreadPool.QueueUserWorkItem(delegate
            {
                bool ok = AudioControl.SetDefaultOutput(d.Id);
                List<AudioDevice> list = null;
                try { list = AudioControl.ListOutputs(); } catch { }
                OnUi(delegate
                {
                    busy = false;
                    card.Busy = false;
                    if (list != null) SetOutputs(list);
                    if (ok) ShowMessage("✓  소리를 " + dname + Names.Ro(dname) + " 바꿨어요", Theme.On, true);
                    else ShowMessage("출력 장치를 바꾸지 못했어요", Theme.Warn, true);
                    Render();
                    RefreshAll();
                });
            });
        }

        // ================= 전원 =================

        // 이미 원하는 상태인 전원 작업을 고르면: 카드를 흔들고 주황 안내, 아무것도 실행하지 않는다
        void Refuse(int n)
        {
            cards[n - 1].Shake();
            string text;
            if (screen == Screen.PowerAction)
                text = n == 1 ? "모든 모니터가 이미 켜져 있어요" : "모든 모니터가 이미 꺼져 있어요";
            else
                text = Names.Monitor(n) + "는 이미 " + (turnOn ? "켜져" : "꺼져") + " 있어요";
            System.Media.SystemSounds.Beep.Play();
            ShowMessage("✕  " + text + "  ·  실행하지 않았어요", Theme.Warn, true);
        }
        void ExecutePower(int sideNo, bool on)
        {
            busy = true;
            lblBack.Visible = false; lblHome.Visible = false;
            var chosen = cards[sideNo - 1];
            var other = cards[sideNo == 1 ? 1 : 0];
            other.Enabled = false;
            chosen.Busy = true;

            string name = Names.Monitor(sideNo);
            ShowMessage(name + "를 " + (on ? "켜는" : "끄는") + " 중…  잠시만 기다려 주세요", Theme.TextDim, false);

            ThreadPool.QueueUserWorkItem(delegate
            {
                // 화면 구성이 바뀌면 모니터 핸들도 바뀌므로 실행할 때마다 다시 찾는다.
                SideMonitor target;
                bool found = MonitorControl.FindSideMonitors().TryGetValue(sideNo, out target);
                // 화면에 보이던 상태가 오래됐을 수 있으므로 실행 직전에 한 번 더 확인한다
                bool already = found && MonitorControl.AlreadyInState(MonitorControl.ReadPower(target), on);
                bool ok = found && !already && MonitorControl.SetPower(target, on);
                // 켜고 끈 직후에는 몇 초간 DDC 응답이 없으므로, 새 상태가 읽힐 때까지 기다린다 (V_1.4)
                int settled = ok ? MonitorControl.SettlePower(target, on) : -1;
                Thread.Sleep(300);

                OnUi(delegate
                {
                    busy = false;
                    chosen.Busy = false;
                    if (settled >= 0) { powers[sideNo] = settled; UpdateChip(sideNo == 1 ? chipLeft : chipRight, sideNo); }
                    if (!found) ShowMessage(name + "를 찾지 못했어요.", Theme.Warn, true);
                    else if (already) ShowMessage("✕  " + name + "는 이미 " + (on ? "켜져" : "꺼져") + " 있어요  ·  실행하지 않았어요", Theme.Warn, true);
                    // 성공은 명령을 보낸 것이 아니라, 다시 읽은 상태가 원하는 상태일 때만 (V_1.5, Codex 검토 6번)
                    else if (ok && MonitorControl.AlreadyInState(settled, on)) ShowMessage("✓  " + name + "를 " + (on ? "켰어요." : "껐어요."), on ? Theme.On : Theme.Text, true);
                    else if (ok && settled < 0) ShowMessage(name + "에 " + (on ? "켜기" : "끄기") + " 명령은 보냈지만 상태를 확인하지 못했어요.", Theme.Warn, true);
                    else if (ok) ShowMessage(name + "에 명령을 보냈지만 아직 " + (on ? "켜지지" : "꺼지지") + " 않았어요. 다시 시도해 주세요.", Theme.Warn, true);
                    else ShowMessage(name + "가 응답하지 않았어요. 다시 시도해 주세요.", Theme.Warn, true);
                    ShowScreen(Screen.Mode);
                    RefreshAll();
                });
            });
        }

        // ================= 장면 (V_1.7) =================

        void OpenScene()
        {
            if (busy || screen != Screen.Mode) return;
            sceneSaved = SceneControl.Load();
            ShowScreen(Screen.Scene);
        }

        void RenderScene()
        {
            lblStep.Text = "2 / 2   장면";
            lblQuestion.Text = "어떤 장면을 실행할까요?";
            ArrangeCards(2);
            string savedText = sceneSaved != null && sceneSaved.SavedAt.Length >= 5
                ? "퇴근 때 설정 · " + sceneSaved.SavedAt.Substring(sceneSaved.SavedAt.Length - 5)   // 시:분
                : "저장한 설정 없음 · 켜기만";
            if (!cards[0].Busy) cards[0].Set("1", "작업 시작", "모니터 켜기 · 설정 되돌리기", Theme.TextDim, false, savedText, Theme.On, !busy);
            if (!cards[1].Busy) cards[1].Set("2", "퇴근", "설정 저장 · 모니터 끄기", Theme.TextDim, false, "음소거 → 최대 절전", Theme.Off, !busy);
        }

        // 장면은 여러 장치를 차례로 다루므로 몇 초~십몇 초 걸린다. 진행 상황을 아래 줄에 계속 보여 준다.
        void RunScene(bool start)
        {
            // Copilot 키 · 트레이 메뉴로 장면이 이미 실행 중이면 겹치지 않게 (V_1.9)
            if (!SceneControl.TryBegin()) { ShowMessage("다른 장면이 실행 중이에요. 끝난 뒤 다시 눌러 주세요.", Theme.Warn, true); return; }
            busy = true;
            lblBack.Visible = false; lblHome.Visible = false;
            var chosen = cards[start ? 0 : 1];
            cards[start ? 1 : 0].Enabled = false;
            chosen.Busy = true;
            ShowMessage(start ? "작업을 시작하는 중…" : "퇴근하는 중…", Theme.TextDim, false);

            ThreadPool.QueueUserWorkItem(delegate
            {
                Action<string> progress = delegate (string t) { OnUi(delegate { ShowMessage(t, Theme.TextDim, false); }); };
                SceneResult r;
                try { r = start ? SceneControl.Start(progress) : SceneControl.Leave(true, progress); }
                catch (Exception ex) { r = new SceneResult(); r.Problems.Add("장면을 실행하지 못했어요 (" + ex.Message + ")"); }
                finally { SceneControl.End(); }

                OnUi(delegate
                {
                    busy = false;
                    chosen.Busy = false;
                    sceneSaved = SceneControl.Load();
                    if (r.Problems.Count > 0)
                        ShowMessage("✕  일부만 됐어요: " + string.Join(", ", r.Problems.ToArray()), Theme.Warn, false);
                    else if (start)
                        ShowMessage(r.HadSave ? "✓  작업을 시작했어요 · 퇴근 때 설정으로 되돌렸어요" : "✓  모니터를 켰어요 · 저장한 설정이 없어 밝기·소리는 그대로", Theme.On, true);
                    else if (r.HibernateFailed)
                        ShowMessage("모니터는 껐지만 최대 절전 모드로 들어가지 못했어요", Theme.Warn, false);
                    else
                        ShowMessage("✓  최대 절전 모드에서 돌아왔어요 · 1 을 누르면 작업 시작", Theme.On, false);
                    Render();
                    RefreshAll();
                    // 막 켜진 모니터는 몇 초간 DDC 에 답하지 않아 '응답 없음'으로 읽힐 수 있다 → 5초 뒤 한 번 더 읽는다
                    if (start)
                    {
                        var again = new System.Windows.Forms.Timer { Interval = 5000 };
                        again.Tick += delegate { again.Stop(); again.Dispose(); RefreshAll(); };
                        again.Start();
                    }
                });
            });
        }

        // ================= 최대 절전 모드 =================

        // 첫 화면 버튼: 확인 없이 바로 최대 절전 모드. 깨어나면 이 함수가 돌아오므로 상태를 다시 읽는다.
        void Hibernate()
        {
            if (busy || screen != Screen.Mode) return;
            busy = true;
            Render();
            ShowMessage("최대 절전 모드로 들어가는 중…", Theme.TextDim, false);
            ThreadPool.QueueUserWorkItem(delegate
            {
                Thread.Sleep(300);   // 안내 글자가 그려질 시간
                bool ok = false;
                // 세 번째 인자 true = 깨우기 타이머로 저절로 켜지지 않게 (V_1.8, 장면 퇴근과 같음)
                try { ok = Application.SetSuspendState(PowerState.Hibernate, false, true); } catch { }
                OnUi(delegate
                {
                    busy = false;
                    if (ok) ShowMessage("✓  최대 절전 모드에서 돌아왔어요", Theme.On, true);
                    else ShowMessage("최대 절전 모드로 들어가지 못했어요. Windows 전원 설정을 확인해 주세요.", Theme.Warn, true);
                    Render();
                    RefreshAll();
                });
            });
        }

        // ================= 상태 새로 읽기 =================

        void RefreshAll()
        {
            if (refreshing || busy || writing) return;
            refreshing = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                var found = MonitorControl.FindSideMonitors();
                var pw = new Dictionary<int, int>();
                var br = new Dictionary<int, int>();
                foreach (var kv in found)
                {
                    pw[kv.Key] = MonitorControl.ReadPower(kv.Value);
                    int max;
                    br[kv.Key] = MonitorControl.ReadBrightness(kv.Value, out max);
                }
                int laptop = MonitorControl.ReadLaptopBrightness();
                if (laptop >= 0) br[3] = laptop;

                int vol = -1;
                bool mute = false;
                List<AudioDevice> outs = new List<AudioDevice>();
                try { vol = AudioControl.GetVolume(); mute = AudioControl.GetMute(); outs = AudioControl.ListOutputs(); } catch { }

                OnUi(delegate
                {
                    refreshing = false;
                    loaded = true;
                    sides = found;
                    powers = pw;
                    SetOutputs(outs);   // sides 가 정해진 뒤에 정렬해야 모니터 스피커를 알아본다
                    volume = vol;
                    muted = mute;
                    // 밝기를 쓰는 중이면 화면이 가진 값이 더 새롭다
                    if (!writing) brights = br;
                    if (!writing && level != null && IsLevelScreen) shownLevel = level.Current();
                    UpdateChip(chipLeft, 1);
                    UpdateChip(chipRight, 2);
                    if (!busy && screen != Screen.Advanced) Render();
                });
            });
        }

        void UpdateChip(StatusChip chip, int side)
        {
            int p;
            if (!sides.ContainsKey(side)) chip.Set(Names.Monitor(side), "연결 안 됨", Theme.TextFaint);
            else if (powers.TryGetValue(side, out p)) chip.Set(Names.Monitor(side), MonitorControl.PowerText(p), Theme.StateColor(p));
        }

        void OnUi(MethodInvoker action)
        {
            try { if (!IsDisposed && IsHandleCreated) BeginInvoke(action); }
            catch (InvalidOperationException) { }
        }
    }
}
