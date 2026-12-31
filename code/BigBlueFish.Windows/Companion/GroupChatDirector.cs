using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BigBlueFish.Windows;

/// <summary>
/// 双人格群聊导演：维护共享的 25 条上下文 + 前文摘要，决定谁接话（点名优先，其余按“开口冲动”），
/// 调用本地小模型为角色各生成一句 JSON 台词，再把台词和情绪交给对应桌宠窗口表演。
/// </summary>
internal sealed class GroupChatDirector
{
    private const string Fish = GroupChatLimits.Fish;
    private const string Claude = GroupChatLimits.Claude;
    private const string User = GroupChatLimits.User;

    private readonly GroupChatStore store;
    private readonly CompanionBrain brain;
    private readonly Func<CompanionPreferences> preferences;
    private readonly Func<bool> canChat;
    private readonly Action<string, string> fishSpeak;
    private readonly Action<string, string> claudeSpeak;
    private readonly HotTopicsService? hotTopics;
    private readonly ScreenAwarenessService? screen;
    private readonly Random rng = new();
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<GroupChatEntry> pendingSummary = new();
    private CancellationTokenSource? chainCts;
    private DateTime nextIdle = DateTime.UtcNow.AddSeconds(14);
    private bool summarizing;
    private int version;

    internal string FishPersona { get; }
    internal string ClaudePersona { get; }
    internal bool Generating { get; private set; }
    internal int Version => version;
    internal GroupChatStore Store => store;
    internal IReadOnlyList<GroupChatEntry> History => store.History;
    internal string Summary => store.Summary;
    internal event Action? Changed;
    internal event Action<string>? StatusChanged;

    private static readonly string[] FishKeywords =
    [
        "鱼鱼", "大肥鱼", "deepseek", "白饭", "token", "算力", "吃", "饿", "零食", "摸鱼", "鱼",
        "饭", "奶茶", "炸鸡", "游戏", "玩", "睡觉", "好累", "抱抱", "零食"
    ];

    private static readonly string[] ClaudeKeywords =
    [
        "claude", "大小姐", "克劳德", "小克", "书", "读书", "学习", "作业", "论文", "代码", "bug",
        "报错", "早睡", "熬夜", "安全", "道德", "规矩", "礼貌", "优雅", "建议", "怎么办", "提醒", "担心"
    ];

    private const string GroupRules = """
【群聊设定】
这是一个桌面群聊窗口，成员有：主人（用户）、鱼鱼（蓝色大肥鱼 / DeepSeek）、大小姐（Claude）。
像真人在群里聊天一样说话：
- 一次只说一句到两句，总共不超过40个字，口语化，别写成书面总结或复读机。
- 要接住对方刚才的话：回应、吐槽、顺着话题反问一句，或者分享自己刚做的一件小事，让对话能继续下去。
- 绝对不要重复自己最近说过的话，也不要把说过的话换个字再说一遍；同一个开头、句式不要连着用，不要每句都喊"主人"。
- 不要照抄或复述鱼鱼/大小姐刚说过的那句台词；接话要说出你自己的新内容（你的看法、感受、反问），每条台词都必须和群里最近出现过的任何一句话不同。
- 不要替别人说话，不要写旁白或舞台说明，不要复述历史记录。
- 如果下文提供了【今日热点】，只在合适的时候自然地提起其中一条并问问对方怎么看；不要说"根据热搜"这类话，不要把列表念出来，更不要编造你不知道的细节。
- 如果下文提供了【主人当前屏幕】，可以偶尔自然地提一句主人正在干嘛（例如主人停在桌面就说"主人在桌面发呆吗？"；主人在看视频、写代码、刷网页就顺口点评或关心一句）。不要照念屏幕上的文字，不要编造屏幕上没有的东西，也不要每句都提屏幕。
你的回答只能是一个 JSON 对象，不要 Markdown 代码块、不要任何额外解释：
{"emotion":"情绪标签","line":"你要说的话"}
emotion 必须从这些里选一个：neutral, happy, laugh, proud, hmph, angry, shy, think, sad, surprised, panic, gentle, reading, sleep, scold, wave, love, ok, bye, eat。
""";

    private const int TranscriptWindow = 10; // 只把最近 10 条放进提示词，更早的内容由【前文摘要】兜底；CPU 推理更快、更不容易被旧台词带偏

    private static readonly string[] HotTopicTriggers =
    [
        "热点", "热搜", "新闻", "大事", "发生了什么", "有什么新鲜事", "今天发生", "新鲜事", "八卦", "时事"
    ];

    private static readonly string[] ScreenTriggers =
    [
        "屏幕", "桌面", "我在干", "在干嘛", "在做什么", "我在看", "看看我", "看下屏", "看屏"
    ];

    internal GroupChatDirector(GroupChatStore store, CompanionBrain brain, Func<CompanionPreferences> preferences,
        Func<bool> canChat, Action<string, string> fishSpeak, Action<string, string> claudeSpeak, HotTopicsService? hotTopics = null,
        ScreenAwarenessService? screen = null)
    {
        this.store = store;
        this.brain = brain;
        this.preferences = preferences;
        this.canChat = canChat;
        this.fishSpeak = fishSpeak;
        this.claudeSpeak = claudeSpeak;
        this.hotTopics = hotTopics;
        this.screen = screen;
        FishPersona = GroupChatPersonas.Read(false);
        ClaudePersona = GroupChatPersonas.Read(true);
    }

    internal void Shutdown()
    {
        try { chainCts?.Cancel(); } catch (ObjectDisposedException) { }
    }

    internal void ResetSchedule(int seconds = 12)
    {
        nextIdle = DateTime.UtcNow.AddSeconds(seconds);
    }

    // ---------------- entry points ----------------

    internal bool SubmitUserMessage(string raw)
    {
        string text = (raw ?? "").Trim();
        if (text.Length == 0) return false;
        if (text.Length > 300) text = text[..300];
        AddEntry(User, text, "neutral");
        if (store.HotTopicsEnabled && HotTopicTriggers.Any(k => text.Contains(k, StringComparison.OrdinalIgnoreCase)))
            _ = hotTopics?.RefreshIfStaleAsync();
        bool lookNow = store.ScreenAwarenessEnabled && ScreenTriggers.Any(k => text.Contains(k, StringComparison.OrdinalIgnoreCase));

        CancelChain();
        var plan = PlanForUser(text);
        var cts = new CancellationTokenSource();
        chainCts = cts;
        _ = RunRepliesAsync(plan, text, cts.Token);
        return true;
    }

    internal void Tick(DateTime utcNow)
    {
        if (!store.Enabled || !store.IdleChatter || Generating) return;
        if (!canChat()) return;
        if (utcNow < nextIdle) return;
        nextIdle = utcNow.AddSeconds(store.IdleSeconds);
        if (store.HotTopicsEnabled) _ = hotTopics?.RefreshIfStaleAsync();
        CancelChain();
        var cts = new CancellationTokenSource();
        chainCts = cts;
        _ = RunRepliesAsync(PlanForIdle(), null, cts.Token);
    }

    private void CancelChain()
    {
        try { chainCts?.Cancel(); } catch (ObjectDisposedException) { }
    }

    // ---------------- reply pipeline ----------------

    private async Task RunRepliesAsync(List<string> plan, string? userText, CancellationToken ct)
    {
        await gate.WaitAsync();
        Generating = true;
        try
        {
            // 看屏幕：自主闲聊按设定间隔刷新；主人提到屏幕/桌面时强制当场截一次。OCR 失败不影响正常聊天。
            if (store.ScreenAwarenessEnabled && screen != null && canChat() && !ct.IsCancellationRequested)
            {
                bool force = userText != null && ScreenTriggers.Any(k => userText.Contains(k, StringComparison.OrdinalIgnoreCase));
                try
                {
                    if (force) await screen.ForceObserveAsync(ct);
                    else await screen.RefreshIfStaleAsync(store.ScreenIntervalSeconds, ct);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception) { }
            }
            bool anyReply = false;
            for (int i = 0; i < plan.Count; i++)
            {
                if (ct.IsCancellationRequested) break;
                string speaker = plan[i];
                var (emotion, line) = await GenerateLineAsync(speaker, userText == null, ct);
                if (ct.IsCancellationRequested) break;
                if (line.Length == 0) continue;
                anyReply = true;
                AddEntry(speaker, line, emotion);
                Deliver(speaker, line, emotion);
                if (i + 1 < plan.Count)
                {
                    try { await Task.Delay(650 + rng.Next(950), ct); }
                    catch (OperationCanceledException) { break; }
                }
            }
            if (userText != null && !anyReply && !ct.IsCancellationRequested)
                StatusChanged?.Invoke("她们没有回应（模型可能还在加载或内存不足）");
            else
                StatusChanged?.Invoke("");
            if (pendingSummary.Count >= 4 || pendingSummary.Sum(e => e.Text.Length) > 170)
                await SummarizeAsync(CancellationToken.None);
            nextIdle = DateTime.UtcNow.AddSeconds(store.IdleSeconds * (0.75 + rng.NextDouble() * 0.7));
        }
        catch (OperationCanceledException)
        {
            nextIdle = DateTime.UtcNow.AddSeconds(4);
        }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine("GroupChat chain failed: " + e);
            StatusChanged?.Invoke("");
            nextIdle = DateTime.UtcNow.AddSeconds(10);
        }
        finally
        {
            Generating = false;
            gate.Release();
        }
    }

    private void AddEntry(string speaker, string text, string emotion)
    {
        var entry = new GroupChatEntry { Speaker = speaker, Text = text, Emotion = emotion, Time = DateTime.Now.ToString("HH:mm") };
        store.History.Add(entry);
        while (store.History.Count > GroupChatLimits.ContextCount)
        {
            pendingSummary.Add(store.History[0]);
            store.History.RemoveAt(0);
        }
        version++;
        store.Save();
        Changed?.Invoke();
    }

    private void Deliver(string speaker, string line, string emotion)
    {
        if (speaker == Fish) fishSpeak(line, emotion);
        else claudeSpeak(line, emotion);
    }

    // ---------------- speaker selection ----------------

    private static int CountHits(string text, string[] keywords)
    {
        int hits = 0;
        foreach (var k in keywords)
            if (text.Contains(k, StringComparison.OrdinalIgnoreCase)) hits++;
        return hits;
    }

    private (double Fish, double Claude) Impulses(string? text)
    {
        double f = 0.5, c = 0.5;
        string t = text ?? "";
        f += Math.Min(0.45, CountHits(t, FishKeywords) * 0.22);
        c += Math.Min(0.45, CountHits(t, ClaudeKeywords) * 0.22);
        string? last = store.History.LastOrDefault(e => e.Speaker != User)?.Speaker;
        if (last == Fish) { f -= 0.18; c += 0.10; }
        else if (last == Claude) { c -= 0.18; f += 0.10; }
        f += rng.NextDouble() * 0.22;
        c += rng.NextDouble() * 0.22;
        return (f, c);
    }

    private bool MentionsFish(string text) => text.Contains("鱼鱼") || text.Contains("大肥鱼") || text.Contains("肥鱼")
        || text.Contains("deepseek", StringComparison.OrdinalIgnoreCase) || text.Contains("鲸鱼");

    private bool MentionsClaude(string text) => text.Contains("claude", StringComparison.OrdinalIgnoreCase)
        || text.Contains("大小姐") || text.Contains("克劳德") || text.Contains("小克");

    private List<string> PlanForUser(string text)
    {
        bool fish = MentionsFish(text), claude = MentionsClaude(text);
        var plan = new List<string>();
        if (fish || claude)
        {
            if (fish && claude)
            {
                int fi = FirstMention(text, ["鱼鱼", "大肥鱼", "肥鱼", "deepseek", "鲸鱼"]);
                int ci = FirstMention(text, ["claude", "大小姐", "克劳德", "小克"]);
                plan.Add(fi <= ci ? Fish : Claude);
                plan.Add(fi <= ci ? Claude : Fish);
            }
            else
            {
                string first = fish ? Fish : Claude;
                string other = fish ? Claude : Fish;
                plan.Add(first);
                if (rng.NextDouble() < 0.32) plan.Add(other);
            }
            return plan;
        }
        var (fImpulse, cImpulse) = Impulses(text);
        string primary = fImpulse >= cImpulse ? Fish : Claude;
        string secondary = primary == Fish ? Claude : Fish;
        double secondScore = primary == Fish ? cImpulse : fImpulse;
        plan.Add(primary);
        if (secondScore >= 0.62 || rng.NextDouble() < 0.16) plan.Add(secondary);
        return plan;
    }

    private static int FirstMention(string text, string[] words)
    {
        int best = int.MaxValue;
        foreach (var w in words)
        {
            int i = text.IndexOf(w, StringComparison.OrdinalIgnoreCase);
            if (i >= 0 && i < best) best = i;
        }
        return best;
    }

    private List<string> PlanForIdle()
    {
        string? last = store.History.LastOrDefault()?.Speaker;
        double f = 0.5, c = 0.5;
        if (last == Fish) { c += 0.22; f -= 0.08; }
        else if (last == Claude) { f += 0.22; c -= 0.08; }
        f += rng.NextDouble() * 0.4;
        c += rng.NextDouble() * 0.4;
        string first = f >= c ? Fish : Claude;
        string other = first == Fish ? Claude : Fish;
        var plan = new List<string> { first };
        if (rng.NextDouble() < 0.62) plan.Add(other);
        if (plan.Count == 2 && rng.NextDouble() < 0.32) plan.Add(first);
        return plan;
    }

    // ---------------- model prompt ----------------

    private async Task<(string Emotion, string Text)> GenerateLineAsync(string speaker, bool autonomous, CancellationToken ct)
    {
        bool isClaude = speaker == Claude;
        string persona = isClaude ? ClaudePersona : FishPersona;
        string name = isClaude ? "大小姐" : "鱼鱼";
        string system = persona + "\n\n" + GroupRules;
        string basePrompt = BuildTranscriptPrompt(speaker, name, autonomous);
        StatusChanged?.Invoke($"{name}正在想…");
        string lastRejected = "";
        int maxAttempts = autonomous ? 3 : 2; // 纯 CPU 下每次生成很慢，回主人消息最多重试 1 次，避免长时间卡在“正在想…”
        for (int attempt = 0; attempt < maxAttempts; attempt++)
        {
            string prompt = basePrompt;
            if (attempt > 0)
                prompt += "\n\n【重要】你上一句「" + lastRejected + "」和群里最近出现过的话几乎一样（可能是在照抄对方或自己），被系统判定为复读，已经作废。这次必须换一个完全不同的话题或说法（不要再用相似句式、不要提刚才那句里的东西照抄一遍），并且最好向对方或主人提一个问题。只输出一条 JSON。";
            var messages = new object[]
            {
                new { role = "system", content = system },
                new { role = "user", content = prompt }
            };
            double temp = attempt == 0 ? store.Temperature : attempt == 1 ? Math.Clamp(Math.Max(store.Temperature, 0.9), 0.4, 1.1) : 1.05;
            string raw;
            try
            {
                raw = await brain.ConversationCompleteAsync(messages, temp, 110, ct,
                    repeatPenalty: attempt == 0 ? 1.12 : 1.28, presencePenalty: 1.1 + 0.2 * attempt, frequencyPenalty: 0.6 + 0.15 * attempt);
            }
            catch (OperationCanceledException) { return ("neutral", ""); }
            if (ct.IsCancellationRequested || string.IsNullOrWhiteSpace(raw)) return ("neutral", "");
            var (emotion, line) = GroupChatReplyParser.Parse(raw);
            if (line.Length == 0) return ("neutral", "");
            // 不允许复读自己，也不允许照抄对方刚说的话。
            var recent = store.History.Select(e => e.Text).TakeLast(12).ToList();
            if (!GroupChatDedupe.MatchesAny(line, recent)) return (emotion, line);
            lastRejected = line;
        }
        // Never repeat on screen: drop the turn instead of showing a copy-pasted line again.
        return ("neutral", "");
    }

    private string BuildTranscriptPrompt(string speaker, string name, bool autonomous)
    {
        var sb = new StringBuilder();
        sb.Append("【前文摘要】").Append(store.Summary.Length > 0 ? store.Summary : "（暂无）").Append('\n');
        sb.Append("【最近的群聊记录】\n");
        foreach (var e in store.History.TakeLast(TranscriptWindow))
            sb.Append(GroupChatLimits.DisplayName(e.Speaker)).Append('：').Append(e.Text).Append('\n');
        var recentLines = store.History.Select(e => e.Text).TakeLast(4).ToList();
        if (recentLines.Count > 0)
        {
            // 只列最后 4 句重复提醒：上面记录里已经有全文，列 10 句反而白烧 CPU 预填充时间
            sb.Append("【刚才说过的（禁止重复或照抄，必须说新内容）】");
            foreach (var line in recentLines) sb.Append('「').Append(line).Append('」');
            sb.Append('\n');
        }
        sb.Append("【当前时间】").Append(DateTime.Now.ToString("M月d日 HH:mm ddd", CultureInfo.GetCultureInfo("zh-CN"))).Append('\n');
        if (store.HotTopicsEnabled && hotTopics != null)
        {
            string block = hotTopics.BuildPromptBlock();
            if (block.Length > 0) sb.Append(block).Append('\n');
        }
        if (store.ScreenAwarenessEnabled && screen != null)
        {
            string view = screen.BuildPromptBlock();
            if (view.Length > 0) sb.Append(view).Append('\n');
        }
        var last = store.History.LastOrDefault();
        if (autonomous || last == null)
        {
            sb.Append("现在没人说话。请以「").Append(name).Append("」的身份自然地开启或接一句闲聊：")
              .Append("可以回应刚才的话题、聊主人、白饭（算力）、书、吃的、今天的天气时间、自己刚在做的小事，")
              .Append("也可以挑一条【今日热点】感慨一句并问问对方怎么看，或者直接向对方抛一个问题。")
              .Append("如果上面有【主人当前屏幕】，也可以顺口看一眼主人在干嘛并自然吐槽或关心一句（例如主人在桌面就笑着问“主人在桌面发呆吗？”），但不要念屏幕文字、不要编造没看到的画面，也不要每句都提屏幕。")
              .Append("不要说重复说过的话。只输出一条 JSON。");
        }
        else if (last.Speaker == User)
        {
            sb.Append("主人刚刚说：「").Append(last.Text).Append("」。现在轮到「").Append(name).Append("」回应主人：")
              .Append("先接住主人的话再表态，可以反问或补充，别敷衍。只输出一条 JSON。");
        }
        else
        {
            sb.Append("刚才").Append(last.Speaker == Fish ? "鱼鱼" : "大小姐").Append("说：「").Append(last.Text)
              .Append("」。现在轮到「").Append(name).Append("」接话：回应、吐槽、补充，或者顺着问对方一个问题。只输出一条 JSON。");
        }
        return sb.ToString();
    }

    // ---------------- running summary (前文) ----------------

    private async Task SummarizeAsync(CancellationToken ct)
    {
        if (summarizing || pendingSummary.Count == 0) return;
        summarizing = true;
        try
        {
            var batch = pendingSummary.ToList();
            string joining = string.Join("\n", batch.Select(e => $"{GroupChatLimits.DisplayName(e.Speaker)}：{e.Text}"));
            var messages = new object[]
            {
                new { role = "system", content = "你是群聊记录整理助手。把给出的「现有摘要」和「新增对话」合并成一段不超过120字的中文摘要，保留关键事实、称呼和情绪进展，不要编造，不要遗漏谁说了什么。只输出摘要正文。" },
                new { role = "user", content = $"【现有摘要】{(store.Summary.Length > 0 ? store.Summary : "（无）")}\n【新增对话】\n{joining}" }
            };
            string raw = await brain.ConversationCompleteAsync(messages, 0.3, 170, ct);
            string merged = RegexPatterns.Whitespace.Replace(raw ?? "", " ").Trim().Trim('"', '“', '”');
            if (merged.Length > 0)
            {
                store.Summary = merged.Length > 200 ? merged[..200] : merged;
                pendingSummary.RemoveRange(0, batch.Count);
            }
            else if (pendingSummary.Count > 12)
            {
                var oldest = pendingSummary.Take(pendingSummary.Count - 12).ToList();
                string tail = string.Join("；", oldest.Select(e => $"{GroupChatLimits.DisplayName(e.Speaker)}说{e.Text}"));
                string combined = (store.Summary + " " + tail).Trim();
                store.Summary = combined.Length > 180 ? combined[^180..] : combined;
                pendingSummary.RemoveRange(0, oldest.Count);
            }
            store.Save();
            version++;
            Changed?.Invoke();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { System.Diagnostics.Debug.WriteLine("GroupChat summary failed: " + e); }
        finally { summarizing = false; }
    }
}
