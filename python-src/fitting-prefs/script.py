# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "管件\n选择设置"
__author__ = "tianheluo"
__doc__ = ("批量设置风管/水管类型的「布管系统配置」：弯头、三通（或接头）、四通、变径、天圆地方、直通、管帽各用哪个管件族，一次设给多个类型。"
           "可以按族名自动配（弯头/三通/四通/变径等关键字），也可以逐项挑，或把一个类型的设置复制给其它类型；还能导出当前设置清单。\n"
           "设好后画管、「管线自动连接」「翻弯」等插件生成的管件就按这里的族来。先预览，一次 Ctrl+Z 撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试：tests/test_ref_ports.py）
# ============================================================
# 规则组（RoutingPreferenceRuleGroupType 的名字）→ (中文名, 适用的管件 PartType 名, 族名关键字)
GROUPS = [
    ("Elbows", "弯头", ["Elbow"], ["弯头", "弯通", "elbow", "bend"]),
    ("Junctions", "三通 / 接头", ["Tee", "TapPerpendicular", "TapAdjustable", "SpudPerpendicular", "SpudAdjustable", "Wye", "LateralTee"],
     ["三通", "接头", "分支", "tee", "tap", "takeoff", "spud", "wye"]),
    ("Crosses", "四通", ["Cross", "LateralCross"], ["四通", "cross"]),
    ("Transitions", "变径", ["Transition"], ["变径", "大小头", "过渡", "transition", "reducer"]),
    ("TransitionsRectangularToRound", "天圆地方（矩形→圆形）", ["Transition"], ["天圆地方", "方圆", "矩形到圆", "矩形-圆", "rectangular to round", "rect to round", "square to round"]),
    ("TransitionsRectangularToOval", "矩形→椭圆过渡", ["Transition"], ["椭圆", "oval"]),
    ("TransitionsOvalToRound", "椭圆→圆形过渡", ["Transition"], ["椭圆", "oval"]),
    ("Unions", "直通 / 管接头", ["Union"], ["直通", "管接头", "活接", "法兰", "union", "coupling", "flange"]),
    ("Caps", "管帽 / 堵头", ["Cap"], ["管帽", "堵头", "封头", "cap", "end cap"]),
]
PIPE_GROUPS = ("Elbows", "Junctions", "Crosses", "Transitions", "Unions", "Caps")


def groups_for(kind):
    """'duct' → 全部规则组；'pipe' → 水管有的规则组。"""
    return [g for g in GROUPS if kind == "duct" or g[0] in PIPE_GROUPS]


def fits_group(group, part_type_name, fam_name):
    """这个管件族能不能放进这个规则组：PartType 对得上；三种「形状过渡」组还要求族名里有对应关键字，
    普通「变径」组反过来排除这些（防止把天圆地方当成变径）。"""
    g = [x for x in GROUPS if x[0] == group][0]
    n = (fam_name or "").lower()
    if not part_type_name:            # 读不到零件类型时按族名关键字认
        if not any(k.lower() in n for k in g[3]):
            return False
    elif part_type_name not in g[2]:
        return False
    shape_groups = ("TransitionsRectangularToRound", "TransitionsRectangularToOval", "TransitionsOvalToRound")
    if group in shape_groups:
        return any(k.lower() in n for k in g[3])
    if group == "Transitions":
        return not any(k.lower() in n for sg in GROUPS if sg[0] in shape_groups for k in sg[3])
    return True


def auto_pick(group, candidates):
    """按族名关键字自动挑：candidates = [(标签, 族名)]，返回最合适的标签；没有返回 None。
    关键字越靠前越优先；同样命中时挑名字短的（一般是最常用的标准族）。"""
    g = [x for x in GROUPS if x[0] == group][0]
    best = None
    for label, fam in candidates:
        n = (fam or "").lower()
        for rank, k in enumerate(g[3]):
            if k.lower() in n:
                key = (rank, len(label), label)
                if best is None or key < best[0]:
                    best = (key, label)
                break
    if best is not None:
        return best[1]
    return candidates[0][0] if len(candidates) == 1 else None


# ============================================================
# Revit
# ============================================================
import io
import time
import clr
import System
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "管件选择设置"
KEEP = "（不改，保留原设置）"


def part_type_name(sym):
    try:
        fam = sym.Family
        p = fam.get_Parameter(DB.BuiltInParameter.FAMILY_CONTENT_PART_TYPE)
        if p is not None:
            return str(System.Enum.ToObject(DB.PartType, p.AsInteger()))
    except Exception:
        pass
    return ""


def fitting_symbols(doc, kind):
    bic = DB.BuiltInCategory.OST_DuctFitting if kind == "duct" else DB.BuiltInCategory.OST_PipeFitting
    out = []
    for s in DB.FilteredElementCollector(doc).OfCategory(bic).WhereElementIsElementType().ToElements():
        if isinstance(s, DB.FamilySymbol):
            out.append((s, part_type_name(s), s.Family.Name, "%s : %s" % (s.Family.Name, DB.Element.Name.GetValue(s))))
    out.sort(key=lambda x: x[3])
    return out


def curve_types(doc, kind):
    cls = DB.Mechanical.DuctType if kind == "duct" else DB.Plumbing.PipeType
    ts = list(DB.FilteredElementCollector(doc).OfClass(cls).ToElements())
    ts.sort(key=lambda t: DB.Element.Name.GetValue(t))
    return ts


def gtype(name):
    return getattr(DB.RoutingPreferenceRuleGroupType, name)


def current_rules(doc, t, group):
    rpm = t.RoutingPreferenceManager
    out = []
    try:
        n = rpm.GetNumberOfRules(gtype(group))
    except Exception:
        return out
    for i in range(n):
        r = rpm.GetRule(gtype(group), i)
        e = doc.GetElement(r.MEPPartId)
        name = "%s : %s" % (e.Family.Name, DB.Element.Name.GetValue(e)) if isinstance(e, DB.FamilySymbol) else "（无）"
        out.append((r, name))
    return out


def set_first(t, group, sym_id):
    """把管件设成这个规则组的第一优先：已有同一个族类型的规则先删掉，再插到最前面。"""
    rpm = t.RoutingPreferenceManager
    g = gtype(group)
    n = rpm.GetNumberOfRules(g)
    for i in range(n - 1, -1, -1):
        if thl_eid(rpm.GetRule(g, i).MEPPartId) == thl_eid(sym_id):
            rpm.RemoveRule(g, i)
    rpm.AddRule(g, DB.RoutingPreferenceRule(sym_id, "天河落 管件选择设置"), 0)


def copy_group(src, dst, group):
    s, d = src.RoutingPreferenceManager, dst.RoutingPreferenceManager
    g = gtype(group)
    for i in range(d.GetNumberOfRules(g) - 1, -1, -1):
        d.RemoveRule(g, i)
    for i in range(s.GetNumberOfRules(g)):
        r = s.GetRule(g, i)
        nr = DB.RoutingPreferenceRule(r.MEPPartId, r.Description or "")
        for k in range(r.NumberOfCriteria):
            try:
                nr.AddCriterion(r.GetCriterion(k))
            except Exception:
                pass
        d.AddRule(g, nr, d.GetNumberOfRules(g))


def export_report(doc, kind, types):
    path = forms.save_file(file_ext="csv", default_name="管件选择设置_%s.csv" % time.strftime("%Y%m%d_%H%M"), title="导出当前设置")
    if not path:
        return
    rows = ["类型,规则组,优先顺序,管件族 : 类型"]
    for t in types:
        for g in groups_for(kind):
            for i, (r, name) in enumerate(current_rules(doc, t, g[0])):
                rows.append('"%s",%s,%d,"%s"' % (DB.Element.Name.GetValue(t), g[1], i + 1, name))
        try:
            rows.append('"%s",首选连接方式,,%s' % (DB.Element.Name.GetValue(t), "三通" if t.RoutingPreferenceManager.PreferredJunctionType == DB.PreferredJunctionType.Tee else "接头"))
        except Exception:
            pass
    with io.open(path, "w", encoding="utf-8-sig") as f:
        f.write("\n".join(rows) + "\n")
    forms.alert("已导出 {} 个类型的设置：\n{}".format(len(types), path), title=TITLE)


def main():
    doc = revit.doc
    if doc is None or doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行。", title=TITLE)
        return
    k = forms.CommandSwitchWindow.show(["风管", "水管"], message="设置哪一类的管件：")
    if not k:
        return
    kind = "duct" if k == "风管" else "pipe"
    types = curve_types(doc, kind)
    if not types:
        forms.alert("项目里没有{}类型。".format(k), title=TITLE)
        return
    mode = forms.CommandSwitchWindow.show(["按族名自动配（推荐先试）", "逐项挑选管件族", "把一个类型的设置复制给其它类型", "导出当前设置清单"],
                                          message="怎么设：")
    if not mode:
        return
    names = [DB.Element.Name.GetValue(t) for t in types]
    if mode.startswith("导出"):
        export_report(doc, kind, types)
        return
    if mode.startswith("把一个"):
        src = forms.SelectFromList.show(names, title="复制谁的设置（源类型）", button_name="下一步")
        if not src:
            return
        others = [n for n in names if n != src]
        dst = forms.SelectFromList.show(others, title="复制给哪些类型", button_name="下一步", multiselect=True)
        if not dst:
            return
        s = types[names.index(src)]
        targets = [types[names.index(n)] for n in dst]
        if not forms.alert("把「{}」的全部管件设置（含优先顺序、尺寸范围、首选连接方式）复制给 {} 个类型，覆盖它们原来的设置。\n一次 Ctrl+Z 可撤销。继续吗？".format(src, len(targets)),
                           title=TITLE, yes=True, no=True):
            return
        with revit.Transaction(TITLE):
            for t in targets:
                for g in groups_for(kind):
                    try:
                        copy_group(s, t, g[0])
                    except Exception:
                        pass
                try:
                    t.RoutingPreferenceManager.PreferredJunctionType = s.RoutingPreferenceManager.PreferredJunctionType
                except Exception:
                    pass
        forms.alert("已把「{}」的设置复制给 {} 个类型。".format(src, len(targets)), title=TITLE)
        return

    picked = forms.SelectFromList.show(names, title="设置哪些{}类型".format(k), button_name="下一步", multiselect=True)
    if not picked:
        return
    targets = [types[names.index(n)] for n in picked]
    syms = fitting_symbols(doc, kind)
    if not syms:
        forms.alert("项目里还没有载入{}管件族。请先载入（可用「常用族库一键载入」），再运行。".format(k), title=TITLE)
        return
    plan = []      # (组名, 中文名, FamilySymbol)
    for g in groups_for(kind):
        cands = [(lab, fam, s) for s, pt, fam, lab in syms if fits_group(g[0], pt, fam)]
        if not cands:
            continue
        if mode.startswith("按族名"):
            lab = auto_pick(g[0], [(c[0], c[1]) for c in cands])
            if lab is None:
                continue
        else:
            lab = forms.SelectFromList.show([KEEP] + [c[0] for c in cands], title="「{}」用哪个管件族（{} 个可选）".format(g[1], len(cands)),
                                            button_name="下一步")
            if lab is None:
                return
            if lab == KEEP:
                continue
        plan.append((g[0], g[1], [c[2] for c in cands if c[0] == lab][0], lab))
    junction = None
    if kind == "duct":
        j = forms.CommandSwitchWindow.show(["三通（Tee）", "接头（Tap）", "不改"], message="风管分支首选连接方式：")
        if not j:
            return
        junction = {"三通（Tee）": DB.PreferredJunctionType.Tee, "接头（Tap）": DB.PreferredJunctionType.Tap}.get(j)
    if not plan and junction is None:
        forms.alert("没有可设置的内容：载入的管件族和各规则组都对不上（族的「零件类型」要设成弯头、T 形三通、过渡件等）。", title=TITLE)
        return
    lines = ["给 {} 个{}类型设为第一优先：".format(len(targets), k), ""]
    for g, gname, sym, lab in plan:
        lines.append("· {}：{}".format(gname, lab))
    if junction is not None:
        lines.append("· 分支首选：{}".format("三通" if junction == DB.PreferredJunctionType.Tee else "接头"))
    lines += ["", "原来的设置会保留在后面（作为备选）。一次 Ctrl+Z 可撤销。继续吗？"]
    if not forms.alert("\n".join(lines), title=TITLE, yes=True, no=True):
        return
    bad = []
    with revit.Transaction(TITLE):
        for t in targets:
            for g, gname, sym, lab in plan:
                try:
                    set_first(t, g, sym.Id)
                except Exception as ex:
                    bad.append("{} · {}：{}".format(DB.Element.Name.GetValue(t), gname, ex))
            if junction is not None:
                try:
                    t.RoutingPreferenceManager.PreferredJunctionType = junction
                except Exception as ex:
                    bad.append("{} · 首选连接：{}".format(DB.Element.Name.GetValue(t), ex))
    msg = "已设置 {} 个类型，每个 {} 项。".format(len(targets), len(plan) + (1 if junction is not None else 0))
    if bad:
        msg += "\n\n没设上的：\n" + "\n".join(bad[:12])
    msg += "\n\n已经画好的管件不会自动换，需要的话选中管件在属性里换族，或删掉重连。"
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
