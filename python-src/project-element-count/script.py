# -*- coding: utf-8 -*-
"""项目构件统计：统计整个项目里各类别构件实例的数量，弹窗显示前 30 类，并可导出 CSV 表格。
只读，不修改模型。"""
import csv
import io
import os
import re

from pyrevit import revit, DB, forms

TITLE = "项目构件统计"
TOP_N = 30          # 弹窗里最多显示多少个类别
PROGRESS_STEP = 200  # 每处理多少个构件刷新一次进度条


def revit_year():
    return int(__revit__.Application.VersionNumber)


def count_by_category(doc):
    """统计整个项目的构件实例（不含族类型），返回 (rows, 构件总数, 是否被用户取消)。
    rows 是 [(类别名, 数量)]，按数量从多到少排序。"""
    collector = DB.FilteredElementCollector(doc).WhereElementIsNotElementType()
    elements = collector.ToElements()
    total = len(elements)
    counts = {}

    with forms.ProgressBar("正在统计构件 ({value}/{max_value})", cancellable=True) as pb:
        for i, elem in enumerate(elements):
            if pb.cancelled:
                return [], total, True
            cat = elem.Category
            if cat is not None:
                counts[cat.Name] = counts.get(cat.Name, 0) + 1
            if i % PROGRESS_STEP == 0 or i == total - 1:
                pb.update_progress(i + 1, total)

    rows = sorted(counts.items(), key=lambda kv: (-kv[1], kv[0]))
    return rows, total, False


def safe_filename(name):
    """把文档名变成能用作文件名的字符串。"""
    cleaned = re.sub(r'[\\/:*?"<>|]', "_", name).strip()
    return cleaned or "项目"


def export_csv(path, rows, doc):
    """把统计结果写成 CSV（带 BOM，Excel 直接打开不乱码）。"""
    counted = sum(n for _, n in rows)
    with io.open(path, "w", encoding="utf-8-sig", newline="") as f:
        w = csv.writer(f)
        w.writerow(["项目", "Revit 版本", "类别数", "构件总数"])
        w.writerow([doc.Title, __revit__.Application.VersionName + " / Revit " + str(revit_year()),
                    len(rows), counted])
        w.writerow([])
        w.writerow(["序号", "类别", "数量", "占比(%)"])
        for i, (name, n) in enumerate(rows, 1):
            pct = 100.0 * n / counted if counted else 0.0
            w.writerow([i, name, n, "{:.2f}".format(pct)])


def main():
    doc = revit.doc
    if doc is None or doc.IsFamilyDocument:
        forms.alert("请在项目文件（.rvt）里运行，族文件不统计。", title=TITLE)
        return

    rows, total, cancelled = count_by_category(doc)
    if cancelled:
        forms.alert("已取消，未生成统计结果。", title=TITLE)
        return
    if not rows:
        forms.alert("这个项目里没有可统计的构件。", title=TITLE)
        return

    counted = sum(n for _, n in rows)
    lines = ["{}. {}：{}".format(i, name, n) for i, (name, n) in enumerate(rows[:TOP_N], 1)]
    more = "\n……（还有 {} 个类别未显示，可导出 CSV 查看全部）".format(len(rows) - TOP_N) if len(rows) > TOP_N else ""
    forms.alert(
        "项目：{}\n共 {} 个构件，{} 个类别\n\n{}{}".format(
            doc.Title, counted, len(rows), "\n".join(lines), more),
        title=TITLE)

    if not forms.alert("是否把完整的统计结果导出为 CSV 表格？", title=TITLE, yes=True, no=True):
        return
    path = forms.save_file(file_ext="csv", default_name="构件统计_" + safe_filename(doc.Title) + ".csv",
                           title="保存统计结果")
    if not path:
        return  # 用户取消
    if not path.lower().endswith(".csv"):
        path += ".csv"
    try:
        export_csv(path, rows, doc)
    except Exception as err:
        forms.alert("导出失败：{}".format(err), title=TITLE)
        return
    forms.alert("已导出 {} 个类别到：\n{}".format(len(rows), os.path.normpath(path)), title=TITLE)


if __name__ == "__main__":
    main()
