// 깜빡이 macOS 판 화면: Windows 판 V_1.3 과 같은 흐름·배치·규칙
//   1단계: 1 전원 / 2 밝기 / 3 소리  (+ 오른쪽 아래 잠자기 버튼)
//   전원: 켜기·끄기 → 왼쪽·오른쪽 모니터 (이미 그 상태면 거부)
//   밝기: 왼쪽 모니터 · 노트북 · 오른쪽 모니터 → 낮게·보통·밝게 (0 = 고급)
//   소리: 음량 (작게·보통·크게, 0 = 고급, M = 음소거) / 출력 장치
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Kkambbagi.Core;

namespace Kkambbagi.Ui;

sealed class LevelTarget
{
    public string Title = "", Kind = "";
    public Color Accent;
    public int[] Presets;
    public string[] PresetNames;
    public Func<int> Read;
    public Func<int, bool> Write;
    public Func<int> Current;
    public Action<int> Store;
    // 이 대상에 쓸 값 / 이미 쓴 값 (MainWindow.levelLock 으로 보호). 대상마다 따로 둔다 (Mac V_0.2:
    // 예전에는 모든 대상이 함께 써서, 쓰는 중에 대상을 바꾸면 새 값이 이전 모니터에 들어갔다 — Codex 검토 1번)
    public int Pending, Written;
}

enum Screen { Mode, PowerAction, PowerSide, BrightTarget, BrightLevel, SoundKind, VolumeLevel, Output, Advanced }

public sealed class MainWindow : Window
{
    static readonly int[] BrightPresets = { 20, 50, 80 };
    static readonly string[] BrightNames = { "낮게", "보통", "밝게" };
    static readonly int[] VolumePresets = { 10, 30, 60 };
    static readonly string[] VolumeNames = { "작게", "보통", "크게" };
    static readonly int[] BrightOrder = { 1, 3, 2 };   // 카드 순서: 왼쪽 · 노트북 · 오른쪽

    readonly IDeviceBackend dev;
    Screen screen = Screen.Mode, advancedFrom = Screen.BrightLevel;
    bool turnOn, busy, refreshing, loaded;

    Dictionary<int, SideMonitor> sides = new();
    Dictionary<int, int> powers = new();
    Dictionary<int, int> brights = new();   // 1 왼쪽, 2 오른쪽, 3 노트북
    int volume = -1;
    bool muted;
    List<OutputDevice> outputs = new();

    LevelTarget level;
    int shownLevel, stepSize = 10;
    bool writing, updatingSlider;
    readonly object levelLock = new();

    readonly Canvas root = new();
    readonly TextBlock lblStep, lblQuestion, lblMessage, lblBack, lblAdvanced, lblMute;
    readonly Rectangle[] bars = new Rectangle[3];
    readonly Card[] cards = new Card[3];
    readonly Chip chipLeft = new(false), chipRight = new(true);
    readonly Button btnSleep;
    readonly DispatcherTimer messageTimer = new() { Interval = TimeSpan.FromSeconds(5) };

    readonly Slider slider;
    readonly TextBlock sliderTitle, sliderValue;
    readonly TextBox txtValue, txtStep;
    readonly List<Control> advancedControls = new();

    public MainWindow(IDeviceBackend backend)
    {
        dev = backend;
        var v = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 1);
        Title = $"깜빡이 Mac V_{v.Major}{(v.Minor > 0 ? "." + v.Minor : "")} · {dev.PlatformLabel}";
        Width = 470; Height = 376;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Palette.B(Palette.Bg);
        FontFamily = Palette.Font;
        Foreground = Palette.B(Palette.Text);
        try
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico");
            if (s != null) Icon = new WindowIcon(s);
        }
        catch { }
        Content = root;

        // 위쪽 줄: 왼쪽 = 뒤로, 오른쪽 = 단계 글자 + 진행 막대
        lblBack = AddLink("←  뒤로", 14, 13, 90, 28, GoBack, HorizontalAlignment.Left);
        lblStep = AddText("", 13.3, FontWeight.Normal, Palette.TextDim, 130, 15, 232, 24, HorizontalAlignment.Right);
        for (int i = 0; i < 3; i++)
        {
            bars[i] = new Rectangle { Width = 22, Height = 4, RadiusX = 2, RadiusY = 2 };
            Place(bars[i], 372 + i * 28, 25);
        }
        lblQuestion = AddText("", 22.6, FontWeight.Bold, Palette.Text, 17, 42, 436, 44, HorizontalAlignment.Left);

        for (int i = 0; i < 3; i++)
        {
            int n = i + 1;
            cards[i] = new Card();
            cards[i].Clicked += () => Choose(n, false);
            Place(cards[i], 20, 100);
        }

        lblMessage = AddText("", 13.3, FontWeight.Normal, Palette.TextDim, 20, 286, 430, 28, HorizontalAlignment.Center);
        lblMute = AddLink("음소거", 186, 286, 144, 28, ToggleMute, HorizontalAlignment.Right);
        lblAdvanced = AddLink("고급 설정  ›", 340, 286, 110, 28, () => { if (screen == Screen.Output) NextOutputPage(); else OpenAdvanced(); }, HorizontalAlignment.Right);
        btnSleep = new Button
        {
            Content = dev.SleepLabel, Width = 134, Height = 32, FontSize = 13.3, FontWeight = FontWeight.Bold,
            Foreground = Palette.B(Palette.Power), Background = Palette.B(Palette.Surface), BorderBrush = Palette.B(Palette.Border),
            BorderThickness = new Thickness(1), HorizontalContentAlignment = HorizontalAlignment.Center, Cursor = new Cursor(StandardCursorType.Hand)
        };
        btnSleep.Click += (_, _) => DoSleep();
        Place(btnSleep, 316, 284);

        var divider = new Rectangle { Width = 430, Height = 1, Fill = Palette.B(Palette.Divider) };
        Place(divider, 20, 322);
        Place(new Border { Width = 210, Height = 32, Child = chipLeft }, 20, 332);
        Place(new Border { Width = 210, Height = 32, Child = chipRight }, 240, 332);
        chipLeft.Set(Names.Monitor(1), "확인 중…", Palette.TextFaint);
        chipRight.Set(Names.Monitor(2), "확인 중…", Palette.TextFaint);

        // ---- 고급 설정: 드래그 막대 / 숫자 입력 / − + 단위 버튼 ----
        sliderTitle = new TextBlock { FontSize = 15, FontWeight = FontWeight.Bold, Foreground = Palette.B(Palette.TextDim) };
        sliderValue = new TextBlock { FontSize = 30, FontFamily = Palette.NumberFont, Foreground = Palette.B(Palette.Text), HorizontalAlignment = HorizontalAlignment.Right };
        slider = new Slider { Minimum = 0, Maximum = 100, TickFrequency = 1, IsSnapToTickEnabled = true, Margin = new Thickness(0, 4, 0, 0) };
        slider.ValueChanged += (_, e) => { if (!updatingSlider) SetLevel((int)Math.Round(e.NewValue)); };
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        top.Children.Add(sliderTitle);
        Grid.SetColumn(sliderValue, 1); top.Children.Add(sliderValue);
        var sliderPanel = new Border
        {
            Width = 430, Height = 98, CornerRadius = new CornerRadius(12), Background = Palette.B(Palette.Surface),
            BorderBrush = Palette.B(Palette.Border), BorderThickness = new Thickness(1), Padding = new Thickness(18, 8, 18, 6),
            Child = new StackPanel { Children = { top, slider } }
        };
        Place(sliderPanel, 20, 100);
        var valueCap = AddText("값", 13.3, FontWeight.Normal, Palette.TextDim, 20, 214, 30, 40, HorizontalAlignment.Left);
        txtValue = AddBox(52, 214, 72);
        txtValue.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; ApplyTypedValue(); } };
        var btnApply = AddButton("적용", 130, 214, 60, 13.3, ApplyTypedValue);
        var btnMinus = AddButton("−", 256, 214, 46, 20, () => Nudge(-1));
        var stepCap = AddText("단위", 13.3, FontWeight.Normal, Palette.TextDim, 306, 214, 40, 40, HorizontalAlignment.Center);
        txtStep = AddBox(348, 214, 50);
        txtStep.Text = stepSize.ToString();
        txtStep.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; ApplyStep(); slider.Focus(); } };
        txtStep.LostFocus += (_, _) => ApplyStep();
        var btnPlus = AddButton("+", 404, 214, 46, 20, () => Nudge(+1));
        advancedControls.AddRange(new Control[] { sliderPanel, (Control)valueCap.Parent, txtValue, btnApply, btnMinus, (Control)stepCap.Parent, txtStep, btnPlus });

        messageTimer.Tick += (_, _) => { messageTimer.Stop(); if (!busy) ShowHint(); };
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Activated += (_, _) => RefreshAll();

        ShowScreen(Screen.Mode);
    }

    // ================= 화면 구성 도우미 =================

    void Place(Control c, double x, double y)
    {
        Canvas.SetLeft(c, x); Canvas.SetTop(c, y);
        root.Children.Add(c);
    }

    // 글자는 고정 크기 상자 안에서 세로 가운데로
    TextBlock AddText(string text, double size, FontWeight weight, Color color, double x, double y, double w, double h, HorizontalAlignment align)
    {
        var t = new TextBlock
        {
            Text = text, FontSize = size, FontWeight = weight, Foreground = Palette.B(color),
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = align,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Place(new Border { Width = w, Height = h, Background = Brushes.Transparent, Child = t }, x, y);
        return t;
    }

    static void Show(TextBlock t, bool visible) => ((Control)t.Parent).IsVisible = visible;

    static void Move(TextBlock t, double x, double w, HorizontalAlignment align)
    {
        var host = (Border)t.Parent;
        Canvas.SetLeft(host, x);
        host.Width = w;
        t.HorizontalAlignment = align;
    }

    TextBlock AddLink(string text, double x, double y, double w, double h, Action click, HorizontalAlignment align)
    {
        var t = AddText(text, 13.3, FontWeight.Normal, Palette.TextDim, x, y, w, h, align);
        var host = (Border)t.Parent;
        host.Cursor = new Cursor(StandardCursorType.Hand);
        host.PointerEntered += (_, _) => t.Foreground = Palette.B(Palette.Text);
        host.PointerExited += (_, _) => t.Foreground = Palette.B(Palette.TextDim);
        host.PointerReleased += (_, _) => click();
        return t;
    }

    TextBox AddBox(double x, double y, double w)
    {
        var t = new TextBox
        {
            Width = w, Height = 36, MaxLength = 3, FontSize = 16, FontFamily = Palette.NumberFont, TextAlignment = TextAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center, Background = Palette.B(Palette.Surface), Foreground = Palette.B(Palette.Text)
        };
        Place(t, x, y + 2);
        return t;
    }

    Button AddButton(string text, double x, double y, double w, double size, Action click)
    {
        var b = new Button
        {
            Content = text, Width = w, Height = 40, FontSize = size, FontWeight = FontWeight.Bold,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Background = Palette.B(Palette.Surface), Foreground = Palette.B(Palette.Text), BorderBrush = Palette.B(Palette.Border),
            BorderThickness = new Thickness(1), Focusable = false, Cursor = new Cursor(StandardCursorType.Hand)
        };
        b.Click += (_, _) => click();
        Place(b, x, y);
        return b;
    }

    bool TypingInBox => FocusManager?.GetFocusedElement() is TextBox;

    // ================= 키보드 =================

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { GoBack(); e.Handled = true; return; }
        if (TypingInBox) return;   // 숫자 입력 중에는 글자로

        if (screen == Screen.Advanced)
        {
            switch (e.Key)
            {
                case Key.D1: case Key.NumPad1: case Key.Left: case Key.Down: Nudge(-1); e.Handled = true; break;
                case Key.D2: case Key.NumPad2: case Key.Right: case Key.Up: Nudge(+1); e.Handled = true; break;
                case Key.Back: GoBack(); e.Handled = true; break;
            }
            return;
        }

        switch (e.Key)
        {
            case Key.D1: case Key.NumPad1: Choose(1, true); e.Handled = true; break;
            case Key.D2: case Key.NumPad2: Choose(2, true); e.Handled = true; break;
            case Key.D3: case Key.NumPad3: Choose(3, true); e.Handled = true; break;
            case Key.D0: case Key.NumPad0: if (IsLevelScreen) OpenAdvanced(); else if (screen == Screen.Output) NextOutputPage(); e.Handled = true; break;
            case Key.M: if (screen == Screen.VolumeLevel) ToggleMute(); e.Handled = true; break;
            case Key.Back: GoBack(); e.Handled = true; break;
        }
    }

    bool IsLevelScreen => screen == Screen.BrightLevel || screen == Screen.VolumeLevel;

    void GoBack()
    {
        if (busy) return;
        switch (screen)
        {
            case Screen.PowerAction: case Screen.BrightTarget: case Screen.SoundKind: ShowScreen(Screen.Mode); break;
            case Screen.PowerSide: ShowScreen(Screen.PowerAction); break;
            case Screen.BrightLevel: ShowScreen(Screen.BrightTarget); break;
            case Screen.VolumeLevel: case Screen.Output: ShowScreen(Screen.SoundKind); break;
            case Screen.Advanced: ShowScreen(advancedFrom); break;
        }
    }

    // ================= 화면 전환 =================

    void ShowScreen(Screen s)
    {
        screen = s;
        if (s != Screen.Advanced) Focus();
        Render();
        ShowHint();
    }

    string Hint => screen switch
    {
        Screen.Mode => "숫자 키 1 · 2 · 3 으로도 고를 수 있어요",
        Screen.PowerAction or Screen.PowerSide or Screen.SoundKind => "숫자 키 1 · 2 로 선택  ·  Esc 로 뒤로",
        Screen.Output when OutputPages > 1 => "1 · 2 · 3 선택  ·  0 다른 장치  ·  Esc 뒤로",
        Screen.BrightTarget or Screen.Output => "숫자 키 1 · 2 · 3 으로 선택  ·  Esc 로 뒤로",
        Screen.BrightLevel => "1 · 2 · 3 단계   ·   0 고급",
        Screen.VolumeLevel => "1 · 2 · 3 단계  ·  0 고급",
        Screen.Advanced => "1 · ← 내리기   2 · → 올리기   ·   막대를 끌어도 돼요   ·   Esc 뒤로",
        _ => ""
    };

    void ShowHint()
    {
        if (!messageTimer.IsEnabled) { lblMessage.Text = Hint; lblMessage.Foreground = Palette.B(Palette.TextDim); }
    }

    void ShowMessage(string text, Color color, bool autoClear)
    {
        lblMessage.Text = text;
        lblMessage.Foreground = Palette.B(color);
        messageTimer.Stop();
        if (autoClear) messageTimer.Start();
    }

    void ArrangeCards(int n)
    {
        double w = n > 0 ? (430 - 12.0 * (n - 1)) / n : 0;
        for (int i = 0; i < 3; i++)
        {
            cards[i].IsVisible = i < n;
            if (i >= n) continue;
            Canvas.SetLeft(cards[i], 20 + i * (w + 12));
            cards[i].Width = w; cards[i].Height = 178;
        }
    }

    int StepIndex => screen switch
    {
        Screen.Mode => 0,
        Screen.PowerAction or Screen.BrightTarget or Screen.SoundKind => 1,
        _ => 2
    };

    Color FlowColor => screen switch
    {
        Screen.Mode => Palette.Text,
        Screen.PowerAction => Palette.Power,
        Screen.PowerSide => turnOn ? Palette.On : Palette.Off,
        Screen.BrightTarget or Screen.BrightLevel => Palette.Light,
        Screen.Advanced => level != null ? level.Accent : Palette.Text,
        _ => Palette.Sound
    };

    void Render()
    {
        bool adv = screen == Screen.Advanced;
        foreach (var c in advancedControls) c.IsVisible = adv;
        Show(lblBack, screen != Screen.Mode && !busy);
        bool morePages = screen == Screen.Output && OutputPages > 1;
        Show(lblAdvanced, IsLevelScreen || morePages);
        lblAdvanced.Text = morePages ? "다른 장치  ›" : "고급 설정  ›";
        Show(lblMute, screen == Screen.VolumeLevel);
        lblMute.Text = muted ? "음소거 끄기 (M)" : "음소거 (M)";
        btnSleep.IsVisible = screen == Screen.Mode;
        btnSleep.IsEnabled = !busy;
        if (screen != Screen.PowerAction && screen != Screen.PowerSide)
            foreach (var c in cards) c.Blocked = false;

        bool links = IsLevelScreen || screen == Screen.Mode || morePages;
        if (!links) Move(lblMessage, 20, 430, HorizontalAlignment.Center);
        else Move(lblMessage, 20, screen == Screen.VolumeLevel ? 166 : screen == Screen.Mode ? 290 : 310, HorizontalAlignment.Left);

        for (int i = 0; i < 3; i++) bars[i].Fill = Palette.B(i <= StepIndex ? FlowColor : Palette.Border);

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
            int on = powers.Values.Count(p => p == 1), off = powers.Values.Count(p => p > 1);
            power = sides.Count == 0 ? "모니터 없음" : $"켜짐 {on} · 꺼짐 {off}";
        }
        string sound = !loaded ? "확인 중…" : volume < 0 ? "응답 없음" : muted ? "음소거" : "음량 " + volume;
        cards[0].Set("1", "전원", "켜기 · 끄기", Palette.TextDim, false, power, Palette.Power, !busy);
        cards[1].Set("2", "밝기", "3단계 · 고급", Palette.TextDim, false, "화면 " + (sides.Count + (brights.ContainsKey(3) ? 1 : 0)) + "개", Palette.Light, !busy);
        cards[2].Set("3", "소리", sound, Palette.TextDim, false, loaded ? "출력: " + DefaultOutputShort() : "", Palette.Sound, !busy);
    }

    void RenderPowerAction()
    {
        lblStep.Text = "2 / 3   전원";
        lblQuestion.Text = "켤까요, 끌까요?";
        ArrangeCards(2);
        cards[0].Set("1", "켜기", PowerSummary(false), Palette.TextDim, false, PowerSummarySides(false), Palette.On, !busy);
        cards[1].Set("2", "끄기", PowerSummary(true), Palette.TextDim, false, PowerSummarySides(true), Palette.Off, !busy);
        cards[0].Blocked = NothingToDo(true);
        cards[1].Blocked = NothingToDo(false);
    }

    void RenderPowerSide()
    {
        lblStep.Text = "3 / 3   모니터";
        lblQuestion.Text = turnOn ? "어느 모니터를 켤까요?" : "어느 모니터를 끌까요?";
        ArrangeCards(2);
        Color accent = turnOn ? Palette.On : Palette.Off;
        for (int side = 1; side <= 2; side++)
        {
            var card = cards[side - 1];
            if (card.Busy) continue;
            if (!sides.TryGetValue(side, out var m))
            {
                card.Set(side.ToString(), Names.Monitor(side), loaded ? "연결 안 됨" : "확인 중…", Palette.TextFaint, false, "", accent, false);
                card.Blocked = false;
                continue;
            }
            if (!powers.TryGetValue(side, out int p))
            {
                card.Set(side.ToString(), Names.Monitor(side), "확인 중…", Palette.TextDim, false, m.Model, accent, !busy);
                card.Blocked = false;
                continue;
            }
            string state = PowerRule.PowerText(p);
            if (p == 1 && turnOn) state = "이미 켜져 있음";
            else if (p > 1 && !turnOn) state = "이미 꺼져 있음";
            card.Set(side.ToString(), Names.Monitor(side), state, Palette.StateColor(p), true, m.Model, accent, !busy);
            card.Blocked = PowerRule.AlreadyInState(p, turnOn);
        }
    }

    void RenderBrightTarget()
    {
        lblStep.Text = "2 / 3   화면";
        lblQuestion.Text = "어느 화면 밝기를 바꿀까요?";
        ArrangeCards(3);
        for (int i = 0; i < 3; i++)
        {
            int key = BrightOrder[i];
            string num = (i + 1).ToString();
            string caption = Names.Target(key);
            string detail = key == 3 ? "내장 화면" : sides.TryGetValue(key, out var m) ? m.Model : "";
            bool known = brights.TryGetValue(key, out int b);
            bool present = key == 3 ? known : sides.ContainsKey(key);
            if (!loaded) cards[i].Set(num, caption, "확인 중…", Palette.TextDim, false, detail, Palette.Light, false);
            else if (!present) cards[i].Set(num, caption, "연결 안 됨", Palette.TextFaint, false, detail, Palette.Light, false);
            else if (!known || b < 0) cards[i].Set(num, caption, "응답 없음", Palette.Warn, false, detail, Palette.Light, false);
            else cards[i].Set(num, caption, "밝기 " + b, Palette.Text, false, detail, Palette.Light, !busy);
        }
    }

    void RenderSoundKind()
    {
        lblStep.Text = "2 / 3   소리";
        lblQuestion.Text = "무엇을 바꿀까요?";
        ArrangeCards(2);
        string vol = volume < 0 ? "응답 없음" : muted ? "음소거 · " + volume : "지금 " + volume;
        cards[0].Set("1", "음량", vol, Palette.TextDim, false, DefaultOutputShort(), Palette.Sound, !busy && volume >= 0);
        cards[1].Set("2", "출력 장치", DefaultOutputShort(), Palette.TextDim, false, "장치 " + outputs.Count + "개", Palette.Sound, !busy && outputs.Count > 0);
    }

    // 출력 장치가 3개보다 많으면 3개씩 나눠 보여 준다 (0 키 / '다른 장치 ›'). V_0.1 까지는 네 번째부터 고를 수 없었다 (Codex 검토 4번)
    int outputPage;
    int OutputPages => Math.Max(1, (outputs.Count + 2) / 3);
    List<OutputDevice> PageOutputs()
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
            if (i >= shown.Count) { cards[i].Set((i + 1).ToString(), "장치 없음", "", Palette.TextFaint, false, "", Palette.Sound, false); continue; }
            var d = shown[i];
            string detail = d.Side > 0 && sides.TryGetValue(d.Side, out var m) ? m.Model : d.IsBuiltIn ? "내장 스피커" : "";
            cards[i].Set((i + 1).ToString(), Names.Output(d), d.IsDefault ? "사용 중" : "", Palette.On, d.IsDefault, detail, Palette.Sound, !busy);
        }
    }

    void RenderLevel()
    {
        bool isVol = screen == Screen.VolumeLevel;
        lblStep.Text = isVol ? "3 / 3   음량" : "3 / 3   밝기";
        int cur = shownLevel;
        string now = cur < 0 ? "" : (isVol && muted ? "  ·  음소거 중" : "  ·  지금 " + cur);
        lblQuestion.Text = level.Title + now;
        ArrangeCards(3);
        for (int i = 0; i < 3; i++)
        {
            int v = level.Presets[i];
            bool isNow = cur == v && !(isVol && muted);
            cards[i].Set((i + 1).ToString(), level.PresetNames[i], level.Kind + " " + v,
                         isNow ? level.Accent : Palette.TextDim, isNow, isNow ? "지금 이 값" : "", level.Accent, !busy);
        }
    }

    void RenderAdvanced()
    {
        lblStep.Text = "3 / 3   고급 설정";
        lblQuestion.Text = level.Title;
        ArrangeCards(0);
        sliderTitle.Text = level.Kind;
        // 막대 색을 기능 색(밝기 노랑 / 음량 보라)으로: Fluent 테마의 기본 파랑을 덮어쓴다
        var accent = Palette.B(level.Accent);
        foreach (var key in new[] { "SliderTrackValueFill", "SliderTrackValueFillPointerOver", "SliderTrackValueFillPressed",
                                    "SliderThumbBackground", "SliderThumbBackgroundPointerOver", "SliderThumbBackgroundPressed" })
            slider.Resources[key] = accent;
        sliderValue.Text = Math.Max(0, shownLevel).ToString();
        updatingSlider = true;
        slider.Value = Math.Max(0, shownLevel);
        updatingSlider = false;
        if (!txtValue.IsFocused) txtValue.Text = Math.Max(0, shownLevel).ToString();
    }

    // ================= 요약 글자 =================

    List<int> SidesIn(bool wantOn) => powers.Where(kv => kv.Value > 0 && (kv.Value == 1) == wantOn).Select(kv => kv.Key).OrderBy(k => k).ToList();

    string PowerSummary(bool forOff)
    {
        if (!loaded) return "상태 확인 중…";
        if (sides.Count == 0) return "연결된 모니터 없음";
        int n = SidesIn(forOff).Count;
        if (n == 0) return forOff ? "모두 꺼져 있음" : "모두 켜져 있음";
        return (forOff ? "켜진 모니터 " : "꺼진 모니터 ") + n + "대";
    }

    string PowerSummarySides(bool forOff) => !loaded ? "" : string.Join(" · ", SidesIn(forOff).Select(Names.Monitor));

    bool NothingToDo(bool on)
    {
        if (!loaded || sides.Count == 0) return false;
        foreach (var side in sides.Keys)
            if (!powers.TryGetValue(side, out int p) || !PowerRule.AlreadyInState(p, on)) return false;
        return true;
    }

    string DefaultOutputShort()
    {
        if (!loaded) return "";
        var d = outputs.FirstOrDefault(o => o.IsDefault);
        return d != null ? Names.Output(d) : "출력 장치 없음";
    }

    // 출력 장치 카드 순서: 왼쪽 모니터 · 노트북 · 오른쪽 모니터 · 그 밖
    static List<OutputDevice> SortOutputs(List<OutputDevice> list) =>
        list.Select((d, i) => (d, i))
            .OrderBy(x => x.d.Side == 1 ? 0 : x.d.IsBuiltIn ? 1 : x.d.Side == 2 ? 2 : 3).ThenBy(x => x.i)
            .Select(x => x.d).ToList();

    // ================= 선택 =================

    void Choose(int n, bool fromKeyboard)
    {
        if (busy || n < 1 || n > 3) return;
        var card = cards[n - 1];
        if (!card.IsVisible) return;
        if (card.Blocked) { Refuse(n); return; }
        if (!card.CardEnabled) return;
        if (fromKeyboard) card.Flash();

        switch (screen)
        {
            case Screen.Mode: ShowScreen(n == 1 ? Screen.PowerAction : n == 2 ? Screen.BrightTarget : Screen.SoundKind); break;
            case Screen.PowerAction: turnOn = n == 1; ShowScreen(Screen.PowerSide); break;
            case Screen.PowerSide: ExecutePower(n, turnOn); break;
            case Screen.BrightTarget: EnterLevel(BrightnessTarget(BrightOrder[n - 1]), Screen.BrightLevel); break;
            case Screen.SoundKind:
                if (n == 1) EnterLevel(VolumeTarget(), Screen.VolumeLevel);
                else { outputPage = 0; ShowScreen(Screen.Output); }
                break;
            case Screen.BrightLevel: case Screen.VolumeLevel: SetLevel(level.Presets[n - 1]); break;
            case Screen.Output: SwitchOutput(n - 1); break;
        }
    }

    // ================= 밝기·음량 =================

    LevelTarget BrightnessTarget(int key)
    {
        var t = new LevelTarget
        {
            Title = Names.Target(key) + " 밝기", Kind = "밝기", Accent = Palette.Light, Presets = BrightPresets, PresetNames = BrightNames,
            Current = () => brights.TryGetValue(key, out int b) ? b : -1,
            Store = v => brights[key] = v
        };
        if (key == 3) { t.Read = dev.ReadLaptopBrightness; t.Write = dev.SetLaptopBrightness; }
        else
        {
            var m = sides[key];
            t.Read = () => dev.ReadBrightness(m);
            t.Write = v => dev.SetBrightness(m, v);
        }
        return t;
    }

    LevelTarget VolumeTarget() => new()
    {
        Title = "음량", Kind = "음량", Accent = Palette.Sound, Presets = VolumePresets, PresetNames = VolumeNames,
        Read = dev.GetVolume,
        Write = v => { bool ok = dev.SetVolume(v); dev.SetMute(false); return ok; },   // 음량을 고르면 음소거도 푼다
        Current = () => volume,
        Store = v => { volume = v; muted = false; }
    };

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

    void Nudge(int dir) => SetLevel(Math.Max(0, shownLevel) + dir * stepSize);

    void ApplyTypedValue()
    {
        if (int.TryParse(txtValue.Text, out int v) && v >= 0 && v <= 100) { SetLevel(v); slider.Focus(); }
        else ShowMessage("0 ~ 100 사이 숫자를 넣어 주세요", Palette.Warn, true);
    }

    void ApplyStep()
    {
        if (int.TryParse(txtStep.Text, out int v) && v >= 1 && v <= 100) stepSize = v;
        else ShowMessage("단위는 1 ~ 100 사이로 넣어 주세요", Palette.Warn, true);
        txtStep.Text = stepSize.ToString();
    }

    // 화면은 바로 바꾸고, 장치에는 백그라운드에서 마지막 값만 쓴다
    void SetLevel(int v)
    {
        if (level == null) return;
        v = Math.Clamp(v, 0, 100);
        shownLevel = v;
        if (screen == Screen.Advanced)
        {
            sliderValue.Text = v.ToString();
            updatingSlider = true; slider.Value = v; updatingSlider = false;
            if (!txtValue.IsFocused) txtValue.Text = v.ToString();
        }
        else if (IsLevelScreen) RenderLevel();
        lock (levelLock) level.Pending = v;
        if (!writing) StartWriter(level);
    }

    // 한 번에 하나의 대상만 쓴다 (DDC 명령이 겹치지 않도록). 끝나면 지금 화면의 대상에 남은 값이 있는지 보고 이어서 쓴다.
    void StartWriter(LevelTarget t)
    {
        writing = true;
        Task.Run(() =>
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
                Thread.Sleep(120);   // DDC/CI 명령 사이 쉬는 시간
            }
            int read = failed ? -1 : t.Read();
            if (!failed && last >= 0 && read >= 0 && read != last)   // 명령이 묻혔으면 한 번 더
            {
                Thread.Sleep(150); t.Write(last); Thread.Sleep(150); read = t.Read();
            }

            Dispatcher.UIThread.Post(() =>
            {
                writing = false;
                bool here = level == t;   // 쓰는 동안 다른 대상으로 옮겨 갔으면 이 대상의 결과는 화면 값에 섞지 않는다
                if (failed)
                {
                    lock (levelLock) t.Pending = t.Written;
                    ShowMessage(t.Title + " — 응답이 없어요. 다시 시도해 주세요.", Palette.Warn, true);
                }
                else if (last >= 0)
                {
                    t.Store(read >= 0 ? read : last);
                    if (here && screen != Screen.Advanced) ShowMessage("✓  " + t.Kind + " " + (read >= 0 ? read : last), t.Accent, true);
                }
                bool more = false;
                if (level != null) lock (levelLock) more = level.Pending != level.Written;
                if (more) { StartWriter(level!); return; }
                if (here && !failed && read >= 0) shownLevel = read;
                Render();
            });
        });
    }

    void ToggleMute()
    {
        if (busy || volume < 0) return;
        bool target = !muted;
        Task.Run(() =>
        {
            bool ok = dev.SetMute(target);
            Dispatcher.UIThread.Post(() =>
            {
                if (ok) { muted = target; ShowMessage(target ? "음소거했어요" : "✓  음소거를 풀었어요", Palette.Sound, true); }
                else ShowMessage("음소거를 바꾸지 못했어요", Palette.Warn, true);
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
        string name = Names.Output(d);
        if (d.IsDefault) { ShowMessage("이미 " + name + Names.Ro(name) + " 나오고 있어요", Palette.TextDim, true); return; }

        busy = true;
        var card = cards[index];
        card.Busy = true;
        Show(lblBack, false);
        Task.Run(() =>
        {
            bool ok = dev.SetDefaultOutput(d.Id);
            var list = dev.ListOutputs(sides);
            Dispatcher.UIThread.Post(() =>
            {
                busy = false;
                card.Busy = false;
                outputs = SortOutputs(list);
                if (ok) ShowMessage("✓  소리를 " + name + Names.Ro(name) + " 바꿨어요", Palette.On, true);
                else ShowMessage("출력 장치를 바꾸지 못했어요", Palette.Warn, true);
                Render();
                RefreshAll();
            });
        });
    }

    // ================= 전원 =================

    // 이미 원하는 상태인 전원 작업: 카드를 흔들고 주황 안내, 실행하지 않는다
    void Refuse(int n)
    {
        cards[n - 1].Shake();
        string text = screen == Screen.PowerAction
            ? (n == 1 ? "모든 모니터가 이미 켜져 있어요" : "모든 모니터가 이미 꺼져 있어요")
            : Names.Monitor(n) + "는 이미 " + (turnOn ? "켜져" : "꺼져") + " 있어요";
        ShowMessage("✕  " + text + "  ·  실행하지 않았어요", Palette.Warn, true);
    }

    // 전원 상태 읽기: 상태가 바뀌는 중인 모니터는 잠깐 DDC 에 답하지 않으므로, 못 읽으면 0.2초 뒤 두 번 더
    int ReadPower(SideMonitor m)
    {
        for (int i = 0; i < 3; i++)
        {
            int p = dev.ReadPower(m);
            if (p >= 0) return p;
            Thread.Sleep(200);
        }
        return -1;
    }

    // 전원 명령 뒤: 모니터가 새 상태를 알려 줄 때까지 0.5초마다 읽는다 (켜기 최대 8초, 끄기 최대 4초)
    int SettlePower(SideMonitor m, bool on)
    {
        var end = DateTime.Now.AddMilliseconds(on ? 8000 : 4000);
        int p = -1;
        while (DateTime.Now < end)
        {
            Thread.Sleep(500);
            p = dev.ReadPower(m);
            if (PowerRule.AlreadyInState(p, on)) break;
        }
        return p;
    }

    void ExecutePower(int sideNo, bool on)
    {
        busy = true;
        Show(lblBack, false);
        var chosen = cards[sideNo - 1];
        cards[sideNo == 1 ? 1 : 0].Disable();   // 처리하는 동안 다른 카드는 못 누르게
        chosen.Busy = true;
        string name = Names.Monitor(sideNo);
        ShowMessage(name + "를 " + (on ? "켜는" : "끄는") + " 중…  잠시만 기다려 주세요", Palette.TextDim, false);

        Task.Run(() =>
        {
            bool found = dev.FindSideMonitors().TryGetValue(sideNo, out var target);
            bool already = found && PowerRule.AlreadyInState(ReadPower(target!), on);   // 실행 직전 다시 확인
            bool ok = found && !already && dev.SetPower(target!, on);
            // 켜고 끈 직후에는 몇 초간 DDC 응답이 없으므로, 새 상태가 읽힐 때까지 기다린다 (Windows V_1.4 와 같은 방법)
            int settled = ok ? SettlePower(target!, on) : -1;
            Thread.Sleep(300);

            Dispatcher.UIThread.Post(() =>
            {
                busy = false;
                chosen.Busy = false;
                if (settled >= 0) { powers[sideNo] = settled; UpdateChip(sideNo == 1 ? chipLeft : chipRight, sideNo); }
                if (!found) ShowMessage(name + "를 찾지 못했어요.", Palette.Warn, true);
                else if (already) ShowMessage("✕  " + name + "는 이미 " + (on ? "켜져" : "꺼져") + " 있어요  ·  실행하지 않았어요", Palette.Warn, true);
                // 성공은 명령을 보낸 것이 아니라, 다시 읽은 상태가 원하는 상태일 때만 (Codex 검토 6번)
                else if (ok && PowerRule.AlreadyInState(settled, on)) ShowMessage("✓  " + name + "를 " + (on ? "켰어요." : "껐어요."), on ? Palette.On : Palette.Text, true);
                else if (ok && settled < 0) ShowMessage(name + "에 " + (on ? "켜기" : "끄기") + " 명령은 보냈지만 상태를 확인하지 못했어요.", Palette.Warn, true);
                else if (ok) ShowMessage(name + "에 명령을 보냈지만 아직 " + (on ? "켜지지" : "꺼지지") + " 않았어요. 다시 시도해 주세요.", Palette.Warn, true);
                else ShowMessage(name + "가 응답하지 않았어요. 다시 시도해 주세요.", Palette.Warn, true);
                ShowScreen(Screen.Mode);
                RefreshAll();
            });
        });
    }

    // ================= 잠자기 =================

    void DoSleep()
    {
        if (busy || screen != Screen.Mode) return;
        busy = true;
        Render();
        ShowMessage(dev.SleepLabel + "에 들어가는 중…", Palette.TextDim, false);
        Task.Run(() =>
        {
            Thread.Sleep(300);
            bool ok = dev.Sleep();
            Dispatcher.UIThread.Post(() =>
            {
                busy = false;
                if (ok) ShowMessage("✓  " + dev.SleepLabel + " 요청을 보냈어요", Palette.On, true);
                else ShowMessage(dev.SleepLabel + "에 들어가지 못했어요" + (dev is Platform.DemoBackend ? " (미리보기라 실행 안 함)" : ""), Palette.Warn, true);
                Render();
            });
        });
    }

    // ================= 상태 새로 읽기 =================

    void RefreshAll()
    {
        if (refreshing || busy || writing) return;
        refreshing = true;
        Task.Run(() =>
        {
            var found = new Dictionary<int, SideMonitor>();
            var pw = new Dictionary<int, int>();
            var br = new Dictionary<int, int>();
            int vol = -1, laptop = -1;
            bool mute = false;
            var outs = new List<OutputDevice>();
            try
            {
                found = dev.FindSideMonitors();
                foreach (var kv in found)
                {
                    pw[kv.Key] = ReadPower(kv.Value);
                    br[kv.Key] = dev.ReadBrightness(kv.Value);
                }
                laptop = dev.ReadLaptopBrightness();
                if (laptop >= 0) br[3] = laptop;
                vol = dev.GetVolume();
                mute = dev.GetMute();
                outs = SortOutputs(dev.ListOutputs(found));
            }
            catch { }

            Dispatcher.UIThread.Post(() =>
            {
                refreshing = false;
                loaded = true;
                sides = found;
                powers = pw;
                outputs = outs;
                volume = vol;
                muted = mute;
                if (!writing) brights = br;
                if (!writing && level != null && IsLevelScreen) shownLevel = level.Current();
                UpdateChip(chipLeft, 1);
                UpdateChip(chipRight, 2);
                if (!busy && screen != Screen.Advanced) Render();
            });
        });
    }

    void UpdateChip(Chip chip, int side)
    {
        if (!sides.ContainsKey(side)) chip.Set(Names.Monitor(side), "연결 안 됨", Palette.TextFaint);
        else if (powers.TryGetValue(side, out int p)) chip.Set(Names.Monitor(side), PowerRule.PowerText(p), Palette.StateColor(p));
    }
}
