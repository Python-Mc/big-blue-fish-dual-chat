using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Button = System.Windows.Controls.Button;
using ProgressBar = System.Windows.Controls.ProgressBar;
using RadioButton = System.Windows.Controls.RadioButton;
using TextBox = System.Windows.Controls.TextBox;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;

namespace BigBlueFish.Deployment;

/// <summary>
/// 安装向导/设置里的在线模型选装窗口：安装包本身不再内置 GGUF，这里列出 2B、4B(Q3_K_M，即“3B档”)、
/// DeepSeek 1.5B 与 7B 四个选项，点击后从 ModelScope（失败时自动试 Hugging Face）下载并做 SHA256 校验。
/// </summary>
internal sealed class ModelInstallWindow : ModernWindow
{
    private readonly string directory;
    private readonly List<(RadioButton Button, ModelOption Option)> options = new();
    private readonly RadioButton manual = new() { Content = "手动安装", GroupName = "ModelChoice" };
    private readonly StackPanel manualPanel = new();
    private readonly TextBlock status = ModernUI.Text("");
    private readonly TextBlock selectedHint = ModernUI.Text("");
    private readonly ProgressBar progress = new();
    private readonly Button install;
    private readonly Button skip;
    private readonly Button abandon;
    private bool abandonRequested;
    private CancellationTokenSource? download;
    private CancellationTokenSource? importing;
    private bool succeeded;
    private bool busy;
    private bool closeRequested, closed;
    private readonly HttpClient? client;
    private readonly Action<string>? openAddress;
    private ModelOption? activeOption;
    private bool autoStartPending;
    internal bool Completed { get; private set; }
    internal string? SelectedModelId { get; private set; }

    internal ModelInstallWindow(string installationDirectory, HttpClient? client = null, Action<string>? openAddress = null, string? presetModelId = null, bool autoStart = false)
        : base("选择并安装本地模型", "安装包不内置模型，按需下载", "本安装包不携带任何 GGUF 模型，避免安装包过大。请按电脑配置选择一个模型在线下载（全部来自 ModelScope，失败会自动尝试 Hugging Face 备用源，下载后做 SHA256 校验）。以后可以在“设置 → 安装模型”里随时切换。", 700, 760)
    {
        this.client = client; this.openAddress = openAddress;
        directory = Path.GetFullPath(installationDirectory); Directory.CreateDirectory(Path.Combine(directory, "models"));
        autoStartPending = autoStart;

        foreach (var option in ModelStore.Catalog)
        {
            var radio = new RadioButton { Content = option.Title, GroupName = "ModelChoice", Margin = new Thickness(0, 8, 0, 2) };
            var detail = new TextBlock { Text = option.Detail, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(24, 0, 0, 6), Foreground = System.Windows.Media.Brushes.SlateGray };
            Body.Children.Add(radio);
            Body.Children.Add(detail);
            options.Add((radio, option));
            radio.Checked += (_, _) => { SetManual(false); RefreshDownloadAction(); };
        }

        manual.GroupName = "ModelChoice";
        manual.Checked += (_, _) => SetManual(true);
        Body.Children.Add(manual);
        Body.Children.Add(selectedHint);
        manualPanel.Children.Add(ModernUI.Text("请把下载好的 GGUF 模型放入下面的文件夹，然后点“检查并继续”："));
        manualPanel.Children.Add(new TextBox { Text = Path.Combine(directory, "models"), IsReadOnly = true, TextWrapping = TextWrapping.Wrap });
        var links = new WrapPanel();
        links.Children.Add(ModernUI.Button("打开模型文件夹", () => Open(Path.Combine(directory, "models"))));
        links.Children.Add(ModernUI.Button("打开模型下载页", () => Open(options[0].Option.Primary.Page)));
        links.Children.Add(ModernUI.Button("选择已下载文件", async () => await PickFile()));
        manualPanel.Children.Add(links);
        manualPanel.Visibility = Visibility.Collapsed;
        Body.Children.Add(manualPanel);
        Body.Children.Add(progress);
        Body.Children.Add(status);

        skip = ModernUI.Button("先无模型启动", () => FinishWithoutModel());
        install = ModernUI.Button("下载并安装", async () => await Install(), true);
        abandon = ModernUI.Button("放弃下载", AbandonDownload);
        abandon.Visibility = Visibility.Collapsed;
        Actions.Children.Add(skip); Actions.Children.Add(abandon); Actions.Children.Add(install);

        Closing += (_, e) =>
        {
            if (busy && !succeeded) { closeRequested = true; download?.Cancel(); importing?.Cancel(); e.Cancel = true; status.Text = "正在停止并保留进度…"; }
        };
        Closed += (_, _) => { closed = true; download?.Cancel(); importing?.Cancel(); };

        // 恢复上次未下完的选项优先；没有则用预设（安装器传入），否则选 2B。
        var pending = ModelStore.Catalog.Where(o => File.Exists(Path.Combine(directory, "models", o.FileName) + ".partial"))
            .OrderByDescending(o => File.GetLastWriteTimeUtc(Path.Combine(directory, "models", o.FileName) + ".partial")).FirstOrDefault();
        var preset = ModelStore.Find(presetModelId) ?? ModelStore.Find(ModelStore.ReadSelection(directory)?.Source);
        var initial = pending ?? preset ?? ModelStore.Catalog[0];
        foreach (var (button, option) in options)
            button.IsChecked = option.Id == initial.Id;
        if (preset != null && preset.Id == initial.Id && File.Exists(Path.Combine(directory, "models", initial.FileName)))
            autoStartPending = false;
        RefreshDownloadAction();
        Loaded += async (_, _) =>
        {
            if (autoStartPending && !busy && !closed)
            {
                autoStartPending = false;
                await Task.Delay(350);
                if (!closed && !busy) await Install();
            }
        };
    }

    private ModelOption? Selected => options.FirstOrDefault(x => x.Button.IsChecked == true).Option;

    private void AbandonDownload()
    {
        var active = download;
        if (active == null || active.IsCancellationRequested || abandonRequested) return;
        abandon.IsEnabled = false;
        var option = activeOption;
        int choice = ModernUI.Choice(this, "放弃本次下载？", "会删除这个模型已经下好的部分文件，之后可以在设置里重新下载。", "放弃下载", "继续下载");
        if (closed || closeRequested || succeeded || download != active) return;
        if (choice == 0)
        {
            abandonRequested = true; status.Text = "正在停止下载并清理未完成的文件…"; active.Cancel();
        }
        else RefreshDownloadAction();
    }

    internal void RequestClose()
    {
        if (closed) return;
        closeRequested = true; download?.Cancel(); importing?.Cancel();
        foreach (Window child in OwnedWindows.Cast<Window>().ToArray()) child.Close();
        Close();
    }

    private void RefreshDownloadAction()
    {
        var option = Selected;
        SelectedModelId = option?.Id ?? (manual.IsChecked == true ? "manual" : null);
        selectedHint.Text = option != null
            ? "将下载：" + option.FileName + " · 主源 " + option.Sources[0].Label + (option.Sources.Length > 1 ? "（失败自动切换备用源）" : "") + " · 下载完成后 SHA256 校验。"
            : "手动安装：只支持 GGUF 文件，模型质量与许可需自行确认。";
        if (busy) return;
        if (manual.IsChecked == true) { install.Content = "我已放好，检查并继续"; abandon.Visibility = Visibility.Collapsed; return; }
        if (option != null)
        {
            var path = Path.Combine(directory, "models", option.FileName);
            CleanZeroPartial(path);
            install.Content = File.Exists(path + ".partial") ? "继续下载" : "下载并安装";
        }
        abandon.Visibility = download != null ? Visibility.Visible : Visibility.Collapsed;
        abandon.IsEnabled = download != null && !download.IsCancellationRequested && !abandonRequested;
    }

    private static void CleanZeroPartial(string path)
    {
        try { var p = path + ".partial"; if (File.Exists(p) && new FileInfo(p).Length == 0) File.Delete(p); } catch (IOException) { }
    }

    private void Open(string address)
    {
        try { if (openAddress != null) openAddress(address); else Process.Start(new ProcessStartInfo(address) { UseShellExecute = true }); }
        catch (Exception error) { ModernUI.Error(this, "未能打开", error); }
    }

    private void SetManual(bool value)
    {
        manualPanel.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        RefreshDownloadAction();
        if (value) Open(options[0].Option.Primary.Page);
    }

    private void SetBusy(bool busy)
    {
        this.busy = busy;
        if (closed) return;
        foreach (var (button, _) in options) button.IsEnabled = !busy;
        manual.IsEnabled = install.IsEnabled = skip.IsEnabled = !busy;
        manualPanel.IsEnabled = !busy;
        RefreshDownloadAction();
    }

    private void FinishWithoutModel()
    {
        ModelStore.Save(directory, new ModelStore.Selection("none", null, null));
        Completed = true; succeeded = true; Close();
    }

    private async Task PickFile()
    {
        var picker = new OpenFileDialog { Filter = "GGUF 模型 (*.gguf)|*.gguf|所有文件 (*.*)|*.*", InitialDirectory = Path.Combine(directory, "models"), CheckFileExists = true };
        if (picker.ShowDialog(this) == true && !closed && !closeRequested) await Import(picker.FileName);
    }

    private async Task Import(string path)
    {
        if (busy || closed || closeRequested) return;
        using var cancellation = new CancellationTokenSource(); importing = cancellation;
        SetBusy(true);
        try
        {
            if (!ModelStore.IsGguf(path)) throw new InvalidDataException("请选择有效的 GGUF 模型文件。");
            status.Text = "正在检查模型…"; progress.IsIndeterminate = true;
            var hash = await ModelStore.Hash(path, cancellation.Token);
            progress.IsIndeterminate = false;
            if (!ModelStore.Expected(hash) && ModernUI.Choice(this, "使用此模型？", "这不是本软件目录内的官方模型，您可以尝试使用，但稳定性无法保证", "继续使用", "取消") != 0) return;
            cancellation.Token.ThrowIfCancellationRequested();
            await ModelStore.Import(directory, path, hash, cancellation.Token);
            SelectedModelId = ModelStore.FindByHash(hash)?.Id ?? "manual";
            Completed = true; succeeded = true; Close();
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { if (!closed && !closeRequested) ModernUI.Error(this, "模型安装未完成", error); }
        finally { importing = null; progress.IsIndeterminate = false; SetBusy(false); if (closeRequested && !closed) Close(); }
    }

    private async Task Install()
    {
        if (busy || closed || closeRequested) return;
        if (manual.IsChecked == true)
        {
            var files = Directory.GetFiles(Path.Combine(directory, "models"), "*.gguf").Where(p => !Path.GetFileName(p).Contains("mmproj", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (files.Length == 1) await Import(files[0]); else await PickFile();
            return;
        }
        var option = Selected;
        if (option == null) return;
        activeOption = option;
        abandonRequested = false;
        download = new CancellationTokenSource(); SetBusy(true);
        Exception? lastError = null;
        try
        {
            var path = Path.Combine(directory, "models", option.FileName);
            foreach (var source in option.Sources)
            {
                download.Token.ThrowIfCancellationRequested();
                try
                {
                    status.Text = "正在从" + source.Label + "下载 " + option.Name + "…";
                    await ArtifactDownload.Download(source.Url, path, source.Sha256,
                        new Progress<ArtifactDownload.Progress>(p => { if (closed || closeRequested || download?.IsCancellationRequested != false) return; progress.Value = p.Percent; status.Text = option.Name + " · " + source.Label + "\n" + p; }), download.Token, client);
                    download.Token.ThrowIfCancellationRequested();
                    if (!ModelStore.IsGguf(path)) throw new InvalidDataException("下载文件不是有效的 GGUF 模型。");
                    ModelStore.Save(directory, new ModelStore.Selection(option.Id, option.FileName, source.Sha256));
                    SelectedModelId = option.Id;
                    Completed = true; succeeded = true; Close();
                    return;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception error)
                {
                    lastError = error;
                    if (source != option.Sources[^1]) status.Text = source.Label + "下载失败，正在尝试备用源…";
                }
            }
            throw lastError ?? new IOException("所有下载源均不可用。");
        }
        catch (OperationCanceledException) { if (!closed && !closeRequested && !abandonRequested) status.Text = "下载已停止，已有进度已保留，下次可点“继续下载”。"; }
        catch (Exception error)
        {
            if (closed || closeRequested || abandonRequested) return;
            int choice = ModernUI.Choice(this, "模型下载未完成", "原因：" + error.Message + "\n您可以检查网络后重试、改用手动安装，或先无模型启动。", "重试", "手动安装模型", "无模型启动");
            if (choice == 0) _ = Dispatcher.BeginInvoke(new Action(async () => await Install()));
            else if (choice == 1) { manual.IsChecked = true; }
            else if (choice == 2) FinishWithoutModel();
        }
        finally
        {
            download.Dispose(); download = null;
            bool discard = abandonRequested;
            abandonRequested = false;
            if (discard && option != null)
            {
                try { ModelStore.DiscardPartial(directory, option.Primary); }
                catch (Exception error)
                {
                    discard = false;
                    if (!closed && !closeRequested) ModernUI.Error(this, "未能清理未完成的下载", error);
                }
            }
            activeOption = null;
            SetBusy(false);
            if (closeRequested && !closed) Close();
            else if (discard && !closed) { progress.Value = 0; status.Text = "已放弃下载，可以重新选择模型。"; RefreshDownloadAction(); }
        }
    }
}
