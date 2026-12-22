// 깜빡이 전역 단축키 (V_2.6)
//   Ctrl + Alt + ←  왼쪽 모니터 켜기/끄기
//   Ctrl + Alt + ↓  소리 음소거 / 켜기
//   Ctrl + Alt + →  오른쪽 모니터 켜기/끄기
//   위젯 단추 배치(왼쪽 모니터 · 소리 · 오른쪽 모니터)와 화살표 방향이 같다. 어느 창을 쓰는 중이든 동작한다.
//
// Copilot 키는 Windows 가 이미 쓰는 조합이라 저수준 훅으로 가로챘지만(Tray.cs), 이 조합은 비어 있으므로
// 정식 RegisterHotKey 를 쓴다: 메인 창 손잡이에 묶여 WM_HOTKEY 로 들어오고, 다른 프로그램이 먼저 잡았으면 실패로 알 수 있다.

using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SideMonitorSwitch
{
    partial class MainForm
    {
        [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        const int WM_HOTKEY = 0x0312;
        const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_NOREPEAT = 0x4000;   // NOREPEAT: 꾹 누르고 있어도 한 번만

        // 단축키 id 1..3 = 위젯 단추 자리 0..2 (MiniToggle 과 같은 순서)
        static readonly Keys[] HotkeyKeys = { Keys.Left, Keys.Down, Keys.Right };
        public static readonly string[] HotkeyText = { "Ctrl+Alt+←", "Ctrl+Alt+↓", "Ctrl+Alt+→" };

        bool hotkeysWanted;

        // 단축키를 쓸지 (처음 설정에서 고름, 기본 켜짐) (V_2.12)
        public static bool HotkeysOn
        {
            get { return MiniSettings.Get("Hotkeys", 1) == 1; }
            set { MiniSettings.Set("Hotkeys", value ? 1 : 0); }
        }

        // 설정이 바뀐 뒤: 켜면 등록, 끄면 해제
        void ApplyHotkeySetting()
        {
            if (HotkeysOn) { hotkeysWanted = true; RegisterHotkeys(); }
            else { UnregisterHotkeys(); hotkeysWanted = false; }
        }
        readonly bool[] hotkeyOk = new bool[3];

        // SetupTray 에서 부른다 (생성자가 손잡이를 이미 만들었다). 실패한 조합이 있으면 알려 준다.
        void SetupHotkeys()
        {
            hotkeysWanted = HotkeysOn;
            if (!hotkeysWanted) return;
            RegisterHotkeys();
            var failed = new System.Collections.Generic.List<string>();
            for (int i = 0; i < 3; i++) if (!hotkeyOk[i]) failed.Add(HotkeyText[i]);
            if (failed.Count > 0)
                Balloon("다른 프로그램이 이미 쓰는 단축키라 연결하지 못했어요: " + string.Join(", ", failed.ToArray()), ToolTipIcon.Warning);
        }

        void RegisterHotkeys()
        {
            if (!hotkeysWanted || !IsHandleCreated) return;
            for (int i = 0; i < 3; i++)
            {
                if (hotkeyOk[i]) continue;
                hotkeyOk[i] = RegisterHotKey(Handle, i + 1, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, (uint)HotkeyKeys[i]);
            }
        }

        void UnregisterHotkeys()
        {
            if (!IsHandleCreated) return;
            for (int i = 0; i < 3; i++)
                if (hotkeyOk[i]) { UnregisterHotKey(Handle, i + 1); hotkeyOk[i] = false; }
        }

        // 창 손잡이가 다시 만들어지면(ShowInTaskbar 변경 등) 등록이 사라지므로 따라서 풀고 다시 건다
        protected override void OnHandleDestroyed(EventArgs e)
        {
            UnregisterHotkeys();
            base.OnHandleDestroyed(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id >= 1 && id <= 3)
                {
                    if (snap.Loaded) MiniToggle(id - 1);   // 상태를 읽기 전에는 무시 (켜짐/꺼짐을 모르고 뒤집지 않게)
                    return;
                }
            }
            base.WndProc(ref m);
        }
    }
}
