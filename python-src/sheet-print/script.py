# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "图纸\n批量打印"
__author__ = "tianheluo"
__doc__ = ("勾选图纸后一键批量打印：直接送打印机/绘图仪，或打印成 PDF（每张一个或合并成一个）。"
           "按每张图框大小自动挑纸张和横竖向（A0~A4、加长图都认），可选彩色/灰度/黑白、份数、1:1 或缩放到纸面。\n"
           "Revit 2018~2021 没有自带 PDF 导出，用系统的「Microsoft Print to PDF」打印机出 PDF；2022 起用 Revit 自带 PDF 导出。不修改模型。")

# ============================================================
# 纯计算在 _shared/print_core.py 的 pc_* 函数（离线测试见 tests/test_ref_ports.py）
# ============================================================
import re as _re


def natural_key(s):
    return [int(t) if t.isdigit() else t.lower() for t in _re.split(r"(\d+)", s or "")]


def render_name(template, number, name, project, date):
    out = template or "{图号} {图名}"
    for k, v in (("{图号}", number), ("{图名}", name), ("{项目}", project), ("{日期}", date)):
        out = out.replace(k, v or "")
    return out.strip() or number or "图纸"


# ============================================================
# Revit
# ============================================================
import io
import os
import json
import time
import clr
import System
from System.Collections.Generic import List
from pyrevit import revit, DB, forms

# @include _shared/compat.py
# @include _shared/print_core.py

TITLE = "图纸批量打印"
CFG_PATH = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), "KaifaTools", "批量打印设置.json")
OUT_PRINTER = "直接送打印机 / 绘图仪"
OUT_PDF_EACH = "打印成 PDF（每张图纸一个文件）"
OUT_PDF_ONE = "打印成 PDF（合并成一个文件）"


def load_cfg():
    try:
        with io.open(CFG_PATH, "r", encoding="utf-8") as f:
            return json.load(f)
    except Exception:
        return {}


def save_cfg(c):
    try:
        d = os.path.dirname(CFG_PATH)
        if not os.path.isdir(d):
            os.makedirs(d)
        with io.open(CFG_PATH, "w", encoding="utf-8") as f:
            f.write(json.dumps(c, ensure_ascii=False, indent=2))
    except Exception:
        pass


def all_sheets(doc):
    out = [s for s in DB.FilteredElementCollector(doc).OfClass(DB.ViewSheet).ToElements()
           if not s.IsPlaceholder and not s.IsTemplate]
    out.sort(key=lambda s: natural_key(s.SheetNumber))
    return out


def pick_sheets(doc, uidoc):
    sheets = all_sheets(doc)
    if not sheets:
        return None
    sel = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    sel = [s for s in sel if isinstance(s, DB.ViewSheet) and not s.IsPlaceholder]
    if sel:
        sel.sort(key=lambda s: natural_key(s.SheetNumber))
        ans = forms.CommandSwitchWindow.show(["打印选中的 {} 张图纸".format(len(sel)), "从全部图纸里重新勾选"],
                                             message="项目浏览器里已选中图纸：")
        if not ans:
            return None
        if ans.startswith("打印选中"):
            return sel
    labels = ["{}  {}".format(s.SheetNumber, s.Name) for s in sheets]
    picked = forms.SelectFromList.show(labels, title="勾选要打印的图纸（共 {} 张）".format(len(sheets)),
                                       button_name="下一步", multiselect=True)
    if not picked:
        return None
    return [sheets[labels.index(p)] for p in picked]


def export_pdf_native(doc, sheets, folder, name_fn, combine_name, color):
    """Revit 2022+ 自带 PDF 导出：纸张按图框自动、矢量输出。"""
    opts = DB.PDFExportOptions()
    for attr, val in (("HideCropBoundaries", True), ("HideScopeBoxes", True), ("HideReferencePlane", True),
                      ("HideUnreferencedViewTags", True), ("MaskCoincidentLines", True)):
        try:
            setattr(opts, attr, val)
        except Exception:
            pass
    try:
        opts.PaperFormat = DB.ExportPaperFormat.Default      # 按图框大小
    except Exception:
        pass
    try:
        opts.ColorDepth = {"gray": DB.ColorDepthType.GrayScale, "black": DB.ColorDepthType.BlackLine}.get(color, DB.ColorDepthType.Color)
    except Exception:
        pass
    ok, bad, used = [], [], set()
    opts.Combine = True        # FileName 只在 Combine=True 时生效
    if combine_name:
        path = pc_unique_path(folder, pc_safe_name(combine_name), ".pdf", used)
        opts.FileName = os.path.splitext(os.path.basename(path))[0]
        try:
            if doc.Export(folder, List[DB.ElementId]([s.Id for s in sheets]), opts):
                ok.append(path)
            else:
                bad.append("合并导出没有完成")
        except Exception as ex:
            bad.append("合并导出失败：%s" % ex)
        return ok, bad
    with forms.ProgressBar(title="正在导出 PDF…", cancellable=True) as pb:
        for i, s in enumerate(sheets):
            if pb.cancelled:
                break
            pb.update_progress(i, len(sheets))
            path = pc_unique_path(folder, pc_safe_name(name_fn(s)), ".pdf", used)
            opts.FileName = os.path.splitext(os.path.basename(path))[0]
            try:
                if doc.Export(folder, List[DB.ElementId]([s.Id]), opts):
                    ok.append(path)
                else:
                    bad.append("%s：导出没有完成" % s.SheetNumber)
            except Exception as ex:
                bad.append("%s：%s" % (s.SheetNumber, ex))
    return ok, bad


def main():
    doc, uidoc = revit.doc, revit.uidoc
    if doc is None or doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行。", title=TITLE)
        return
    cfg = load_cfg()
    sheets = pick_sheets(doc, uidoc)
    if sheets is None:
        if not all_sheets(doc):
            forms.alert("项目里没有图纸。", title=TITLE)
        return
    out = forms.CommandSwitchWindow.show([OUT_PRINTER, OUT_PDF_EACH, OUT_PDF_ONE], message="{} 张图纸，输出到：".format(len(sheets)))
    if not out:
        return
    printers = pc_printers()
    printer, folder, native = None, None, False
    if out == OUT_PRINTER:
        real = [p for p in printers if not pc_is_pdf_printer(p)] + [p for p in printers if pc_is_pdf_printer(p)]
        if not real:
            forms.alert("这台电脑上没有装打印机。", title=TITLE)
            return
        last = cfg.get("printer")
        if last in real:
            real.remove(last)
            real.insert(0, last)
        printer = forms.SelectFromList.show(real, title="选择打印机（第一个是上次用的或默认打印机）", button_name="下一步")
        if not printer:
            return
    else:
        native = THL_HAS_PDF_EXPORT
        if not native:
            printer = pc_pick_pdf_printer(printers)
            if printer is None:
                forms.alert("Revit 2021 及更早版本要用 PDF 打印机出 PDF，但这台电脑上没找到。\n"
                            "请在 Windows「设置 → 打印机和扫描仪」里添加「Microsoft Print to PDF」后再试。", title=TITLE)
                return
        folder = forms.pick_folder(title="选择 PDF 保存位置")
        if not folder:
            return

    color = {"彩色": "color", "灰度": "gray", "黑白线条": "black"}.get(
        forms.CommandSwitchWindow.show(["彩色", "灰度", "黑白线条"], message="颜色：") or "", None)
    if color is None:
        return
    zoom = "fit"
    copies = 1
    if not native:
        z = forms.CommandSwitchWindow.show(["按图框原尺寸 1:1（纸张对得上时）", "缩放到纸面"], message="缩放：")
        if not z:
            return
        zoom = 100 if z.startswith("按图框") else "fit"
    if out == OUT_PRINTER:
        s = forms.ask_for_string(default=str(cfg.get("copies", 1)), prompt="打印份数：", title=TITLE)
        if s is None:
            return
        try:
            copies = max(1, min(99, int(s)))
        except Exception:
            copies = 1
    template, combine_name = cfg.get("template", "{图号} {图名}"), None
    project = ""
    try:
        project = doc.ProjectInformation.Name or doc.Title
    except Exception:
        project = doc.Title
    date = time.strftime("%Y-%m-%d")
    if out == OUT_PDF_EACH:
        t = forms.ask_for_string(default=template, prompt="文件名模板（可用 {图号} {图名} {项目} {日期}）：", title=TITLE)
        if t is None:
            return
        template = t or template
    elif out == OUT_PDF_ONE:
        combine_name = forms.ask_for_string(default="%s_图纸_%s" % (project, time.strftime("%Y%m%d")), prompt="合并后的文件名：", title=TITLE)
        if not combine_name:
            return
    name_fn = lambda sh: render_name(template, sh.SheetNumber, sh.Name, project, date)

    # 预览：每张图纸配哪种纸
    lines = ["将{}：{} 张图纸".format("打印" if out == OUT_PRINTER else "输出 PDF", len(sheets))]
    if printer:
        lines.append("打印机：{}".format(printer))
    if folder:
        lines.append("保存到：{}".format(folder))
    if not native:
        try:
            doc.PrintManager.SelectNewPrintDriver(printer)
            papers = pc_paper_names(doc)
        except Exception as ex:
            forms.alert("选不了这台打印机：{}\n{}".format(printer, ex), title=TITLE)
            return
        lines.append("")
        miss = 0
        for i, sh in enumerate(sheets):
            w, h = pc_sheet_size_mm(doc, sh)
            paper, exact = pc_match_paper(w, h, papers)
            miss += 0 if exact else 1
            if i < 12:
                lines.append("· {} {}：图框 {:.0f}×{:.0f} → {}{}".format(sh.SheetNumber, sh.Name[:16], w, h, paper or "默认纸张",
                                                                     "" if exact else "（缩放）"))
        if len(sheets) > 12:
            lines.append("…… 共 {} 张".format(len(sheets)))
        if miss:
            lines.append("\n有 {} 张图纸这台打印机没有尺寸相符的纸，会缩放到能装下的最小纸张。".format(miss))
    else:
        lines.append("用 Revit 自带 PDF 导出，纸张按每张图框大小。")
    lines.append("\n不修改模型。开始吗？")
    if not forms.alert("\n".join(lines), title=TITLE, yes=True, no=True):
        return
    cfg.update({"printer": printer or cfg.get("printer"), "copies": copies, "template": template})
    save_cfg(cfg)

    if native:
        ok, bad = export_pdf_native(doc, sheets, folder, name_fn, combine_name, color)
    else:
        opt = {"zoom": zoom, "color": color, "copies": copies}
        with forms.ProgressBar(title="正在打印…", cancellable=True) as pb:
            def prog(i, n):
                if pb.cancelled:
                    return False
                pb.update_progress(i, n)
                return True
            ok, bad = pc_print_sheets(doc, sheets, printer, opt, folder=folder, name_fn=name_fn,
                                      combine_name=combine_name, progress=prog)
    msg = ["完成：成功 {} 个，失败 {} 个。".format(len(ok), len(bad))]
    if folder and ok:
        msg.append("文件在：{}".format(folder))
    if out == OUT_PRINTER and ok:
        msg.append("已送到打印机「{}」，可在 Windows 打印队列里查看进度。".format(printer))
    if bad:
        msg.append("\n失败的：\n" + "\n".join(bad[:15]))
    forms.alert("\n".join(msg), title=TITLE)


if __name__ == "__main__":
    main()
