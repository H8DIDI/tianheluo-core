# -*- coding: utf-8 -*-
"""梁端点连接设置：把框选中的所有结构梁的端点批量设为「允许连接」或「不允许连接」。
运行时弹出两个按钮让用户选模式；每个梁有两个端点（0=起点、1=终点），只改动当前状态与目标状态不同的端点。
写模型标准流程：选择模式 → 读取选择集与当前状态 → 预览确认 → 单个事务写入 → 统计成功/失败 → 一次 Ctrl+Z 撤销全部。
在 Revit 2018~2026 都能运行。
"""
from pyrevit import revit, DB, forms
from Autodesk.Revit.DB.Structure import StructuralFramingUtils


# ---- 跨版本兼容（Revit 2018–2026）----
def eid_int(eid):
    """ElementId -> int。2024+ 有 .Value，2018-2025 有 .IntegerValue（2026 已删）。"""
    v = getattr(eid, "Value", None)
    return int(v) if v is not None else int(eid.IntegerValue)


TITLE = "梁端点连接设置"
MODE_ALLOW = "允许连接"
MODE_DISALLOW = "不允许连接"


def is_structural_framing(e):
    """是不是结构框架类图元（梁/支撑等结构构件），这类图元才有端点连接开关。"""
    if e is None or not isinstance(e, DB.FamilyInstance):
        return False
    cat = e.Category
    if cat is None:
        return False
    return cat.Id == DB.ElementId(DB.BuiltInCategory.OST_StructuralFraming)


def main():
    doc = revit.doc
    if doc is None or doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行（不能在族编辑器里）。", title=TITLE)
        return
    if doc.IsReadOnly:
        forms.alert("当前文档是只读的，无法修改梁端点。", title=TITLE)
        return

    ids = list(revit.uidoc.Selection.GetElementIds())
    if not ids:
        forms.alert("请先在视图里框选（或点选）要处理的梁，再运行插件。", title=TITLE)
        return

    # 1) 让用户选模式：允许连接 / 不允许连接
    mode = forms.CommandSwitchWindow.show(
        [MODE_ALLOW, MODE_DISALLOW],
        message="要把选中梁的端点设为哪种状态？")
    if mode is None:
        return  # 取消
    want_allowed = (mode == MODE_ALLOW)

    # 2) 过滤结构梁，按目标状态挑出需要改动的端点
    targets = []          # [(ElementId, [要改的端点列表])]
    skipped_not_beam = 0
    skipped_read_fail = 0
    already_ok = 0
    for eid in ids:
        e = doc.GetElement(eid)
        if not is_structural_framing(e):
            skipped_not_beam += 1
            continue
        ends_to_change = []
        try:
            for end in (0, 1):
                cur = StructuralFramingUtils.IsJoinAllowedAtEnd(e, end)
                if bool(cur) != want_allowed:
                    ends_to_change.append(end)
                else:
                    already_ok += 1
        except Exception:
            skipped_read_fail += 1
            continue
        if ends_to_change:
            targets.append((e.Id, ends_to_change))

    if not targets:
        forms.alert(
            "选中的梁端点都已经是「{}」，无需修改。\n"
            "（选中图元 {} 个；非结构梁/支撑 {} 个；状态读取失败 {} 个；已是目标状态的端点 {} 个）".format(
                mode, len(ids), skipped_not_beam, skipped_read_fail, already_ok),
            title=TITLE)
        return

    total_ends = sum(len(ends) for _id, ends in targets)
    # 3) 预览确认
    msg = ("将对 {} 根梁的 {} 个端点设为「{}」。\n\n"
           "已经是该状态的端点会自动跳过，只改动状态不同的端点。\n"
           "所有改动在一个事务内完成，写入后按 Ctrl+Z 可一步撤销。\n\n"
           "跳过：非结构梁/支撑 {} 个，状态读取失败 {} 个，已是目标状态的端点 {} 个。\n\n"
           "确定继续吗？").format(len(targets), total_ends, mode,
                                skipped_not_beam, skipped_read_fail, already_ok)
    if not forms.alert(msg, title=TITLE, yes=True, no=True):
        return

    # 4) 单个事务：按模式把目标端点设为对应状态
    ok_ends = 0
    failed_ends = 0
    fail_log = []
    with revit.Transaction(TITLE):
        for eid, ends in targets:
            e = doc.GetElement(eid)
            if e is None:
                failed_ends += len(ends)
                fail_log.append("梁{} 找不到图元".format(eid_int(eid)))
                continue
            for end in ends:
                try:
                    if want_allowed:
                        StructuralFramingUtils.AllowJoinAtEnd(e, end)
                    else:
                        StructuralFramingUtils.DisallowJoinAtEnd(e, end)
                    ok_ends += 1
                except Exception as ex:
                    failed_ends += 1
                    fail_log.append("梁{} 端点{} 失败: {}".format(
                        eid_int(eid), "起点" if end == 0 else "终点", ex))

    for line in fail_log:
        print("[失败] " + line)

    msg = "完成：成功设为「{}」{} 个端点，失败 {} 个。\n".format(mode, ok_ends, failed_ends)
    if fail_log:
        msg += "\n【失败原因，可发给开发者】\n" + "\n".join(fail_log[:12])
    msg += "\n按 Ctrl+Z 可一步撤销。"
    if len(msg) > 2600:
        msg = msg[:2600] + "\n…（完整见日志 logs 目录）"
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
