using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BigBlueFish.Windows;

public partial class MainWindow
{
    private bool geoLocating;
    private string weatherGeoStatus = "";
    private TextBlock? weatherGeoStatusLabel;
    private bool weatherGeoFailed;

    /// <summary>用公网 IP 粗略定位并更新天气区县。force=true 时即使已手动关闭自动定位也更新一次。</summary>
    private async Task AutoLocateWeatherAsync(bool force = false)
    {
        if (geoLocating || companionClosed || exitAnimation) return;
        if (!force && !preferences.WeatherAutoLocate) return;
        geoLocating = true;
        weatherGeoStatus = "正在自动定位天气地点…";
        weatherGeoFailed = false;
        UpdateWeatherGeoLabel();
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var fix = await CompanionGeoLocator.LocateAsync(cts.Token);
            if (fix == null) { weatherGeoFailed = true; weatherGeoStatus = "自动定位失败：无法连接定位服务，可手动选择天气地点。"; return; }
            var region = CompanionGeoLocator.Nearest(fix);
            if (region == null)
            {
                weatherGeoFailed = true;
                weatherGeoStatus = "自动定位结果偏差过大（" + fix.Region + " " + fix.City + "），请手动选择天气地点。";
                return;
            }
            if (preferences.WeatherAutoLocate || force)
            {
                if (preferences.WeatherRegionCode != region.Code) InvalidateSpeechRequests();
                preferences.WeatherRegionCode = region.Code;
                brain.WeatherRegionCode = region.Code;
                SaveCompanion();
            }
            weatherGeoStatus = "自动定位：" + CompanionRegions.FullName(region) + "（IP 粗定位，可在下方手动修改）";
        }
        catch (OperationCanceledException)
        {
            weatherGeoFailed = true;
            weatherGeoStatus = "自动定位超时，请检查网络或手动选择天气地点。";
        }
        catch (Exception e)
        {
            weatherGeoFailed = true;
            weatherGeoStatus = "自动定位失败：" + e.Message + "，可手动选择天气地点。";
        }
        finally
        {
            geoLocating = false;
            UpdateWeatherGeoLabel();
        }
    }

    private void UpdateWeatherGeoLabel()
    {
        if (weatherGeoStatusLabel == null) return;
        var label = weatherGeoStatusLabel;
        void Apply()
        {
            label.Text = weatherGeoStatus.Length > 0
                ? weatherGeoStatus
                : (preferences.WeatherAutoLocate ? "自动定位已开启（IP 粗略定位，仅用于天气）" : "自动定位已关闭，使用下面手动选择的地点");
            label.Foreground = weatherGeoFailed ? Brushes.Firebrick : Brushes.SlateGray;
        }
        if (!Dispatcher.CheckAccess()) Dispatcher.BeginInvoke(Apply); else Apply();
    }
}
