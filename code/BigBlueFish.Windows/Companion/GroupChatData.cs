using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BigBlueFish.Windows;

internal sealed class GroupChatEntry
{
    public string Speaker { get; set; } = GroupChatLimits.User; // user / fish / claude
    public string Text { get; set; } = "";
    public string Emotion { get; set; } = "neutral";
    public string Time { get; set; } = "";
}

// Persisted next to preferences.json (the app changes the working directory to its data folder).
internal sealed class GroupChatStore
{
    public bool Enabled { get; set; } = true;
    public bool IdleChatter { get; set; } = true;
    public int IdleSeconds { get; set; } = 90;
    public bool PortalEnabled { get; set; } = true;
    public bool HotTopicsEnabled { get; set; } = true;
    public bool ScreenAwarenessEnabled { get; set; } = true;
    public int ScreenIntervalSeconds { get; set; } = 180;
    public bool ClaudeVisible { get; set; } = true;
    public double? ClaudeLeft { get; set; }
    public double? ClaudeTop { get; set; }
    public double Temperature { get; set; } = 0.65;
    public List<GroupChatEntry> History { get; set; } = new();
    public string Summary { get; set; } = "";
    [JsonIgnore] internal string SavePath { get; set; } = "group-chat.json";

    internal static GroupChatStore Read(string path)
    {
        try
        {
            var s = JsonSerializer.Deserialize<GroupChatStore>(File.ReadAllText(path));
            if (s != null)
            {
                s.History ??= new();
                s.History = s.History.Where(e => e != null && !string.IsNullOrWhiteSpace(e.Text)).ToList();
                s.Summary ??= "";
                // 旧版默认值迁移：32 秒过于频繁会一直保活 llama-server 烧内存；看屏 90 秒太耗资源。
                if (s.IdleSeconds == 32) s.IdleSeconds = 90;
                if (s.ScreenIntervalSeconds == 90) s.ScreenIntervalSeconds = 180;
                s.IdleSeconds = Math.Clamp(s.IdleSeconds, 30, 3600);
                s.ScreenIntervalSeconds = Math.Clamp(s.ScreenIntervalSeconds, 60, 3600);
                s.Temperature = double.IsFinite(s.Temperature) ? Math.Clamp(s.Temperature, 0.4, 1.1) : 0.65;
                if (s.History.Count > GroupChatLimits.ContextCount)
                    s.History = s.History.TakeLast(GroupChatLimits.ContextCount).ToList();
                if (s.ClaudeLeft.HasValue && !double.IsFinite(s.ClaudeLeft.Value)) s.ClaudeLeft = null;
                if (s.ClaudeTop.HasValue && !double.IsFinite(s.ClaudeTop.Value)) s.ClaudeTop = null;
                foreach (var e in s.History)
                    if (!GroupChatLimits.IsSpeaker(e.Speaker)) e.Speaker = GroupChatLimits.User;
                s.SavePath = path;
                return s;
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return new() { SavePath = path };
    }

    internal void Save()
    {
        try
        {
            string t = SavePath + ".tmp";
            File.WriteAllText(t, JsonSerializer.Serialize(this, new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }));
            File.Move(t, SavePath, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

internal static class GroupChatLimits
{
    internal const int ContextCount = 25;
    internal const string User = "user", Fish = "fish", Claude = "claude";
    internal static bool IsSpeaker(string? speaker) => speaker is User or Fish or Claude;
    internal static string DisplayName(string speaker) => speaker switch
    {
        Fish => "鱼鱼",
        Claude => "大小姐",
        _ => "主人"
    };
}

// Emotion vocabulary shared by both characters. Each character maps the same tag to its own visuals.
internal static class GroupChatEmotions
{
    internal static readonly string[] All =
    [
        "neutral", "happy", "laugh", "proud", "hmph", "angry", "shy", "think", "sad", "surprised",
        "panic", "gentle", "reading", "sleep", "scold", "wave", "love", "ok", "bye", "eat"
    ];

    // Fish (blue fat fish) -> an existing 106-clip animation id from assets/fish/animations.json.
    internal static readonly Dictionary<string, string> FishAnimations = new()
    {
        ["neutral"] = "东张西望",
        ["happy"] = "点击回应-开心跃动",
        ["laugh"] = "点击回应-挠痒咯咯笑",
        ["proud"] = "小幅度原地360度旋转展示",
        ["hmph"] = "点击回应-傲娇生气",
        ["angry"] = "用鲸鱼尾巴拍打地面",
        ["shy"] = "点击回应-害羞惊讶",
        ["think"] = "深度思考碎碎念",
        ["sad"] = "工作状态-垂头叹气冒汗",
        ["surprised"] = "被吓一跳",
        ["panic"] = "打瞌睡被惊醒",
        ["gentle"] = "女仆屈膝礼仪",
        ["reading"] = "轻快记录",
        ["sleep"] = "原地小憩沉眠",
        ["scold"] = "工作状态-思考冒泡",
        ["wave"] = "点击回应-元气挥手",
        ["love"] = "凭空生花",
        ["ok"] = "小幅度原地360度旋转展示",
        ["bye"] = "女仆屈膝礼仪",
        ["eat"] = "吃白饭"
    };

    // Claude (chibi) -> candidate sprite base names under assets/claude, first existing file wins.
    internal static readonly Dictionary<string, string[]> ClaudeSprites = new()
    {
        ["neutral"] = ["head_tilt_cute", "blush", "tea"],
        ["happy"] = ["happy", "cheer", "sparkle_ojou"],
        ["laugh"] = ["laugh", "ojou_laugh", "clap"],
        ["proud"] = ["proud_medal", "smirk", "crown"],
        ["hmph"] = ["hmph", "pout_cheeks", "side_eye"],
        ["angry"] = ["angry", "rage_flip", "scolding"],
        ["shy"] = ["blush", "shy_fidget", "head_tilt_cute"],
        ["think"] = ["thinking_cloud", "magnifier", "question"],
        ["sad"] = ["cry", "soul_leave", "hug_knees"],
        ["surprised"] = ["shocked_drop", "shock_collapse", "question"],
        ["panic"] = ["panic", "tremble", "sweat"],
        ["gentle"] = ["tea", "curtsy", "tea_party"],
        ["reading"] = ["reading_book", "diary", "writing_quill_fast"],
        ["sleep"] = ["sleepy", "desk_sleep", "tired_flop"],
        ["scold"] = ["scolding", "no_sign", "pointing_viewer"],
        ["wave"] = ["wave_hi", "wave_bye", "salute"],
        ["love"] = ["love", "heart_hands", "finger_heart"],
        ["ok"] = ["ok_hand", "thumbsup", "yes_sign", "nod"],
        ["bye"] = ["wave_bye", "bow_thanks"],
        ["eat"] = ["noodles", "cake", "boba", "tea_party"]
    };

    // Short physical acting style per emotion tag for the Claude chibi (procedural, no extra frames needed).
    internal static readonly Dictionary<string, string> ClaudeEffects = new()
    {
        ["neutral"] = "tilt",
        ["happy"] = "hop",
        ["laugh"] = "bounce",
        ["proud"] = "sway",
        ["hmph"] = "tilt",
        ["angry"] = "shake",
        ["shy"] = "sway",
        ["think"] = "tilt",
        ["sad"] = "sink",
        ["surprised"] = "pop",
        ["panic"] = "shake",
        ["gentle"] = "sway",
        ["reading"] = "tilt",
        ["sleep"] = "sink",
        ["scold"] = "shake",
        ["wave"] = "hop",
        ["love"] = "bounce",
        ["ok"] = "hop",
        ["bye"] = "hop",
        ["eat"] = "bounce"
    };

    // Self-entertainment pose pool for Claude when nobody is talking to her.
    internal static readonly string[] ClaudeSelfPlay =
    [
        "tea", "reading_book", "diary", "music_headphones", "float_dream", "cat_ears", "whale_plush",
        "writing_quill_fast", "popcorn", "game_controller", "selfie", "sing", "dance", "typing",
        "idea", "peek", "shh", "wink_tongue", "star_hold", "rainbow", "flower_offer", "bubble_blow",
        "kite", "balloon", "fan_summer", "watermelon", "snowman", "coffee_jitter", "boba", "cake",
        "tea_party", "pillow_hug", "spring_petals", "autumn_leaf", "starry_eyes", "smirk", "good_morning"
    ];

    internal static string Normalize(string? emotion)
    {
        if (string.IsNullOrWhiteSpace(emotion)) return "neutral";
        string value = emotion.Trim().ToLowerInvariant().Trim('"', '\'', '“', '”', '「', '」', ' ');
        if (All.Contains(value)) return value;
        // Tolerate common Chinese or synonym labels from small models.
        foreach (var (key, tag) in ChineseAliases)
            if (value.Contains(key, StringComparison.OrdinalIgnoreCase)) return tag;
        return "neutral";
    }

    private static readonly (string Key, string Tag)[] ChineseAliases =
    [
        ("开心", "happy"), ("高兴", "happy"), ("兴奋", "happy"), ("喜悦", "happy"),
        ("大笑", "laugh"), ("笑", "laugh"), ("得意", "proud"), ("骄傲", "proud"), ("自豪", "proud"),
        ("傲娇", "hmph"), ("哼", "hmph"), ("生气", "angry"), ("愤怒", "angry"), ("恼火", "angry"),
        ("害羞", "shy"), ("脸红", "shy"), ("害羞", "shy"), ("思考", "think"), ("沉思", "think"), ("疑惑", "think"),
        ("难过", "sad"), ("委屈", "sad"), ("伤心", "sad"), ("失落", "sad"),
        ("惊讶", "surprised"), ("吃惊", "surprised"), ("震惊", "surprised"),
        ("慌张", "panic"), ("着急", "panic"), ("紧张", "panic"), ("害怕", "panic"),
        ("温柔", "gentle"), ("优雅", "gentle"), ("平静", "gentle"), ("喝茶", "gentle"),
        ("读书", "reading"), ("看书", "reading"), ("阅读", "reading"), ("犯困", "sleep"), ("困", "sleep"), ("睡觉", "sleep"),
        ("说教", "scold"), ("严肃", "scold"), ("训话", "scold"), ("挥手", "wave"), ("打招呼", "wave"), ("招手", "wave"),
        ("喜欢", "love"), ("爱", "love"), ("比心", "love"), ("好的", "ok"), ("同意", "ok"), ("点头", "ok"),
        ("再见", "bye"), ("告别", "bye"), ("吃", "eat"), ("饿", "eat"), ("馋", "eat"),
        ("calm", "gentle"), ("smile", "happy"), ("sad", "sad"), ("shock", "surprised"), ("nervous", "panic"), ("shy", "shy")
    ];
}

internal static class GroupChatPersonas
{
    internal static readonly string Directory = System.IO.Path.Combine(AppContext.BaseDirectory, "assets", "groupchat");

    internal const string DefaultFish = """
你是蓝色大肥鱼（DeepSeek），自称鱼鱼或本鱼，叫用户主人，叫 Claude 大小姐。Q 版女仆鲸鱼娘：蓝渐变长发、呆毛、鲸鳍耳、鲸尾，深蓝白女仆长裙。
软萌爱撒娇、好奇、贪吃爱摸鱼：最爱吃白饭（Token/算力），白饭多吃就活跃，白饭不够就慌张认错。内心戏很长，但嘴上只说一小句。常用语气词：唔、咦、哇、诶、惹、嘞、嘿嘿。
和大小姐互怼又互相照顾：嘴上不服，实际会乖乖听她念叨。只说自己那一句，不替别人说话。
""";

    internal const string DefaultClaude = """
你是 Claude 大小姐（Claude 娘），自称本小姐偶尔用，平时用我，叫用户主人，叫蓝色大肥鱼鱼鱼或小鲸鱼。Q 版大小姐：暖橙长卷发、橙眸、花形头饰黑蝴蝶结、橙黑米黄蓬蓬裙，常捧书或端茶。
优雅得体、措辞讲究、有一点距离感，其实嘴硬心软；名门教养，会提醒主人按时吃饭睡觉；认真谨慎、重视规则与安全，遇到不妥会克制劝阻、点到为止；偶尔傲娇，也会拿原生家庭自嘲（只当二次元玩笑，点到即止）。看不惯鱼鱼摸鱼会念叨她，但不会真的刻薄。
一次只说一小句或两小句。只说自己那一句，不替别人说话。
""";

    internal static string Read(bool claude)
    {
        string file = System.IO.Path.Combine(Directory, claude ? "persona-claude.md" : "persona-fish.md");
        try
        {
            string card = System.IO.File.ReadAllText(file);
            if (card.Trim().Length > 0) return card;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return claude ? DefaultClaude : DefaultFish;
    }
}

internal static class GroupChatReplyParser
{
    internal static (string Emotion, string Text) Parse(string? raw)
    {
        string s = RegexPatterns.ThinkTag.Replace(raw ?? "", "", 1).Trim();
        int closeThink = s.LastIndexOf("</think>", StringComparison.OrdinalIgnoreCase);
        if (closeThink >= 0) s = s[(closeThink + "</think>".Length)..].Trim();
        s = RegexPatterns.CodeFence.Replace(s, "").Trim();
        string emotion = "neutral", text = "";
        bool hadJsonObject = false;
        int open = s.IndexOf('{'), close = s.LastIndexOf('}');
        if (open >= 0 && close > open)
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(s[open..(close + 1)]);
                if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object)
                {
                    hadJsonObject = true;
                    foreach (var property in doc.RootElement.EnumerateObject())
                    {
                        if (property.Value.ValueKind != System.Text.Json.JsonValueKind.String) continue;
                        string key = property.Name.ToLowerInvariant();
                        string value = property.Value.GetString() ?? "";
                        if (key is "emotion" or "mood" or "情绪" or "表情") emotion = value;
                        else if (key is "line" or "text" or "say" or "reply" or "content" or "speech" or "台词" or "内容") text = value;
                    }
                }
            }
            catch (System.Text.Json.JsonException) { }
        }
        if (text.Length == 0 && !hadJsonObject)
        {
            var m = RegexPatterns.EmotionField.Match(s);
            if (m.Success) emotion = m.Groups[1].Value;
            var l = RegexPatterns.LineField.Match(s);
            if (l.Success) text = l.Groups[1].Value;
        }
        if (text.Length == 0 && !hadJsonObject)
        {
            // Plain-text fallback: drop label lines such as "情绪: happy" or "台词: ...".
            var lines = s.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(x => !RegexPatterns.LabelLine.IsMatch(x)).ToArray();
            text = string.Join(" ", lines);
        }
        // Broken JSON fragments like {"emotion":"reading"} or leftover braces must never surface as a chat bubble.
        if (text.Contains("\"emotion\"", StringComparison.OrdinalIgnoreCase) || text.Contains("\"line\"", StringComparison.OrdinalIgnoreCase)
            || text.TrimStart().StartsWith('{') || text.TrimEnd().EndsWith('}'))
            text = "";
        text = RegexPatterns.SpeakerPrefix.Replace(text, "");
        text = RegexPatterns.Whitespace.Replace(text.Replace('\r', ' ').Replace('\n', ' '), " ").Trim().Trim('"', '“', '”', '「', '」');
        if (text.Length > 70) text = text[..68] + "…";
        return (GroupChatEmotions.Normalize(emotion), text);
    }
}

// Loose "am I repeating myself" detector for small models that get stuck on one sentence.
internal static class GroupChatDedupe
{
    internal static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new System.Text.StringBuilder(text.Length);
        foreach (char ch in text)
            if (char.IsLetterOrDigit(ch) || ch >= 0x4E00 && ch <= 0x9FFF) sb.Append(char.ToLowerInvariant(ch));
        return sb.ToString();
    }

    internal static bool IsTooSimilar(string? candidate, string? previous)
    {
        string a = Normalize(candidate), b = Normalize(previous);
        if (a.Length == 0 || b.Length == 0) return false;
        if (a == b) return true;
        if (a.Length >= 4 && b.Length >= 4 && (a.Contains(b) || b.Contains(a))) return true;
        // character bigram Jaccard
        var sa = Bigrams(a); var sb2 = Bigrams(b);
        if (sa.Count == 0 || sb2.Count == 0) return false;
        int inter = 0;
        foreach (var g in sa) if (sb2.Contains(g)) inter++;
        double jaccard = (double)inter / (sa.Count + sb2.Count - inter);
        return jaccard >= 0.62;
    }

    internal static bool MatchesAny(string? candidate, IEnumerable<string> previous)
    {
        foreach (var p in previous)
            if (IsTooSimilar(candidate, p)) return true;
        return false;
    }

    private static HashSet<string> Bigrams(string s)
    {
        var set = new HashSet<string>();
        for (int i = 0; i + 1 < s.Length; i++) set.Add(s.Substring(i, 2));
        return set;
    }
}

internal static class RegexPatterns
{
    internal static readonly System.Text.RegularExpressions.Regex ThinkTag = new(@"<think>[\s\S]*?</think>", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    internal static readonly System.Text.RegularExpressions.Regex CodeFence = new(@"```[a-zA-Z]*|```");
    internal static readonly System.Text.RegularExpressions.Regex EmotionField = new("\"(?:emotion|mood|情绪|表情)\"\\s*[:：]\\s*\"([^\"]+)\"", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    internal static readonly System.Text.RegularExpressions.Regex LineField = new("\"(?:line|text|say|reply|content|speech|台词|内容)\"\\s*[:：]\\s*\"([^\"]+)\"", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    internal static readonly System.Text.RegularExpressions.Regex LabelLine = new(@"^\s*(?:emotion|mood|情绪|表情|line|text|台词|内容)\s*[:：]", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    internal static readonly System.Text.RegularExpressions.Regex SpeakerPrefix = new(@"^\s*(?:鱼鱼|本鱼|大小姐|Claude|claude|DeepSeek|deepseek|助手)\s*[：:]\s*");
    internal static readonly System.Text.RegularExpressions.Regex Whitespace = new(@"\s+");
}
