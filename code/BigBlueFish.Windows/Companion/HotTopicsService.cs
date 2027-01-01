using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace BigBlueFish.Windows;

internal sealed class HotTopicItem
{
    public string Title { get; set; } = "";
    public string Desc { get; set; } = "";
}

internal sealed class HotTopicsSnapshot
{
    public string Updated { get; set; } = "";
    public string Source { get; set; } = "";
    public List<HotTopicItem> Items { get; set; } = new();
}

/// <summary>
/// 今日热点：调用本机已安装的 Edge（--headless=new --dump-dom，不弹窗、不打开可见网页），
/// 抓取百度热搜榜的标题和简介，缓存到 hot-topics.json（默认 20 分钟刷新），供群聊空闲时自然聊起。
/// 找不到 Edge 或抓取失败时静默降级：LastError 记录原因，不影响聊天。
/// </summary>
internal sealed class HotTopicsService
{
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(20);
    private const string SourceUrl = "https://top.baidu.com/board?tab=realtime";
    private const string BoardApi = "https://top.baidu.com/api/board?platform=pc&sa=pcindex_entry";
    private const string SourceName = "百度热搜";
    private const int MaxItems = 12;
    private static readonly System.Net.Http.HttpClient Http = CreateHttp();
    private int rotation;

    private static System.Net.Http.HttpClient CreateHttp()
    {
        var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/125 Safari/537.36");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/json,text/plain,*/*");
        return http;
    }

    private readonly string cachePath;
    private readonly string profileDir;
    private HotTopicsSnapshot? snapshot;
    private DateTime snapshotUtc = DateTime.MinValue;
    private DateTime lastAttemptUtc = DateTime.MinValue;
    private int refreshing;
    private static readonly Regex TitleRx = new(@"data-rank-title-text=""1""[^>]*>([^<]{2,60})</span>", RegexOptions.Compiled);
    private static readonly Regex TitleRx2 = new(@"<span[^>]*class=""[^""]*title-text[^""]*""[^>]*>([^<]{2,60})</span>", RegexOptions.Compiled);
    private static readonly Regex DescRx = new(@"data-rank-desc=""\d+""[^>]*>([^<]{0,160})</span>", RegexOptions.Compiled);

    internal string? LastError { get; private set; }
    internal string LastSource => snapshot?.Source ?? "";

    internal HotTopicsService(string cachePath, string profileDir)
    {
        this.cachePath = cachePath;
        this.profileDir = profileDir;
        LoadCache();
    }

    private void LoadCache()
    {
        try
        {
            if (!File.Exists(cachePath)) return;
            var s = JsonSerializer.Deserialize<HotTopicsSnapshot>(File.ReadAllText(cachePath));
            if (s?.Items == null || s.Items.Count == 0) return;
            s.Items = s.Items.Where(x => !SkipRx.IsMatch(x.Title ?? "")).ToList();
            if (s.Items.Count == 0) return;
            snapshot = s;
            if (DateTime.TryParse(s.Updated, out var t)) snapshotUtc = t.ToUniversalTime();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
    }

    internal bool IsFresh => snapshot != null && snapshot.Items.Count > 0 && DateTime.UtcNow - snapshotUtc < Ttl;

    internal IReadOnlyList<HotTopicItem> Current => snapshot?.Items ?? (IReadOnlyList<HotTopicItem>)Array.Empty<HotTopicItem>();

    internal string UpdatedText => snapshot?.Updated ?? "";
    internal string StatusText => !string.IsNullOrEmpty(LastError)
        ? "热点获取失败：" + LastError + (snapshot != null && snapshot.Items.Count > 0 ? "（沿用 " + snapshot.Updated + " 的缓存）" : "")
        : IsFresh ? $"{LastSource} {snapshot!.Items.Count} 条 · {UpdatedText} 更新" : "热点尚未获取";

    /// <summary>轮换给模型看的热点条目（一次 4 条），让“换一组”真的换内容。</summary>
    internal void Rotate() => rotation++;
    internal int Rotation => rotation;
    internal int TotalCount => Current.Count;

    /// <summary>超过 20 分钟才重新抓；同一时间只允许一个抓取任务。</summary>
    internal async Task RefreshIfStaleAsync()
    {
        if (IsFresh) return;
        if (DateTime.UtcNow - lastAttemptUtc < TimeSpan.FromMinutes(3)) return;
        await RefreshCoreAsync();
    }

    /// <summary>忽略缓存立即抓一次（测试 / 手动刷新用）。</summary>
    internal async Task<bool> ForceRefreshAsync()
    {
        await RefreshCoreAsync();
        return snapshot != null && snapshot.Items.Count > 0;
    }

    private async Task RefreshCoreAsync()
    {
        if (Interlocked.CompareExchange(ref refreshing, 1, 0) != 0) return;
        lastAttemptUtc = DateTime.UtcNow;
        try
        {
            // 快速路径：直接请求百度热搜 JSON 接口（约 1 秒）；失败再用 Edge 无头抓 HTML（超时 18 秒）。
            var items = await FetchBoardApiAsync();
            string source = SourceName + " · 接口";
            if (items.Count == 0)
            {
                string? edge = FindEdge();
                if (edge == null) { LastError = "接口未取到条目，且未找到 Edge"; return; }
                string? html = await DumpDomAsync(edge, SourceUrl, TimeSpan.FromSeconds(18));
                if (!string.IsNullOrEmpty(html)) items = ParseBaidu(html);
                source = SourceName + " · 网页";
            }
            if (items.Count == 0) { LastError = "没有解析到热搜条目"; return; }
            snapshot = new HotTopicsSnapshot { Updated = DateTime.Now.ToString("yyyy-MM-dd HH:mm"), Source = source, Items = items };
            snapshotUtc = DateTime.UtcNow;
            LastError = null;
            try { File.WriteAllText(cachePath, JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException or System.Net.Http.HttpRequestException or TaskCanceledException or JsonException)
        {
            LastError = e.Message;
        }
        finally { Interlocked.Exchange(ref refreshing, 0); }
    }

    private static async Task<List<HotTopicItem>> FetchBoardApiAsync()
    {
        var items = new List<HotTopicItem>();
        try
        {
            using var response = await Http.GetAsync(BoardApi);
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            if (!doc.RootElement.TryGetProperty("data", out var data) || !data.TryGetProperty("cards", out var cards) || cards.ValueKind != JsonValueKind.Array)
                return items;
            var seen = new HashSet<string>();
            foreach (var card in cards.EnumerateArray())
            {
                if (!card.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array) continue;
                foreach (var entry in content.EnumerateArray())
                {
                    if (items.Count >= MaxItems) return items;
                    string title = entry.TryGetProperty("word", out var w) ? (w.GetString() ?? "") : "";
                    if (string.IsNullOrWhiteSpace(title) && entry.TryGetProperty("query", out var q)) title = q.GetString() ?? "";
                    title = title.Trim();
                    if (title.Length < 2 || !seen.Add(title)) continue;
                    if (SkipRx.IsMatch(title)) continue;
                    string desc = entry.TryGetProperty("desc", out var d) ? CleanDesc(d.GetString() ?? "") : "";
                    if (SkipRx.IsMatch(desc)) desc = "";
                    items.Add(new HotTopicItem { Title = title, Desc = desc });
                }
            }
        }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException or JsonException) { }
        return items;
    }

    internal static string? FindEdge()
    {
        var candidates = new List<string>();
        void Add(string? p) { if (!string.IsNullOrWhiteSpace(p) && !candidates.Contains(p)) candidates.Add(p); }
        try
        {
            foreach (var root in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe" })
            {
                using var hklm = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(root);
                Add(hklm?.GetValue(null) as string);
                using var hkcu = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(root);
                Add(hkcu?.GetValue(null) as string);
            }
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        Add(Path.Combine(pf86, "Microsoft", "Edge", "Application", "msedge.exe"));
        Add(Path.Combine(pf, "Microsoft", "Edge", "Application", "msedge.exe"));
        Add(Path.Combine(local, "Microsoft", "Edge", "Application", "msedge.exe"));
        return candidates.FirstOrDefault(File.Exists);
    }

    private async Task<string?> DumpDomAsync(string edge, string url, TimeSpan timeout)
    {
        try { Directory.CreateDirectory(profileDir); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        var psi = new ProcessStartInfo(edge)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var a in new[]
        {
            "--headless=new", "--disable-gpu", "--no-first-run", "--no-default-browser-check",
            "--disable-extensions", "--disable-background-networking", "--mute-audio", "--hide-scrollbars",
            "--user-data-dir=" + profileDir, "--virtual-time-budget=6000", "--dump-dom", url
        }) psi.ArgumentList.Add(a);
        using var process = new Process { StartInfo = psi };
        try { if (!process.Start()) return null; }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return null; }
        _ = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEndAsync();
        using var cts = new CancellationTokenSource(timeout);
        try { await process.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            return null;
        }
        try { return await output.WaitAsync(timeout); }
        catch (TimeoutException) { return null; }
    }

    private static readonly Regex SkipRx = new(
        @"习近平|总书记|党中央|国务院|贺词|共产党|纪委|反腐|巡视|两会|政协|人大|台湾|香港|澳门|新疆|西藏|军演|国防部|外交部|制裁|俄乌|乌克兰|战事|袭击|恐袭|遇难|死亡|遗体|坠机|地震|火灾|凶杀|警方通报|间谍",
        RegexOptions.Compiled);

    private static List<HotTopicItem> ParseBaidu(string html)
    {
        var items = new List<HotTopicItem>();
        var seen = new HashSet<string>();
        var titles = TitleRx.Matches(html);
        if (titles.Count == 0) titles = TitleRx2.Matches(html);
        var descs = DescRx.Matches(html);
        foreach (Match m in titles)
        {
            string title = WebUtility.HtmlDecode(m.Groups[1].Value).Trim();
            if (title.Length < 2 || !seen.Add(title)) continue;
            if (SkipRx.IsMatch(title)) continue; // 时政/灾祸/军事类条目直接跳过，桌宠只聊轻松话题
            // find the nearest description after this title (baidu emits one desc per row)
            string desc = "";
            foreach (Match d in descs)
            {
                if (d.Index > m.Index && d.Index - m.Index < 4000) { desc = CleanDesc(WebUtility.HtmlDecode(d.Groups[1].Value)); break; }
            }
            if (SkipRx.IsMatch(desc)) desc = "";
            items.Add(new HotTopicItem { Title = title, Desc = desc });
            if (items.Count >= MaxItems) break;
        }
        return items;
    }

    private static string CleanDesc(string s)
    {
        s = Regex.Replace(s, @"\s+", " ").Trim();
        if (s.Contains("点击查看详情") || s.Length < 4) return "";
        if (s.Length > 70) s = s[..68] + "…";
        return s;
    }

    /// <summary>给模型看的【今日热点】片段；没有热点时返回空串。</summary>
    internal string BuildPromptBlock(int maxItems = 4)
    {
        var list = Current;
        if (list.Count == 0) return "";
        var sb = new StringBuilder();
        sb.Append("【今日热点（").Append(snapshot?.Updated ?? "").Append(" 热搜，闲聊可引用）】\n");
        int start = list.Count > 0 ? ((rotation * maxItems) % list.Count + list.Count) % list.Count : 0;
        int i = 1;
        for (int n = 0; n < list.Count && n < maxItems; n++)
        {
            var item = list[(start + n) % list.Count];
            sb.Append(i++).Append(". ").Append(item.Title);
            if (!string.IsNullOrEmpty(item.Desc)) sb.Append("：").Append(item.Desc.Length > 40 ? item.Desc[..40] + "…" : item.Desc);
            sb.Append('\n');
        }
        return sb.ToString().TrimEnd('\n');
    }
}
