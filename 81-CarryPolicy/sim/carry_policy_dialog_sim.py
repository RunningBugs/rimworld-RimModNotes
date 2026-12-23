"""携带方案管理界面的离线布局样例。图标用单字代替，交互由游戏测试覆盖。"""
from pathlib import Path
from xml.etree import ElementTree

from rimworld_imgui import Color, GameFont, IMGUIContext, Rect, TextAnchor

MOD = Path(__file__).resolve().parents[1]
KEYS = {el.tag: el.text for el in ElementTree.parse(
    MOD / "Common/Languages/ChineseSimplified/Keyed/Keys.xml").getroot()}
WIN_W, WIN_H = 1160, 760
MARGIN, HEADER, FOOTER, GAP = 18, 34, 40, 12
ENTRY_HEIGHT, OPTION_HEIGHT = 40, 36
LEFT, CENTER, RIGHT = TextAnchor.MIDDLE_LEFT, TextAnchor.MIDDLE_CENTER, TextAnchor.MIDDLE_RIGHT
WHITE = Color(1, 1, 1)
GREY = Color(.72, .75, .77)
ACCENT = Color(.61, .85, .89)
BACKGROUND = Color(.085, .10, .11)
SECTION = Color(.17, .17, .17)
LINE = Color(.48, .52, .54)
STRIPE = Color(.21, .21, .21)
SELECTED = Color(.16, .27, .30)
ACTIVE = Color(.32, .32, .24)
BUTTON = Color(.42, .31, .18)


def fill(ctx, rect, color):
    ctx.draw_texture(rect, ctx.solid_tex(color), color=WHITE)


def panel(ctx, rect, color=SECTION, border=LINE):
    fill(ctx, rect, border)
    fill(ctx, rect.contracted_by(1), color)


def label(ctx, rect, text, color=WHITE, anchor=LEFT, font=GameFont.SMALL):
    ctx.font, ctx.anchor = font, anchor
    ctx.label(rect, text, color)


def button(ctx, rect, text):
    panel(ctx, rect, BUTTON, BACKGROUND)
    label(ctx, rect, text, anchor=CENTER)


def icon(ctx, x, y, glyph):
    rect = Rect(x, y, 24, 24)
    fill(ctx, rect, Color(.23, .25, .27))
    label(ctx, rect, glyph, GREY, CENTER, GameFont.TINY)


def draw_entries(ctx, bounds, state):
    x, y, w = bounds.x, bounds.y, bounds.width
    area = Rect(x, y + HEADER, w, bounds.height - HEADER - FOOTER)
    panel(ctx, area)
    inside = area.contracted_by(1)
    unit = 63 if inside.width < 400 else 86
    field_x = inside.x_max - 30 - unit - 58
    label(ctx, Rect(x + 9, y, field_x - x - 12, HEADER), KEYS["CarryNameColumnLabel"])
    label(ctx, Rect(field_x, y, 58, HEADER), KEYS["CarryCountColumnLabel"], anchor=CENTER)
    label(ctx, Rect(field_x + 64, y, unit, HEADER), KEYS["CarryEstimateColumnLabel"], GREY)
    entries = state.get("entries", [])
    if not entries:
        mid = inside.y + inside.height / 2
        label(ctx, Rect(x, mid - 30, w, 26), KEYS["NoCarryEntries"], anchor=CENTER)
        label(ctx, Rect(x, mid, w, 26), KEYS["CarryEmptyHint"], GREY, CENTER)
    for i, (name, count, hint, scope) in enumerate(entries):
        row = Rect(inside.x, inside.y + i * ENTRY_HEIGHT, inside.width, ENTRY_HEIGHT)
        if i == state.get("editing"):
            fill(ctx, row, ACTIVE)
        elif i % 2:
            fill(ctx, row, STRIPE)
        icon(ctx, row.x + 7, row.y + 8, name[-1])
        right = field_x - 6
        if scope:
            compact = right - row.x - 38 < 216
            width = 52 if compact else 112
            filt = Rect(right - width, row.y + 7, width, 26)
            panel(ctx, filt, Color(.15, .22, .25), Color(.31, .45, .49))
            label(ctx, filt, KEYS["CarryFilter"] + ("" if compact else "  " + scope), ACCENT, CENTER)
            right = filt.x - 4
        else:
            label(ctx, Rect(right - 21, row.y, 18, row.height), "i", WHITE, CENTER)
            right -= 23
        label(ctx, Rect(row.x + 38, row.y, right - row.x - 38, row.height), name, ACCENT if scope else WHITE)
        number = Rect(field_x, row.y + 7, 58, 26)
        panel(ctx, number, SECTION, LINE)
        label(ctx, number.contracted_by(3), count)
        label(ctx, Rect(field_x + 64, row.y, unit - 5, ENTRY_HEIGHT), hint, GREY)
        label(ctx, Rect(row.x_max - 24, row.y, 18, ENTRY_HEIGHT), "×", GREY, CENTER)
    button(ctx, Rect(x, bounds.y_max - 32, 100, 32), KEYS["ClearAllCarryEntries"])
    label(ctx, Rect(x + 108, bounds.y_max - 32, w - 110, 32),
          KEYS["CarrySelectedCount"].format(len(entries)), GREY, RIGHT)


def draw_picker(ctx, bounds, state):
    x, y, w = bounds.x, bounds.y, bounds.width
    editing = "editing" in state
    offset = 70 if editing or state.get("folder") else 0
    if offset:
        button(ctx, Rect(x, y + 3, 65, 26), KEYS["CarryBack"])
    label(ctx, Rect(x + offset, y, 26, HEADER), "○", WHITE, CENTER)
    search = Rect(x + offset + 26, y + 3, w - offset - 26, 26)
    panel(ctx, search, BACKGROUND, LINE)
    placeholder = KEYS["CarrySearchWithin" if offset else "CarrySearchAll"]
    label(ctx, search.contracted_by(4), state.get("query", placeholder), GREY)
    area = Rect(x, y + HEADER, w, bounds.height - HEADER - FOOTER)
    panel(ctx, area)
    top = area.y + 1
    if editing:
        name, _, _, scope = state["entries"][state["editing"]]
        bar = Rect(x + 1, top, w - 2, OPTION_HEIGHT)
        fill(ctx, bar, SELECTED)
        label(ctx, Rect(x + 10, top, w - 112, OPTION_HEIGHT), KEYS["CarryEditingScope"].format(name), ACCENT)
        label(ctx, Rect(bar.x_max - 95, top, 84, OPTION_HEIGHT), scope, WHITE, RIGHT)
        top += OPTION_HEIGHT
    if not state["rows"]:
        label(ctx, area, KEYS["CarryNoResults"], GREY, CENTER)
    for i, option in enumerate(state["rows"]):
        row = Rect(x + 1, top + i * OPTION_HEIGHT, w - 2, OPTION_HEIGHT)
        assert row.y_max <= area.y_max, "样例只绘制一个视口内的行"
        if isinstance(option, str):
            fill(ctx, row, BACKGROUND)
            label(ctx, row.contracted_by(8), option, ACCENT)
            continue
        name, count, status = option
        if status:
            fill(ctx, row, SELECTED)
            fill(ctx, Rect(row.x, row.y, 3, row.height), ACCENT)
        elif i % 2:
            fill(ctx, row, STRIPE)
        check = Rect(row.x + 10, row.y + 9, 18, 18)
        panel(ctx, check, BACKGROUND, ACCENT if status else LINE)
        if status:
            label(ctx, check, "−" if status == "partial" else "✓", ACCENT, CENTER)
        icon(ctx, row.x + 38, row.y + 6, name[-1])
        label(ctx, Rect(row.x + 71, row.y, row.width - 81 - (94 if count else 0), row.height), name)
        if count:
            total = "2/3" if status == "partial" else KEYS["CarryTypeCount"].format(count)
            label(ctx, Rect(row.x_max - 99, row.y, 70, row.height), total, ACCENT, RIGHT)
            label(ctx, Rect(row.x_max - 24, row.y, 16, row.height), "▶", GREY, CENTER)
    bottom = bounds.y_max - 32
    if editing:
        for left, key in [(x, "CarrySelectAll"), (x + 110, "CarrySelectNone"), (x + w - 104, "CarryDone")]:
            button(ctx, Rect(left, bottom, 104, 32), KEYS[key])
    else:
        button(ctx, Rect(x, bottom, 120, 32), KEYS["CarryShowHome" if offset else "CarryShowItems"])
        key = "CarryLiveHint" if offset or state.get("query") else "CarryBrowseHint"
        label(ctx, Rect(x + 128, bottom, w - 128, 32), KEYS[key], GREY, RIGHT)


def draw_frame(state):
    width, height = state.get("size", (WIN_W, WIN_H))
    ctx = IMGUIContext(width, height, scale=state.get("scale", 1.0))
    panel(ctx, Rect(0, 0, width, height), BACKGROUND)
    label(ctx, Rect(MARGIN, 18, width - 36, 32), KEYS["CarryPolicyTitle"], font=GameFont.MEDIUM)
    label(ctx, Rect(MARGIN, 50, width - 36, 24), KEYS["CarryPolicyTip"])
    label(ctx, Rect(MARGIN, 92, 200, 32), "可用的方案", font=GameFont.MEDIUM)
    panel(ctx, Rect(MARGIN, 128, 200, height - 230))
    fill(ctx, Rect(MARGIN + 1, 129, 198, 31), ACTIVE)
    label(ctx, Rect(MARGIN + 10, 128, 180, 32), "默认携带方案*")
    button(ctx, Rect(MARGIN + 10, height - 152, 180, 40), "新的…")
    panel(ctx, Rect(MARGIN + 26, height - 92, 174, 24), BACKGROUND)
    start = MARGIN + 210
    label(ctx, Rect(start, 92, 365, 32), "默认携带方案 (默认)", font=GameFont.MEDIUM)
    for i, icon_name in enumerate(("删", "复", "改")):
        label(ctx, Rect(width - MARGIN - 32 - 42 * i, 92, 32, 32), icon_name, GREY, CENTER)
    space = width - MARGIN - start - GAP
    left = min(455, int(space * .51))
    draw_entries(ctx, Rect(start, 128, left, height - 196), state)
    draw_picker(ctx, Rect(start + left + GAP, 128, space - left, height - 196), state)
    button(ctx, Rect((width - 120) / 2, height - 55, 120, 40), "关闭")
    return ctx


HOME = ["常用类别", ("食物", 171, True), ("烹饪食品", 9, False), ("医疗药品", 3, "partial"),
        ("药物与成瘾品", 20, False), ("制成品", 83, False), "其他类别", ("原材料", 20, False),
        ("块堆", 8, False), ("武器", 77, False), ("物品", 185, False), ("衣物", 111, False)]
ENTRIES = [("任意食物", "2", "份", "171/171"), ("任意药品", "3", "件", "2/3"), ("草药", "1", "件", None)]
MEDS = ["勾选允许的物品 · 3 种", ("医药", None, True), ("草药", None, True), ("闪耀世界医药", None, False)]
STATES = {
    "1_empty": dict(rows=[r if isinstance(r, str) else (*r[:2], False) for r in HOME]),
    "2_added": dict(entries=ENTRIES, rows=HOME),
    "3_editing": dict(entries=ENTRIES, editing=1, rows=MEDS),
    "4_search": dict(entries=ENTRIES, query="药", rows=["类别", ("医疗药品", 3, "partial"),
                    ("药物与成瘾品", 20, False), "单独携带 · 3 种", ("医药", None, False), ("草药", None, True), MEDS[3]]),
    "5_empty_search": dict(entries=ENTRIES, query="不存在的物品", rows=[]),
    "6_compact": dict(entries=ENTRIES, editing=1, rows=MEDS, size=(1000, 744)),
    "7_subcategory": dict(entries=ENTRIES, folder=True, rows=[("任意食物", None, True), "子类别",
                         ("烹饪食品", 9, False), ("生食", 156, False), "单独携带 · 171 种", ("三文鱼", None, False)]),
}

if __name__ == "__main__":
    out = Path(__file__).parent / "out"
    out.mkdir(exist_ok=True)
    for name, state in STATES.items():
        draw_frame(state).save(out / f"{name}.png")
    draw_frame(dict(STATES["2_added"], scale=2.0)).save(out / "2_added_2x.png")
