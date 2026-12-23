"""对 carry_policy_dialog_sim 的渲染做程序化布局校验 + ASCII 预览。

检查项：
1. 文字宽度超出所在 Rect（label 不裁剪，超出即溢出/互相压盖）
2. 文字 Rect 越出当前窗口
3. 对普通尺寸和紧凑尺寸逐一做 1×、2× 校验
输出：违规清单 + 每个状态的 ASCII 结构预览。
"""
from PIL import Image, ImageDraw

import carry_policy_dialog_sim as S
from rimworld_imgui.context import IMGUIContext
from rimworld_imgui.fonts import load_font
from rimworld_imgui.geometry import Rect

records: list[tuple[Rect, str, object, float]] = []
_orig_label = IMGUIContext.label


def patched_label(self, rect, text, *a, **k):
    records.append((rect, text, self.font, self.scale))
    return _orig_label(self, rect, text, *a, **k)


IMGUIContext.label = patched_label


def check(window_width, window_height):
    bad = []
    for rect, text, font, scale in records:
        if rect is None or not text.strip():
            continue
        f = load_font(font, scale, text)
        tw = ImageDraw.Draw(Image.new("RGBA", (8, 8))).textlength(text, font=f)
        w = tw / scale
        if w > rect.width + 2:
            bad.append(f"OVERFLOW  '{text}' 文字宽{w:.0f}px > 框宽{rect.width:.0f}px  rect=({rect.x:.0f},{rect.y:.0f})")
        if rect.x_max > window_width + 1 or rect.y_max > window_height + 1 or rect.x < -1 or rect.y < -1:
            bad.append(f"OUT-OF-WIN '{text}' rect=({rect.x:.0f},{rect.y:.0f},{rect.width:.0f},{rect.height:.0f})")
    return bad


def ascii_preview(img: Image.Image, cols=110) -> str:
    rows = int(img.height / img.width * cols * 0.45)
    small = img.convert("L").resize((cols, rows))
    ramp = " .:-=+*#%@"
    out = []
    for y in range(rows):
        line = "".join(ramp[min(9, small.getpixel((x, y)) * 10 // 256)] for x in range(cols))
        out.append(line)
    return "\n".join(out)


if __name__ == "__main__":
    failures = 0
    for name, state in S.STATES.items():
        for scale in (1.0, 2.0):
            records.clear()
            ctx = S.draw_frame(dict(state, scale=scale))
            issues = check(*state.get("size", (S.WIN_W, S.WIN_H)))
            failures += len(issues)
            print(f"{name} {scale:g}x: {len(issues)} violations")
            for issue in issues:
                print(" ", issue)
            if name == "2_added" and scale == 1.0:
                print(ascii_preview(ctx.render()))
    raise SystemExit(int(failures > 0))
