# Claude 大小姐 Q 版素材 v2 · 署名与许可（衍生版本）

本目录 `claude_v2/chibi_*.png` 是上游目录 `../claude/`（115 张 480×480 透明 PNG，作者与许可见下）的**去贴纸化衍生版本**，由本仓库 `tools/claude_sprites.py` 自动处理生成：

- 从边缘去除素材自带的粗白边贴纸框与模切描边；
- 清理被头发、手臂或裙摆包围的封闭白色背景口袋（避免头发缝隙出现白色实心块）；
- 删除与主体不相连的漂浮星星、爱心等装饰小组件；
- 裁剪多余透明边距并统一缩放到同一身高（512px 高、四周留 8/4px 透明边距）。

只做上述图像清理与缩放，没有改动角色设定、服饰、表情或配色。原素材保留在 `../claude/` 不修改。

## 原始署名（必须保留）

- 素材：**Claude大小姐的日记本**（https://github.com/opsCar/claude-daxiaojie-assets）
- 角色设定：**ZipZipPipe（胖次狐）**（https://space.bilibili.com/4168597）
- 设定图：**lmy414/ai-chan-sheets**（https://github.com/lmy414/ai-chan-sheets）
- 许可：**CC BY-NC-SA 4.0**（全文见 `../claude/LICENSE-CC-BY-NC-SA-4.0.txt`）

## 使用限制说明

- 本衍生图片继续按 **CC BY-NC-SA 4.0** 授权，仅限**非商业**用途（个人使用、二创、同人视频、学习研究）；不得售卖素材本身，不得用于付费推广或商业广告。
- 修改或二次创作后发布，须继续以 CC BY-NC-SA 4.0 发布，并保留上述署名及“已做去贴纸化裁剪/缩放”的说明。
- 这是同人作品，与 Anthropic 官方无关；「Claude」是 Anthropic 的商标。
- 本程序的代码部分沿用上游 `big-blue-fish-desktop-pet` 的 MITNC-1.0 许可；本目录的图片素材单独按 CC BY-NC-SA 4.0 授权，两者互不改变。
