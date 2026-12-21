# -*- coding: utf-8 -*-
"""三维轴网与基点显示控制：
在当前三维视图里，选择「显示」或「关闭」轴网与项目基点。
- 显示：勾选若干标高 → 在这些标高上显示轴网 → 显示项目基点。
- 关闭：关闭该视图所有轴网显示 → 隐藏项目基点。
只改视图的显示状态（不改模型几何），在单个事务内完成，可按 Ctrl+Z 撤销。
注意：三维视图显示轴网（View3D.ShowGridsOnLevels）是 Revit 2022 新增接口，故适配 2022~2026。

v0.2.0：增加「关闭」模式，与「显示」合并到同一插件，运行时用大按钮选择。
"""
from pyrevit import revit, DB, forms
from System.Collections.Generic import HashSet, List

TITLE = "三维轴网与基点显示控制"
MM = 304.8   # 内部长度单位是英尺：毫米 = 英尺 * MM

MODE_SHOW = u"显示轴网与基点"
MODE_HIDE = u"关闭轴网与基点"


class LevelItem(object):
    """标高列表里的一行：显示文字 + 携带的标高 ElementId。"""
    def __init__(self, eid, name, elev_mm):
        self.eid = eid
        self.name = u"{}  （{:.0f} mm）".format(name, elev_mm)


def get_basepoint_ids(doc):
    """返回项目基点元素的 ElementId 列表。"""
    return list(DB.FilteredElementCollector(doc)
                .OfCategory(DB.BuiltInCategory.OST_ProjectBasePoint)
                .WhereElementIsNotElementType()
                .ToElementIds())


def to_id_collection(ids):
    idc = List[DB.ElementId]()
    for i in ids:
        idc.Add(i)
    return idc


def main():
    doc = revit.doc
    uidoc = revit.uidoc
    if doc is None or doc.IsFamilyDocument:
        forms.alert(u"请在项目文件里运行。", title=TITLE)
        return

    # 1) 当前视图必须是三维视图
    view = uidoc.ActiveView
    if view is None or not isinstance(view, DB.View3D):
        forms.alert(u"请先把当前视图切换到一个三维视图，再运行本插件。", title=TITLE)
        return

    # 2) 选模式：显示 / 关闭
    mode = forms.CommandSwitchWindow.show(
        [MODE_SHOW, MODE_HIDE],
        message=u"请选择要执行的操作（作用于当前三维视图）：")
    if mode is None:
        return  # 取消

    # 3) 显示模式：先选标高
    level_ids = None
    sel_count = 0
    if mode == MODE_SHOW:
        levels = list(DB.FilteredElementCollector(doc)
                      .OfClass(DB.Level)
                      .WhereElementIsNotElementType()
                      .ToElements())
        if not levels:
            forms.alert(u"模型里没有标高，无法在三维视图显示轴网。", title=TITLE)
            return

        def elev(lvl):
            try:
                return float(lvl.Elevation)
            except Exception:
                return 0.0

        levels.sort(key=elev)
        items = []
        for lvl in levels:
            try:
                nm = lvl.Name or u"<未命名标高>"
            except Exception:
                nm = u"<未命名标高>"
            items.append(LevelItem(lvl.Id, nm, elev(lvl) * MM))

        chosen = forms.SelectFromList.show(
            items,
            title=u"选择在哪些标高上显示轴网（可多选）",
            button_name=u"确定显示",
            multiselect=True,
            name_attr="name")
        if not chosen:
            return  # 取消或未勾选

        level_ids = HashSet[DB.ElementId]()
        for it in chosen:
            level_ids.Add(it.eid)
        sel_count = len(chosen)

    # 4) 预览确认
    if mode == MODE_SHOW:
        msg = u"将在当前三维视图的 {} 个标高上显示轴网，并显示项目基点。\n\n是否继续？".format(sel_count)
    else:
        msg = u"将关闭当前三维视图的所有轴网显示，并隐藏项目基点。\n\n是否继续？"
    if not forms.alert(msg, title=u"确认", yes=True, no=True):
        return

    grid_ok = False
    base_ok = False
    note = u""

    cat_id = DB.ElementId(DB.BuiltInCategory.OST_ProjectBasePoint)
    bp_ids = get_basepoint_ids(doc)

    # 5) 单事务执行
    with revit.Transaction(TITLE):
        # 5a) 轴网：显示=所选标高；关闭=空集合（替换掉原有标高 → 全部关闭）
        try:
            target = level_ids if mode == MODE_SHOW else HashSet[DB.ElementId]()
            view.ShowGridsOnLevels(target)
            grid_ok = True
        except Exception as exc:
            note = u"轴网操作失败：{}".format(exc)

        # 5b) 项目基点：显示=类别可见并取消元素隐藏；关闭=类别隐藏并隐藏元素
        try:
            if view.CanCategoryBeHidden(cat_id):
                view.SetCategoryHidden(cat_id, mode == MODE_HIDE)
            if bp_ids:
                if mode == MODE_SHOW:
                    view.UnhideElements(to_id_collection(bp_ids))
                else:
                    view.HideElements(to_id_collection(bp_ids))
                base_ok = True
        except Exception as exc:
            note = (note + u"\n" if note else u"") + u"项目基点操作失败：{}".format(exc)

    # 6) 刷新视图并报告
    try:
        uidoc.RefreshActiveView()
    except Exception:
        pass

    if mode == MODE_SHOW:
        msg = u"完成：轴网已在 {} 个标高上显示。\n项目基点：{}。".format(
            sel_count, u"已显示" if base_ok else u"未找到或无法处理")
    else:
        msg = u"完成：轴网显示已关闭。\n项目基点：{}。".format(
            u"已隐藏" if base_ok else u"未找到或无法处理")
    if note:
        msg += u"\n\n【说明】\n" + note
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
