// 깜빡이 시간대 자동 밝기 (V_2.11)
//   하루를 세 시간대(기본: 낮 07:00 70 · 저녁 18:00 50 · 밤 22:00 30)로 나눠 노트북(+ 켜진 모니터) 밝기를 맞춘다.
//   - 시간대가 바뀌면 앞 시간대 값에서 30분에 걸쳐 5 단위로 천천히 옮겨 간다 (한 번에 확 바뀌지 않게).
//   - 장치에는 목표 값이 바뀔 때만 쓴다: 한 시간대에 장치마다 몇 번뿐 (모니터 설정 저장소를 아끼고 DDC 명령을 줄이려고).
//   - 깜빡이에서 밝기를 직접 바꾸면(막대 · 휠 · 숫자 · 밝기 통일) 그 장치는 다음 시간대까지 자동 조절을 멈춘다.
//   - 꺼진 모니터는 건너뛰고, 켜지면 그때 지금 시간대 값을 쓴다.
//   설정: HKCU\Software\Kkambbagi  AutoBright(켜짐) · AutoBrightMon(모니터도) · AutoBrightSlots("낮=420:70;저녁=1080:50;밤=1320:30") · AutoHeld(직접 바꾼 대상, V_3.4)

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Microsoft.Win32;
using Timer = System.Windows.Forms.Timer;

namespace SideMonitorSwitch
{
    class BrightSlot
    {
        public string Name;   // 낮 · 저녁 · 밤
        public int Minute;    // 시작 시각 (자정부터 분)
        public int Level;     // 밝기 0~100
    }

    static class BrightSchedule
    {
        public const int RampMinutes = 30;
        const string KeyPath = @"Software\Kkambbagi";

        public static bool Enabled
        {
            get { return MiniSettings.Get("AutoBright", 0) == 1; }
            set { MiniSettings.Set("AutoBright", value ? 1 : 0); }
        }

        // 모니터도 노트북과 같은 밝기로
        public static bool Monitors
        {
            get { return MiniSettings.Get("AutoBrightMon", 1) == 1; }
            set { MiniSettings.Set("AutoBrightMon", value ? 1 : 0); }
        }

        // 직접 바꿔서 자동을 멈춘 대상 (HeldLevels 가 읽고 쓴다)
        public static string HeldText
        {
            get { try { using (var k = Registry.CurrentUser.OpenSubKey(KeyPath)) return k == null ? "" : k.GetValue("AutoHeld") as string; } catch { return ""; } }
            set { try { using (var k = Registry.CurrentUser.CreateSubKey(KeyPath)) k.SetValue("AutoHeld", value ?? "", RegistryValueKind.String); } catch { } }
        }

        // 지금 시간대가 시작한 때
        public static DateTime SlotStart()
        {
            BrightSlot slot; DateTime start;
            Target(Load(), DateTime.Now, out slot, out start);
            return start;
        }

        public static BrightSlot[] Defaults()
        {
            return new[]
            {
                new BrightSlot { Name = "낮", Minute = 7 * 60, Level = 70 },
                new BrightSlot { Name = "저녁", Minute = 18 * 60, Level = 50 },
                new BrightSlot { Name = "밤", Minute = 22 * 60, Level = 30 },
            };
        }

        public static BrightSlot[] Load()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(KeyPath))
                {
                    string s = k == null ? null : k.GetValue("AutoBrightSlots") as string;
                    if (string.IsNullOrEmpty(s)) return Defaults();
                    var list = new List<BrightSlot>();
                    foreach (var part in s.Split(';'))
                    {
                        int eq = part.IndexOf('='), colon = part.LastIndexOf(':');
                        if (eq <= 0 || colon < eq) continue;
                        int min, lv;
                        if (!int.TryParse(part.Substring(eq + 1, colon - eq - 1), out min)) continue;
                        if (!int.TryParse(part.Substring(colon + 1), out lv)) continue;
                        list.Add(new BrightSlot { Name = part.Substring(0, eq), Minute = Clamp(min, 0, 1439), Level = Clamp(lv, 0, 100) });
                    }
                    return list.Count == 3 ? list.ToArray() : Defaults();
                }
            }
            catch { return Defaults(); }
        }

        public static void Save(BrightSlot[] slots)
        {
            var parts = new List<string>();
            foreach (var x in slots) parts.Add(x.Name + "=" + x.Minute + ":" + x.Level);
            try { using (var k = Registry.CurrentUser.CreateSubKey(KeyPath)) k.SetValue("AutoBrightSlots", string.Join(";", parts.ToArray()), RegistryValueKind.String); }
            catch { }
        }

        static int Clamp(int v, int lo, int hi) { return Math.Max(lo, Math.Min(hi, v)); }

        public static string TimeText(int minute) { return (minute / 60).ToString("00") + ":" + (minute % 60).ToString("00"); }

        // 지금 목표 밝기. current = 지금 시간대, start = 그 시간대가 시작한 때 (오늘 또는 어제).
        // 시작하고 RampMinutes 동안은 앞 시간대 값에서 5 단위로 옮겨 가는 중간 값.
        public static int Target(BrightSlot[] slots, DateTime now, out BrightSlot current, out DateTime start)
        {
            var s = new List<BrightSlot>(slots);
            s.Sort((a, b) => a.Minute.CompareTo(b.Minute));
            int nowMin = now.Hour * 60 + now.Minute;
            int i = s.Count - 1;                       // 첫 시간대보다 이르면 = 어제 마지막 시간대
            for (int k = 0; k < s.Count; k++) if (s[k].Minute <= nowMin) i = k;
            current = s[i];
            var prev = s[(i - 1 + s.Count) % s.Count];
            start = now.Date.AddMinutes(current.Minute);
            if (current.Minute > nowMin) start = start.AddDays(-1);

            double t = Math.Min(1.0, (now - start).TotalMinutes / RampMinutes);
            if (t >= 1 || prev.Level == current.Level) return current.Level;
            int v = (int)Math.Round((prev.Level + (current.Level - prev.Level) * t) / 5.0) * 5;
            // 5 단위로 반올림해도 목표를 지나치지 않게
            return current.Level >= prev.Level ? Math.Min(v, current.Level) : Math.Max(v, current.Level);
        }
    }

    // 직접 바꿔서 자동 조절을 멈춘 대상(1 왼 · 2 오른 · 3 노트북). 그 시간대가 끝날 때까지만이며, 깜빡이를 다시 켜도 이어진다 (V_3.4).
    //   저장: AutoHeld = "시간대 시작 시각=대상,대상"  예) 202701011400=1,3  → 시작 시각이 지금 시간대와 다르면 지난 것이라 버린다
    class HeldLevels
    {
        const string SlotFormat = "yyyyMMddHHmm";
        readonly Func<string> load;
        readonly Action<string> save;
        readonly HashSet<int> keys = new HashSet<int>();
        DateTime slot = DateTime.MinValue;   // MinValue = 아직 저장값을 읽지 않음

        public HeldLevels(Func<string> load, Action<string> save) { this.load = load; this.save = save; }

        public bool Contains(int key) { return keys.Contains(key); }

        // 지금 시간대를 알려 준다. 처음이면 저장값을 잇고, 시간대가 바뀌었으면 모두 다시 자동으로.
        public void Enter(DateTime start)
        {
            if (start == slot) return;
            bool first = slot == DateTime.MinValue;
            slot = start;
            keys.Clear();
            if (first) Restore(load() ?? "");
            else save("");
        }

        void Restore(string text)
        {
            int eq = text.IndexOf('=');
            if (eq < 0 || text.Substring(0, eq) != slot.ToString(SlotFormat, CultureInfo.InvariantCulture)) return;
            foreach (string part in text.Substring(eq + 1).Split(','))
            {
                int key;
                if (int.TryParse(part, out key) && key >= 1 && key <= 3) keys.Add(key);
            }
        }

        public void Add(int key, DateTime start)
        {
            Enter(start);   // 켠 직후 첫 주기(30초) 전에 바꿔도 그 주기가 지우지 않게 (교차검증 6번)
            if (!keys.Add(key)) return;
            var parts = new List<string>();
            foreach (int k in keys) parts.Add(k.ToString(CultureInfo.InvariantCulture));
            save(slot.ToString(SlotFormat, CultureInfo.InvariantCulture) + "=" + string.Join(",", parts.ToArray()));
        }

        // 일정을 바꿈 → 처음부터 다시 자동으로
        public void Clear()
        {
            keys.Clear();
            slot = DateTime.MinValue;
            save("");
        }
    }

    // 밝기 일정 창: 켜기 · 세 시간대(시작 시각 · 밝기) · 모니터도 같이
    class BrightScheduleForm : Form
    {
        readonly float scale;
        readonly DarkCheck chkOn, chkMon;
        readonly Stepper[] times = new Stepper[3], levels = new Stepper[3];
        readonly BrightSlot[] slots;

        public BrightScheduleForm(float scale)
        {
            this.scale = scale;
            slots = BrightSchedule.Load();

            Text = "시간대 자동 밝기";
            Icon = Theme.LoadAppIcon();
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = new Font(Theme.UiFont, 10f);
            ClientSize = new Size(S(420), S(392));
            KeyPreview = true;

            AddLabel("시간대에 따라 밝기 자동 조절", 13f, FontStyle.Bold, Theme.Text, 22, 16, 376, 30);
            chkOn = AddCheck("켜기", BrightSchedule.Enabled, 22, 54, 376);

            // V_2.13: 시 · 분 숫자 상자 두 개 대신 시각 조절기 하나(10분 단위, 23:50 다음은 00:00), 밝기도 − 값 + 조절기
            AddLabel("시작 시각", 9f, FontStyle.Regular, Theme.TextDim, 92, 92, 140, 18);
            AddLabel("밝기", 9f, FontStyle.Regular, Theme.TextDim, 284, 92, 114, 18);
            for (int i = 0; i < 3; i++)
            {
                int y = 114 + i * 44;
                AddLabel(slots[i].Name, 11f, FontStyle.Bold, Theme.Light, 22, y, 64, 34);
                times[i] = new Stepper(slots[i].Minute, 0, 23 * 60 + 50, 10, true, BrightSchedule.TimeText, Theme.Light) { Bounds = R(92, y, 144, 34) };
                Controls.Add(times[i]);
                AddLabel("부터", 10f, FontStyle.Regular, Theme.TextDim, 242, y, 36, 34);
                levels[i] = new Stepper(slots[i].Level, 0, 100, 5, false, v => v + "%", Theme.Light) { Bounds = R(284, y, 114, 34) };
                Controls.Add(levels[i]);
            }

            chkMon = AddCheck("모니터도 같은 밝기로 (켜져 있을 때)", BrightSchedule.Monitors, 22, 252, 376);
            AddLabel("시간대가 바뀌면 30분에 걸쳐 천천히 바뀌어요.\n깜빡이에서 밝기를 직접 바꾸면 다음 시간대까지 그대로 둬요.",
                     9f, FontStyle.Regular, Theme.TextDim, 22, 284, 376, 40);

            var cancel = new PillButton("", "취소", Theme.TextDim) { Bounds = R(218, 338, 86, 38) };
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            var save = new PillButton(Glyph.Clock, "저장", Theme.On, ButtonKind.Primary) { Bounds = R(312, 338, 86, 38) };
            save.Click += delegate { SaveAndClose(); };
            Controls.Add(cancel);
            Controls.Add(save);
        }

        int S(float v) { return (int)Math.Round(v * scale); }
        Rectangle R(int x, int y, int w, int h) { return new Rectangle(S(x), S(y), S(w), S(h)); }

        Label AddLabel(string text, float size, FontStyle style, Color color, int x, int y, int w, int h)
        {
            var l = new Label
            {
                Text = text, Font = new Font(Theme.UiFont, size, style), ForeColor = color, BackColor = Color.Transparent,
                AutoSize = false, Bounds = R(x, y, w, h), TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false
            };
            Controls.Add(l);
            return l;
        }

        DarkCheck AddCheck(string text, bool on, int x, int y, int w)
        {
            var c = new DarkCheck(text, on, Theme.On) { Bounds = R(x, y, w, 30), Font = new Font(Theme.UiFont, 10.5f) };
            Controls.Add(c);
            return c;
        }

        void SaveAndClose()
        {
            for (int i = 0; i < 3; i++)
            {
                slots[i].Minute = times[i].Value;
                slots[i].Level = levels[i].Value;
            }
            BrightSchedule.Save(slots);
            BrightSchedule.Enabled = chkOn.Checked;
            BrightSchedule.Monitors = chkMon.Checked;
            DialogResult = DialogResult.OK;
            Close();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); return true; }
            if (keyData == Keys.Enter) { SaveAndClose(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.TitleBar(Handle);   // 밝게 · 어둡게 (V_2.16)
        }
    }

    // ---------------- 메인 창 쪽: 자동 밝기 엔진 ----------------
    partial class MainForm
    {
        readonly Timer autoTimer = new Timer { Interval = 30000 };   // 30초마다 목표를 다시 계산 (장치에는 바뀔 때만 씀)
        readonly Dictionary<int, int> autoLast = new Dictionary<int, int>();   // 대상(1 왼 · 2 오른 · 3 노트북) → 마지막으로 자동으로 쓴 값
        readonly HeldLevels autoHeld = new HeldLevels(delegate { return BrightSchedule.HeldText; }, delegate (string t) { BrightSchedule.HeldText = t; });
        bool autoWriting;

        void SetupAutoBright()
        {
            if (BrightSchedule.Enabled) autoHeld.Enter(BrightSchedule.SlotStart());   // 다시 켜기 전에 직접 바꾼 것을 잇는다 (V_3.4)
            autoTimer.Tick += delegate { AutoBrightTick(); };
            autoTimer.Start();
            FormClosed += delegate { autoTimer.Dispose(); };
        }

        // 깜빡이에서 밝기를 직접 바꿨다 (SetLevel 에서 부름): 그 대상은 다음 시간대까지 자동 조절을 멈춘다
        void NoteManualLevel(int key)
        {
            if (autoWriting || key == 4 || !BrightSchedule.Enabled) return;
            autoHeld.Add(key, BrightSchedule.SlotStart());
        }

        void AutoBrightTick()
        {
            if (!BrightSchedule.Enabled || !snap.Loaded || snap.Busy || snap.Scene) return;
            BrightSlot slot; DateTime start;
            int target = BrightSchedule.Target(BrightSchedule.Load(), DateTime.Now, out slot, out start);
            autoHeld.Enter(start);   // 새 시간대: 직접 바꾼 것도 다시 자동으로

            bool changed = ApplyAuto(3, target);
            for (int side = 1; side <= 2; side++)
            {
                int p, b;
                bool on = BrightSchedule.Monitors && snap.Sides.ContainsKey(side) && snap.Powers.TryGetValue(side, out p) && p == 1
                          && snap.Brights.TryGetValue(side, out b) && b >= 0;
                if (on) changed |= ApplyAuto(side, target);
                else autoLast.Remove(side);   // 꺼져 있으면 잊는다 → 켜지면 다시 쓴다
            }
            if (!changed) Render();   // 일정 글자(노트북 타일)만 새로
        }

        // 목표가 마지막으로 쓴 값과 다를 때만 쓴다
        bool ApplyAuto(int key, int target)
        {
            if (autoHeld.Contains(key)) return false;
            int last, cur;
            if (autoLast.TryGetValue(key, out last) && last == target) return false;
            if (!snap.Brights.TryGetValue(key, out cur) || cur < 0) return false;
            autoLast[key] = target;
            if (cur == target) return false;
            autoWriting = true;
            try { SetLevel(key, target); }
            finally { autoWriting = false; }
            return true;
        }

        // 노트북 타일 아랫줄 글자
        string AutoBrightText(out Color color)
        {
            if (!BrightSchedule.Enabled) { color = Theme.TextDim; return "자동 밝기 꺼짐"; }
            color = Theme.Light;
            BrightSlot slot; DateTime start;
            int target = BrightSchedule.Target(BrightSchedule.Load(), DateTime.Now, out slot, out start);
            if (autoHeld.Contains(3)) return "자동 밝기 · 직접 조절 중";
            return "자동 · " + slot.Name + " " + target;
        }

        // 밝기 일정 창 열기 (노트북 타일 아랫줄 · 트레이 메뉴)
        void OpenSchedule()
        {
            CommitEdit();
            using (var f = new BrightScheduleForm(scale))
            {
                bool owned = Visible;
                f.StartPosition = owned ? FormStartPosition.CenterParent : FormStartPosition.CenterScreen;
                if (!owned) f.TopMost = true;
                if ((owned ? f.ShowDialog(this) : f.ShowDialog()) != DialogResult.OK) return;
            }
            // 설정이 바뀌었으니 처음부터 다시: 직접 조절 표시도 풀고 지금 시간대 값을 바로 쓴다
            autoLast.Clear();
            autoHeld.Clear();
            if (BrightSchedule.Enabled) ShowMessage("시간대 자동 밝기를 켰어요", Theme.Light, true);
            else ShowMessage("시간대 자동 밝기를 껐어요", Theme.TextDim, true);
            AutoBrightTick();
            Render();
        }
    }
}
