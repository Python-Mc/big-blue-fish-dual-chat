using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace BigBlueFish.Windows;

/// <summary>
/// Claude 大小姐的 Q 版桌面宠物窗口。
/// 窗口只承载一张 480×480 的 Q 版立绘，所有动作（待机呼吸、小碎步走路、情绪表演、自娱自乐、被拖动）
/// 都由本文件里的程序化动画完成，不依赖额外的视频帧或序列帧素材。
/// </summary>
internal sealed class ClaudePetWindow : Window
{
    // v1.2.1：优先使用去贴纸化的干净素材（tools/claude_sprites.py 生成：去粗白边、去漂浮星星爱心、统一身高）。
    private static readonly string AssetDirectory =
        Directory.Exists(Path.Combine(AppContext.BaseDirectory, "assets", "claude_v2"))
            ? Path.Combine(AppContext.BaseDirectory, "assets", "claude_v2")
            : Path.Combine(AppContext.BaseDirectory, "assets", "claude");

    private readonly Func<double> scaleProvider;
    private readonly Func<double> bubbleScaleProvider;
    private readonly Func<bool> portalEnabled;
    private readonly Action openChat, openSettings, hide;
    private readonly Action<double, double> moved;

    private readonly Grid spriteHost = new();
    private readonly Image spriteImage = new() { Stretch = Stretch.Uniform };
    private readonly System.Windows.Shapes.Ellipse shadow = new() { IsHitTestVisible = false };
    private readonly ScaleTransform shadowScale = new(1, 1);
    private readonly Border bubble;
    private readonly TextBlock bubbleText;
    private readonly ScaleTransform scaleT = new(1, 1);
    private readonly SkewTransform skewT = new(0, 0);
    private readonly RotateTransform rotateT = new(0);
    private readonly TranslateTransform translateT = new(0, 0);
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Random rng = new();
    private readonly Dictionary<string, BitmapImage?> sprites = new();

    private enum Mode { Idle, Walk, Emote, Drag, Portal }
    private Mode mode = Mode.Idle;
    private double modeStart, modeDuration;
    private double lastFrame;
    private double nextSelfPlay;
    private double bubbleUntil;
    private double walkFrom, walkTo;
    private string emoteEffect = "tilt";
    private string baseSprite = "head_tilt_cute";
    private string? currentSprite;
    private bool portalAfterWalk;
    private bool portalBusy;
    private int portalDir;
    private Forms.Screen? portalTarget;

    private bool dragging, dragMoved;
    private Drawing.Point dragStartCursor;
    private System.Windows.Point windowStart;
    private double dragLastX;
    private bool hidden;

    private const double BaseSpriteSize = 250;
    private const double BubbleAreaHeight = 170;

    internal ClaudePetWindow(Func<double> scaleProvider, Func<double> bubbleScaleProvider, Func<bool> portalEnabled,
        Action openChat, Action openSettings, Action hide, Action<double, double> moved)
    {
        this.scaleProvider = scaleProvider;
        this.bubbleScaleProvider = bubbleScaleProvider;
        this.portalEnabled = portalEnabled;
        this.openChat = openChat;
        this.openSettings = openSettings;
        this.hide = hide;
        this.moved = moved;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Title = "Claude大小姐";

        bubbleText = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            FontSize = 15,
            Foreground = new SolidColorBrush(Color.FromRgb(0xB5, 0x54, 0x2F)),
            FontFamily = new FontFamily("Microsoft YaHei UI"),
            Focusable = false
        };
        bubble = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xFB, 0xF4)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xC1, 0x5F, 0x3C)),
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(14, 10, 14, 10),
            VerticalAlignment = VerticalAlignment.Bottom,
            HorizontalAlignment = HorizontalAlignment.Center,
            Visibility = Visibility.Collapsed,
            Child = bubbleText,
            IsHitTestVisible = false
        };

        spriteImage.RenderTransformOrigin = new System.Windows.Point(0.5, 0.94);
        var group = new TransformGroup();
        group.Children.Add(scaleT);
        group.Children.Add(skewT);
        group.Children.Add(rotateT);
        group.Children.Add(translateT);
        spriteImage.RenderTransform = group;
        // 脚底柔和接触阴影：让角色“站在桌面上”，而不是飘着的贴纸。
        shadow.Fill = new RadialGradientBrush(Color.FromArgb(88, 20, 15, 10), Color.FromArgb(0, 20, 15, 10));
        shadow.HorizontalAlignment = HorizontalAlignment.Center;
        shadow.VerticalAlignment = VerticalAlignment.Bottom;
        shadow.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
        shadow.RenderTransform = shadowScale;
        spriteHost.Background = Brushes.Transparent;
        spriteHost.Children.Add(shadow);
        spriteHost.Children.Add(spriteImage);
        spriteHost.MouseLeftButtonDown += OnSpriteDown;
        spriteHost.MouseMove += OnSpriteMove;
        spriteHost.MouseLeftButtonUp += OnSpriteUp;
        spriteHost.MouseRightButtonUp += OnSpriteRightUp;
        spriteHost.LostMouseCapture += (_, _) => { if (dragging) FinishDrag(); };
        LostMouseCapture += (_, _) => { if (dragging) FinishDrag(); };

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.Children.Add(bubble);
        Grid.SetRow(spriteHost, 1);
        root.Children.Add(spriteHost);
        Content = root;
        SizeChanged += (_, _) => ApplyScaleToControls();

        BuildMenu();
        SetSprite(baseSprite);
        ApplyScaleToControls();
        PlacementFromStore();
        timer.Tick += OnTick;
        Loaded += (_, _) => { lastFrame = clock.Elapsed.TotalSeconds; nextSelfPlay = clock.Elapsed.TotalSeconds + 5 + rng.NextDouble() * 5; timer.Start(); };
        Closed += (_, _) => timer.Stop();
    }

    private double Scale => Math.Clamp(scaleProvider(), 0.5, 2.0);
    private double BubbleScale => Math.Clamp(bubbleScaleProvider(), 0.5, 2.0);
    private double SpriteSize => BaseSpriteSize * Scale;
    private double BubbleMaxWidth => 300 * BubbleScale;
    internal bool IsHiddenByUser => hidden;
    internal string CurrentSprite => currentSprite ?? baseSprite;
    internal bool IsWalking => mode == Mode.Walk || mode == Mode.Portal;

    private void ApplyScaleToControls()
    {
        double width = Math.Max(SpriteSize, BubbleMaxWidth) + 20;
        double height = BubbleAreaHeight * BubbleScale + SpriteSize + 6;
        if (double.IsNaN(Width) || double.IsNaN(Height) || Math.Abs(Width - width) > 0.5 || Math.Abs(Height - height) > 0.5)
        {
            double bottom = Top + Height, center = Left + Width / 2;
            double oldW = Width, oldH = Height;
            Width = width; Height = height;
            spriteHost.Width = SpriteSize; spriteHost.Height = SpriteSize;
            shadow.Width = SpriteSize * 0.52; shadow.Height = SpriteSize * 0.075; shadow.Margin = new Thickness(0, 0, 0, SpriteSize * 0.065);
            bubble.MaxWidth = BubbleMaxWidth;
            if (oldW > 0 && oldH > 0) { Left = center - Width / 2; Top = bottom - Height; ClampToWorkArea(); }
        }
        else
        {
            spriteHost.Width = SpriteSize; spriteHost.Height = SpriteSize;
            shadow.Width = SpriteSize * 0.52; shadow.Height = SpriteSize * 0.075; shadow.Margin = new Thickness(0, 0, 0, SpriteSize * 0.065);
            bubble.MaxWidth = BubbleMaxWidth;
        }
    }

    private System.Windows.Rect WorkArea()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        Forms.Screen screen;
        if (PresentationSource.FromVisual(this) != null)
        {
            var center = PointToScreen(new System.Windows.Point(Math.Max(0, ActualWidth / 2), Math.Max(0, ActualHeight / 2)));
            screen = Forms.Screen.FromPoint(new Drawing.Point((int)center.X, (int)center.Y));
            var area = screen.WorkingArea;
            var topLeft = PointFromScreen(new System.Windows.Point(area.Left, area.Top));
            var bottomRight = PointFromScreen(new System.Windows.Point(area.Right, area.Bottom));
            return new System.Windows.Rect(Left + topLeft.X, Top + topLeft.Y, bottomRight.X - topLeft.X, bottomRight.Y - topLeft.Y);
        }
        var primary = Forms.Screen.PrimaryScreen!.WorkingArea;
        return new System.Windows.Rect(primary.Left / dpi.DpiScaleX, primary.Top / dpi.DpiScaleY, primary.Width / dpi.DpiScaleX, primary.Height / dpi.DpiScaleY);
    }

    private void ClampToWorkArea()
    {
        var area = WorkArea();
        Left = Math.Clamp(Left, area.Left, Math.Max(area.Left, area.Right - Width));
        Top = Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - Height));
    }

    private void PlacementFromStore()
    {
        if (double.IsNaN(Left) || double.IsNaN(Top) || (Left == 0 && Top == 0))
        {
            // Default: left of the primary screen's bottom-right corner.
            var area = SystemParameters.WorkArea;
            Left = area.Right - Width - 340;
            Top = area.Bottom - Height + 6;
        }
        ClampToWorkArea();
    }

    internal void SetInitialPosition(double? left, double? top)
    {
        if (left.HasValue && top.HasValue) { Left = left.Value; Top = top.Value; }
        ClampToWorkArea();
    }

    internal void ShowPet(bool visible)
    {
        hidden = !visible;
        if (visible)
        {
            if (!IsVisible) Show();
            lastFrame = clock.Elapsed.TotalSeconds;
            if (!timer.IsEnabled) timer.Start();
        }
        else if (IsVisible) Hide();
    }

    /// <summary>从隐藏状态恢复前调用：确保窗口没跑到已拔掉的显示器外面，并重置隐藏标记。</summary>
    internal void PrepareShow()
    {
        hidden = false;
        ClampToWorkArea();
        double now = clock.Elapsed.TotalSeconds;
        lastFrame = now;
        nextSelfPlay = now + 5 + rng.NextDouble() * 5;
        EnterIdle();
    }

    internal void RefreshScale() => ApplyScaleToControls();

    internal void NotifyBubbleClosed() { bubble.Visibility = Visibility.Collapsed; }

    internal void RenderSnapshot(string path)
    {
        if (!IsVisible || Content is not FrameworkElement content) return;
        content.UpdateLayout();
        int w = Math.Max(1, (int)Math.Ceiling(content.ActualWidth));
        int h = Math.Max(1, (int)Math.Ceiling(content.ActualHeight));
        var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    // ---------------- speech & emotion ----------------

    internal void Speak(string text, string emotion)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => Speak(text, emotion)); return; }
        if (string.IsNullOrWhiteSpace(text)) return;
        bubbleText.Text = text;
        bubble.Visibility = Visibility.Visible;
        double now = clock.Elapsed.TotalSeconds;
        bubbleUntil = now + Math.Clamp(5 + text.Length * 0.22, 6, 16);
        PlayEmotion(emotion);
    }

    internal void PlayEmotion(string emotion)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => PlayEmotion(emotion)); return; }
        string tag = GroupChatEmotions.Normalize(emotion);
        string sprite = ResolveSprite(tag) ?? baseSprite;
        SetSprite(sprite);
        baseSprite = sprite;
        string effect = GroupChatEmotions.ClaudeEffects.TryGetValue(tag, out var e) ? e : "tilt";
        StartEmote(effect, 1.4 + rng.NextDouble() * 0.8);
    }

    // ---------------- movement & self-entertainment ----------------

    internal void WalkRandom()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(WalkRandom); return; }
        if (mode == Mode.Drag || mode == Mode.Portal) return;
        var area = WorkArea();
        double now = clock.Elapsed.TotalSeconds;
        double distance = (90 + rng.NextDouble() * 150) * Scale;
        bool left = rng.NextDouble() < 0.5;
        double from = Left;
        double maxLeft = Math.Max(area.Left, area.Right - Width);
        double to = Math.Clamp(from + (left ? -distance : distance), area.Left, maxLeft);
        if (Math.Abs(to - from) < 40)
            to = Math.Clamp(from + (left ? distance : -distance), area.Left, maxLeft);
        if (Math.Abs(to - from) < 12) return;
        walkFrom = from; walkTo = to;
        portalAfterWalk = false;
        mode = Mode.Walk; modeStart = now;
        double speed = 100 * Scale;
        modeDuration = Math.Max(1.3, Math.Abs(to - from) / speed);
    }

    internal void WalkToward(double targetLeft)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => WalkToward(targetLeft)); return; }
        if (mode == Mode.Drag || mode == Mode.Portal) return;
        var area = WorkArea();
        double maxLeft = Math.Max(area.Left, area.Right - Width);
        double to = Math.Clamp(targetLeft, area.Left, maxLeft);
        if (Math.Abs(to - Left) < 20) return;
        walkFrom = Left; walkTo = to;
        portalAfterWalk = false;
        mode = Mode.Walk; modeStart = clock.Elapsed.TotalSeconds;
        modeDuration = Math.Max(1.3, Math.Abs(to - Left) / (100 * Scale));
    }

    /// <summary>朝最近的屏幕边缘走过去，到边后开传送门跨到相邻显示器（未开多屏/未开开关时退化为普通散步）。</summary>
    internal void PortalTravelRandom()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(PortalTravelRandom); return; }
        if (mode == Mode.Drag || mode == Mode.Portal || portalBusy) return;
        if (!portalEnabled() || !PortalScreens.HasMultiple()) { WalkRandom(); return; }
        var cur = PortalScreens.ScreenOf(this);
        var area = WorkArea();
        double center = Left + Width / 2;
        int dir = center >= area.Left + area.Width / 2 ? 1 : -1;
        var target = PortalScreens.Neighbor(cur, dir);
        if (target == null) { WalkRandom(); return; }
        double edgeLeft = dir > 0 ? Math.Max(area.Left, area.Right - Width) : area.Left;
        if (Math.Abs(edgeLeft - Left) < 8)
        {
            // already at the edge — fire the portal right away
            _ = RunPortalAsync(target, dir);
            return;
        }
        walkFrom = Left; walkTo = edgeLeft;
        portalAfterWalk = true;
        portalTarget = target;
        portalDir = dir;
        mode = Mode.Walk; modeStart = clock.Elapsed.TotalSeconds;
        modeDuration = Math.Max(0.9, Math.Abs(walkTo - walkFrom) / (115 * Scale));
    }

    private async System.Threading.Tasks.Task RunPortalAsync(Forms.Screen target, int dir)
    {
        portalBusy = true;
        portalAfterWalk = false;
        mode = Mode.Portal;
        modeStart = clock.Elapsed.TotalSeconds;
        double size = Math.Max(SpriteSize * 1.2, 210);
        double cx = Left + Width / 2 - size / 2;
        double cy = Top + Height - SpriteSize * 0.52 - size / 2;
        var dest = PortalScreens.WorkAreaDip(this, target);
        double destLeft = dir > 0 ? dest.Left + 6 : Math.Max(dest.Left, dest.Right - Width - 6);
        double destTop = Math.Clamp(Top, dest.Top, Math.Max(dest.Top, dest.Bottom - Height));
        try
        {
            await PortalOverlayWindow.PlayAsync(cx, cy, size, () =>
            {
                Left = destLeft;
                Top = destTop;
                moved(Left, Top);
            });
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        spriteImage.Opacity = 1;
        portalBusy = false;
        EnterIdle();
        nextSelfPlay = clock.Elapsed.TotalSeconds + 2.5 + rng.NextDouble() * 4;
    }

    private void StartEmote(string effect, double duration)
    {
        emoteEffect = effect;
        mode = Mode.Emote;
        modeStart = clock.Elapsed.TotalSeconds;
        modeDuration = duration;
    }

    private void EnterIdle()
    {
        mode = Mode.Idle;
        modeStart = clock.Elapsed.TotalSeconds;
        ResetTransforms();
        SetSprite(baseSprite);
    }

    private void SelfPlay(double now)
    {
        if (mode != Mode.Idle) return;
        if (rng.NextDouble() < 0.22 && portalEnabled() && PortalScreens.HasMultiple())
        {
            PortalTravelRandom();
            nextSelfPlay = now + modeDuration + 4 + rng.NextDouble() * 6;
            return;
        }
        if (rng.NextDouble() < 0.5)
        {
            WalkRandom();
            nextSelfPlay = now + modeDuration * 0.4 + 5 + rng.NextDouble() * 8;
            return;
        }
        string pick = GroupChatEmotions.ClaudeSelfPlay[rng.Next(GroupChatEmotions.ClaudeSelfPlay.Length)];
        if (!SpritesAvailable(pick)) pick = baseSprite;
        baseSprite = pick;
        SetSprite(pick);
        string[] effects = ["bounce", "sway", "tilt", "pop", "hop"];
        StartEmote(effects[rng.Next(effects.Length)], 2.6 + rng.NextDouble() * 2.6);
        nextSelfPlay = now + modeDuration + 3 + rng.NextDouble() * 6;
    }

    // ---------------- frame loop ----------------

    private void ResetTransforms()
    {
        scaleT.ScaleX = scaleT.ScaleY = 1;
        skewT.AngleX = skewT.AngleY = 0;
        rotateT.Angle = 0;
        translateT.X = translateT.Y = 0;
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (!IsVisible) return;
        double now = clock.Elapsed.TotalSeconds;
        double dt = Math.Min(0.12, Math.Max(0, now - lastFrame));
        lastFrame = now;
        double s = Scale;
        switch (mode)
        {
            case Mode.Idle: ApplyIdle(now, s); break;
            case Mode.Walk: ApplyWalk(now, s); break;
            case Mode.Emote: ApplyEmote(now, s); break;
            case Mode.Drag: ApplyDrag(now, s, dt); break;
            case Mode.Portal: ApplyPortal(now, s); break;
        }
        if (bubble.Visibility == Visibility.Visible && now >= bubbleUntil)
            bubble.Visibility = Visibility.Collapsed;
        if (mode == Mode.Idle && !dragging && !hidden && now >= nextSelfPlay)
        {
            nextSelfPlay = now + 8 + rng.NextDouble() * 14;
            SelfPlay(now);
        }
        // 阴影随腾空高度缩小变淡，制造“离地—落地”的体积感。
        double lift = Math.Max(0, -translateT.Y);
        shadow.Opacity = 0.26 * (1 - Math.Min(0.78, lift / 42));
        shadowScale.ScaleX = 1 - Math.Min(0.42, lift / 64);
        shadowScale.ScaleY = 1 - Math.Min(0.30, lift / 80);
    }

    private void ApplyIdle(double now, double s)
    {
        ResetTransforms();
        // 呼吸：胸腔与裙摆轻微伸缩 + 重心左右摇摆 + 头部微倾，避免整张贴图平移的僵硬感。
        double breath = Math.Sin(now * 1.85);
        double sway = Math.Sin(now * 0.92);
        translateT.Y = -Math.Max(0, breath) * 1.8 * s;
        rotateT.Angle = sway * 1.25;
        skewT.AngleX = sway * 1.1;
        scaleT.ScaleY = 1 + breath * 0.016;
        scaleT.ScaleX = 1 - breath * 0.008;
    }

    private void ApplyWalk(double now, double s)
    {
        double t = now - modeStart;
        double p = modeDuration <= 0 ? 1 : Math.Clamp(t / modeDuration, 0, 1);
        Left = walkFrom + (walkTo - walkFrom) * p;
        // 走动时换成前倾奔跑立绘（去白边的干净版），叠加两步一循环的起伏、压扁拉伸与前倾摆动。
        if (SpritesAvailable("run_away")) SetSprite("run_away");
        bool goingLeft = walkTo < walkFrom;
        double phase = t * 11.5;
        double step = Math.Abs(Math.Sin(phase));
        double wave = Math.Sin(phase);
        ResetTransforms();
        translateT.Y = -step * 12 * s;
        rotateT.Angle = (goingLeft ? 1 : -1) * 2 + wave * 4.5;
        skewT.AngleX = wave * 3.2;
        scaleT.ScaleY = 1 + step * 0.035;
        // run_away 原画朝左：向左走时保持原方向(+1)，向右走时镜像(-1)。
        scaleT.ScaleX = (goingLeft ? 1 : -1) * (1 - step * 0.025);
        if (p >= 1)
        {
            ResetTransforms();
            if (portalAfterWalk && portalTarget != null)
            {
                var target = portalTarget;
                int dir = portalDir;
                portalTarget = null;
                _ = RunPortalAsync(target, dir);
                return;
            }
            ClampToWorkArea();
            moved(Left, Top);
            EnterIdle();
        }
    }

    private void ApplyPortal(double now, double s)
    {
        // Being swallowed by the portal: spin & shrink while the overlay opens (first ~0.7s),
        // then stay hidden until the portal finishes closing at the destination screen.
        double t = now - modeStart;
        double k = Math.Clamp(t / 0.72, 0, 1);
        ResetTransforms();
        if (k >= 1) { spriteImage.Opacity = 0; return; }
        rotateT.Angle = k * 360;
        double sc = 1 - 0.65 * k * k;
        scaleT.ScaleX = scaleT.ScaleY = sc;
        translateT.Y = -12 * k;
    }

    private void ApplyEmote(double now, double s)
    {
        double t = now - modeStart;
        double p = modeDuration <= 0 ? 1 : Math.Clamp(t / modeDuration, 0, 1);
        ResetTransforms();
        switch (emoteEffect)
        {
            case "hop":
                double hop = Math.Abs(Math.Sin(p * Math.PI * 2));
                translateT.Y = -hop * 20 * s;
                rotateT.Angle = Math.Sin(p * Math.PI * 4) * 3;
                break;
            case "bounce":
                double b = Math.Sin(t * 9);
                scaleT.ScaleY = 1 + b * 0.045;
                scaleT.ScaleX = 1 - b * 0.03;
                translateT.Y = -Math.Abs(b) * 3 * s;
                break;
            case "shake":
                double decay = 1 - p;
                translateT.X = Math.Sin(t * 42) * 7 * s * decay;
                rotateT.Angle = Math.Sin(t * 42) * 3 * decay;
                break;
            case "sway":
                rotateT.Angle = Math.Sin(t * 6) * 6 * (1 - p * 0.3);
                break;
            case "sink":
                double sink = Math.Sin(p * Math.PI);
                translateT.Y = 4 * s * sink;
                scaleT.ScaleY = 1 - 0.05 * sink;
                rotateT.Angle = -3;
                break;
            case "pop":
                double bump = Math.Sin(Math.Min(1, p * 1.35) * Math.PI);
                scaleT.ScaleX = scaleT.ScaleY = 1 + bump * 0.14;
                break;
            default: // tilt
                rotateT.Angle = Math.Sin(t * 3) * 4;
                break;
        }
        if (p >= 1) { ResetTransforms(); mode = Mode.Idle; modeStart = now; }
    }

    private void ApplyDrag(double now, double s, double dt)
    {
        ResetTransforms();
        double sway = Math.Sin(now * 9) * 3.5;
        rotateT.Angle = Math.Clamp((Left - dragLastX) / Math.Max(0.001, dt) * 0.35, -14, 14) + sway;
        dragLastX = Left;
        translateT.Y = -4 * s;
    }

    // ---------------- pointer ----------------

    private void OnSpriteDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            e.Handled = true;
            openChat();
            return;
        }
        if (e.ChangedButton != MouseButton.Left) return;
        if (portalBusy) return;
        e.Handled = true;
        dragging = true; dragMoved = false;
        dragStartCursor = Forms.Control.MousePosition;
        windowStart = new System.Windows.Point(Left, Top);
        dragLastX = Left;
        if (mode == Mode.Walk) { mode = Mode.Drag; modeStart = clock.Elapsed.TotalSeconds; }
        mode = Mode.Drag;
        SetSprite("shocked_drop");
        spriteHost.CaptureMouse();
    }

    private void OnSpriteMove(object sender, MouseEventArgs e)
    {
        if (!dragging) return;
        // 鼠标在窗口外松开时可能收不到 MouseLeftButtonUp，这里兜底结束拖动并释放捕获
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            FinishDrag();
            return;
        }
        var p = Forms.Control.MousePosition;
        var dpi = VisualTreeHelper.GetDpi(this);
        double dx = (p.X - dragStartCursor.X) / dpi.DpiScaleX;
        double dy = (p.Y - dragStartCursor.Y) / dpi.DpiScaleY;
        if (Math.Abs(dx) + Math.Abs(dy) > 4 && !dragMoved) dragMoved = true;
        if (!dragMoved) return;
        Left = windowStart.X + dx;
        Top = windowStart.Y + dy;
        e.Handled = true;
    }

    private void OnSpriteUp(object sender, MouseButtonEventArgs e)
    {
        if (!dragging) return;
        e.Handled = true;
        FinishDrag();
    }

    private void FinishDrag()
    {
        if (!dragging) return;
        dragging = false;
        // 捕获挂在 spriteHost 上，必须由它自身释放，否则之后点击屏幕任何位置都会被它继续当作拖动
        if (spriteHost.IsMouseCaptured) spriteHost.ReleaseMouseCapture();
        if (IsMouseCaptured) ReleaseMouseCapture();
        Mouse.Capture(null);
        if (dragMoved)
        {
            ClampToWorkArea();
            moved(Left, Top);
            EnterIdle();
        }
        else
        {
            // A single click: cute little reaction from a random sprite.
            string[] reactions = ["wave_hi", "hmph", "shy_fidget", "happy", "nod", "blush"];
            string pick = reactions[rng.Next(reactions.Length)];
            if (SpritesAvailable(pick)) baseSprite = pick;
            SetSprite(baseSprite);
            StartEmote(rng.NextDouble() < 0.5 ? "hop" : "pop", 1.1);
        }
    }

    private void OnSpriteRightUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (ContextMenu != null) { ContextMenu.PlacementTarget = this; ContextMenu.IsOpen = true; }
    }

    private void BuildMenu()
    {
        var menu = new ContextMenu();
        MenuItem Item(string header, Action action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => { menu.IsOpen = false; action(); };
            return item;
        }
        menu.Items.Add(Item("和鱼鱼、大小姐聊天…", openChat));
        menu.Items.Add(Item("让大小姐走走", WalkRandom));
        menu.Items.Add(Item("穿个传送门", PortalTravelRandom));
        menu.Items.Add(Item("隐藏大小姐", hide));
        menu.Items.Add(Item("设置", openSettings));
        ContextMenu = menu;
    }

    // ---------------- sprites ----------------

    private static readonly string[] SpriteAliases = ["blush", "happy", "head_tilt_cute"];

    private bool SpritesAvailable(string name)
    {
        foreach (var candidate in Candidates(name))
            if (File.Exists(Path.Combine(AssetDirectory, "chibi_" + candidate + ".png"))) return true;
        return false;
    }

    private static IEnumerable<string> Candidates(string name)
    {
        yield return name;
        if (name == "blink_soft")
        {
            foreach (var alias in SpriteAliases) yield return alias;
            yield break;
        }
    }

    private string? ResolveSprite(string emotion)
    {
        if (GroupChatEmotions.ClaudeSprites.TryGetValue(emotion, out var list))
        {
            var available = list.Where(n => File.Exists(Path.Combine(AssetDirectory, "chibi_" + n + ".png"))).ToArray();
            if (available.Length > 0) return available.Length == 1 ? available[0] : available[rng.Next(available.Length)];
        }
        return SpritesAvailable("head_tilt_cute") ? "head_tilt_cute" : null;
    }

    private void SetSprite(string name)
    {
        string chosen = name;
        if (!SpritesAvailable(chosen)) chosen = "head_tilt_cute";
        if (currentSprite == chosen) return;
        var bmp = LoadSprite(chosen);
        if (bmp == null) return;
        spriteImage.Source = bmp;
        currentSprite = chosen;
    }

    private BitmapImage? LoadSprite(string name)
    {
        if (sprites.TryGetValue(name, out var cached)) return cached;
        try
        {
            string path = Path.Combine(AssetDirectory, "chibi_" + name + ".png");
            if (!File.Exists(path)) { sprites[name] = null; return null; }
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            bmp.DecodePixelWidth = 480;
            bmp.UriSource = new Uri(path, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();
            if (sprites.Count > 28) sprites.Clear();
            sprites[name] = bmp;
            return bmp;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or UriFormatException)
        {
            sprites[name] = null;
            return null;
        }
    }
}
