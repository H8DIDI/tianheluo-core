# ---- layout_pack（天河落共用片段，打包时内联进脚本）---------------------------------
# 纯计算的视口排布：把一批 (对象, 宽mm, 高mm) 装进 W×H 的可用区，返回每张图纸上的位置。不依赖 Revit。
# 坐标：原点在可用区左上角，x 向右、y 向下，单位 mm。


def pack_sheets(items, W, H, gap, mode, cols, rows, max_per):
    """items = [(view, w, h)]。返回 (sheets, oversize)：
    sheets = [[(view, x, y, w, h), ...], ...]（x,y 为视口左上角相对可用区左上角，y 向下）；
    oversize = 单个视图本身就比可用区大的视图名。"""
    sheets, over = [], []
    if mode == 'grid':
        cw = (W - gap * (cols - 1)) / float(cols)
        ch = (H - gap * (rows - 1)) / float(rows)
        per = cols * rows
        if max_per > 0:
            per = min(per, max_per)
        cur = []
        for it in items:
            v, w, h = it
            if w > cw + 0.5 or h > ch + 0.5:
                over.append(v.Name)
            i = len(cur)
            r, c = i // cols, i % cols
            x0 = c * (cw + gap) + (cw - w) / 2.0
            y0 = r * (ch + gap) + (ch - h) / 2.0
            cur.append((v, x0, y0, w, h))
            if len(cur) >= per:
                sheets.append(cur)
                cur = []
        if cur:
            sheets.append(cur)
        return sheets, over

    # 自动装箱：大图优先，一行一行填；行放不下换行，整张放不下换图纸
    cur, row, x, y, rowh = [], [], 0.0, 0.0, 0.0

    def flush_sheet():
        if cur:
            sheets.append(list(cur))
        del cur[:]

    for v, w, h in items:
        if w > W + 0.5 or h > H + 0.5:
            over.append(v.Name)
        if max_per > 0 and len(cur) >= max_per:
            flush_sheet()
            x, y, rowh = 0.0, 0.0, 0.0
        if x > 0 and x + gap + w > W + 0.5:          # 这行放不下 → 换行
            y += rowh + gap
            x, rowh = 0.0, 0.0
        if y > 0 and y + h > H + 0.5:                # 这页放不下 → 换图纸
            flush_sheet()
            x, y, rowh = 0.0, 0.0, 0.0
        px = x + (gap if x > 0 else 0.0)
        cur.append((v, px, y, w, h))
        x = px + w
        rowh = max(rowh, h)
    flush_sheet()
    return sheets, over


def _shift_for_anchor(placed, W, H, anchor):
    """装箱后按起点整体平移：topleft 不动；bottomleft 贴下边；center 整体居中。"""
    if not placed or anchor == 'topleft':
        return 0.0, 0.0
    maxx = max(x + w for _, x, y, w, h in placed)
    maxy = max(y + h for _, x, y, w, h in placed)
    if anchor == 'bottomleft':
        return 0.0, H - maxy
    return (W - maxx) / 2.0, (H - maxy) / 2.0
