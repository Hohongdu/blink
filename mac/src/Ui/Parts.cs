// 화면 부품: 색, 선택 카드, 상태 줄. Windows 판(SideMonitorSwitch.Ui.cs)과 같은 모양·색을 Avalonia 로 다시 만든 것.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Kkambbagi.Ui;

static class Palette
{
    public static readonly Color Bg = Color.FromRgb(20, 22, 27);
    public static readonly Color Surface = Color.FromRgb(32, 35, 43);
    public static readonly Color SurfaceHover = Color.FromRgb(40, 44, 54);
    public static readonly Color SurfacePressed = Color.FromRgb(27, 30, 37);
    public static readonly Color SurfaceDisabled = Color.FromRgb(25, 27, 33);
    public static readonly Color Border = Color.FromRgb(52, 57, 68);
    public static readonly Color Divider = Color.FromRgb(40, 44, 53);
    public static readonly Color Text = Color.FromRgb(240, 242, 246);
    public static readonly Color TextDim = Color.FromRgb(172, 178, 190);
    public static readonly Color TextFaint = Color.FromRgb(118, 124, 136);
    public static readonly Color On = Color.FromRgb(82, 204, 145);
    public static readonly Color Off = Color.FromRgb(244, 112, 112);
    public static readonly Color Idle = Color.FromRgb(128, 134, 146);
    public static readonly Color Warn = Color.FromRgb(240, 184, 86);
    public static readonly Color Power = Color.FromRgb(122, 162, 247);
    public static readonly Color Light = Color.FromRgb(246, 210, 120);
    public static readonly Color Sound = Color.FromRgb(182, 152, 248);

    // Mac: Apple SD Gothic Neo, Windows 미리보기: 맑은 고딕
    public static readonly FontFamily Font = new("Apple SD Gothic Neo, Malgun Gothic, sans-serif");
    public static readonly FontFamily NumberFont = new("SF Pro Display, Helvetica Neue, Segoe UI, sans-serif");

    public static IBrush B(Color c) => new SolidColorBrush(c);

    public static Color StateColor(int power) => power == 1 ? On : power < 0 ? Warn : Idle;
}

// 선택 카드: 큰 숫자 / 제목 / 상태 줄(점 + 글자) / 보조 줄
sealed class Card : Border
{
    readonly TextBlock num = new(), caption = new(), status = new(), detail = new();
    readonly Ellipse dot = new() { Width = 8, Height = 8, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly TranslateTransform shift = new();
    readonly DispatcherTimer shakeTimer = new() { Interval = TimeSpan.FromMilliseconds(32) };
    readonly DispatcherTimer flashTimer = new() { Interval = TimeSpan.FromMilliseconds(140) };
    static readonly double[] ShakeSteps = { -0.05, 0.05, -0.035, 0.035, -0.018, 0.018, 0 };
    int shakeIndex = -1;

    string number = "";
    Color accent = Palette.TextDim, statusColor = Palette.TextDim;
    bool hover, pressed, busy, blocked, enabled = true;

    public event Action Clicked;

    public Card()
    {
        CornerRadius = new CornerRadius(13);
        BorderThickness = new Thickness(1.2);
        RenderTransform = shift;

        num.FontFamily = Palette.NumberFont; num.FontSize = 48; num.HorizontalAlignment = HorizontalAlignment.Center;
        caption.FontSize = 20; caption.FontWeight = FontWeight.Bold; caption.HorizontalAlignment = HorizontalAlignment.Center;
        status.FontSize = 14; status.FontWeight = FontWeight.Bold;
        detail.FontSize = 12; detail.HorizontalAlignment = HorizontalAlignment.Center; detail.TextTrimming = TextTrimming.CharacterEllipsis;

        // 긴 제목(장치 이름)은 카드 너비에 맞게 줄어든다
        var capBox = new Viewbox { Child = caption, StretchDirection = StretchDirection.DownOnly, Stretch = Stretch.Uniform, Height = 30, Margin = new Thickness(10, 0) };
        var statusRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Height = 22, Children = { dot, status } };
        status.VerticalAlignment = VerticalAlignment.Center;
        detail.Margin = new Thickness(10, 2, 10, 0);
        Child = new StackPanel { Margin = new Thickness(0, 14, 0, 0), Spacing = 3, Children = { num, capBox, statusRow, detail } };

        PointerEntered += (_, _) => { hover = true; Update(); };
        PointerExited += (_, _) => { hover = false; pressed = false; Update(); };
        PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && (enabled || blocked)) { pressed = true; Update(); }
        };
        PointerReleased += (_, _) =>
        {
            bool fire = pressed && hover;
            pressed = false; Update();
            if (fire) Clicked?.Invoke();
        };
        shakeTimer.Tick += (_, _) =>
        {
            shakeIndex++;
            if (shakeIndex >= ShakeSteps.Length) { shakeTimer.Stop(); shakeIndex = -1; shift.X = 0; return; }
            shift.X = Bounds.Width * ShakeSteps[shakeIndex];
        };
        flashTimer.Tick += (_, _) => { flashTimer.Stop(); pressed = false; Update(); };
        Update();
    }

    public bool CardEnabled => enabled;

    public void Set(string number, string caption, string status, Color statusColor, bool statusDot, string detail, Color accent, bool enabled)
    {
        this.number = number;
        this.caption.Text = caption;
        this.status.Text = status ?? "";
        this.statusColor = statusColor;
        dot.IsVisible = statusDot && !string.IsNullOrEmpty(status);
        this.detail.Text = detail ?? "";
        this.accent = accent;
        this.enabled = enabled;
        Update();
    }

    public bool Busy { get => busy; set { busy = value; Update(); } }

    public void Disable() { enabled = false; Update(); }

    // 이미 그 상태라 실행할 수 없는 카드: 누르면 거부 반응만
    public bool Blocked { get => blocked; set { if (blocked == value) return; blocked = value; Update(); } }

    public void Shake() { shakeIndex = -1; shakeTimer.Stop(); shakeTimer.Start(); }

    public void Flash() { pressed = true; Update(); flashTimer.Stop(); flashTimer.Start(); }

    void Update()
    {
        bool live = enabled || busy;
        bool dim = blocked && !busy;
        bool active = busy || ((enabled || blocked) && (hover || pressed));
        Color fill = !live ? Palette.SurfaceDisabled : pressed ? Palette.SurfacePressed : (hover || busy) ? Palette.SurfaceHover : Palette.Surface;
        Background = Palette.B(fill);
        BorderBrush = Palette.B(active ? (dim ? Palette.Warn : accent) : Palette.Border);
        BorderThickness = new Thickness(active ? 2 : 1.2);
        num.Text = busy ? "···" : number;
        num.Foreground = Palette.B(live && !dim ? accent : Palette.TextFaint);
        caption.Foreground = Palette.B(live ? Palette.Text : Palette.TextFaint);
        status.Foreground = Palette.B(live ? statusColor : Palette.TextFaint);
        dot.Fill = Palette.B(live ? statusColor : Palette.TextFaint);
        detail.Foreground = Palette.B(live ? Palette.TextDim : Palette.TextFaint);
        Cursor = new Cursor(busy ? StandardCursorType.Wait : dim ? StandardCursorType.No : enabled ? StandardCursorType.Hand : StandardCursorType.Arrow);
    }
}

// 아래쪽 상태 표시: ● 왼쪽 모니터  켜짐
sealed class Chip : StackPanel
{
    readonly Ellipse dot = new() { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock title = new() { FontWeight = FontWeight.Bold, FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock state = new() { FontSize = 14, VerticalAlignment = VerticalAlignment.Center };

    public Chip(bool alignRight)
    {
        Orientation = Orientation.Horizontal;
        Spacing = 7;
        HorizontalAlignment = alignRight ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;
        title.Foreground = Palette.B(Palette.Text);
        Children.Add(dot); Children.Add(title); Children.Add(state);
    }

    public void Set(string title, string state, Color color)
    {
        this.title.Text = title;
        this.state.Text = state;
        dot.Fill = Palette.B(color);
        this.state.Foreground = Palette.B(color == Palette.Idle || color == Palette.TextFaint ? Palette.TextDim : color);
    }
}
