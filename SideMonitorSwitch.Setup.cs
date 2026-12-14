// 깜빡이 처음 설정 (V_2.12)
//   처음 실행하면(또는 트레이 메뉴 '모니터 설정…') 세 단계로 모니터를 연결한다.
//   1 모니터 확인 — 연결된 화면을 배치도로 보여 주고, 주 화면이 아닌 모니터마다 DDC/CI 로 전원 · 밝기를 읽어 본다.
//                   읽기만 하고 장치는 바꾸지 않는다. 응답이 없으면 모니터 메뉴에서 DDC/CI 를 켜라고 안내한다.
//   2 위치 정하기 — 각 화면 가운데에 큰 번호를 띄우고(장치는 바꾸지 않음), 모니터마다 왼쪽 / 오른쪽 / 사용 안 함을 고른다.
//   3 동의       — 깜빡이가 할 일을 알리고 동의를 받는다. Windows 시작 때 실행 · 단축키도 여기서 고른다.
//   고른 모니터는 EDID 장치 ID 로 저장한다 (MonitorSetup). 설정 전 · '나중에' 를 고르면 예전처럼 위치로 왼쪽/오른쪽을 고른다.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace SideMonitorSwitch
{
    // 설정 창의 모니터 한 대
    class MonitorCheck
    {
        public SideMonitor M;
        public int Number;          // 화면에 띄우는 번호 (1부터)
        public int Power = -2;      // -2 = 확인 중, -1 = 응답 없음, 1 = 켜짐, 2~5 = 대기
        public int Bright = -1;
        public int Role;            // 0 = 사용 안 함, 1 = 왼쪽, 2 = 오른쪽

        public bool Checking { get { return Power == -2; } }
        public bool Ok { get { return Power >= 1; } }
        public string Circled { get { return Number >= 1 && Number <= 9 ? ((char)(0x2460 + Number - 1)).ToString() : Number.ToString(); } }
        public static string RoleText(int role) { return role == 1 ? "왼쪽 모니터" : role == 2 ? "오른쪽 모니터" : "사용 안 함"; }
    }

    // 화면 배치도 (Windows 디스플레이 설정처럼): 주 화면 + 모니터 상자들을 비율대로
    class LayoutMap : Control
    {
        public List<MonitorCheck> Items = new List<MonitorCheck>();
        public SideMonitor Primary;
        public bool ShowRoles;      // 2단계: 상자 아래에 고른 자리
        readonly float u;

        public LayoutMap(float scale)
        {
            u = scale;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Prepare(g);
            g.Clear(Theme.Bg);
            var box = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
            Theme.FillRound(g, box, 10 * u, Theme.Inset);
            Theme.StrokeRound(g, box, 10 * u, Theme.Border, Math.Max(1f, u));
            if (Primary == null) return;

            // V_2.13: 실제 좌표를 그대로 그리면 높이 · 틈이 제각각이라(모니터마다 배율이 달라 좌표가 어긋남) 깨져 보인다.
            //         책상 위처럼 왼쪽 → 오른쪽 한 줄로, 아래를 맞추고, 크기는 해상도 비율대로 그린다.
            var row = new List<SideMonitor> { Primary };
            foreach (var it in Items) row.Add(it.M);
            row.Sort(delegate (SideMonitor a, SideMonitor b) { return a.CenterX.CompareTo(b.CenterX); });

            float pad = 18 * u, gap = 12 * u;
            float sumW = 0, maxH = 0;
            foreach (var m in row) { sumW += m.Bounds.Width; maxH = Math.Max(maxH, m.Bounds.Height); }
            float k = Math.Min((Width - 2 * pad - gap * (row.Count - 1)) / Math.Max(1f, sumW), (Height - 2 * pad) / Math.Max(1f, maxH));
            float x = (Width - (sumW * k + gap * (row.Count - 1))) / 2, bottom = (Height + maxH * k) / 2;

            foreach (var m in row)
            {
                var r = new RectangleF(x, bottom - m.Bounds.Height * k, m.Bounds.Width * k, m.Bounds.Height * k);
                x += r.Width + gap;
                // 받침대 (모니터 아래 작은 다리)
                if (m != Primary)
                    Theme.FillRound(g, new RectangleF(r.X + r.Width / 2 - 9 * u, r.Bottom - 1, 18 * u, 5 * u), 1.5f * u, Theme.Border);
                var screen = new RectangleF(r.X, r.Y, r.Width, r.Height - (m != Primary ? 5 * u : 0));

                if (m == Primary)
                {
                    Theme.FillRound(g, screen, 7 * u, Theme.Surface);
                    Theme.StrokeRound(g, screen, 7 * u, Theme.BorderHover, Math.Max(1f, u));
                    float cy = screen.Y + screen.Height / 2;
                    Theme.DrawGlyph(g, Glyph.Laptop, 16 * u, Theme.TextDim, new RectangleF(screen.X, cy - 24 * u, screen.Width, 24 * u));
                    Theme.DrawText(g, "주 화면", Theme.UiFont, 10f * u, FontStyle.Bold, Theme.TextDim, new RectangleF(screen.X, cy + 2 * u, screen.Width, 20 * u), StringAlignment.Center);
                    continue;
                }

                MonitorCheck it = null;
                foreach (var c in Items) if (c.M == m) it = c;
                Color edge = it.Checking ? Theme.BorderHover : it.Ok ? Theme.On : Theme.Warn;
                bool unused = ShowRoles && it.Role == 0;
                Theme.FillRound(g, screen, 7 * u, unused ? Theme.Inset : Theme.Surface);
                Theme.StrokeRound(g, screen, 7 * u, unused ? Theme.Border : edge, Math.Max(1.5f, 1.6f * u));
                float my = screen.Y + screen.Height / 2;
                Theme.DrawText(g, it.Number.ToString(), Theme.NumberFont, 24 * u, FontStyle.Bold, unused ? Theme.TextFaint : Theme.Text,
                               new RectangleF(screen.X, my - 30 * u, screen.Width, 32 * u), StringAlignment.Center);
                string sub = ShowRoles ? (it.Role == 1 ? "왼쪽" : it.Role == 2 ? "오른쪽" : "사용 안 함") : it.M.Model;
                Color subC = ShowRoles ? (it.Role == 0 ? Theme.TextFaint : Theme.Light) : Theme.TextDim;
                Theme.DrawText(g, sub, Theme.UiFont, 10f * u, FontStyle.Bold, subC, new RectangleF(screen.X + 4 * u, my + 4 * u, screen.Width - 8 * u, 20 * u), StringAlignment.Center);
            }
        }
    }
    // 2단계: 각 화면 가운데에 띄우는 큰 번호 (Windows '식별' 처럼). 누르거나 포커스를 가져가지 않는다.
    class IdentifyForm : Form
    {
        readonly string number, title;
        public string Role = "";
        readonly float u;

        public IdentifyForm(Rectangle screen, string number, string title, float scale)
        {
            this.number = number; this.title = title; u = scale;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Theme.Surface;
            AutoScaleMode = AutoScaleMode.None;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            Size = new Size((int)(280 * u), (int)(220 * u));
            Location = new Point(screen.Left + (screen.Width - Width) / 2, screen.Top + (screen.Height - Height) / 2);
            Opacity = 0.94;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80 | 0x08000000 | 0x20;   // TOOLWINDOW · NOACTIVATE · TRANSPARENT(마우스가 지나감)
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { int round = 2; Native.DwmSetWindowAttribute(Handle, 33, ref round, sizeof(int)); } catch { }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Prepare(g);
            g.Clear(Theme.Surface);
            Theme.StrokeRound(g, new RectangleF(1, 1, Width - 2, Height - 2), 14 * u, Theme.Light, 3 * u);
            Theme.DrawText(g, number, Theme.NumberFont, 72 * u, FontStyle.Bold, Theme.Text, new RectangleF(0, 8 * u, Width, 120 * u), StringAlignment.Center);
            Theme.DrawText(g, title, Theme.UiFont, 13 * u, FontStyle.Bold, Theme.TextDim, new RectangleF(10 * u, 128 * u, Width - 20 * u, 30 * u), StringAlignment.Center);
            Theme.DrawText(g, Role, Theme.UiFont, 13 * u, FontStyle.Bold, Theme.Light, new RectangleF(10 * u, 164 * u, Width - 20 * u, 30 * u), StringAlignment.Center);
        }
    }

    // 처음 설정 창 (세 단계)
    class SetupWizard : Form
    {
        readonly float scale;
        int page;
        SideMonitor primary;
        List<MonitorCheck> items = new List<MonitorCheck>();
        bool enumerating;
        bool listed;   // 모니터 목록을 다 읽었는지: 그 전에는 넘어가거나 저장하지 않는다 (V_2.17, Codex 리뷰 #13)
        Panel rowsBox1, rowsBox2;   // 모니터 줄 칸: 네 대 이상이면 스크롤 (V_2.17, Codex 리뷰 #13)

        readonly Label[] steps = new Label[3];
        readonly Panel[] pages = new Panel[3];
        readonly PillButton btnBack, btnNext, btnLater, btnRecheck;
        readonly LayoutMap map1, map2;
        readonly Label lblGuide1, lblWarn2, lblChosen;
        readonly DarkCheck chkAgree, chkAuto, chkHot;
        readonly List<Control> rows1 = new List<Control>(), rows2 = new List<Control>();
        readonly List<IdentifyForm> overlays = new List<IdentifyForm>();

        public SetupWizard(float scale)
        {
            this.scale = scale;
            Text = "깜빡이 처음 설정";
            Icon = Theme.LoadAppIcon();
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = true;   // 처음 실행 때 다른 창 뒤에 숨어도 찾을 수 있게
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = new Font(Theme.UiFont, 10f);
            ClientSize = new Size(S(560), S(500));
            KeyPreview = true;

            AddLabel(this, "깜빡이 처음 설정", 15f, FontStyle.Bold, Theme.Text, 22, 14, 400, 34);
            string[] names = { "1  모니터 확인", "2  위치 정하기", "3  동의" };
            for (int i = 0; i < 3; i++) steps[i] = AddLabel(this, names[i], 10f, FontStyle.Bold, Theme.TextFaint, 22 + i * 130, 50, 124, 24);

            for (int i = 0; i < 3; i++)
            {
                pages[i] = new Panel { Bounds = R(0, 84, 560, 356), BackColor = Theme.Bg, Visible = false };
                Controls.Add(pages[i]);
            }

            // ---- 1 모니터 확인 ----
            var p1 = pages[0];
            AddLabel(p1, "연결된 화면이에요. 모니터마다 제어할 수 있는지 확인할게요.\n상태를 읽기만 하고, 아무것도 바꾸지 않아요.", 9.5f, FontStyle.Regular, Theme.TextDim, 22, 0, 396, 42);
            btnRecheck = new PillButton(Glyph.Refresh, "다시 확인", Theme.Power) { Bounds = R(420, 4, 118, 36) };
            btnRecheck.Click += delegate { StartCheck(); };
            p1.Controls.Add(btnRecheck);
            map1 = new LayoutMap(scale) { Bounds = R(22, 48, 516, 150) };
            p1.Controls.Add(map1);
            rowsBox1 = new Panel { Bounds = R(0, 206, 560, 92), BackColor = Theme.Bg, AutoScroll = true };
            p1.Controls.Add(rowsBox1);
            lblGuide1 = AddLabel(p1, "", 9.5f, FontStyle.Regular, Theme.Warn, 22, 300, 516, 52);

            // ---- 2 위치 정하기 ----
            var p2 = pages[1];
            AddLabel(p2, "각 화면 가운데에 큰 번호를 띄웠어요. 번호를 보고 모니터마다 자리를 골라 주세요.\n꺼져 있는(대기) 모니터에는 번호가 보이지 않아요.", 9.5f, FontStyle.Regular, Theme.TextDim, 22, 0, 516, 42);
            map2 = new LayoutMap(scale) { Bounds = R(22, 48, 516, 150), ShowRoles = true };
            p2.Controls.Add(map2);
            rowsBox2 = new Panel { Bounds = R(0, 208, 560, 122), BackColor = Theme.Bg, AutoScroll = true };
            p2.Controls.Add(rowsBox2);
            lblWarn2 = AddLabel(p2, "", 9.5f, FontStyle.Bold, Theme.Warn, 22, 330, 516, 26);

            // ---- 3 동의 ----
            var p3 = pages[2];
            AddLabel(p3, "깜빡이가 하는 일", 11.5f, FontStyle.Bold, Theme.Text, 22, 0, 516, 28);
            AddLabel(p3,
                "·  고른 모니터를 켜고, 대기 상태로 꺼요 (모니터의 DDC/CI 전원 명령)\n" +
                "    완전히 끄지 않으므로 깜빡이 · 모니터 버튼으로 언제든 다시 켤 수 있어요\n" +
                "·  모니터 · 노트북 밝기와 Windows 음량 · 출력 장치를 바꿔요\n" +
                "·  설정은 이 PC 에만 저장하고, 어디로도 보내지 않아요\n" +
                "·  트레이 메뉴 '모니터 설정…' 에서 언제든 다시 정할 수 있어요",
                9.5f, FontStyle.Regular, Theme.TextDim, 22, 30, 516, 112);
            lblChosen = AddLabel(p3, "", 10f, FontStyle.Bold, Theme.Light, 22, 150, 516, 26);
            chkAgree = AddCheck(p3, "위 내용에 동의하고 모니터를 연결할게요", false, 22, 190);
            chkAgree.Font = new Font(Theme.UiFont, 11f, FontStyle.Bold);
            chkAgree.CheckedChanged += delegate { UpdateButtons(); };
            chkAuto = AddCheck(p3, "Windows 시작 때 알림 영역에서 실행", AutoStart.IsOn, 22, 232);
            chkHot = AddCheck(p3, "단축키 Ctrl+Alt+← 왼쪽 · ↓ 음소거 · → 오른쪽 쓰기", MainForm.HotkeysOn, 22, 266);

            // ---- 아래 단추 ----
            btnLater = new PillButton("", "나중에", Theme.TextDim, ButtonKind.Quiet) { Bounds = R(16, 450, 96, 38) };
            btnLater.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            btnBack = new PillButton("", "이전", Theme.TextDim) { Bounds = R(338, 450, 96, 38) };
            btnBack.Click += delegate { GoTo(page - 1); };
            btnNext = new PillButton("", "다음", Theme.On, ButtonKind.Primary) { Bounds = R(442, 450, 96, 38) };
            btnNext.Click += delegate { Next(); };
            Controls.Add(btnLater); Controls.Add(btnBack); Controls.Add(btnNext);

            GoTo(0);
        }

        // 창 손잡이가 생긴 뒤에 찾기 시작 (백그라운드 결과를 BeginInvoke 로 받으려면 손잡이가 있어야 한다)
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            StartCheck();
        }

        // ---------------- 도우미 ----------------

        int S(float v) { return (int)Math.Round(v * scale); }
        Rectangle R(int x, int y, int w, int h) { return new Rectangle(S(x), S(y), S(w), S(h)); }

        Label AddLabel(Control parent, string text, float size, FontStyle style, Color color, int x, int y, int w, int h)
        {
            var l = new Label
            {
                Text = text, Font = new Font(Theme.UiFont, size, style), ForeColor = color, BackColor = Color.Transparent,
                AutoSize = false, Bounds = R(x, y, w, h), TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false, AutoEllipsis = true
            };
            parent.Controls.Add(l);
            return l;
        }

        DarkCheck AddCheck(Control parent, string text, bool on, int x, int y)
        {
            var c = new DarkCheck(text, on, Theme.On) { Bounds = R(x, y, 516, 32), Font = new Font(Theme.UiFont, 10.5f) };
            parent.Controls.Add(c);
            return c;
        }

        // ---------------- 1단계: 찾기 · 확인 (백그라운드) ----------------

        void StartCheck()
        {
            if (enumerating) return;
            enumerating = true;
            listed = false;
            UpdateButtons();   // 찾는 동안 바로 "다음" 을 막는다
            btnRecheck.Enabled = false;
            lblGuide1.Text = "모니터를 찾는 중…";
            lblGuide1.ForeColor = Theme.TextDim;
            ThreadPool.QueueUserWorkItem(delegate
            {
                var all = MonitorControl.EnumMonitors();
                OnUi(delegate { BuildItems(all); });
                // 모니터마다 전원 · 밝기 읽기 (읽기만)
                List<MonitorCheck> snapshot = null;
                OnUiWait(delegate { snapshot = new List<MonitorCheck>(items); });
                if (snapshot != null)
                    foreach (var it in snapshot)
                    {
                        int p = MonitorControl.ReadPower(it.M);
                        int max, b = p >= 0 ? MonitorControl.ReadBrightness(it.M, out max) : -1;
                        var item = it;
                        OnUi(delegate { item.Power = p; item.Bright = b; RefreshPage1(); map2.Invalidate(); });
                    }
                OnUi(delegate { enumerating = false; btnRecheck.Enabled = true; RefreshPage1(); });
            });
        }

        void BuildItems(List<SideMonitor> all)
        {
            // 지금 고른 자리: 설정을 마쳤으면 저장한 ID, 아니면 위치로 추측
            var guess = MonitorSetup.Done ? MonitorControl.SidesFrom(all) : MonitorControl.GuessSides(all);
            items = new List<MonitorCheck>();
            primary = null;
            int n = 0;
            var sorted = new List<SideMonitor>(all);
            sorted.Sort(delegate (SideMonitor a, SideMonitor b) { return a.CenterX.CompareTo(b.CenterX); });   // 번호는 왼쪽부터
            foreach (var m in sorted)
            {
                if (m.Primary) { primary = m; continue; }
                var it = new MonitorCheck { M = m, Number = ++n };
                SideMonitor g;
                if (guess.TryGetValue(1, out g) && g.Id == m.Id) it.Role = 1;
                else if (guess.TryGetValue(2, out g) && g.Id == m.Id) it.Role = 2;
                items.Add(it);
            }
            map1.Primary = map2.Primary = primary;
            map1.Items = map2.Items = items;
            listed = true;
            BuildRows();
            RefreshPage1();
            if (page == 1) ShowOverlays();
        }

        void BuildRows()
        {
            foreach (var c in rows1) { rowsBox1.Controls.Remove(c); c.Dispose(); }
            foreach (var c in rows2) { rowsBox2.Controls.Remove(c); c.Dispose(); }
            rows1.Clear(); rows2.Clear();
            rowsBox1.AutoScrollPosition = rowsBox2.AutoScrollPosition = Point.Empty;

            // V_2.17: 세 대까지만 보이던 것을 모두 보이게 (네 대부터는 칸 안에서 스크롤). 자리를 정하는 모든 모니터를 고칠 수 있어야 한다
            bool scroll = items.Count > 3;
            int wEnd = scroll ? 520 : 538;   // 스크롤 막대 자리
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                string size = it.M.Bounds.Width + "×" + it.M.Bounds.Height;
                rows1.Add(AddLabel(rowsBox1, it.Circled + "  " + it.M.Model + "   " + size, 10f, FontStyle.Bold, Theme.Text, 22, i * 30, 262, 28));
                var st = AddLabel(rowsBox1, "", 10f, FontStyle.Bold, Theme.TextDim, 290, i * 30, wEnd - 290, 28);
                st.Tag = it;
                rows1.Add(st);

                rows2.Add(AddLabel(rowsBox2, it.Circled + "  " + it.M.Model, 10.5f, FontStyle.Bold, Theme.Text, 22, 2 + i * 42, 236, 34));
                // V_2.13: 흰 콤보 상자 대신 [왼쪽 | 오른쪽 | 사용 안 함] 선택 막대
                var cb = new Segmented(new[] { "왼쪽", "오른쪽", "사용 안 함" }, it.Role == 1 ? 0 : it.Role == 2 ? 1 : 2, Theme.Light)
                {
                    Bounds = R(262, 2 + i * 42, wEnd - 262, 34)
                };
                var item = it;
                cb.SelectedIndexChanged += delegate
                {
                    item.Role = cb.SelectedIndex == 0 ? 1 : cb.SelectedIndex == 1 ? 2 : 0;
                    map2.Invalidate();
                    UpdateOverlayRoles();
                    UpdateButtons();
                };
                rowsBox2.Controls.Add(cb);
                rows2.Add(cb);
            }
        }

        void RefreshPage1()
        {
            int fail = 0, checking = 0;
            foreach (var c in rows1)
            {
                var it = c.Tag as MonitorCheck;
                if (it == null) continue;
                var l = (Label)c;
                if (it.Checking) { l.Text = "확인 중…"; l.ForeColor = Theme.TextDim; }
                else if (it.Ok) { l.Text = "✓  제어 가능 · " + MonitorControl.PowerText(it.Power) + (it.Bright >= 0 ? " · 밝기 " + it.Bright : ""); l.ForeColor = Theme.On; }
                else { l.Text = "✕  응답이 없어요"; l.ForeColor = Theme.Warn; }
            }
            foreach (var it in items) { if (it.Checking) checking++; else if (!it.Ok) fail++; }
            map1.Invalidate();

            if (enumerating && items.Count == 0) return;
            if (items.Count == 0)
            {
                lblGuide1.ForeColor = Theme.Warn;
                lblGuide1.Text = "주 화면 말고 연결된 모니터가 없어요. 모니터를 연결한 뒤 '다시 확인' 을 눌러 주세요.";
            }
            else if (checking > 0) { lblGuide1.ForeColor = Theme.TextDim; lblGuide1.Text = "모니터마다 DDC/CI 로 상태를 읽는 중…"; }
            else if (fail > 0)
            {
                lblGuide1.ForeColor = Theme.Warn;
                lblGuide1.Text = "응답이 없는 모니터는 모니터 메뉴(OSD) 에서 'DDC/CI' 를 켜 주세요.\n켠 뒤 '다시 확인' 을 누르세요. 그래도 안 되면 다른 케이블(HDMI · DP)을 써 보세요.";
            }
            else { lblGuide1.ForeColor = Theme.On; lblGuide1.Text = "모든 모니터를 제어할 수 있어요. '다음' 을 눌러 자리를 정해 주세요."; }
            UpdateButtons();
        }

        // ---------------- 2단계: 번호 띄우기 ----------------

        void ShowOverlays()
        {
            HideOverlays();
            foreach (var it in items)
            {
                var f = new IdentifyForm(it.M.Bounds, it.Number.ToString(), it.M.Model, scale);
                f.Role = MonitorCheck.RoleText(it.Role);
                f.Tag = it;
                overlays.Add(f);
                f.Show();
            }
        }

        void UpdateOverlayRoles()
        {
            foreach (var f in overlays)
            {
                var it = (MonitorCheck)f.Tag;
                f.Role = MonitorCheck.RoleText(it.Role);
                f.Invalidate();
            }
        }

        void HideOverlays()
        {
            foreach (var f in overlays) { f.Close(); f.Dispose(); }
            overlays.Clear();
        }

        // 같은 자리를 두 모니터에 고르면 안 된다
        string RoleProblem()
        {
            int left = 0, right = 0;
            foreach (var it in items) { if (it.Role == 1) left++; if (it.Role == 2) right++; }
            if (left > 1) return "왼쪽 모니터를 두 대 골랐어요. 한 대만 골라 주세요.";
            if (right > 1) return "오른쪽 모니터를 두 대 골랐어요. 한 대만 골라 주세요.";
            if (items.Count > 0 && left == 0 && right == 0) return "모니터를 하나도 고르지 않았어요. 이대로면 모니터를 켜고 끌 수 없어요.";
            return null;
        }

        // ---------------- 넘기기 ----------------

        void GoTo(int p)
        {
            if (p < 0 || p > 2) return;
            page = p;
            for (int i = 0; i < 3; i++)
            {
                pages[i].Visible = i == p;
                steps[i].ForeColor = i == p ? Theme.Light : i < p ? Theme.TextDim : Theme.TextFaint;
            }
            if (p == 1) ShowOverlays(); else HideOverlays();
            if (p == 2) lblChosen.Text = ChosenText();
            UpdateButtons();
        }

        string ChosenText()
        {
            string l = "없음", r = "없음";
            foreach (var it in items) { if (it.Role == 1) l = it.M.Model; if (it.Role == 2) r = it.M.Model; }
            return "왼쪽: " + l + "    ·    오른쪽: " + r;
        }

        void UpdateButtons()
        {
            btnBack.Visible = page > 0;
            btnNext.Text = page == 2 ? "완료" : "다음";
            string problem = RoleProblem();
            if (page == 1)
            {
                lblWarn2.Text = problem ?? "";
                // '하나도 안 고름' 은 경고만, 같은 자리 두 대는 막는다
                btnNext.Enabled = problem == null || problem.StartsWith("모니터를 하나도");
            }
            else if (page == 2) btnNext.Enabled = chkAgree.Checked;
            else btnNext.Enabled = listed;
            btnNext.Invalidate();
        }

        void Next()
        {
            if (!btnNext.Enabled || !listed) return;
            if (page < 2) { GoTo(page + 1); return; }
            Save();
        }

        void Save()
        {
            string left = "", right = "";
            var known = new List<string>();
            foreach (var it in items)
            {
                known.Add(it.M.Id);
                if (it.Role == 1) left = it.M.Id;
                if (it.Role == 2) right = it.M.Id;
            }
            MonitorSetup.LeftId = left;
            MonitorSetup.RightId = right;
            MonitorSetup.Known = string.Join(";", known.ToArray());
            MonitorSetup.Done = true;
            MonitorSetup.Asked = true;
            if (chkAuto.Checked != AutoStart.IsOn) AutoStart.Set(chkAuto.Checked);
            MainForm.HotkeysOn = chkHot.Checked;
            DialogResult = DialogResult.OK;
            Close();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            HideOverlays();
            base.OnFormClosed(e);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.TitleBar(Handle);   // 밝게 · 어둡게 (V_2.16)
        }

        void OnUi(MethodInvoker a)
        {
            try { if (!IsDisposed && IsHandleCreated) BeginInvoke(a); } catch (InvalidOperationException) { }
        }

        void OnUiWait(MethodInvoker a)
        {
            try { if (!IsDisposed && IsHandleCreated) Invoke(a); } catch (InvalidOperationException) { }   // ObjectDisposedException 도 여기에 포함
        }
    }

    // ---------------- 메인 창 쪽 ----------------
    partial class MainForm
    {
        bool setupOpen;
        readonly HashSet<string> newMonitorTold = new HashSet<string>();

        // 처음 실행: 창으로 시작했으면 설정 창을 띄우고, 트레이로 시작했으면 풍선으로 한 번 알린다
        void MaybeAskSetup()
        {
            if (MonitorSetup.Asked) return;
            if (startHidden)
            {
                MonitorSetup.Asked = true;
                Balloon("처음 설정이 남았어요. 트레이 메뉴 '모니터 설정…' 에서 모니터를 연결해 주세요.", ToolTipIcon.Info);
            }
            else Shown += delegate { BeginInvoke((MethodInvoker)OpenSetup); };
        }

        void OpenSetup()
        {
            if (setupOpen) return;
            setupOpen = true;
            CommitEdit();
            try
            {
                DialogResult result;
                using (var f = new SetupWizard(scale))
                {
                    bool owned = Visible;
                    f.StartPosition = owned ? FormStartPosition.CenterParent : FormStartPosition.CenterScreen;
                    if (!owned) f.TopMost = true;
                    result = owned ? f.ShowDialog(this) : f.ShowDialog();
                }
                MonitorSetup.Asked = true;
                if (result != DialogResult.OK) return;
                ApplyHotkeySetting();
                autoLast.Clear();
                newMonitorTold.Clear();
                ShowMessage("✓  모니터를 연결했어요", Theme.On, true);
                RefreshAll();   // 고른 모니터로 다시 읽기 (밝기 · 전원 대상도 새로 만든다)
            }
            finally { setupOpen = false; }
        }

        // 설정 때 없던 모니터가 연결되면 한 번 알린다 (RefreshAll 에서 부름)
        void CheckNewMonitors(List<SideMonitor> all)
        {
            if (!MonitorSetup.Done) return;
            var known = new HashSet<string>(MonitorSetup.Known.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
            foreach (var m in all)
            {
                if (m.Primary || known.Contains(m.Id) || !newMonitorTold.Add(m.Id)) continue;
                Balloon("새 모니터를 찾았어요 (" + m.Model + "). 트레이 메뉴 '모니터 설정…' 에서 자리를 정해 주세요.", ToolTipIcon.Info);
            }
        }
    }
}
