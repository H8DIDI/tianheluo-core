# -*- coding: utf-8 -*-
__title__ = '模型体检\n报告'
__author__ = 'tianheluo'
__doc__ = ('一键给模型打体检分，生成网页仪表盘：体检分、扣分明细、构件统计、问题清单（带 Revit ID 和 IFC GUID）。\n'
           '体检项：Revit 警告、未放置/未闭合房间、内建族、导入的 CAD、未上图纸的视图、未加载的链接、文件大小，'
           '再加「规范条文校核」的内置规则。\n'
           '报告是离线 HTML，可直接发给业主/总包；同时出 JSON 给看板或数据库用，问题可导出 BCF、Excel，双击可在模型里定位。只读，不改模型。')

# ============================================================
# 纯计算在 _shared/code_rules.py（打分 cr_health_score、报告 cr_html_report，离线测试见 tests/test_ref_ports.py）
# ============================================================
SETTINGS_NAME = u'规范校核设置.json'      # 和「规范条文校核」共用规则设置

# ============================================================
# Revit
# ============================================================
import os
import io
import json
import time
import traceback
import clr
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
import System
import System.Windows.Forms as WF
import System.Drawing as SD
from pyrevit import revit, DB, forms

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/xlsx_lite.py
# @include _shared/code_rules.py

doc = revit.doc
uidoc = revit.uidoc
TITLE = u'模型体检报告'
SETTINGS = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), u'KaifaTools', SETTINGS_NAME)

# @include _shared/code_probe.py


def rule_settings():
    d = cr_defaults()
    try:
        with io.open(SETTINGS, 'r', encoding='utf-8-sig') as f:
            d.update(json.load(f))
    except Exception:
        pass
    return d


def row(rule, e, label, note, level=u'error', cat=u''):
    return cr_row(rule, thl_eid(e.Id) if e is not None else -1, label, level=level, note=note, cat=cat,
                  clause=u'模型整洁度', measured_text=note)


def collect():
    m, rows = {}, []
    # 构件统计
    cats = {}
    for e in DB.FilteredElementCollector(doc).WhereElementIsNotElementType().ToElements():
        c = e.Category
        if c is None or c.CategoryType != DB.CategoryType.Model:
            continue
        try:
            if e.ViewSpecific:
                continue
        except Exception:
            pass
        cats[c.Name] = cats.get(c.Name, 0) + 1
    m[u'elements'] = sum(cats.values())
    cat_stats = sorted(cats.items(), key=lambda kv: -kv[1])
    # 警告
    try:
        ws = list(doc.GetWarnings())
    except Exception:
        ws = []
    m[u'warnings'] = len(ws)
    wcount = {}
    for w in ws:
        t = w.GetDescriptionText()
        wcount[t] = wcount.get(t, 0) + 1
    for w in ws[:200]:
        ids = list(w.GetFailingElements())
        e = doc.GetElement(ids[0]) if ids else None
        rows.append(cr_row(u'Revit 警告', thl_eid(e.Id) if e is not None else -1, cp_label(e) if e is not None else u'',
                           level=u'hint', note=w.GetDescriptionText(), clause=u'模型整洁度', measured_text=u'%d 个构件' % len(ids)))
    # 房间
    un, uc = 0, 0
    for r in DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_Rooms).WhereElementIsNotElementType():
        try:
            if r.Area > 1e-6:
                continue
        except Exception:
            continue
        lab = u'房间 %s %s' % (r.Number or u'', cp_name(r))
        if r.Location is None:
            un += 1
            rows.append(row(u'未放置的房间', r, lab, u'房间没放置', u'hint', u'房间'))
        else:
            uc += 1
            rows.append(row(u'未闭合的房间', r, lab, u'有位置但面积为 0', u'error', u'房间'))
    m[u'unplaced_rooms'], m[u'unenclosed_rooms'] = un, uc
    # 内建族
    inplace = [f for f in DB.FilteredElementCollector(doc).OfClass(DB.Family).ToElements() if f.IsInPlace]
    m[u'inplace_families'] = len(inplace)
    for e in DB.FilteredElementCollector(doc).OfClass(DB.FamilyInstance).ToElements():
        try:
            if e.Symbol.Family.IsInPlace:
                rows.append(row(u'内建族', e, cp_label(e), u'内建族，影响性能和复用', u'hint'))
        except Exception:
            pass
    # 导入 CAD
    cad = [i for i in DB.FilteredElementCollector(doc).OfClass(DB.ImportInstance).ToElements() if not i.IsLinked]
    m[u'cad_imports'] = len(cad)
    for i in cad:
        rows.append(row(u'导入的 CAD', i, cp_name(i) or u'CAD 导入', u'导入（非链接）的 CAD，建议改为链接', u'error'))
    # 链接
    nl = 0
    for lt in DB.FilteredElementCollector(doc).OfClass(DB.RevitLinkType).ToElements():
        try:
            loaded = DB.RevitLinkType.IsLoaded(doc, lt.Id)
        except Exception:
            loaded = True
        if not loaded:
            nl += 1
            rows.append(row(u'未加载的链接', lt, cp_name(lt), u'链接未加载', u'error'))
    m[u'unloaded_links'] = nl
    # 视图
    placed = set(thl_eid(vp.ViewId) for vp in DB.FilteredElementCollector(doc).OfClass(DB.Viewport).ToElements())
    kinds = (u'FloorPlan', u'CeilingPlan', u'Elevation', u'Section', u'Detail', u'DraftingView', u'EngineeringPlan', u'AreaPlan')
    vs = [v for v in DB.FilteredElementCollector(doc).OfClass(DB.View).ToElements() if not v.IsTemplate and u'%s' % v.ViewType in kinds]
    m[u'views'] = len(vs)
    m[u'unused_views_pct'] = int(round(100.0 * sum(1 for v in vs if thl_eid(v.Id) not in placed) / len(vs))) if vs else 0
    # 文件
    mb = 0
    try:
        if doc.PathName and os.path.isfile(doc.PathName):
            mb = os.path.getsize(doc.PathName) / 1048576.0
    except Exception:
        pass
    m[u'file_mb'] = round(mb, 1)
    m[u'file_mb_over'] = max(0, int(mb - 300))
    return m, rows, cat_stats, wcount


def main():
    if not forms.alert(u'将对当前模型做一次体检（只读），大模型可能要一两分钟。\n规范规则用「规范条文校核」里保存的设置（没设置过就用默认）。\n\n开始？',
                       title=TITLE, ok=False, yes=True, no=True):
        return
    t0 = time.time()
    with forms.ProgressBar(title=TITLE + u'  {value}/{max_value}', cancellable=True) as pb:
        pb.update_progress(0, 10)
        m, rows, cat_stats, wcount = collect()
        flat = rule_settings()
        code_rows = cp_run_rules(flat, pb)
    m[u'code_error'] = sum(1 for r in code_rows if r[u'level'] == u'error')
    m[u'code_data'] = sum(1 for r in code_rows if r[u'level'] == u'data')
    rows = code_rows + rows
    cp_enrich(rows)
    order = {u'error': 0, u'data': 1, u'hint': 2}
    rows.sort(key=lambda r: (order.get(r[u'level'], 3), r[u'rule'], r[u'eid']))
    score, ded = cr_health_score(m)
    _bl, br = cr_summary(rows)
    meta = [(u'模型', cp_doc_title()), (u'时间', time.strftime(u'%Y-%m-%d %H:%M')), (u'模型构件', m[u'elements']),
            (u'视图', m[u'views']), (u'文件', u'%sMB' % m[u'file_mb'] if m[u'file_mb'] else u'未保存')]
    html = cr_html_report(TITLE + u' · ' + cp_doc_title(), meta, score, ded, cat_stats,
                          rows, [(u'%s·%s' % (k[0], CR_LEVELS.get(k[1], k[1])), v) for k, v in br])
    out = os.path.join(_cp_out_dir(), u'体检_%s_%s.html' % (cp_doc_title().replace(u'.rvt', u''), time.strftime(u'%Y%m%d_%H%M')))
    with io.open(out, 'w', encoding='utf-8') as f:
        f.write(html)
    with io.open(os.path.splitext(out)[0] + u'.json', 'w', encoding='utf-8') as f:
        f.write(cr_json_dump(rows, meta + [(u'score', score), (u'metrics', m)]))
    try:
        System.Diagnostics.Process.Start(out)
    except Exception:
        pass
    grade, _c = cr_grade(score)
    head = u'体检分 %d（%s），用时 %d 秒。报告已存到 %s（已用浏览器打开）。' % (score, grade, time.time() - t0, out)
    if wcount:
        top = sorted(wcount.items(), key=lambda kv: -kv[1])[:3]
        head += u'\n最多的警告：' + u'；'.join(u'%s ×%d' % (k[:30], v) for k, v in top)

    def reopen():
        try:
            System.Diagnostics.Process.Start(out)
        except Exception:
            pass
    cp_results_window(TITLE, rows, head, [(u'打开体检报告', reopen)])


if __name__ == '__main__':
    try:
        main()
    except Exception:
        forms.alert(u'出错了：\n' + traceback.format_exc(), title=TITLE)
