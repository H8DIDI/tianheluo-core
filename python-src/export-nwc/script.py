# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = '一键导出NWC'
__author__ = 'didi'
__doc__ = ('把当前三维视图，或一次勾选多个三维视图，导出成 Navisworks 的 NWC（每个视图一个文件）。\n'
           '一个窗口里选好范围、坐标、链接、是否带属性和保存位置（都会记住），带进度条可取消，导完列出每个文件的大小和用时。\n'
           '默认不转换链接的 CAD（最常见的卡死原因）。\n'
           '需要装 Autodesk 免费的 NWC 导出组件（不用装 Navisworks 本体）。')

import io
import os
import re
import json
import traceback
import clr
import System
clr.AddReference('RevitAPI')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
from Autodesk.Revit import DB
from pyrevit import revit, forms
import System.Windows.Forms as WF
import System.Drawing as SD
import time

doc = revit.doc
uidoc = revit.uidoc
TITLE = '一键导出NWC'
SETTINGS = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments),
                        'KaifaTools', '导出NWC设置.json')


# @include _shared/form_fit.py


def load():
    s = {'folder': System.Environment.GetFolderPath(System.Environment.SpecialFolder.Desktop),
         'shared': True, 'links': False, 'cad': False, 'props': True, 'scope': 'active', 'views': []}
    try:
        with io.open(SETTINGS, 'r', encoding='utf-8') as f:
            s.update(json.load(f))
    except Exception:
        pass
    return s


def save(s):
    try:
        d = os.path.dirname(SETTINGS)
        if not os.path.isdir(d):
            os.makedirs(d)
        with io.open(SETTINGS, 'w', encoding='utf-8') as f:
            f.write(json.dumps(s, ensure_ascii=False, indent=2))
    except Exception:
        pass


def safe(name):
    return re.sub(r'[\\/:*?"<>|{}]', '_', name or 'model').strip() or 'model'


def dialog(s, views, act):
    """一个窗口里选完：范围（当前视图 / 勾选多个三维视图 / 整个模型）、坐标、链接、属性、保存位置。取消返回 None。"""
    f = WF.Form()
    f.Text = TITLE
    f.Font = SD.Font('Microsoft YaHei UI', 9.0)
    f.StartPosition = WF.FormStartPosition.CenterScreen
    f.FormBorderStyle = WF.FormBorderStyle.FixedDialog
    f.MaximizeBox = f.MinimizeBox = False
    W = 560
    y = [14]

    def label(t, bold=False):
        l = WF.Label(); l.Text = t; l.Location = SD.Point(16, y[0]); l.Size = SD.Size(W - 32, 20)
        if bold:
            l.Font = SD.Font(f.Font, SD.FontStyle.Bold)
        f.Controls.Add(l); y[0] += 22

    def check(t, v):
        c = WF.CheckBox(); c.Text = t; c.Checked = bool(v); c.Location = SD.Point(28, y[0]); c.Size = SD.Size(W - 44, 22)
        f.Controls.Add(c); y[0] += 26
        return c

    label('导出范围', True)
    radios = []
    for key, txt in (('active', '当前三维视图「%s」' % act.Name if act is not None else ''),
                     ('views', '勾选多个三维视图（每个视图一个 NWC）'), ('model', '整个模型（不按视图过滤）')):
        if not txt:
            continue
        r = WF.RadioButton(); r.Text = txt; r.Tag = key; r.Location = SD.Point(28, y[0]); r.Size = SD.Size(W - 44, 22)
        f.Controls.Add(r); radios.append(r); y[0] += 24
    want = s.get('scope', 'active')
    (([r for r in radios if r.Tag == want] or radios)[0]).Checked = True
    lst = WF.CheckedListBox(); lst.CheckOnClick = True; lst.IntegralHeight = False
    lst.Location = SD.Point(44, y[0]); lst.Size = SD.Size(W - 60, 150)
    picked = set(s.get('views') or [])
    for v in views:
        lst.Items.Add(v.Name, v.Name in picked)
    f.Controls.Add(lst); y[0] += 158

    def sync(*a):
        lst.Enabled = any(r.Checked and r.Tag == 'views' for r in radios)
    for r in radios:
        r.CheckedChanged += sync
    sync()
    y[0] += 4
    label('选项', True)
    c_shared = check('共享坐标（和其它专业、Navisworks 里对齐用，推荐；不勾 = 项目内部坐标）', s.get('shared', True))
    c_links = check('连同链接的 Revit 模型一起导出', s.get('links', False))
    c_props = check('导出构件属性（Navisworks 里能查参数；不需要时取消勾选，导出更快、文件更小）', s.get('props', True))
    c_cad = check('转换链接的 CAD（经常卡死，一般不要勾）', s.get('cad', False))
    y[0] += 4
    label('保存到', True)
    t_dir = WF.TextBox(); t_dir.Text = s.get('folder') or ''; t_dir.Location = SD.Point(28, y[0]); t_dir.Size = SD.Size(W - 140, 24)
    f.Controls.Add(t_dir)
    b_dir = WF.Button(); b_dir.Text = '浏览…'; b_dir.Location = SD.Point(W - 104, y[0] - 1); b_dir.Size = SD.Size(88, 26)
    f.Controls.Add(b_dir)

    def browse(sender, e):
        d = WF.FolderBrowserDialog(); d.SelectedPath = t_dir.Text
        if d.ShowDialog() == WF.DialogResult.OK:
            t_dir.Text = d.SelectedPath
    b_dir.Click += browse
    y[0] += 42
    ok = WF.Button(); ok.Text = '开始导出'; ok.DialogResult = WF.DialogResult.OK; ok.Location = SD.Point(W - 200, y[0]); ok.Size = SD.Size(90, 30)
    ca = WF.Button(); ca.Text = '取消'; ca.DialogResult = WF.DialogResult.Cancel; ca.Location = SD.Point(W - 104, y[0]); ca.Size = SD.Size(88, 30)
    f.Controls.Add(ok); f.Controls.Add(ca); f.AcceptButton = ok; f.CancelButton = ca
    f.ClientSize = SD.Size(W, y[0] + 44)
    while True:
        if ff_fit(f).ShowDialog() != WF.DialogResult.OK:
            return None
        scope = [r.Tag for r in radios if r.Checked][0]
        names = [lst.Items[i] for i in range(lst.Items.Count) if lst.GetItemChecked(i)]
        folder = t_dir.Text.strip()
        if scope == 'views' and not names:
            forms.alert('请至少勾选一个三维视图。', title=TITLE)
            continue
        if not folder or not os.path.isdir(folder):
            forms.alert('保存位置不存在：%s' % folder, title=TITLE)
            continue
        out = dict(s)
        out.update({'scope': scope, 'views': names, 'shared': c_shared.Checked, 'links': c_links.Checked,
                    'props': c_props.Checked, 'cad': c_cad.Checked, 'folder': folder})
        return out


def main():
    if not DB.OptionalFunctionalityUtils.IsNavisworksExporterAvailable():
        year = doc.Application.VersionNumber
        page = 'https://www.autodesk.com/products/navisworks/3d-viewers'
        if forms.alert('这台电脑的 Revit %s 还没装 NWC 导出组件，所以导不出 NWC。\n\n'
                       '组件是 Autodesk 免费提供的「Navisworks NWC Export Utility」，不需要安装 Navisworks 本体。\n'
                       '下载和 Revit 年份相同的 %s 版，装好后重启 Revit。\n\n'
                       '不需要 NWC 的话，可以改用「网页漫游」或「模型导出」（IFC 等）。\n\n现在打开官方下载页吗？' % (year, year),
                       title=TITLE, yes=True, no=True):
            System.Diagnostics.Process.Start(page)
        return
    views = [v for v in DB.FilteredElementCollector(doc).OfClass(DB.View3D) if not v.IsTemplate]
    views.sort(key=lambda v: v.Name)
    act = doc.ActiveView if isinstance(doc.ActiveView, DB.View3D) and not doc.ActiveView.IsTemplate else None
    s = dialog(load(), views, act)
    if s is None:
        return
    save(s)
    if s['scope'] == 'active' and act is not None:
        targets = [act]
    elif s['scope'] == 'views':
        by = dict((v.Name, v) for v in views)
        targets = [by[n] for n in s['views'] if n in by]
    else:
        targets = [None]

    base = safe(doc.Title[:-4] if doc.Title.lower().endswith('.rvt') else doc.Title)
    done, fail = [], []
    t_all = time.time()
    with forms.ProgressBar(title='正在导出 NWC…（{value}/{max_value}，大模型每个可能要几分钟）', cancellable=True) as pb:
        for i, v in enumerate(targets):
            if pb.cancelled:
                break
            pb.update_progress(i, len(targets))
            o = DB.NavisworksExportOptions()
            o.ExportScope = DB.NavisworksExportScope.View if v is not None else DB.NavisworksExportScope.Model
            if v is not None:
                o.ViewId = v.Id
            o.Coordinates = DB.NavisworksCoordinates.Shared if s['shared'] else DB.NavisworksCoordinates.Internal
            o.ExportLinks = bool(s['links'])
            o.ConvertElementProperties = bool(s.get('props', True))
            if hasattr(o, 'ConvertLinkedCADFormats'):      # 2020+ 才有这个选项
                o.ConvertLinkedCADFormats = bool(s.get('cad', False))
            name = base if v is None else '%s_%s' % (base, safe(v.Name))
            t0 = time.time()
            try:
                doc.Export(s['folder'], name, o)
                fn = os.path.join(s['folder'], name + '.nwc')
                mb = os.path.getsize(fn) / 1048576.0 if os.path.exists(fn) else 0
                done.append('%s.nwc（%.1f MB，%d 秒）' % (name, mb, time.time() - t0))
            except Exception as ex:
                fail.append('%s：%s' % (name, ex))
    msg = '已导出 %d 个 NWC（共 %d 秒）到：\n%s\n\n%s' % (len(done), time.time() - t_all, s['folder'], '\n'.join(done[:15]))
    if len(done) + len(fail) < len(targets):
        msg += '\n\n已取消，剩下 %d 个没有导出。' % (len(targets) - len(done) - len(fail))
    if fail:
        msg += '\n\n失败 %d 个：\n%s' % (len(fail), '\n'.join(fail[:8]))
    forms.alert(msg, title=TITLE)
    if done:
        try:
            System.Diagnostics.Process.Start('explorer.exe', s['folder'])
        except Exception:
            pass


if __name__ == '__main__':
    try:
        main()
    except Exception:
        forms.alert('导出出错：\n' + traceback.format_exc(), title=TITLE)
