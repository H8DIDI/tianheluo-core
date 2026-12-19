# ---- print_core（天河落共用片段，打包时内联进脚本；Sendit 三件套打包时也带一份）-------------
# 用 Revit 打印管理器（PrintManager）把图纸直接送打印机，或用 PDF 打印机打印成 PDF 文件。
# 2018–2026 通用：PrintManager / PrintParameters 这些接口这几年没变（已对照各年 RevitAPI 核对）。
# 依赖：DB、System（脚本里已 import）。纯函数 pc_* 不碰 Revit，可离线测试。
import re as _pc_re
import os as _pc_os

# ISO A 系列纸张（mm，短边 × 长边）
PC_ISO = [("A0", 841.0, 1189.0), ("A1", 594.0, 841.0), ("A2", 420.0, 594.0), ("A3", 297.0, 420.0), ("A4", 210.0, 297.0)]
_PC_DIM = _pc_re.compile(r"(\d+(?:\.\d+)?)\s*(?:mm)?\s*[x×X\*]\s*(\d+(?:\.\d+)?)\s*(mm|in|英寸|\"|毫米)?", _pc_re.I)
_PC_ISO = _pc_re.compile(r"(?:^|[^A-Za-z0-9])(?:ISO\s*)?A\s*([0-4])(?![0-9])", _pc_re.I)
PC_PDF_HINTS = ("microsoft print to pdf", "pdf")


def pc_paper_dims(name):
    """纸张名 → (短边, 长边) mm；认不出返回 None。认「A3」「ISO A1」「594 x 841 mm」「11 x 17 in」等写法；
    名字里同时有 A 号和尺寸（加长图纸常见）时以尺寸为准。"""
    s = name or ""
    m = _PC_DIM.search(s)
    if m:
        a, b = float(m.group(1)), float(m.group(2))
        unit = (m.group(3) or "").lower()
        if unit in ("in", "英寸", "\""):
            a, b = a * 25.4, b * 25.4
        elif a < 60 and b < 60:          # 没写单位又很小，按英寸（如 11x17）
            a, b = a * 25.4, b * 25.4
        if a > 0 and b > 0:
            return (min(a, b), max(a, b))
    m = _PC_ISO.search(s)
    if m:
        for k, w, h in PC_ISO:
            if k == "A" + m.group(1):
                return (w, h)
    return None


def pc_match_paper(w_mm, h_mm, names, tol=0.03):
    """按图框尺寸挑纸：先找尺寸相符的（误差 3% 以内）；没有就挑能装下的最小一张（打印时缩放到纸面）。
    返回 (纸张名, 是否尺寸相符)；一张都装不下时返回最大的一张（False）；names 为空返回 (None, False)。"""
    s0, s1 = min(w_mm, h_mm), max(w_mm, h_mm)
    best, best_area, fits = None, None, []
    for n in names:
        d = pc_paper_dims(n)
        if d is None:
            continue
        if abs(d[0] - s0) <= s0 * tol and abs(d[1] - s1) <= s1 * tol:
            area = d[0] * d[1]
            if best is None or area < best_area:
                best, best_area = n, area
        if d[0] >= s0 * (1 - tol) and d[1] >= s1 * (1 - tol):
            fits.append((d[0] * d[1], n))
    if best is not None:
        return best, True
    if fits:
        fits.sort()
        return fits[0][1], False
    sized = [(pc_paper_dims(n)[0] * pc_paper_dims(n)[1], n) for n in names if pc_paper_dims(n)]
    if sized:
        sized.sort()
        return sized[-1][1], False
    return (names[0] if names else None), False


def pc_is_pdf_printer(name):
    n = (name or "").lower()
    return "pdf" in n


def pc_pick_pdf_printer(printers):
    """从已装打印机里挑一台 PDF 打印机：优先 Microsoft Print to PDF。没有返回 None。"""
    for p in printers:
        if (p or "").lower() == "microsoft print to pdf":
            return p
    for p in printers:
        if pc_is_pdf_printer(p):
            return p
    return None


def pc_safe_name(s):
    s = _pc_re.sub(r'[<>:"/\\|?*\r\n\t]', "_", (s or "").strip())
    return s or "图纸"


def pc_unique_path(folder, base, ext, used):
    """folder/base.ext；重名（本批已用或磁盘上已有）时加 (2)、(3)…"""
    p = _pc_os.path.join(folder, base + ext)
    n = 2
    while p.lower() in used or _pc_os.path.exists(p):
        p = _pc_os.path.join(folder, "%s (%d)%s" % (base, n, ext))
        n += 1
    used.add(p.lower())
    return p


# ------------------------------------------------------------------ Revit 部分
def pc_printers():
    """已装打印机名列表（默认打印机排第一）。"""
    import clr as _pc_clr
    _pc_clr.AddReference("System.Drawing")
    from System.Drawing.Printing import PrinterSettings
    names = [str(p) for p in PrinterSettings.InstalledPrinters]
    try:
        d = PrinterSettings().PrinterName
        if d in names:
            names.remove(d)
            names.insert(0, d)
    except Exception:
        pass
    return names


def pc_sheet_size_mm(doc, sheet):
    """图纸上图框的宽、高（mm）；没有图框时按图纸外轮廓。取不到返回 (841, 594)。"""
    try:
        tbs = DB.FilteredElementCollector(doc, sheet.Id).OfCategory(DB.BuiltInCategory.OST_TitleBlocks) \
            .WhereElementIsNotElementType().ToElements()
        for tb in tbs:
            pw = tb.get_Parameter(DB.BuiltInParameter.SHEET_WIDTH)
            ph = tb.get_Parameter(DB.BuiltInParameter.SHEET_HEIGHT)
            if pw is not None and ph is not None and pw.AsDouble() > 0 and ph.AsDouble() > 0:
                return pw.AsDouble() * 304.8, ph.AsDouble() * 304.8
            bb = tb.get_BoundingBox(sheet)
            if bb is not None:
                return (bb.Max.X - bb.Min.X) * 304.8, (bb.Max.Y - bb.Min.Y) * 304.8
    except Exception:
        pass
    try:
        o = sheet.Outline
        w, h = (o.Max.U - o.Min.U) * 304.8, (o.Max.V - o.Min.V) * 304.8
        if w > 10 and h > 10:
            return w, h
    except Exception:
        pass
    return 841.0, 594.0


def pc_paper_names(doc):
    out = []
    try:
        for ps in doc.PrintManager.PaperSizes:
            out.append(ps.Name)
    except Exception:
        pass
    return out


def _pc_paper_obj(pm, name):
    for ps in pm.PaperSizes:
        if ps.Name == name:
            return ps
    return None


def _pc_set(pp, attr, value):
    try:
        setattr(pp, attr, value)
        return True
    except Exception:
        return False


def pc_apply_settings(doc, pm, paper_name, landscape, opt):
    """把当前打印设置改成「任务中」并按 opt 设好（必须在事务里调用）。opt 键：
    zoom（'fit' 适应纸面 / 100 等百分比）、color（'color' / 'gray' / 'black'）、hide_crop、hide_scope、hide_ref、hide_tags。"""
    ps = pm.PrintSetup
    try:
        ps.CurrentPrintSetting = ps.InSession
    except Exception:
        pass
    pp = ps.CurrentPrintSetting.PrintParameters
    paper = _pc_paper_obj(pm, paper_name) if paper_name else None
    if paper is not None:
        _pc_set(pp, "PaperSize", paper)
    _pc_set(pp, "PageOrientation", DB.PageOrientationType.Landscape if landscape else DB.PageOrientationType.Portrait)
    _pc_set(pp, "PaperPlacement", DB.PaperPlacementType.Center)
    z = opt.get("zoom", "fit")
    if z == "fit":
        _pc_set(pp, "ZoomType", DB.ZoomType.FitToPage)
    else:
        _pc_set(pp, "ZoomType", DB.ZoomType.Zoom)
        _pc_set(pp, "Zoom", int(z))
    _pc_set(pp, "HiddenLineViews", DB.HiddenLineViewsType.VectorProcessing)
    _pc_set(pp, "ColorDepth", {"gray": DB.ColorDepthType.GrayScale, "black": DB.ColorDepthType.BlackLine}.get(
        opt.get("color", "color"), DB.ColorDepthType.Color))
    _pc_set(pp, "RasterQuality", DB.RasterQualityType.High)
    _pc_set(pp, "HideCropBoundaries", bool(opt.get("hide_crop", True)))
    _pc_set(pp, "HideScopeBoxes", bool(opt.get("hide_scope", True)))
    _pc_set(pp, "HideReforWorkPlanes", bool(opt.get("hide_ref", True)))
    _pc_set(pp, "HideUnreferencedViewTags", bool(opt.get("hide_tags", True)))
    _pc_set(pp, "ViewLinksinBlue", False)
    pm.Apply()
    return paper is not None


def pc_print_sheets(doc, sheets, printer, opt, folder=None, name_fn=None, combine_name=None, progress=None):
    """打印一批图纸。folder 为空 → 直接送打印机；否则打印到文件（PDF 打印机打印成 .pdf）。
    combine_name 有值且打印到文件 → 合并成一个文件（纸张按第一张图纸挑）。
    name_fn(sheet) → 文件名（不含扩展名）。progress(i, n) 可为空。
    返回 (成功列表, 失败列表)：成功是文件路径或「图号 图名」，失败是说明文字。"""
    pm = doc.PrintManager
    pm.SelectNewPrintDriver(printer)
    papers = pc_paper_names(doc)
    to_file = bool(folder)
    ext = ".pdf" if pc_is_pdf_printer(printer) else (".prn" if to_file else "")
    ok, bad, used = [], [], set()
    copies = int(opt.get("copies", 1) or 1)

    def setup(sheet, path):
        w, h = pc_sheet_size_mm(doc, sheet)
        paper, exact = pc_match_paper(w, h, papers)
        t = DB.Transaction(doc, "天河落：打印设置")
        t.Start()
        try:
            pm.PrintToFile = to_file
            if not combine_name:
                try:
                    pm.PrintRange = DB.PrintRange.Current
                    pm.CombinedFile = False
                except Exception:
                    pass
            if to_file:
                pm.PrintToFileName = path
            o = dict(opt)
            if not exact and o.get("zoom") != "fit":
                o["zoom"] = "fit"       # 纸张尺寸对不上时只能缩放到纸面
            pc_apply_settings(doc, pm, paper, w >= h, o)
            try:
                pm.CopyNumber = copies
            except Exception:
                pass
            t.Commit()
        except Exception:
            if t.HasStarted() and not t.HasEnded():
                t.RollBack()
            raise
        return paper, exact

    label = lambda s: "%s %s" % (s.SheetNumber, s.Name)
    if combine_name and to_file:
        path = pc_unique_path(folder, pc_safe_name(combine_name), ext, used)
        try:
            setup(sheets[0], path)
            vs = DB.ViewSet()
            for s in sheets:
                vs.Insert(s)
            t = DB.Transaction(doc, "天河落：打印范围")
            t.Start()
            pm.PrintRange = DB.PrintRange.Select
            vss = pm.ViewSheetSetting
            try:
                vss.CurrentViewSheetSet = vss.InSession
            except Exception:
                pass
            vss.CurrentViewSheetSet.Views = vs
            pm.CombinedFile = True
            pm.Apply()
            t.Commit()
            if pm.SubmitPrint():
                ok.append(path)
            else:
                bad.append("合并打印没有完成")
        except Exception as ex:
            bad.append("合并打印失败：%s" % ex)
        return ok, bad
    n = len(sheets)
    for i, s in enumerate(sheets):
        if progress is not None:
            try:
                if progress(i, n) is False:
                    break
            except Exception:
                pass
        try:
            path = None
            if to_file:
                path = pc_unique_path(folder, pc_safe_name(name_fn(s) if name_fn else label(s)), ext, used)
            paper, exact = setup(s, path)
            if pm.SubmitPrint(s):
                ok.append(path or label(s) + ("" if exact else "（纸张%s，已缩放）" % (paper or "默认")))
            else:
                bad.append("%s：打印没有完成" % label(s))
        except Exception as ex:
            bad.append("%s：%s" % (label(s), ex))
    return ok, bad
