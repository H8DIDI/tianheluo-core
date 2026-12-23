# -*- coding: utf-8 -*-
# 每个用到预览的插件在这里加一段；由 shots.py 执行。
from __future__ import unicode_literals

ONLY = sys.argv[3:] or None


def want(k):
    return ONLY is None or k in ONLY


# ---- 支吊架 ----
if want('hanger'):
    FT, MM = 304.8, 1 / 304.8

    def _u(x):
        return '%s' % x
    plugin_part('hanger-auto', 'DEFAULT_RULES = {', 'def _u(x)')
    plugin_part('hanger-auto', 'def parse_table', '# 现有支架族')
    plugin_part('hanger-auto', 'STEEL_PIPE = [', 'def duct_sheet_mm')
    for form in ('hang', 'stand', 'wall', 'single'):
        r = dict(DEFAULT_RULES, d_form=form, d_dn='150x3' if form != 'wall' else '80x2', d_tiers='2/400', d_free=900)
        snap('hanger-' + form, lambda: su_fields_dialog('支吊架一键布置 — 规则', '这里是选型、间距、荷载的全部规则。改好点「保存」。', FIELDS, r, DEFAULT_RULES,
                                                        width=720, height=700, preview=demo_scene, preview_fields=DEMO_FIELDS), nav(4))
    PAR = ['宽度', '吊杆长度', '横担宽', '横担厚', '材质']

    def fs_families(doc, cats=None):
        return {'成品支吊架-门型': ['标准', 'C41'], '我的吊架': ['默认']}

    def fs_probe(doc, cfg, vals, scene=None):
        if scene is not None:
            s3_parts(scene, support_parts('hang', dict(vals, bw=41.0, pw=41.0)), (0.75, 0.6, 0.3))
        return sorted(PAR), ['材质']
    cfg = {'u1': {'src': 'family', 'family': '我的吊架', 'type': '默认', 'map': {'b_in': '宽度', 'h1': '吊杆长度'}, 'extra': ['材质=不锈钢']}}
    snap('hanger-family', lambda: fs_dialog(None, '支架族与参数', family_slots(), cfg, '左边选一种支架，中间选用哪个族、把算出的尺寸写到族的哪个参数，右边看效果。'))
    sc = S3Scene()
    for i in range(6):
        s3_parts(sc, support_parts('hang', {'b_in': 700, 'h1': 600, 'h2': 400, 'bw': 63, 'bt': 5, 'pw': 50, 'pt': 5}), S3_STEEL, math.radians(30), (i * 1500, i * 2600, 0))
    sc.bar((0, 0, -540), (7500, 13000, -540), 500, 120, S3_TRAY)
    snap('confirm', lambda: v3_confirm('预览（还没改模型）', ['可布置的管线 12 根，分成 2 组。', '将布置支吊架 6 个：', '  · U 型吊架 2 层：6 个'], sc))
