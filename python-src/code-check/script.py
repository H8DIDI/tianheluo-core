# -*- coding: utf-8 -*-
__title__ = '规范条文\n校核'
__author__ = 'tianheluo'
__doc__ = ('按建筑规范条文自动校核模型，每条问题列出：构件ID、实测值、规范阈值、条文号，双击即在模型里定位。\n'
           '内置：防火门耐火极限、疏散门净宽、房间净高、楼梯踏步宽高、梯段净宽、临空栏杆高度、低窗台防护（阈值和条文号可改）；'
           '也能读 buildingSMART IDS 交付要求文件（.ids）查参数。\n'
           '结果可导出 Excel、BCF（给 Navisworks/BIMcollab/Solibri 等定位）、HTML+JSON。只读，不改模型；自动校验只作辅助，结论需人工复核。')

# ============================================================
# 纯计算在 _shared/code_rules.py（离线测试见 tests/test_ref_ports.py）
# ============================================================
SETTINGS_NAME = u'规范校核设置.json'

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
# @include _shared/settings_ui.py
# @include _shared/xlsx_lite.py
# @include _shared/code_rules.py

doc = revit.doc
uidoc = revit.uidoc
TITLE = u'规范条文校核'
SETTINGS = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), u'KaifaTools', SETTINGS_NAME)

# @include _shared/code_probe.py

DEFAULTS = cr_defaults()
DEFAULTS.update({u'use_rules': True, u'use_ids': False, u'ids_path': u''})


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


def fields():
    fs = [
        {'key': u'use_rules', 'label': u'按内置规范条文校核', 'kind': 'bool', 'hint': u'下面每条可单独开关、改阈值和条文号。'},
        {'key': u'use_ids', 'label': u'按 IDS 文件校核', 'kind': 'bool', 'hint': u'buildingSMART 的交付要求（.ids）。保存后会让你选文件。'},
        {'key': u'h_fd', 'label': u'防火门耐火极限', 'kind': 'header'},
        {'key': u'on_fire-door', 'label': u'检查', 'kind': 'bool', 'hint': u'从族名/类型名/标记里认甲、乙、丙级，读「耐火极限/Fire Rating」参数比较。'},
        {'key': u'fire-door.keywords', 'label': u'认作防火门的关键字', 'kind': 'text', 'hint': u'名字里含这些字才查（逗号分隔）。'},
        {'key': u'fire-door.a', 'label': u'甲级要求（h）', 'kind': 'num', 'min': 0},
        {'key': u'fire-door.b', 'label': u'乙级要求（h）', 'kind': 'num', 'min': 0},
        {'key': u'fire-door.c', 'label': u'丙级要求（h）', 'kind': 'num', 'min': 0},
        {'key': u'clause_fire-door', 'label': u'条文号', 'kind': 'text'},
        {'key': u'h_ed', 'label': u'疏散门净宽', 'kind': 'header'},
        {'key': u'on_evac-door', 'label': u'检查', 'kind': 'bool'},
        {'key': u'evac-door.keywords', 'label': u'认作疏散门的关键字', 'kind': 'text'},
        {'key': u'evac-door.min_m', 'label': u'最小净宽（m）', 'kind': 'num', 'min': 0},
        {'key': u'evac-door.deduct_m', 'label': u'门宽扣减（m）', 'kind': 'num', 'min': 0, 'hint': u'门宽减去这个数当净宽（门框、门扇厚度），0 = 直接用门宽。'},
        {'key': u'clause_evac-door', 'label': u'条文号', 'kind': 'text'},
        {'key': u'h_rh', 'label': u'房间净高（房间中心到吊顶/楼板底）', 'kind': 'header'},
        {'key': u'on_room-height', 'label': u'检查', 'kind': 'bool', 'hint': u'需要模型里有一个三维视图。'},
        {'key': u'room-height.living_kw', 'label': u'卧室/起居类房间名', 'kind': 'text'},
        {'key': u'room-height.living_m', 'label': u'卧室/起居最小净高（m）', 'kind': 'num', 'min': 0},
        {'key': u'room-height.wet_kw', 'label': u'厨卫类房间名', 'kind': 'text'},
        {'key': u'room-height.wet_m', 'label': u'厨卫最小净高（m）', 'kind': 'num', 'min': 0},
        {'key': u'room-height.other_m', 'label': u'其他房间最小净高（m）', 'kind': 'num', 'min': 0},
        {'key': u'clause_room-height', 'label': u'条文号', 'kind': 'text', 'hint': u'不改的话按房间类型分别写 GB 50096 / GB 50352 的条文。'},
        {'key': u'h_st', 'label': u'楼梯', 'kind': 'header'},
        {'key': u'on_stair-step', 'label': u'检查踏步宽高', 'kind': 'bool'},
        {'key': u'stair-step.profile', 'label': u'楼梯类别', 'kind': 'choice',
         'choices': [(p[0], u'%s（宽≥%.3f 高≤%.3f）' % (p[1], p[2], p[3])) for p in CR_STAIR_PROFILES]},
        {'key': u'clause_stair-step', 'label': u'踏步条文号', 'kind': 'text'},
        {'key': u'on_stair-width', 'label': u'检查梯段净宽', 'kind': 'bool'},
        {'key': u'stair-width.min_m', 'label': u'梯段最小净宽（m）', 'kind': 'num', 'min': 0, 'hint': u'住宅一般 1.10，六层及以下一边有栏杆 1.00。'},
        {'key': u'clause_stair-width', 'label': u'梯段条文号', 'kind': 'text'},
        {'key': u'h_rl', 'label': u'临空栏杆与窗台', 'kind': 'header'},
        {'key': u'on_railing', 'label': u'检查栏杆高度', 'kind': 'bool', 'hint': u'楼梯上的扶手不查。'},
        {'key': u'railing.min_m', 'label': u'栏杆最小高度（m）', 'kind': 'num', 'min': 0, 'hint': u'临空高度 24m 以下 1.05，24m 及以上 1.10。'},
        {'key': u'clause_railing', 'label': u'栏杆条文号', 'kind': 'text'},
        {'key': u'on_window-sill', 'label': u'提示低窗台', 'kind': 'bool', 'hint': u'只出提示，不算违规（要不要防护得看是否临空）。最低一层不查。'},
        {'key': u'window-sill.min_m', 'label': u'窗台最低高度（m）', 'kind': 'num', 'min': 0},
        {'key': u'clause_window-sill', 'label': u'窗台条文号', 'kind': 'text'},
    ]
    return fs


def main():
    cur = load()
    res = su_fields_dialog(TITLE + u' · 设置', u'只读检查，不改模型。阈值和条文号是常用默认值，请按项目适用的标准版本核对。点保存开始校核。',
                           fields(), cur, DEFAULTS, width=760, height=680)
    if res is None:
        return
    cur.update(res)
    specs = None
    if cur.get(u'use_ids'):
        p = forms.pick_file(file_ext='ids', title=u'选择 IDS 文件')
        if not p:
            if not cur.get(u'use_rules'):
                return
        else:
            cur[u'ids_path'] = p
            try:
                specs = cp_ids_load(p)
            except Exception as ex:
                forms.alert(u'IDS 文件读不了：%s' % ex, title=TITLE)
                return
    save(cur)
    if not cur.get(u'use_rules') and not specs:
        forms.alert(u'内置规则和 IDS 至少选一个。', title=TITLE)
        return
    t0 = time.time()
    rows, skipped = [], []
    with forms.ProgressBar(title=TITLE + u'  {value}/{max_value}', cancellable=True) as pb:
        if cur.get(u'use_rules'):
            rows += cp_run_rules(cur, pb)
        if specs:
            r2, skipped = cp_ids_check(specs, pb)
            rows += r2
    cp_enrich(rows)
    order = {u'error': 0, u'data': 1, u'hint': 2}
    rows.sort(key=lambda r: (order.get(r[u'level'], 3), r[u'rule'], r[u'eid']))
    bl, _br = cr_summary(rows)
    head = u'用时 %d 秒。违规 %d 条，缺数据 %d 条，提示 %d 条。' % (time.time() - t0, bl.get(u'error', 0), bl.get(u'data', 0), bl.get(u'hint', 0))
    if specs is not None:
        head += u'  IDS：%d 条要求' % len(specs) + (u'，%d 条没法完整检查（见日志）' % len(skipped) if skipped else u'')
        for s in skipped:
            print(u'IDS 跳过：' + s)
    if not rows:
        forms.alert(head + u'\n\n没有发现问题。\n' + CR_DISCLAIMER, title=TITLE)
        return
    cp_results_window(TITLE, rows, head)


if __name__ == '__main__':
    try:
        main()
    except Exception:
        forms.alert(u'出错了：\n' + traceback.format_exc(), title=TITLE)
