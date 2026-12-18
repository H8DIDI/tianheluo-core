# -*- coding: utf-8 -*-
__title__ = '剖面一致性\n校核'
__doc__ = ('出图前校核当前图纸（或当前剖面）上的每张剖面：\n'
           '漏剖（构件没被任何一张剖面剖到）、被上下裁剪线截断、空剖面、漏标（井/排管/管道每一种至少要有一个标记）、空标记、标记跑到框外。\n'
           '默认只读；漏标可在报告后一键补标（会改模型，可撤销）。结果可导出 Excel，也可在模型里选中有问题的构件。')

import os
import io
import json
import time
import traceback
from pyrevit import revit, DB, UI, forms

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/settings_ui.py
# @include _shared/xlsx_lite.py

import System
import System.Windows.Forms as WF

uidoc = revit.uidoc
doc = revit.doc
TITLE = u'剖面一致性校核'
# @include _shared/section_check_core.py

CATS = [(u'OST_PipeCurves', u'管道'), (u'OST_StructuralFraming', u'排管（结构框架）'), (u'OST_GenericModel', u'井（常规模型）')]
SETTINGS = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), u'KaifaTools', u'剖面校核设置.json')
DEFAULTS = {u'scope': u'sheet', u'c_OST_PipeCurves': True, u'c_OST_StructuralFraming': True, u'c_OST_GenericModel': True,
            u'skip': u'、'.join(SC_DEFAULT_SKIP), u'pads': u'50,150,300', u'check_tags': True, u'check_gap': True}


def load():
    d = dict(DEFAULTS)
    try:
        with io.open(SETTINGS, 'r', encoding='utf-8-sig') as f:
            d.update(json.load(f))
    except Exception:
        pass
    return d


def save(d):
    try:
        if not os.path.isdir(os.path.dirname(SETTINGS)):
            os.makedirs(os.path.dirname(SETTINGS))
        with io.open(SETTINGS, 'w', encoding='utf-8') as f:
            f.write(json.dumps(d, ensure_ascii=False, indent=2))
    except Exception:
        pass


def ask(cur, in_sheet):
    fields = [
        {'key': 'scope', 'label': '校核范围', 'kind': 'choice', 'choices': [(u'sheet', u'当前图纸上的所有剖面'), (u'view', u'只校核当前打开的剖面')],
         'hint': u'当前不在图纸/剖面上时会提示。'},
        {'key': 'h1', 'label': u'检查哪些类别', 'kind': 'header'},
    ]
    for n, lab in CATS:
        fields.append({'key': u'c_' + n, 'label': lab, 'kind': 'bool', 'hint': u'勾上才检查这一类。'})
    fields += [
        {'key': 'skip', 'label': '不检查的类型关键字', 'kind': 'list', 'hint': u'族名/类型名包含这些字的不检查（用逗号或顿号分隔），例如雨水沟、路缘石这类从来不标的。'},
        {'key': 'check_gap', 'label': '检查漏剖（构件没被任何一张剖面剖到）', 'kind': 'bool', 'hint': u'范围是这批剖面围出的区域内；纯计算，很快。'},
        {'key': 'check_tags', 'label': '检查漏标和标记问题', 'kind': 'bool', 'hint': u'规则：每种类型在这张剖面里至少要有一个标记。不需要标管道的项目可以把管道取消勾选。'},
    ]
    res = su_fields_dialog(TITLE + u' · 设置', u'只读检查，不改模型。点保存开始校核。', fields, cur, DEFAULTS, width=700, height=620)
    return res


def pick_views(scope):
    av = doc.ActiveView
    if scope == u'view':
        if isinstance(av, DB.ViewSection):
            return [av]
        forms.alert(u'当前打开的不是剖面视图。', title=TITLE)
        return None
    # 图纸
    sheet = av if isinstance(av, DB.ViewSheet) else None
    if sheet is None:
        if isinstance(av, DB.ViewSection):
            return [av]
        forms.alert(u'请先打开一张图纸（或一个剖面视图）再运行。', title=TITLE)
        return None
    out = []
    for vid in sheet.GetAllViewports():
        vp = doc.GetElement(vid)
        v = doc.GetElement(vp.ViewId)
        if isinstance(v, DB.ViewSection) and not v.IsTemplate:
            out.append(v)
    if not out:
        forms.alert(u'这张图纸上没有剖面视图。', title=TITLE)
        return None
    return out


def main():
    cur = load()
    res = ask(cur, True)
    if res is None:
        return
    cur.update(res)
    save(cur)
    cats = [n for n, _l in CATS if cur.get(u'c_' + n)]
    if not cats:
        forms.alert(u'至少勾选一个类别。', title=TITLE)
        return
    skip = [s.strip() for s in u'%s' % cur.get('skip', u'') .replace(u'、', u',').replace(u'，', u',').split(u',') if s.strip()]
    try:
        pads = [float(x) for x in u'%s' % cur.get('pads', u'') .replace(u'，', u',').split(u',') if x.strip()]
    except Exception:
        pads = list(SC_PADS_MM)
    views = pick_views(cur.get('scope'))
    if not views:
        return
    cfg = {'cats': cats, 'skip': skip, 'pads_mm': pads, 'geom': False}
    results = []
    t0 = time.time()
    with forms.ProgressBar(title=TITLE + u'  {value}/{max_value}', cancellable=True) as pb:
        pb.max_value = len(views)
        for i, v in enumerate(views):
            if pb.cancelled:
                break
            pb.update_progress(i, len(views))
            try:
                r = sc_check_view(v, cfg)
            except Exception:
                r = {'view': v.Name, 'id': thl_eid(v.Id), 'issues': [{'kind': u'校核出错', 'text': traceback.format_exc().splitlines()[-1], 'ids': []}], 'stats': {}}
            if not cur.get('check_tags'):
                r['issues'] = [x for x in r['issues'] if x['kind'] not in (u'漏标', u'空标记', u'标记在框外')]
            results.append(r)
    rows = []
    gaps = sc_uncovered(views, cfg) if cur.get('check_gap') else []
    for r in results:
        for x in r['issues']:
            rows.append((r['view'], x['kind'], x['text'], x['ids'], r['id']))
    for x in gaps:
        rows.append((u'（整组剖面）', x['kind'], x['text'], x['ids'], u''))
    cnt = {}
    for r in rows:
        cnt[r[1]] = cnt.get(r[1], 0) + 1
    bad = len(set(r[0] for r in rows))
    head = u'校核了 %d 张剖面，用时 %d 秒。\n' % (len(results), time.time() - t0)
    if not rows:
        forms.alert(head + u'\n没有发现问题。', title=TITLE)
        return
    head += u'有问题的剖面 %d 张，共 %d 条：\n' % (bad, len(rows))
    head += u''.join(u'  %s：%d\n' % (k, v) for k, v in sorted(cnt.items(), key=lambda kv: -kv[1]))
    head += u'\n前几条：\n' + u'\n'.join(u'  [%s] %s：%s' % (r[1], r[0], r[2][:50]) for r in rows[:6])
    head += u'\n\n导出完整清单到 Excel？'
    if forms.alert(head, title=TITLE, ok=False, yes=True, no=True):
        sd = WF.SaveFileDialog()
        sd.Title = TITLE
        sd.Filter = u'Excel 表格 (*.xlsx)|*.xlsx'
        sd.FileName = u'剖面校核_%s.xlsx' % time.strftime(u'%Y%m%d_%H%M')
        if sd.ShowDialog() == WF.DialogResult.OK:
            data = [[u'剖面', u'问题', u'说明', u'涉及构件数', u'构件ID（前10个）', u'剖面ID']]
            for r in rows:
                data.append([r[0], r[1], r[2], len(r[3]), u','.join(str(thl_eid(i)) for i in r[3][:10]), r[4]])
            xlsx_write(sd.FileName, [(u'校核结果', data, {'widths': [26, 14, 70, 10, 36, 12], 'header_rows': 1})])
            try:
                System.Diagnostics.Process.Start(u'explorer.exe', u'/select,"%s"' % sd.FileName)
            except Exception:
                pass
    nmiss = sum(1 for r in results for x in r['issues'] if x['kind'] == u'漏标')
    if nmiss and forms.alert(u'有 %d 处漏标（每处是某一种类型整种没标）。\n要自动补标吗？每处在剖面里挑一个代表构件，用工程里这一类用得最多的标记类型补一个。\n（这会修改模型；补完可再用「构件标记一键整理」排版。可 Ctrl+Z 撤销。）' % nmiss, title=TITLE, ok=False, yes=True, no=True):
        tmap = sc_tag_type_map(views)
        t = DB.Transaction(doc, u'剖面补标')
        t.Start()
        try:
            n, fails = sc_add_tags([(doc.GetElement(r['id']), r['issues']) for r in results], tmap)
            t.Commit()
        except Exception:
            t.RollBack()
            raise
        msg = u'补了 %d 个标记。' % n
        if fails:
            msg += u'\n没补成 %d 处：\n' % len(fails) + u'\n'.join(fails[:8])
        forms.alert(msg, title=TITLE)
    if forms.alert(u'要在模型里选中有问题的构件吗？（每条问题里涉及的构件，漏标/没剖到位/差一点等）', title=TITLE, ok=False, yes=True, no=True):
        from System.Collections.Generic import List as L
        seen = set()
        ids = []
        for r in rows:
            for i in r[3]:
                if thl_eid(i) not in seen:
                    seen.add(thl_eid(i))
                    ids.append(i)
        if ids:
            uidoc.Selection.SetElementIds(L[DB.ElementId](ids))
            forms.alert(u'已选中 %d 个。切到三维或平面视图能看到（剖面里的标记要在剖面里看）。' % len(ids), title=TITLE)


if __name__ == '__main__':
    try:
        main()
    except Exception:
        forms.alert(u'出错了：\n' + traceback.format_exc(), title=TITLE)
