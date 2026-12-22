// 깜빡이 미니 위젯 (V_2.1, V_2.2 · V_2.3 에서 간소화)
//   떠 있는 위젯: 메인 창을 최소화하면 나타나는 작은 창. 항상 위에 있고, 윗줄을 끌어 옮기면 화면 가장자리에 붙는다.
//                 눌러도 포커스를 빼앗지 않는다 (쓰던 창의 글자 입력이 끊기지 않게).
//   트레이 팝업: 알림 영역 아이콘을 왼쪽 클릭하면 작업 표시줄 옆에 뜨고, 다른 곳을 누르면 닫힌다.
//   두 창 모두 그림 단추 3개만: 왼쪽 모니터 · 오른쪽 모니터 켜기/끄기, 소리 켜기/음소거. 그림을 누르면 바뀐다 (V_2.3)
//   배치 = 책상 순서 (V_2.5): [왼쪽 모니터] [소리] [오른쪽 모니터] — 자리로 좌우를 알 수 있어 색 구분은 없앰.
//   색은 상태만 나타낸다: 켜짐 = 초록, 꺼짐 = 회색, 음소거 = 빨강, 응답 없음 = 주황 (대시보드 스위치와 같은 뜻)
//   안 쓸 때 흐리게 (V_2.8): 떠 있는 위젯은 마우스가 없으면 반투명, 마우스를 올리거나 상태가 바뀌면(단축키 등) 잠깐 또렷하게.
//   휠로 밝기 · 음량 (V_2.9): 모니터 단추 위에서 휠 = 그 모니터 밝기 ±5, 소리 단추 위에서 휠 = 음량 ±2. 단추에 숫자가 잠깐 뜬다.
//   가장자리 자동 숨김 (V_2.10): 화면 바깥 가장자리에 붙여 두면 얇은 줄만 남기고 밖으로 숨고, 마우스를 대면 나온다.
//                 옆 화면과 이어진 가장자리 · 자동 숨김 작업 표시줄이 있는 가장자리에서는 숨지 않는다.
//   출력 장치 · 장면은 큰 창에서. 상태 · 장치 조작은 모두 MainForm 이 맡는다.
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SideMonitorSwitch
{
    // 미니 창의 스위치 한 줄
    class MiniRow
    {
        public string Glyph, Name, Status;
        public Color StatusColor;
        public bool Present = true;   // 모니터를 찾았는지 (못 찾으면 스위치 없음)
        public bool On, Known;        // 스위치 위치 / 상태를 알고 있는지
        public bool Busy;             // 이 줄의 장치를 바꾸는 중
        public bool Sound;            // 소리 단추 (꺼짐 = 음소거)
        public int Level = -1;        // 밝기 · 음량 (모르면 -1) (V_2.9)
        public bool LevelOn;          // 휠로 바꿀 수 있는지 (모니터가 켜져 있고 밝기를 앎)
    }

    // 미니 위젯 위치 · 켜짐 기억 (HKCU\Software\Kkambbagi)
    static class MiniSettings
    {
        const string KeyPath = @"Software\Kkambbagi";

        public static int Get(string name, int def)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(KeyPath))
                {
                    object v = k == null ? null : k.GetValue(name);
                    return v is int ? (int)v : def;
                }
            }
            catch { return def; }
        }

        public static void Set(string name, int value)
        {
            try { using (var k = Registry.CurrentUser.CreateSubKey(KeyPath)) k.SetValue(name, value, RegistryValueKind.DWord); }
            catch { }
        }
    }

    // 그림 단추 3개만 있는 작은 막대 (V_2.3): [⋮⋮] [왼쪽 모니터] [오른쪽 모니터] [소리]
    //   그림을 누르면 켜기/끄기 · 음소거. 켜짐 = 색 있는 그림, 꺼짐 = 흐린 그림, 응답 없음 = 주황 테두리.
    //   왼쪽 손잡이(⋮⋮)를 끌어 옮기고, 두 번 누르면 큰 창. 오른쪽 클릭 = 큰 창 열기 · 위젯 끄기.
    class MiniForm : Form
    {
        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        // 자동 숨김 작업 표시줄이 그 가장자리에 있는지 (ABM_GETAUTOHIDEBAREX) (V_2.10)
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int left, top, right, bottom; }
        [StructLayout(LayoutKind.Sequential)] struct APPBARDATA { public int cbSize; public IntPtr hWnd; public uint uCallbackMessage; public uint uEdge; public RECT rc; public IntPtr lParam; }
        [DllImport("shell32.dll")] static extern IntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);

        public readonly bool Floating;   // true = 떠 있는 위젯, false = 트레이 팝업
        readonly float u;                // 화면 배율
        MiniRow[] rows = new MiniRow[0];
        bool locked;
        float spin;
        readonly Timer spinTimer = new Timer { Interval = 30 };
        readonly ToolTip tip = new ToolTip { InitialDelay = 400, ShowAlways = true };   // 어둡게: 생성자에서 DarkTip.Apply (V_2.14)
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        DateTime hiddenAt = DateTime.MinValue;
        int hot = -1, down = -1;          // 단추 번호, -2 = 손잡이
        string tipText;

        // 안 쓸 때 흐리게 (V_2.8). 1.0 이 아니라 0.996: 투명 창 속성(WS_EX_LAYERED)을 켰다 껐다 하며 깜빡이지 않게
        const double FullOpacity = 0.996, IdleOpacity = 0.5;
        readonly Timer motion = new Timer { Interval = 120 };   // 마우스 위치를 보고 투명도를 조금씩 바꾼다
        DateTime showUntil = DateTime.MinValue;                  // 이때까지는 또렷하게 (상태가 바뀐 직후)
        bool moving, anyBusy;
        string lastSig;

        // 가장자리 자동 숨김 (V_2.10)
        const float StripD = 9;                  // 숨었을 때 남는 줄 두께 (설계 단위). V_2.15: 5 → 9, 너무 가늘어 꺼진 것처럼 보였다
        Point dockPos;                           // 나와 있을 때 자리 (붙인 자리)
        int hideEdge = -1;                       // 숨을 가장자리: 0 왼 · 1 위 · 2 오른 · 3 아래, -1 = 숨지 않음
        bool hiddenNow;
        DateTime lastInside = DateTime.Now;

        public static bool AutoHideOn
        {
            get { return MiniSettings.Get("MiniAutoHide", 1) == 1; }
            set { MiniSettings.Set("MiniAutoHide", value ? 1 : 0); }
        }

        public static bool FadeOn
        {
            get { return MiniSettings.Get("MiniFade", 1) == 1; }
            set { MiniSettings.Set("MiniFade", value ? 1 : 0); }
        }

        public event Action ExpandClicked, CloseClicked, Hovered;
        public event Action AutoHidden;   // 가장자리로 숨었을 때 (처음 한 번 알림용, V_2.15)
        public event Action<int> RowClicked;   // 단추 자리: 0 왼쪽 모니터, 1 소리, 2 오른쪽 모니터
        public event Action<int, int> RowWheel;   // (단추 자리, 휠 칸 수 +위 / -아래) (V_2.9)

        // 휠로 바꾼 값을 단추에 잠깐 보여 준다 (V_2.9)
        int wheelAcc, levelRow = -1;
        readonly Timer levelTimer = new Timer { Interval = 1500 };

        // 설계 단위 (화면 배율을 곱해 그린다)
        const float Pad = 6, GripW = 16, Btn = 40, Gap = 4;
        static float DesignW { get { return Pad + GripW + Gap + 3 * Btn + 2 * Gap + Pad; } }
        static float DesignH { get { return Pad + Btn + Pad; } }

        public MiniForm(bool floating, float scale)
        {
            Floating = floating;
            u = scale;
            Text = Theme.AppTitle;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            BackColor = Theme.Surface;
            AutoScaleMode = AutoScaleMode.None;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            ClientSize = new Size(Px(DesignW), Px(DesignH));
            spinTimer.Tick += delegate { spin = (spin + 14) % 360; Invalidate(); };
            levelTimer.Tick += delegate { levelTimer.Stop(); levelRow = -1; Invalidate(); };
            DarkTip.Apply(tip);

            menu.Renderer = new DarkMenuRenderer();
            menu.Font = new Font(Theme.UiFont, 10f);
            menu.Items.Add("큰 창 열기", null, delegate { var a = ExpandClicked; if (a != null) a(); });
            if (floating)
            {
                menu.Items.Add(new ToolStripSeparator());
                var miFade = new ToolStripMenuItem("안 쓸 때 흐리게");
                miFade.Click += delegate { FadeOn = !FadeOn; Tick(); };
                menu.Items.Add(miFade);
                var miHide = new ToolStripMenuItem("가장자리에 붙이면 숨기기");
                miHide.Click += delegate { AutoHideOn = !AutoHideOn; Tick(); };
                menu.Items.Add(miHide);
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("위젯 끄기", null, delegate { var a = CloseClicked; if (a != null) a(); });
                menu.Opening += delegate { miFade.Checked = FadeOn; miHide.Checked = AutoHideOn; };

                Opacity = FullOpacity;
                motion.Tick += delegate { Tick(); };
                VisibleChanged += delegate
                {
                    if (Visible) { Opacity = FullOpacity; Flash(1500); motion.Start(); }
                    else motion.Stop();
                };
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { spinTimer.Dispose(); motion.Dispose(); levelTimer.Dispose(); tip.Dispose(); menu.Dispose(); }
            base.Dispose(disposing);
        }

        int Px(float v) { return (int)Math.Round(v * u); }
        RectangleF D(float x, float y, float w, float h) { return new RectangleF(x * u, y * u, w * u, h * u); }

        protected override bool ShowWithoutActivation { get { return Floating; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80;                       // WS_EX_TOOLWINDOW: Alt+Tab · 작업 표시줄에 안 나옴
                if (Floating) cp.ExStyle |= 0x08000000;   // WS_EX_NOACTIVATE: 눌러도 포커스를 빼앗지 않음
                cp.ClassStyle |= 0x20000;                 // CS_DROPSHADOW
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                Theme.TitleBar(Handle);   // 테두리 색도 밝게 · 어둡게를 따른다 (V_2.16)
                int round = 2; Native.DwmSetWindowAttribute(Handle, 33, ref round, sizeof(int));   // Windows 11 둥근 모서리
            }
            catch { }
        }

        protected override void WndProc(ref Message m)
        {
            // 떠 있는 위젯은 눌러도 활성화되지 않는다 (MA_NOACTIVATE)
            if (Floating && m.Msg == 0x21) { m.Result = (IntPtr)3; return; }
            // 손잡이를 두 번 누르면 큰 창 (끌기용으로 제목 표시줄처럼 다루므로 비클라이언트 두 번 클릭으로 온다)
            if (m.Msg == 0xA3) { var a = ExpandClicked; if (a != null) a(); return; }
            if (m.Msg == 0x231) moving = true;   // WM_ENTERSIZEMOVE: 옮기는 동안은 또렷하게
            base.WndProc(ref m);
            // 끌어 옮기기가 끝나면 가장자리에 붙이고 위치를 기억한다
            if (Floating && m.Msg == 0x232) { moving = false; SnapToEdge(); }
        }

        // 팝업: 다른 곳을 누르면 닫힌다 (오른쪽 클릭 메뉴가 열려 있을 때는 제외)
        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (!Floating && Visible && !menu.Visible) { Hide(); hiddenAt = DateTime.Now; }
        }

        // 트레이 아이콘을 눌러 팝업이 닫힌 직후의 같은 클릭으로 다시 열리지 않게
        public bool JustHidden { get { return (DateTime.Now - hiddenAt).TotalMilliseconds < 400; } }

        // ---------------- 내용 ----------------

        public void SetData(MiniRow[] newRows, string sub, bool isLocked)
        {
            rows = newRows;
            locked = isLocked;
            anyBusy = false;
            var sig = new System.Text.StringBuilder();
            foreach (var r in rows)
            {
                if (r.Busy) anyBusy = true;
                sig.Append(r.Present ? 'p' : '-').Append(r.On ? '1' : '0').Append(r.Known ? 'k' : '?').Append(r.Busy ? 'b' : '.');
            }
            if (anyBusy) spinTimer.Start(); else spinTimer.Stop();
            // 켜짐/꺼짐이 바뀌면(단축키 · 트레이 · 큰 창) 잠깐 또렷하게 보여 준다
            string s = sig.ToString();
            if (Floating && lastSig != null && s != lastSig) Flash(1500);
            lastSig = s;
            if (hot >= 0 && hot < rows.Length) ShowTip(hot);   // 상태가 바뀌면 떠 있는 설명도 바꾼다
            Invalidate();
        }

        // ---------------- 흐리게 (V_2.8) ----------------

        // ms 동안 또렷하게
        public void Flash(int ms)
        {
            if (!Floating) return;
            var until = DateTime.Now.AddMilliseconds(ms);
            if (until > showUntil) showUntil = until;
            Tick();
        }

        // 마우스가 위에 있거나 · 옮기는 중 · 메뉴가 열림 · 바꾸는 중 · 방금 바뀜 → 또렷하게(+ 나와 있기), 아니면 반투명(+ 숨기)
        void Tick()
        {
            if (!Floating || !Visible) return;
            var now = DateTime.Now;
            bool inside = Bounds.Contains(Cursor.Position);
            if (inside) lastInside = now;
            bool hold = inside || moving || menu.Visible || anyBusy || now < showUntil;
            bool animating = false;

            // 자리: 바깥 가장자리에 붙어 있고 1.5초 동안 손대지 않으면 밖으로 미끄러져 숨는다 (V_2.10, V_2.15 에서 0.8 → 1.5초)
            if (!moving)
            {
                bool wantHide = AutoHideOn && hideEdge >= 0 && !hold && (now - lastInside).TotalMilliseconds > 1500;
                Point target = wantHide ? HiddenPos() : dockPos;
                if (Location != target)
                {
                    int dx = target.X - Left, dy = target.Y - Top;
                    // 남은 거리의 40% 씩 (최소 1px): 처음엔 빠르고 끝은 부드럽게
                    int sx = dx == 0 ? 0 : Math.Sign(dx) * Math.Max(1, (int)Math.Round(Math.Abs(dx) * 0.4));
                    int sy = dy == 0 ? 0 : Math.Sign(dy) * Math.Max(1, (int)Math.Round(Math.Abs(dy) * 0.4));
                    Location = new Point(Left + sx, Top + sy);
                    animating = true;
                }
                bool nowHidden = wantHide && Location == target;
                if (nowHidden != hiddenNow)
                {
                    hiddenNow = nowHidden;
                    if (hiddenNow) { ShowTip(-1); var a = AutoHidden; if (a != null) a(); }
                    Invalidate();
                }
            }

            // 투명도 (V_2.8). 숨어 있을 때는 남은 줄이 잘 보이게 또렷하게
            double want = hiddenNow || !FadeOn || hold ? FullOpacity : IdleOpacity;
            double op = Opacity, diff = want - op;
            if (Math.Abs(diff) > 0.01)
            {
                // 나타날 때는 빠르게, 흐려질 때는 천천히
                Opacity = op + (diff > 0 ? Math.Min(0.25, diff) : Math.Max(-0.06, diff));
                animating = true;
            }
            motion.Interval = animating ? 15 : 120;
        }

        // ---------------- 가장자리 자동 숨김 (V_2.10) ----------------

        // 숨었을 때 자리: 가장자리 밖으로 밀고 StripD 만큼만 안쪽에 남긴다
        Point HiddenPos()
        {
            var sb = System.Windows.Forms.Screen.FromPoint(new Point(dockPos.X + Width / 2, dockPos.Y + Height / 2)).Bounds;
            int s = Px(StripD);
            switch (hideEdge)
            {
                case 0: return new Point(sb.Left - Width + s, dockPos.Y);
                case 2: return new Point(sb.Right - s, dockPos.Y);
                case 1: return new Point(dockPos.X, sb.Top - Height + s);
                default: return new Point(dockPos.X, sb.Bottom - s);
            }
        }

        // 붙은 자리에서 숨을 가장자리를 고른다 (왼 · 오른 · 위 · 아래 순).
        // 화면 테두리에서 가까워야 하고(붙이기 간격 8 + 여유), 숨은 위젯이 옆 화면에 걸치지 않고, 자동 숨김 작업 표시줄이 없는 가장자리만.
        int FindHideEdge(Point pos)
        {
            var r = new Rectangle(pos, Size);
            var scr = System.Windows.Forms.Screen.FromRectangle(r);
            var sb = scr.Bounds;
            int tol = Px(14);
            int[] order = { 0, 2, 1, 3 };
            foreach (int edge in order)
            {
                int dist = edge == 0 ? r.Left - sb.Left : edge == 2 ? sb.Right - r.Right : edge == 1 ? r.Top - sb.Top : sb.Bottom - r.Bottom;
                if (dist < 0 || dist > tol) continue;
                if (HasAutoHideBar(edge, sb)) continue;
                // 숨었을 때 차지할 칸 (가장자리 바깥)이 다른 화면과 겹치면 안 된다
                Rectangle outside = edge == 0 ? new Rectangle(sb.Left - Width, r.Top, Width, Height)
                                  : edge == 2 ? new Rectangle(sb.Right, r.Top, Width, Height)
                                  : edge == 1 ? new Rectangle(r.Left, sb.Top - Height, Width, Height)
                                  : new Rectangle(r.Left, sb.Bottom, Width, Height);
                bool clash = false;
                foreach (var s in System.Windows.Forms.Screen.AllScreens)
                    if (s.Bounds.IntersectsWith(outside)) clash = true;
                if (!clash) return edge;
            }
            return -1;
        }

        static bool HasAutoHideBar(int edge, Rectangle monitor)
        {
            try
            {
                var d = new APPBARDATA();
                d.cbSize = Marshal.SizeOf(typeof(APPBARDATA));
                d.uEdge = (uint)edge;   // ABE_LEFT 0 · TOP 1 · RIGHT 2 · BOTTOM 3 (우리 번호와 같음)
                d.rc = new RECT { left = monitor.Left, top = monitor.Top, right = monitor.Right, bottom = monitor.Bottom };
                return SHAppBarMessage(0x0B, ref d) != IntPtr.Zero;   // ABM_GETAUTOHIDEBAREX
            }
            catch { return false; }
        }

        void SetDock(Point p)
        {
            dockPos = p;
            hideEdge = FindHideEdge(p);
            lastInside = DateTime.Now;
        }

        // ---------------- 위치 ----------------

        public void PlaceFloating()
        {
            int x = MiniSettings.Get("MiniX", int.MinValue), y = MiniSettings.Get("MiniY", int.MinValue);
            bool onScreen = false;
            if (x != int.MinValue)
                foreach (var s in System.Windows.Forms.Screen.AllScreens)
                    if (s.WorkingArea.Contains(new Point(x + Width / 2, y + Height / 2))) onScreen = true;
            if (!onScreen)
            {
                var wa = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
                x = wa.Right - Width - Px(16);
                y = wa.Bottom - Height - Px(16);
            }
            Location = new Point(x, y);
            SetDock(Location);
        }

        void SnapToEdge()
        {
            var wa = System.Windows.Forms.Screen.FromRectangle(Bounds).WorkingArea;
            int snap = Px(28), gap = Px(8);
            int x = Left, y = Top;
            if (x - wa.Left < snap) x = wa.Left + gap;
            if (wa.Right - (x + Width) < snap) x = wa.Right - Width - gap;
            if (y - wa.Top < snap) y = wa.Top + gap;
            if (wa.Bottom - (y + Height) < snap) y = wa.Bottom - Height - gap;
            Location = new Point(x, y);
            SetDock(Location);
            MiniSettings.Set("MiniX", x);
            MiniSettings.Set("MiniY", y);
        }

        // 팝업: 마우스가 있는 화면의 작업 표시줄 쪽 모서리 (보통 오른쪽 아래)
        public void ShowPopup()
        {
            var scr = System.Windows.Forms.Screen.FromPoint(Cursor.Position);
            Rectangle wa = scr.WorkingArea, b = scr.Bounds;
            int gap = Px(12);
            int x = wa.Right - Width - gap, y = wa.Bottom - Height - gap;
            if (wa.Top > b.Top) y = wa.Top + gap;                     // 작업 표시줄이 위
            if (wa.Left > b.Left) x = wa.Left + gap;                  // 작업 표시줄이 왼쪽
            Location = new Point(x, y);
            Show();
            Activate();
        }

        // ---------------- 배치 ----------------

        RectangleF GripRect { get { return D(Pad, Pad, GripW, Btn); } }
        RectangleF ButtonRect(int i) { return D(Pad + GripW + Gap + i * (Btn + Gap), Pad, Btn, Btn); }

        // -2 = 손잡이, 0~2 = 단추, -1 = 없음
        int HitTest(Point p)
        {
            if (GripRect.Contains(p)) return -2;
            for (int i = 0; i < rows.Length; i++) if (ButtonRect(i).Contains(p)) return i;
            return -1;
        }

        // ---------------- 그리기 ----------------

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Prepare(g);
            g.Clear(Theme.Surface);

            // 손잡이 ⋮⋮ (점 6개)
            var gr = GripRect;
            float d = 3 * u;
            using (var b = new SolidBrush(hot == -2 ? Theme.TextDim : Theme.TextFaint))
                for (int c = 0; c < 2; c++)
                    for (int r = 0; r < 3; r++)
                        g.FillEllipse(b, gr.X + gr.Width / 2 - 4 * u + c * 5 * u, gr.Y + gr.Height / 2 - 8 * u + r * 6.5f * u, d, d);

            for (int i = 0; i < rows.Length; i++) PaintButton(g, i);

            Theme.StrokeRound(g, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 8 * u, Theme.Border, Math.Max(1f, u));

            // 숨어 있을 때: 화면에 남은 줄을 초록으로 물들이고 가운데에 초록 손잡이 (여기에 마우스를 대면 나온다) (V_2.10)
            // V_2.15: 회색 가는 막대는 거의 안 보여 "프로그램이 꺼졌다" 고 느껴졌다 → 띠 전체를 칠하고 손잡이를 진하게
            if (hiddenNow)
            {
                float s = Px(StripD), t = Math.Max(3f, 3.5f * u);
                RectangleF strip, bar;
                switch (hideEdge)
                {
                    case 0: strip = new RectangleF(Width - s, 0, s, Height); bar = new RectangleF(Width - s / 2 - t / 2, Height * 0.18f, t, Height * 0.64f); break;
                    case 2: strip = new RectangleF(0, 0, s, Height); bar = new RectangleF(s / 2 - t / 2, Height * 0.18f, t, Height * 0.64f); break;
                    case 1: strip = new RectangleF(0, Height - s, Width, s); bar = new RectangleF(Width * 0.25f, Height - s / 2 - t / 2, Width * 0.5f, t); break;
                    default: strip = new RectangleF(0, 0, Width, s); bar = new RectangleF(Width * 0.25f, s / 2 - t / 2, Width * 0.5f, t); break;
                }
                using (var b = new SolidBrush(Theme.Mix(Theme.Surface, Theme.On, 0.25f))) g.FillRectangle(b, strip);
                Theme.FillRound(g, bar, t / 2, Theme.On);
            }
        }

        void PaintButton(Graphics g, int i)
        {
            var r = rows[i];
            var br = ButtonRect(i);
            // 색은 상태만 (V_2.5): 켜짐 = 초록, 꺼짐 = 회색, 음소거 = 빨강, 응답 없음 = 주황. 좌우는 자리로 구분.
            Color accent = Theme.On;
            bool isHot = hot == i && !locked && r.Present;

            // V_2.14: 큰 창의 단추 · 선택 막대와 같은 규칙 — 상태색을 22% 섞은 바탕 + 75% 섞은 테두리,
            //         마우스를 올리면 한 단계 진하게, 누르면 더 진하게 + 그림이 살짝 내려감
            bool isDown = down == i && isHot;
            Color tone = !r.Present ? Theme.Border : !r.Known ? Theme.Warn : r.On ? accent : r.Sound ? Theme.Off : Theme.TextDim;
            bool lit = r.Present && (!r.Known || r.On || r.Sound);   // 켜짐 · 음소거 · 응답 없음은 색을 칠한다
            Color fill, stroke, glyphC;
            if (lit)
            {
                fill = Theme.Mix(Theme.Surface, tone, isDown ? 0.34f : isHot ? 0.28f : 0.20f);
                stroke = Theme.Mix(Theme.Border, tone, isHot ? 1f : 0.75f);
                glyphC = tone;
            }
            else
            {
                fill = isDown ? Theme.SurfacePressed : isHot ? Theme.SurfaceHover : Theme.Inset;
                stroke = isHot ? Theme.BorderHover : Theme.Border;
                glyphC = r.Present ? (isHot ? Theme.Text : Theme.TextDim) : Theme.TextFaint;   // 꺼짐(대기): 회색, 없음: 흐리게
            }
            if (locked && !r.Busy) { fill = Theme.Mix(fill, Theme.Surface, 0.5f); glyphC = Theme.Mix(glyphC, Theme.Surface, 0.4f); }

            Theme.FillRound(g, br, 8 * u, fill);
            Theme.StrokeRound(g, br, 8 * u, stroke, Math.Max(1f, u));
            if (isDown) br.Offset(0, 0.5f * u);
            if (levelRow == i && r.Level >= 0)
            {
                // 휠로 바꾸는 중: 그림 대신 숫자 + 아래 막대 (V_2.9)
                Theme.DrawText(g, r.Level.ToString(), Theme.NumberFont, 15 * u, FontStyle.Bold, glyphC, new RectangleF(br.X, br.Y - 2 * u, br.Width, br.Height), StringAlignment.Center);
                float bx = br.X + 8 * u, bw = br.Width - 16 * u, by = br.Bottom - 7 * u, bh = Math.Max(2f, 2.5f * u);
                Theme.FillRound(g, new RectangleF(bx, by, bw, bh), bh / 2, Theme.Track);
                float fw = bw * Math.Min(100, r.Level) / 100f;
                if (fw > 1) Theme.FillRound(g, new RectangleF(bx, by, fw, bh), bh / 2, glyphC);
            }
            else Theme.DrawGlyph(g, r.Glyph, 17 * u, glyphC, br);

            if (r.Busy)
            {
                float w = Math.Max(2f, 2.2f * u);
                var ring = br; ring.Inflate(-3 * u, -3 * u);
                using (var arc = new Pen(accent, w) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round })
                    g.DrawArc(arc, ring, spin, 90);
            }
        }

        // ---------------- 마우스 ----------------

        void ShowTip(int i)
        {
            if (i < 0 || i >= rows.Length) { tip.Hide(this); tipText = null; return; }
            var r = rows[i];
            string text = r.Name + " · " + r.Status + (r.Present && !locked ? (r.Sound ? "  (누르면 " + (r.On ? "음소거" : "소리 켜기") + ")" : "  (누르면 " + (r.On ? "끄기" : "켜기") + ")") : "")
                + "\n단축키 " + MainForm.HotkeyText[i]   // 단추 자리 = 단축키 방향 (V_2.6)
                + (r.LevelOn && !locked ? " · 휠 = " + (r.Sound ? "음량 " : "밝기 ") + r.Level : "");   // (V_2.9)
            if (text == tipText) return;
            tipText = text;
            var br = ButtonRect(i);
            DarkTip.Show(tip, text, this, (int)br.X, (int)(br.Bottom + 6 * u), 3000);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int part = HitTest(e.Location);
            if (part == hot) return;
            hot = part;
            Cursor = part == -2 && Floating ? Cursors.SizeAll : part >= 0 && !locked && rows[part].Present ? Cursors.Hand : Cursors.Default;
            ShowTip(part);
            Invalidate();
        }

        // 휠 = 밝기 · 음량 (V_2.9). 터치패드처럼 120 보다 작게 오는 값은 모았다가 한 칸으로
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            int part = HitTest(e.Location);
            if (part < 0 || locked || !rows[part].Present || !rows[part].LevelOn) { wheelAcc = 0; return; }
            if (part != levelRow) wheelAcc = 0;
            wheelAcc += e.Delta;
            int steps = wheelAcc / 120;
            if (steps == 0) return;
            wheelAcc -= steps * 120;
            levelRow = part;
            levelTimer.Stop(); levelTimer.Start();
            var a = RowWheel; if (a != null) a(part, steps);
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            Tick();
            var a = Hovered; if (a != null) a();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hot = -1; ShowTip(-1); Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Right) { menu.Show(this, e.Location); return; }
            if (e.Button != MouseButtons.Left) return;
            int part = HitTest(e.Location);
            if (part == -2 && e.Clicks >= 2) { var a = ExpandClicked; if (a != null) a(); return; }   // 손잡이 두 번 클릭 = 큰 창
            if (part == -2)
            {
                // 손잡이를 끌면 창을 옮긴다 (제목 표시줄을 잡은 것처럼). 팝업은 옮기지 않고 두 번 클릭만 받는다.
                ReleaseCapture();
                SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);
                return;
            }
            down = part;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int part = HitTest(e.Location);
            int was = down;
            down = -1;
            Invalidate();
            if (e.Button != MouseButtons.Left || part != was || part < 0 || locked || !rows[part].Present) return;
            var a = RowClicked; if (a != null) a(part);
        }
    }

    // ---------------- 메인 창 쪽: 미니 위젯 · 트레이 팝업 연결 ----------------
    partial class MainForm
    {
        MiniForm floating, popup;
        DateTime lastMiniRefresh = DateTime.MinValue;

        // 미니 위젯을 쓰는지 (최소화하면 켜지고, 위젯의 ✕ 로 꺼진다. 다음 실행 때도 기억)
        static bool MiniOn
        {
            get { return MiniSettings.Get("MiniOn", 0) == 1; }
            set { MiniSettings.Set("MiniOn", value ? 1 : 0); }
        }

        void SetupMini()
        {
            floating = MakeMini(true);
            popup = MakeMini(false);
            UpdateMinis();

            // 최소화 = 미니 위젯으로 바꾸기
            Resize += delegate
            {
                if (WindowState != FormWindowState.Minimized) return;
                MiniOn = true;
                BeginInvoke((MethodInvoker)delegate { Hide(); WindowState = FormWindowState.Normal; });
            };
            // 큰 창이 보이면 위젯은 숨고, 큰 창이 숨으면(최소화 · X · Esc) 위젯이 나온다
            VisibleChanged += delegate { UpdateFloating(); };
            FormClosed += delegate { floating.Dispose(); popup.Dispose(); };
            // 트레이로 시작했을 때도 위젯을 쓰고 있었다면 띄운다
            BeginInvoke((MethodInvoker)UpdateFloating);
        }

        MiniForm MakeMini(bool isFloating)
        {
            var m = new MiniForm(isFloating, scale);
            m.RowClicked += delegate (int row) { MiniToggle(row); };
            m.RowWheel += delegate (int row, int steps) { MiniWheel(row, steps); };
            m.ExpandClicked += delegate { popup.Hide(); ShowFromTray(); };
            m.CloseClicked += delegate { MiniOn = false; UpdateFloating(); };
            m.Hovered += delegate { RefreshSoon(); };
            // 처음 숨을 때 한 번만: 꺼진 게 아니라 숨었다고 알려 준다 (V_2.15)
            if (isFloating)
                m.AutoHidden += delegate
                {
                    if (MiniSettings.Get("MiniHideTold", 0) == 1) return;
                    MiniSettings.Set("MiniHideTold", 1);
                    Balloon("위젯이 화면 가장자리에 숨었어요. 가장자리의 초록 줄에 마우스를 대면 다시 나와요.\n숨기지 않으려면 위젯 오른쪽 클릭 → \"가장자리에 붙이면 숨기기\" 를 끄세요.", ToolTipIcon.Info);
                };
            return m;
        }

        // 위젯에 마우스를 올리면 상태를 새로 읽는다 (5초에 한 번까지: DDC 명령을 너무 자주 보내지 않게)
        void RefreshSoon()
        {
            if ((DateTime.Now - lastMiniRefresh).TotalSeconds < 5) return;
            lastMiniRefresh = DateTime.Now;
            RefreshAll();
        }

        void UpdateFloating()
        {
            if (floating == null || IsDisposed) return;
            bool want = MiniOn && !Visible;
            if (want && !floating.Visible)
            {
                floating.PlaceFloating();
                floating.Show();
                RefreshSoon();
            }
            else if (!want && floating.Visible) floating.Hide();
        }

        // 트레이 아이콘 왼쪽 클릭: 팝업 열기/닫기
        void TogglePopup()
        {
            if (popup == null) return;
            if (popup.Visible) { popup.Hide(); return; }
            if (popup.JustHidden) return;   // 이 클릭으로 팝업이 막 닫혔다
            popup.ShowPopup();
            RefreshSoon();
        }

        // 트레이 메뉴 "미니 위젯": 켜면 큰 창을 숨기고 위젯을 띄운다
        void ToggleMiniFromMenu()
        {
            MiniOn = !MiniOn;
            if (MiniOn && Visible) Hide();
            UpdateFloating();
        }

        // 위젯 단추 위 휠 (V_2.9): 모니터 = 밝기 ±5, 소리 = 음량 ±2 (음량을 바꾸면 음소거도 풀린다)
        void MiniWheel(int row, int steps)
        {
            if (snap.Busy || snap.Scene || !snap.Loaded) return;
            if (row == 1) { if (snap.Volume >= 0) SetLevel(4, snap.Volume + steps * 2); return; }
            int side = row == 0 ? 1 : 2, p, b;
            if (!snap.Powers.TryGetValue(side, out p) || p != 1) return;
            if (!snap.Brights.TryGetValue(side, out b) || b < 0) return;
            SetLevel(side, b + steps * 5);
        }

        // 단추 자리 = 책상 순서: 0 왼쪽 모니터, 1 소리, 2 오른쪽 모니터 (V_2.5)
        void MiniToggle(int row)
        {
            if (row == 0) TogglePower(1);
            else if (row == 1) ToggleMute();
            else TogglePower(2);
        }

        // Render() 끝에서 불린다: 대시보드와 같은 상태를 미니 창에도
        void UpdateMinis()
        {
            if (floating == null) return;
            bool lockAll = snap.Busy || snap.Scene || !snap.Loaded;
            string sub = snap.Scene ? "장면을 실행하는 중…" : MiniSummary();
            floating.SetData(BuildMiniRows(), sub, lockAll);
            popup.SetData(BuildMiniRows(), sub, lockAll);
        }

        // 미니 창 윗줄은 좁으므로 짧게
        string MiniSummary()
        {
            if (!snap.Loaded) return "상태 확인 중…";
            if (snap.Busy) return "바꾸는 중…";
            int on = 0;
            foreach (var kv in snap.Powers) if (kv.Value == 1) on++;
            return snap.Sides.Count == 0 ? "모니터를 찾지 못했어요" : "모니터 " + on + "/" + snap.Sides.Count + "대 켜짐";
        }

        MiniRow[] BuildMiniRows()
        {
            var list = new MiniRow[3];
            for (int side = 1; side <= 2; side++)
            {
                int p = -1, b;
                bool present = snap.Sides.ContainsKey(side);
                if (present && !snap.Powers.TryGetValue(side, out p)) p = -1;
                bool hasBright = snap.Brights.TryGetValue(side, out b) && b >= 0;
                var r = new MiniRow
                {
                    Glyph = Glyph.Monitor, Name = Names.Monitor(side),
                    Present = present || !snap.Loaded, On = p == 1, Known = p >= 1,
                    Busy = tiles[side == 1 ? 0 : 2].Busy,
                    Level = hasBright ? b : -1, LevelOn = snap.Loaded && present && p == 1 && hasBright
                };
                if (!snap.Loaded) { r.Status = "확인 중…"; r.StatusColor = Theme.TextFaint; }
                else if (!present) { r.Status = "연결 안 됨"; r.StatusColor = Theme.TextFaint; }
                else { r.Status = MonitorControl.PowerText(p); r.StatusColor = Theme.StateColor(p); }
                list[side == 1 ? 0 : 2] = r;
            }
            // 소리: 스위치 켜짐 = 소리 남, 꺼짐 = 음소거
            bool known = snap.Volume >= 0;
            list[1] = new MiniRow
            {
                Glyph = snap.Muted ? Glyph.Mute : Glyph.Volume, Name = "소리", Sound = true,
                Present = true, On = !snap.Muted, Known = known || !snap.Loaded,
                Level = snap.Volume, LevelOn = snap.Loaded && known,
                Status = !snap.Loaded ? "확인 중…" : !known ? "응답 없음" : snap.Muted ? "음소거" : "켜짐 · " + DefaultOutputShort(),
                StatusColor = !snap.Loaded ? Theme.TextFaint : !known ? Theme.Warn : snap.Muted ? Theme.Off : Theme.On
            };
            return list;
        }
    }
}
