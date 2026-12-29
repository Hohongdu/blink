// 깜빡이 트레이 · Copilot 키 퇴근 (V_1.9)
//   - 알림 영역(트레이)에 늘 떠 있고, 창을 닫아도 아이콘으로 남는다. 트레이 메뉴 '종료'로 완전히 끈다.
//   - Windows 시작 때 트레이로 실행 (HKCU Run, 값 이름 "깜빡이", 인자 --tray)
//   - 한 번만 실행: 이미 켜져 있으면 새로 켜지 않고 그 창을 보여 준다 (이름 있는 Mutex · Event)
//   - Copilot 키(Win + Shift + F23)를 키보드 훅으로 가로채 5초 카운트다운 뒤 퇴근 장면
//   - Ctrl + Copilot 키 = 작업 시작 장면 (카운트다운 없이 바로, 초록 진행 창) (V_1.10)
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SideMonitorSwitch
{
    // ---------------- Windows 시작 때 실행 ----------------
    static class AutoStart
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string ValueName = "깜빡이";

        static string Command { get { return "\"" + Application.ExecutablePath + "\" --tray"; } }

        public static bool IsOn
        {
            get
            {
                try { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && (k.GetValue(ValueName) as string) == Command; }
                catch { return false; }
            }
        }

        public static bool Set(bool on)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (on) k.SetValue(ValueName, Command);
                    else if (k.GetValue(ValueName) != null) k.DeleteValue(ValueName);
                }
                return IsOn == on;
            }
            catch { return false; }
        }
    }

    // ---------------- 한 번만 실행 ----------------
    static class SingleInstance
    {
        public const string MutexName = @"Local\Kkambbagi.SingleInstance";
        public const string ShowEventName = @"Local\Kkambbagi.Show";
        public const string QuitEventName = @"Local\Kkambbagi.Quit";

        // 이미 실행 중인 깜빡이에게 신호를 보낸다. 실행 중이 아니면 false.
        public static bool Signal(string eventName)
        {
            try { using (var e = EventWaitHandle.OpenExisting(eventName)) { e.Set(); return true; } }
            catch { return false; }
        }
    }

    // ---------------- Copilot 키 가로채기 (저수준 키보드 훅) ----------------
    // Copilot 키 = 왼쪽 Win + 왼쪽 Shift + F23. Windows 가 이미 이 조합을 단축키로 쓰고 있어(Microsoft 365 실행)
    // RegisterHotKey 는 실패한다(오류 1409). 훅은 단축키 처리보다 먼저 키를 받으므로 F23 을 삼키면 Windows 쪽은 실행되지 않는다.
    static class CopilotKey
    {
        const int WH_KEYBOARD_LL = 13;
        const int WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104;
        const int VK_F23 = 0x86, VK_ESCAPE = 0x1B;
        const byte MaskKey = 0xE8;          // 쓰이지 않는 키 번호. Win 키만 눌렀다 뗀 것처럼 보여 시작 메뉴가 열리는 것을 막는다
        const int LLKHF_INJECTED = 0x10;
        const uint KEYEVENTF_KEYUP = 2;

        [StructLayout(LayoutKind.Sequential)]
        struct KBDLLHOOKSTRUCT { public int vkCode, scanCode, flags, time; public IntPtr extraInfo; }

        delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr hMod, uint threadId);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        const int VK_CONTROL = 0x11;

        static readonly HookProc proc = OnKey;   // 가비지 수집되지 않게 붙잡아 둔다
        static IntPtr hook = IntPtr.Zero;
        static bool f23Down;

        public static Action<bool> Pressed; // Copilot 키를 눌렀을 때, 인자 = Ctrl 을 함께 눌렀는지 (UI 스레드에서 불림, 오래 걸리면 안 됨)
        public static Action EscPressed;    // CaptureEsc 가 켜져 있을 때 Esc
        public static volatile bool CaptureEsc;

        public static bool Installed { get { return hook != IntPtr.Zero; } }

        public static bool Install()
        {
            Uninstall();
            hook = SetWindowsHookEx(WH_KEYBOARD_LL, proc, GetModuleHandle(null), 0);
            return hook != IntPtr.Zero;
        }

        public static void Uninstall()
        {
            if (hook != IntPtr.Zero) { UnhookWindowsHookEx(hook); hook = IntPtr.Zero; }
        }

        static IntPtr OnKey(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0)
            {
                var k = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                int msg = (int)wParam;
                bool down = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
                bool injected = (k.flags & LLKHF_INJECTED) != 0;

                if (k.vkCode == VK_F23 && !injected)
                {
                    if (down)
                    {
                        if (!f23Down)   // 꾹 누르고 있을 때의 반복 입력은 무시
                        {
                            f23Down = true;
                            keybd_event(MaskKey, 0, 0, UIntPtr.Zero);
                            keybd_event(MaskKey, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
                            // Ctrl 은 Copilot 키보다 먼저 눌려 있으므로 GetAsyncKeyState 에 이미 반영돼 있다 (V_1.10)
                            bool ctrl = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
                            var p = Pressed; if (p != null) p(ctrl);
                        }
                    }
                    else f23Down = false;
                    return (IntPtr)1;   // Windows 로 넘기지 않음 → Microsoft 365 가 열리지 않음
                }

                if (down && !injected && CaptureEsc && k.vkCode == VK_ESCAPE)
                {
                    var e = EscPressed; if (e != null) e();
                    return (IntPtr)1;
                }
            }
            return CallNextHookEx(hook, code, wParam, lParam);
        }
    }

    // ---------------- 5초 카운트다운 창 ----------------
    // 다른 프로그램을 쓰는 중에도 뜨지만 포커스를 빼앗지 않는다. 취소는 Esc · Copilot 키 · '취소' 단추.
    class CountdownForm : Form
    {
        readonly Label lblNum, lblTitle, lblHint;
        readonly PillButton btnCancel;
        readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval = 1000 };
        int left;
        public event Action Expired;
        public event Action CancelClicked;

        public CountdownForm(int seconds)
        {
            left = seconds;
            float scale;
            using (var g = CreateGraphics()) scale = g.DpiX / 96f;
            Func<int, int> S = v => (int)Math.Round(v * scale);

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Theme.Surface;
            ForeColor = Theme.Text;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(S(380), S(150));
            var wa = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + (wa.Height - Height) / 2);

            lblNum = new Label { Text = left.ToString(), Font = new Font(Theme.NumberFont, 34f, FontStyle.Bold), ForeColor = Theme.Off, BackColor = Color.Transparent,
                                 TextAlign = ContentAlignment.MiddleCenter, Bounds = new Rectangle(S(14), S(18), S(90), S(80)) };
            lblTitle = new Label { Text = "초 뒤 퇴근합니다", Font = new Font(Theme.UiFont, 15f, FontStyle.Bold), ForeColor = Theme.Text, BackColor = Color.Transparent,
                                   TextAlign = ContentAlignment.MiddleLeft, Bounds = new Rectangle(S(104), S(22), S(262), S(36)), UseMnemonic = false, AutoEllipsis = true };
            lblHint = new Label { Text = "모니터 끄기 · 음소거 · 최대 절전\nEsc 또는 Copilot 키로 취소", Font = new Font(Theme.UiFont, 9.5f), ForeColor = Theme.TextDim, BackColor = Color.Transparent,
                                  TextAlign = ContentAlignment.TopLeft, Bounds = new Rectangle(S(106), S(60), S(262), S(44)), UseMnemonic = false };
            btnCancel = new PillButton("", "취소", Theme.Off) { Bounds = new Rectangle(S(276), S(104), S(90), S(34)) };
            btnCancel.Click += delegate { var c = CancelClicked; if (c != null) c(); };
            Controls.AddRange(new Control[] { lblNum, lblTitle, lblHint, btnCancel });

            tick.Tick += delegate
            {
                left--;
                if (left > 0) { lblNum.Text = left.ToString(); return; }
                tick.Stop();
                var e = Expired; if (e != null) e();
            };
        }

        public void Begin() { Show(); tick.Start(); System.Media.SystemSounds.Asterisk.Play(); }

        // 카운트다운이 끝나고 퇴근이 진행되는 동안 진행 상황을 보여 준다
        public void ShowProgress(string text)
        {
            tick.Stop();
            lblNum.Text = "…";
            lblTitle.Text = startMode ? "작업을 시작하는 중" : "퇴근하는 중";
            lblHint.Text = text;
            btnCancel.Visible = false;
        }

        // Ctrl + Copilot 키 = 작업 시작 (V_1.10): 카운트다운 없이 같은 창을 초록 테두리 진행 창으로 쓴다
        bool startMode;
        Color accent = Theme.Off;

        public static CountdownForm ForStart()
        {
            var f = new CountdownForm(0) { startMode = true, accent = Theme.On };
            f.lblNum.ForeColor = Theme.On;
            f.ShowProgress("모니터 켜기 · 밝기 · 소리 되돌리기");
            f.Show();
            return f;
        }

        // 결과를 잠깐 보여 주고 닫는다
        public void ShowResult(bool ok, string text)
        {
            lblNum.Text = ok ? "✓" : "!";
            lblNum.ForeColor = ok ? Theme.On : Theme.Warn;
            lblTitle.Text = ok ? "작업을 시작했어요" : "일부만 됐어요";
            lblHint.Text = text;
            var t = new System.Windows.Forms.Timer { Interval = ok ? 2500 : 6000 };
            t.Tick += delegate { t.Dispose(); if (!IsDisposed) Close(); };
            t.Start();
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x08 | 0x80 | 0x08000000;   // WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE
                return cp;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var p = new Pen(accent, 2)) e.Graphics.DrawRectangle(p, 1, 1, ClientSize.Width - 2, ClientSize.Height - 2);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tick.Dispose();
            base.Dispose(disposing);
        }
    }

    // ---------------- 메인 창: 트레이 · Copilot 키 ----------------
    partial class MainForm
    {
        NotifyIcon tray;
        ToolStripMenuItem miAutoStart, miMini, miAutoBright;
        ToolStripMenuItem[] miTheme;   // 화면 모양: Windows 설정 따라가기 · 밝게 · 어둡게 (V_2.16)
        CountdownForm countdown;
        bool startHidden, reallyExit, trayTipShown;
        EventWaitHandle showEvent, quitEvent;

        public MainForm(bool startInTray, EventWaitHandle show, EventWaitHandle quit) : this()
        {
            startHidden = startInTray;
            showEvent = show;
            quitEvent = quit;
            SetupTray();
        }

        void SetupTray()
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("열기", null, delegate { ShowFromTray(); });
            menu.Items.Add("모니터 설정…", null, delegate { OpenSetup(); });   // 처음 설정 다시 (V_2.12)
            menu.Items.Add("작업 시작  (Ctrl + Copilot)", null, delegate { TrayStartWork(); });
            menu.Items.Add("퇴근 5초 뒤  (Copilot)", null, delegate { BeginLeaveCountdown(); });
            menu.Items.Add(new ToolStripSeparator());
            // 전역 단축키 안내 (누르는 항목이 아니라 보여 주기만)
            menu.Items.Add(new ToolStripMenuItem("Ctrl+Alt  ←  왼쪽 모니터 · ↓ 음소거 · → 오른쪽 모니터") { Enabled = false });
            menu.Items.Add(new ToolStripSeparator());
            miMini = new ToolStripMenuItem("미니 위젯");
            miMini.Click += delegate { ToggleMiniFromMenu(); };
            menu.Items.Add(miMini);
            miAutoBright = new ToolStripMenuItem("시간대 자동 밝기…");
            miAutoBright.Click += delegate { OpenSchedule(); };
            menu.Items.Add(miAutoBright);
            // 배터리 충전 한도 (V_3.3): BIOS 설정이라 고를 때마다 관리자 승인을 받는다
            var miCharge = new ToolStripMenuItem("배터리 충전");
            AddChargeItems(miCharge.DropDownItems);
            miCharge.DropDown.Renderer = new DarkMenuRenderer();
            menu.Items.Add(miCharge);
            // 화면 모양 (V_2.16): 기본은 Windows 의 "기본 앱 모드" 를 따라간다
            var miLook = new ToolStripMenuItem("화면 모양");
            string[] looks = Theme.ModeNames;
            miTheme = new ToolStripMenuItem[looks.Length];
            for (int i = 0; i < looks.Length; i++)
            {
                int mode = i;
                miTheme[i] = new ToolStripMenuItem(looks[i]);
                miTheme[i].Click += delegate { SetThemeMode(mode); };   // 큰 창 단추와 같은 길 (V_2.18)
                miLook.DropDownItems.Add(miTheme[i]);
            }
            miLook.DropDown.Renderer = new DarkMenuRenderer();
            menu.Items.Add(miLook);
            miAutoStart = new ToolStripMenuItem("Windows 시작 때 실행") { CheckOnClick = false };
            miAutoStart.Click += delegate
            {
                bool want = !AutoStart.IsOn;
                if (!AutoStart.Set(want)) Balloon("시작 프로그램 설정을 바꾸지 못했어요", ToolTipIcon.Warning);
                miAutoStart.Checked = AutoStart.IsOn;
            };
            menu.Items.Add(miAutoStart);
            menu.Items.Add("종료", null, delegate { ExitApp(); });
            menu.Opening += delegate
            {
                miAutoStart.Checked = AutoStart.IsOn; miMini.Checked = MiniOn; miAutoBright.Checked = BrightSchedule.Enabled;
                for (int i = 0; i < miTheme.Length; i++) miTheme[i].Checked = Theme.Mode == i;
                UpdateCharge();
            };
            menu.Renderer = new DarkMenuRenderer();   // 트레이 메뉴도 앱과 같은 색 (V_2.16)
            menu.Font = new Font(Theme.UiFont, 9.5f);

            tray = new NotifyIcon
            {
                Icon = Theme.LoadAppIcon(),
                Text = Theme.AppTitle + " · Copilot 퇴근 · Ctrl+Copilot 시작",   // 63자 이하
                ContextMenuStrip = menu,
                Visible = true
            };
            // 왼쪽 클릭 = 미니 팝업 (V_2.1). 큰 창은 팝업의 ⤢ 단추나 메뉴 '열기'
            tray.MouseClick += delegate (object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) TogglePopup(); };

            CopilotKey.Pressed = delegate (bool ctrl) { OnUi(delegate { OnCopilotKey(ctrl); }); };
            CopilotKey.EscPressed = delegate { OnUi(delegate { CancelCountdown("취소했어요"); }); };

            // 훅은 이 UI 스레드의 메시지 루프에서 불린다. 생성자가 CreateGraphics 로 손잡이를 이미 만들었으므로 바로 건다.
            if (!CopilotKey.Install()) Balloon("Copilot 키를 연결하지 못했어요. 깜빡이를 다시 켜 주세요.", ToolTipIcon.Warning);
            SetupHotkeys();   // Ctrl+Alt+← · ↓ · → (V_2.6)
            SetupAutoBright();   // 시간대 자동 밝기 (V_2.11)
            // 최대 절전에서 깨어나면 훅을 다시 건다 (혹시 풀렸을 때를 대비)
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            // 바깥에서 바뀐 것을 따라간다 (V_3.1): 소리 알림 · 모니터 연결/배치 · 잠금 풀림. DDC 전원은 알림이 없어 전처럼 누르는 순간 읽는다
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            SystemEvents.SessionSwitch += OnSessionSwitch;
            devices.Watch();
            // Windows 의 밝게 · 어둡게 설정이 바뀌면 따라간다 (V_2.16, "Windows 설정 따라가기" 일 때만 실제로 바뀐다)
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            Theme.Changed += OnThemeChanged;

            FormClosing += delegate (object s, FormClosingEventArgs e)
            {
                // X 단추로 닫으면 숨기기만 한다. 트레이 메뉴 '종료' · Windows 종료 때만 끝낸다.
                if (e.CloseReason == CloseReason.UserClosing && !reallyExit)
                {
                    e.Cancel = true;
                    Hide();
                    if (!trayTipShown) { trayTipShown = true; Balloon("깜빡이는 알림 영역에서 계속 실행 중이에요. Copilot 키 = 퇴근, Ctrl + Copilot 키 = 작업 시작", ToolTipIcon.Info); }
                }
            };
            FormClosed += delegate
            {
                SystemEvents.PowerModeChanged -= OnPowerModeChanged;
                SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
                SystemEvents.SessionSwitch -= OnSessionSwitch;
                SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
                Theme.Changed -= OnThemeChanged;
                CopilotKey.Uninstall();
                if (countdown != null) { countdown.Close(); countdown = null; }
                tray.Visible = false;
                tray.Dispose();
            };

            // 다른 깜빡이(두 번째 실행 · 빌드 스크립트)가 보낸 신호를 기다린다
            WaitForSignal(showEvent, delegate { ShowFromTray(); });
            WaitForSignal(quitEvent, delegate { ExitApp(); });

            SetupMini();
            MaybeAskSetup();   // 처음 실행이면 모니터 설정 (V_2.12)
            // 시작하자마자 상태를 한 번 읽는다 (V_2.19). 트레이로 시작하고 위젯도 끄면 창이 활성화되지도, 위젯에 마우스가 오지도 않아
            // loaded 가 계속 false → 단축키 · 시간대 자동 밝기가 아무것도 하지 않았다. 다른 곳과 겹쳐 불려도 장치 서비스가 한 번만 읽는다 (V_3.0).
            BeginInvoke((MethodInvoker)RefreshAll);
        }

        void WaitForSignal(EventWaitHandle ev, MethodInvoker action)
        {
            if (ev == null) return;
            var t = new Thread(delegate ()
            {
                while (true)
                {
                    try { ev.WaitOne(); } catch { return; }
                    if (IsDisposed) return;
                    OnUi(action);
                }
            }) { IsBackground = true };
            t.Start();
        }

        void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category == UserPreferenceCategory.General) OnUi(delegate { Theme.Restyle(); });
        }

        // 화면 모양이 바뀌면 타일 상태 글자색 · 위젯 줄을 새 색으로 다시 만든다 (V_2.17)
        void OnThemeChanged()
        {
            Render();
            UpdateMinis();
        }

        void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode != PowerModes.Resume) return;
            OnUi(delegate { CopilotKey.Install(); });
            devices.Resumed();
        }

        void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            devices.DisplaysChanged();
            OnUi(delegate { if (floating != null) floating.PlaceAgain(); });   // 위젯이 화면 밖에 남지 않게 (V_3.2)
        }

        // 잠근 동안 바뀐 것(모니터가 스스로 대기로 간 것 등)을 돌아오자마자 보여 준다
        void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionUnlock) devices.Refresh();
        }

        // Application.Run 이 창을 보이게 할 때, 트레이로 시작했으면 숨긴 채로 둔다 (손잡이는 만들어 둔다)
        protected override void SetVisibleCore(bool value)
        {
            if (startHidden)
            {
                startHidden = false;
                if (!IsHandleCreated) CreateHandle();
                value = false;
            }
            base.SetVisibleCore(value);
        }

        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int cmd);
        const int SW_RESTORE = 9;

        void ShowFromTray()
        {
            if (popup != null) popup.Hide();
            Show();
            // 최소화 → 위젯 때 숨긴 창의 WindowState 만 Normal 로 바뀌고 실제 창은 최소화로 남을 수 있다.
            // 손잡이 기준으로 확실히 되돌린다 (V_3)
            if (WindowState == FormWindowState.Minimized || IsIconic(Handle))
            {
                ShowWindow(Handle, SW_RESTORE);
                WindowState = FormWindowState.Normal;
            }
            KeepOnScreen();
            Activate();
            RefreshAll();
        }

        // 숨어 있는 동안 화면 구성 · 배율이 바뀌면(절전 뒤 모니터 다시 연결 등) 큰 창의 원래 자리가
        // 화면 밖 · 아주 작은 크기로 망가질 수 있다 → 열 때 크기를 설계 크기로, 제목 줄이 어느 화면에도
        // 보이지 않으면 마우스가 있는 화면 가운데로 옮긴다 (V_3)
        void KeepOnScreen()
        {
            Size want = new Size(S(620), S(462));
            if (ClientSize.Width < want.Width * 3 / 4 || ClientSize.Height < want.Height * 3 / 4)
                ClientSize = want;

            Rectangle b = Bounds;
            Rectangle title = new Rectangle(b.Left, b.Top, b.Width, S(30));
            foreach (Screen sc in Screen.AllScreens)
            {
                Rectangle hit = Rectangle.Intersect(sc.WorkingArea, title);
                if (hit.Width >= Math.Min(b.Width, S(120)) && hit.Height >= S(10)) return;
            }
            Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(wa.Left + Math.Max(0, (wa.Width - b.Width) / 2),
                                 wa.Top + Math.Max(0, (wa.Height - b.Height) / 2));
        }

        void ExitApp()
        {
            reallyExit = true;
            Close();
        }

        void Balloon(string text, ToolTipIcon icon)
        {
            if (tray == null) return;
            tray.ShowBalloonTip(4000, Theme.AppTitle, text, icon);
        }

        // ---------- Copilot 키 → 5초 카운트다운 → 퇴근 ----------

        // Copilot 키 = 퇴근(5초 카운트다운), Ctrl + Copilot 키 = 작업 시작(바로) (V_1.10)
        void OnCopilotKey(bool ctrl)
        {
            if (countdown != null)
            {
                // 카운트다운 중에 (Ctrl 과 함께든 아니든) 한 번 더 누르면 취소, 퇴근이 이미 진행 중이면 무시
                if (CopilotKey.CaptureEsc) CancelCountdown("취소했어요");
                return;
            }
            if (ctrl) TrayStartWork(true);
            else BeginLeaveCountdown();
        }

        void BeginLeaveCountdown()
        {
            if (countdown != null) return;
            if (snap.Busy || snap.Scene) { Balloon("지금 다른 작업 중이라 퇴근하지 않았어요", ToolTipIcon.Warning); return; }
            countdown = new CountdownForm(5);
            countdown.Expired += LeaveNow;
            countdown.CancelClicked += delegate { CancelCountdown("취소했어요"); };
            CopilotKey.CaptureEsc = true;
            countdown.Begin();
        }

        void CancelCountdown(string why)
        {
            if (countdown == null || !CopilotKey.CaptureEsc) return;
            CopilotKey.CaptureEsc = false;
            countdown.Close();
            countdown = null;
            Balloon("퇴근을 " + why, ToolTipIcon.None);
        }

        void LeaveNow()
        {
            CopilotKey.CaptureEsc = false;   // 이제부터는 취소 불가 (모니터를 끄기 시작)
            var cd = countdown;
            // 장면은 장치 서비스의 작업 스레드에서 돈다: 그동안 다른 장치 명령은 줄을 서서 기다리고, 화면은 snap.Scene 으로 잠근다 (V_3.0)
            bool accepted = devices.RunScene(
                delegate (IDevices d) { return SceneControl.Leave(d, true, delegate (string t) { OnUi(delegate { if (!cd.IsDisposed) cd.ShowProgress(t); }); }); },
                delegate (SceneResult r)
                {
                    if (!cd.IsDisposed) cd.Close();
                    countdown = null;
                    if (r.Problems.Count > 0) Balloon("퇴근 일부만 됐어요: " + string.Join(", ", r.Problems.ToArray()), ToolTipIcon.Warning);
                    else if (r.HibernateFailed) Balloon("모니터는 껐지만 최대 절전 모드로 들어가지 못했어요", ToolTipIcon.Warning);
                    else Balloon("최대 절전에서 돌아왔어요. Ctrl + Copilot 키로 작업을 시작하세요", ToolTipIcon.Info);
                },
                false);
            if (!accepted)
            {
                cd.Close(); countdown = null;
                Balloon("다른 장면이 실행 중이라 퇴근하지 않았어요", ToolTipIcon.Warning);
                return;
            }
            Adopt();   // 대시보드 잠금 (V_2)
            cd.ShowProgress("시작하는 중…");
        }

        CountdownForm startWin;

        // fromKey = Ctrl + Copilot 키로 불렀을 때. 화면 가운데 초록 진행 창을 띄운다 (트레이 메뉴는 알림만)
        void TrayStartWork(bool fromKey = false)
        {
            if (startWin != null) return;   // 이미 작업 시작 중이면 또 누른 것은 무시
            if (snap.Busy || snap.Scene) { Balloon("지금 다른 작업 중이에요", ToolTipIcon.Warning); return; }
            CountdownForm win = null;
            if (fromKey) { win = startWin = CountdownForm.ForStart(); System.Media.SystemSounds.Asterisk.Play(); }
            bool accepted = devices.RunScene(
                delegate (IDevices d) { return SceneControl.Start(d, delegate (string t) { if (win != null) OnUi(delegate { if (!win.IsDisposed) win.ShowProgress(t); }); }); },
                delegate (SceneResult r)
                {
                    bool ok = r.Problems.Count == 0;
                    string text = ok ? (r.HadSave ? "퇴근 때 설정으로 되돌렸어요" : "모니터를 켰어요")
                                     : string.Join(", ", r.Problems.ToArray());
                    if (win != null && !win.IsDisposed) { win.FormClosed += delegate { startWin = null; }; win.ShowResult(ok, text); }
                    else { startWin = null; Balloon(ok ? "✓ 작업을 시작했어요 · " + text : "일부만 됐어요: " + text, ok ? ToolTipIcon.Info : ToolTipIcon.Warning); }
                },
                true);   // 대기에서 깬 모니터는 몇 초 동안 '응답 없음'일 수 있어 5초 뒤 한 번 더 새로 읽는다
            if (!accepted)
            {
                if (win != null) win.Close();
                startWin = null;
                Balloon("지금 다른 작업 중이에요", ToolTipIcon.Warning);
                return;
            }
            if (win == null) Balloon("작업을 시작하는 중…", ToolTipIcon.None);
            Adopt();   // 대시보드 잠금 (V_2)
        }    }
}
