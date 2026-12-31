# 大肥鱼 × Claude 大小姐 · 双人格桌宠

> 基于上游 [Bai-Cute/big-blue-fish-desktop-pet](https://github.com/Bai-Cute/big-blue-fish-desktop-pet) 1.2.0 的社区改版：把软萌贪吃的「大肥鱼」和优雅傲娇的「Claude 大小姐」一起请到桌面上，只使用 Q 版形象，支持双人群聊、跨屏传送门、今日热点、看屏幕 OCR 与本地 CPU 推理。

这不是上游仓库的镜像，也不是把原版 README 换个标题。下面写的都是**本改版实际新增/改动的内容**；上游原有功能（天气、新闻、106 个鱼鱼动作、冬装、MCP/ACP 等）保留在程序里，但本项目的主线是双人格互动。

## 下载安装

前往 Release 下载安装程序：

**<https://github.com/Python-Mc/big-blue-fish-dual-chat/releases/tag/v1.2.0>**

安装包约 2.34 GB，超过 GitHub 单附件 2 GiB 上限，被无损拆成两个 7-Zip 分卷：

| 文件 | 大小 |
| --- | --- |
| `BigBlueFish-DualChat-Setup-1.2.0.exe.7z.001` | 1500.0 MB |
| `BigBlueFish-DualChat-Setup-1.2.0.exe.7z.002` | 734.3 MB |

1. 把两个文件下载到**同一文件夹**，文件名保持不变。
2. 用 [7-Zip](https://www.7-zip.org/) 右键 `...exe.7z.001`，选择「提取到当前位置」，得到 `大肥鱼×Claude大小姐-双人格桌宠-Setup-1.2.0.exe`。
3. 运行安装程序。安装包**已内置 Qwen3.5-2B GGUF 模型**，安装后离线即可聊天；安装程序未签名，SmartScreen 提示时选择「更多信息 → 仍要运行」。

## 功能

- **双 Q 版桌宠**：大肥鱼（106 个原版动作 + 双走路动作）与 Claude 大小姐（115 张 480×480 Q 版表情 + 程序化待机/走路/情绪表演）。
- **双人群聊**：托盘菜单、桌宠右键或双击大小姐打开「群聊 · 鱼鱼 & 大小姐」；两位角色与主人共享最近 25 条对话，旧消息自动压成前文摘要。
- **自主接话**：点名 `@鱼鱼` / `@大小姐` 必答；没点名时按开口冲动评分决定谁接话；没人说话时两人按设定间隔自己聊起来（默认 32 秒）。
- **防复读**：提示词规则 + 采样惩罚 + 生成后查重（与最近 12 句比对，重复自动重试，仍重复则这轮不显示），不会再把同一句话反复刷出来。
- **跨屏传送门**：开启后，散步时有概率走到屏幕边缘，弹出紫蓝色传送门并穿到另一块屏幕（需要双屏；可在群聊窗关闭）。
- **今日热点**：本机装有 Edge 时，用无头模式静默抓取百度热搜（不弹窗、不抢焦点），过滤时政/灾祸类条目后缓存 20 分钟，让两位角色自然聊起热点。
- **看屏幕**：按设定间隔截取前台窗口所在显示器的整屏画面，用 Windows 本地 OCR 离线识别文字，再告诉角色「主人在桌面发呆」还是「正在用某个应用」；截图和文字只在本机处理，可在群聊窗关闭。
- **群聊设置行**：群聊窗口第二行调「自己聊间隔 / 跨屏传送门 / 今日热点」，第三行调「看屏间隔 / 看屏幕」。
- **本地推理**：沿用 llama.cpp（llama-server）；推荐 Qwen3.5-2B，也支持 0.8B 或 4B。所有聊天与截屏识别都在本机完成。

更细的规则、改动文件清单、调试命令和已知限制见 [docs/DUAL-CHAT.md](docs/DUAL-CHAT.md)。

## 快速上手

1. 启动桌宠后，右键大肥鱼或托盘图标，选择「和鱼鱼、大小姐聊天…」；也可以直接双击 Claude 大小姐。
2. 在群聊窗口输入框发消息，`Enter` 发送，`Shift+Enter` 换行；`@鱼鱼` 或 `@大小姐` 可点名其中一位回答。
3. 想让她们自己聊，保持群聊开启即可；聊天间隔、跨屏传送门、热点、看屏都在群聊窗口的设置行里改，改动立即保存到 `group-chat.json`。
4. 2B 模型纯 CPU 下每条回复通常要等几十秒，属于正常现象；想更快可以换 0.8B 或开启 GPU。

## 从源码运行

环境：Windows 10/11 x64、.NET 10 SDK。

```powershell
dotnet build ./code/BigBlueFish.Windows/BigBlueFish.Windows.csproj -c Release -p:Platform=x64 -p:CompanionInputMode=Ocr
```

`code/build.ps1` 还会调用 `tools/Setup-Media.ps1` 下载 ffmpeg、`tools/Setup-Gstreamer.ps1` 下载 GStreamer；离线时可把已安装版的 `media/` 目录放进 `code/BigBlueFish.Windows/media/`。

从源码运行需要自备模型：把 `.gguf` 放进程序目录 `data/models/`，并写 `data/model-selection.json`，例如：

```json
{"Source":"manual","FileName":"Qwen3.5-2B-Q4_K_M.gguf","Sha256":null}
```

人设卡位于 `code/BigBlueFish.Windows/assets/groupchat/persona-fish.md` 和 `persona-claude.md`，修改后重启生效。

## 目录结构

- `code/BigBlueFish.Windows/`：Windows 桌宠主工程；双人格群聊新增代码在 `Companion/` 下（`GroupChatDirector.cs`、`GroupChatData.cs`、`ClaudePetWindow.cs`、`HotTopicsService.cs`、`ScreenAwarenessService.cs` 等）。
- `code/BigBlueFish.Windows/assets/claude/`：Claude 大小姐 Q 版表情与署名文件。
- `docs/DUAL-CHAT.md`：本改版完整说明、调试命令与限制。
- `installer/`、`deployment/`：安装/部署相关脚本。
- `tools/`：构建与素材检查工具。

## 许可与署名（必须保留）

- **代码**：沿用上游 **MITNC-1.0（MIT + NO CLAUDE）**，Copyright (c) 2026 Bai-Cute；衍生作品继续保留 NO CLAUDE 条款，全文见 [LICENSE](LICENSE)。
- **Claude 大小姐 Q 版图片**（`code/BigBlueFish.Windows/assets/claude/`）：115 张图片来自 **Claude大小姐的日记本**（<https://github.com/opsCar/claude-daxiaojie-assets>）；角色设定 **ZipZipPipe（胖次狐）**；设定图 **lmy414/ai-chan-sheets**；许可 **CC BY-NC-SA 4.0**，仅限非商业用途，二创需同协议发布。完整署名见 [NOTICE.md](code/BigBlueFish.Windows/assets/claude/NOTICE.md)。
- **大肥鱼形象、106 个动画与上游代码/文档**：来自 `Bai-Cute/big-blue-fish-desktop-pet`，按其 MITNC-1.0 及原有署名使用。
- **Qwen3.5-2B 模型**：安装包内置的 GGUF 来自 ModelScope `diodel/Qwen3.5-2B-Q4_K_M-GGUF`，使用时请遵循模型自身许可。
- 本项目是非官方同人作品，与 Anthropic、DeepSeek 及面壁智能等官方无关；「Claude」「DeepSeek」等为其各自权利人的商标。

## 已知限制

- 本改版主要在 Windows 上验证；Linux / macOS 工程未同步改动。
- 大小姐的走路与表演是程序化变换（弹跳、摇摆、挤压、倾斜），不是逐帧手绘。
- 看屏幕依赖 Windows 本地 OCR，只能读屏幕上的文字和前台窗口，不理解画面内容；默认开启、间隔 90 秒，可随时关闭。
- 2B 模型纯 CPU 推理约 30～90 秒一条，偶尔会串人设或答非所问；防复读只能拦截重复和照抄，不能保证语义质量。
- 群聊提示与解析为单队列：主人连续发消息会打断上一轮回复链。

## 致谢

上游程序与美术：Bai-Cute 及 `big-blue-fish-desktop-pet` 贡献者；Claude 大小姐素材作者：opsCar、ZipZipPipe、lmy414；以及所有参与双人格人设与二创的社区作者。
