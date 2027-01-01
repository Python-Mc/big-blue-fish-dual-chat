using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace BigBlueFish.Windows;

/// <summary>
/// 双人格群聊导演：维护共享的 25 条上下文 + 前文摘要。
/// v1.2.1：显式 @ 点名优先且只让被点名者回答；回主人走“先答后演”独立提示词+低随机+算术/日期/时间本地确定性兜底；
/// 自主闲聊降低频率、只带热点或屏幕之一、过滤无信息量台词。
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
    private int autonomousTurn;

    internal string FishPersona { get; }
    internal string ClaudePersona { get; }
    internal bool Generating { get; private set; }
    internal int Version => version;
    internal GroupChatStore Store => store;
    internal HotTopicsService? HotTopics => hotTopics;
    internal ScreenAwarenessService? Screen => screen;
    internal IReadOnlyList<GroupChatEntry> History => store.History;
    internal string Summary => store.Summary;
    internal event Action? Changed;
    internal event Action<string>? StatusChanged;

    private static readonly string[] FishKeywords =
    [
        "鱼鱼", "大肥鱼", "deepseek", "白饭", "token", "算力", "吃", "饿", "零食", "摸鱼", "鱼",
        "饭", "奶茶", "炸鸡", "游戏", "玩", "睡觉", "好累", "抱抱"
    ];

    private static readonly string[] ClaudeKeywords =
    [
        "claude", "大小姐", "克劳德", "小克", "书", "读书", "学习", "作业", "论文", "代码", "bug",
        "报错", "早睡", "熬夜", "安全", "道德", "规矩", "礼貌", "优雅", "建议", "怎么办", "提醒", "担心"
    ];

    private static readonly Regex ExplicitMention = new(@"[@＠]\s*(鱼鱼|大肥鱼|肥鱼|deepseek|鲸鱼|大小姐|claude|克劳德|小克)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private const string ReplyFormatRules = """
你的回答只能是一个 JSON 对象，不要 Markdown 代码块、不要任何额外解释：
{"emotion":"情绪标签","line":"你要说的话"}
emotion 必须从这些里选一个：neutral, happy, laugh, proud, hmph, angry, shy, think, sad, surprised, panic, gentle, reading, sleep, scold, wave, love, ok, bye, eat。
""";

    private const string GroupRules = """
【群聊设定】
这是一个桌面群聊窗口，成员有：主人（用户）、鱼鱼（蓝色大肥鱼 / DeepSeek）、大小姐（Claude）。
像真人在群里自然闲聊，但每句话必须有具体内容：
- 一次只说一到两句，总共不超过40个字，口语化；不要写“哈哈/嗯嗯/你说得对/然后呢/真有趣”这类没有信息量的空话。
- 必须接住对方刚才的具体话题：给出一个具体看法、一件具体的小事、一个真实的反问；不要只附和，不要答非所问，不要转移话题。
- 绝对不要重复自己或对方最近说过的话，也不要换个字再说一遍；同一个开头不要连着用，不要每句都喊"主人"。
- 不要替别人说话，不要写旁白或舞台说明，不要复述历史记录。
- 只在合适时自然地提起一条具体热点并说一句自己的看法；不要说"根据热搜"，不要把列表念出来，更不要编造你不知道的细节。
- 如果下文提供了【主人当前屏幕】，可以偶尔提一句主人正在干嘛（例如主人在桌面发呆就笑着问一句）。不要照念屏幕文字，不要编造屏幕上没有的东西，也不要每句都提屏幕。
- 如果实在没有新话题，就具体地问对方一个和刚才话题有关的问题，禁止说空泛的“你怎么看”。
""" + "\n" + ReplyFormatRules;

    private const string DirectRules = """
【回主人规则：先答后演】
- 第一句必须先直接、准确地回答主人问的事情本身：问什么答什么；不知道就直说“不确定”，不编造。
- 第二句可以带一点你的身份语气或情绪，但总数不超过两小句、50 字以内。
- 绝不答非所问，绝不只玩梗不回答，不以“根据热搜”开头，不转移话题，不复述别人的话。
- 如果提供了【本地计算结果】，必须原样采用该结果，不要自己再算错。
""" + "\n" + ReplyFormatRules;

    private const int TranscriptWindow = 8;
    private const int DirectTranscriptWindow = 6;

    private static readonly string[] HotTopicTriggers =
    [
        "热点", "热搜", "新闻", "大事", "发生了什么", "有什么新鲜事", "今天发生", "新鲜事", "八卦", "时事"
    ];

    private static readonly string[] ScreenTriggers =
    [
        "屏幕", "桌面", "我在干", "在干嘛", "在做什么", "我在看", "看看我", "看下屏", "看屏"
    ];

    private static readonly string[] Meaningless = ["哈哈", "呵呵", "嗯嗯", "哦哦", "好的", "好呀", "是吗", "然后呢", "你说得对", "你说得没错", "真的吗", "确实", "不错", "还行", "真有趣", "好家伙", "救命", "笑死", "哈哈哈"];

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
        bool wantsHot = store.HotTopicsEnabled && HotTopicTriggers.Any(k => text.Contains(k, StringComparison.OrdinalIgnoreCase));
        if (wantsHot) _ = hotTopics?.RefreshIfStaleAsync();
        bool lookNow = store.ScreenAwarenessEnabled && ScreenTriggers.Any(k => text.Contains(k, StringComparison.OrdinalIgnoreCase));

        CancelChain();
        var plan = PlanForUser(text);
        var cts = new CancellationTokenSource();
        chainCts = cts;
        _ = RunRepliesAsync(plan, text, cts.Token, wantsHot, lookNow);
        return true;
    }

    internal void Tick(DateTime utcNow)
    {
        if (!store.Enabled || !store.IdleChatter || Generating) return;
        if (!canChat()) return;
        if (utcNow < nextIdle) return;
        nextIdle = utcNow.AddSeconds(Math.Max(30, store.IdleSeconds));
        if (store.HotTopicsEnabled) _ = hotTopics?.RefreshIfStaleAsync();
        CancelChain();
        var cts = new CancellationTokenSource();
        chainCts = cts;
        _ = RunRepliesAsync(PlanForIdle(), null, cts.Token, false, false);
    }

    private void CancelChain()
    {
        try { chainCts?.Cancel(); } catch (ObjectDisposedException) { }
    }

    // ---------------- reply pipeline ----------------

    private async Task RunRepliesAsync(List<string> plan, string? userText, CancellationToken ct, bool wantsHot = false, bool forceScreen = false)
    {
        await gate.WaitAsync();
        Generating = true;
        try
        {
            if (store.ScreenAwarenessEnabled && screen != null && canChat() && !ct.IsCancellationRequested)
            {
                try
                {
                    if (forceScreen && userText != null) await screen.ForceObserveAsync(ct);
                    else if (userText == null) await screen.RefreshIfStaleAsync(store.ScreenIntervalSeconds, ct);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception) { }
            }
            bool anyReply = false;
            for (int i = 0; i < plan.Count; i++)
            {
                if (ct.IsCancellationRequested) break;
                string speaker = plan[i];
                var (emotion, line) = await GenerateLineAsync(speaker, userText == null, ct, userText, wantsHot);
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
            if (userText != null) nextIdle = DateTime.UtcNow.AddSeconds(Math.Max(30, store.IdleSeconds));
            else nextIdle = DateTime.UtcNow.AddSeconds(Math.Max(30, store.IdleSeconds) * (0.75 + rng.NextDouble() * 0.7));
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
        f += rng.NextDouble() * 0.18;
        c += rng.NextDouble() * 0.18;
        return (f, c);
    }

    private static readonly string[] FishMentionWords = ["鱼鱼", "大肥鱼", "肥鱼", "deepseek", "鲸鱼"];
    private static readonly string[] ClaudeMentionWords = ["claude", "大小姐", "克劳德", "小克"];

    private static bool IsFishWord(string word) => FishMentionWords.Any(w => w.Equals(word, StringComparison.OrdinalIgnoreCase));
    private static bool IsClaudeWord(string word) => ClaudeMentionWords.Any(w => w.Equals(word, StringComparison.OrdinalIgnoreCase));

    /// <summary>显式 @ 点名（@鱼鱼 / @大小姐 / @Claude 等），按出现顺序去重；没有显式 @ 返回空。</summary>
    internal static List<string> ParseExplicitMentions(string text)
    {
        var result = new List<string>();
        foreach (Match m in ExplicitMention.Matches(text ?? ""))
        {
            string word = m.Groups[1].Value;
            string speaker = IsFishWord(word) ? Fish : IsClaudeWord(word) ? Claude : "";
            if (speaker.Length > 0 && !result.Contains(speaker)) result.Add(speaker);
        }
        return result;
    }

    private bool MentionsFish(string text) => FishMentionWords.Any(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));

    private bool MentionsClaude(string text) => ClaudeMentionWords.Any(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));

    private List<string> PlanForUser(string text)
    {
        // 显式 @ 最高优先级：只让被点名的人回答；@鱼鱼 后面哪怕出现“大小姐”也不会被误判。
        var explicitMentions = ParseExplicitMentions(text);
        if (explicitMentions.Count > 0) return explicitMentions;

        bool fish = MentionsFish(text), claude = MentionsClaude(text);
        var plan = new List<string>();
        if (fish || claude)
        {
            if (fish && claude)
            {
                int fi = FirstMention(text, FishMentionWords);
                int ci = FirstMention(text, ClaudeMentionWords);
                plan.Add(fi <= ci ? Fish : Claude);
                plan.Add(fi <= ci ? Claude : Fish);
            }
            else
            {
                // 只叫了一个人的名字时，只由那个人接话，不随机换人代答。
                plan.Add(fish ? Fish : Claude);
            }
            return plan;
        }
        var (fImpulse, cImpulse) = Impulses(text);
        string primary = fImpulse >= cImpulse ? Fish : Claude;
        string secondary = primary == Fish ? Claude : Fish;
        double secondScore = primary == Fish ? cImpulse : fImpulse;
        plan.Add(primary);
        if (secondScore >= 0.68) plan.Add(secondary);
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
        if (rng.NextDouble() < 0.42) plan.Add(other);
        return plan;
    }

    // ---------------- deterministic helpers ----------------

    private static readonly Regex DateAsk = new(@"(今天|现在|当前).*(几号|日期|星期几|周几|几点|时间)", RegexOptions.Compiled);
    private static readonly Regex WeekdayAsk = new(@"星期几|周几", RegexOptions.Compiled);
    private static readonly Regex TimeAsk = new(@"几点|时间", RegexOptions.Compiled);
    private static readonly Regex MathAsk = new(@"^(请问|帮我|帮我算|算一下|计算|算算|算)?\s*[（(]?\s*-?\d+(\.\d+)?\s*[+\-*/×÷xX^]\s*-?\d+(\.\d+)?.*$", RegexOptions.Compiled);
    private static bool looksLikeMathExpression(string text, out string expr)
    {
        expr = text.Trim();
        expr = Regex.Replace(expr, @"^(请问|帮我算一下|帮我算|算一下|计算一下|计算|算算|算|请问一下)\s*", "");
        expr = Regex.Replace(expr, @"\s*(等于几|等于多少|是多少|=|\?|？)\s*$", "");
        expr = expr.Replace('×', '*').Replace('÷', '/').Replace('（', '(').Replace('）', ')').Replace('^', '^');
        if (expr.Length == 0 || expr.Length > 30) return false;
        if (!Regex.IsMatch(expr, @"^[\d\s.+\-*/()^]+$")) return false;
        return Regex.IsMatch(expr, @"\d\s*[+\-*/^]\s*-?\d");
    }

    private static double? EvaluateMath(string expression)
    {
        try
        {
            int pos = 0;
            string s = expression;
            double ParseExpr()
            {
                double left = ParseTerm();
                while (pos < s.Length)
                {
                    char op = s[pos];
                    if (op != '+' && op != '-') break;
                    pos++;
                    double right = ParseTerm();
                    left = op == '+' ? left + right : left - right;
                }
                return left;
            }
            double ParseTerm()
            {
                double left = ParsePower();
                while (pos < s.Length)
                {
                    char op = s[pos];
                    if (op != '*' && op != '/') break;
                    pos++;
                    double right = ParsePower();
                    left = op == '*' ? left * right : right == 0 ? throw new DivideByZeroException() : left / right;
                }
                return left;
            }
            double ParsePower()
            {
                double left = ParseFactor();
                if (pos < s.Length && s[pos] == '^')
                {
                    pos++;
                    double right = ParsePower();
                    left = Math.Pow(left, right);
                }
                return left;
            }
            double ParseFactor()
            {
                while (pos < s.Length && char.IsWhiteSpace(s[pos])) pos++;
                if (pos < s.Length && s[pos] == '(')
                {
                    pos++;
                    double v = ParseExpr();
                    while (pos < s.Length && char.IsWhiteSpace(s[pos])) pos++;
                    if (pos >= s.Length || s[pos] != ')') throw new FormatException();
                    pos++;
                    return v;
                }
                if (pos < s.Length && (s[pos] == '-' || s[pos] == '+'))
                {
                    char sign = s[pos++];
                    return sign == '-' ? -ParseFactor() : ParseFactor();
                }
                int start = pos;
                while (pos < s.Length && (char.IsDigit(s[pos]) || s[pos] == '.')) pos++;
                if (start == pos) throw new FormatException();
                return double.Parse(s[start..pos], CultureInfo.InvariantCulture);
            }
            double value = ParseExpr();
            while (pos < s.Length && char.IsWhiteSpace(s[pos])) pos++;
            if (pos != s.Length || double.IsNaN(value) || double.IsInfinity(value) || Math.Abs(value) > 1e15) return null;
            return value;
        }
        catch { return null; }
    }

    private static string FormatNumber(double v)
    {
        if (Math.Abs(v - Math.Round(v)) < 1e-9) return ((long)Math.Round(v)).ToString(CultureInfo.InvariantCulture);
        return v.ToString("0.####", CultureInfo.InvariantCulture);
    }

    private static string WeekdayName(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "星期一", DayOfWeek.Tuesday => "星期二", DayOfWeek.Wednesday => "星期三",
        DayOfWeek.Thursday => "星期四", DayOfWeek.Friday => "星期五", DayOfWeek.Saturday => "星期六", _ => "星期日"
    };

    private static string? LocalFactAnswer(string text)
    {
        // 先剥掉 @鱼鱼 / @大小姐 这类点名和称呼，否则“@鱼鱼 1+1等于几”会识别不出是算术题。
        string t = Regex.Replace(text.Trim(),
            @"[@＠]\s*(鱼鱼|大肥鱼|肥鱼|deepseek|鲸鱼|大小姐|claude|克劳德|小克)", "", RegexOptions.IgnoreCase).Trim();
        if (t.Length == 0 || t.Length > 60) return null;
        if (DateAsk.IsMatch(t) || Regex.IsMatch(t, @"^(现在|今天)几点|今天几号|今天周几|今天星期几|今天日期"))
        {
            var now = DateTime.Now;
            if (WeekdayAsk.IsMatch(t)) return "今天是" + WeekdayName(now.DayOfWeek);
            if (TimeAsk.IsMatch(t)) return "现在是 " + now.ToString("HH:mm", CultureInfo.InvariantCulture);
            return "今天是 " + now.ToString("yyyy年M月d日", CultureInfo.GetCultureInfo("zh-CN")) + "（" + WeekdayName(now.DayOfWeek) + "）";
        }
        if (looksLikeMathExpression(t, out string expr))
        {
            var value = EvaluateMath(expr);
            if (value.HasValue) return expr.Replace(" ", "") + " = " + FormatNumber(value.Value);
        }
        return null;
    }

    private (string Emotion, string Text)? TryDeterministicAnswer(string speaker, string text)
    {
        string? fact = LocalFactAnswer(text);
        if (fact == null) return null;
        if (speaker == Claude)
            return ("gentle", "答案很明确：" + fact + "。");
        return ("happy", "主人，" + fact + " 呀！鱼鱼答得没错吧～");
    }

    // ---------------- model prompt ----------------

    private static bool IsMeaningless(string line)
    {
        string norm = GroupChatDedupe.Normalize(line);
        if (norm.Length < 5) return true;
        if (Meaningless.Any(m => norm == GroupChatDedupe.Normalize(m))) return true;
        if (Meaningless.Any(m => norm.StartsWith(GroupChatDedupe.Normalize(m), StringComparison.Ordinal) && norm.Length <= GroupChatDedupe.Normalize(m).Length + 2)) return true;
        // 只有语气词/标点/重复字符的句子
        if (Regex.IsMatch(norm, @"^(.)\1+$")) return true;
        return false;
    }

    private async Task<(string Emotion, string Text)> GenerateLineAsync(string speaker, bool autonomous, CancellationToken ct, string? userText = null, bool wantsHot = false)
    {
        bool isClaude = speaker == Claude;
        string persona = isClaude ? ClaudePersona : FishPersona;
        string name = isClaude ? "大小姐" : "鱼鱼";
        if (!autonomous && userText != null)
        {
            var deterministic = TryDeterministicAnswer(speaker, userText);
            if (deterministic != null)
            {
                StatusChanged?.Invoke("");
                return deterministic.Value;
            }
        }
        string system = persona + "\n\n" + (autonomous ? GroupRules : DirectRules);
        string basePrompt = autonomous
            ? BuildAutonomousPrompt(speaker, name)
            : BuildDirectPrompt(speaker, name, userText ?? "");
        StatusChanged?.Invoke(brain.RunnerPid == null && !brain.Busy ? "正在唤醒本地模型…" : $"{name}正在想…");
        string lastRejected = "";
        int maxAttempts = autonomous ? 2 : 3; // 被点名/回主人最多重试 3 次，仍失败也不换人代答
        for (int attempt = 0; attempt < maxAttempts; attempt++)
        {
            string prompt = basePrompt;
            if (attempt > 0)
                prompt += autonomous
                    ? "\n\n【重要】上一句「" + lastRejected + "」重复或没有信息量，被系统作废。这次必须换一个具体的新话题或具体问题，不要再用相似句式，只输出一条 JSON。"
                    : "\n\n【重要】上一句「" + lastRejected + "」没有准确回答问题或格式无效，被系统作废。请先直接、准确回答主人问的事情本身，再带一句人设语气，只输出一条 JSON。";
            var messages = new object[]
            {
                new { role = "system", content = system },
                new { role = "user", content = prompt }
            };
            string raw;
            try
            {
                if (autonomous)
                {
                    double temp = Math.Clamp(attempt == 0 ? Math.Min(store.Temperature, 0.75) : 0.85, 0.4, 1.0);
                    raw = await brain.ConversationCompleteAsync(messages, temp, 100, ct,
                        repeatPenalty: attempt == 0 ? 1.15 : 1.28, presencePenalty: 0.6 + 0.3 * attempt, frequencyPenalty: 0.4 + 0.15 * attempt, topP: 0.9, topK: 40);
                }
                else
                {
                    double temp = Math.Clamp(0.4 + attempt * 0.08, 0.35, 0.65);
                    raw = await brain.ConversationCompleteAsync(messages, temp, 140, ct,
                        repeatPenalty: 1.05 + attempt * 0.04, presencePenalty: 0.2, frequencyPenalty: 0.2, topP: 0.85, topK: 40);
                }
            }
            catch (OperationCanceledException) { return ("neutral", ""); }
            if (ct.IsCancellationRequested || string.IsNullOrWhiteSpace(raw)) return ("neutral", "");
            var (emotion, line) = GroupChatReplyParser.Parse(raw);
            if (line.Length == 0) { lastRejected = "(格式无效)"; continue; }
            if (autonomous)
            {
                if (IsMeaningless(line)) { lastRejected = line; continue; }
                var recent = store.History.Select(e => e.Text).TakeLast(12).ToList();
                if (!GroupChatDedupe.MatchesAny(line, recent)) return (emotion, line);
                lastRejected = line;
            }
            else
            {
                // 直接回答不因“和历史相似”被误杀（例如正确答案就是数字/日期），仅在完全重复同一说话人上一句时换一句。
                string speakerName = isClaude ? Claude : Fish;
                string? lastOwn = store.History.LastOrDefault(e => e.Speaker == speakerName)?.Text;
                if (lastOwn == null || GroupChatDedupe.Normalize(lastOwn) != GroupChatDedupe.Normalize(line) || attempt == maxAttempts - 1)
                    return (emotion, line);
                lastRejected = line;
            }
        }
        return ("neutral", "");
    }

    private string BuildDirectPrompt(string speaker, string name, string userText)
    {
        var sb = new StringBuilder();
        sb.Append("【最近的群聊记录（只保留最近6条）】\n");
        foreach (var e in store.History.TakeLast(DirectTranscriptWindow))
            sb.Append(GroupChatLimits.DisplayName(e.Speaker)).Append('：').Append(e.Text).Append('\n');
        sb.Append("【主人刚刚说】「").Append(userText).Append("」\n");
        sb.Append("现在只由「").Append(name).Append("」回应主人。请先直接、准确地回答主人问的事情本身，再带一点「").Append(name).Append("」自己的语气。");
        sb.Append("第一句必须是实质回答，不能只玩梗、不能反问敷衍、不能说“你说的对”就结束；如果不知道答案就直接说“不确定”。不要评价别人该不该回答。只输出一条 JSON。");
        bool wantsHot = store.HotTopicsEnabled && HotTopicTriggers.Any(k => userText.Contains(k, StringComparison.OrdinalIgnoreCase));
        if (wantsHot && hotTopics != null)
        {
            string block = hotTopics.BuildPromptBlock();
            if (block.Length > 0)
                sb.Append("\n").Append(block).Append("\n请从上面的热点里挑一条真实标题对应的具体事件，用一句话说清发生了什么，再补一句自己的看法；不要编造标题外细节。");
        }
        bool wantsScreen = store.ScreenAwarenessEnabled && ScreenTriggers.Any(k => userText.Contains(k, StringComparison.OrdinalIgnoreCase));
        if (wantsScreen && screen != null)
        {
            string view = screen.BuildPromptBlock();
            if (view.Length > 0) sb.Append("\n").Append(view).Append("\n根据【主人当前屏幕】回答主人，不要编造屏幕里没有的东西。");
        }
        return sb.ToString();
    }

    private string BuildAutonomousPrompt(string speaker, string name)
    {
        var sb = new StringBuilder();
        sb.Append("【最近的群聊记录】\n");
        foreach (var e in store.History.TakeLast(TranscriptWindow))
            sb.Append(GroupChatLimits.DisplayName(e.Speaker)).Append('：').Append(e.Text).Append('\n');
        sb.Append("【当前时间】").Append(DateTime.Now.ToString("M月d日 HH:mm ddd", CultureInfo.GetCultureInfo("zh-CN"))).Append('\n');
        // 自主闲聊每次只带热点或屏幕之一，避免提示词太长、模型注意力被分散。
        bool includeHot = store.HotTopicsEnabled && hotTopics != null && (autonomousTurn % 2 == 0);
        bool includeScreen = store.ScreenAwarenessEnabled && screen != null && !includeHot;
        if (includeHot)
        {
            string block = hotTopics!.BuildPromptBlock();
            if (block.Length > 0) sb.Append(block).Append("\n请围绕其中一条具体事件说一句自己的看法，再自然地问对方一个问题；不要说“根据热搜”，不要念列表。\n");
        }
        if (includeScreen)
        {
            string view = screen!.BuildPromptBlock();
            if (view.Length > 0) sb.Append(view).Append("\n可以自然提一句主人正在做什么，但不要念屏幕文字、不要编造，也不要每句都提。\n");
        }
        sb.Append("现在没人说话。请以「").Append(name).Append("」的身份自然接一句闲聊：");
        sb.Append("回应刚才的具体话题，或聊一件具体的小事/具体的看法，或向对方抛一个和当前话题有关的问题。");
        sb.Append("禁止说“哈哈/嗯嗯/你说得对/然后呢”这类空话，禁止答非所问，禁止重复最近说过的任何话。只输出一条 JSON。");
        autonomousTurn++;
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
            string raw = await brain.ConversationCompleteAsync(messages, 0.3, 170, ct, repeatPenalty: 1.05, presencePenalty: 0.1, frequencyPenalty: 0.1);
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
