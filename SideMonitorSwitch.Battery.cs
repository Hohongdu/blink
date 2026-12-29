// 깜빡이 배터리 충전 한도 (V_3.3)
//   충전을 멈추는 일은 Windows 가 아니라 노트북 BIOS 가 한다. HP BIOS 의 "Battery Health Manager" 항목을 켜면 80% 까지만, 끄면 100% 까지 충전한다.
//   - 고를 수 있는 값은 80 · 100 두 가지뿐이다 (BIOS 에 켜기 · 끄기만 있음).
//   - 설정은 BIOS 에 남는다 → 깜빡이를 끄거나 PC 가 잠들어도 그대로 지켜진다.
//   - 읽고 쓰는 데 관리자 권한이 필요하다. 깜빡이는 보통 권한으로 두고, 바꾸는 순간에만 자기 자신을 관리자로 잠깐 실행한다
//     (깜빡이.exe battery-apply 80|100). 결과는 종료 코드로만 돌려받는다.
//   - 읽기에도 승인이 필요해서 화면에는 깜빡이가 마지막으로 바꾼 값을 보여 준다. BIOS 화면에서 직접 바꾸면 화면 표시와 다를 수 있다.
//   - HP 가 공개한 설정 통로(root\HP\InstrumentedBIOS)만 쓴다. 공개되지 않은 BIOS 명령은 보내지 않는다.
//   설정: HKCU\Software\Kkambbagi  ChargeLimit (80 · 100, 없으면 아직 고르지 않음)

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Management;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

namespace SideMonitorSwitch
{
    // 값은 관리자로 실행한 깜빡이의 종료 코드로도 쓴다 (1~5 는 명령줄의 다른 명령이 이미 씀)
    enum ChargeResult { Ok = 0, Failed = 10, NotSupported = 11, NeedAdmin = 12, Password = 13, Cancelled = 14, NoAnswer = 15, Busy = 16 }

    // BIOS 설정 한 항목. 시험 프로그램은 가짜를 넣는다.
    interface IChargeSetting
    {
        bool Read(out string current, out string[] options, out bool readOnly);   // false = 이 PC 에 항목이 없음
        bool PasswordSet();          // BIOS 설정 암호가 걸려 있는지
        bool Write(string value);    // BIOS 가 받아들였는지
        void Pause(int ms);
    }

    static class ChargeLimit
    {
        public const int Care = 80, Full = 100;
        public const string ItemName = "Battery Health Manager";
        public const string CareValue = "Maximize my battery health On", FullValue = "Maximize my battery health Off";

        // 마지막으로 바꾼 값 (0 = 아직 고르지 않음)
        public static int Remembered
        {
            get { int v = MiniSettings.Get("ChargeLimit", 0); return IsLimit(v) ? v : 0; }
            private set { MiniSettings.Set("ChargeLimit", value); }
        }

        public static bool IsLimit(int v) { return v == Care || v == Full; }

        public static string Name(int limit) { return limit == Care ? "80%까지 (배터리 보호)" : limit == Full ? "100%까지" : "아직 고르지 않음"; }

        public static string Explain(ChargeResult r)
        {
            switch (r)
            {
                case ChargeResult.Ok: return "바꿨어요";
                case ChargeResult.NotSupported: return "이 PC 의 BIOS 에는 충전 한도 설정이 없어요";
                case ChargeResult.NeedAdmin: return "관리자 권한을 얻지 못했어요";
                case ChargeResult.Password: return "BIOS 암호가 걸려 있어 바꾸지 않았어요";
                case ChargeResult.Cancelled: return "승인하지 않아 바꾸지 않았어요";
                case ChargeResult.NoAnswer: return "BIOS 의 답을 확인하지 못했어요. 잠시 뒤 다시 골라 주세요";
                case ChargeResult.Busy: return "앞서 바꾸던 것이 아직 끝나지 않았어요. 잠시 뒤 다시 골라 주세요";
                default: return "BIOS 가 바꾸지 못했어요";
            }
        }

        // 읽기 → 확인 → 쓰기 → 다시 읽어 확인. 이미 원하는 값이면 쓰지 않는다. (관리자 권한으로 불러야 함)
        public static ChargeResult Apply(IChargeSetting s, int limit)
        {
            if (!IsLimit(limit)) return ChargeResult.Failed;
            string want = limit == Care ? CareValue : FullValue;
            string current; string[] options; bool readOnly;
            if (!s.Read(out current, out options, out readOnly)) return ChargeResult.NotSupported;
            if (current == want) return ChargeResult.Ok;
            if (options == null || Array.IndexOf(options, want) < 0) return ChargeResult.NotSupported;   // 다른 기종의 다른 선택지는 추측하지 않는다
            if (readOnly) return ChargeResult.Failed;
            if (s.PasswordSet()) return ChargeResult.Password;
            if (!s.Write(want)) return ChargeResult.Failed;
            for (int i = 0; i < 10; i++)   // 새 값이 읽힐 때까지 잠깐 걸릴 수 있다
            {
                if (s.Read(out current, out options, out readOnly) && current == want) return ChargeResult.Ok;
                s.Pause(500);
            }
            return ChargeResult.NoAnswer;
        }

        const string ApplyMutex = @"Local\Kkambbagi.BatteryApply";

        // 한 번에 하나만: 창 · 명령줄이 함께 바꾸거나, 바꾸는 도중 깜빡이를 껐다 켜도 BIOS 쓰기가 겹치지 않게 (Codex #27)
        // 기다리지 않고 거절한다 → 나중에 고른 값 위에 앞선 값이 뒤늦게 써지는 일이 없다.
        public static ChargeResult Exclusive(string name, Func<ChargeResult> work)
        {
            using (var m = new Mutex(false, name))
            {
                bool mine;
                try { mine = m.WaitOne(0); }
                catch (AbandonedMutexException) { mine = true; }   // 앞의 것이 도중에 꺼짐 → 이제 내 차례
                if (!mine) return ChargeResult.Busy;
                try { return work(); }
                finally { m.ReleaseMutex(); }
            }
        }

        // 관리자로 실행된 쪽: BIOS 를 직접 바꾼다. 예외는 모두 결과로 바꾼다.
        // 바뀐 것이 확인되면 여기서도 기억한다 → 그 사이 깜빡이가 꺼져 결과를 받지 못해도 다음에 켤 때 맞는 값이 보인다.
        public static ChargeResult ApplyHere(int limit)
        {
            try
            {
                return Exclusive(ApplyMutex, delegate
                {
                    ChargeResult r = Apply(new HpChargeSetting(), limit);
                    if (r == ChargeResult.Ok) Remembered = limit;
                    return r;
                });
            }
            catch (UnauthorizedAccessException) { return ChargeResult.NeedAdmin; }
            catch (ManagementException e)
            {
                switch (e.ErrorCode)
                {
                    case ManagementStatus.AccessDenied: return ChargeResult.NeedAdmin;
                    case ManagementStatus.InvalidNamespace:
                    case ManagementStatus.InvalidClass:
                    case ManagementStatus.NotFound: return ChargeResult.NotSupported;
                    default: return ChargeResult.Failed;
                }
            }
            catch (Exception) { return ChargeResult.Failed; }
        }

        // 보통 권한 쪽: 승인 창을 띄워 바꾸고, 바뀐 것이 확인됐을 때만 기억한다.
        // 승인 창이 떠 있는 동안 돌아오지 않으므로 화면 스레드 · 장치 서비스의 작업 스레드에서 부르지 않는다.
        // slow = 승인한 뒤 1분이 지나도 끝나지 않았을 때 한 번 부른다 (그 뒤로도 끝날 때까지 기다린다).
        public static ChargeResult Change(int limit, IntPtr owner, Action slow)
        {
            if (!IsLimit(limit)) return ChargeResult.Failed;
            ChargeResult r = IsAdmin ? ApplyHere(limit) : ApplyElevated(limit, owner, slow);
            if (r == ChargeResult.Ok) Remembered = limit;   // 승인 창에 다른 관리자 계정을 넣었으면 그쪽은 다른 사용자의 설정에 기억하므로 여기서도
            return r;
        }

        static bool IsAdmin
        {
            get
            {
                using (var id = WindowsIdentity.GetCurrent())
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
        }

        // 관리자 프로세스가 끝날 때까지 지켜본다. 오래 걸려도 끝난 것으로 치지 않는다: 보통 권한으로는 그것을 멈출 수 없어
        // 뒤늦게 BIOS 에 쓸 수 있고, 그 사이 다른 값을 고르면 화면과 실제가 달라진다 (Codex #27)
        public static ChargeResult WaitForResult(Func<int, bool> wait, Func<int> exitCode, Action slow)
        {
            if (!wait(60000))
            {
                if (slow != null) slow();
                wait(Timeout.Infinite);
            }
            int code = exitCode();
            return Enum.IsDefined(typeof(ChargeResult), code) ? (ChargeResult)code : ChargeResult.Failed;
        }

        static ChargeResult ApplyElevated(int limit, IntPtr owner, Action slow)
        {
            const int ErrorCancelled = 1223;   // 승인 창에서 "아니요"
            try
            {
                var psi = new ProcessStartInfo(Application.ExecutablePath, "battery-apply " + limit)
                {
                    UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden, ErrorDialog = false, ErrorDialogParentHandle = owner
                };
                using (var p = Process.Start(psi))
                {
                    if (p == null) return ChargeResult.Failed;
                    return WaitForResult(p.WaitForExit, delegate { return p.ExitCode; }, slow);
                }
            }
            catch (Win32Exception e) { return e.NativeErrorCode == ErrorCancelled ? ChargeResult.Cancelled : ChargeResult.NeedAdmin; }
            catch (Exception) { return ChargeResult.Failed; }
        }
    }

    // 실제 HP BIOS 설정 (WMI)
    sealed class HpChargeSetting : IChargeSetting
    {
        const string Scope = @"root\HP\InstrumentedBIOS";

        static ManagementObjectCollection Query(string wql)
        {
            using (var s = new ManagementObjectSearcher(Scope, wql)) return s.Get();
        }

        public bool Read(out string current, out string[] options, out bool readOnly)
        {
            current = null; options = null; readOnly = true;
            bool found = false;
            using (var list = Query("SELECT * FROM HP_BIOSEnumeration WHERE Name = '" + ChargeLimit.ItemName + "'"))
                foreach (ManagementObject o in list)
                    using (o)
                    {
                        current = o["CurrentValue"] as string;
                        options = o["PossibleValues"] as string[];
                        readOnly = Convert.ToInt32(o["IsReadOnly"]) != 0;
                        found = true;
                    }
            return found;
        }

        public bool PasswordSet()
        {
            using (var list = Query("SELECT * FROM HP_BIOSPassword WHERE Name = 'Setup Password'"))
                foreach (ManagementObject o in list)
                    using (o) if (Convert.ToInt32(o["IsSet"]) != 0) return true;
            return false;
        }

        public bool Write(string value)
        {
            using (var list = Query("SELECT * FROM HP_BIOSSettingInterface"))
                foreach (ManagementObject o in list)
                    using (o)
                    using (var p = o.GetMethodParameters("SetBIOSSetting"))
                    {
                        p["Name"] = ChargeLimit.ItemName;
                        p["Value"] = value;
                        p["Password"] = "";
                        using (var r = o.InvokeMethod("SetBIOSSetting", p, null)) return r != null && Convert.ToInt32(r["Return"]) == 0;
                    }
            return false;
        }

        public void Pause(int ms) { Thread.Sleep(ms); }
    }

    // ---------------- 화면: 트레이 메뉴 "배터리 충전" · 큰 창 아래 줄 단추 ----------------
    partial class MainForm
    {
        readonly ContextMenuStrip chargeMenu = new ContextMenuStrip();
        readonly List<ToolStripMenuItem> chargeItems = new List<ToolStripMenuItem>();   // 트레이 · 큰 창 메뉴의 항목 모두 (Tag = 80 · 100)
        PillButton btnCharge;
        bool chargeBusy;   // 승인 창이 뜬 때부터 관리자 쪽이 끝날 때까지 (화면 스레드에서만)

        void AddChargeItems(ToolStripItemCollection to)
        {
            foreach (int v in new[] { ChargeLimit.Care, ChargeLimit.Full })
            {
                int limit = v;
                var mi = new ToolStripMenuItem(ChargeLimit.Name(limit)) { Tag = limit };
                mi.Click += delegate { SetChargeLimit(limit); };
                chargeItems.Add(mi);
                to.Add(mi);
            }
        }

        void SetupChargeButton()
        {
            chargeMenu.Renderer = new DarkMenuRenderer();
            chargeMenu.Font = new Font(Theme.UiFont, 10f);
            AddChargeItems(chargeMenu.Items);
            chargeMenu.Opening += delegate { UpdateCharge(); };
            btnCharge = AddPill(Glyph.BatteryFull, "", Theme.On, 620 - 22 - 36 - 6 - 70, 421, 70, 34, delegate
            {
                chargeMenu.Show(btnCharge, new Point(btnCharge.Width, 0), ToolStripDropDownDirection.AboveLeft);
            });
            btnCharge.Kind = ButtonKind.Quiet;
            UpdateCharge();
            Activated += delegate { UpdateCharge(); };   // 명령줄 battery 로 바꾼 값도 창을 열면 보이게
        }

        // 체크 표시 · 단추 그림과 숫자 · 말풍선을 기억한 값에 맞춘다
        void UpdateCharge()
        {
            int now = ChargeLimit.Remembered;
            foreach (var mi in chargeItems) { mi.Checked = (int)mi.Tag == now; mi.Enabled = !chargeBusy; }
            btnCharge.GlyphText = now == ChargeLimit.Care ? Glyph.BatteryCare : Glyph.BatteryFull;
            btnCharge.Text = now == 0 ? "충전" : now + "%";   // 그림만으로는 80 · 100 이 비슷해 보인다
            tips.SetToolTip(btnCharge, "배터리 충전: " + (chargeBusy ? "바꾸는 중…" : ChargeLimit.Name(now)));
        }

        void SetChargeLimit(int limit)
        {
            if (chargeBusy) return;
            chargeBusy = true;
            UpdateCharge();
            if (Visible) ShowMessage("관리자 승인 창에서 \"예\" 를 눌러 주세요…", Theme.TextDim, false);
            IntPtr owner = Handle;
            // 승인 창은 몇 분이고 떠 있을 수 있다 → 장치 서비스의 대기열을 막지 않게 따로 도는 스레드에서 기다린다
            var t = new Thread(delegate ()
            {
                ChargeResult r = ChargeLimit.Change(limit, owner, delegate { OnUi(ChargeSlow); });
                OnUi(delegate { ChargeDone(limit, r); });
            }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA);   // 승인 창은 셸(ShellExecuteEx)이 띄운다
            t.Start();
        }

        void ChargeSlow()
        {
            const string text = "BIOS 가 아직 답하지 않아 기다리는 중이에요. 끝나면 알려 드릴게요";
            if (Visible) ShowMessage(text, Theme.Warn, false);
            else Balloon(text, ToolTipIcon.Info);
        }

        void ChargeDone(int limit, ChargeResult r)
        {
            chargeBusy = false;
            UpdateCharge();
            bool ok = r == ChargeResult.Ok;
            string text = !ok ? "배터리 충전: " + ChargeLimit.Explain(r)
                        : limit == ChargeLimit.Care ? "✓ 80%까지만 충전해요 (지금 더 차 있으면 쓴 만큼만 줄어요)"
                        : "✓ 100%까지 충전해요";
            if (Visible) ShowMessage(text, ok ? Theme.On : r == ChargeResult.Cancelled ? Theme.TextDim : Theme.Warn, true);
            else Balloon(text, ok ? ToolTipIcon.Info : ToolTipIcon.Warning);
        }
    }
}
