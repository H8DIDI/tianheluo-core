# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "共享参数\n改名替换"
__author__ = "tianheluo"
__doc__ = ("Revit 的共享参数建好以后不能改名，这个插件用「换成新参数」的办法批量改名或统一到公司标准参数。\n"
           "项目里：新建或选用新参数、绑到同样的类别、把原来的值搬过去，明细表的列一起换，旧参数可留可删。\n"
           "族文件：整个文件夹的 .rfa 一次替换，公式和标注关联保留，结果另存到新文件夹，不动原文件。先预览再执行。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import re as _re

_BAD = _re.compile(r'[{}\[\]|;<>?`~:\\]')
_BACKUP = _re.compile(r"\.\d{4}\.rfa$", _re.I)


def parse_pairs(lines):
    """每行「旧参数名 = 新参数名」（也认 -> → Tab 逗号）。返回 [(旧, 新)]；有问题抛 ValueError（带行号）。"""
    out, olds, news = [], {}, {}
    for i, raw in enumerate(lines or []):
        ln = raw.strip()
        if not ln or ln.startswith("#"):
            continue
        cells = [c.strip() for c in _re.split(r"\s*(?:->|→|=|\t|，|,)\s*", ln, maxsplit=1)]
        if len(cells) != 2 or not cells[0]:
            raise ValueError("第 %d 行要写成「旧参数名 = 新参数名」：%s" % (i + 1, ln))
        a, b = cells
        if not b or a == b:
            continue                      # 没填新名字 = 不改
        if _BAD.search(b):
            raise ValueError("第 %d 行新名字「%s」里有 Revit 不允许的符号。" % (i + 1, b))
        if a in olds:
            raise ValueError("第 %d 行：旧参数「%s」写了两次。" % (i + 1, a))
        if b in news:
            raise ValueError("第 %d 行：「%s」和「%s」要换成同一个参数「%s」，请分两次做。" % (i + 1, news[b], a, b))
        olds[a] = b
        news[b] = a
        out.append((a, b))
    for a, b in out:
        if b in olds:
            raise ValueError("「%s」既是旧参数又是新参数，请分两次做。" % b)
    return out


def rfa_ok(name):
    n = (name or "").lower()
    return n.endswith(".rfa") and not _BACKUP.search(n)


def field_plan(names, used, pairs):
    """明细表字段名列表 → [(序号, 旧名, 新名, 能不能换)]。used：参与筛选 / 排序的字段序号，换了会丢设置，所以不动。"""
    m = dict(pairs)
    return [(i, n, m[n], i not in used) for i, n in enumerate(names) if n in m]


# ============================================================
# Revit
# ============================================================
import io
import os
import clr
clr.AddReference('RevitAPI')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
from pyrevit import revit, DB, forms
import System
import System.Windows.Forms as WF
import System.Drawing as SD

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/settings_ui.py
# @include _shared/ui_kit.py

TITLE = "共享参数改名替换"
OWN_FILE = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData),
                        "Tianheluo", "天河落共享参数.txt")


def err_text(ex):
    return ("%s" % ex).split("\n")[0][:160]


def def_type(d):
    return d.GetDataType() if hasattr(d, 'GetDataType') else d.ParameterType


def def_group(d):
    return d.GetGroupTypeId() if hasattr(d, 'GetGroupTypeId') else d.ParameterGroup


# ---------------------------------------------------------------- 共享参数文件
class SharedFile(object):
    """临时把共享参数文件切到 path，用完恢复。"""
    def __init__(self, app, path):
        self.app, self.path = app, path

    def __enter__(self):
        self.old = self.app.SharedParametersFilename
        if not os.path.exists(self.path):
            d = os.path.dirname(self.path)
            if d and not os.path.isdir(d):
                os.makedirs(d)
            io.open(self.path, 'w', encoding='utf-16').close()
        self.app.SharedParametersFilename = self.path
        self.df = self.app.OpenSharedParameterFile()
        if self.df is None:
            self.app.SharedParametersFilename = self.old
            raise Exception("打不开共享参数文件：%s" % self.path)
        return self

    def __exit__(self, et, ev, tb):
        try:
            self.app.SharedParametersFilename = self.old
        except Exception:
            pass
        return False

    def find(self, name):
        for g in self.df.Groups:
            for d in g.Definitions:
                if d.Name == name:
                    return d
        return None

    def get(self, name, typ):
        """按名字取定义，没有就按类型新建。类型对不上抛错。"""
        d = self.find(name)
        if d is None:
            g = self.df.Groups.get_Item("天河落") or self.df.Groups.Create("天河落")
            return g.Definitions.Create(DB.ExternalDefinitionCreationOptions(name, typ))
        if def_type(d) != typ:
            raise Exception("共享参数文件里已有「%s」，但数据类型和旧参数不一样" % name)
        return d


def ask_file(app):
    cur = app.SharedParametersFilename or ""
    opts = []
    if cur and os.path.exists(cur):
        opts.append("用当前的共享参数文件：%s" % cur)
    opts += ["另选一个共享参数文件（.txt）", "用天河落自己的共享参数文件（不动你的文件）"]
    pick = forms.CommandSwitchWindow.show(opts, message="新参数从哪个共享参数文件里取？文件里已有同名参数就直接用，没有就按旧参数的类型新建进去。")
    if not pick:
        return None
    if pick.startswith("用当前"):
        return cur
    if pick.startswith("用天河落"):
        return OWN_FILE
    return forms.pick_file(file_ext="txt", title="选共享参数文件")


def ask_pairs(names):
    val = {"p": ["%s = %s" % (n, n) for n in names]}
    fl = [dict(key="p", label="旧参数名 = 新参数名", kind="lines", rows=22, hint="等号右边改成新名字；没改的行不处理")]
    while True:
        v = su_fields_dialog(TITLE, "把等号右边改成新参数名，然后点「保存」进入下一步（这一步还不会改模型）。", fl, val, None)
        if v is None:
            return None
        val = v
        try:
            pairs = parse_pairs(v["p"])
        except ValueError as ex:
            forms.alert("%s" % ex, title=TITLE)
            continue
        if pairs:
            return pairs
        forms.alert("还没有改任何名字。", title=TITLE)


# ---------------------------------------------------------------- 参数值
def read_val(p):
    if p is None or not p.HasValue:
        return None
    st = p.StorageType
    if st == DB.StorageType.String:
        return p.AsString()
    if st == DB.StorageType.Double:
        return p.AsDouble()
    if st == DB.StorageType.Integer:
        return p.AsInteger()
    if st == DB.StorageType.ElementId:
        return p.AsElementId()
    return None


def shared_guid(d, doc):
    """项目里参数定义对应的共享参数 GUID；不是共享参数返回 None。"""
    try:
        e = doc.GetElement(d.Id)
        return e.GuidValue if isinstance(e, DB.SharedParameterElement) else None
    except Exception:
        return None


def bindings(doc):
    out = {}
    it = doc.ParameterBindings.ForwardIterator()
    it.Reset()
    while it.MoveNext():
        out[it.Key.Name] = (it.Key, it.Current)
    return out


def elems_of(doc, binding):
    inst = isinstance(binding, DB.InstanceBinding)
    for c in binding.Categories:
        col = DB.FilteredElementCollector(doc).OfCategoryId(c.Id)
        for e in (col.WhereElementIsNotElementType() if inst else col.WhereElementIsElementType()):
            yield e


# ---------------------------------------------------------------- 项目参数
def swap_schedules(doc, pairs, old_ids, new_ids):
    """明细表里旧参数的列换成新参数（列标题、隐藏、列宽、对齐保留）。返回 (换了几列, [没换的说明])。"""
    n, notes = 0, []
    for vs in DB.FilteredElementCollector(doc).OfClass(DB.ViewSchedule):
        if vs.IsTemplate:
            continue
        sd = vs.Definition
        order = list(sd.GetFieldOrder())
        fields = [sd.GetField(i) for i in order]
        used = set()
        try:
            fs = [sd.GetFilter(k).FieldId for k in range(sd.GetFilterCount())]
            fs += [sd.GetSortGroupField(k).FieldId for k in range(sd.GetSortGroupFieldCount())]
            for k, fid in enumerate(order):
                if any(fid == x for x in fs):
                    used.add(k)
        except Exception:
            pass
        by_id = dict((thl_eid(v), k) for k, v in old_ids.items())
        plan = field_plan([by_id.get(thl_eid(f.ParameterId), "") for f in fields], used, pairs)
        for k, old, new, ok in reversed(plan):
            if not ok:
                notes.append("明细表「%s」用「%s」做了筛选或排序，这一列没换" % (vs.Name, old))
                continue
            f = fields[k]
            st = DB.SubTransaction(doc)
            st.Start()
            try:
                sf = None
                for s in sd.GetSchedulableFields():
                    if s.ParameterId == new_ids[new]:
                        sf = s
                        break
                if sf is None:
                    raise Exception("新参数不能用在这张表里")
                nf = sd.InsertField(sf, k)
                nf.ColumnHeading = f.ColumnHeading if f.ColumnHeading != old else new
                nf.IsHidden = f.IsHidden
                nf.HorizontalAlignment = f.HorizontalAlignment
                try:
                    nf.SheetColumnWidth = f.SheetColumnWidth
                    nf.GridColumnWidth = f.GridColumnWidth
                except Exception:
                    pass
                sd.RemoveField(order[k])
                st.Commit()
                n += 1
            except Exception as ex:
                st.RollBack()
                notes.append("明细表「%s」的「%s」列没换：%s" % (vs.Name, old, err_text(ex)))
    return n, notes


def filters_using(doc, pid):
    out = []
    for f in DB.FilteredElementCollector(doc).OfClass(DB.ParameterFilterElement):
        try:
            if hasattr(f, 'GetElementFilterParameters'):      # 2019+
                ids = f.GetElementFilterParameters()
            else:
                ids = f.GetRuleParameters()
            if any(x == pid for x in ids):
                out.append(f.Name)
        except Exception:
            pass
    return out


def do_project(doc):
    app = doc.Application
    bnd = bindings(doc)
    if not bnd:
        forms.alert("这个项目里没有项目参数。", title=TITLE)
        return
    lab = {}
    for n, (d, b) in bnd.items():
        lab["%s（%s，%s）" % (n, "共享" if shared_guid(d, doc) is not None else "项目", "实例" if isinstance(b, DB.InstanceBinding) else "类型")] = n
    pick = forms.SelectFromList.show(sorted(lab, key=natural_key), title="勾选要改名 / 替换的参数", button_name="下一步", multiselect=True)
    if not pick:
        return
    pairs = ask_pairs([lab[x] for x in pick])
    if not pairs:
        return
    miss = [a for a, _ in pairs if a not in bnd]
    if miss:
        forms.alert("项目里没有这些参数：" + "、".join(miss), title=TITLE)
        return
    path = ask_file(app)
    if not path:
        return
    keep = forms.CommandSwitchWindow.show(["保留旧参数（核对完再自己删）", "搬完后删掉旧参数"], message="旧参数怎么处理？")
    if not keep:
        return
    drop = keep.startswith("搬完")
    rows, notes0 = [], []
    for a, b in pairs:
        d, bd = bnd[a]
        cnt = sum(1 for e in elems_of(doc, bd) if read_val(e.get_Parameter(d)) not in (None, ""))
        fl = filters_using(doc, d.Id)
        why = "新参数已存在，旧值会覆盖它原来的值" if b in bnd else "新建并绑定到同样的类别"
        if fl:
            why += "；视图过滤器还在用旧参数：" + "、".join(fl[:5])
            notes0.append("过滤器「%s」还在用「%s」，要手动改" % ("、".join(fl[:8]), a))
        rows.append([a, b, cnt, why])
    if drop and notes0:
        forms.alert("有视图过滤器还在用旧参数，删掉旧参数会让过滤器失效，所以这次改为保留旧参数：\n" + "\n".join(notes0[:10]), title=TITLE)
        drop = False
    if not ui_preview(TITLE, "将替换 %d 个参数，%s。\n族文件自带的参数不在这里改，请用「替换已载入族里的参数」或「批量处理族文件」。整次可以 Ctrl+Z 撤销。" %
                      (len(pairs), "搬完后删掉旧参数" if drop else "保留旧参数"),
                      [("旧参数", 200), ("新参数", 200), ("有值的构件", 90), ("说明", 340)], rows, ok_text="执行"):
        return
    moved, bad = 0, []
    done = []
    with SharedFile(app, path) as sf:
        with revit.Transaction(TITLE, doc=doc):
            new_ids = {}
            for a, b in pairs:
                st = DB.SubTransaction(doc)
                st.Start()
                try:
                    d, bd = bnd[a]
                    inst = isinstance(bd, DB.InstanceBinding)
                    vals = []
                    for e in elems_of(doc, bd):
                        v = read_val(e.get_Parameter(d))
                        if v not in (None, ""):
                            vals.append((e, v))
                    if b in bnd:
                        nd, nb = bnd[b]
                        if isinstance(nb, DB.InstanceBinding) != inst:
                            raise Exception("新参数已存在，但一个是实例参数一个是类型参数")
                        if def_type(nd) != def_type(d):
                            raise Exception("新参数已存在，但数据类型不一样")
                        for c in bd.Categories:
                            nb.Categories.Insert(c)
                        doc.ParameterBindings.ReInsert(nd, nb, def_group(nd))
                    else:
                        xd = sf.get(b, def_type(d))
                        cs = app.Create.NewCategorySet()
                        for c in bd.Categories:
                            cs.Insert(c)
                        nb = app.Create.NewInstanceBinding(cs) if inst else app.Create.NewTypeBinding(cs)
                        if not doc.ParameterBindings.Insert(xd, nb, def_group(d)):
                            raise Exception("Revit 没有接受新参数")
                        nd = bindings(doc)[b][0]
                    if inst:
                        try:
                            if d.VariesAcrossGroups and not nd.VariesAcrossGroups:
                                nd.SetAllowVaryBetweenGroups(doc, True)
                        except Exception:
                            pass
                    doc.Regenerate()
                    miss, ok = 0, 0
                    for e, v in vals:
                        p = e.get_Parameter(nd)
                        try:
                            if p is not None and not p.IsReadOnly and p.Set(v):
                                ok += 1
                            else:
                                miss += 1
                        except Exception:
                            miss += 1
                    if miss:
                        bad.append("「%s」有 %d 个构件的值没搬过去（只读或在组里），旧参数已保留" % (a, miss))
                    st.Commit()
                    moved += ok
                    new_ids[b] = nd.Id
                    done.append((a, b, miss))
                except Exception as ex:
                    st.RollBack()
                    bad.append("「%s」没替换：%s" % (a, err_text(ex)))
            ncol, notes = swap_schedules(doc, [(a, b) for a, b, _ in done], dict((a, bnd[a][0].Id) for a, b, _ in done), new_ids) if done else (0, [])
            stuck = set(a for a, b, m in done if m or any("「%s」" % a in x for x in notes))
            ndel = 0
            if drop:
                for a, b, m in done:
                    if a in stuck:
                        continue
                    try:
                        # 只解除项目绑定：族里若还用着同一个共享参数，不能连定义一起删
                        if doc.ParameterBindings.Remove(bnd[a][0]):
                            ndel += 1
                        else:
                            bad.append("旧参数「%s」没删掉，请手动删" % a)
                    except Exception as ex:
                        bad.append("旧参数「%s」删不掉：%s" % (a, err_text(ex)))
    msg = "替换了 %d 个参数，搬了 %d 个值，明细表换了 %d 列" % (len(done), moved, ncol)
    if drop:
        msg += "，删掉旧参数 %d 个" % ndel
    more = bad + notes + notes0
    if more:
        msg += "。\n\n要注意：\n" + "\n".join(more[:15])
    forms.alert(msg + "\n\n标记族里引用旧参数的标签要用「批量处理族文件」一起换。", title=TITLE)


# ---------------------------------------------------------------- 族
def fam_params(fdoc):
    return dict((p.Definition.Name, p) for p in fdoc.FamilyManager.Parameters)


def swap_in_family(fdoc, pairs, sf):
    """在族文档里替换（调用方不用开事务）。返回 [换了的旧名]，类型对不上等问题抛错。
    共享参数不能直接换成另一个共享参数，先退成普通族参数再换；公式、标注关联由 Revit 保持。"""
    fm = fdoc.FamilyManager
    have = fam_params(fdoc)
    todo = [(a, b) for a, b in pairs if a in have]
    if not todo:
        return []
    for a, b in todo:
        if b in have:
            raise Exception("族里已经有参数「%s」" % b)
        if def_group(have[a].Definition) is None:
            raise Exception("「%s」是系统参数，不能换" % a)
    t = DB.Transaction(fdoc, TITLE)
    t.Start()
    try:
        for a, b in todo:
            p = have[a]
            d = p.Definition
            grp, inst = def_group(d), p.IsInstance
            xd = sf.get(b, def_type(d))
            if p.IsShared:
                p = fm.ReplaceParameter(p, a + "_thl", grp, inst)
            fm.ReplaceParameter(p, xd, grp, inst)
        if t.Commit() != DB.TransactionStatus.Committed:
            raise Exception("Revit 没有接受修改")
    except Exception:
        if t.HasStarted() and not t.HasEnded():
            t.RollBack()
        raise
    return [a for a, _ in todo]


def scan(folder):
    out = []
    for dp, dirs, files in os.walk(folder):
        out += [os.path.join(dp, f) for f in files if rfa_ok(f)]
    out.sort(key=natural_key)
    return out


def do_files(app):
    src = forms.pick_folder(title="族文件在哪个文件夹（连子文件夹一起处理）")
    if not src:
        return
    files = scan(src)
    if not files:
        forms.alert("这个文件夹里没有 .rfa 文件。", title=TITLE)
        return
    out = forms.pick_folder(title="结果另存到哪个文件夹（要和原文件夹不同，原文件不动）")
    if not out:
        return
    a, b = os.path.normcase(os.path.abspath(src)), os.path.normcase(os.path.abspath(out))
    if a == b or b.startswith(a + os.sep):
        forms.alert("请选原文件夹以外的位置，避免覆盖原文件。", title=TITLE)
        return
    names = {}
    bad, plan = [], []
    with forms.ProgressBar(title="正在读族里的参数 {value}/{max_value}…", cancellable=True) as pb:
        for i, p in enumerate(files):
            if pb.cancelled:
                return
            pb.update_progress(i, len(files))
            fdoc = None
            try:
                fdoc = app.OpenDocumentFile(p)
                ps = [n for n, q in fam_params(fdoc).items() if thl_eid(q.Id) > 0]
                plan.append((p, set(ps)))
                for n in ps:
                    names[n] = names.get(n, 0) + 1
            except Exception as ex:
                bad.append("%s：打不开（%s）" % (os.path.basename(p), err_text(ex)))
            finally:
                if fdoc is not None:
                    fdoc.Close(False)
    if not names:
        forms.alert("这些族里没有可以替换的参数。\n" + "\n".join(bad[:10]), title=TITLE)
        return
    lab = dict(("%s（%d 个族有）" % (n, c), n) for n, c in names.items())
    pick = forms.SelectFromList.show(sorted(lab, key=natural_key), title="勾选要改名 / 替换的族参数", button_name="下一步", multiselect=True)
    if not pick:
        return
    pairs = ask_pairs([lab[x] for x in pick])
    path = ask_file(app) if pairs else None
    if not path:
        return
    olds = [x for x, _ in pairs]
    rows = [[os.path.relpath(p, src), "、".join(x for x in olds if x in s) or "没有要换的参数，不另存"] for p, s in plan]
    todo = [p for p, s in plan if any(x in s for x in olds)]
    if not ui_preview(TITLE, "将处理 %d 个族，结果按原来的子文件夹另存到：%s\n保存后是当前 Revit 版本的族，低版本 Revit 打不开；目标位置的同名文件不覆盖。" % (len(todo), out),
                      [("族文件", 430), ("要换的参数", 390)], rows, ok_text="执行"):
        return
    done = 0
    with SharedFile(app, path) as sf:
        with forms.ProgressBar(title="正在替换 {value}/{max_value}…", cancellable=True) as pb:
            for i, p in enumerate(todo):
                if pb.cancelled:
                    bad.append("已取消，后面 %d 个没有处理" % (len(todo) - i))
                    break
                pb.update_progress(i, len(todo))
                dst = os.path.join(out, os.path.relpath(p, src))
                fdoc = None
                try:
                    if os.path.exists(dst):
                        raise Exception("目标位置已有同名文件")
                    fdoc = app.OpenDocumentFile(p)
                    swap_in_family(fdoc, pairs, sf)
                    if not os.path.isdir(os.path.dirname(dst)):
                        os.makedirs(os.path.dirname(dst))
                    fdoc.SaveAs(dst)
                    done += 1
                except Exception as ex:
                    bad.append("%s：%s" % (os.path.basename(p), err_text(ex)))
                finally:
                    if fdoc is not None:
                        fdoc.Close(False)
    msg = "处理好 %d 个族，另存在：\n%s" % (done, out)
    if bad:
        msg += "\n\n没成功 %d 个：\n%s" % (len(bad), "\n".join(bad[:15]))
    forms.alert(msg, title=TITLE)


class _LoadOpts(DB.IFamilyLoadOptions):
    """重新载入时保留项目里的类型参数值。"""
    def OnFamilyFound(self, familyInUse, overwriteParameterValues):
        overwriteParameterValues.Value = False
        return True

    def OnSharedFamilyFound(self, sharedFamily, familyInUse, source, overwriteParameterValues):
        source.Value = DB.FamilySource.Family
        overwriteParameterValues.Value = False
        return True


def fam_elems(doc, fam):
    """这个族在项目里的类型 + 实例。"""
    out = []
    for sid in fam.GetFamilySymbolIds():
        out.append(doc.GetElement(sid))
        out += list(DB.FilteredElementCollector(doc).WherePasses(DB.FamilyInstanceFilter(doc, sid)))
    return out


def do_loaded(doc):
    app = doc.Application
    fams = [f for f in DB.FilteredElementCollector(doc).OfClass(DB.Family) if f.IsEditable and not f.IsInPlace]
    lab = dict(("%s：%s" % (f.FamilyCategory.Name if f.FamilyCategory is not None else "其他", f.Name), f) for f in fams)
    pick = forms.SelectFromList.show(sorted(lab, key=natural_key), title="勾选要处理的族", button_name="下一步", multiselect=True)
    if not pick:
        return
    names, bad = {}, []
    with forms.ProgressBar(title="正在读族里的参数 {value}/{max_value}…", cancellable=True) as pb:
        for i, k in enumerate(pick):
            if pb.cancelled:
                return
            pb.update_progress(i, len(pick))
            fdoc = None
            try:
                fdoc = doc.EditFamily(lab[k])
                for n, q in fam_params(fdoc).items():
                    if thl_eid(q.Id) > 0:
                        names[n] = names.get(n, 0) + 1
            except Exception as ex:
                bad.append("%s：%s" % (k, err_text(ex)))
            finally:
                if fdoc is not None:
                    fdoc.Close(False)
    if not names:
        forms.alert("这些族里没有可以替换的参数。\n" + "\n".join(bad[:10]), title=TITLE)
        return
    pl = dict(("%s（%d 个族有）" % (n, c), n) for n, c in names.items())
    got = forms.SelectFromList.show(sorted(pl, key=natural_key), title="勾选要改名 / 替换的族参数", button_name="下一步", multiselect=True)
    if not got:
        return
    pairs = ask_pairs([pl[x] for x in got])
    path = ask_file(app) if pairs else None
    if not path:
        return
    if not ui_preview(TITLE, "将改 %d 个族并重新载入当前项目，类型和实例上原来填的值会搬到新参数。\n每个族是一步，可以用 Ctrl+Z 逐个撤销。" % len(pick),
                      [("旧参数", 260), ("新参数", 260), ("说明", 300)],
                      [[a, b, "%d 个族有" % names.get(a, 0)] for a, b in pairs], ok_text="执行"):
        return
    done, lost = 0, 0
    with SharedFile(app, path) as sf:
        with forms.ProgressBar(title="正在替换 {value}/{max_value}…", cancellable=True) as pb:
            for i, k in enumerate(pick):
                if pb.cancelled:
                    bad.append("已取消，后面 %d 个没有处理" % (len(pick) - i))
                    break
                pb.update_progress(i, len(pick))
                fdoc = None
                tg = DB.TransactionGroup(doc, TITLE)
                try:
                    fam = lab[k]
                    vals = []
                    for e in fam_elems(doc, fam):
                        for a, b in pairs:
                            p = e.LookupParameter(a)
                            v = read_val(p)
                            if v not in (None, "") and not p.IsReadOnly:
                                vals.append((e.Id, b, v))
                    fdoc = doc.EditFamily(fam)
                    if not swap_in_family(fdoc, pairs, sf):
                        continue
                    tg.Start()
                    fdoc.LoadFamily(doc, _LoadOpts())
                    t = DB.Transaction(doc, "写回参数值")
                    t.Start()
                    for eid, b, v in vals:
                        e = doc.GetElement(eid)
                        p = e.LookupParameter(b) if e is not None else None
                        try:
                            if p is None or p.IsReadOnly or not p.Set(v):
                                lost += 1
                        except Exception:
                            lost += 1
                    if t.Commit() != DB.TransactionStatus.Committed:
                        raise Exception("写回参数值时被 Revit 拒绝")
                    tg.Assimilate()
                    done += 1
                except Exception as ex:
                    if tg.HasStarted() and not tg.HasEnded():
                        tg.RollBack()
                    bad.append("%s：%s" % (k, err_text(ex)))
                finally:
                    if fdoc is not None:
                        fdoc.Close(False)
    msg = "处理好 %d 个族。" % done
    if lost:
        msg += "\n有 %d 个值没写回去（只读、由公式算出或在组里），请核对。" % lost
    if bad:
        msg += "\n\n没成功 %d 个：\n%s" % (len(bad), "\n".join(bad[:15]))
    forms.alert(msg, title=TITLE)


def main():
    doc = revit.doc
    if doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行（族文件用「批量处理族文件」，不用先打开）。", title=TITLE)
        return
    a, b, c = "替换项目参数（项目参数对话框里的那些）", "替换已载入族里的参数", "批量处理族文件（.rfa 文件夹，另存）"
    pick = forms.CommandSwitchWindow.show([a, b, c], message="共享参数不能直接改名，这里用新参数替换旧参数并把值搬过去。")
    try:
        if pick == a:
            do_project(doc)
        elif pick == b:
            do_loaded(doc)
        elif pick == c:
            do_files(doc.Application)
    except Exception as ex:
        forms.alert("没有完成：%s" % err_text(ex), title=TITLE)


if __name__ == "__main__":
    main()
