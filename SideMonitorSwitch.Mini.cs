// 깜빡이 미니 위젯 (V_2.1, V_2.2 에서 간소화)
//   떠 있는 위젯: 메인 창을 최소화하면 나타나는 작은 창. 항상 위에 있고, 윗줄을 끌어 옮기면 화면 가장자리에 붙는다.
//                 눌러도 포커스를 빼앗지 않는다 (쓰던 창의 글자 입력이 끊기지 않게).
//   트레이 팝업: 알림 영역 아이콘을 왼쪽 클릭하면 작업 표시줄 옆에 뜨고, 다른 곳을 누르면 닫힌다.
//   두 창 모두 스위치 3개만: 왼쪽 모니터 켜기/끄기 · 오른쪽 모니터 켜기/끄기 · 소리 켜기/음소거 (V_2.2 사용자 요청)
//   밝기 · 음량 · 출력 장치 · 장면은 큰 창에서. 상태 · 장치 조작은 모두 MainForm 이 맡는다.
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
        float spin;
        readonly Timer spinTimer = new Timer { Interval = 30 };
        DateTime hiddenAt = DateTime.MinValue;

        enum Part { None, Header, Expand, Close, Row }
        Part hot = Part.None, down = Part.None;
        int hotRow = -1, downRow = -1;

        public event Action ExpandClicked, CloseClicked, Hovered;
        public event Action<int> RowClicked;   // 줄 번호: 0 왼쪽 모니터, 1 오른쪽 모니터, 2 소리

        // 설계 단위 (화면 배율을 곱해 그린다)
        const float W = 260, HeaderH = 52, RowH = 50, Pad = 6;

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
            ClientSize = new Size(Px(W), Px(HeaderH + 3 * RowH + Pad * 2));
            spinTimer.Tick += delegate { spin = (spin + 14) % 360; Invalidate(); };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) spinTimer.Dispose();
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
            rows = newRows;
            subtitle = sub;
            locked = isLocked;
            bool anyBusy = false;
            foreach (var r in rows) if (r.Busy) anyBusy = true;
            if (anyBusy) spinTimer.Start(); else spinTimer.Stop();
            Invalidate();
        }

        // ---------------- 위치 ----------------

        public void PlaceFloating()
        {
            int x = MiniSettings.Get("MiniX", int.MinValue), y = MiniSettings.Get("MiniY", int.MinValue);
            bool onScreen = false;
            if (x != int.MinValue)
                foreach (var s in System.Windows.Forms.Screen.AllScreens)
                    if (s.WorkingArea.Contains(new Point(x + Width / 2, y + Px(20)))) onScreen = true;
            if (!onScreen)
            {
                var wa = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
                x = wa.Right - Width - Px(16);
                y = wa.Bottom - Height - Px(16);
            }
            Location = new Point(x, y);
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

        float RowY(int i) { return HeaderH + Pad + i * RowH; }
        RectangleF RowRect(int i) { return D(8, RowY(i), W - 16, RowH - 4); }
        RectangleF ToggleRect(int i) { return D(W - 16 - 44, RowY(i) + 11, 44, 24); }
        RectangleF ExpandRect { get { return D(W - 12 - 30 - (Floating ? 34 : 0), 11, 30, 30); } }
        RectangleF CloseRect { get { return D(W - 12 - 30, 11, 30, 30); } }

        Part HitTest(Point p, out int row)
        {
            row = -1;
            if (!ClientRectangle.Contains(p)) return Part.None;
            if (ExpandRect.Contains(p)) return Part.Expand;
            if (Floating && CloseRect.Contains(p)) return Part.Close;
            if (p.Y < HeaderH * u) return Part.Header;
            for (int i = 0; i < rows.Length; i++)
                if (RowRect(i).Contains(p)) { row = i; return rows[i].Present ? Part.Row : Part.None; }
            return Part.None;
        }

        // ---------------- 그리기 ----------------

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Prepare(g);
            g.Clear(Theme.Surface);

            // 윗줄
            Theme.DrawText(g, "깜빡이", Theme.UiFont, 14f * u, FontStyle.Bold, Theme.Text, D(16, 8, 150, 22), StringAlignment.Near);
            Theme.DrawText(g, subtitle, Theme.UiFont, 11f * u, FontStyle.Regular, locked ? Theme.Warn : Theme.TextDim, D(16, 29, W - 16 - 84, 17), StringAlignment.Near);
            PaintIconButton(g, ExpandRect, "", hot == Part.Expand);   // 큰 창으로 열기
            if (Floating) PaintIconButton(g, CloseRect, "", hot == Part.Close);
            using (var p = new Pen(Theme.Divider, Math.Max(1f, u))) g.DrawLine(p, 0, HeaderH * u, Width, HeaderH * u);

            for (int i = 0; i < rows.Length; i++) PaintRow(g, i);

            Theme.StrokeRound(g, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 8 * u, Theme.Border, Math.Max(1f, u));
        }

        void PaintIconButton(Graphics g, RectangleF r, string glyph, bool isHot)
        {
            if (isHot) Theme.FillRound(g, r, 7 * u, Theme.SurfaceHover);
            Theme.DrawGlyph(g, glyph, 12 * u, isHot ? Theme.Text : Theme.TextDim, r);
        }

        void PaintRow(Graphics g, int i)
        {
            var r = rows[i];
            float y = RowY(i);
            bool isHot = !locked && r.Present && hot == Part.Row && hotRow == i;
            if (isHot) Theme.FillRound(g, RowRect(i), 9 * u, Theme.SurfaceHover);

            Color glyphC = !r.Present ? Theme.TextFaint : r.On ? (i == 2 ? Theme.Sound : Theme.Light) : Theme.TextFaint;
            Theme.DrawGlyph(g, r.Glyph, 16 * u, glyphC, D(16, y + 9, 28, 28));
            Theme.DrawText(g, r.Name, Theme.UiFont, 12.5f * u, FontStyle.Bold, r.Present ? Theme.Text : Theme.TextFaint, D(52, y + 4, 140, 21), StringAlignment.Near);
            Theme.DrawText(g, r.Status, Theme.UiFont, 11f * u, FontStyle.Bold, r.StatusColor, D(52, y + 24, 140, 18), StringAlignment.Near);
            if (r.Present) PaintToggle(g, ToggleRect(i), r, isHot);
        }

        // 대시보드 타일의 전원 스위치와 같은 모양 (켜짐 = 초록, 모름 = 주황 테두리)
        void PaintToggle(Graphics g, RectangleF t, MiniRow r, bool isHot)
        {
            Color fill = !r.Known ? Theme.Inset : r.On ? Theme.On : Theme.Track;
            if (isHot) fill = Theme.Mix(fill, Color.White, 0.08f);
            if (locked && !r.Busy) fill = Theme.Mix(fill, Theme.Surface, 0.45f);
            Theme.FillRound(g, t, t.Height / 2, fill);
            if (!r.Known) Theme.StrokeRound(g, t, t.Height / 2, Theme.Warn, Math.Max(1f, u));
            float d = t.Height - 6 * u;
            float kx = !r.Known ? t.X + (t.Width - d) / 2 : r.On ? t.Right - 3 * u - d : t.X + 3 * u;
            var knob = new RectangleF(kx, t.Y + 3 * u, d, d);
            if (r.Busy)
            {
                float w = Math.Max(2f, 2f * u);
                knob.Inflate(-w / 2, -w / 2);
                using (var track = new Pen(Theme.Border, w)) g.DrawEllipse(track, knob);
                using (var arc = new Pen(Color.White, w) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round })
                    g.DrawArc(arc, knob, spin, 100);
                return;
            }
            using (var b = new SolidBrush(r.Known ? Color.White : Theme.Warn)) g.FillEllipse(b, knob);
        }

        // ---------------- 마우스 ----------------

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int row;
            var part = HitTest(e.Location, out row);
            if (part == hot && row == hotRow) return;
            hot = part; hotRow = row;
            bool active = part == Part.Expand || part == Part.Close || (part == Part.Row && !locked);
            Cursor = active ? Cursors.Hand : part == Part.Header && Floating ? Cursors.SizeAll : Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            var a = Hovered; if (a != null) a();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hot = Part.None; hotRow = -1; Invalidate();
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
            if (locked && part == Part.Row) return;
            down = part; downRow = row;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int row;
            var part = HitTest(e.Location, out row);
            var was = down; int wasRow = downRow;
            down = Part.None; downRow = -1;
            if (part != was || row != wasRow) return;
            if (part == Part.Expand) { var a = ExpandClicked; if (a != null) a(); }
            else if (part == Part.Close) { var a = CloseClicked; if (a != null) a(); }
            else if (part == Part.Row && !locked) { var a = RowClicked; if (a != null) a(row); }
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

        // 0 왼쪽 모니터, 1 오른쪽 모니터, 2 소리
        void MiniToggle(int row)
        {
            if (row < 2) TogglePower(row + 1);
            else ToggleMute();
        }

        // Render() 끝에서 불린다: 대시보드와 같은 상태를 미니 창에도
        void UpdateMinis()
        {
            if (floating == null) return;
            bool lockAll = busy || SceneControl.Running || !loaded;
            string sub = SceneControl.Running ? "장면을 실행하는 중…" : MiniSummary();
            floating.SetData(BuildMiniRows(), sub, lockAll);
            popup.SetData(BuildMiniRows(), sub, lockAll);
        }

        // 미니 창 윗줄은 좁으므로 짧게
        string MiniSummary()
        {
            if (!loaded) return "상태 확인 중…";
            if (busy) return "바꾸는 중…";
            int on = 0;
            foreach (var kv in powers) if (kv.Value == 1) on++;
            return sides.Count == 0 ? "모니터를 찾지 못했어요" : "모니터 " + on + "/" + sides.Count + "대 켜짐";
        }

        MiniRow[] BuildMiniRows()
        {
            var list = new MiniRow[3];
            for (int side = 1; side <= 2; side++)
            {
                int p = -1;
                bool present = sides.ContainsKey(side);
                if (present && !powers.TryGetValue(side, out p)) p = -1;
                var r = new MiniRow
                {
                    Glyph = Glyph.Monitor, Name = Names.Monitor(side),
                    Present = present || !loaded, On = p == 1, Known = p >= 1,
                    Busy = tiles[side == 1 ? 0 : 2].Busy
                };
                if (!loaded) { r.Status = "확인 중…"; r.StatusColor = Theme.TextFaint; }
                else if (!present) { r.Status = "연결 안 됨"; r.StatusColor = Theme.TextFaint; }
                else { r.Status = MonitorControl.PowerText(p); r.StatusColor = Theme.StateColor(p); }
                list[side - 1] = r;
            }
            // 소리: 스위치 켜짐 = 소리 남, 꺼짐 = 음소거
            bool known = volume >= 0;
            list[2] = new MiniRow
            {
                Glyph = muted ? Glyph.Mute : Glyph.Volume, Name = "소리",
                Present = true, On = !muted, Known = known || !loaded,
                Status = !loaded ? "확인 중…" : !known ? "응답 없음" : muted ? "음소거" : "켜짐 · " + DefaultOutputShort(),
                StatusColor = !loaded ? Theme.TextFaint : !known ? Theme.Warn : muted ? Theme.Off : Theme.On
            };
            return list;
        }
    }
}
