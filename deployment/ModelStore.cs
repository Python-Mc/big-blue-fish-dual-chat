using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BigBlueFish.Deployment;

internal sealed record ModelSource(string Id, string Label, string FileName, string Url, string Page, string Sha256, long SizeBytes = 0);

/// <summary>一台可选本地模型：安装包不再内置任何 GGUF，全部由安装向导/设置按需下载并做 SHA256 校验。</summary>
internal sealed record ModelOption(string Id, string Tier, string Name, string FileName, long SizeBytes, int MinRamGB, ModelSource[] Sources, string Note)
{
    internal ModelSource Primary => Sources[0];
    internal string Title => Tier + " · " + Name + "（" + FormatSize(SizeBytes) + "）";
    internal string Detail => Note + " · 建议内存 " + MinRamGB + "GB 起 · 文件 " + FileName;

    internal static string FormatSize(long bytes) => bytes >= 1024L * 1024 * 1024
        ? (bytes / (1024.0 * 1024 * 1024)).ToString("0.0#") + " GB"
        : (bytes / (1024.0 * 1024)).ToString("0") + " MB";
}

internal static class ModelStore
{
    internal const string SelectionName = "model-selection.json";
    private const string ModelScope2B = "https://modelscope.cn/models/diodel/Qwen3.5-2B-Q4_K_M-GGUF";
    private const string ModelScope4B = "https://modelscope.cn/models/unsloth/Qwen3.5-4B-GGUF";
    private const string ModelScopeDs15 = "https://modelscope.cn/models/lmstudio-community/DeepSeek-R1-Distill-Qwen-1.5B-GGUF";
    private const string ModelScopeDs7 = "https://modelscope.cn/models/lmstudio-community/DeepSeek-R1-Distill-Qwen-7B-GGUF";
    private const string HfDs15 = "https://huggingface.co/lmstudio-community/DeepSeek-R1-Distill-Qwen-1.5B-GGUF";
    private const string HfDs7 = "https://huggingface.co/lmstudio-community/DeepSeek-R1-Distill-Qwen-7B-GGUF";
    private const string Hf4B = "https://huggingface.co/unsloth/Qwen3.5-4B-GGUF";

    private static ModelSource MS(string label, string repo, string revision, string file, string sha, long size) =>
        new("modelscope", label, file, repo + "/resolve/" + revision + "/" + file, repo + "/files", sha, size);

    private static ModelSource HF(string label, string repo, string file, string sha, long size) =>
        new("huggingface", label, file, repo + "/resolve/main/" + file, repo + "/tree/main", sha, size);

    internal static readonly ModelOption[] Catalog =
    [
        new("qwen35-2b", "轻量 2B", "Qwen3.5-2B Q4_K_M", "qwen3-5-2B-Q4_K_M.gguf", 1270808448, 8,
        [
            MS("国内源 · ModelScope（推荐）", ModelScope2B, "60ae3020cd5653cc87fdbc22d5ad45c59a5d9c69", "qwen3-5-2B-Q4_K_M.gguf",
                "3973c144eb7a185f7d54551a28622fcd0cf293fcbad078817e38bd979a4d69f2", 1270808448)
        ], "低配笔电首选，加载快、占内存少，适合日常闲聊"),
        new("qwen35-4b-q3", "增强 3B 档", "Qwen3.5-4B Q3_K_M", "Qwen3.5-4B-Q3_K_M.gguf", 2293388448, 12,
        [
            MS("国内源 · ModelScope（推荐）", ModelScope4B, "167b4afc359863325cb4164418c715421b4e9118", "Qwen3.5-4B-Q3_K_M.gguf",
                "d6981ab4d77ba712b48ef69d69042d75b5e39b9dce5fb5a5b054fd08e06afb95", 2293388448),
            HF("海外回退 · Hugging Face", Hf4B, "Qwen3.5-4B-Q3_K_M.gguf",
                "d6981ab4d77ba712b48ef69d69042d75b5e39b9dce5fb5a5b054fd08e06afb95", 2293388448)
        ], "Qwen3.5 没有原生 3B，这一档是同代 4B 的 Q3_K_M 量化，答主问题更稳；8GB 内存建议选 2B"),
        new("deepseek-r1-1.5b", "大肥鱼本家轻量", "DeepSeek-R1-Distill-Qwen-1.5B Q4_K_M", "DeepSeek-R1-Distill-Qwen-1.5B-Q4_K_M.gguf", 1117320512, 8,
        [
            MS("国内源 · ModelScope（推荐）", ModelScopeDs15, "246f3a4c58bd9573c4b11c96049c04bdc77a4dda", "DeepSeek-R1-Distill-Qwen-1.5B-Q4_K_M.gguf",
                "c3db87e9a0985c61896a03734ecce62b2eff21358da66753f840b0d287b57811", 1117320512),
            HF("海外回退 · Hugging Face", HfDs15, "DeepSeek-R1-Distill-Qwen-1.5B-Q4_K_M.gguf",
                "c3db87e9a0985c61896a03734ecce62b2eff21358da66753f840b0d287b57811", 1117320512)
        ], "DeepSeek 蒸馏系列，鱼鱼的本家风味，体积最小"),
        new("deepseek-r1-7b", "大肥鱼本家增强", "DeepSeek-R1-Distill-Qwen-7B Q4_K_M", "DeepSeek-R1-Distill-Qwen-7B-Q4_K_M.gguf", 4683073216, 16,
        [
            MS("国内源 · ModelScope（推荐）", ModelScopeDs7, "b07a39734cf00bd48ea5d0e6cf319485e42e5dc9", "DeepSeek-R1-Distill-Qwen-7B-Q4_K_M.gguf",
                "16bba29e220550acfe6e8981cfd76b607ae00d8568bef711ff6c0455ddb322b8", 4683073216),
            HF("海外回退 · Hugging Face", HfDs7, "DeepSeek-R1-Distill-Qwen-7B-Q4_K_M.gguf",
                "16bba29e220550acfe6e8981cfd76b607ae00d8568bef711ff6c0455ddb322b8", 4683073216)
        ], "仅有独立显卡或 16GB 以上内存的大主机适合；日常不推荐")
    ];

    internal static IEnumerable<ModelSource> AllSources => Catalog.SelectMany(o => o.Sources);

    // Compatibility aliases for older maintenance code paths.
    internal static ModelSource HuggingFace => Catalog[0].Primary;
    internal static ModelSource Domestic => Catalog[0].Primary;
    internal static ModelSource[] Sources => Catalog.SelectMany(o => o.Sources).ToArray();

    internal static ModelOption? Find(string? id) => Catalog.FirstOrDefault(o => o.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    internal static ModelOption? FindByFileName(string? fileName) => Catalog.FirstOrDefault(o => o.FileName.Equals(fileName, StringComparison.OrdinalIgnoreCase));

    internal static ModelOption? FindByHash(string? sha256) => sha256 == null ? null : Catalog.FirstOrDefault(o => o.Sources.Any(s => s.Sha256.Equals(sha256, StringComparison.OrdinalIgnoreCase)));

    internal static ModelSource? FindSource(string? sha256) => sha256 == null ? null : AllSources.FirstOrDefault(s => s.Sha256.Equals(sha256, StringComparison.OrdinalIgnoreCase));

    internal sealed record Selection(string Source, string? FileName, string? Sha256);

    internal static Selection? ReadSelection(string directory)
    {
        try { return JsonSerializer.Deserialize<Selection>(File.ReadAllText(Path.Combine(directory, SelectionName))); }
        catch { return null; }
    }

    internal static string? Resolve(string directory)
    {
        var selection = ReadSelection(directory);
        if (selection?.Source == "none") return null;
        if (selection?.FileName is { } selected)
        {
            // Selected files are imported into models; preserve their actual filename.
            if (Path.GetFileName(selected) != selected) return null;
            var path = Path.Combine(directory, "models", selected);
            return IsGguf(path) ? path : null;
        }
        foreach (var name in Catalog.Select(o => o.FileName))
        {
            var path = Path.Combine(directory, "models", name);
            if (IsGguf(path)) return path;
        }
        return null;
    }

    internal static bool IsGguf(string path)
    {
        try
        {
            using var input = File.OpenRead(path);
            if (input.Length < 24) return false;
            using var reader = new BinaryReader(input);
            return reader.ReadUInt32() == 0x46554747 && reader.ReadUInt32() > 0
                && reader.ReadUInt64() > 0 && reader.ReadUInt64() > 0;
        }
        catch { return false; }
    }

    internal static void Save(string directory, Selection selection)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, SelectionName);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(selection));
        File.Move(path + ".tmp", path, true);
    }

    internal static async Task<string> Hash(string path, CancellationToken token = default)
    {
        await using var input = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(input, token)).ToLowerInvariant();
    }

    internal static bool Expected(string hash) => AllSources.Any(s => hash.Equals(s.Sha256, StringComparison.OrdinalIgnoreCase));

    internal static void DiscardPartial(string directory, ModelSource source)
    {
        if (Path.GetFileName(source.FileName) != source.FileName || string.IsNullOrWhiteSpace(source.FileName))
            throw new InvalidDataException("模型文件名无效。");
        File.Delete(Path.Combine(Path.GetFullPath(directory), "models", source.FileName) + ".partial");
    }

    internal static async Task Import(string directory, string sourcePath, string hash, CancellationToken token = default)
    {
        if (!IsGguf(sourcePath)) throw new InvalidDataException("请选择有效的 GGUF 模型文件。");
        var folder = Path.Combine(directory, "models"); Directory.CreateDirectory(folder);
        var name = Path.GetFileName(sourcePath);
        var destination = Path.Combine(folder, name);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!Path.GetFullPath(sourcePath).Equals(Path.GetFullPath(destination), comparison))
        {
            var partial = destination + ".importing";
            await using (var source = File.OpenRead(sourcePath))
            await using (var output = File.Create(partial)) await source.CopyToAsync(output, token);
            if (!IsGguf(partial) || await Hash(partial, token) != hash)
                throw new InvalidDataException("模型文件复制未完成，请重试。");
            File.Move(partial, destination, true);
        }
        var known = FindByHash(hash);
        Save(directory, new Selection(known?.Id ?? "manual", name, hash));
    }
}
