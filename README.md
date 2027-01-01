# 大肥鱼 × Claude 大小姐 · 双人格桌宠

> 基于上游 [Bai-Cute/big-blue-fish-desktop-pet](https://github.com/Bai-Cute/big-blue-fish-desktop-pet) 1.2.0 的社区改版：把软萌贪吃的「大肥鱼」和优雅傲娇的「Claude 大小姐」一起请到桌面上，只使用 Q 版形象，支持双人群聊、跨屏传送门、今日热点、看屏幕 OCR 与本地推理。

这不是上游仓库的镜像，也不是把原版 README 换个标题。下面写的都是**本改版实际新增/改动的内容**；上游原有功能（天气、新闻、106 个鱼鱼动作、冬装、MCP/ACP 等）保留在程序里，但本项目的主线是双人格互动。

## 下载安装（v1.2.2 正式版）

前往 Release 下载安装程序：

**<https://github.com/Python-Mc/big-blue-fish-dual-chat/releases/tag/v1.2.2>**

| 文件 | 说明 |
| --- | --- |
| `BigBlueFish-DualChat-Setup-1.2.2.exe`（运行后安装向导标题为「大肥鱼 × Claude 大小姐 · 双人格桌宠」） | 单文件安装程序（约 1.1 GB，**不内置任何模型**） |

1. 运行安装程序，在向导的「选择本地模型」页选择：**轻量 2B**（Qwen3.5-2B Q4_K_M，约 1.18 GB，推荐）、**增强 3B 档**（Qwen3.5-4B Q3_K_M，约 2.14 GB；Qwen3.5 没有原生 3B，这是同代 4B 的 Q3_K_M 量化，标签如实标注）、**大肥鱼本家轻量**（DeepSeek-R1-Distill-Qwen-1.5B Q4_K_M，约 1.04 GB）、**大肥鱼本家增强**（DeepSeek-R1-Distill-Qwen-7B Q4_K_M，约 4.36 GB）或**稍后选择**。
2. 安装完成后启动桌宠，会自动打开模型下载窗口并开始下载所选模型（ModelScope 主源，失败自动切换 Hugging Face 备用源；支持断点续传、SHA256 校验，可随时“放弃下载”或手动安装）。模型下载完成后保存在程序目录 `data/models/`，之后离线也能聊天。
3. 安装程序未签名，SmartScreen 提示时选择「更多信息 → 仍要运行」。以后可在桌宠「设置 → 安装模型」里重新打开选装窗口切换模型。

## 功能（v1.2.2 更新）

- **Issue #1/#2/#3 修复**：大小姐 115 张 Q 版素材重新生成并清理头发/裙摆缝隙的封闭白色块；拖动大小姐一次后正确释放鼠标捕获，不再出现全屏点击继续移动她；群聊窗口支持按住标题栏或面板空白处拖动。
- **双 Q 版桌宠**：大肥鱼（106 个原版动作 + 双走路动作）与 Claude 大小姐（115 张去贴纸化 Q 版表情 + 程序化待机呼吸/走路/情绪表演）。
- **大小姐不再像贴图**：`tools/claude_sprites.py` 从原素材批量去掉粗白边贴纸框、封闭白色背景口袋与漂浮星星爱心并统一身高（输出到 `assets/claude_v2/`，原素材不改）；运行时加脚底接触阴影、呼吸伸缩、重心摇摆微倾，走路换用前倾奔跑立绘并叠加压扁拉伸与前倾步态。
- **双人群聊**：托盘菜单、桌宠右键或双击大小姐打开「群聊 · 鱼鱼 & 大小姐」；两位角色与主人共享最近 25 条对话，旧消息自动压成前文摘要。
- **点名 @ 修复**：显式 `@鱼鱼` / `@大小姐` / `@Claude` 只让被点名者回答；只叫一个人的名字时不再随机换人代答；`@鱼鱼 你喜欢大小姐吗` 不会再被大小姐抢答。
- **回主人“先答后演”**：回主人与自主闲聊使用独立提示词——先准确回答问题本身，再带一句人设；算术、日期、星期、时间有本地确定性兜底，2B 也不再答非所问。
- **防复读 + 自主闲聊质量**：提示词规则 + 采样惩罚 + 生成后查重；自主闲聊过滤“哈哈/嗯嗯/你说得对”等空话，每次只带热点或屏幕之一，默认间隔 90 秒、温度 0.65。
- **隐藏大小姐可恢复**：鱼鱼右键菜单、托盘菜单新增「隐藏大小姐 / 显示大小姐」，群聊窗口新增「显示大小姐」勾选框；隐藏时鱼鱼会提示恢复入口，恢复后自动校准到屏幕内。
- **跨屏传送门**：开启后，散步时有概率走到屏幕边缘，弹出紫蓝色传送门并穿到另一块屏幕（需要双屏；可在群聊窗关闭）。
- **今日热点**：优先直接请求百度热搜 JSON 接口（约 1 秒），失败才退回本机 Edge 无头抓取（超时 18 秒）；过滤时政/灾祸类条目后缓存 20 分钟。群聊窗有「刷新热点」「换一组」和来源/条数/失败原因状态。
- **看屏幕**：默认每 180 秒截取前台窗口所在显示器的整屏画面（1600px JPEG），用 Windows 本地 OCR 离线识别文字，再告诉角色「主人在桌面发呆」还是「正在用某个应用」；截图和文字只在本机处理，可在群聊窗关闭。
- **天气自动定位**：默认启动时用公网 IP 粗略定位（ipwho.is → api.ip.sb → ipinfo.io 回退）并匹配最近区县，可在设置里关闭自动定位、手动选择或点「立即自动定位」。
- **本地推理与低配优化**：沿用 llama.cpp（llama-server）；上下文 2048、batch 512、`-t 3`、`--cache-ram 64`；无生成需求 4 分钟后自动卸载模型并回收工作集，下次发消息按需唤醒。安装包不再内置模型，按电脑配置在线选装 2B / 4B(Q3_K_M) / DeepSeek 1.5B / 7B。

更细的规则、改动文件清单、调试命令和已知限制见 [docs/DUAL-CHAT.md](docs/DUAL-CHAT.md) 与 [CHANGELOG.md](CHANGELOG.md)。

## 快速上手

1. 启动桌宠后，右键大肥鱼或托盘图标，选择「和鱼鱼、大小姐聊天…」；也可以直接双击 Claude 大小姐。
2. 在群聊窗口输入框发消息，`Enter` 发送，`Shift+Enter` 换行；`@鱼鱼` 或 `@大小姐` 只让被点名的那位回答。
3. 想让她们自己聊，保持群聊开启即可；聊天间隔、跨屏传送门、热点刷新/换一组、看屏间隔都在群聊窗口设置行里改，改动立即保存到 `group-chat.json`。
4. 2B 模型纯 CPU 下每条回复通常要等几十秒，属于正常现象；想更快可以在设置里开启 GPU 或换更小的模型。

## 从源码运行

环境：Windows 10/11 x64、.NET 10 SDK。

```powershell
dotnet build ./code/BigBlueFish.Windows/BigBlueFish.Windows.csproj -c Release -p:Platform=x64 -p:CompanionInputMode=Ocr
```

`code/build.ps1` 还会调用 `tools/Setup-Media.ps1` 下载 ffmpeg、`tools/Setup-Gstreamer.ps1` 下载 GStreamer；离线时可把已安装版的 `media/` 目录放进 `code/BigBlueFish.Windows/media/`。

从源码运行需要自备一个模型：把 `.gguf` 放进程序目录 `data/models/`，并写 `data/model-selection.json`，例如：

```json
{"Source":"qwen35-2b","FileName":"qwen3-5-2B-Q4_K_M.gguf","Sha256":"3973c144eb7a185f7d54551a28622fcd0cf293fcbad078817e38bd979a4d69f2"}
```

人设卡位于 `code/BigBlueFish.Windows/assets/groupchat/persona-fish.md` 和 `persona-claude.md`，修改后重启生效。

## 目录结构

- `code/BigBlueFish.Windows/`：Windows 桌宠主工程；双人格群聊代码在 `Companion/` 下（`GroupChatDirector.cs`、`GroupChatData.cs`、`ClaudePetWindow.cs`、`HotTopicsService.cs`、`ScreenAwarenessService.cs`、`CompanionGeoLocator.cs` 等）。
- `code/BigBlueFish.Windows/assets/claude/`：Claude 大小姐原始 Q 版表情与署名文件（保留不改）。
- `code/BigBlueFish.Windows/assets/claude_v2/`：去贴纸化衍生表情（由 `tools/claude_sprites.py` 生成）与衍生署名 `NOTICE.md`。
- `deployment/`：模型目录 `ModelStore.cs`、在线选装窗口 `ModelInstallWindow.cs`、断点续传 `ArtifactDownload.cs`。
- `docs/DUAL-CHAT.md`：本改版完整说明、调试命令与限制。
- `tools/`：构建与素材检查工具（含 `claude_sprites.py`）。

## 许可与署名（必须保留）

- **代码**：沿用上游 **MITNC-1.0（MIT + NO CLAUDE）**，Copyright (c) 2026 Bai-Cute；衍生作品继续保留 NO CLAUDE 条款，全文见 [LICENSE](LICENSE)。
- **Claude 大小姐 Q 版图片**（`assets/claude/` 原始素材与 `assets/claude_v2/` 去贴纸化衍生版）：115 张原始图片来自 **Claude大小姐的日记本**（<https://github.com/opsCar/claude-daxiaojie-assets>）；角色设定 **ZipZipPipe（胖次狐）**；设定图 **lmy414/ai-chan-sheets**；许可 **CC BY-NC-SA 4.0**，仅限非商业用途，二创需同协议发布。`claude_v2` 为去白边/去漂浮装饰/统一身高的衍生版本，继续按 CC BY-NC-SA 4.0 发布。完整署名见 [assets/claude/NOTICE.md](code/BigBlueFish.Windows/assets/claude/NOTICE.md) 与 [assets/claude_v2/NOTICE.md](code/BigBlueFish.Windows/assets/claude_v2/NOTICE.md)。
- **大肥鱼形象、106 个动画与上游代码/文档**：来自 `Bai-Cute/big-blue-fish-desktop-pet`，按其 MITNC-1.0 及原有署名使用。
- **模型（不随安装包分发，由用户按需下载）**：Qwen3.5-2B / Qwen3.5-4B 为 Apache-2.0（ModelScope `diodel/Qwen3.5-2B-Q4_K_M-GGUF`、`unsloth/Qwen3.5-4B-GGUF`）；DeepSeek-R1-Distill-Qwen-1.5B / 7B 为 MIT（基座 Qwen2.5 为 Apache-2.0，ModelScope `lmstudio-community/...`）。使用时请遵循各模型自身许可。
- 本项目是非官方同人作品，与 Anthropic、DeepSeek 及面壁智能等官方无关；「Claude」「DeepSeek」等为其各自权利人的商标。

## 已知限制

- 本改版主要在 Windows 上验证；Linux / macOS 工程未同步改动。
- 大小姐的走路与表演是程序化变换（呼吸、摇摆、前倾奔跑立绘 + 弹跳/挤压/倾斜），不是逐帧手绘骨骼动画；表情仍来自静态 Q 版立绘。
- 看屏幕依赖 Windows 本地 OCR，只能读屏幕上的文字和前台窗口，不理解画面内容；默认开启、间隔 180 秒，可随时关闭。
- 小模型纯 CPU 推理一条通常要等几十秒，语义质量仍受模型能力限制；确定性兜底只覆盖算术、日期、星期、时间。
- 模型自动卸载需要连续 4 分钟没有生成需求；开着自己聊或看屏时会有新的生成请求，模型可能持续驻留。
- 群聊提示与解析为单队列：主人连续发消息会打断上一轮回复链。
- 4B Q3_K_M / DeepSeek 7B 需要更大内存；7B 仅建议 16GB 内存以上或独显机器使用。

## 致谢

上游程序与美术：Bai-Cute 及 `big-blue-fish-desktop-pet` 贡献者；Claude 大小姐素材作者：opsCar、ZipZipPipe、lmy414；以及所有参与双人格人设与二创的社区作者。
