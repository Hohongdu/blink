// 깜빡이 화면(UI): 대시보드 (V_2)
//   한 화면에 왼쪽 모니터 · 노트북 · 오른쪽 모니터 · 소리 타일. 타일에서 바로 전원 · 밝기 · 음량 · 출력 장치를 다룬다.
//   윗줄: 인사 · 요약 + [작업 시작] [퇴근] [최대 절전]
//   키보드: 1~4 타일 고르기, ←→ 조절 (Shift = 1씩), Space 켜기/끄기 · 음소거, O 출력 장치, M 음소거, F5 새로 읽기, Esc 선택 풀기 · 숨기기
//   숫자 직접 입력 (V_2.4): 타일의 숫자를 누르고 고친 뒤 Enter 나 다른 곳을 누르면 적용, Esc 취소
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

        // ---------------- 화면 모양: 어둡게 · 밝게 (V_2.16) ----------------
        // 색은 아래 두 팔레트 중 하나로 채워진다. 순서는 Keys 와 같다.
        //   Bg 창 바탕 · Surface 타일 · Inset 타일 안 칸 · Text 글자(Dim 보조 약 7:1, Faint 비활성 약 4.5:1)
        //   On 켜짐 · Off 끄기 · Idle 대기 · Warn 응답 없음 · Power/Light/Sound 기능별 강조색
        // 밝은 화면의 강조색은 흰 바탕에서 글자로 읽히도록 어두운 쪽으로 옮겼다.
#pragma warning disable 0649   // 아래 색은 Use() 가 이름으로 채운다
        public static Color Bg, Surface, SurfaceHover, SurfacePressed, Inset, Border, BorderHover, Divider, Track,
            Text, TextDim, TextFaint, On, Off, Idle, Warn, Power, Light, Sound;
#pragma warning restore 0649

        static readonly string[] Keys = { "Bg", "Surface", "SurfaceHover", "SurfacePressed", "Inset", "Border", "BorderHover", "Divider", "Track",
            "Text", "TextDim", "TextFaint", "On", "Off", "Idle", "Warn", "Power", "Light", "Sound" };
        static readonly int[] DarkRgb = { 0x111318, 0x1D2028, 0x242832, 0x191C23, 0x16191F, 0x2E333E, 0x464D5C, 0x252932, 0x343945,
            0xF0F2F6, 0xA8AFBC, 0x707784, 0x52CC91, 0xF47070, 0x808692, 0xF0B856, 0x7AA2F7, 0xF6D278, 0xB698F8 };
        static readonly int[] LightRgb = { 0xF3F4F7, 0xFFFFFF, 0xF5F6F9, 0xEBEDF1, 0xF0F2F5, 0xD9DDE4, 0xB4BAC6, 0xE3E6EB, 0xD5D9E1,
            0x1A1D24, 0x545B68, 0x737987, 0x118757, 0xC83C3C, 0x7E8494, 0xC25A00, 0x2F64D6, 0xA87400, 0x7A4FD6 };

        public static bool IsDark { get; private set; }

        // 다시 칠한 뒤: 창 밖에 담아 둔 색(위젯 줄 상태 등)을 다시 만들라는 신호 (V_2.17)
        public static event Action Changed;

        static Theme() { Use(WantDark()); }

        // 0 = Windows 설정 따라가기 (기본), 1 = 밝게, 2 = 어둡게
        public static readonly string[] ModeNames = { "Windows 설정 따라가기", "밝게", "어둡게" };   // 트레이 메뉴 · 큰 창 단추가 같이 씀 (V_2.18)

        public static int Mode
        {
            get { int m = MiniSettings.Get("ThemeMode", 0); return m < 0 || m > 2 ? 0 : m; }
            set { MiniSettings.Set("ThemeMode", value); }
        }

        public static bool WantDark()
        {
            int m = Mode;
            if (m == 1) return false;
            if (m == 2) return true;
            try
            {
                // Windows 설정 → 개인 설정 → 색 → "기본 앱 모드"
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = k == null ? null : k.GetValue("AppsUseLightTheme");
                    return !(v is int && (int)v == 1);
                }
            }
            catch { return true; }
        }

        // 팔레트를 바꾸고, 바뀐 색 지도(옛 색 → 새 색)를 돌려준다
        static Dictionary<int, Color> Use(bool dark)
        {
            var map = new Dictionary<int, Color>();
            int[] pal = dark ? DarkRgb : LightRgb;
            for (int i = 0; i < Keys.Length; i++)
            {
                var f = typeof(Theme).GetField(Keys[i]);
                var old = (Color)f.GetValue(null);
                var now = Color.FromArgb(255, Color.FromArgb(pal[i]));
                if (old.A != 0 && old.ToArgb() != now.ToArgb()) map[old.ToArgb()] = now;
                f.SetValue(null, now);
            }
            IsDark = dark;
            return map;
        }

        // 지금 설정에 맞게 다시 칠한다. 열린 창마다 만들 때 복사해 둔 색(배경 · 글자 · 강조색 필드)을 새 색으로 바꿔 끼운다.
        public static void Restyle()
        {
            bool dark = WantDark();
            if (dark == IsDark) return;
            var map = Use(dark);
            var forms = new List<Form>();
            foreach (Form f in Application.OpenForms) forms.Add(f);
            foreach (var f in forms)
            {
                Recolor(f, map);
                if (f.IsHandleCreated) TitleBar(f.Handle);
                f.Invalidate(true);
            }
            var h = Changed; if (h != null) h();
        }

        static void Recolor(Control c, Dictionary<int, Color> map)
        {
            Color n;
            if (map.TryGetValue(c.BackColor.ToArgb(), out n) && c.BackColor.A == 255) c.BackColor = n;
            if (map.TryGetValue(c.ForeColor.ToArgb(), out n)) c.ForeColor = n;
            for (var t = c.GetType(); t != null && t.Assembly == typeof(Theme).Assembly; t = t.BaseType)
                foreach (var f in t.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly))
                {
                    if (f.FieldType != typeof(Color)) continue;
                    var v = (Color)f.GetValue(c);
                    if (map.TryGetValue(v.ToArgb(), out n)) f.SetValue(c, n);
                }
            foreach (Control child in c.Controls) Recolor(child, map);
        }

        // 창 제목 줄도 같은 모양으로 (Windows 10 2004 이상)
        public static void TitleBar(IntPtr h)
        {
            try { int dark = IsDark ? 1 : 0; Native.DwmSetWindowAttribute(h, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int)); }
            catch { }
        }


        public const string UiFont = "Malgun Gothic";
        public const string NumberFont = "Segoe UI Semibold";
        // Windows 11 = Segoe Fluent Icons, Windows 10 = Segoe MDL2 Assets (같은 글자 번호)
        public static readonly string IconFont = FindIconFont();

        static string FindIconFont()
        {
            try
            {
                using (var fc = new InstalledFontCollection())
                    foreach (var f in fc.Families) if (f.Name == "Segoe Fluent Icons") return f.Name;
            }
            catch { }
            return "Segoe MDL2 Assets";
        }

        // 상태는 색만으로 구분하지 않고 항상 글자와 함께 쓴다 (초록=켜짐, 회색=꺼짐, 주황=응답 없음)
        public static Color StateColor(int power)
        {
            if (power == 1) return On;
            if (power < 0) return Warn;
            return Idle;
        }

        public static Color Mix(Color a, Color b, float t)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            var p = new GraphicsPath();
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FillRound(Graphics g, RectangleF r, float radius, Color fill)
        {
            using (var path = RoundRect(r, radius)) using (var b = new SolidBrush(fill)) g.FillPath(b, path);
        }

        public static void StrokeRound(Graphics g, RectangleF r, float radius, Color color, float width)
        {
            using (var path = RoundRect(r, radius)) using (var p = new Pen(color, width)) g.DrawPath(p, path);
        }

        public static void Prepare(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        }

        public static void DrawGlyph(Graphics g, string glyph, float px, Color color, RectangleF r)
        {
            using (var f = new Font(IconFont, px, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var b = new SolidBrush(color))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(glyph, f, b, r, sf);
        }

        // 한 줄 글자 (넘치면 … 로 줄임)
        public static void DrawText(Graphics g, string text, string font, float px, FontStyle style, Color color, RectangleF r, StringAlignment align)
        {
            if (string.IsNullOrEmpty(text)) return;
            using (var f = new Font(font, px, style, GraphicsUnit.Pixel))
            using (var b = new SolidBrush(color))
            using (var sf = new StringFormat { Alignment = align, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(text, f, b, r, sf);
        }

        public static float TextWidth(Graphics g, string text, string font, float px, FontStyle style)
        {
            using (var f = new Font(font, px, style, GraphicsUnit.Pixel))
                return g.MeasureString(text ?? "", f, PointF.Empty, StringFormat.GenericTypographic).Width;
        }

        // 창·작업 표시줄 아이콘: 실행 파일 안에 넣은 app.ico (make_icon.ps1 이 만들고 build.ps1 이 넣는다)를 그대로 쓴다.
        public static Icon LoadAppIcon()
        {
            try
            {
                using (var s = typeof(Theme).Assembly.GetManifestResourceStream("app.ico"))
                    if (s != null) return new Icon(s);
            }
            catch { }
            try
            {
                var icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (icon != null) return icon;
            }
            catch { }
            return SystemIcons.Application;
        }
    }

    // 아이콘 글자 (Segoe Fluent Icons / MDL2 Assets 번호)
    static class Glyph
    {
        public const string Monitor = "";
        public const string Laptop = "";
        public const string Bright = "";
        public const string Volume = "";
        public const string Mute = "";
        public const string Power = "";
        public const string Moon = "";
        public const string Play = "";
        public const string Speaker = "";
        public const string Clock = "\uE823";   // 시간대 자동 밝기 (V_2.11)
        public const string Refresh = "\uE72C"; // 다시 확인 (V_2.12)
        public const string Auto = "";    // 화면 모양 Windows 따라가기: 반쯤 채운 해 (V_2.18)
        public const string Down = "";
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

    // 밝기·음량처럼 0~100 값을 가진 대상 하나 (읽기/쓰기 방법)
    class LevelTarget
    {
        public string Title;           // "왼쪽 모니터 밝기"
        public bool Sound;             // 음량이면 true
        // 강조색은 저장하지 않고 쓸 때마다 Theme 에서 읽는다: 화면 모양을 바꾼 뒤에도 옛 색이 남지 않게 (V_2.17, Codex 리뷰 #17)
        public Color Accent { get { return Sound ? Theme.Sound : Theme.Light; } }
        public Func<int> Read;         // 백그라운드에서 호출
        public Func<int, bool> Write;  // 백그라운드에서 호출
        public Action<int> Store;      // 새 값을 화면 쪽 기록에 반영 (UI 스레드)
        // 이 대상에 쓸 값 / 이미 쓴 값 (MainForm.levelLock 으로 보호). 대상마다 따로 둔다 (V_1.5, Codex 검토 1번)
        public int Pending, Written;
    }

    enum TileKind { Monitor, Laptop, Sound }

    // 장치 타일 하나: 번호 · 아이콘 · 이름 · 상태 + (모니터) 전원 스위치 / (소리) 음소거 · 출력 장치 + 아래 막대
    // 크기는 설계 단위(모니터 · 노트북 184×196, 소리 576×112)를 실제 너비에 맞춰 늘려 그린다.
    class DeviceTile : Control
    {
        public readonly TileKind Kind;
        readonly string key;
        readonly Color accent;
        string title = "", subtitle = "", status = "", output = "";
        Color statusColor = Theme.TextDim;
        bool statusDot, present, toggleOn, toggleKnown, levelOn, muted, selected, busy, locked, syncOn;
        int value = -1;
        float spin;
        readonly Timer spinTimer = new Timer { Interval = 30 };

        enum Part { None, Body, Toggle, Mute, Output, Slider, Value, Sync, Schedule }
        Part hot = Part.None, down = Part.None;
        bool dragging;

        public event Action Picked, PowerClicked, MuteClicked;
        public event Action<Point> OutputClicked;     // 메뉴를 띄울 화면 좌표 (출력 칸 왼쪽 아래)
        public event Action<int> ValueChanging;
        public event Action ValueClicked;             // 숫자를 누름 → 직접 입력 (V_2.4)
        public event Action SyncClicked;              // (노트북) 밝기 통일 단추 (V_2.7)
        public event Action ScheduleClicked;          // (노트북) 아랫줄 "자동 밝기" 글자 → 밝기 일정 창 (V_2.11)


        public DeviceTile(TileKind kind, int number, Color accent)
        {
            Kind = kind; key = number.ToString(); this.accent = accent;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            spinTimer.Tick += delegate { spin = (spin + 14) % 360; Invalidate(); };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) spinTimer.Dispose();
            base.Dispose(disposing);
        }

        // ---- 내용 ----

        public void SetInfo(string title, string subtitle, string status, Color statusColor, bool statusDot, bool present)
        {
            this.title = title; this.subtitle = subtitle; this.status = status;
            this.statusColor = statusColor; this.statusDot = statusDot; this.present = present;
            Invalidate();
        }

        public void SetToggle(bool on, bool known) { toggleOn = on; toggleKnown = known; Invalidate(); }
        public void SetSound(string output, bool muted) { this.output = output; this.muted = muted; Invalidate(); }
        // (노트북) 밝기 통일 단추를 누를 수 있는지: 노트북 밝기를 알고, 켜진 모니터가 하나 이상 (V_2.7)
        public void SetSync(bool enabled) { if (syncOn != enabled) { syncOn = enabled; Invalidate(); } }

        public void SetLevel(int value, bool enabled)
        {
            if (dragging) return;   // 끄는 중에는 손가락 위치가 우선
            this.value = value; levelOn = enabled && value >= 0;
            Invalidate();
        }

        public bool Selected { get { return selected; } set { if (selected != value) { selected = value; Invalidate(); } } }

        public bool Busy
        {
            get { return busy; }
            set { busy = value; if (busy) spinTimer.Start(); else spinTimer.Stop(); Invalidate(); }
        }

        // 다른 작업 중: 누르거나 끌어도 아무 일도 하지 않는다
        public bool Locked { get { return locked; } set { if (locked != value) { locked = value; Invalidate(); } } }

        public bool LevelEnabled { get { return levelOn && !locked; } }
        public int Value { get { return value; } }

        // ---- 배치 (설계 단위) ----

        float DesignW { get { return Kind == TileKind.Sound ? 576f : 184f; } }
        float U { get { return Width / DesignW; } }
        RectangleF D(float x, float y, float w, float h) { float u = U; return new RectangleF(x * u, y * u, w * u, h * u); }

        RectangleF ToggleRect { get { return D(DesignW - 14 - 46, 14, 46, 26); } }
        RectangleF MuteRect { get { return D(DesignW - 14 - 42, 10, 42, 34); } }
        RectangleF OutputRect { get { return D(150, 12, 330, 30); } }
        RectangleF SyncRect { get { return D(DesignW - 14 - 78, 13, 78, 28); } }
        RectangleF StatusRect { get { return D(14, 96, 158, 22); } }   // 상태 줄 (노트북: 누르면 밝기 일정)   // 노트북 타일 오른쪽 위 (모니터의 전원 스위치 자리)
        RectangleF SliderHit { get { return Kind == TileKind.Sound ? D(34, 58, 478, 44) : D(32, 132, 104, 44); } }
        float TrackX0 { get { return (Kind == TileKind.Sound ? 46 : 42) * U; } }
        float TrackX1 { get { return (Kind == TileKind.Sound ? DesignW - 14 - 62 : DesignW - 14 - 46) * U; } }
        float TrackY { get { return (Kind == TileKind.Sound ? 80 : 154) * U; } }

        // 숫자 칸 (누르면 직접 입력). MainForm 이 입력 칸을 이 자리에 겹쳐 놓는다.
        public RectangleF ValueRect { get { return Kind == TileKind.Sound ? D(DesignW - 14 - 60, 62, 60, 36) : D(DesignW - 14 - 44, 138, 46, 32); } }

        Part HitTest(Point p)
        {
            if (!ClientRectangle.Contains(p)) return Part.None;
            if (levelOn && ValueRect.Contains(p)) return Part.Value;
            if (Kind == TileKind.Monitor && present && ToggleRect.Contains(p)) return Part.Toggle;
            if (Kind == TileKind.Laptop && SyncRect.Contains(p)) return Part.Sync;
            if (Kind == TileKind.Laptop && StatusRect.Contains(p)) return Part.Schedule;
            if (Kind == TileKind.Sound && MuteRect.Contains(p)) return Part.Mute;
            if (Kind == TileKind.Sound && OutputRect.Contains(p)) return Part.Output;
            if (SliderHit.Contains(p)) return Part.Slider;
            return Part.Body;
        }

        // ---- 그리기 ----

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Prepare(g);
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            float u = U;

            bool hover = hot != Part.None && !locked;
            var box = new RectangleF(u, u, Width - 2 * u, Height - 2 * u);
            Theme.FillRound(g, box, 12 * u, hover ? Theme.SurfaceHover : Theme.Surface);
            Theme.StrokeRound(g, box, 12 * u, selected ? accent : hover ? Theme.BorderHover : Theme.Border, selected ? 2 * u : Math.Max(1f, u));

            // 번호 (누를 키)
            var badge = D(14, 14, 22, 22);
            Theme.FillRound(g, badge, 6 * u, selected ? accent : Theme.Inset);
            Theme.DrawText(g, key, Theme.NumberFont, 12.5f * u, FontStyle.Regular, selected ? Theme.Bg : Theme.TextDim, badge, StringAlignment.Center);

            string icon = Kind == TileKind.Monitor ? Glyph.Monitor : Kind == TileKind.Laptop ? Glyph.Laptop : Glyph.Speaker;
            Theme.DrawGlyph(g, icon, 17 * u, present ? accent : Theme.TextFaint, D(40, 11, 28, 28));

            if (Kind == TileKind.Sound) PaintSoundTop(g, u); else PaintDisplayTop(g, u);
            PaintSlider(g, u);
        }

        void PaintDisplayTop(Graphics g, float u)
        {
            if (Kind == TileKind.Monitor && present) PaintToggle(g, u);
            if (Kind == TileKind.Laptop) PaintSync(g, u);
            Theme.DrawText(g, title, Theme.UiFont, 15.5f * u, FontStyle.Bold, present ? Theme.Text : Theme.TextFaint, D(14, 48, 158, 24), StringAlignment.Near);
            Theme.DrawText(g, subtitle, Theme.UiFont, 11.5f * u, FontStyle.Regular, Theme.TextDim, D(14, 72, 158, 18), StringAlignment.Near);
            PaintStatus(g, u, StatusRect);
        }

        void PaintSoundTop(Graphics g, float u)
        {
            Theme.DrawText(g, title, Theme.UiFont, 15.5f * u, FontStyle.Bold, Theme.Text, D(72, 12, 76, 30), StringAlignment.Near);

            // 출력 장치 칸: 누르면 장치 메뉴
            var r = OutputRect;
            bool hotOut = hot == Part.Output && !locked;
            Theme.FillRound(g, r, 8 * u, hotOut ? Theme.SurfacePressed : Theme.Inset);
            Theme.StrokeRound(g, r, 8 * u, hotOut ? Theme.Sound : Theme.Border, Math.Max(1f, u));
            Theme.DrawText(g, "출력", Theme.UiFont, 11.5f * u, FontStyle.Regular, Theme.TextDim, new RectangleF(r.X + 12 * u, r.Y, 40 * u, r.Height), StringAlignment.Near);
            Theme.DrawText(g, output, Theme.UiFont, 12.5f * u, FontStyle.Bold, Theme.Text, new RectangleF(r.X + 50 * u, r.Y, r.Width - 80 * u, r.Height), StringAlignment.Near);
            if (busy) PaintSpinner(g, new RectangleF(r.Right - 26 * u, r.Y + 7 * u, 16 * u, 16 * u), u);
            else Theme.DrawGlyph(g, Glyph.Down, 10 * u, Theme.TextDim, new RectangleF(r.Right - 28 * u, r.Y, 20 * u, r.Height));

            // 음소거 단추
            var m = MuteRect;
            bool hotMute = hot == Part.Mute && !locked;
            Color mFill = muted ? Theme.Mix(Theme.Surface, Theme.Off, 0.22f) : hotMute ? Theme.SurfacePressed : Theme.Inset;
            Theme.FillRound(g, m, 8 * u, mFill);
            Theme.StrokeRound(g, m, 8 * u, muted ? Theme.Off : hotMute ? Theme.Sound : Theme.Border, Math.Max(1f, u));
            Theme.DrawGlyph(g, muted ? Glyph.Mute : Glyph.Volume, 15 * u, muted ? Theme.Off : Theme.Text, m);
        }

        void PaintStatus(Graphics g, float u, RectangleF r)
        {
            if (string.IsNullOrEmpty(status)) return;
            float x = r.X;
            if (Kind == TileKind.Laptop)
            {
                // 노트북: 시계 그림 + 일정 글자, 마우스를 올리면 밑줄 (누르면 밝기 일정 창) (V_2.11)
                Theme.DrawGlyph(g, Glyph.Clock, 11 * u, statusColor, new RectangleF(x, r.Y, 14 * u, r.Height));
                x += 19 * u;
                if (hot == Part.Schedule && !locked)
                {
                    float tw = Theme.TextWidth(g, status, Theme.UiFont, 12f * u, FontStyle.Bold);
                    using (var p = new Pen(statusColor, Math.Max(1f, u)) { DashStyle = DashStyle.Dot })
                        g.DrawLine(p, x, r.Bottom - 1 * u, Math.Min(r.Right, x + tw + 4 * u), r.Bottom - 1 * u);
                }
            }
            if (statusDot)
            {
                float d = 8 * u;
                using (var b = new SolidBrush(statusColor)) g.FillEllipse(b, x, r.Y + (r.Height - d) / 2, d, d);
                x += d + 7 * u;
            }
            Theme.DrawText(g, status, Theme.UiFont, 12f * u, FontStyle.Bold, statusColor, new RectangleF(x, r.Y, r.Right - x, r.Height), StringAlignment.Near);
        }

        void PaintToggle(Graphics g, float u)
        {
            var r = ToggleRect;
            bool hotT = hot == Part.Toggle && !locked;
            Color fill = !toggleKnown ? Theme.Inset : toggleOn ? Theme.On : Theme.Track;
            if (hotT) fill = Theme.Mix(fill, Color.White, 0.08f);
            Theme.FillRound(g, r, r.Height / 2, fill);
            if (!toggleKnown) Theme.StrokeRound(g, r, r.Height / 2, Theme.Warn, Math.Max(1f, u));
            float d = r.Height - 6 * u;
            float kx = toggleOn ? r.Right - 3 * u - d : r.X + 3 * u;
            if (!toggleKnown) kx = r.X + (r.Width - d) / 2;
            var knob = new RectangleF(kx, r.Y + 3 * u, d, d);
            if (busy) { PaintSpinner(g, knob, u); return; }
            using (var b = new SolidBrush(toggleKnown ? Color.White : Theme.Warn)) g.FillEllipse(b, knob);
        }

        // 밝기 통일 단추: 노트북 밝기를 켜진 모니터들에 똑같이 (V_2.7)
        void PaintSync(Graphics g, float u)
        {
            var r = SyncRect;
            bool can = syncOn && !locked;
            bool hotS = hot == Part.Sync && can;
            Theme.FillRound(g, r, 8 * u, hotS ? Theme.SurfacePressed : Theme.Inset);
            Theme.StrokeRound(g, r, 8 * u, hotS ? accent : Theme.Border, Math.Max(1f, u));
            Color c = can ? (hotS ? accent : Theme.Text) : Theme.TextFaint;
            Draw.Label(g, Glyph.Bright, 11 * u, can ? accent : Theme.TextFaint, "밝기 통일", 11f * u, FontStyle.Bold, c, r);   // 아이콘 + 글자를 가운데로 (V_2.13)
        }

        void PaintSlider(Graphics g, float u)
        {
            bool on = levelOn;
            bool sound = Kind == TileKind.Sound;
            bool quiet = sound && muted;
            var iconR = sound ? D(14, 66, 26, 28) : D(12, 140, 26, 28);
            Theme.DrawGlyph(g, sound ? (muted ? Glyph.Mute : Glyph.Volume) : Glyph.Bright, 15 * u, on && !quiet ? accent : Theme.TextFaint, iconR);

            float x0 = TrackX0, x1 = TrackX1, y = TrackY, th = 6 * u;
            Theme.FillRound(g, new RectangleF(x0, y - th / 2, x1 - x0, th), th / 2, Theme.Track);
            if (on)
            {
                float pos = x0 + (x1 - x0) * Math.Max(0, Math.Min(100, value)) / 100f;
                Color fillC = quiet ? Theme.Idle : accent;
                if (pos - x0 > 1) Theme.FillRound(g, new RectangleF(x0, y - th / 2, pos - x0, th), th / 2, fillC);
                float d = ((hot == Part.Slider || dragging) && !locked ? 18 : 16) * u;
                using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, pos - d / 2, y - d / 2, d, d);
                using (var p = new Pen(fillC, Math.Max(2f, 2.5f * u))) g.DrawEllipse(p, pos - d / 2, y - d / 2, d, d);
            }

            var valR = sound ? D(DesignW - 14 - 56, 62, 56, 36) : D(DesignW - 14 - 42, 138, 44, 32);
            // 숫자 위에 마우스가 있으면 누를 수 있다는 표시 (밑줄)
            if (on && hot == Part.Value && !locked)
            {
                var vr = ValueRect;
                using (var p = new Pen(Theme.TextDim, Math.Max(1f, u)) { DashStyle = DashStyle.Dot })
                    g.DrawLine(p, vr.X + 8 * u, vr.Bottom - 3 * u, vr.Right - 2 * u, vr.Bottom - 3 * u);
            }
            if (quiet && on)
                Theme.DrawText(g, "음소거", Theme.UiFont, 12f * u, FontStyle.Bold, Theme.Off, valR, StringAlignment.Far);
            else
                Theme.DrawText(g, value < 0 ? "—" : value.ToString(), Theme.NumberFont, (sound ? 22 : 19) * u, FontStyle.Regular,
                               on ? Theme.Text : Theme.TextFaint, valR, StringAlignment.Far);
        }

        void PaintSpinner(Graphics g, RectangleF box, float u)
        {
            float w = Math.Max(2f, 2.2f * u);
            box.Inflate(-w / 2, -w / 2);
            using (var track = new Pen(Theme.Border, w)) g.DrawEllipse(track, box);
            using (var arc = new Pen(accent == Theme.Light ? Theme.On : accent, w) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawArc(arc, box, spin, 100);
        }

        // ---- 마우스 ----

        void SetHot(Part p)
        {
            if (p == hot) return;
            hot = p;
            bool clickable = !locked && (p == Part.Toggle || p == Part.Mute || p == Part.Output || (p == Part.Slider && levelOn) || (p == Part.Sync && syncOn) || p == Part.Schedule);
            Cursor = !locked && p == Part.Value ? Cursors.IBeam : clickable ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging) SetFromX(e.X); else SetHot(HitTest(e.Location));
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { if (!dragging) SetHot(Part.None); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            var a = Picked; if (a != null) a();
            if (locked) return;
            var part = HitTest(e.Location);
            if (part == Part.Slider && levelOn) { dragging = true; Capture = true; SetFromX(e.X); }
            else down = part;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (dragging) { dragging = false; Capture = false; SetHot(HitTest(e.Location)); Invalidate(); return; }
            var part = HitTest(e.Location);
            if (!locked && part == down)
            {
                if (part == Part.Toggle) { var a = PowerClicked; if (a != null) a(); }
                else if (part == Part.Mute) { var a = MuteClicked; if (a != null) a(); }
                else if (part == Part.Value) { var a = ValueClicked; if (a != null) a(); }
                else if (part == Part.Sync && syncOn) { var a = SyncClicked; if (a != null) a(); }
                else if (part == Part.Schedule) { var a = ScheduleClicked; if (a != null) a(); }
                else if (part == Part.Output) { var a = OutputClicked; var r = OutputRect; if (a != null) a(PointToScreen(new Point((int)r.X, (int)r.Bottom + 4))); }
            }
            down = Part.None;
        }

        public Point OutputMenuPoint { get { var r = OutputRect; return PointToScreen(new Point((int)r.X, (int)r.Bottom + 4)); } }

        void SetFromX(int x)
        {
            float t = (x - TrackX0) / Math.Max(1f, TrackX1 - TrackX0);
            int v = (int)Math.Round(Math.Max(0, Math.Min(1, t)) * 100);
            if (v == value) return;
            value = v;
            Invalidate();
            var a = ValueChanging; if (a != null) a(v);
        }
    }

    // 단추(PillButton)는 SideMonitorSwitch.Controls.cs (V_2.13)

    // 메뉴 (출력 장치 · 트레이 · 위젯). 이름은 V_2 때 그대로지만 V_2.16 부터 밝은 화면도 Theme 색을 그때그때 읽어 따른다
    class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        class Colors : ProfessionalColorTable
        {
            public override Color MenuItemSelected { get { return Theme.SurfaceHover; } }
            public override Color MenuItemSelectedGradientBegin { get { return Theme.SurfaceHover; } }
            public override Color MenuItemSelectedGradientEnd { get { return Theme.SurfaceHover; } }
            public override Color MenuItemBorder { get { return Theme.BorderHover; } }
            public override Color MenuBorder { get { return Theme.Border; } }
            public override Color ToolStripDropDownBackground { get { return Theme.Surface; } }
            public override Color ImageMarginGradientBegin { get { return Theme.Surface; } }
            public override Color ImageMarginGradientMiddle { get { return Theme.Surface; } }
            public override Color ImageMarginGradientEnd { get { return Theme.Surface; } }
            public override Color SeparatorDark { get { return Theme.Divider; } }
            public override Color SeparatorLight { get { return Theme.Divider; } }
            public override Color CheckBackground { get { return Theme.Surface; } }
            public override Color CheckSelectedBackground { get { return Theme.SurfaceHover; } }
            public override Color CheckPressedBackground { get { return Theme.SurfaceHover; } }
        }

        public DarkMenuRenderer() : base(new Colors()) { RoundedEdges = false; }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            var mi = e.Item as ToolStripMenuItem;
            bool shortcutPart = mi != null && !string.IsNullOrEmpty(mi.ShortcutKeyDisplayString) && e.Text == mi.ShortcutKeyDisplayString;
            e.TextColor = !e.Item.Enabled ? Theme.TextFaint : shortcutPart ? Theme.TextDim : Theme.Text;
            base.OnRenderItemText(e);
        }

        // 켜진 메뉴 항목: 체크박스(DarkCheck)와 같은 초록 둥근 칸 + ✓ (V_2.14)
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var r = e.ImageRectangle;
            float s = Math.Max(Math.Min(r.Width, r.Height) * 0.9f, e.Item.Height * 0.52f);   // 메뉴 그림 칸은 배율을 따라 커지지 않아 줄 높이로 정한다
            var box = new RectangleF(r.X + (r.Width - s) / 2, r.Y + (r.Height - s) / 2, s, s);
            Theme.Prepare(e.Graphics);
            Theme.FillRound(e.Graphics, box, s * 0.25f, e.Item.Enabled ? Theme.On : Theme.Border);
            Draw.Check(e.Graphics, box, Theme.Bg, Math.Max(1.6f, s * 0.12f));
        }

        // 메뉴 바깥 테두리 · 구분선도 둥근 창과 같은 색으로
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            var b = e.Item.ContentRectangle;
            int y = b.Y + b.Height / 2;
            using (var p = new Pen(Theme.Divider)) e.Graphics.DrawLine(p, b.X + 8, y, b.Right - 8, y);
        }
    }

    partial class MainForm : Form
    {
        // 타일 순서 = 키 번호 = 책상 배치: 1 왼쪽 모니터, 2 노트북, 3 오른쪽 모니터, 4 소리
        static readonly int[] TargetOf = { 1, 3, 2, 4 };   // 값 대상: 1 왼쪽 밝기, 2 오른쪽 밝기, 3 노트북 밝기, 4 음량
        static readonly int[] SideOf = { 1, 0, 2, 0 };     // 전원 대상 모니터 (0 = 없음)

        readonly float scale;
        bool busy, refreshing, loaded, writing;
        bool muteBusy;   // 음소거 바꾸는 중 (V_2.19)

        // 마지막으로 읽은 상태
        Dictionary<int, SideMonitor> sides = new Dictionary<int, SideMonitor>();
        Dictionary<int, int> powers = new Dictionary<int, int>();
        Dictionary<int, int> brights = new Dictionary<int, int>();   // 1 왼쪽, 2 오른쪽, 3 노트북
        int volume = -1;
        bool muted;
        List<AudioDevice> outputs = new List<AudioDevice>();

        // 밝기·음량 쓰기: 끌어도 마지막 값만 쓰도록 대상마다 "원하는 값"을 따로 둔다
        readonly Dictionary<int, LevelTarget> targets = new Dictionary<int, LevelTarget>();
        readonly object levelLock = new object();

        readonly DeviceTile[] tiles = new DeviceTile[4];
        int selected;   // 0 = 고른 타일 없음
        readonly Label lblGreeting, lblSummary, lblMessage;
        readonly PillButton btnStart, btnLeave, btnHibernate;
        readonly PillButton btnLook;   // 화면 모양: 따라가기 → 밝게 → 어둡게 (V_2.18)
        readonly ToolTip tips = MakeTips();

        static ToolTip MakeTips() { var t = new ToolTip(); DarkTip.Apply(t); return t; }   // 어두운 말풍선 (V_2.14)
        readonly ContextMenuStrip outputMenu = new ContextMenuStrip();
        readonly Timer messageTimer = new Timer { Interval = 5000 };
        // 숫자 직접 입력 (V_2.4): 타일의 숫자를 누르면 이 칸이 그 자리에 겹쳐 나온다
        readonly TextBox valueEditor = new TextBox();
        int editIdx = -1;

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
            ClientSize = new Size(S(620), S(462));
            KeyPreview = true;
            DoubleBuffered = true;

            // ---- 윗줄 ----
            lblGreeting = AddLabel("", 16f, FontStyle.Bold, Theme.Text, 22, 16, 300, 32);
            lblSummary = AddLabel("상태 확인 중…", 10f, FontStyle.Regular, Theme.TextDim, 23, 48, 300, 22);
            btnHibernate = AddPill(Glyph.Power, "", Theme.Power, 620 - 22 - 42, 22, 42, 38, delegate { Hibernate(); });
            btnLeave = AddPill(Glyph.Moon, "퇴근", Theme.Off, 456, 22, 92, 38, delegate { BeginLeaveCountdown(); });
            btnStart = AddPill(Glyph.Play, "작업 시작", Theme.On, 332, 22, 116, 38, delegate { TrayStartWork(true); });
            btnStart.Kind = ButtonKind.Primary;   // 가장 자주 쓰는 단추는 색을 채운다 (V_2.13)
            tips.SetToolTip(btnHibernate, "최대 절전 모드 (바로)");
            tips.SetToolTip(btnLeave, "5초 뒤 퇴근: 설정 저장 · 모니터 끄기 · 음소거 · 최대 절전  (Copilot 키)");
            tips.SetToolTip(btnStart, "퇴근 때 설정으로 되돌리기  (Ctrl + Copilot 키)");

            // ---- 타일 ----
            tiles[0] = AddTile(TileKind.Monitor, 1, Theme.Light, 22, 84, 184, 196);
            tiles[1] = AddTile(TileKind.Laptop, 2, Theme.Light, 218, 84, 184, 196);
            tiles[2] = AddTile(TileKind.Monitor, 3, Theme.Light, 414, 84, 184, 196);
            tiles[3] = AddTile(TileKind.Sound, 4, Theme.Sound, 22, 292, 576, 112);

            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                tiles[i].Picked += delegate { CommitEdit(); Select(idx + 1); };
                tiles[i].ValueClicked += delegate { BeginEdit(idx); };
                tiles[i].ValueChanging += delegate (int v) { SetLevel(TargetOf[idx], v); };
                if (SideOf[i] > 0) tiles[i].PowerClicked += delegate { TogglePower(SideOf[idx]); };
                tiles[i].SyncClicked += delegate { CommitEdit(); SyncBrightness(); };
                tiles[i].ScheduleClicked += delegate { OpenSchedule(); };
            }
            tiles[3].MuteClicked += delegate { ToggleMute(); };
            tiles[3].OutputClicked += delegate (Point p) { ShowOutputMenu(p); };

            // ---- 아래 줄 ----
            lblMessage = AddLabel("", 9.5f, FontStyle.Regular, Theme.TextDim, 22, 424, 532, 28);
            // 화면 모양 단추 (V_2.18): 트레이 메뉴에만 있어 찾기 어려웠다 → 아래 줄 오른쪽 끝, 누를 때마다 다음 모양
            btnLook = AddPill(Glyph.Auto, "", Theme.Light, 620 - 22 - 36, 421, 36, 34, delegate { SetThemeMode((Theme.Mode + 1) % 3); });
            btnLook.Kind = ButtonKind.Quiet;
            UpdateLookButton();

            outputMenu.Renderer = new DarkMenuRenderer();
            outputMenu.ShowImageMargin = true;
            outputMenu.Font = new Font(Theme.UiFont, 10f);
            messageTimer.Tick += delegate { messageTimer.Stop(); ShowHint(); };

            valueEditor.Visible = false;
            valueEditor.BorderStyle = BorderStyle.FixedSingle;
            valueEditor.BackColor = Theme.Inset;
            valueEditor.ForeColor = Theme.Text;
            valueEditor.TextAlign = HorizontalAlignment.Right;
            valueEditor.MaxLength = 3;
            valueEditor.ShortcutsEnabled = false;
            valueEditor.KeyPress += delegate (object s, KeyPressEventArgs e) { if (!char.IsDigit(e.KeyChar) && !char.IsControl(e.KeyChar)) e.Handled = true; };
            valueEditor.LostFocus += delegate { CommitEdit(); };
            Controls.Add(valueEditor);
            // 타일 밖(빈 곳 · 글자 · 윗줄 단추)을 누르거나 창을 떠나도 입력한 값을 적용한다
            MouseDown += delegate { CommitEdit(); };
            Deactivate += delegate { CommitEdit(); };
            foreach (Control c in Controls) if (c is Label || c is PillButton) c.MouseDown += delegate { CommitEdit(); };

            Render();
            ShowHint();
            Activated += delegate { RefreshAll(); };
        }

        // ================= 화면 구성 도우미 =================

        int S(float v) { return (int)Math.Round(v * scale); }
        Rectangle R(int x, int y, int w, int h) { return new Rectangle(S(x), S(y), S(w), S(h)); }

        Label AddLabel(string text, float size, FontStyle style, Color color, int x, int y, int w, int h)
        {
            var l = new Label
            {
                Text = text, Font = new Font(Theme.UiFont, size, style), ForeColor = color, BackColor = Color.Transparent,
                AutoSize = false, Bounds = R(x, y, w, h), TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false, AutoEllipsis = true
            };
            Controls.Add(l);
            return l;
        }

        PillButton AddPill(string glyph, string text, Color accent, int x, int y, int w, int h, EventHandler click)
        {
            var b = new PillButton(glyph, text, accent) { Bounds = R(x, y, w, h) };
            b.Click += click;
            Controls.Add(b);
            return b;
        }

        DeviceTile AddTile(TileKind kind, int number, Color accent, int x, int y, int w, int h)
        {
            var t = new DeviceTile(kind, number, accent) { Bounds = R(x, y, w, h) };
            Controls.Add(t);
            return t;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.TitleBar(Handle);   // 밝게 · 어둡게 (V_2.16)
            RegisterHotkeys();   // 손잡이가 다시 만들어졌을 때 전역 단축키 다시 걸기 (V_2.6)
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { messageTimer.Dispose(); tips.Dispose(); outputMenu.Dispose(); }
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var p = new Pen(Theme.Divider, Math.Max(1, S(1))))
                e.Graphics.DrawLine(p, S(22), S(416), ClientSize.Width - S(22), S(416));
        }

        // ================= 그리기 =================

        void Render()
        {
            lblGreeting.Text = Greeting();
            lblSummary.Text = Summary();
            bool scene = SceneControl.Running;
            btnStart.Enabled = btnLeave.Enabled = btnHibernate.Enabled = !busy && !scene;
            bool lockAll = busy || scene || !loaded;

            for (int i = 0; i < 3; i++)
            {
                var t = tiles[i];
                int side = SideOf[i], key = TargetOf[i];
                int b;
                bool hasBright = brights.TryGetValue(key, out b) && b >= 0;
                if (side > 0)
                {
                    SideMonitor m;
                    bool present = sides.TryGetValue(side, out m);
                    int p = -1;
                    if (present && !powers.TryGetValue(side, out p)) p = -1;
                    string st; Color sc;
                    if (!loaded) { st = "확인 중…"; sc = Theme.TextFaint; }
                    else if (!present) { st = "연결 안 됨"; sc = Theme.TextFaint; }
                    else { st = MonitorControl.PowerText(p); sc = Theme.StateColor(p); }
                    t.SetInfo(Names.Monitor(side), present ? m.Model : (loaded ? "모니터를 찾지 못했어요" : ""), st, sc, loaded && present, present || !loaded);
                    t.SetToggle(p == 1, p >= 1);
                    t.SetLevel(hasBright ? b : -1, present && hasBright && p == 1);
                }
                else
                {
                    // 아랫줄 = 시간대 자동 밝기 상태 (누르면 일정 창) (V_2.11)
                    Color sc = Theme.TextDim;
                    string st = !loaded ? "확인 중…" : hasBright ? AutoBrightText(out sc) : "밝기를 읽지 못했어요";
                    t.SetInfo(Names.Laptop, "내장 화면", st, !loaded ? Theme.TextDim : hasBright ? sc : Theme.Warn, false, true);
                    t.SetLevel(hasBright ? b : -1, hasBright);
                    t.SetSync(loaded && hasBright && SyncTargets().Count > 0);
                }
                t.Locked = lockAll;
            }

            var s = tiles[3];
            s.SetInfo("소리", "", "", Theme.TextDim, false, true);
            s.SetSound(loaded ? DefaultOutputShort() : "확인 중…", muted);
            s.SetLevel(volume, volume >= 0);
            s.Locked = lockAll;
            UpdateMinis();   // 미니 위젯 · 트레이 팝업 (V_2.1)
        }

        static string Greeting()
        {
            int h = DateTime.Now.Hour;
            if (h < 5) return "늦은 밤이에요";
            if (h < 11) return "좋은 아침이에요";
            if (h < 17) return "좋은 오후예요";
            if (h < 22) return "좋은 저녁이에요";
            return "늦은 밤이에요";
        }

        string Summary()
        {
            if (SceneControl.Running) return "장면을 실행하는 중…";
            if (!loaded) return "상태 확인 중…";
            int on = 0;
            foreach (var kv in powers) if (kv.Value == 1) on++;
            string mon = sides.Count == 0 ? "모니터 없음" : "모니터 " + on + "/" + sides.Count + "대 켜짐";
            string snd = volume < 0 ? "소리 응답 없음" : muted ? "음소거" : "소리 → " + DefaultOutputShort();
            return mon + "  ·  " + snd;
        }

        string Hint
        {
            get
            {
                switch (selected)
                {
                    case 1: case 3: return Names.Monitor(SideOf[selected - 1]) + "  ·  ←→ 밝기 (Shift 1씩)  ·  Space 켜기/끄기  ·  Esc 선택 풀기";
                    case 2: return Names.Laptop + "  ·  ←→ 밝기 (Shift 1씩)  ·  Esc 선택 풀기";
                    case 4: return "소리  ·  ←→ 음량 (Shift 1씩)  ·  Space 음소거  ·  O 출력 장치  ·  Esc 선택 풀기";
                }
                return "1 · 2 · 3 · 4 로 고르기  ·  막대는 끌거나 휠로  ·  숫자를 누르면 직접 입력  ·  Esc 숨기기";
            }
        }

        // 화면 모양 바꾸기: 큰 창 단추 · 트레이 메뉴가 같이 쓴다 (V_2.18)
        void SetThemeMode(int mode)
        {
            Theme.Mode = mode;
            Theme.Restyle();   // 실제 색이 바뀔 때만 다시 칠한다 (예: Windows 가 밝은데 따라가기 → 밝게 는 그대로)
            UpdateLookButton();
            string now = mode == 0 ? (Theme.IsDark ? "  (지금 Windows: 어둡게)" : "  (지금 Windows: 밝게)") : "";
            ShowMessage("화면 모양: " + Theme.ModeNames[mode] + now, Theme.TextDim, true);
        }

        void UpdateLookButton()
        {
            int m = Theme.Mode;
            btnLook.GlyphText = m == 1 ? Glyph.Bright : m == 2 ? Glyph.Moon : Glyph.Auto;
            tips.SetToolTip(btnLook, "화면 모양: " + Theme.ModeNames[m] + "  ·  누르면 " + Theme.ModeNames[(m + 1) % 3]);
        }

        void ShowHint()
        {
            if (!messageTimer.Enabled) { lblMessage.Text = Hint; lblMessage.ForeColor = Theme.TextFaint; }
        }

        void ShowMessage(string text, Color color, bool autoClear)
        {
            lblMessage.Text = text;
            lblMessage.ForeColor = color;
            messageTimer.Stop();
            if (autoClear) messageTimer.Start();
        }

        void Select(int n)
        {
            selected = n;
            for (int i = 0; i < 4; i++) tiles[i].Selected = i + 1 == n;
            messageTimer.Stop();
            ShowHint();
        }

        // ================= 키보드 · 휠 =================

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (editIdx >= 0)
            {
                Keys k = keyData & Keys.KeyCode;
                if (k == Keys.Enter) { CommitEdit(); return true; }
                if (k == Keys.Escape) { CancelEdit(); return true; }
                return base.ProcessCmdKey(ref msg, keyData);
            }
            if ((keyData & (Keys.Control | Keys.Alt)) != 0) return base.ProcessCmdKey(ref msg, keyData);
            bool shift = (keyData & Keys.Shift) != 0;
            switch (keyData & Keys.KeyCode)
            {
                case Keys.D1: case Keys.NumPad1: Select(1); return true;
                case Keys.D2: case Keys.NumPad2: Select(2); return true;
                case Keys.D3: case Keys.NumPad3: Select(3); return true;
                case Keys.D4: case Keys.NumPad4: Select(4); return true;
                case Keys.Left: case Keys.Down: Nudge(shift ? -1 : -5); return true;
                case Keys.Right: case Keys.Up: Nudge(shift ? 1 : 5); return true;
                // Enter 는 쓰지 않는다: 숫자를 입력하고 Enter 를 한 번 더 누르면 모니터가 꺼지는 사고가 나서 (V_2.4)
                case Keys.Space: PressSelected(); return true;
                case Keys.M: ToggleMute(); return true;
                case Keys.O: ShowOutputMenu(tiles[3].OutputMenuPoint); return true;
                case Keys.F5: RefreshAll(); return true;
                case Keys.Escape: if (selected > 0) Select(0); else Hide(); return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            var p = PointToClient(Cursor.Position);
            for (int i = 0; i < 4; i++)
            {
                if (!tiles[i].Bounds.Contains(p)) continue;
                if (!tiles[i].LevelEnabled) return;
                if (selected != i + 1) Select(i + 1);
                SetLevel(TargetOf[i], tiles[i].Value + (e.Delta > 0 ? 2 : -2));
                return;
            }
        }

        void Nudge(int delta)
        {
            if (selected == 0) { ShowMessage("1 · 2 · 3 · 4 로 조절할 곳을 먼저 골라 주세요", Theme.Warn, true); return; }
            var t = tiles[selected - 1];
            if (!t.LevelEnabled) { ShowMessage(LevelOffReason(selected - 1), Theme.Warn, true); return; }
            SetLevel(TargetOf[selected - 1], t.Value + delta);
        }

        string LevelOffReason(int idx)
        {
            if (busy || SceneControl.Running) return "다른 작업이 끝난 뒤 다시 해 주세요";
            if (idx == 3) return "음량을 읽지 못했어요";
            int side = SideOf[idx], p;
            if (side > 0 && powers.TryGetValue(side, out p) && p != 1) return Names.Monitor(side) + "가 꺼져 있어 밝기를 바꿀 수 없어요";
            return Names.Target(TargetOf[idx]) + " 밝기를 읽지 못했어요";
        }

        void PressSelected()
        {
            if (selected == 0) return;
            int side = SideOf[selected - 1];
            if (side > 0) TogglePower(side);
            else if (selected == 4) ToggleMute();
        }

        // ================= 숫자 직접 입력 (V_2.4) =================

        void BeginEdit(int idx)
        {
            var t = tiles[idx];
            if (!t.LevelEnabled) return;
            if (selected != idx + 1) Select(idx + 1);
            editIdx = idx;
            var r = t.ValueRect;
            valueEditor.Font = new Font(Theme.NumberFont, t.Kind == TileKind.Sound ? 15f : 13f);
            valueEditor.Text = t.Value < 0 ? "" : t.Value.ToString();
            int w = (int)r.Width;
            valueEditor.Bounds = new Rectangle(t.Left + (int)r.X, t.Top + (int)(r.Y + (r.Height - valueEditor.Height) / 2), w, valueEditor.Height);
            valueEditor.Visible = true;
            valueEditor.BringToFront();
            valueEditor.Focus();
            valueEditor.SelectAll();
            ShowMessage("0~100 을 입력하고 Enter (다른 곳을 눌러도 적용)  ·  Esc 취소", Theme.TextDim, false);
        }

        // Enter · 다른 곳 누르기 · 창 떠나기 → 적용
        void CommitEdit()
        {
            if (editIdx < 0) return;
            int idx = editIdx;
            editIdx = -1;               // 숨길 때 다시 불리는 LostFocus 가 두 번 적용하지 않게 먼저 지운다
            string text = valueEditor.Text.Trim();
            valueEditor.Visible = false;
            messageTimer.Stop();
            int v;
            if (text.Length == 0 || !int.TryParse(text, out v)) { ShowHint(); return; }
            if (v > 100) v = 100;
            if (v == tiles[idx].Value) { ShowHint(); return; }
            SetLevel(TargetOf[idx], v);
        }

        void CancelEdit()
        {
            if (editIdx < 0) return;
            editIdx = -1;
            valueEditor.Visible = false;
            messageTimer.Stop();
            ShowHint();
        }

        // ================= 밝기·음량 =================

        LevelTarget Target(int key)
        {
            LevelTarget t;
            if (targets.TryGetValue(key, out t)) return t;
            if (key == 4)
            {
                t = new LevelTarget
                {
                    Title = "음량", Sound = true, Read = AudioControl.GetVolume,
                    // 음량을 바꾸면 음소거도 푼다 (Windows 음량 키와 같은 동작)
                    Write = delegate (int v) { bool ok = AudioControl.SetVolume(v); AudioControl.SetMute(false); return ok; },
                    Store = delegate (int v) { volume = v; muted = false; }
                };
                t.Pending = t.Written = volume;
            }
            else if (key == 3)
            {
                t = new LevelTarget
                {
                    Title = Names.Laptop + " 밝기",
                    Read = MonitorControl.ReadLaptopBrightness, Write = MonitorControl.SetLaptopBrightness,
                    Store = delegate (int v) { brights[3] = v; }
                };
            }
            else
            {
                SideMonitor m;
                if (!sides.TryGetValue(key, out m)) return null;
                int n = key;
                t = new LevelTarget
                {
                    Title = Names.Monitor(n) + " 밝기",
                    Read = delegate { int max; return MonitorControl.ReadBrightness(m, out max); },
                    Write = delegate (int v) { return MonitorControl.SetBrightness(m, v); },
                    Store = delegate (int v) { brights[n] = v; }
                };
            }
            if (key != 4) { int b; t.Pending = t.Written = brights.TryGetValue(key, out b) ? b : -1; }
            targets[key] = t;
            return t;
        }

        // 밝기 통일 (V_2.7): 켜져 있고 밝기를 읽을 수 있는 모니터 (1 왼쪽 · 2 오른쪽)
        List<int> SyncTargets()
        {
            var list = new List<int>();
            for (int side = 1; side <= 2; side++)
            {
                int p, b;
                if (!sides.ContainsKey(side)) continue;
                if (!powers.TryGetValue(side, out p) || p != 1) continue;
                if (!brights.TryGetValue(side, out b) || b < 0) continue;
                list.Add(side);
            }
            return list;
        }

        // 노트북 밝기를 켜진 모니터들에 똑같이 쓴다. 쓰기는 SetLevel 의 대기열을 그대로 탄다 (DDC 명령은 한 번에 하나씩)
        void SyncBrightness()
        {
            if (busy || SceneControl.Running) return;
            int lb;
            if (!brights.TryGetValue(3, out lb) || lb < 0) { ShowMessage(Names.Laptop + " 밝기를 읽지 못했어요", Theme.Warn, true); return; }
            var list = SyncTargets();
            if (list.Count == 0) { ShowMessage("켜져 있는 모니터가 없어요", Theme.Warn, true); return; }
            int changed = 0;
            foreach (int side in list)
            {
                int b; brights.TryGetValue(side, out b);
                if (b == lb) continue;
                SetLevel(side, lb);
                changed++;
            }
            if (changed == 0) ShowMessage("이미 모두 같은 밝기예요 (" + lb + ")", Theme.TextDim, true);
            else ShowMessage("모니터 밝기를 " + Names.Laptop + "과 같게 맞추는 중… (" + lb + ")", Theme.Light, false);
        }

        // 화면은 바로 바꾸고, 장치에는 백그라운드에서 마지막 값만 쓴다
        void SetLevel(int key, int v)
        {
            if (busy || SceneControl.Running) return;
            var t = Target(key);
            if (t == null) return;
            NoteManualLevel(key);   // 직접 바꿈 → 이 대상은 다음 시간대까지 자동 밝기 멈춤 (V_2.11)
            v = Math.Max(0, Math.Min(100, v));
            t.Store(v);
            lock (levelLock) t.Pending = v;
            Render();
            if (!writing) StartWriter(t);
        }

        // 한 번에 하나의 대상만 쓴다 (DDC 명령이 겹치지 않도록). 끝나면 남은 값이 있는 대상을 찾아 이어서 쓴다.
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
                    bool more;
                    lock (levelLock) more = t.Pending != t.Written;
                    if (failed)
                    {
                        lock (levelLock) { t.Pending = t.Written; }
                        ShowMessage(t.Title + " — 응답이 없어요. 다시 시도해 주세요.", Theme.Warn, true);
                    }
                    else if (last >= 0 && !more)
                    {
                        int final = read >= 0 ? read : last;
                        t.Store(final);
                        ShowMessage("✓  " + t.Title + " " + final, t.Accent, true);
                    }

                    LevelTarget next = null;
                    lock (levelLock) foreach (var x in targets.Values) if (x.Pending != x.Written) { next = x; break; }
                    if (next != null && !failed) { StartWriter(next); return; }
                    Render();
                    if (failed) RefreshAll();
                });
            });
        }

        // 화면에 남은 값이 아니라 지금 읽은 음소거를 뒤집는다 (V_2.19): 노트북 음소거 키 · Windows 음량 창으로 바꾼 뒤에는
        // 남은 값이 틀려 첫 누름이 같은 상태를 다시 쓰고 '음소거했어요' 라고 잘못 알렸다.
        void ToggleMute()
        {
            if (busy || SceneControl.Running || volume < 0 || muteBusy) return;
            muteBusy = true;   // 빠르게 두 번 누르면 둘 다 같은 값을 읽고 같은 쪽으로 바꾸므로, 앞의 것이 끝날 때까지 받지 않는다
            bool cached = muted;
            ThreadPool.QueueUserWorkItem(delegate
            {
                // 읽기와 쓰기를 같은 장치 하나에서 (그 사이 기본 출력이 바뀌어도 다른 장치에 쓰지 않게)
                bool read, now;
                bool ok = AudioControl.ToggleMute(out read, out now);
                if (!read) { now = !cached; ok = AudioControl.SetMute(now); }   // 못 읽었을 때만 화면 값을 믿는다
                OnUi(delegate
                {
                    muteBusy = false;
                    if (ok) { muted = now; ShowMessage(now ? "음소거했어요" : "✓  음소거를 풀었어요", Theme.Sound, true); }
                    else
                    {
                        if (read) muted = now;   // 바꾸지는 못했어도 방금 읽은 상태는 맞다
                        ShowMessage("음소거를 바꾸지 못했어요", Theme.Warn, true);
                    }
                    Render();
                });
            });
        }

        // ================= 출력 장치 =================

        void ShowOutputMenu(Point screenPt)
        {
            if (busy || SceneControl.Running || !loaded) return;
            if (selected != 4) Select(4);
            outputMenu.Items.Clear();
            if (outputs.Count == 0)
            {
                outputMenu.Items.Add(new ToolStripMenuItem("출력 장치가 없어요") { Enabled = false });
            }
            foreach (var d in outputs)
            {
                var dev = d;
                var item = new ToolStripMenuItem(OutputName(d)) { Checked = d.IsDefault, ShortcutKeyDisplayString = OutputDetail(d) };
                item.Click += delegate { SwitchOutput(dev); };
                outputMenu.Items.Add(item);
            }
            outputMenu.Show(screenPt);
        }

        void SwitchOutput(AudioDevice d)
        {
            string dname = OutputName(d);
            if (d.IsDefault) { ShowMessage("이미 " + dname + Names.Ro(dname) + " 나오고 있어요", Theme.TextDim, true); return; }
            if (busy || SceneControl.Running) return;

            busy = true;
            tiles[3].Busy = true;
            Render();
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool ok = AudioControl.SetDefaultOutput(d.Id);
                List<AudioDevice> list = null;
                try { list = AudioControl.ListOutputs(); } catch { }
                OnUi(delegate
                {
                    busy = false;
                    tiles[3].Busy = false;
                    if (list != null) SetOutputs(list);
                    if (ok) ShowMessage("✓  소리를 " + dname + Names.Ro(dname) + " 바꿨어요", Theme.On, true);
                    else ShowMessage("출력 장치를 바꾸지 못했어요", Theme.Warn, true);
                    Render();
                    RefreshAll();
                });
            });
        }

        string DefaultOutputShort()
        {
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

        // 메뉴 오른쪽 흐린 글자: 모니터는 모델명, 노트북은 "내장 스피커", 그 밖은 드라이버 이름
        string OutputDetail(AudioDevice d)
        {
            int side = OutputSide(d);
            if (side > 0) return sides[side].Model;
            if (IsLaptopSpeaker(d)) return "내장 스피커";
            return DriverName(d.Name);
        }

        // 출력 장치 순서도 책상 배치: 왼쪽 모니터 · 노트북 · 오른쪽 모니터 · 그 밖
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

        // ================= 전원 =================

        // 단축키 · 위젯 · 큰 창이 같이 쓴다. 켤지 끌지는 화면에 남은 값이 아니라 지금 읽은 전원으로 정한다 (V_2.19):
        // 큰 창이 숨어 있는 동안 모니터가 스스로 대기에 들어가면 남은 값은 '켜짐' 이라, 켜려고 눌러도 끄기로 판단했었다.
        void TogglePower(int sideNo)
        {
            if (busy || SceneControl.Running) return;
            busy = true;
            var tile = tiles[sideNo == 1 ? 0 : 2];
            tile.Busy = true;
            Render();
            string name = Names.Monitor(sideNo);
            ShowMessage(name + " 전원을 확인하는 중…  잠시만 기다려 주세요", Theme.TextDim, false);

            ThreadPool.QueueUserWorkItem(delegate
            {
                // 화면 구성이 바뀌면 모니터 핸들도 바뀌므로 실행할 때마다 다시 찾는다.
                SideMonitor target;
                bool found = MonitorControl.FindSideMonitors().TryGetValue(sideNo, out target);
                // 켜짐을 확인했을 때만 끈다(대기 04). 대기 중이거나 응답이 없으면 켜기(01)를 보낸다 — 켜진 모니터에 켜기는 해가 없다.
                int current = found ? MonitorControl.ReadPower(target) : -1;
                bool on = current != 1;
                bool ok = found && MonitorControl.SetPower(target, on);
                // 켜고 끈 직후에는 몇 초간 DDC 응답이 없으므로, 새 상태가 읽힐 때까지 기다린다 (V_1.4)
                int settled = ok ? MonitorControl.SettlePower(target, on) : current;
                Thread.Sleep(300);

                OnUi(delegate
                {
                    busy = false;
                    tile.Busy = false;
                    if (found) powers[sideNo] = settled;
                    // 상태를 못 읽어 켜기를 시도한 경우: 끄려고 누른 사람이 '켰어요' 만 보면 헷갈린다
                    string guess = current < 0 ? "  (전원 상태를 읽지 못해 켜기를 시도했어요)" : "";
                    if (!found) ShowMessage(name + "를 찾지 못했어요.", Theme.Warn, true);
                    // 성공은 명령을 보낸 것이 아니라, 다시 읽은 상태가 원하는 상태일 때만 (V_1.5, Codex 검토 6번)
                    else if (ok && MonitorControl.AlreadyInState(settled, on)) ShowMessage("✓  " + name + "를 " + (on ? "켰어요." : "껐어요.") + guess, on ? Theme.On : Theme.Text, true);
                    else if (ok && settled < 0) ShowMessage(name + "에 " + (on ? "켜기" : "끄기") + " 명령은 보냈지만 상태를 확인하지 못했어요." + guess, Theme.Warn, true);
                    else if (ok) ShowMessage(name + "에 명령을 보냈지만 아직 " + (on ? "켜지지" : "꺼지지") + " 않았어요. 다시 시도해 주세요.", Theme.Warn, true);
                    else ShowMessage(name + "가 응답하지 않았어요. 다시 시도해 주세요.", Theme.Warn, true);
                    Render();
                    RefreshAll();
                    // 막 켜진 모니터는 몇 초간 밝기를 읽지 못할 수 있다 → 5초 뒤 한 번 더 읽는다
                    if (on && ok) RefreshLater(5000);
                });
            });
        }

        void RefreshLater(int ms)
        {
            var again = new Timer { Interval = ms };
            again.Tick += delegate { again.Stop(); again.Dispose(); RefreshAll(); };
            again.Start();
        }

        // ================= 최대 절전 모드 =================

        // 윗줄 단추: 확인 없이 바로 최대 절전 모드. 깨어나면 이 함수가 돌아오므로 상태를 다시 읽는다.
        void Hibernate()
        {
            if (busy || SceneControl.Running) return;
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
            if (refreshing || busy || writing || SceneControl.Running) return;
            refreshing = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                var all = MonitorControl.EnumMonitors();
                var found = MonitorControl.SidesFrom(all);   // 처음 설정을 마쳤으면 고른 모니터, 아니면 위치로 (V_2.12)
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
                    // 밝기 · 음량을 쓰는 중이면 화면이 가진 값이 더 새롭다
                    if (!writing)
                    {
                        brights = br;
                        volume = vol;
                        targets.Clear();   // 모니터 핸들이 바뀌었을 수 있으므로 다음에 다시 만든다
                    }
                    muted = mute;
                    Render();
                    CheckNewMonitors(all);
                });
            });
        }

        void OnUi(MethodInvoker action)
        {
            try { if (!IsDisposed && IsHandleCreated) BeginInvoke(action); }
            catch (InvalidOperationException) { }
        }
    }
}
