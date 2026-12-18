# ---- qr_core（天河落共用片段，打包时内联进脚本）--------------------------------
# 二维码编码器：qr_matrix(文字) -> 方阵 [[bool]]（True=黑），字节模式、纠错 M、版本 1~15。与 sheet-qr 里的同一份实现。
# 二维码编码器（字节模式，纠错等级 M，版本 1~15）。按 ISO/IEC 18004 独立实现，没有用第三方库。

# 版本 -> (每块纠错码字数, [(块数, 每块数据码字数), ...])，纠错等级 M
_QR_M = {
    1: (10, [(1, 16)]), 2: (16, [(1, 28)]), 3: (26, [(1, 44)]), 4: (18, [(2, 32)]), 5: (24, [(2, 43)]),
    6: (16, [(4, 27)]), 7: (18, [(4, 31)]), 8: (22, [(2, 38), (2, 39)]), 9: (22, [(3, 36), (2, 37)]),
    10: (26, [(4, 43), (1, 44)]), 11: (30, [(1, 50), (4, 51)]), 12: (22, [(6, 36), (2, 37)]),
    13: (22, [(8, 37), (1, 38)]), 14: (24, [(4, 40), (5, 41)]), 15: (24, [(5, 41), (5, 42)]),
}
_QR_ALIGN = {
    1: [], 2: [6, 18], 3: [6, 22], 4: [6, 26], 5: [6, 30], 6: [6, 34], 7: [6, 22, 38], 8: [6, 24, 42],
    9: [6, 26, 46], 10: [6, 28, 50], 11: [6, 30, 54], 12: [6, 32, 58], 13: [6, 34, 62],
    14: [6, 26, 46, 66], 15: [6, 26, 48, 70],
}


def _gf_tables():
    exp = [0] * 512
    log = [0] * 256
    x = 1
    for i in range(255):
        exp[i] = x
        log[x] = i
        x <<= 1
        if x & 0x100:
            x ^= 0x11D
    for i in range(255, 512):
        exp[i] = exp[i - 255]
    return exp, log


_GF_EXP, _GF_LOG = _gf_tables()


def _gf_mul(a, b):
    if a == 0 or b == 0:
        return 0
    return _GF_EXP[_GF_LOG[a] + _GF_LOG[b]]


def rs_ecc(data, n):
    """Reed-Solomon 纠错码：data 是码字列表，返回 n 个纠错码字。"""
    gen = [1]
    for i in range(n):
        nxt = [0] * (len(gen) + 1)
        for j, g in enumerate(gen):
            nxt[j] ^= g
            nxt[j + 1] ^= _gf_mul(g, _GF_EXP[i])
        gen = nxt
    rem = [0] * n
    for d in data:
        f = d ^ rem[0]
        rem = rem[1:] + [0]
        for j in range(n):
            rem[j] ^= _gf_mul(gen[j + 1], f)
    return rem


def _bch(value, poly, bits):
    v = value << bits
    plen = poly.bit_length()
    while v.bit_length() >= plen:
        v ^= poly << (v.bit_length() - plen)
    return (value << bits) | v


def qr_capacity(ver):
    ec, groups = _QR_M[ver]
    data_cw = sum(n * k for n, k in groups)
    head = 4 + (8 if ver < 10 else 16)
    return (data_cw * 8 - head) // 8


def qr_pick_version(nbytes):
    for v in range(1, 16):
        if qr_capacity(v) >= nbytes:
            return v
    return None


def _codewords(data, ver):
    ec, groups = _QR_M[ver]
    data_cw = sum(n * k for n, k in groups)
    bits = []

    def put(val, n):
        for i in range(n - 1, -1, -1):
            bits.append((val >> i) & 1)
    put(4, 4)
    put(len(data), 8 if ver < 10 else 16)
    for b in data:
        put(b, 8)
    cap = data_cw * 8
    put(0, min(4, cap - len(bits)))
    while len(bits) % 8:
        bits.append(0)
    cws = [int("".join(str(b) for b in bits[i:i + 8]), 2) for i in range(0, len(bits), 8)]
    pad = [0xEC, 0x11]
    i = 0
    while len(cws) < data_cw:
        cws.append(pad[i % 2])
        i += 1
    blocks, eccs, pos = [], [], 0
    for n, k in groups:
        for _ in range(n):
            blk = cws[pos:pos + k]
            pos += k
            blocks.append(blk)
            eccs.append(rs_ecc(blk, ec))
    out = []
    for i in range(max(len(b) for b in blocks)):
        for b in blocks:
            if i < len(b):
                out.append(b[i])
    for i in range(ec):
        for e in eccs:
            out.append(e[i])
    return out


def _mask_bit(m, r, c):
    if m == 0:
        return (r + c) % 2 == 0
    if m == 1:
        return r % 2 == 0
    if m == 2:
        return c % 3 == 0
    if m == 3:
        return (r + c) % 3 == 0
    if m == 4:
        return (r // 2 + c // 3) % 2 == 0
    if m == 5:
        return (r * c) % 2 + (r * c) % 3 == 0
    if m == 6:
        return ((r * c) % 2 + (r * c) % 3) % 2 == 0
    return ((r + c) % 2 + (r * c) % 3) % 2 == 0


def _penalty(g):
    n = len(g)
    p = 0
    for lines in (g, [[g[r][c] for r in range(n)] for c in range(n)]):
        for row in lines:
            run = 1
            for i in range(1, n):
                if row[i] == row[i - 1]:
                    run += 1
                else:
                    if run >= 5:
                        p += run - 2
                    run = 1
            if run >= 5:
                p += run - 2
            s = "".join("1" if x else "0" for x in row)
            for pat in ("10111010000", "00001011101"):
                i = s.find(pat)
                while i >= 0:
                    p += 40
                    i = s.find(pat, i + 1)
    for r in range(n - 1):
        for c in range(n - 1):
            v = g[r][c]
            if v == g[r][c + 1] == g[r + 1][c] == g[r + 1][c + 1]:
                p += 3
    dark = sum(sum(1 for x in row if x) for row in g)
    p += abs(dark * 20 - n * n * 10) // (n * n) * 10
    return p


def qr_matrix(text):
    """文本（UTF-8 编码）→ 二维码模块矩阵 [[True=黑, ...], ...]，不含四周空白。太长（超过版本 15 容量）抛 ValueError。"""
    data = bytearray(text.encode("utf-8")) if not isinstance(text, (bytes, bytearray)) else bytearray(text)
    ver = qr_pick_version(len(data))
    if ver is None:
        raise ValueError("内容太长（%d 字节），二维码装不下，请缩短网址或清单地址" % len(data))
    n = ver * 4 + 17
    grid = [[False] * n for _ in range(n)]
    func = [[False] * n for _ in range(n)]

    def setf(r, c, v):
        grid[r][c] = v
        func[r][c] = True

    for (fr, fc) in ((0, 0), (0, n - 7), (n - 7, 0)):
        for dr in range(-1, 8):
            for dc in range(-1, 8):
                r, c = fr + dr, fc + dc
                if 0 <= r < n and 0 <= c < n:
                    d = max(abs(dr - 3), abs(dc - 3))
                    setf(r, c, d != 2 and d != 4)
    for i in range(8, n - 8):
        setf(6, i, i % 2 == 0)
        setf(i, 6, i % 2 == 0)
    al = _QR_ALIGN[ver]
    for r0 in al:
        for c0 in al:
            if (r0 == 6 and c0 == 6) or (r0 == 6 and c0 == al[-1]) or (r0 == al[-1] and c0 == 6):
                continue
            for dr in range(-2, 3):
                for dc in range(-2, 3):
                    setf(r0 + dr, c0 + dc, max(abs(dr), abs(dc)) != 1)
    # 预留格式信息区（先占位）
    for i in range(9):
        func[8][i] = func[i][8] = True
    for i in range(8):
        func[8][n - 1 - i] = func[n - 1 - i][8] = True
    setf(n - 8, 8, True)   # 暗模块
    if ver >= 7:
        vbits = _bch(ver, 0x1F25, 12)
        for i in range(18):
            b = bool((vbits >> i) & 1)
            r, c = i // 3, n - 11 + i % 3
            setf(r, c, b)
            setf(c, r, b)
    cws = _codewords(data, ver)
    bits = []
    for cw in cws:
        for i in range(7, -1, -1):
            bits.append(bool((cw >> i) & 1))
    k = 0
    col = n - 1
    upward = True
    while col > 0:
        if col == 6:
            col -= 1
        rows = range(n - 1, -1, -1) if upward else range(n)
        for r in rows:
            for c in (col, col - 1):
                if not func[r][c]:
                    grid[r][c] = bits[k] if k < len(bits) else False
                    k += 1
        upward = not upward
        col -= 2

    def with_mask(m):
        g = [row[:] for row in grid]
        for r in range(n):
            for c in range(n):
                if not func[r][c] and _mask_bit(m, r, c):
                    g[r][c] = not g[r][c]
        fbits = _bch((0 << 3) | m, 0x537, 10) ^ 0x5412   # 纠错等级 M = 00
        fb = [bool((fbits >> i) & 1) for i in range(15)]
        for i in range(6):
            g[i][8] = fb[i]
        g[7][8] = fb[6]
        g[8][8] = fb[7]
        g[8][7] = fb[8]
        for i in range(9, 15):
            g[8][14 - i] = fb[i]
        for i in range(8):
            g[8][n - 1 - i] = fb[i]
        for i in range(8, 15):
            g[n - 15 + i][8] = fb[i]
        g[n - 8][8] = True
        return g

    best = None
    for m in range(8):
        g = with_mask(m)
        pen = _penalty(g)
        if best is None or pen < best[0]:
            best = (pen, g)
    return best[1]

# ---- qr_core 结束 ------------------------------------------------------------
