using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using BigBlueFish.Deployment;

namespace BigBlueFish.Windows;

public partial class MainWindow
{
    private const string BatteryPauseNotice = "主人，当前设置为拔电时暂停鱼鱼的AI功能，可以在设置里调节哦。";

    private void BuildCompanionContextMenu()
    {
        companionContextMenu = new ContextMenu { PlacementTarget = this, Placement = PlacementMode.MousePoint };
        companionContextMenu.Resources.MergedDictionaries.Add(new ResourceDictionary
        { Source = new Uri("/BigBlueFish;component/Companion/CompanionMenuStyles.xaml", UriKind.Relative) });
        companionContextMenu.Style = (Style)companionContextMenu.FindResource(typeof(ContextMenu));
        companionMenuDismissal = new CompanionMenuDismissal(companionContextMenu);
        TextBlock Icon(string glyph) => new()
        {
            Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 16,
            Foreground = new SolidColorBrush(Color.FromRgb(80, 96, 152)),
            VerticalAlignment = VerticalAlignment.Center
        };
        var settings = new MenuItem { Header = "设置" };
        settings.Icon = Icon("\uE713");
        settings.Click += (_, _) => { companionContextMenu.IsOpen = false; OpenCompanionSettings(); };
        var weather = new MenuItem { Header = "天气" };
        weather.Icon = Icon("\uE706");
        weather.Click += async (_, _) => { companionContextMenu.IsOpen = false; await SpeakCompanionWeather(); };
        companionContextMenu.Items.Add(settings);
        var groupChatItem = new MenuItem { Header = "和鱼鱼、大小姐聊天…", Icon = Icon("\uE8BD") };
        groupChatItem.Click += (_, _) => { companionContextMenu.IsOpen = false; OpenGroupChatInput(); };
        companionContextMenu.Items.Add(groupChatItem);
        var claudeToggle = new MenuItem { Header = "隐藏大小姐", Icon = Icon("\uE8A7") };
        claudeToggle.Click += (_, _) => { companionContextMenu.IsOpen = false; ToggleClaudeVisible(); };
        companionContextMenu.Items.Add(claudeToggle);
        var sleep = new MenuItem { Header = "让鱼鱼睡觉", Icon = Icon("\uE708") };
        sleep.Click += (_, _) => { companionContextMenu.IsOpen = false; ManualSleep(!sleeping); };
        companionContextMenu.Opened += (_, _) => sleep.Header = sleeping ? "叫醒鱼鱼" : "让鱼鱼睡觉";
        companionContextMenu.Items.Add(sleep);
        companionContextMenu.Items.Add(weather);
        var test = new MenuItem { Header = "吐字测试" };
        test.Icon = Icon("\uE8F2");
        test.Click += async (_, _) => { companionContextMenu.IsOpen = false; await SpeakCompanionTest(); };
        companionContextMenu.Items.Add(test);
        var hide = new MenuItem { Header = "隐藏桌宠" };
        hide.Icon = Icon("\uE8A7");
        hide.Click += (_, _) => { companionContextMenu.IsOpen = false; HideCompanion(); };
        companionContextMenu.Items.Add(hide);
        companionContextMenu.Opened += (_, _) => { weather.IsEnabled = true; test.IsEnabled = true; claudeToggle.Header = groupStore?.ClaudeVisible == true ? "隐藏大小姐" : "显示大小姐"; };
    }

    private async Task SpeakCompanionWeather()
    {
        if (weatherRequestPending || companionClosed || exitAnimation) return;
        if (preferences.AiPausedOnBattery) { ApplyCompanionPowerPolicy(); ShowCompanionNotice(BatteryPauseNotice, true, true); return; }
        if (hiddenByUser || fullscreenHidden) RestoreCompanion();
        if (await TryManualAgentSpeech(true)) return;
        if (!brain.ModelAvailable) { OpenModelInstaller(); return; }
        if (hiddenByUser || fullscreenHidden) RestoreCompanion();
        if (!preferences.ModelEnabled)
        {
            ShowCompanionNotice("主人，请先在设置里启用本地大模型，再来查看天气吧～", manual: true);
            return;
        }
        if (!brain.CanRunOnCurrentPower)
        {
            ShowCompanionNotice(BatteryPauseNotice, true, true);
            return;
        }
        InvalidateSpeechRequests();
        weatherRequestPending = true;
        long version = speechRequestVersion;
        string regionCode = preferences.WeatherRegionCode;
        try
        {
            ShowCompanionNotice("主人，正在查看" + CompanionRegions.FullName(CompanionRegions.District(regionCode)) + "的天气～", manual: true);
            // Let an in-flight warm-up or utterance finish; automatic speech yields to this request.
            var deadline = DateTime.UtcNow.AddSeconds(100);
            while (brain.Busy && DateTime.UtcNow < deadline && !companionClosed && brain.CanRunOnCurrentPower)
                await Task.Delay(100);
            if (version != speechRequestVersion || companionClosed || !preferences.ModelEnabled || !brain.CanRunOnCurrentPower || regionCode != preferences.WeatherRegionCode)
                return;
            if (brain.Busy) { ShowCompanionNotice("主人，模型暂时还在忙，请稍后再试一下～", manual: true); return; }
            BeginModelSpeech();
            string text;
            try
            {
                text = await brain.GenerateWeather(partial => ShowCompanionPartial(partial, version, true));
            }
            finally
            {
                if (version == speechRequestVersion) EndModelSpeech();
            }
            if (version == speechRequestVersion && !companionClosed && !hiddenByUser && !fullscreenHidden && preferences.ModelEnabled
                && brain.CanRunOnCurrentPower && regionCode == preferences.WeatherRegionCode)
            {
                if (text.Length > 0) { FinishCompanionPartial(text, true); }
                else ShowCompanionNotice("主人，" + brain.Status + "。", manual: true);
            }
        }
        finally
        {
            if (version == speechRequestVersion) {
                weatherRequestPending = false;
                nextSpeech = DateTime.UtcNow.Add(preferences.NextSpeechDelay(companionRandom));
            }
        }
    }

    private async Task SpeakCompanionTest()
    {
        if (companionClosed || exitAnimation) return;
        if (preferences.AiPausedOnBattery) { ApplyCompanionPowerPolicy(); ShowCompanionNotice(BatteryPauseNotice, true, true); return; }
        if (hiddenByUser || fullscreenHidden) RestoreCompanion();
        if (await TryManualAgentSpeech(false)) return;
        if (!preferences.ModelEnabled)
        {
            ShowCompanionNotice("主人，当前设置暂停了模型，请启用模型并确认供电设置后再测试～", manual: true);
            return;
        }
        if (!brain.CanRunOnCurrentPower)
        {
            ShowCompanionNotice(BatteryPauseNotice, true, true);
            return;
        }
        // A test directly enters the same single handler used when the ordinary
        // speech countdown reaches zero.
        speechForegroundOverride = CompanionNative.ResolveSpeechForeground(CompanionNative.GetForegroundWindow(), lastExternalForeground);
        await GenerateLocalSpeechAsync(true);
    }

    private async Task<bool> TryManualAgentSpeech(bool weather)
    {
#if COMPANION_SAFE
        await Task.CompletedTask; return false;
#else
        if (!AgentDailyActive) return false;
        DiagnosticLog.Write(DiagnosticEvent.SpeechRequested, kind: weather ? "weather" : "test", state: "agent");
        try
        {
            if (weather) { weatherRequestPending = true; BeginModelSpeech(); }
            else ShowCompanionNotice("主人，正在请 Agent 回应这次吐字测试～", true, true);
            string context = weather ? await brain.GetWeatherContext(System.Threading.CancellationToken.None) : "";
            if (companionClosed || exitAnimation) return true;
            bool accepted = agent?.ManualSpeech(weather, context) == true;
            DiagnosticLog.Write(DiagnosticEvent.AgentMaterials, kind: weather ? "weather" : "test", state: accepted ? "success" : "blocked");
            if (!accepted && !weather) ShowCompanionNotice("主人，Agent 请求尚未就绪或队列已满，请查看连接状态后重试～", true, true);
        }
        catch (Exception error) { DiagnosticLog.Write(DiagnosticEvent.AgentFailed, kind: weather ? "weather" : "test", error: error); if (!weather) ShowCompanionNotice("主人，" + error.Message, true, true); }
        finally { if (weather) { weatherRequestPending = false; if (agent?.AwaitingSpeech != true) EndModelSpeech(); } }
        return true;
#endif
    }

    private void AddCompanionRegionSelectors(Panel panel)
    {
        panel.Children.Add(new TextBlock { Text = "天气地点", Margin = new Thickness(0, 10, 0, 4) });
        var autoRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        var autoBox = new System.Windows.Controls.CheckBox
        {
            Content = "启动时自动定位天气（IP 粗略定位）",
            IsChecked = preferences.WeatherAutoLocate,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        };
        autoBox.Click += (_, _) =>
        {
            preferences.WeatherAutoLocate = autoBox.IsChecked == true;
            SaveCompanion();
            if (preferences.WeatherAutoLocate) _ = AutoLocateWeatherAsync(true);
            UpdateWeatherGeoLabel();
        };
        var relocate = ModernUI.Button("立即自动定位", () => { _ = AutoLocateWeatherAsync(true); });
        relocate.MinHeight = 26;
        relocate.Padding = new Thickness(10, 2, 10, 2);
        relocate.FontSize = 12;
        autoRow.Children.Add(autoBox);
        autoRow.Children.Add(relocate);
        panel.Children.Add(autoRow);
        weatherGeoStatusLabel = new TextBlock
        {
            Text = weatherGeoStatus.Length > 0 ? weatherGeoStatus : (preferences.WeatherAutoLocate ? "自动定位已开启（IP 粗略定位，仅用于天气）" : "自动定位已关闭，使用下面手动选择的地点"),
            FontSize = 11.5,
            Foreground = weatherGeoFailed ? Brushes.Firebrick : Brushes.SlateGray,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6)
        };
        panel.Children.Add(weatherGeoStatusLabel);
        var grid = new Grid();
        for (int i = 0; i < 3; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        (ComboBox Combo, TextBlock Caption, StackPanel Column) Selector(string name, string caption, int column)
        {
            var columnPanel = new StackPanel { Margin = new Thickness(column == 0 ? 0 : 6, 0, 0, 0) };
            var label = new TextBlock { Text = caption, FontSize = 12, Margin = new Thickness(0, 0, 0, 4) };
            columnPanel.Children.Add(label);
            var combo = new ComboBox { Name = name, DisplayMemberPath = "Name", SelectedValuePath = "Code", MinHeight = 30 };
            System.Windows.Automation.AutomationProperties.SetName(combo, caption);
            columnPanel.Children.Add(combo);
            Grid.SetColumn(columnPanel, column);
            grid.Children.Add(columnPanel);
            return (combo, label, columnPanel);
        }
        var countrySelector = Selector("WeatherCountry", "国家", 0);
        var country = countrySelector.Combo;
        Grid.SetColumnSpan(countrySelector.Column, 3);
        countrySelector.Column.Margin = new Thickness(0, 0, 0, 8);
        var levels = new[]
        {
            Selector("WeatherProvince", "省 / 自治区 / 直辖市", 0),
            Selector("WeatherCity", "市 / 州", 1),
            Selector("WeatherDistrict", "县 / 区", 2),
        };
        foreach (var level in levels) Grid.SetRow(level.Column, 1);
        bool changing = false;
        CompanionCountry current = CompanionRegions.China;
        void Configure(CompanionCountry target)
        {
            current = target;
            for (int i = 0; i < levels.Length; i++)
            {
                var visible = i <= target.LeafLevel;
                levels[i].Column.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                levels[i].Caption.Text = visible ? target.Captions[i] : "";
                System.Windows.Automation.AutomationProperties.SetName(levels[i].Combo, levels[i].Caption.Text);
            }
            // The leaf column absorbs the space of hidden levels.
            for (int i = 0; i < 3; i++) grid.ColumnDefinitions[i].Width = new GridLength(i <= target.LeafLevel ? 1 : 0, GridUnitType.Star);
        }
        // Fill level `from` and below; keep the matching chain entry when present, else the first item.
        void Fill(int from, string parentCode, CompanionRegion[] keep)
        {
            for (int i = from; i <= current.LeafLevel; i++)
            {
                var items = CompanionRegions.Children(parentCode);
                levels[i].Combo.ItemsSource = items;
                var index = Array.FindIndex(items, x => i < keep.Length && x.Code == keep[i].Code);
                levels[i].Combo.SelectedIndex = items.Length == 0 ? -1 : Math.Max(0, index);
                if (levels[i].Combo.SelectedItem is not CompanionRegion chosen) break;
                parentCode = chosen.Code;
            }
            for (int i = current.LeafLevel + 1; i < levels.Length; i++) levels[i].Combo.ItemsSource = Array.Empty<CompanionRegion>();
        }
        void SaveRegion()
        {
            if (levels[current.LeafLevel].Combo.SelectedItem is not CompanionRegion region) return;
            if (preferences.WeatherRegionCode != region.Code) InvalidateSpeechRequests();
            preferences.WeatherRegionCode = region.Code;
            preferences.WeatherAutoLocate = false;
            brain.WeatherRegionCode = region.Code;
            SaveCompanion();
            weatherGeoStatus = "已手动选择：" + CompanionRegions.FullName(region) + "（自动定位已关闭）";
            weatherGeoFailed = false;
            UpdateWeatherGeoLabel();
        }
        var selected = CompanionRegions.District(preferences.WeatherRegionCode);
        country.ItemsSource = CompanionRegions.Countries;
        country.SelectedItem = CompanionRegions.Country(selected);
        Configure(CompanionRegions.Country(selected));
        Fill(0, current.Root, CompanionRegions.Chain(selected));
        country.SelectionChanged += (_, _) =>
        {
            if (changing || country.SelectedItem is not CompanionCountry target || target == current) return;
            changing = true;
            Configure(target);
            Fill(0, target.Root, target == CompanionRegions.China ? CompanionRegions.Chain(CompanionRegions.District(CompanionRegions.DefaultCode)) : []);
            changing = false;
            SaveRegion();
        };
        for (int level = 0; level < levels.Length; level++)
        {
            var at = level;
            levels[at].Combo.SelectionChanged += (_, _) =>
            {
                if (changing || levels[at].Combo.SelectedItem is not CompanionRegion region) return;
                changing = true;
                if (at < current.LeafLevel) Fill(at + 1, region.Code, []);
                changing = false;
                SaveRegion();
            };
        }
        panel.Children.Add(grid);
        panel.Children.Add(new TextBlock { Text = "天气来自 Open-Meteo（Weather data by Open-Meteo.com），按所选地点中心附近估算；美国地点使用华氏度和英里/小时。海外城市数据来自 GeoNames（CC BY 4.0）。", FontSize = 11,
            Foreground = System.Windows.Media.Brushes.SlateGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 4) });
    }
}
