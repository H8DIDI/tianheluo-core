# ---- rfa_preview（天河落共用片段，打包时内联进脚本）--------------------------------
# 不打开 Revit 族，直接从 .rfa 文件里读：预览图（PNG）、类别、保存版本。
# 和云族库服务端 services/zu/rfa_info.py 是同一份读法（那边改了这里也要跟着改）。
# 用法：rfa_preview(文件字节) -> dict(png=bytes 或 None, category, version)
import re
import struct

CFB_SIG = b"\xd0\xcf\x11\xe0\xa1\xb1\x1a\xe1"
FREESECT, ENDOFCHAIN = 0xFFFFFFFF, 0xFFFFFFFE
PNG_SIG = b"\x89PNG\r\n\x1a\n"


class CfbError(ValueError):
    pass


class Cfb(object):
    """极简 OLE 复合文档读取器（只读，够读 Revit 的几个流）。"""

    def __init__(self, data):
        if len(data) < 512 or data[:8] != CFB_SIG:
            raise CfbError("不是 OLE 复合文档（不是 Revit 文件或已损坏）")
        self.d = data
        self.ss = 1 << struct.unpack_from("<H", data, 0x1E)[0]
        self.mss = 1 << struct.unpack_from("<H", data, 0x20)[0]
        n_fat = struct.unpack_from("<I", data, 0x2C)[0]
        dir_start = struct.unpack_from("<I", data, 0x30)[0]
        self.cutoff = struct.unpack_from("<I", data, 0x38)[0]
        mini_fat_start = struct.unpack_from("<I", data, 0x3C)[0]
        n_mini_fat = struct.unpack_from("<I", data, 0x40)[0]
        difat_start = struct.unpack_from("<I", data, 0x44)[0]
        n_difat = struct.unpack_from("<I", data, 0x48)[0]
        fat_secs = list(struct.unpack_from("<109I", data, 0x4C))
        s = difat_start
        per = self.ss // 4 - 1
        for _ in range(n_difat):
            if s in (FREESECT, ENDOFCHAIN):
                break
            vals = struct.unpack_from("<%dI" % (per + 1), data, self._off(s))
            fat_secs.extend(vals[:per])
            s = vals[per]
        fat_secs = [x for x in fat_secs[:max(n_fat, 0) or len(fat_secs)] if x not in (FREESECT, ENDOFCHAIN)]
        self.fat = []
        for fs in fat_secs:
            self.fat.extend(struct.unpack_from("<%dI" % (self.ss // 4), data, self._off(fs)))
        self.minifat = []
        if n_mini_fat and mini_fat_start not in (FREESECT, ENDOFCHAIN):
            raw = self._chain(mini_fat_start)
            self.minifat = list(struct.unpack("<%dI" % (len(raw) // 4), raw[:len(raw) // 4 * 4]))
        dirs = self._chain(dir_start)
        self.entries = []
        for i in range(len(dirs) // 128):
            e = dirs[i * 128:(i + 1) * 128]
            nl = struct.unpack_from("<H", e, 64)[0]
            name = e[:max(nl - 2, 0)].decode("utf-16-le", "replace")
            typ = e[66]
            start, size = struct.unpack_from("<IQ", e, 116)
            if self.ss == 512:
                size &= 0xFFFFFFFF
            self.entries.append((name, typ, start, size))
        root = self.entries[0] if self.entries else None
        self.ministream = self._chain(root[2])[:root[3]] if root and root[1] == 5 and root[3] else b""

    def _off(self, sec):
        return (sec + 1) * self.ss

    def _chain(self, start, limit=1 << 28):
        out, s, seen = [], start, 0
        while s not in (FREESECT, ENDOFCHAIN) and s < len(self.fat) + 1:
            o = self._off(s)
            out.append(self.d[o:o + self.ss])
            seen += 1
            if seen * self.ss > limit or s >= len(self.fat):
                break
            s = self.fat[s]
        return b"".join(out)

    def _mini_chain(self, start):
        out, s, n = [], start, 0
        while s not in (FREESECT, ENDOFCHAIN) and s < len(self.minifat):
            o = s * self.mss
            out.append(self.ministream[o:o + self.mss])
            s = self.minifat[s]
            n += 1
            if n > 1 << 22:
                break
        return b"".join(out)

    def names(self):
        return [e[0] for e in self.entries if e[1] == 2]

    def stream(self, name):
        for n, typ, start, size in self.entries:
            if typ == 2 and n == name:
                if size < self.cutoff:
                    return self._mini_chain(start)[:size]
                return self._chain(start)[:size]
        return None


_VER_PATTERNS = [
    re.compile(r"Format:\s*(20\d\d)"),
    re.compile(r"Autodesk Revit (?:Architecture |Structure |MEP )?(20\d\d)"),
    re.compile(r"Revit Build:\s*Autodesk Revit (?:Architecture |Structure |MEP )?(20\d\d)"),
    re.compile(r"\b(20[12]\d)\s*\(Build"),
]


def parse_basic_info(raw):
    """BasicFileInfo 流 → 版本号字符串（如 '2024'），认不出返回 ''。"""
    if not raw:
        return ""
    texts = []
    for enc, skip in (("utf-16-le", 0), ("utf-16-le", 1), ("utf-16-be", 0), ("utf-16-be", 1), ("utf-8", 0), ("latin-1", 0)):
        try:
            texts.append(raw[skip:].decode(enc, "ignore"))
        except Exception:
            pass
    for pat in _VER_PATTERNS:
        for t in texts:
            m = pat.search(t)
            if m:
                return m.group(1)
    return ""


def extract_png(raw):
    if not raw:
        return None
    i = raw.find(PNG_SIG)
    if i < 0:
        return None
    j = raw.find(b"IEND", i)
    if j < 0:
        return None
    return raw[i:j + 8]


def rfa_preview(data):
    c = Cfb(data)
    atom = c.stream("PartAtom") or b""
    try:
        txt = atom.decode("utf-8", "ignore")
    except Exception:
        txt = ""
    cat = ""
    for m in re.finditer(r"<category>(.*?)</category>", txt, re.S):
        body = m.group(1)
        t = re.search(r"<term>(.*?)</term>", body, re.S)
        if t and "adsk:revit:grouping" in body:
            cat = t.group(1).strip()
    return dict(png=extract_png(c.stream("RevitPreview4.0")), category=cat, version=parse_basic_info(c.stream("BasicFileInfo")))
# ---- rfa_preview 结束 --------------------------------------------------------------
