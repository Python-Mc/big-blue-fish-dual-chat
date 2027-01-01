# 双人格群聊（大肥鱼 × Claude 大小姐）— Fork 说明

本仓库是 [Bai-Cute/big-blue-fish-desktop-pet](https://github.com/Bai-Cute/big-blue-fish-desktop-pet)（蓝色大肥鱼桌宠 1.2.0，MITNC-1.0）的社区改版，在上游代码之上加入了“双人格自主群聊”模块。原版功能（OCR 读屏陪聊、天气、新闻、106 个动作、冬装、MCP/ACP 等）全部保留。

## v1.2.2 更新摘要（2027-01-01 · Issue 修复版）

- **Issue #1 大小姐头发缝隙白块**：`tools/claude_sprites.py` 增加 `remove_interior_white`（被深色线稿包围、非橙色特效/米白服饰/皮肤的白色连通域迭代删除并羽化），缩放改为预乘 alpha 并在 512px 输出分辨率上清理；`assets/claude_v2/` 115 张重新生成。
- **Issue #2 拖动后全屏点击仍移动大小姐**：`ClaudePetWindow.FinishDrag` 改为释放 `spriteHost` 自身的鼠标捕获并 `Mouse.Capture(null)`，补充 `spriteHost.LostMouseCapture` 与 `OnSpriteMove` 按键松开兜底。
- **Issue #3 群聊窗口不可拖动**：`GroupChatInputWindow` 在面板 `frame` 上处理左键按下并 `DragMove()`，`IsInteractive` 排除按钮/输入框/勾选框/滚动条/下拉框等控件；标题栏和空白区域均可拖动。

## v1.2.1 更新摘要（2027-01-01）

- **模型不内置 + 安装向导在线选装**：`deployment/ModelStore.cs` 改为 4 个可选模型目录（qwen35-2b / qwen35-4b-q3 即“3B 档”/ deepseek-r1-1.5b / deepseek-r1-7b，ModelScope 主源 + Hugging Face 回退，固定文件大小与 SHA256）；`ModelInstallWindow.cs` 重写为选装窗口（断点续传、校验、放弃下载、手动安装、先无模型启动、`--setup-model <id>` 自动开始）；安装包不再携带任何 GGUF。
- **点名 @**：`GroupChatDirector.ParseExplicitMentions` 优先解析 `@鱼鱼/@大小姐/@Claude` 并只让被点名者回答；未显式 @ 时只叫一个名字也只由该人接话，被点名者失败最多重试 3 次而不换人。
- **先答后演**：回主人使用独立 `DirectRules` 提示词、低随机参数、最多 6 条上下文；`LocalFactAnswer` 本地确定性回答算术（四则/括号/乘方）、日期、星期与当前时间；直接回答不受“和历史相似”查重误杀，只拦完全重复上一句。
- **自主闲聊质量**：过滤无信息量短句，每次只注入热点或屏幕之一，默认温度 0.65、间隔 90 秒、看屏 180 秒；旧配置值 32/90 自动迁移。
- **大小姐去贴纸化与动画**：`tools/claude_sprites.py` 生成 `assets/claude_v2/`（去白边贴纸框、去漂浮星星爱心、统一 512px 身高）；`ClaudePetWindow` 优先加载 v2，新增脚底阴影、呼吸伸缩、重心摇摆/微倾，走路换 `run_away` 立绘并叠加步态压扁拉伸。
- **隐藏可恢复**：`CompanionMenus` 右键菜单与托盘菜单新增「隐藏/显示大小姐」，`GroupChatInputWindow` 第三行新增「显示大小姐」勾选框；恢复时 `PrepareShow` 校准位置并重置计时。
- **天气自动定位**：新增 `CompanionGeoLocator.cs`（ipwho.is → api.ip.sb → ipinfo.io，取经纬度后匹配内置最近区县）；`CompanionWeatherLocation.cs` 启动时自动定位并保存；设置页可关闭自动定位、手动覆盖或「立即自动定位」；旧用户手动选过的非默认地点会保留并关闭自动定位。
- **今日热点**：`HotTopicsService` 优先请求百度热搜 JSON 接口（约 1 秒），失败退回 Edge（超时 18 秒），支持 `Rotate()` 换一组、`StatusText` 展示来源/条数/失败原因；群聊窗新增「刷新热点」「换一组」按钮。
- **内存与低配**：llama-server `-c 2048`、`-b 512`、`-ub 128/256/512`、`-t 3`、`--cache-ram 64`；看屏截图 1600px JPEG；`CompanionBrain.UnloadIfIdle(4 分钟)` 卸载模型并 `TrimMemory()`；预热不再无条件每 2 分钟重载；诊断输出增加 `memMb / privateMb / runnerMb / modelMemMb / geoStatus`。
- **许可与版本**：`Version.props` 1.2.1；`assets/claude_v2/NOTICE.md` 补充 CC BY-NC-SA 4.0 衍生署名；README / 使用说明 / 安装器脚本同步。

## 新功能一览（含 v1.2.0 基线）

| 功能 | 说明 |
| --- | --- |
| Claude 大小姐 Q 版桌宠 | 独立透明窗口，115 张 Q 版表情（480×480），程序化动画：待机呼吸、点头、小碎步走路、按情绪表演（蹦跳/甩头/发抖/下沉/弹一下/歪头） |
| 共享群聊上下文 | 两位角色 + 主人共享 **最近 25 条** 对话；被挤出的旧消息交给本地模型压成一段 **前文摘要**（≤120 字）继续带入 |
| 用户可参与 | 托盘菜单 / 桌宠右键 / 大小姐双击 → 打开「群聊 · 鱼鱼 & 大小姐」输入窗；Enter 发送、Shift+Enter 换行 |
| 自主接话 & 插嘴 | 点名 `@鱼鱼` / `@大小姐` 必答；没点名时按“开口冲动”评分（关键词、谁刚说过、随机）决定谁接，有时另一位会补刀 |
| 互相交流 | 没人说话时，两位角色按间隔（默认 32 秒）自己聊起来，一条接一条，一次最多 3 回合后冷却 |
| 自娱自乐 | 大肥鱼沿用原版 106 个动作池；大小姐有自己的“自娱自乐”池（喝茶、看书、写日记、听歌、抱鲸鱼玩偶……）并会随机走两步 |
| 走路 | 大肥鱼：沿用并放宽原版 `原地左转奔跑` / `螃蟹走路` 两个走路动作（不再限制只在奇数/偶数小时）；大小姐：程序化小碎步（弹跳 + 左右摇摆 + 挤压拉伸），不需要额外序列帧 |
| 轻量模型 | 默认走本地 llama.cpp（上游同款运行时），推荐 Qwen3.5-2B Q4_K_M（约 1.3 GB）或 0.8B；4B 仍可用 |
| 只使用 Q 版 | 本改版只打包 Q 版形象素材；Gemini / 智谱 GLM / Kimi 等作为 DLC 预留，未包含素材与实现 |
| 跨屏传送门 | 开着「跨屏传送门」时，两位角色散步有概率随机选个方向走到屏幕边缘，原地弹出紫蓝色漩涡传送门（1.5 秒动画），漩涡张开的一瞬间穿到另一块屏幕的对应位置，再从边缘走出来；单屏时自动不触发 |
| 今日热点（Edge 无头） | 本机装过 Microsoft Edge 时，用 `msedge --headless=new --dump-dom` 静默抓取百度热搜榜（不打开可见窗口、不抢焦点），缓存 `hot-topics.json` 20 分钟；聊天时把标题和简介作为【今日热点】注入提示词，让她们自然聊起、互相问“你怎么看”。时政/灾祸/军事类条目会被过滤。没装 Edge 或抓取失败就静默跳过，不影响聊天 |
| 不复读 | 群聊规则 + 采样惩罚（repeat/presence/frequency penalty、top_p/top_k）+ 生成后查重：候选台词与群里最近 12 句（不分角色，所以既能防自己复读，也能防照抄对方）字符二元组 Jaccard ≥ 0.62 / 互相包含 / 完全相等即判为复读，自动重试最多 3 次（逐次升温加压），仍重复就这轮不冒气泡，绝不把复制粘贴的台词显示到屏幕上 |
| 坏 JSON 不再漏成台词 | 模型只回了 `{"emotion":"reading"}` 这种没有 `line` 字段的残缺 JSON 时，解析器直接判空丢弃，不会再回退成纯文本把花括号显示进气泡 |
| 群聊窗口设置行 | 第二行：**自己聊间隔**（8～3600 秒，回车/失焦生效并保存）、**跨屏传送门**、**今日热点**；第三行：**看屏间隔**（20～3600 秒）、**看屏幕（截全屏+本地识别）**开关；改动立刻写入 `group-chat.json` |
| 看屏幕（全屏截图 + 本地 OCR） | 开着「看屏幕」时，聊天前按「看屏间隔」截取一次**前台窗口所在显示器的整屏画面**（原生分辨率，最大 2560px，存本机 `data/screen-last.png`），用 Windows 自带 OCR 离线识别屏幕文字，再把“主人在桌面发呆 / 前台是什么应用、屏幕上大致内容”压成【主人当前屏幕】注入提示词：主人在桌面时她们会吐槽“主人在桌面发呆吗？”，主人在用应用时顺口点评。主人消息里提到「屏幕 / 桌面 / 在干嘛 / 看看我」会立即重新截一次。截图与识别结果只在本机处理，不上传；OCR 不可用时退回只读前台窗口标题 |

## 涉及的文件

新增（`code/BigBlueFish.Windows/Companion/`）：

- `GroupChatData.cs`：群聊记录/存储 `group-chat.json`、情绪词表、鱼鱼动作映射、Claude 表情映射、人设卡读取、模型回复 JSON 解析、复读判定 `GroupChatDedupe`
- `GroupChatDirector.cs`：群聊导演（25 条上下文 + 前文摘要、点名/开口冲动、回复链、自主闲聊节流、查重重试、注入【今日热点】）
- `GroupChatInputWindow.cs`：群聊输入窗（历史气泡 + 输入框 + 安静模式开关 + 自己聊间隔/跨屏传送门/今日热点设置行）
- `ClaudePetWindow.cs`：Claude 大小姐 Q 版窗口与程序化动画（含走路和传送门）
- `HotTopicsService.cs`：Edge 无头抓取百度热搜、缓存、时政过滤、提示词片段生成
- `ScreenAwarenessService.cs`：看屏幕——整屏截图落盘、Windows OCR 识别、桌面/前台判断、【主人当前屏幕】提示词片段生成
- `CompanionGroupChat.cs`：把群聊接进原版 `MainWindow` 的 partial 文件（鱼鱼情绪动作、鱼鱼散步与传送门、大小姐说话、显隐同步、热点测试、退出清理）

修改：

- `CompanionBrain.cs`：新增 `ConversationCompleteAsync`（复用同一个 llama-server runner 的非流式对话补全，带 Busy 仲裁）
- `CompanionAnimationPolicy.cs`：放宽 `MoveKind` 走路动作的时间窗口（原版仅特定小时奇偶可用）
- `CompanionWindow.cs`：初始化群聊、tick 驱动、缩放同步、托盘“群聊…”菜单、退出清理、`--test-mode` 调试命令
- `CompanionMenus.cs`：右键菜单“和鱼鱼、大小姐聊天…”
- `BigBlueFish.Windows.csproj`：新增 `assets/claude/**/*`、`assets/groupchat/**/*` 复制项

新增资源：

- `assets/claude/`：115 张 `chibi_*.png`（来自 opsCar/claude-daxiaojie-assets，CC BY-NC-SA 4.0，见目录内 `NOTICE.md`）
- `assets/groupchat/persona-fish.md`、`persona-claude.md`：两张可自行修改的人设卡
- 运行时数据（首次运行自动生成在 `data/` 下）：`group-chat.json`（`Enabled` / `IdleChatter` / `IdleSeconds` / `Temperature` / `ClaudeLeft` / `ClaudeTop` / `History` / `Summary`）

## 人设与群聊规则

- 人设卡是纯文本 Markdown，放在 `data/../assets/groupchat/`（随程序分发）；改完重启即可生效。改 `persona-*.md` 不会影响原版鱼鱼的单人设卡（`agent/persona.md`）。
- 每轮对话给模型的输入 = 人设卡 + 群聊规则 + `【前文摘要】` + `【最近的群聊记录】`（≤25 条）+ `【当前时间】` + 一句“现在轮到谁”。
- 模型被要求只输出一个 JSON：`{"emotion":"情绪标签","line":"台词"}`；解析器容错处理代码块、字段行、纯文本。
- 情绪标签（两边共用）：`neutral, happy, laugh, proud, hmph, angry, shy, think, sad, surprised, panic, gentle, reading, sleep, scold, wave, love, ok, bye, eat`。
  - 鱼鱼 → 映射到原版 106 个动作中的一个（如 `eat → 吃白饭`、`hmph → 点击回应-傲娇生气`、`love → 凭空生花`）。
  - 大小姐 → 映射到 Q 版表情文件 + 一段程序化表演。
- 目前没有开启原版的定时单人播报（群聊开启时由群聊导演接管自动说话）；天气、吐字测试等手动功能不受影响。

## 轻量模型建议

| 档位 | 模型 | 大小 | 说明 |
| --- | --- | --- | --- |
| 推荐 | Qwen3.5-2B-Q4_K_M（GGUF） | 约 1.3 GB | 2 核 CPU 也能跑，群聊短句延迟可接受 |
| 极轻 | Qwen3.5-0.8B-Q4_K_M（GGUF） | 约 0.5 GB | 内存紧张时使用，人设稳定性略降 |
| 高配 | Qwen3.5-4B（上游默认） | 2.5 GB | 需要更多内存；本改版同样兼容 |

放置方法：把 `.gguf` 放进程序目录 `data/models/`，并写 `data/model-selection.json`：

```json
{"Source":"manual","FileName":"Qwen3.5-2B-Q4_K_M.gguf","Sha256":null}
```

（上游的模型安装窗口 / ModelStore 选择机制保持不变。）

## 构建

与上游一致，Windows x64 + .NET 10 SDK：

```powershell
dotnet build ./code/BigBlueFish.Windows/BigBlueFish.Windows.csproj -c Release -p:Platform=x64 -p:CompanionInputMode=Ocr
```

`code/build.ps1` 会额外调用 `tools/Setup-Media.ps1` 下载 ffmpeg、`tools/Setup-Gstreamer.ps1` 下载 GStreamer；离线环境可把已安装版的 `media/gstreamer` 和 `media/ffmpeg.exe` 放进 `code/BigBlueFish.Windows/media/`。

## 调试（`--test-mode`）

在原版测试命令基础上新增：

- `test-command.txt` 写入 `say:主人你好` → 以主人身份发言并触发群聊回复链
- `groupchat` / `groupchat-close` → 打开/收起群聊输入窗
- `claude-stroll` / `claude-hide` / `claude-show` / `claude-speak` / `claude-render`（把大小姐窗口渲染成 `claude-render.png`）
- `fish-stroll` / `fish-speak`
- `portal` / `fish-portal` → 立即让大小姐 / 鱼鱼传送到另一块屏幕（需接双屏）
- `hot-topics` → 强制刷新一次今日热点，结果写入 `data/hot-topics-result.json`（ok / count / updated / error / titles / descs）
- `look-screen` → 立即截一次整屏并 OCR，结果写入 `data/screen-result.json`，截图存 `data/screen-last.png`
- 每秒输出 `group-status.json`：`claudeVisible / claudeLeft / claudeTop / claudeSprite / claudeWalking / portalEnabled / multiScreen / idleSeconds / hotTopicsEnabled / hotCount / hotUpdated / hotError / screenEnabled / screenIntervalSeconds / screenUpdated / screenDesktop / screenObserving / screenError / screenSummary / generating / count / summary / lastSpeaker / lastText / lastEmotion / inputOpen`

## 许可与署名（必须保留）

- **代码**：沿用上游 **MITNC-1.0（MIT + NO CLAUDE License）**，Copyright (c) 2026 Bai-Cute；衍生作品保留「NO CLAUDE EXCLUSION AND RESERVATION OF RIGHTS」条款。见根目录 `LICENSE`。
- **Claude 大小姐 Q 版图片**（`assets/claude/`）：`素材：Claude大小姐的日记本（github.com/opsCar/claude-daxiaojie-assets）· 角色设定：ZipZipPipe（胖次狐）· 设定图：lmy414/ai-chan-sheets · CC BY-NC-SA 4.0`。仅限非商业用途；二创须同协议发布。见 `assets/claude/NOTICE.md` 与 `LICENSE-CC-BY-NC-SA-4.0.txt`。
- **鱼鱼形象与 106 个动画**：沿用上游仓库（MITNC-1.0）。大肥鱼人设文字参考 `feiyu-whale-05/blue-fat-fish-persona`（CC BY-NC-SA 4.0）并重新改写。
- 本项目是同人作品，与 Anthropic、DeepSeek、面壁智能等官方无关；「Claude」「DeepSeek」等为其各自权利人的商标。

## 已知限制

- 本改版在 Windows 上验证；Linux / macOS 工程未同步改动。
- 群聊的并发控制是单队列：一次只生成一条回复，主人连续发消息会打断上一轮回复链。
- 大小姐的走路/表演是程序化变换（弹跳、摇摆、挤压、倾斜），不是逐帧手绘动画。
- 前文摘要依赖同一个本地模型；模型不可用时会退化为机械截断的文本摘要。
- 2B 小模型偶尔会串人设（大小姐说“白饭终于到啦”之类），这是模型能力限制，可换 4B 或改人设卡缓解。
- 2B 小模型偶尔会输出无意义短句或答非所问，查重只能拦住“重复/照抄”，拦不住语义质量差；纯 CPU 下每条回复约 30～90 秒，点击发送到气泡出现需要等一会儿。
- 今日热点每次抓取需要调用一次无头 Edge，冷启动约 20～45 秒（在后台线程里跑，不阻塞聊天和走路）；20 分钟内不会重复抓，抓取失败保留旧缓存或跳过。
- 跨屏传送门的落点是目标屏工作区最靠边处（右屏进左缘、左屏进右缘），按 DIP 坐标换算；多屏分辨率/缩放差异很大时落点可能略偏，可在设置里关掉。
- 看屏幕用的是 Windows 本地 OCR，不是多模态视觉模型：只能读到屏幕上“文字”和前台窗口进程/标题，看不出画面里没有文字的内容（比如视频画面、游戏画面）；复杂界面 OCR 会有错字（如把 “Fabric” 认成 “Fabrid”），2B 模型偶尔会据此瞎编，属于模型能力限制。看屏幕默认开启、间隔 90 秒；不希望被截屏可在群聊窗第三行取消勾选「看屏幕」。

## 常见问题

**Q：卡在“正在加载本地模型”很久，甚至 CPU 占满但没有任何输出？**
A：部分 Windows 机器（AMD/Intel 混合显卡 + Vulkan 驱动）会在 llama.cpp 的 Vulkan 后端初始化阶段死循环，日志一行都不出。本改版在 `GpuEnabled=false`（纯 CPU 模式）启动推理前会自动把 `runtime/ggml-vulkan.dll` 改名为 `ggml-vulkan.dll.off`，绕开 Vulkan 驱动；改回 GPU 模式时会自动恢复。如果仍然卡住，检查 `runtime` 目录里是否还有别的 Vulkan 相关 DLL，或直接删掉/移走 `ggml-vulkan.dll`。

**Q：纯 CPU 跑 2B 慢不慢？**
A：4 线程 CPU 上 Qwen3.5-2B Q4_K_M 实测：模型加载约 15 秒；一次带 25 条历史 + 摘要的群聊请求（约 500~700 输入 token + 20~40 输出 token）约 1~2 分钟。日常短句在缓存命中后明显更快。想更顺滑可换 0.8B 或开启 GPU。
