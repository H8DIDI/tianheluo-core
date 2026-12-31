# -*- coding: utf-8 -*-
# 每个用到预览的插件在这里加一段；由 shots.py 执行。
from __future__ import unicode_literals

ONLY = sys.argv[3:] or None


def want(k):
    return ONLY is None or k in ONLY


def lk_sheet(name, clips, at=(0.2, 0.45, 0.7, 0.97)):
    """一张图看全部演示：一行一段，一列一个时刻。"""
    b = D.Bitmap(290 * len(at), 134 * len(clips))
    g = D.Graphics.FromImage(b)
    g.Clear(D.Color.White)
    g.SmoothingMode = D.Drawing2D.SmoothingMode.AntiAlias
    for i, c in enumerate(clips):
        for j, t in enumerate(at):
            g.ResetTransform()
            g.TranslateTransform(290.0 * j, 134.0 * i)
            g.FillRectangle(D.SolidBrush(D.Color.FromArgb(244, 246, 250)), 0, 0, 280, 124)
            c[2](LkStage(g), t)
    b.Save(os.path.join(OUT, name + '.png'))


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
    TITLE = '支吊架一键布置'
    plugin_part('hanger-auto', '# ---- 操作演示 ----', 'def settings_dialog')
    settings_dialog = families_dialog = lambda r: r
    save_rules = lambda r: None
    say = '先看三维预览和数量，确认后才生成。荷载只做简化估算，不含抗震支吊架，重要部位请复核。'
    snap('hanger-main', lambda: main_dialog('已选 23 根：管道 14、风管 6、电缆桥架 3', DEFAULT_RULES, say, None))
    WIN_POS.clear()
    snap('hanger-none', lambda: main_dialog('', DEFAULT_RULES, '没有选到水管、风管或桥架。', None))
    WIN_POS.clear()

    def _del_once(f):
        [c for c in f.Controls if c.Text == '删除已布置的'][0].PerformClick()
        if not [c for c in f.Controls if c.Text == '确认删除']:
            fails.append('支吊架：点一次删除后没有变成「确认删除」')
    snap('hanger-delete', lambda: main_dialog('已选 23 根', DEFAULT_RULES, say, lambda sure: ('删掉了', False) if sure else ('要删 12 个，再点一次「确认删除」。', True)), _del_once)
    lk_sheet('hanger-clips', CLIPS)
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

# ---- 批量连接、排管标高 ----
if want('edit'):
    WF, SD = W, D
    _f = io.open(os.path.join(SRC, 'join-batch', 'script.py'), encoding='utf-8').read()
    exec(compile('from __future__ import unicode_literals\n' + _f[_f.index('RULES = ['):_f.index('def should_cut')], 'jb', 'exec'), globals())
    TITLE = '批量连接 / 取消连接'
    UNJOIN, JOIN = '取消连接', '批量连接相交的构件'
    ORDER, END_ON, END_OFF = '调整谁剪谁（连接次序）', '墙端、梁端：允许连接', '墙端、梁端：禁止连接'
    CATS = [(x, 0) for x in ('结构框架（梁）', '结构柱', '建筑柱', '楼板', '墙', '结构基础', '屋顶')]
    LAST_PATH = os.path.join(OUT, 'join-last.json')
    plugin_part('join-batch', '# ---- 操作演示 ----', '# ---- 改模型 ----')

    def _press(f):
        [c for c in f.Controls if c.Text == '开始'][0].PerformClick()
    snap('join-main', lambda: main_dialog(46, {}, '', lambda m, c, r: ('完成 31 对。没做成 2 对，点右边看原因。不满意就关掉窗口按 Ctrl+Z。', ['a', 'b'])), _press)
    WIN_POS.clear()
    snap('join-order', lambda: main_dialog(46, {'mode': 2}, '点「开始」就做，做完窗口还在，可以接着换动作。', None))
    WIN_POS.clear()
    lk_sheet('join-clips', CLIPS)
    TITLE = '排管标高批量调整'
    plugin_part('duct-elev', 'def _rg(vals)', 'class _Fails')
    _g = {'TELCO': [{'bot': (2500.0, 2500.0), 'top': (3100.0, 3100.0)}] * 6, 'LV · 线路B': [{'bot': (2100.0, 1950.0), 'top': (2600.0, 2450.0)}] * 3}
    snap('elev-main', lambda: main_dialog({'bs': '2.5'}, _g))
    lk_sheet('elev-clips', CLIPS)

# ---- 简单设置窗（rk_form）的参数方案 ----
if want('rkform'):
    WF, SD = W, D

    class revit(object):
        doc = None
    forms = UI = None
    frag('ui_kit')
    with io.open(os.path.join(SRC, '_shared', 'rv_kit.py'), encoding='utf-8') as fp:
        _t = fp.read()
    exec(compile('import io as _rk_io\nimport os as _rk_os\nimport json as _rk_json\n' + _t[_t.index('def _rk_plan_path'):_t.index('def rk_num')], 'rv_kit', 'exec'), globals())
    _p = os.path.join(OUT, '方案测试.json')
    if os.path.isfile(_p):
        os.remove(_p)
    _rk_plan_path = lambda title: _p
    _rk_plan_save(_p, {'楼层平面': {'pre': 'B1-', 'step': '5', 'dir': '从右到左', 'skip': True}, '旧方案': {'dir': '没有的选项'}, '别的窗口': {'zz': '1'}})
    got = {}
    _plans0 = _rk_plans

    def _rk_plans(f, title, ctl, x, y):
        got['menu'], got['ctl'] = _plans0(f, title, ctl, x, y), ctl
        return got['menu']

    def _use(f):
        b = [c for c in f.Controls if isinstance(c, W.Button) and c.Text.startswith('参数方案')][0]
        b.PerformClick()
        names = [i.Text for i in got['menu'].Items]
        [i for i in got['menu'].Items if i.Text == '楼层平面'][0].PerformClick()
        got['val'] = dict((k, c.Checked if kd == 'check' else c.Text) for k, (kd, c) in got['ctl'].items())
        got['other'] = '别的窗口' in names
        b.PerformClick()
    FS = [('pre', '前缀', 'text', 'A-'), ('step', '步长', 'text', '1'), ('dir', '方向', 'combo', '从左到右', ['从左到右', '从右到左']), ('skip', '跳过已编号的', 'check', False)]
    snap('rkform', lambda: rk_form('方案测试', '按位置给构件编号。', FS), _use)
    if got.get('val') != {'pre': 'B1-', 'step': '5', 'dir': '从右到左', 'skip': True} or got.get('other'):
        fails.append('rkform：选用方案后的值不对 %s' % got.get('val'))

# ---- 喷淋 CAD 翻模 ----
if want('sprinkler'):
    WF, SD = W, D
    import re
    frag('ui_kit')
    natural_key = lambda s: s
    plugin_part('sprinkler-cad', 'DEFAULTS = {', '# ============================================================\n# Revit')
    plugin_part('sprinkler-cad', 'TITLE = ', '# ---------------- 读 CAD')
    plugin_part('sprinkler-cad', '# ---------------- 图层窗口', 'def type_items')
    plugin_part('sprinkler-cad', 'def fields_for', '# ---------------- 生成')
    snap('sprinkler-layers', lambda: layers_dialog({'W-喷淋-喷头': (320, 0, 0), 'W-喷淋-支管': (0, 1240, 0), 'W-喷淋-主管': (0, 86, 0), 'A-WALL': (12, 3200, 40), 'AXIS': (0, 64, 32)}, {'*main': ['W-喷淋-主管']}, ''))
    gs, ps = [], [(0, -2000, 0, 12000, True)]
    for i in range(5):
        for sgn in (-1, 1):
            cur = 0
            for k in range(4):
                x, y = sgn * 3600 * (k + 0.5), i * 3000
                ps.append((cur, y, x - sgn * 125, y, False))
                cur = x + sgn * 125
                gs.append([('C', x, y, 125.0)] + ([('L', x - 125, y, x + 125, y)] if i % 2 else []))
    dat = {'groups': gs, 'loose': [], 'pipes': ps}
    kinds = head_kinds(recognize(dat, [], DEFAULTS)['heads'])
    vals = dict(DEFAULTS, ptype='镀锌钢管', stype='喷淋', zp=3300.0, drop=25, pipes='all', h0='喷头：下垂型 DN15', z0=2800.0, h1='喷头：直立型 DN15', z1=3600.0)

    def _show(x):
        s = S3Scene()
        n = recognize(dat, [], x)
        scene_of(s, n, options(x, kinds))
        s.note = '喷头 %d 个，管 %d 段' % (len(n['at']), len(n['segs']))
        return s
    hs = [(NO, NO), ('喷头：下垂型 DN15',) * 2, ('喷头：直立型 DN15',) * 2]
    snap('sprinkler-params', lambda: su_fields_dialog(TITLE, '没有选 DXF，管径按带几个喷头查表。', fields_for(kinds, hs, [('镀锌钢管', 0)], [('喷淋', 0)]), vals, vals,
                                                      extra_buttons=[('载入喷头族…', None)], width=760, height=720, preview=_show))
    _n = recognize(dat, [], DEFAULTS)
    _s = S3Scene()
    scene_of(_s, _n, options(vals, kinds))
    snap('sprinkler-confirm', lambda: v3_confirm(TITLE + '：预览（还没改模型）', summary(_n, options(vals, kinds)), _s))

# ---- 梁板墙配筋、马凳、支墩 ----
if want('modeling'):
    WF, SD = W, D
    doc = None

    def no_frame(*a):
        raise Exception('离线没有构件')
    beam_frame = slab_frame = wall_frame = no_frame
    plugin_part('rebar-bsw', 'import math', '# ============================================================\n# Revit')
    plugin_part('rebar-bsw', 'DEF = {', 'def _store(')
    plugin_part('rebar-bsw', 'def to_spec', 'def ask(')
    for k in ('beam', 'slab', 'wall'):
        v = dict(DEF[k], **({'top': '6C25 4/2', 'bot': '4C25', 'waist': 'G4C12', 'tie': 'C6@400', 'stirrup': 'C8@100/200(4)', 'anchor': 500, 'bend': 300} if k == 'beam' else {}))
        snap('rebar-' + k, lambda: su_fields_dialog('梁板墙批量配筋', '选中的构件都用这一套参数。', FIELDS[k], v, DEF[k], width=760, height=640, preview=show_of(k, None)))
    plugin_part('slab-chairs', 'import math', '# ============================================================\n# Revit')
    plugin_part('slab-chairs', 'CFG = "', 'def loops_mm')
    loops_mm = no_frame
    snap('chairs', lambda: su_fields_dialog('楼板马凳筋布置', '选了 3 块楼板，预览的是第一块。', FIELDS, DEFAULTS, DEFAULTS, width=760, height=700, preview=show_of(None)))
    plugin_part('pipe-support', 'DEFAULT_RULES = {', 'def _idv(')
    plugin_part('pipe-support', 'def parse_table', 'def rules_dialog')

    def _pier(v):
        s = S3Scene()
        pier_scene(s, v)
        return s
    snap('pipe-support', lambda: su_fields_dialog('一键布置管道支墩', '支墩、垫层和间距规则。', FIELDS, DEFAULT_RULES, DEFAULT_RULES, width=760, height=700, preview=_pier, preview_fields=PV_FIELDS))

# ---- 坡道、排砖、铺贴的三维确认 ----
if want('arch'):
    import math
    WF, SD = W, D
    frag('arch_geo')
    R0 = lambda a, b, c, d: [(a, b), (c, b), (c, d), (a, d)]
    plugin_part('car-ramp', 'DEFAULTS = {', '# ============================================================\n# Revit')
    _p = [('L', (0.0, 0.0), (10000.0, 0.0)), ('A', (10000.0, 9000.0), 9000.0, -math.pi / 2, math.pi / 2), ('L', (19000.0, 9000.0), (19000.0, 20000.0))]
    _pf = profile(spans(_p)[-1][1], 0.0, -5000.0, 3600.0, 3600.0)
    _s = S3Scene()
    ramp_scene(_s, sections(_p, _pf, dict(DEFAULTS, **{'超高': 4.0})), report(_p, _pf, dict(DEFAULTS))[0], 1000.0)
    snap('ramp', lambda: v3_confirm('汽车坡道：三维预览（还没改模型）', ['长 35.1 m，高差 5 m'], _s))
    plugin_part('brick-layout', 'DEFAULTS = {', '# ============================================================\n# Revit')
    _r = layout([R0(0, 0, 6000, 3000), R0(1900, 0, 2900, 2100), R0(3900, 900, 5100, 2400)], dict(DEFAULTS))
    _b = S3Scene()
    bricks_scene(_b, [{'t': 200.0, 'lay': _r, 'L': 6000.0}])
    snap('brick', lambda: v3_confirm('砌体排砖：三维预览', ['1 道墙'], _b, '画排砖图'))
    plugin_part('tile-layout', 'MODES = ', '# ============================================================\n# Revit')
    _t = layout([R0(100, 50, 5300, 3250), R0(700, 650, 1300, 1250)], dict(DEFAULTS))[0]
    _c = S3Scene()
    tiles_scene(_c, [{'loops': [R0(100, 50, 5300, 3250)], 'tiles': _t, 'flat': True}], 600, 600)
    snap('tile', lambda: v3_confirm('墙地砖铺贴：三维预览', ['1 个面'], _c, '画排版图'))
    AR_FT = 304.8
    plugin_part('infill-frame', 'PART_COLORS = {', 'class MainForm')
    _xyz = type(str('P'), (), {})
    _o, _w = _xyz(), _xyz()
    _o.X, _o.Y, _w.X, _w.Y = 10.0, 5.0, 1.0, 0.0
    _d = {'o': _o, 'u': _w, 'zb': 0.0, 'H': 4500.0, 't': 200.0, 'x0': 0.0, 'x1': 8000.0, 'voids': []}
    snap('infill', lambda: v3_confirm('二次结构：三维预览（还没改模型）', ['1 道墙'], jobs_scene([(_d, [('GZ', 0, 200, 0, 4500), ('GZ', 4000, 4200, 0, 4500), ('GZ', 7800, 8000, 0, 4500), ('QL', 200, 4000, 2100, 2220), ('QL', 4200, 7800, 2100, 2220)])])))

# ---- 小工具的设置窗（rk_ask：记住上次、数字校验） ----
if want('ask'):
    WF, SD = W, D

    class revit(object):
        doc = None
    forms = UI = None
    frag('ui_kit')
    with io.open(os.path.join(SRC, '_shared', 'rv_kit.py'), encoding='utf-8') as fp:
        _t = fp.read()
    exec(compile('import io as _rk_io\nimport os as _rk_os\nimport json as _rk_json\n' + _t[_t.index('def rk_load'):_t.index('def rk_safe_file')] + _t[_t.index('def _rk_plan_path'):_t.index('def rk_table')], 'rv_kit', 'exec'), globals())
    rk_cfg_path = lambda name: os.path.join(OUT, name + '.json')
    _rk_plan_path = lambda title: os.path.join(OUT, '方案-ask.json')
    rk_save('ask-test', {'mode': '已经没有的选项', 'gap': '25', 'mark': '上次的'})
    snap('ask-remember', lambda: rk_ask('ask-test', '构件贴面落位', '已选 3 个构件。', [
        ('mode', '往哪边贴', 'combo', '向上贴', ['向下落', '向上贴']), ('gap', '离开面的距离（毫米）', 'text', '0'), ('far', '最多移动（毫米，0 = 不限）', 'text', '0'),
        ('mark', '备注（不沿用）', 'text', ''), ('beam', '也贴到梁', 'check', True)], {'gap': (0, 100), 'far': (0, 100)}, '下一步', ('mark',)))


# ---- look.py：样式、演示动画、先出窗口再读数据 ----
def _lk_align(s, t):
    k = s.Ease(t, 0.62, 0.8)
    for v in (30, 58, 80):
        y = v + (58 - v) * k
        s.Pipe(s.Blue if t > 0.4 else s.Gray, 7, 30, y, 180, y)
    if t < 0.42:
        s.Drag(18, 14, 194, 96, s.Ease(t, 0.08, 0.35))
    s.Button('对齐', 206, 92, 60, 0.55 < t < 0.62)
    s.Click(t, 0.55, 236, 103)
    s.Mouse(t, 0.08, 18, 14, 0.35, 194, 96, 0.52, 236, 103)
    s.Done(t)


def _lk_rows(s, t):
    for i in range(4):
        s.Row(i, '视图 %d' % (i + 1), i == 1 and t > 0.4, i == 1)
    s.Click(t, 0.38, 32, 40)
    s.Mouse(t, 0.1, 200, 100, 0.35, 32, 40)


_LK_CLIPS = [lk_clip('框选后对齐', '先框选管线，再点「对齐」，几根管就一样高了。', _lk_align),
             lk_clip('勾选后删除', '勾上不要的，再点删除。', _lk_rows)]
snap('look-howto', lambda: lk_howto_form('示例工具', _LK_CLIPS).ShowDialog())


def _lk_window():
    f = W.Form()
    f.Text = '样式示例'
    f.Font = D.Font('Microsoft YaHei UI', 9.0)
    f.FormBorderStyle = W.FormBorderStyle.FixedDialog
    f.ClientSize = D.Size(600, 250)

    def add(cls, x, y, w, h, text=''):
        c = cls()
        c.Text = text
        c.Location = D.Point(x, y)
        c.Size = D.Size(w, h)
        f.Controls.Add(c)
        return c
    add(W.GroupBox, 12, 12, 270, 120, '范围')
    lab = add(W.Label, 14, 180, 270, 22, '正在打开…')
    ok = add(W.Button, 14, 208, 80, 30, '开始')
    lk_danger(add(W.Button, 100, 208, 80, 30, '删除'))
    lk_help(f, '样式示例', _LK_CLIPS, 186, 208)
    f.AcceptButton = ok
    lk_demo(f, _LK_CLIPS, 300, 12, 288, 226).still = 0.75
    done = []

    def steps():
        for i in range(3):
            done.append(i)
            yield
    lk_later(f, lab, [('正在读构件…', steps)], '共 3 个')

    def check(s, e):
        if done != [0, 1, 2] or lab.Text != '共 3 个':
            fails.append('look：lk_later 没跑完 %s %s' % (done, lab.Text))
    f.FormClosed += check
    ff_fit(f)
    f.ShowDialog()


snap('look-window', _lk_window)
