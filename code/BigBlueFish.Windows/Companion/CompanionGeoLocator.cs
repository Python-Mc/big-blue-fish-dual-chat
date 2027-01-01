using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BigBlueFish.Windows;

internal sealed record CompanionGeoFix(double Latitude, double Longitude, string CountryCode, string City, string Region);

/// <summary>用公网 IP 做粗略天气定位（不申请系统定位权限）：优先 ipwho.is，失败换 api.ip.sb / ipinfo.io，再映射到内置区县中心。</summary>
internal static class CompanionGeoLocator
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };

    internal static async Task<CompanionGeoFix?> LocateAsync(CancellationToken token)
    {
        var fix = await FromIpWho(token) ?? await FromIpSb(token) ?? await FromIpInfo(token);
        return fix;
    }

    private static async Task<CompanionGeoFix?> FromIpWho(CancellationToken token)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://ipwho.is/");
            request.Headers.UserAgent.ParseAdd("BigBlueFish/1.2.2");
            using var response = await Http.SendAsync(request, token);
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
            var root = doc.RootElement;
            if (root.TryGetProperty("success", out var ok) && ok.ValueKind == JsonValueKind.False) return null;
            double lat = root.GetProperty("latitude").GetDouble();
            double lon = root.GetProperty("longitude").GetDouble();
            string country = root.TryGetProperty("country_code", out var cc) ? cc.GetString() ?? "" : "";
            string city = root.TryGetProperty("city", out var c) ? c.GetString() ?? "" : "";
            string region = root.TryGetProperty("region", out var r) ? r.GetString() ?? "" : "";
            return new CompanionGeoFix(lat, lon, country, city, region);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException or InvalidOperationException or KeyNotFoundException) { return null; }
    }

    private static async Task<CompanionGeoFix?> FromIpSb(CancellationToken token)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.ip.sb/geoip");
            request.Headers.UserAgent.ParseAdd("BigBlueFish/1.2.2");
            using var response = await Http.SendAsync(request, token);
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
            var root = doc.RootElement;
            return new CompanionGeoFix(root.GetProperty("latitude").GetDouble(), root.GetProperty("longitude").GetDouble(),
                root.TryGetProperty("country_code", out var cc) ? cc.GetString() ?? "" : "",
                root.TryGetProperty("city", out var c) ? c.GetString() ?? "" : "",
                root.TryGetProperty("region", out var r) ? r.GetString() ?? "" : "");
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException or InvalidOperationException or KeyNotFoundException) { return null; }
    }

    private static async Task<CompanionGeoFix?> FromIpInfo(CancellationToken token)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://ipinfo.io/json");
            request.Headers.UserAgent.ParseAdd("BigBlueFish/1.2.2");
            using var response = await Http.SendAsync(request, token);
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
            var root = doc.RootElement;
            string loc = root.TryGetProperty("loc", out var l) ? l.GetString() ?? "" : "";
            var parts = loc.Split(',');
            if (parts.Length != 2 || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double lat)
                || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double lon)) return null;
            return new CompanionGeoFix(lat, lon,
                root.TryGetProperty("country", out var cc) ? cc.GetString() ?? "" : "",
                root.TryGetProperty("city", out var c) ? c.GetString() ?? "" : "",
                root.TryGetProperty("region", out var r) ? r.GetString() ?? "" : "");
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException or InvalidOperationException or KeyNotFoundException) { return null; }
    }

    /// <summary>把经纬度映射到最近的区县/县级市中心，并优先在同国家内匹配。</summary>
    internal static CompanionRegion? Nearest(CompanionGeoFix fix)
    {
        var leaves = CompanionRegions.All.Where(r => r.Latitude.HasValue && r.Longitude.HasValue
            && r.Level == CompanionRegions.Country(r).LeafLevel).ToArray();
        if (leaves.Length == 0) return null;
        var sameCountry = leaves.Where(r => CompanionRegions.Country(r).Code.Equals(fix.CountryCode, StringComparison.OrdinalIgnoreCase)).ToArray();
        var pool = sameCountry.Length > 0 ? sameCountry : leaves;
        CompanionRegion? best = null;
        double bestD = double.MaxValue;
        double latRad = fix.Latitude * Math.PI / 180.0;
        foreach (var r in pool)
        {
            double dLat = r.Latitude!.Value - fix.Latitude;
            double dLon = (r.Longitude!.Value - fix.Longitude) * Math.Cos(latRad);
            double d = dLat * dLat + dLon * dLon;
            if (d < bestD) { bestD = d; best = r; }
        }
        // 距离超过约 4 个纬度（~440km）说明 IP 库偏差太大，不如让用户手动选。
        if (best != null && Math.Sqrt(bestD) > 4.0) return null;
        return best;
    }
}

