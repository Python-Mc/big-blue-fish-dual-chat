using System;
using System.IO;
using System.Linq;
using System.Windows.Threading;

namespace BigBlueFish.Windows;

// Group-chat fork: wires the dual-persona group chat, the Claude chibi pet window, and the fish's
// group reactions into the original companion window. Kept in its own partial file so upstream
// code stays easy to diff.
public partial class MainWindow
{
    private GroupChatStore groupStore = null!;
    private GroupChatDirector groupChat = null!;
    private HotTopicsService? hotTopics;
    private ScreenAwarenessService? screenAwareness;
    private ClaudePetWindow? claudePet;
    private GroupChatInputWindow? groupInput;
    private DateTime nextFishStroll = DateTime.UtcNow.AddSeconds(25);
    private bool fishPortalBusy;

    private void InitializeGroupChat()
    {
        string path = Path.Combine(Environment.CurrentDirectory, "group-chat.json");
        groupStore = GroupChatStore.Read(path);
        hotTopics = new HotTopicsService(
            Path.Combine(Environment.CurrentDirectory, "hot-topics.json"),
            Path.Combine(Environment.CurrentDirectory, "cache", "edge-hot-profile"));
        screenAwareness = new ScreenAwarenessService(Path.Combine(Environment.CurrentDirectory, "screen-last.png"));
        groupChat = new GroupChatDirector(groupStore, brain, () => preferences,
            GroupChatAvailable, FishGroupSpeak, ClaudeGroupSpeak, hotTopics, screenAwareness);
        nextFishStroll = DateTime.UtcNow.AddSeconds(20);
    }

    private bool GroupChatAvailable()
    {
        return !companionClosed && !exitAnimation && !hiddenByUser && !fullscreenHidden
            && preferences.ModelEnabled && brain.ModelAvailable && brain.CanRunOnCurrentPower
            && modelInstaller == null;
    }

    private void InitializeClaudePet()
    {
        if (claudePet != null || groupStore == null) return;
        claudePet = new ClaudePetWindow(
            () => preferences.Scale,
            () => preferences.BubbleScale,
            () => groupStore?.PortalEnabled == true,
            OpenGroupChatInput,
            OpenCompanionSettings,
            () => SetClaudeVisible(false),
            (left, top) =>
            {
                groupStore.ClaudeLeft = left;
                groupStore.ClaudeTop = top;
                groupStore.Save();
            });
        claudePet.SetInitialPosition(groupStore.ClaudeLeft, groupStore.ClaudeTop);
        SyncClaudeVisibility();
    }

    private void SyncClaudeVisibility()
    {
        if (claudePet == null || groupStore == null) return;
        bool show = groupStore.Enabled && groupStore.ClaudeVisible && !hiddenByUser && !fullscreenHidden && !exitAnimation && !companionClosed;
        if (show != claudePet.IsVisible) claudePet.ShowPet(show);
    }

    private void SetClaudeVisible(bool visible)
    {
        if (groupStore == null) return;
        bool wasVisible = groupStore.ClaudeVisible;
        groupStore.ClaudeVisible = visible;
        groupStore.Save();
        if (!visible)
        {
            claudePet?.NotifyBubbleClosed();
            if (wasVisible)
                ShowCompanionNotice("主人，大小姐先躲起来啦～想叫她回来：右键鱼鱼、托盘菜单，或群聊窗里勾选「显示大小姐」就行。", manual: true);
        }
        else if (wasVisible == false)
        {
            claudePet?.PrepareShow();
        }
        SyncClaudeVisibility();
        if (visible && claudePet != null)
        {
            claudePet.Topmost = true;
            claudePet.PrepareShow();
            groupInput?.RefreshClaudeToggle();
        }
    }

    private void ToggleClaudeVisible() => SetClaudeVisible(!(groupStore?.ClaudeVisible ?? false));

    private void TickGroupChat(DateTime now)
    {
        if (groupStore == null || groupChat == null) return;
        if (claudePet != null)
        {
            bool show = groupStore.Enabled && groupStore.ClaudeVisible && !hiddenByUser && !fullscreenHidden && !exitAnimation && !companionClosed;
            if (show != claudePet.IsVisible) claudePet.ShowPet(show);
        }
        if (App.Args.Contains("--test-mode") && (now - lastGroupDiag).TotalSeconds >= 1)
        {
            lastGroupDiag = now;
            try
            {
                var last = groupStore.History.Count > 0 ? groupStore.History[groupStore.History.Count - 1] : null;
                File.WriteAllText("group-status.json", System.Text.Json.JsonSerializer.Serialize(new
                {
                    claudeVisible = claudePet?.IsVisible == true,
                    claudeLeft = claudePet?.Left,
                    claudeTop = claudePet?.Top,
                    claudeSprite = claudePet?.CurrentSprite,
                    claudeWalking = claudePet?.IsWalking == true,
                    portalEnabled = groupStore.PortalEnabled,
                    multiScreen = PortalScreens.HasMultiple(),
                    idleSeconds = groupStore.IdleSeconds,
                    modelPid = brain.RunnerPid,
                    modelMemMb = brain.RunnerMemoryMb,
                    geoStatus = weatherGeoStatus,
                    hotTopicsEnabled = groupStore.HotTopicsEnabled,
                    hotCount = hotTopics?.Current.Count ?? 0,
                    hotUpdated = hotTopics?.UpdatedText ?? "",
                    hotError = hotTopics?.LastError,
                    screenEnabled = groupStore.ScreenAwarenessEnabled,
                    screenIntervalSeconds = groupStore.ScreenIntervalSeconds,
                    screenUpdated = screenAwareness?.UpdatedText ?? "",
                    screenDesktop = screenAwareness?.OnDesktop == true,
                    screenObserving = screenAwareness?.IsObserving == true,
                    screenError = screenAwareness?.LastError,
                    screenSummary = screenAwareness?.DebugSummary(),
                    generating = groupChat.Generating,
                    count = groupStore.History.Count,
                    summary = groupStore.Summary,
                    lastSpeaker = last?.Speaker,
                    lastText = last?.Text,
                    lastEmotion = last?.Emotion,
                    inputOpen = groupInput?.IsVisible == true
                }, new System.Text.Json.JsonSerializerOptions
                {
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                }));
            }
            catch (IOException) { }
        }
        if (!groupStore.Enabled || companionClosed || exitAnimation) return;
        if (!companionReady) return;
        groupChat.Tick(now);
        MaybeFishStroll(now);
    }

    private DateTime lastGroupDiag = DateTime.MinValue;

    // ---------- fish reactions ----------

    private void FishGroupSpeak(string text, string emotion)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => FishGroupSpeak(text, emotion)); return; }
        if (companionClosed || exitAnimation || text.Length == 0) return;
        if (hiddenByUser || fullscreenHidden) RestoreCompanion();
        FishPlayEmotion(emotion);
        ShowCompanionBubble(text, agentTriggered: true);
    }

    private void FishPlayEmotion(string emotion)
    {
        if (!companionReady || sleeping || exitAnimation || PuppetActive || animationPolicy == null) return;
        if (animationPhase is "Outbound" or "Return" or "Drag" or "BetweenMoves") return;
        string id = GroupChatEmotions.FishAnimations.TryGetValue(GroupChatEmotions.Normalize(emotion), out var anim) ? anim : "东张西望";
        var rule = animationPolicy.Rules.FirstOrDefault(r => r.Id == id);
        if (rule == null) return;
        CancelMovement();
        PlayAnimation(rule, "GroupReaction");
    }

    private void MaybeFishStroll(DateTime now)
    {
        if (now < nextFishStroll) return;
        if (sleeping || dragging || hiddenByUser || fullscreenHidden || companionSettings != null || PuppetActive) return;
        if (animationPhase is not ("Idle" or "BetweenMoves")) return;
        nextFishStroll = now.AddSeconds(38 + companionRandom.Next(46));
        if (groupStore.PortalEnabled && PortalScreens.HasMultiple() && !fishPortalBusy && companionRandom.NextDouble() < 0.28)
        {
            _ = FishPortalTravelAsync();
            return;
        }
        FishStroll();
    }

    // Cross-screen teleport for the fish: a portal opens over her spot, she hops to the neighbouring
    // monitor while the portal is open, then the portal closes.
    private async System.Threading.Tasks.Task FishPortalTravelAsync()
    {
        if (fishPortalBusy || !PortalScreens.HasMultiple()) return;
        fishPortalBusy = true;
        try
        {
            var cur = PortalScreens.ScreenOf(this);
            int dir = companionRandom.NextDouble() < 0.5 ? -1 : 1;
            var target = PortalScreens.Neighbor(cur, dir);
            if (target == null) { FishStroll(); return; }
            CancelMovement();
            double size = Math.Max(Height * 0.82, 210);
            double cx = Left + Width / 2 - size / 2;
            double cy = Top + Height * 0.55 - size / 2;
            var dest = PortalScreens.WorkAreaDip(this, target);
            double destLeft = dir > 0 ? dest.Left + 12 : Math.Max(dest.Left, dest.Right - Width - 12);
            double destTop = Math.Clamp(Top, dest.Top, Math.Max(dest.Top, dest.Bottom - Height));
            await PortalOverlayWindow.PlayAsync(cx, cy, size, () =>
            {
                Left = destLeft;
                Top = destTop;
                ClampCompanion();
                preferences.Left = Left;
                preferences.Top = Top;
                preferences.Save();
            });
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        finally { fishPortalBusy = false; }
    }

    // Walk out by 110-220 px using an existing walking clip, then the original state machine brings her back.
    private void FishStroll()
    {
        var walkRules = animationPolicy.Rules.Where(r => r.MoveKind != null).ToArray();
        if (walkRules.Length == 0) return;
        var rule = walkRules[companionRandom.Next(walkRules.Length)];
        CancelMovement();
        movementRule = rule;
        movementOrigin = new System.Windows.Point(Left, Top);
        movementStart = Left;
        double distance = (110 + companionRandom.NextDouble() * 110) * preferences.Scale;
        double sign = companionRandom.NextDouble() < 0.5 ? -1 : 1;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            Left = movementStart + sign * distance;
            ClampCompanion();
            movementEnd = Left;
            if (Math.Abs(movementEnd - movementStart) >= 25) break;
            sign = -sign;
        }
        Left = movementStart;
        if (Math.Abs(movementEnd - movementStart) < 25) { movementRule = null; return; }
        movementMirrored = movementEnd > movementStart;
        PlayAnimation(rule, "Outbound", movementMirrored);
    }

    // ---------- Claude reactions ----------

    private async System.Threading.Tasks.Task RunHotTopicsTestAsync()
    {
        if (hotTopics == null) return;
        bool ok = await hotTopics.ForceRefreshAsync();
        try
        {
            File.WriteAllText("hot-topics-result.json", System.Text.Json.JsonSerializer.Serialize(new
            {
                ok,
                count = hotTopics.Current.Count,
                updated = hotTopics.UpdatedText,
                error = hotTopics.LastError,
                titles = hotTopics.Current.Select(x => x.Title).ToArray(),
                descs = hotTopics.Current.Select(x => x.Desc).ToArray()
            }, new System.Text.Json.JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }));
        }
        catch (IOException) { }
    }

    private async System.Threading.Tasks.Task RunScreenTestAsync()
    {
        if (screenAwareness == null) return;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        bool ok = await screenAwareness.ForceObserveAsync();
        sw.Stop();
        try
        {
            File.WriteAllText("screen-result.json", System.Text.Json.JsonSerializer.Serialize(new
            {
                ok,
                updated = screenAwareness.UpdatedText,
                desktop = screenAwareness.OnDesktop,
                wordCount = screenAwareness.Snapshot?.WordCount ?? 0,
                width = screenAwareness.Snapshot?.Width ?? 0,
                height = screenAwareness.Snapshot?.Height ?? 0,
                elapsedMs = Math.Round(sw.Elapsed.TotalMilliseconds),
                error = screenAwareness.LastError,
                summary = screenAwareness.DebugSummary(),
                promptBlock = screenAwareness.BuildPromptBlock()
            }, new System.Text.Json.JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }));
        }
        catch (IOException) { }
    }

    private void ClaudeGroupSpeak(string text, string emotion)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => ClaudeGroupSpeak(text, emotion)); return; }
        if (claudePet == null || text.Length == 0) return;
        if (!claudePet.IsVisible)
        {
            if (groupStore.Enabled && groupStore.ClaudeVisible) { claudePet.PrepareShow(); claudePet.ShowPet(true); }
            else return;
        }
        claudePet.Speak(text, emotion);
    }

    // ---------- group chat input ----------

    internal void OpenGroupChatInput()
    {
        if (groupChat == null) return;
        if (groupInput == null) groupInput = new GroupChatInputWindow(groupChat, SetClaudeVisible, () => groupStore.ClaudeVisible);
        groupInput.ShowInput();
    }

    private void ShutdownGroupChat()
    {
        groupChat?.Shutdown();
        try { groupInput?.ShutdownClose(); } catch (InvalidOperationException) { }
        groupInput = null;
        try { claudePet?.Close(); } catch (InvalidOperationException) { }
        claudePet = null;
    }
}
