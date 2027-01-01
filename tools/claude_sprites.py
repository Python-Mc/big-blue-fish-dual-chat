"""V1.2.1 Claude 素材去贴纸化脚本。

输入：code/BigBlueFish.Windows/assets/claude/chibi_*.png（原 CC BY-NC-SA 4.0 素材，保持不改）
输出：code/BigBlueFish.Windows/assets/claude_v2/chibi_*.png
处理：
  1) 从边缘 flood-fill 近白像素，去掉素材自带的粗白边贴纸框（角色内部封闭的白色围裙不会被误伤）；
  2) 删除与主体不相连的小装饰组件（星星/爱心/音符等漂浮特效），只保留主体；
  3) 统一裁切透明边距并把角色缩放到统一高度 512px，保证与鱼鱼干净的线稿站姿观感一致。
用法：python tools/claude_sprites.py [--src PATH] [--dst PATH]
"""
from __future__ import annotations

import argparse
import sys
from collections import deque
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
    # 素材是“模切贴纸”：外圈有一圈浅灰描边包着白色宽边。近白/浅灰低饱和且与画布边缘连通的一律去掉；
    # 角色内部被深色线稿包围的白色围裙/高光不连通边缘，不会被误伤。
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
        im = im.resize((new_w, target_h), Image.LANCZOS)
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
