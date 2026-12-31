using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace BigBlueFish.Windows;

/// <summary>
/// 跨屏传送门：一只带透明点击穿透的动画窗口。先放大打开（紫蓝色漩涡 + 光环 + 星屑），
/// 到中点时回调 onMid（由调用方把桌宠窗口挪到另一块屏幕），再收缩关闭。
/// 仅负责视觉；跨屏逻辑在 PortalScreens + 各桌宠窗口里。
/// </summary>
internal sealed class PortalOverlayWindow : Window
{
    private readonly RotateTransform spin = new(0);
    private readonly ScaleTransform pop = new(1, 1);
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly TaskCompletionSource<bool> done = new();
    private readonly Action? onMid;
    private readonly double totalSeconds;
    private readonly double midSeconds;
    private bool midFired;
    private double last;

    private PortalOverlayWindow(double size, double midSeconds, double totalSeconds, Action? onMid)
    {
        this.onMid = onMid;
        this.midSeconds = midSeconds;
        this.totalSeconds = totalSeconds;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        IsHitTestVisible = false;
        Focusable = false;
        Width = size;
        Height = size;
        var root = new Grid { IsHitTestVisible = false, RenderTransformOrigin = new System.Windows.Point(0.5, 0.5) };
        var tg = new TransformGroup();
        tg.Children.Add(pop);
        tg.Children.Add(spin);
        root.RenderTransform = tg;
        root.Children.Add(new Ellipse
        {
            Fill = Radial(("0", Color.FromArgb(0, 0, 0, 0)), ("0.42", Color.FromArgb(0, 196, 181, 253)), ("0.78", Color.FromArgb(210, 124, 58, 237)), ("1", Color.FromArgb(0, 88, 28, 135)))
        });
        root.Children.Add(new Ellipse
        {
            Margin = new Thickness(size * 0.13),
            Fill = Radial(("0", Color.FromArgb(235, 253, 230, 255)), ("0.35", Color.FromArgb(200, 167, 139, 250)), ("0.7", Color.FromArgb(170, 76, 29, 149)), ("1", Color.FromArgb(0, 30, 27, 75)))
        });
        root.Children.Add(new Ellipse
        {
            Margin = new Thickness(size * 0.035),
            Stroke = new SolidColorBrush(Color.FromArgb(230, 233, 213, 255)),
            StrokeThickness = Math.Max(2.5, size * 0.028),
            StrokeDashArray = new DoubleCollection { 2.2, 1.6 }
        });
        root.Children.Add(new Ellipse
        {
            Margin = new Thickness(size * 0.22),
            Stroke = new SolidColorBrush(Color.FromArgb(190, 245, 208, 254)),
            StrokeThickness = Math.Max(1.5, size * 0.016),
            StrokeDashArray = new DoubleCollection { 1.2, 2.4 }
        });
        var rng = new Random();
        for (int i = 0; i < 7; i++)
        {
            double sparkle = Math.Max(3, size * (0.025 + rng.NextDouble() * 0.02));
            var dot = new Ellipse
            {
                Width = sparkle, Height = sparkle,
                Fill = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransform = new TranslateTransform(
                    Math.Cos(i * Math.PI * 2 / 7) * size * 0.36,
                    Math.Sin(i * Math.PI * 2 / 7) * size * 0.36)
            };
            root.Children.Add(dot);
        }
        Content = root;
        SourceInitialized += (_, _) => MakeClickThrough();
        Loaded += (_, _) => { startAt = clock.Elapsed.TotalSeconds; last = startAt; timer.Tick += OnTick; timer.Start(); };
    }

    private static Brush Radial(params (string Offset, Color Color)[] stops)
    {
        var b = new RadialGradientBrush();
        foreach (var (offset, color) in stops)
            b.GradientStops.Add(new GradientStop(color, double.Parse(offset, System.Globalization.CultureInfo.InvariantCulture)));
        return b;
    }

    private void MakeClickThrough()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            int ex = GetWindowLong(hwnd, -20);
            SetWindowLong(hwnd, -20, ex | 0x20 | 0x08000000); // WS_EX_TRANSPARENT | WS_EX_NOACTIVATE
        }
        catch (Exception e) when (e is InvalidOperationException or ExternalException) { }
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
    private static extern int GetWindowLong(IntPtr hWnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
    private static extern int SetWindowLong(IntPtr hWnd, int index, int newLong);

    private void OnTick(object? sender, EventArgs e)
    {
        double t = clock.Elapsed.TotalSeconds - startAt;
        double dt = Math.Max(0, clock.Elapsed.TotalSeconds - last);
        last = clock.Elapsed.TotalSeconds;
        spin.Angle += dt * 300;
        double open = Math.Min(1, t / Math.Max(0.05, midSeconds));
        double close = Math.Clamp((t - midSeconds) / Math.Max(0.05, totalSeconds - midSeconds), 0, 1);
        // ease-out-back opening, ease-in closing
        double s;
        if (close <= 0)
        {
            double c1 = 1.70158, c3 = c1 + 1, x = open - 1;
            s = 1 + c3 * x * x * x + c1 * x * x;
            s = Math.Max(0.02, Math.Min(1.06, s));
        }
        else
        {
            double k = 1 - close;
            s = Math.Max(0.02, k * k);
        }
        pop.ScaleX = pop.ScaleY = Math.Max(0.02, s);
        Opacity = close <= 0 ? Math.Min(1, t / 0.12) : Math.Max(0, 1 - close);
        if (!midFired && t >= midSeconds)
        {
            midFired = true;
            try { onMid?.Invoke(); } catch (Exception ex) when (ex is InvalidOperationException) { }
        }
        if (t >= totalSeconds)
        {
            timer.Stop();
            Close();
            done.TrySetResult(true);
        }
    }

    private double startAt;

    /// <summary>在屏幕坐标 (left, top) 处播放一次传送门动画；到中点时回调 onMid；动画结束返回。</summary>
    internal static Task PlayAsync(double left, double top, double size, Action? onMid = null, double midSeconds = 0.7, double totalSeconds = 1.55)
    {
        var window = new PortalOverlayWindow(size, midSeconds, totalSeconds, onMid) { Left = left, Top = top };
        window.Show();
        return window.done.Task;
    }
}

/// <summary>多显示器坐标换算与相邻屏选择（全部换算成 WPF DIP，和 Window.Left/Top 同一坐标系）。</summary>
internal static class PortalScreens
{
    internal static Forms.Screen ScreenOf(Window w)
    {
        try
        {
            var p = w.PointToScreen(new System.Windows.Point(Math.Max(1, w.ActualWidth / 2), Math.Max(1, w.ActualHeight / 2)));
            return Forms.Screen.FromPoint(new Drawing.Point((int)p.X, (int)p.Y));
        }
        catch (Exception e) when (e is InvalidOperationException)
        {
            return Forms.Screen.PrimaryScreen!;
        }
    }

    internal static Rect WorkAreaDip(Window w, Forms.Screen screen)
    {
        var a = screen.WorkingArea;
        var tl = w.PointFromScreen(new System.Windows.Point(a.Left, a.Top));
        var br = w.PointFromScreen(new System.Windows.Point(a.Right, a.Bottom));
        return new Rect(w.Left + tl.X, w.Top + tl.Y, Math.Max(10, br.X - tl.X), Math.Max(10, br.Y - tl.Y));
    }

    internal static bool HasMultiple() => Forms.Screen.AllScreens.Length > 1;

    /// <summary>direction: +1 表示要去当前屏右边那块屏，-1 表示左边那块屏；找不到时退回到任一另一块屏。</summary>
    internal static Forms.Screen? Neighbor(Forms.Screen cur, int direction)
    {
        var all = Forms.Screen.AllScreens;
        if (all.Length <= 1) return null;
        var cb = cur.Bounds;
        Forms.Screen? best = null;
        foreach (var s in all)
        {
            if (s.DeviceName == cur.DeviceName) continue;
            var b = s.Bounds;
            if (direction > 0 && b.Left >= cb.Right - 4) { if (best == null || b.Left < best.Bounds.Left) best = s; }
            if (direction < 0 && b.Right <= cb.Left + 4) { if (best == null || b.Right > best.Bounds.Right) best = s; }
        }
        if (best != null) return best;
        double curCx = cb.Left + cb.Width / 2.0;
        foreach (var s in all)
        {
            if (s.DeviceName == cur.DeviceName) continue;
            double cx = s.Bounds.Left + s.Bounds.Width / 2.0;
            if (direction > 0 && cx > curCx) return s;
            if (direction < 0 && cx < curCx) return s;
        }
        foreach (var s in all)
            if (s.DeviceName != cur.DeviceName) return s;
        return null;
    }
}
