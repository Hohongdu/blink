// 깜빡이 미니 위젯 (V_2.1)
//   떠 있는 위젯: 메인 창을 최소화하면 나타나는 작은 창. 항상 위에 있고, 윗줄을 끌어 옮기면 화면 가장자리에 붙는다.
//                 눌러도 포커스를 빼앗지 않는다 (쓰던 창의 글자 입력이 끊기지 않게).
//   트레이 팝업: 알림 영역 아이콘을 왼쪽 클릭하면 작업 표시줄 옆에 뜨고, 다른 곳을 누르면 닫힌다.
//   두 창은 같은 그림(MiniForm)을 쓰고, 상태 · 장치 조작은 모두 MainForm 이 맡는다.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SideMonitorSwitch
{
    // 미니 창의 한 줄 (대시보드 타일 하나와 같은 대상)
    class MiniRow
    {
        public string Glyph, Name, Status;
        public Color Accent, StatusColor;
        public int Key;            // 값 대상: 1 왼쪽 밝기, 2 오른쪽 밝기, 3 노트북 밝기, 4 음량
        public int Side;           // 전원 대상 모니터 (0 = 없음)
        public bool Present = true, PowerOn, PowerKnown, Sound, Muted, LevelOn;
        public int Level = -1;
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

    class MiniForm : Form
    {
        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        public readonly bool Floating;   // true = 떠 있는 위젯, false = 트레이 팝업
        readonly float u;                // 화면 배율
        MiniRow[] rows = new MiniRow[0];
        string subtitle = "";
        bool locked;
        DateTime hiddenAt = DateTime.MinValue;

        enum Part { None, Header, Expand, Close, Button, Output, Slider, Start, Leave }
        Part hot = Part.None, down = Part.None;
        int hotRow = -1, downRow = -1, dragRow = -1;

        public event Action ExpandClicked, CloseClicked, StartClicked, LeaveClicked, Hovered;
        public event Action<int> ButtonClicked;        // 줄 번호 (0~3)
        public event Action<Point> OutputClicked;      // 메뉴를 띄울 화면 좌표
        public event Action<int, int> ValueChanging;   // 대상 키, 값

        // 설계 단위 (화면 배율을 곱해 그린다)
        const float W = 300, HeaderH = 52, RowH = 52, FooterH = 58;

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
            ClientSize = new Size(Px(W), Px(HeaderH + 4 * RowH + FooterH));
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
                int dark = 1; Native.DwmSetWindowAttribute(Handle, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
                int round = 2; Native.DwmSetWindowAttribute(Handle, 33, ref round, sizeof(int));   // Windows 11 둥근 모서리
            }
            catch { }
        }

        protected override void WndProc(ref Message m)
        {
            // 떠 있는 위젯은 눌러도 활성화되지 않는다 (MA_NOACTIVATE)
            if (Floating && m.Msg == 0x21) { m.Result = (IntPtr)3; return; }
            base.WndProc(ref m);
            // 끌어 옮기기가 끝나면 가장자리에 붙이고 위치를 기억한다
            if (Floating && m.Msg == 0x232) SnapToEdge();
        }

        // 팝업: 다른 곳을 누르면 닫힌다
        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (!Floating && Visible) { Hide(); hiddenAt = DateTime.Now; }
        }

        // 트레이 아이콘을 눌러 팝업이 닫힌 직후의 같은 클릭으로 다시 열리지 않게
        public bool JustHidden { get { return (DateTime.Now - hiddenAt).TotalMilliseconds < 400; } }

        // ---------------- 내용 ----------------

        public void SetData(MiniRow[] newRows, string sub, bool isLocked)
        {
            // 끄는 중인 막대는 손가락 위치가 우선
            if (dragRow >= 0 && dragRow < rows.Length && dragRow < newRows.Length) newRows[dragRow].Level = rows[dragRow].Level;
            rows = newRows;
            subtitle = sub;
            locked = isLocked;
            Invalidate();
        }

        // ---------------- 위치 ----------------

        public void PlaceFloating()
        {
            int x = MiniSettings.Get("MiniX", int.MinValue), y = MiniSettings.Get("MiniY", int.MinValue);
            var r = new Rectangle(x, y, Width, Height);
            bool onScreen = false;
            if (x != int.MinValue)
                foreach (var s in System.Windows.Forms.Screen.AllScreens)
                    if (s.WorkingArea.Contains(new Point(r.X + r.Width / 2, r.Y + Px(20)))) onScreen = true;
            if (!onScreen)
            {
                var wa = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
                r.X = wa.Right - Width - Px(16);
                r.Y = wa.Bottom - Height - Px(16);
            }
            Location = r.Location;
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

        float RowY(int i) { return HeaderH + i * RowH; }
        RectangleF ExpandRect { get { return D(W - 12 - 30 - (Floating ? 34 : 0), 11, 30, 30); } }
        RectangleF CloseRect { get { return D(W - 12 - 30, 11, 30, 30); } }
        RectangleF ButtonRect(int i) { return D(14, RowY(i) + 10, 32, 32); }
        RectangleF OutputRect(int i) { return D(104, RowY(i) + 4, W - 14 - 104, 22); }
        RectangleF SliderHit(int i) { return D(50, RowY(i) + 26, W - 14 - 40 - 50 + 8, 24); }
        float TrackX0 { get { return 58 * u; } }
        float TrackX1 { get { return (W - 14 - 46) * u; } }
        float TrackY(int i) { return (RowY(i) + 38) * u; }
        float FooterY { get { return HeaderH + 4 * RowH + 10; } }
        RectangleF StartRect { get { return D(14, FooterY, (W - 28 - 8) / 2, 36); } }
        RectangleF LeaveRect { get { return D(14 + (W - 28 - 8) / 2 + 8, FooterY, (W - 28 - 8) / 2, 36); } }

        Part HitTest(Point p, out int row)
        {
            row = -1;
            if (!ClientRectangle.Contains(p)) return Part.None;
            if (ExpandRect.Contains(p)) return Part.Expand;
            if (Floating && CloseRect.Contains(p)) return Part.Close;
            if (p.Y < HeaderH * u) return Part.Header;
            if (StartRect.Contains(p)) return Part.Start;
            if (LeaveRect.Contains(p)) return Part.Leave;
            for (int i = 0; i < rows.Length; i++)
            {
                if (p.Y < RowY(i) * u || p.Y >= (RowY(i) + RowH) * u) continue;
                row = i;
                var r = rows[i];
                if ((r.Side > 0 && r.Present) || r.Sound) if (ButtonRect(i).Contains(p)) return Part.Button;
                if (r.Sound && OutputRect(i).Contains(p)) return Part.Output;
                if (SliderHit(i).Contains(p)) return Part.Slider;
                return Part.None;
            }
            return Part.None;
        }

        // ---------------- 그리기 ----------------

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Prepare(g);
            g.Clear(Theme.Surface);

            // 윗줄
            Theme.DrawText(g, "깜빡이", Theme.UiFont, 14f * u, FontStyle.Bold, Theme.Text, D(16, 8, 180, 22), StringAlignment.Near);
            Theme.DrawText(g, subtitle, Theme.UiFont, 11f * u, FontStyle.Regular, locked ? Theme.Warn : Theme.TextDim, D(16, 29, W - 16 - 90, 17), StringAlignment.Near);
            PaintIconButton(g, ExpandRect, "", hot == Part.Expand);   // 큰 창으로 열기
            if (Floating) PaintIconButton(g, CloseRect, "", hot == Part.Close);
            using (var p = new Pen(Theme.Divider, Math.Max(1f, u)))
            {
                g.DrawLine(p, 0, HeaderH * u, Width, HeaderH * u);
                g.DrawLine(p, 0, (FooterY - 10) * u, Width, (FooterY - 10) * u);
            }

            for (int i = 0; i < rows.Length; i++) PaintRow(g, i);

            PaintFooterButton(g, StartRect, "", "작업 시작", Theme.On, hot == Part.Start);
            PaintFooterButton(g, LeaveRect, "", "퇴근", Theme.Off, hot == Part.Leave);

            // 테두리
            Theme.StrokeRound(g, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 8 * u, Theme.Border, Math.Max(1f, u));
        }

        void PaintIconButton(Graphics g, RectangleF r, string glyph, bool isHot)
        {
            if (isHot) Theme.FillRound(g, r, 7 * u, Theme.SurfaceHover);
            Theme.DrawGlyph(g, glyph, 12 * u, isHot ? Theme.Text : Theme.TextDim, r);
        }

        void PaintFooterButton(Graphics g, RectangleF r, string glyph, string text, Color accent, bool isHot)
        {
            bool live = !locked;
            isHot = isHot && live;
            Theme.FillRound(g, r, 9 * u, isHot ? Theme.Mix(Theme.Inset, accent, 0.14f) : Theme.Inset);
            Theme.StrokeRound(g, r, 9 * u, isHot ? accent : Theme.Border, Math.Max(1f, u));
            float tw = Theme.TextWidth(g, text, Theme.UiFont, 12.5f * u, FontStyle.Bold);
            float gw = 14 * u, gap = 6 * u;
            float x = r.X + (r.Width - (gw + gap + tw)) / 2;
            Theme.DrawGlyph(g, glyph, 12 * u, live ? accent : Theme.TextFaint, new RectangleF(x, r.Y, gw, r.Height));
            Theme.DrawText(g, text, Theme.UiFont, 12.5f * u, FontStyle.Bold, live ? Theme.Text : Theme.TextFaint,
                           new RectangleF(x + gw + gap - 3 * u, r.Y, r.Right - (x + gw + gap - 3 * u), r.Height), StringAlignment.Near);
        }

        void PaintRow(Graphics g, int i)
        {
            var r = rows[i];
            float y = RowY(i);
            bool live = !locked;

            // 왼쪽 단추: 모니터 = 전원, 소리 = 음소거, 노트북 = 그림만
            var br = ButtonRect(i);
            bool clickable = (r.Side > 0 && r.Present) || r.Sound;
            bool hotB = live && clickable && hot == Part.Button && hotRow == i;
            Color fill = Theme.Inset, glyphC = r.Accent, stroke = Theme.Border;
            string glyph = r.Glyph;
            if (r.Side > 0)
            {
                glyph = r.Present ? "" : "";
                if (!r.Present) glyphC = Theme.TextFaint;
                else if (!r.PowerKnown) { glyphC = Theme.Warn; stroke = Theme.Warn; }
                else if (r.PowerOn) { fill = Theme.Mix(Theme.Surface, Theme.On, 0.22f); glyphC = Theme.On; stroke = Theme.On; }
                else glyphC = Theme.TextFaint;
            }
            else if (r.Sound && r.Muted) { fill = Theme.Mix(Theme.Surface, Theme.Off, 0.22f); glyphC = Theme.Off; stroke = Theme.Off; glyph = ""; }
            if (hotB) fill = Theme.Mix(fill, Color.White, 0.06f);
            Theme.FillRound(g, br, 8 * u, fill);
            Theme.StrokeRound(g, br, 8 * u, hotB ? Theme.Text : stroke, Math.Max(1f, u));
            Theme.DrawGlyph(g, glyph, 14 * u, glyphC, br);

            // 이름 · 상태 (소리는 출력 장치 칸)
            Theme.DrawText(g, r.Name, Theme.UiFont, 12.5f * u, FontStyle.Bold, r.Present ? Theme.Text : Theme.TextFaint, D(58, y + 4, 110, 22), StringAlignment.Near);
            if (r.Sound)
            {
                var o = OutputRect(i);
                bool hotO = live && hot == Part.Output && hotRow == i;
                if (hotO) Theme.FillRound(g, o, 6 * u, Theme.SurfaceHover);
                Theme.DrawText(g, r.Status, Theme.UiFont, 11.5f * u, FontStyle.Regular, hotO ? Theme.Text : Theme.TextDim,
                               new RectangleF(o.X, o.Y, o.Width - 18 * u, o.Height), StringAlignment.Far);
                Theme.DrawGlyph(g, "", 8 * u, Theme.TextDim, new RectangleF(o.Right - 16 * u, o.Y, 14 * u, o.Height));
            }
            else
            {
                Theme.DrawText(g, r.Status, Theme.UiFont, 11.5f * u, FontStyle.Bold, r.StatusColor, D(150, y + 4, W - 14 - 150, 22), StringAlignment.Far);
            }

            // 막대
            bool quiet = r.Sound && r.Muted;
            float x0 = TrackX0, x1 = TrackX1, ty = TrackY(i), th = 5 * u;
            Theme.FillRound(g, new RectangleF(x0, ty - th / 2, x1 - x0, th), th / 2, Theme.Track);
            if (r.LevelOn)
            {
                float pos = x0 + (x1 - x0) * Math.Max(0, Math.Min(100, r.Level)) / 100f;
                Color c = quiet ? Theme.Idle : r.Accent;
                if (pos - x0 > 1) Theme.FillRound(g, new RectangleF(x0, ty - th / 2, pos - x0, th), th / 2, c);
                float d = ((live && ((hot == Part.Slider && hotRow == i) || dragRow == i)) ? 15 : 13) * u;
                using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, pos - d / 2, ty - d / 2, d, d);
                using (var p = new Pen(c, Math.Max(1.5f, 2f * u))) g.DrawEllipse(p, pos - d / 2, ty - d / 2, d, d);
            }
            var vr = D(W - 14 - 40, y + 27, 40, 22);
            if (quiet && r.LevelOn) Theme.DrawText(g, "음소거", Theme.UiFont, 10.5f * u, FontStyle.Bold, Theme.Off, vr, StringAlignment.Far);
            else Theme.DrawText(g, r.Level < 0 ? "—" : r.Level.ToString(), Theme.NumberFont, 15f * u, FontStyle.Regular,
                                r.LevelOn ? Theme.Text : Theme.TextFaint, vr, StringAlignment.Far);
        }

        // ---------------- 마우스 ----------------

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragRow >= 0) { SetFromX(e.X); return; }
            int row;
            var part = HitTest(e.Location, out row);
            if (part != hot || row != hotRow)
            {
                hot = part; hotRow = row;
                bool active = part == Part.Expand || part == Part.Close ||
                              (!locked && (part == Part.Button || part == Part.Output || part == Part.Start || part == Part.Leave ||
                                           (part == Part.Slider && row >= 0 && rows[row].LevelOn)));
                Cursor = active ? Cursors.Hand : part == Part.Header && Floating ? Cursors.SizeAll : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            var a = Hovered; if (a != null) a();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (dragRow < 0) { hot = Part.None; hotRow = -1; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int row;
            var part = HitTest(e.Location, out row);
            if (part == Part.Header && Floating)
            {
                // 윗줄을 끌면 창을 옮긴다 (제목 표시줄을 잡은 것처럼)
                ReleaseCapture();
                SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);
                return;
            }
            if (locked && part != Part.Expand && part != Part.Close) return;
            if (part == Part.Slider && row >= 0 && rows[row].LevelOn) { dragRow = row; Capture = true; SetFromX(e.X); return; }
            down = part; downRow = row;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (dragRow >= 0) { dragRow = -1; Capture = false; Invalidate(); return; }
            int row;
            var part = HitTest(e.Location, out row);
            var was = down; int wasRow = downRow;
            down = Part.None; downRow = -1;
            if (part != was || row != wasRow) return;
            switch (part)
            {
                case Part.Expand: Fire(ExpandClicked); break;
                case Part.Close: Fire(CloseClicked); break;
                case Part.Start: Fire(StartClicked); break;
                case Part.Leave: Fire(LeaveClicked); break;
                case Part.Button: { var a = ButtonClicked; if (a != null) a(row); break; }
                case Part.Output:
                    {
                        var a = OutputClicked; var o = OutputRect(row);
                        if (a != null) a(PointToScreen(new Point((int)o.X, (int)o.Bottom + 2)));
                        break;
                    }
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (locked) return;
            int row;
            HitTest(e.Location, out row);
            if (row < 0 || !rows[row].LevelOn) return;
            int v = Math.Max(0, Math.Min(100, rows[row].Level + (e.Delta > 0 ? 2 : -2)));
            if (v == rows[row].Level) return;
            rows[row].Level = v;
            Invalidate();
            var a = ValueChanging; if (a != null) a(rows[row].Key, v);
        }

        static void Fire(Action a) { if (a != null) a(); }

        void SetFromX(int x)
        {
            var r = rows[dragRow];
            float t = (x - TrackX0) / Math.Max(1f, TrackX1 - TrackX0);
            int v = (int)Math.Round(Math.Max(0, Math.Min(1, t)) * 100);
            if (v == r.Level) return;
            r.Level = v;
            Invalidate();
            var a = ValueChanging; if (a != null) a(r.Key, v);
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
            m.ValueChanging += delegate (int key, int v) { SetLevel(key, v); };
            m.ButtonClicked += delegate (int row) { MiniButton(row); };
            m.OutputClicked += delegate (Point p) { ShowOutputMenu(p); };
            m.StartClicked += delegate { if (!isFloating) popup.Hide(); TrayStartWork(true); };
            m.LeaveClicked += delegate { if (!isFloating) popup.Hide(); BeginLeaveCountdown(); };
            m.ExpandClicked += delegate { popup.Hide(); ShowFromTray(); };
            m.CloseClicked += delegate { MiniOn = false; UpdateFloating(); };
            m.Hovered += delegate { RefreshSoon(); };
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

        void MiniButton(int row)
        {
            int side = SideOf[row];
            if (side > 0) TogglePower(side);
            else if (row == 3) ToggleMute();
        }

        // Render() 끝에서 불린다: 대시보드와 같은 상태를 미니 창에도
        void UpdateMinis()
        {
            if (floating == null) return;
            var rows = BuildMiniRows();
            bool lockAll = busy || SceneControl.Running || !loaded;
            string sub = SceneControl.Running ? "장면을 실행하는 중…" : busy ? "작업 중…" : MiniSummary();
            floating.SetData(rows, sub, lockAll);
            popup.SetData(BuildMiniRows(), sub, lockAll);
        }

        // 미니 창 윗줄은 좁으므로 모니터만 (소리는 아래 줄에 보임)
        string MiniSummary()
        {
            if (!loaded) return "상태 확인 중…";
            int on = 0;
            foreach (var kv in powers) if (kv.Value == 1) on++;
            return sides.Count == 0 ? "모니터를 찾지 못했어요" : "모니터 " + on + "/" + sides.Count + "대 켜짐";
        }

        MiniRow[] BuildMiniRows()
        {
            var list = new MiniRow[4];
            for (int i = 0; i < 3; i++)
            {
                int side = SideOf[i], key = TargetOf[i], b;
                bool hasBright = brights.TryGetValue(key, out b) && b >= 0;
                var r = new MiniRow { Key = key, Side = side, Accent = Theme.Light, Level = hasBright ? b : -1 };
                if (side > 0)
                {
                    int p = -1;
                    r.Present = !loaded || sides.ContainsKey(side);
                    if (sides.ContainsKey(side) && !powers.TryGetValue(side, out p)) p = -1;
                    r.Name = Names.Monitor(side);
                    r.Glyph = Glyph.Monitor;
                    r.PowerOn = p == 1;
                    r.PowerKnown = p >= 1;
                    if (!loaded) { r.Status = "확인 중…"; r.StatusColor = Theme.TextFaint; }
                    else if (!sides.ContainsKey(side)) { r.Status = "연결 안 됨"; r.StatusColor = Theme.TextFaint; }
                    else { r.Status = MonitorControl.PowerText(p); r.StatusColor = Theme.StateColor(p); }
                    r.LevelOn = sides.ContainsKey(side) && hasBright && p == 1;
                }
                else
                {
                    r.Name = Names.Laptop;
                    r.Glyph = Glyph.Laptop;
                    r.Status = "";
                    r.StatusColor = Theme.TextDim;
                    r.LevelOn = hasBright;
                }
                list[i] = r;
            }
            list[3] = new MiniRow
            {
                Key = 4, Sound = true, Name = "소리", Glyph = Glyph.Volume, Accent = Theme.Sound,
                Status = loaded ? DefaultOutputShort() : "확인 중…", StatusColor = Theme.TextDim,
                Muted = muted, Level = volume, LevelOn = volume >= 0
            };
            return list;
        }
    }
}
