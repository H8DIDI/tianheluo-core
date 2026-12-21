# -*- coding: utf-8 -*-
"""不开 Revit，直接从 .rfa / .rvt / .rte / .rft 文件里读出：保存版本、族类别、族名、类型和参数、预览图。

Revit 文件是 OLE 复合文档（CFB），里面有几个公开的流：
  BasicFileInfo   UTF-16 文本，含「Autodesk Revit 2024」「Format: 2024」这类版本信息
  PartAtom        Atom XML，含族类别、族名、每个类型的参数值（族文件才有）
  RevitPreview4.0 预览图，里面嵌着一张 PNG
只用标准库，CPython 3.8+ 可用（服务器上也能跑）。
"""
import re
import struct
import xml.etree.ElementTree as ET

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


# ------------------------------------------------------------------ 版本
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


# ------------------------------------------------------------------ PartAtom
def _local(tag):
    return tag.split("}", 1)[-1] if "}" in tag else tag


def _pname(c):
    return c.attrib.get("{urn:schemas-autodesk-com:partatom}displayName") or c.attrib.get("displayName") or _local(c.tag)


def _pval(c):
    val = (c.text or "").strip()
    unit = c.attrib.get("units") or ""
    if unit and val:
        val = val + " " + unit
    return val


def parse_part_atom(raw):
    """PartAtom XML → dict：
    title 族名；category Revit 族类别（如「照明设备」）；omniclass；product_version 保存版本；
    types [{'name', 'params': {参数名: 值}}]（每个族类型的参数值）；
    groups {参数分组: {参数名: 值}}（族本身的参数，如「基于工作平面」「OmniClass 编号」）。"""
    out = {"title": "", "category": "", "omniclass": "", "product_version": "", "types": [], "groups": {}}
    if not raw:
        return out
    txt = None
    for enc in ("utf-8", "utf-16"):
        try:
            txt = raw.decode(enc)
            if "<" in txt:
                break
        except Exception:
            continue
    if not txt:
        return out
    i = txt.find("<")
    txt = txt[i:] if i >= 0 else txt
    txt = re.sub(r"<\?xml[^>]*\?>", "", txt, count=1).strip("\x00 \r\n\ufeff")
    try:
        root = ET.fromstring(txt)
    except ET.ParseError:
        return out
    for c in root:
        if _local(c.tag) == "title" and c.text and not out["title"]:
            out["title"] = c.text.strip()
    for el in root.iter():
        tag = _local(el.tag)
        if tag == "category":
            term, scheme = "", ""
            for c in el:
                if _local(c.tag) == "term":
                    term = (c.text or "").strip()
                elif _local(c.tag) == "scheme":
                    scheme = (c.text or "").strip()
            if not term:
                continue
            if scheme == "adsk:revit:grouping":
                out["category"] = term
            elif "oc" in scheme.lower():
                out["omniclass"] = term
        elif tag == "product-version" and el.text and not out["product_version"]:
            out["product_version"] = el.text.strip()
        elif tag == "group":
            gname, vals = "", {}
            for c in el:
                if _local(c.tag) == "title":
                    gname = (c.text or "").strip()
                elif _local(c.tag) != "group":
                    vals[_pname(c)] = _pval(c)
            if vals:
                out["groups"].setdefault(gname or "其他", {}).update(vals)
        elif tag == "part":
            t = {"name": "", "params": {}}
            for c in el:
                if _local(c.tag) == "title":
                    t["name"] = (c.text or "").strip()
                else:
                    t["params"][_pname(c)] = _pval(c)
            out["types"].append(t)
    return out


# ------------------------------------------------------------------ 预览图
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


# ------------------------------------------------------------------ 汇总
def read_info(data):
    """bytes → dict：version, category, title, omniclass, types, groups, png(bytes 或 None), streams。"""
    cfb = Cfb(data)
    info = parse_part_atom(cfb.stream("PartAtom"))
    info["version"] = parse_basic_info(cfb.stream("BasicFileInfo")) or info.get("product_version", "")
    info["png"] = extract_png(cfb.stream("RevitPreview4.0"))
    info["streams"] = cfb.names()
    return info


if __name__ == "__main__":
    import json
    import sys
    for p in sys.argv[1:]:
        with open(p, "rb") as f:
            inf = read_info(f.read())
        png = inf.pop("png")
        inf["png_bytes"] = len(png) if png else 0
        print(p)
        print(json.dumps(inf, ensure_ascii=False, indent=1)[:3000])
