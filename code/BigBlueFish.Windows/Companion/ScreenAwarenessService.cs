using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace BigBlueFish.Windows;

internal sealed record ScreenObservation(string Foreground, string Body, bool IsDesktop, int WordCount, int Width, int Height, double ElapsedMs);

/// <summary>
/// 群聊“看屏幕”：按间隔截取前台窗口所在显示器的整屏画面（原生分辨率，最多 2560px），用本机 Windows OCR（离线）识别屏幕文字，
/// 并把“主人在桌面 / 前台是什么应用、屏幕上大致是什么内容”压缩成一段简短观察交给聊天提示词。
/// 截图只写在本机 data/screen-last.png，不上传任何服务器；OCR 不可用时退回只读前台窗口标题。
/// </summary>
internal sealed class ScreenAwarenessService
{
    private readonly string screenshotPath;
    private readonly SemaphoreSlim gate = new(1, 1);
    private DateTime lastUtc = DateTime.MinValue;
    private DateTime lastAttemptUtc = DateTime.MinValue;

    internal ScreenObservation? Snapshot { get; private set; }
    internal string? LastError { get; private set; }
    internal string UpdatedText { get; private set; } = "";
    internal bool IsObserving { get; private set; }
    internal bool OnDesktop => Snapshot?.IsDesktop == true;

    internal ScreenAwarenessService(string screenshotPath)
    {
        this.screenshotPath = screenshotPath;
    }

    /// <summary>超过 intervalSeconds 才重新截屏；内部节流避免每 tick 都抓。</summary>
    internal async Task RefreshIfStaleAsync(int intervalSeconds, CancellationToken token = default)
    {
        if (IsObserving) return;
        int interval = Math.Clamp(intervalSeconds, 15, 3600);
        if (Snapshot != null && DateTime.UtcNow - lastUtc < TimeSpan.FromSeconds(interval)) return;
        if (DateTime.UtcNow - lastAttemptUtc < TimeSpan.FromSeconds(Math.Max(10, interval / 4))) return;
        await ObserveAsync(token);
    }

    internal Task<bool> ForceObserveAsync(CancellationToken token = default) => ObserveAsync(token);

    private async Task<bool> ObserveAsync(CancellationToken token)
    {
        if (!await gate.WaitAsync(0, token).ConfigureAwait(false)) return Snapshot != null;
        lastAttemptUtc = DateTime.UtcNow;
        IsObserving = true;
        try
        {
            IntPtr fg = CompanionNative.GetForegroundWindow();
            bool desktop = fg == IntPtr.Zero || CompanionNative.IsDesktopWindow(fg);
            CompanionWindowImage? image;
            try { image = await Task.Run(() => CompanionScreenCapture.CaptureMonitor(fg, 2560), token).ConfigureAwait(false); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { LastError = "截屏失败：" + e.Message; return false; }
            if (image == null || string.IsNullOrEmpty(image.DataUrl)) { LastError = "截屏失败（可能处于锁屏或安全桌面）"; return false; }
            try { image.SaveJpeg(screenshotPath); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }

            string fallbackForeground = desktop ? "Windows 桌面" : CompanionNative.ForegroundContext(fg);
            string fallbackBody = desktop ? "主人在桌面，没有打开任何应用窗口，画面只有壁纸和桌面图标。" : "";
            ScreenObservation observation;
#if COMPANION_OCR
            string identity = desktop ? "当前画面：Windows 桌面（没有打开的应用窗口）" : CompanionNative.ForegroundIdentity(fg);
            try
            {
                var snap = await CompanionOcr.RecognizeAsync(image, identity, 0, token, desktop).ConfigureAwait(false);
                string body = snap.Context ?? "";
                int idx = body.IndexOf("当前前台窗口的屏幕文字", StringComparison.Ordinal);
                string head = idx > 0 ? body[..idx] : (idx == 0 ? "" : body);
                string text = idx >= 0 ? body[idx..] : "";
                head = Regex.Replace(head, @"\s*\n\s*", "；").Trim('；', ' ', '\n');
                head = head.Replace("前台辅助信息（以屏幕文字为主要依据）：；", "").Replace("；进程：", " 进程：").Replace("；标题：", " 标题：");
                text = Regex.Replace(text, @"【(画面上部|画面左侧|画面主体|画面右侧|画面底部)】", " ");
                text = Regex.Replace(text, @"当前前台窗口的屏幕文字（按区域分别从上到下排列）：", " ");
                text = Regex.Replace(text, @"\s+", " ").Trim();
                if (head.Length == 0) head = fallbackForeground;
                if (text.Length == 0 && !desktop) text = "（没有识别到文字）";
                observation = new ScreenObservation(head, text, desktop, snap.WordCount, image.Width, image.Height,
                    snap.CaptureMilliseconds + snap.RecognizeMilliseconds);
                LastError = null;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // OCR 语言包缺失等：退回只读前台窗口信息，仍保留“在不在桌面”的判断。
                LastError = e.Message;
                observation = new ScreenObservation(fallbackForeground, fallbackBody, desktop, 0, image.Width, image.Height, 0);
            }
#else
            observation = new ScreenObservation(fallbackForeground, fallbackBody, desktop, 0, image.Width, image.Height, 0);
#endif
            Snapshot = observation;
            lastUtc = DateTime.UtcNow;
            UpdatedText = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            return true;
        }
        catch (OperationCanceledException) { return Snapshot != null; }
        finally
        {
            IsObserving = false;
            gate.Release();
        }
    }

    /// <summary>给模型看的紧凑【主人当前屏幕】片段；还没截过屏时返回空串。</summary>
    internal string BuildPromptBlock(int maxChars = 420)
    {
        var snap = Snapshot;
        if (snap == null) return "";
        if (snap.IsDesktop)
            return "【主人当前屏幕（" + UpdatedText + "，整屏截图）】\n主人现在停在桌面：前台没有打开任何应用窗口，画面只有壁纸和桌面图标，看起来像在对着桌面发呆/摸鱼。可以半开玩笑地问一句“主人在桌面发呆吗？”或者“主人又在桌面摸鱼啦？”。\n";

        string body = snap.Body;
        if (body.Length > maxChars) body = body[..maxChars] + "…";
        return "【主人当前屏幕（" + UpdatedText + "，整屏截图 + 本机文字识别，可能混有桌宠自己的气泡，请忽略）】\n前台：" + snap.Foreground + "\n屏幕文字：" + body + "\n";
    }

    internal string DebugSummary()
    {
        var snap = Snapshot;
        if (snap == null) return LastError ?? "尚未观察";
        if (snap.IsDesktop) return "desktop | " + snap.Foreground;
        string text = snap.Foreground + " | " + snap.Body;
        return text.Length > 240 ? text[..240] + "…" : text;
    }
}
