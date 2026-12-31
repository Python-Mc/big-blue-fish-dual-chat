using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace BigBlueFish.Windows;

/// <summary>
/// 群聊输入窗口：主人在这里发消息，向上可以看到共享的群聊记录（主人 / 鱼鱼 / 大小姐）。
/// 窗口关闭只是隐藏，记录仍由 GroupChatDirector 保存。
/// </summary>
internal sealed class GroupChatInputWindow : Window
{
    private readonly GroupChatDirector director;
    private readonly StackPanel history = new();
    private readonly ScrollViewer historyView;
    private readonly TextBox input;
    private readonly TextBlock placeholder;
    private readonly TextBlock status;
    private readonly Button send;
    private readonly CheckBox idleChatter;
    private readonly TextBox idleSecondsBox;
    private readonly CheckBox portalBox;
    private readonly CheckBox hotTopicsBox;
    private readonly TextBox screenSecondsBox;
    private readonly CheckBox screenBox;
    private int shownVersion = -1;
    private bool closingForShutdown;

    private static readonly SolidColorBrush Cream = new(Color.FromRgb(0xFF, 0xFB, 0xF4));
    private static readonly SolidColorBrush Blue = new(Color.FromRgb(0x50, 0x96, 0x98));
    private static readonly SolidColorBrush Orange = new(Color.FromRgb(0xC1, 0x5F, 0x3C));
    private static readonly SolidColorBrush OwnerBubble = new(Color.FromRgb(0xBF, 0xDB, 0xFE));
    private static readonly SolidColorBrush FishBubble = new(Color.FromRgb(0xEA, 0xF2, 0xFF));
    private static readonly SolidColorBrush ClaudeBubble = new(Color.FromRgb(0xFD, 0xEF, 0xE6));

    internal GroupChatInputWindow(GroupChatDirector director)
    {
        this.director = director;
        Title = "群聊 · 鱼鱼和大小姐";
        Width = 430;
        Height = 558;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        FontFamily = new FontFamily("Microsoft YaHei UI");

        var title = new TextBlock
        {
            Text = "群聊 · 鱼鱼 & 大小姐",
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x33, 0x44, 0x55)),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 0, 0)
        };
        idleChatter = new CheckBox
        {
            Content = "让她们自己聊",
            IsChecked = director.Store.IdleChatter,
            FontSize = 12,
            Foreground = Brushes.SlateGray,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 6, 0),
            ToolTip = "没人说话时，两位角色会隔一会儿自己聊几句"
        };
        idleChatter.Click += (_, _) =>
        {
            director.Store.IdleChatter = idleChatter.IsChecked == true;
            director.Store.Save();
            if (director.Store.IdleChatter) director.ResetSchedule(8);
        };
        var close = new Button
        {
            Content = "×", Width = 24, Height = 24, Padding = new Thickness(0), FontSize = 16,
            MinHeight = 0, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
            Foreground = Blue, ToolTip = "收起群聊窗口", Cursor = Cursors.Hand
        };
        close.Click += (_, _) => Hide();
        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(title);
        Grid.SetColumn(idleChatter, 1);
        header.Children.Add(idleChatter);
        Grid.SetColumn(close, 2);
        header.Children.Add(close);

        // 第二行：可调整的设置（聊天频率、跨屏传送门、今日热点）
        var idleLabel = new TextBlock
        {
            Text = "自己聊间隔", FontSize = 11.5, Foreground = Brushes.SlateGray,
            VerticalAlignment = VerticalAlignment.Center
        };
        idleSecondsBox = new TextBox
        {
            Width = 44, Height = 22, FontSize = 12, Padding = new Thickness(4, 1, 4, 1), Margin = new Thickness(4, 0, 2, 0),
            Text = director.Store.IdleSeconds.ToString(),
            Foreground = new SolidColorBrush(Color.FromRgb(0x33, 0x44, 0x55)),
            Background = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xD8, 0xD2, 0xC8)),
            BorderThickness = new Thickness(1),
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = "没人说话时，两位角色隔多少秒自己聊一次（8～3600 秒）"
        };
        void ApplyIdleSeconds()
        {
            if (int.TryParse(idleSecondsBox.Text.Trim(), out int v))
            {
                v = Math.Clamp(v, 8, 3600);
                director.Store.IdleSeconds = v;
                director.Store.Save();
                if (director.Store.IdleChatter) director.ResetSchedule(Math.Min(v, 30));
            }
            idleSecondsBox.Text = director.Store.IdleSeconds.ToString();
        }
        idleSecondsBox.LostFocus += (_, _) => ApplyIdleSeconds();
        idleSecondsBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; ApplyIdleSeconds(); }
            else if (e.Key == Key.Escape) { e.Handled = true; Hide(); }
            else if (e.Key == Key.Space) e.Handled = true; // 避免空格在「让她们自己聊」等控件间触发误操作
        };
        var secLabel = new TextBlock { Text = "秒", FontSize = 11.5, Foreground = Brushes.SlateGray, VerticalAlignment = VerticalAlignment.Center };
        portalBox = new CheckBox
        {
            Content = "跨屏传送门",
            IsChecked = director.Store.PortalEnabled,
            FontSize = 12,
            Foreground = Brushes.SlateGray,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
            ToolTip = "多显示器时，她们会随机走进传送门跑到另一块屏幕"
        };
        portalBox.Click += (_, _) =>
        {
            director.Store.PortalEnabled = portalBox.IsChecked == true;
            director.Store.Save();
        };
        hotTopicsBox = new CheckBox
        {
            Content = "今日热点",
            IsChecked = director.Store.HotTopicsEnabled,
            FontSize = 12,
            Foreground = Brushes.SlateGray,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0),
            ToolTip = "用本机 Edge 无头模式抓取今日热搜（不弹网页），她们聊天时会自然聊起"
        };
        hotTopicsBox.Click += (_, _) =>
        {
            director.Store.HotTopicsEnabled = hotTopicsBox.IsChecked == true;
            director.Store.Save();
        };
        var settingsRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(2, 8, 0, 0)
        };
        settingsRow.Children.Add(idleLabel);
        settingsRow.Children.Add(idleSecondsBox);
        settingsRow.Children.Add(secLabel);
        settingsRow.Children.Add(portalBox);
        settingsRow.Children.Add(hotTopicsBox);

        // 第三行：看屏幕（定时截全屏 + 本机 OCR，让她们知道主人在桌面发呆还是在忙别的）
        var screenLabel = new TextBlock
        {
            Text = "看屏间隔", FontSize = 11.5, Foreground = Brushes.SlateGray,
            VerticalAlignment = VerticalAlignment.Center
        };
        screenSecondsBox = new TextBox
        {
            Width = 44, Height = 22, FontSize = 12, Padding = new Thickness(4, 1, 4, 1), Margin = new Thickness(4, 0, 2, 0),
            Text = director.Store.ScreenIntervalSeconds.ToString(),
            Foreground = new SolidColorBrush(Color.FromRgb(0x33, 0x44, 0x55)),
            Background = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xD8, 0xD2, 0xC8)),
            BorderThickness = new Thickness(1),
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = "每隔多少秒截一次全屏让她们看一眼（20～3600 秒）；截图只存在本机 data/screen-last.png"
        };
        void ApplyScreenSeconds()
        {
            if (int.TryParse(screenSecondsBox.Text.Trim(), out int v))
            {
                v = Math.Clamp(v, 20, 3600);
                director.Store.ScreenIntervalSeconds = v;
                director.Store.Save();
            }
            screenSecondsBox.Text = director.Store.ScreenIntervalSeconds.ToString();
        }
        screenSecondsBox.LostFocus += (_, _) => ApplyScreenSeconds();
        screenSecondsBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; ApplyScreenSeconds(); }
            else if (e.Key == Key.Escape) { e.Handled = true; Hide(); }
            else if (e.Key == Key.Space) e.Handled = true;
        };
        var screenSecLabel = new TextBlock { Text = "秒", FontSize = 11.5, Foreground = Brushes.SlateGray, VerticalAlignment = VerticalAlignment.Center };
        screenBox = new CheckBox
        {
            Content = "看屏幕（截全屏+本地识别）",
            IsChecked = director.Store.ScreenAwarenessEnabled,
            FontSize = 12,
            Foreground = Brushes.SlateGray,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
            ToolTip = "定时截全屏并用 Windows 本地 OCR 识别屏幕文字，她们会据此聊主人在干嘛（例如“主人在桌面发呆吗”）；不联网上传"
        };
        screenBox.Click += (_, _) =>
        {
            director.Store.ScreenAwarenessEnabled = screenBox.IsChecked == true;
            director.Store.Save();
        };
        var screenRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(2, 6, 0, 0)
        };
        screenRow.Children.Add(screenLabel);
        screenRow.Children.Add(screenSecondsBox);
        screenRow.Children.Add(screenSecLabel);
        screenRow.Children.Add(screenBox);

        historyView = new ScrollViewer
        {
            Content = history,
            Height = 300,
            Margin = new Thickness(0, 10, 0, 6),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 4, 0)
        };

        status = new TextBlock
        {
            Text = "输入消息和她们聊天；可以点名 @鱼鱼 或 @大小姐。",
            FontSize = 11,
            Foreground = Brushes.SlateGray,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(2, 0, 2, 4)
        };

        input = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MaxLength = 300,
            Height = 52,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalContentAlignment = VerticalAlignment.Top,
            FontSize = 14,
            Foreground = new SolidColorBrush(Color.FromRgb(0x33, 0x44, 0x55)),
            Background = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xD8, 0xD2, 0xC8)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 6, 8, 4)
        };
        placeholder = new TextBlock
        {
            Text = "和鱼鱼、大小姐说点什么…（Enter 发送，Shift+Enter 换行）",
            Foreground = Brushes.Gray,
            FontSize = 13,
            Margin = new Thickness(10, 8, 8, 0),
            IsHitTestVisible = false,
            TextWrapping = TextWrapping.Wrap
        };
        var editor = new Grid();
        editor.Children.Add(input);
        editor.Children.Add(placeholder);

        send = new Button
        {
            Content = "发送",
            MinWidth = 64,
            Padding = new Thickness(14, 6, 14, 6),
            FontSize = 13,
            Foreground = Brushes.White,
            Background = Orange,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            IsEnabled = false
        };
        send.Click += (_, _) => Send();
        var actions = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        actions.ColumnDefinitions.Add(new ColumnDefinition());
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actions.Children.Add(status);
        Grid.SetColumn(send, 1);
        actions.Children.Add(send);

        var content = new StackPanel();
        content.Children.Add(header);
        content.Children.Add(settingsRow);
        content.Children.Add(screenRow);
        content.Children.Add(historyView);
        content.Children.Add(actions);
        content.Children.Add(editor);
        var frame = new Border
        {
            Background = Cream,
            BorderBrush = Blue,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(12),
            Child = content
        };
        Content = frame;

        input.TextChanged += (_, _) =>
        {
            placeholder.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            send.IsEnabled = !string.IsNullOrWhiteSpace(input.Text);
        };
        input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
            {
                e.Handled = true;
                Send();
            }
        };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Hide(); } };
        director.Changed += OnDirectorChanged;
        director.StatusChanged += OnStatusChanged;
        Closed += (_, _) => { if (closingForShutdown) { director.Changed -= OnDirectorChanged; director.StatusChanged -= OnStatusChanged; } };
        PositionNearCorner();
        Loaded += (_, _) => { input.Focus(); RefreshHistory(); };
    }

    private void PositionNearCorner()
    {
        var area = SystemParameters.WorkArea;
        Left = Math.Max(area.Left + 12, area.Right - Width - 28);
        Top = Math.Max(area.Top + 12, area.Bottom - Height - 14);
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!closingForShutdown) { e.Cancel = true; Hide(); return; }
        base.OnClosing(e);
    }

    private void OnDirectorChanged()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(RefreshHistory); return; }
        RefreshHistory();
    }

    private void OnStatusChanged(string text)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => OnStatusChanged(text)); return; }
        status.Text = string.IsNullOrEmpty(text)
            ? "输入消息和她们聊天；可以点名 @鱼鱼 或 @大小姐。"
            : text;
    }

    private void RefreshHistory()
    {
        if (shownVersion == director.Version) return;
        shownVersion = director.Version;
        history.Children.Clear();
        if (director.Summary.Length > 0)
            history.Children.Add(new TextBlock
            {
                Text = "前文摘要：" + director.Summary,
                FontSize = 11,
                Foreground = Brushes.Gray,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4, 0, 4, 8)
            });
        foreach (var entry in director.History)
        {
            var text = new TextBlock
            {
                Text = entry.Text,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13,
                Foreground = entry.Speaker == GroupChatLimits.User ? Brushes.Black
                    : entry.Speaker == GroupChatLimits.Fish ? new SolidColorBrush(Color.FromRgb(0x2D, 0x55, 0x96))
                    : new SolidColorBrush(Color.FromRgb(0x9A, 0x42, 0x22))
            };
            UIElement block;
            if (entry.Speaker == GroupChatLimits.User)
            {
                block = new Border
                {
                    Child = text,
                    Background = OwnerBubble,
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(10, 4, 10, 4),
                    Margin = new Thickness(52, 4, 0, 4),
                    HorizontalAlignment = HorizontalAlignment.Right
                };
            }
            else
            {
                var panel = new StackPanel();
                panel.Children.Add(new TextBlock
                {
                    Text = GroupChatLimits.DisplayName(entry.Speaker) + (string.IsNullOrEmpty(entry.Time) ? "" : "  " + entry.Time),
                    FontSize = 10.5,
                    Foreground = entry.Speaker == GroupChatLimits.Fish ? Blue : Orange,
                    Margin = new Thickness(4, 0, 0, 1)
                });
                var bubbleBorder = new Border
                {
                    Child = text,
                    Background = entry.Speaker == GroupChatLimits.Fish ? FishBubble : ClaudeBubble,
                    BorderBrush = entry.Speaker == GroupChatLimits.Fish ? new SolidColorBrush(Color.FromArgb(60, 80, 96, 152)) : new SolidColorBrush(Color.FromArgb(70, 193, 95, 60)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(10, 4, 10, 4),
                    HorizontalAlignment = HorizontalAlignment.Left
                };
                panel.Children.Add(bubbleBorder);
                block = new Border { Child = panel, Margin = new Thickness(0, 4, 40, 4), HorizontalAlignment = HorizontalAlignment.Left };
            }
            history.Children.Add(block);
        }
        if (history.Children.Count == 0)
            history.Children.Add(new TextBlock { Text = "还没有聊天记录，先打个招呼吧～", FontSize = 13, Foreground = Brushes.Gray, Margin = new Thickness(4, 8, 0, 0) });
        Dispatcher.BeginInvoke(new Action(() => historyView.ScrollToEnd()), DispatcherPriority.Background);
    }

    private void Send()
    {
        string text = input.Text.Trim();
        if (text.Length == 0) return;
        if (!director.SubmitUserMessage(text)) return;
        input.Clear();
        status.Text = "已发送，等她们回应…";
    }

    internal void ShowInput()
    {
        if (!IsVisible)
        {
            PositionNearCorner();
            Show();
            Activate();
            RefreshHistory();
        }
        else
        {
            Activate();
        }
        input.Focus();
    }

    internal void ShutdownClose()
    {
        closingForShutdown = true;
        director.Changed -= OnDirectorChanged;
        director.StatusChanged -= OnStatusChanged;
        Close();
    }
}
