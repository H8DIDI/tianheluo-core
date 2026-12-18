# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "轴网标高\n整理"
__author__ = "tianheluo"
__doc__ = ("整理当前视图里的轴网和标高：\n"
           "①还原到三维范围：在视图里被拖成二维端点的轴线、标高，端点回到模型（三维）范围；\n"
           "②轴号换端：所选轴网/标高的轴号头在两端之间互换（两端都显示或都不显示的不动）；\n"
           "③两端都显示轴号 / 只显示一端。可选只处理选中的或视图里全部。一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def flip_bubbles(b0, b1):
    """返回换端后的 (端0显示, 端1显示)；两端相同时不变。"""
    if b0 == b1:
        return b0, b1
    return b1, b0


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "轴网标高整理"
MODES = ["还原到三维范围", "轴号换端", "两端都显示轴号", "只显示起点一端轴号"]


def main():
    doc, uidoc = revit.doc, revit.uidoc
    view = doc.ActiveView
    sel = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    datums = [e for e in sel if isinstance(e, DB.DatumPlane)]
    if not datums:
        datums = [e for e in DB.FilteredElementCollector(doc, view.Id).WhereElementIsNotElementType()
                  if isinstance(e, (DB.Grid, DB.Level))]
    if not datums:
        forms.alert("当前视图里没有轴网或标高。", title=TITLE)
        return
    mode = forms.CommandSwitchWindow.show(MODES, message="{} 个轴网/标高（{}）".format(
        len(datums), "选中的" if sel else "视图里全部"))
    if not mode:
        return
    ends = (DB.DatumEnds.End0, DB.DatumEnds.End1)
    ok, skip, bad = 0, 0, []
    with revit.Transaction(TITLE):
        for d in datums:
            try:
                if mode == "还原到三维范围":
                    changed = False
                    for en in ends:
                        if d.GetDatumExtentTypeInView(en, view) == DB.DatumExtentType.ViewSpecific:
                            d.SetDatumExtentType(en, view, DB.DatumExtentType.Model)
                            changed = True
                    if changed:
                        ok += 1
                    else:
                        skip += 1
                    continue
                if not d.CanBeVisibleInView(view):
                    skip += 1
                    continue
                b0 = d.IsBubbleVisibleInView(ends[0], view)
                b1 = d.IsBubbleVisibleInView(ends[1], view)
                if mode == "轴号换端":
                    n0, n1 = flip_bubbles(b0, b1)
                elif mode == "两端都显示轴号":
                    n0, n1 = True, True
                else:
                    n0, n1 = True, False
                if (n0, n1) == (b0, b1):
                    skip += 1
                    continue
                for en, want in zip(ends, (n0, n1)):
                    if want:
                        d.ShowBubbleInView(en, view)
                    else:
                        d.HideBubbleInView(en, view)
                ok += 1
            except Exception as ex:
                bad.append("{}：{}".format(d.Name, ex))
    msg = "已处理 {} 个，{} 个无需改动。".format(ok, skip)
    if bad:
        msg += "\n失败 {} 个（视图样板控制或不在此视图显示）：\n".format(len(bad)) + "\n".join(bad[:10])
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
