"""V1.2.2 Claude 素材去贴纸化 / 去白洞脚本。

输入：code/BigBlueFish.Windows/assets/claude/chibi_*.png（原 CC BY-NC-SA 4.0 素材，保持不改）
输出：code/BigBlueFish.Windows/assets/claude_v2/chibi_*.png
处理：
  1) 从边缘 flood-fill 近白像素，去掉素材外圈的白色贴纸框与描边；
  2) 迭代清理角色内部封闭的白色背景口袋（头发缝隙、手臂/裙摆围成的空隙）：
     判断依据是白色连通域外圈 2~4px 的边界颜色——
       · 纯白/近白且低饱和、被深色线稿围住、周边几乎没有橙色发丝/描边或肤色/米白衣料
         -> 判定为封闭背景，删掉并把抗锯齿白边羽化透明；
       · 被橙色描边围住的白色特效（如拍手白线）、米白/奶油色服饰花边、眼睛高光与白色道具
         -> 保留。
  3) 删除与主体不相连的小装饰组件（星星/爱心/音符等漂浮特效），只保留主体；
  4) 统一裁切透明边距并把角色缩放到统一高度 512px。

用法：python tools/claude_sprites.py [--src PATH] [--dst PATH]
"""
from __future__ import annotations

import argparse
from pathlib import Path

import numpy as np
from PIL import Image
from scipy import ndimage

ROOT = Path(__file__).resolve().parents[1]
DEFAULT_SRC = ROOT / "code" / "BigBlueFish.Windows" / "assets" / "claude"
DEFAULT_DST = ROOT / "code" / "BigBlueFish.Windows" / "assets" / "claude_v2"
TARGET_H = 512


def flood_remove_white(im: Image.Image) -> Image.Image:
    arr = np.array(im.convert("RGBA"))
    rgb = arr[:, :, :3].astype(np.int16)
    alpha = arr[:, :, 3]
    # 素材是“模切贴纸”：外圈透明底 + 灰色描边 + 白色宽边。把与画布边缘连通的近白/浅灰全部去掉；
    # 角色内部被线稿包围的白色（围裙、高光、白色道具）以及封闭背景口袋留给后续步骤判断。
    mn = rgb.min(axis=2)
    chroma = rgb.max(axis=2) - mn
    candidate = ((mn >= 172) & (chroma <= 42)) | (alpha < 16)
    labels, count = ndimage.label(candidate)
    if count > 0:
        border_labels = set(labels[0, :].tolist()) | set(labels[-1, :].tolist()) | set(labels[:, 0].tolist()) | set(labels[:, -1].tolist())
        border_labels.discard(0)
        removed = np.isin(labels, list(border_labels))
    else:
        removed = np.zeros(alpha.shape, dtype=bool)

    out = arr.copy()
    out[removed] = (0, 0, 0, 0)
    # 贴着已移除区域、仍偏亮且低饱和的 1~2px 抗锯齿灰白边做羽化透明，避免贴纸感的亮边残留。
    dil = ndimage.binary_dilation(removed, iterations=2)
    halo = dil & ~removed & (alpha > 0) & (mn >= 158) & (chroma <= 48)
    out[halo, 3] = (out[halo, 3] * 0.25).astype(np.uint8)
    return Image.fromarray(out, "RGBA")


def remove_interior_white_pass(im: Image.Image) -> tuple[Image.Image, int]:
    """删除一轮被深色线稿围住的封闭白色背景口袋；返回 (图像, 删除个数)。"""
    arr = np.array(im.convert("RGBA"))
    rgb = arr[:, :, :3].astype(np.int16)
    alpha = arr[:, :, 3]
    mn = rgb.min(axis=2)
    chroma = rgb.max(axis=2) - mn

    # 只把接近纯白、低饱和的像素填入候选。阈值放宽会把头发上的抗锯齿暖色像素也并进来，
    # 导致整个连通域的外圈被橙色发丝占据，反而漏删白洞。
    cand = (mn >= 238) & (chroma <= 16) & (alpha >= 100)
    lab, n = ndimage.label(cand)
    if n == 0:
        return im, 0
    slices = ndimage.find_objects(lab)
    removed_now = np.zeros(alpha.shape, dtype=bool)
    removed_count = 0
    h, w = alpha.shape

    for i, sl in enumerate(slices, start=1):
        if sl is None:
            continue
        sy, sx = sl
        # 与画布边缘相连的白色已在第一步处理，这里只处理封闭区域
        if sy.start == 0 or sx.start == 0 or sy.stop >= h or sx.stop >= w:
            continue
        sub_lab = lab[sy, sx]
        local_m = sub_lab == i
        area = int(local_m.sum())
        if area < 6:
            continue

        # 只在该连通域周围 ±4px 的小窗口内计算边界环，避免对整张图做形态学运算
        y0 = max(0, sy.start - 5)
        y1 = min(h, sy.stop + 5)
        x0 = max(0, sx.start - 5)
        x1 = min(w, sx.stop + 5)
        m = lab[y0:y1, x0:x1] == i
        a_loc = alpha[y0:y1, x0:x1]
        ring = ndimage.binary_dilation(m, iterations=4) & ~ndimage.binary_dilation(m, iterations=1) & (a_loc >= 80)
        if int(ring.sum()) < 4:
            continue

        rr = rgb[y0:y1, x0:x1][ring]
        r_min = rr.min(axis=1)
        r_chroma = rr.max(axis=1) - r_min
        orange = ((rr[:, 0] - rr[:, 2] > 65) & (rr[:, 1] - rr[:, 2] > 8) & (rr[:, 0] > 140)).mean()
        dark = (r_min < 115).mean()
        pale = ((r_min >= 170) & (r_chroma <= 65)).mean()
        skin = ((rr[:, 0] > 205) & (rr[:, 1] > 140) & (rr[:, 2] > 105) & (rr[:, 0] - rr[:, 2] < 115)).mean()

        # 封闭背景：边界以深色线稿为主，且不是橙色描边包着的白色特效，也不是米白服饰/皮肤/眼白
        if orange < 0.55 and pale < 0.42 and skin < 0.35 and dark >= 0.30:
            removed_now[y0:y1, x0:x1] |= m
            removed_count += 1

    if removed_count == 0:
        return im, 0

    out = arr.copy()
    out[removed_now] = (0, 0, 0, 0)
    # 仅对刚被删掉的白洞边缘做 1px 羽化，避免反复衰减其它边缘
    rim = ndimage.binary_dilation(removed_now, iterations=1) & ~removed_now & (out[:, :, 3] > 0)
    halo = rim & (mn >= 205) & (chroma <= 40)
    out[halo, 3] = (out[halo, 3] * 0.30).astype(np.uint8)
    return Image.fromarray(out, "RGBA"), removed_count


def remove_interior_white(im: Image.Image) -> Image.Image:
    """迭代到不再发现新的封闭白洞为止（有时相邻白洞会连成一片，删掉后才会露出其余）。"""
    total = 0
    for _ in range(20):
        im, n = remove_interior_white_pass(im)
        total += n
        if n == 0:
            break
    return im


def keep_main_component(im: Image.Image) -> Image.Image:
    arr = np.array(im.convert("RGBA"))
    mask = arr[:, :, 3] > 40
    labels, count = ndimage.label(mask, structure=np.ones((3, 3), dtype=int))
    if count == 0:
        return im
    sizes = ndimage.sum(mask, labels, index=np.arange(1, count + 1))
    largest = float(sizes.max())
    keep_labels = [i + 1 for i, a in enumerate(sizes) if a >= max(48.0, largest * 0.06)]
    keep_mask = np.isin(labels, keep_labels)
    out = arr.copy()
    out[~keep_mask] = 0
    return Image.fromarray(out, "RGBA")


def trim_and_scale(im: Image.Image, target_h: int = TARGET_H) -> Image.Image:
    bbox = im.getbbox()
    if bbox is None:
        return im
    im = im.crop(bbox)
    w, h = im.size
    if h != target_h:
        new_w = max(1, round(w * target_h / h))
        # 预乘 alpha 后缩放，避免透明区域把相邻白色抗锯齿像素“拉”回来形成白斑
        im = im.convert("RGBa").resize((new_w, target_h), Image.LANCZOS).convert("RGBA")
    canvas = Image.new("RGBA", (im.width + 16, im.height + 8), (0, 0, 0, 0))
    canvas.paste(im, (8, 4), im)
    return canvas


def process(src: Path, dst: Path) -> int:
    dst.mkdir(parents=True, exist_ok=True)
    count = 0
    for path in sorted(src.glob("chibi_*.png")):
        im = Image.open(path).convert("RGBA")
        im = flood_remove_white(im)
        im = keep_main_component(im)
        im = trim_and_scale(im)
        # 在输出分辨率上清理封闭白洞：边界判断按 512px 高素材调校，先缩放再清理更稳定
        im = remove_interior_white(im)
        im.save(dst / path.name, optimize=True)
        count += 1
    return count


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--src", type=Path, default=DEFAULT_SRC)
    parser.add_argument("--dst", type=Path, default=DEFAULT_DST)
    args = parser.parse_args()
    n = process(args.src, args.dst)
    print(f"processed {n} sprites -> {args.dst}")


if __name__ == "__main__":
    main()
