# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "共享参数\n批量添加"
__author__ = "tianheluo"
__doc__ = ("一次给项目加一批共享参数并绑定到多个类别：\n"
           "从共享参数文件里勾选，或按清单（每行「参数名,类型,分组」）新建；选类别、实例/类型、参数分组，先预览再写入。\n"
           "已经有的参数只补上缺的类别，不重复建。整次可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import re as _re

TYPE_ALIASES = {
    "Text": ["text", "文字", "文本", "字符", "字符串", "string"],
    "Length": ["length", "长度", "尺寸"],
    "Area": ["area", "面积"],
    "Volume": ["volume", "体积"],
    "Angle": ["angle", "角度"],
    "Number": ["number", "数字", "数值", "小数", "double"],
    "Integer": ["integer", "int", "整数"],
    "YesNo": ["yesno", "yes/no", "是否", "布尔", "bool", "勾选"],
}
DEFAULT_GROUP = "天河落"


def norm_type(s):
    t = (s or "").strip().lower().replace(" ", "")
    if not t:
        return "Text"
    for k, al in TYPE_ALIASES.items():
        if t == k.lower() or t in al:
            return k
    raise ValueError("参数类型「%s」不认识，可用：文字、长度、面积、体积、角度、数字、整数、是否。" % s)


def parse_param_lines(text):
    """每行「参数名[,类型[,共享参数组]]」，逗号、Tab、竖线都行；# 开头是注释。
    返回 [(名, 类型, 组)]，同名只留第一个；格式不对抛 ValueError（带行号）。"""
    out, seen = [], set()
    for i, raw in enumerate((text or "").splitlines()):
        line = raw.strip()
        if not line or line.startswith("#"):
            continue
        cells = [c.strip() for c in _re.split(r"[,，\t|]", line)]
        name = cells[0]
        if not name:
            raise ValueError("第 %d 行没有参数名。" % (i + 1))
        if _re.search(r'[{}\[\]|;<>?`~:]', name):
            raise ValueError("第 %d 行参数名「%s」里有 Revit 不允许的符号。" % (i + 1, name))
        try:
            typ = norm_type(cells[1] if len(cells) > 1 else "")
        except ValueError as ex:
            raise ValueError("第 %d 行：%s" % (i + 1, ex))
        grp = cells[2] if len(cells) > 2 and cells[2] else DEFAULT_GROUP
        if name in seen:
            continue
        seen.add(name)
        out.append((name, typ, grp))
    return out


def plan_bindings(wanted, existing, cat_names, is_instance):
    """wanted: [参数名]；existing: {参数名: (是实例, set(类别名))}；返回 [(参数名, 动作, 说明)]。
    动作：new 新绑定 / add 追加类别 / skip 不用动 / clash 实例类型不一致（跳过）。"""
    cats = set(cat_names)
    plan = []
    for n in wanted:
        if n not in existing:
            plan.append((n, "new", "新增，绑定到 %d 个类别" % len(cats)))
            continue
        inst, have = existing[n]
        if bool(inst) != bool(is_instance):
            plan.append((n, "clash", "项目里已是%s参数，这次选的是%s参数，跳过" % ("实例" if inst else "类型", "实例" if is_instance else "类型")))
            continue
        miss = cats - set(have)
        if miss:
            plan.append((n, "add", "已有，补 %d 个类别：%s" % (len(miss), "、".join(sorted(miss)))))
        else:
            plan.append((n, "skip", "已有，类别都绑过了"))
    return plan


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
# @include _shared/ui_kit.py

TITLE = "共享参数批量添加"
GROUPS = [("Data", "数据"), ("IdentityData", "标识数据"), ("Text", "文字"), ("General", "常规"),
          ("Constraints", "限制条件"), ("Geometry", "尺寸标注"), ("Construction", "构造"), ("Materials", "材质和装饰")]
OWN_FILE = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData),
                        "Tianheluo", "天河落共享参数.txt")


def existing_bindings(doc):
    out = {}
    it = doc.ParameterBindings.ForwardIterator()
    it.Reset()
    while it.MoveNext():
        d = it.Key
        b = it.Current
        cats = set()
        try:
            for c in b.Categories:
                cats.add(c.Name)
        except Exception:
            pass
        out[d.Name] = (isinstance(b, DB.InstanceBinding), cats, d, b)
    return out


def bindable_categories(doc):
    out = {}
    for c in doc.Settings.Categories:
        try:
            if c.AllowsBoundParameters and c.CategoryType in (DB.CategoryType.Model, DB.CategoryType.Annotation):
                out[c.Name] = c
        except Exception:
            pass
    return out


def open_def_file(app, path):
    """临时把共享参数文件切到 path 打开，返回 (DefinitionFile, 原来的路径)。"""
    old = app.SharedParametersFilename
    if path and path != old:
        if not os.path.exists(path):
            d = os.path.dirname(path)
            if d and not os.path.isdir(d):
                os.makedirs(d)
            io.open(path, 'w', encoding='utf-16').close()
        app.SharedParametersFilename = path
    return app.OpenSharedParameterFile(), old


def find_def(dfile, name):
    for g in dfile.Groups:
        for d in g.Definitions:
            if d.Name == name:
                return d
    return None


def from_file(app):
    cur = app.SharedParametersFilename or ""
    opts = []
    if cur and os.path.exists(cur):
        opts.append("用当前的共享参数文件：%s" % cur)
    opts.append("另选一个共享参数文件（.txt）")
    pick = forms.CommandSwitchWindow.show(opts, message="从哪个共享参数文件里选？")
    if not pick:
        return None, None
    path = cur if pick.startswith("用当前") else forms.pick_file(file_ext="txt", title="选共享参数文件")
    if not path:
        return None, None
    dfile, old = open_def_file(app, path)
    if dfile is None:
        app.SharedParametersFilename = old
        forms.alert("打不开这个共享参数文件：%s" % path, title=TITLE)
        return None, None
    items = []
    for g in dfile.Groups:
        for d in g.Definitions:
            items.append(("%s / %s（%s）" % (g.Name, d.Name, thl_spec_name(d) or "?"), d))
    if not items:
        app.SharedParametersFilename = old
        forms.alert("这个共享参数文件里还没有参数。", title=TITLE)
        return None, None
    items.sort(key=lambda t: natural_key(t[0]))
    picked = forms.SelectFromList.show([a for a, _ in items], title="勾选要加进项目的参数", button_name="下一步", multiselect=True)
    if not picked:
        app.SharedParametersFilename = old
        return None, None
    m = dict(items)
    return [m[x] for x in picked], old


def from_list(app):
    pick = forms.CommandSwitchWindow.show(["从文本文件读清单（.txt / .csv）", "直接输入（用分号隔开多个）"],
                                          message="清单格式：每个参数一行「参数名,类型,共享参数组」，类型可写 文字/长度/面积/体积/角度/数字/整数/是否，后两项可省略（默认 文字、天河落）。")
    if not pick:
        return None, None
    if pick.startswith("从文本"):
        p = forms.pick_file(file_ext="", title="选参数清单文件")
        if not p:
            return None, None
        text = None
        for enc in ("utf-8-sig", "gbk", "utf-16"):
            try:
                with io.open(p, 'r', encoding=enc) as f:
                    text = f.read()
                break
            except Exception:
                continue
        if text is None:
            forms.alert("读不出这个文件。", title=TITLE)
            return None, None
    else:
        s = forms.ask_for_string(default="井号,文字,井;井深,长度,井;是否报审,是否", prompt="参数清单（分号隔开）：", title=TITLE)
        if not s:
            return None, None
        text = s.replace(";", "\n").replace("；", "\n")
    try:
        rows = parse_param_lines(text)
    except ValueError as ex:
        forms.alert("%s" % ex, title=TITLE)
        return None, None
    if not rows:
        forms.alert("清单是空的。", title=TITLE)
        return None, None
    cur = app.SharedParametersFilename or ""
    if cur and os.path.exists(cur):
        where = forms.CommandSwitchWindow.show(["写进当前共享参数文件：%s" % cur, "写进天河落自己的共享参数文件（不动你的文件）"],
                                               message="新建的参数定义要存在哪个共享参数文件里？")
        if not where:
            return None, None
        path = cur if where.startswith("写进当前") else OWN_FILE
    else:
        path = OWN_FILE
    dfile, old = open_def_file(app, path)
    if dfile is None:
        app.SharedParametersFilename = old
        forms.alert("打不开共享参数文件：%s" % path, title=TITLE)
        return None, None
    defs = []
    for name, typ, grp in rows:
        d = find_def(dfile, name)
        if d is None:
            g = dfile.Groups.get_Item(grp) or dfile.Groups.Create(grp)
            opt = DB.ExternalDefinitionCreationOptions(name, thl_spec(typ))
            d = g.Definitions.Create(opt)
        defs.append(d)
    return defs, old


def main():
    doc = revit.doc
    app = doc.Application
    if doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行（族里的参数请用族类型对话框添加）。", title=TITLE)
        return
    src = forms.CommandSwitchWindow.show(["从共享参数文件里勾选", "按清单新建（参数名,类型,组）"], message="参数从哪来？")
    if not src:
        return
    try:
        defs, old_path = from_file(app) if src.startswith("从共享") else from_list(app)
    except Exception as ex:
        forms.alert("读取 / 新建参数定义失败：%s" % ex, title=TITLE)
        return
    if not defs:
        return
    try:
        cats = bindable_categories(doc)
        picked = forms.SelectFromList.show(sorted(cats, key=natural_key), title="绑定到哪些类别（可多选）", button_name="下一步", multiselect=True)
        if not picked:
            return
        kind = forms.CommandSwitchWindow.show(["实例参数（每个构件各填各的）", "类型参数（同一类型共用）"], message="参数加成实例还是类型？")
        if not kind:
            return
        is_inst = kind.startswith("实例")
        gname = forms.CommandSwitchWindow.show(["%s（%s）" % (t, k) for k, t in GROUPS], message="放在属性面板的哪个分组里？")
        if not gname:
            return
        gkey = gname.split("（")[-1].rstrip("）")
        exist = existing_bindings(doc)
        plan = plan_bindings([d.Name for d in defs], dict((k, (v[0], v[1])) for k, v in exist.items()), picked, is_inst)
        acts = {"new": "新增", "add": "补类别", "skip": "不动", "clash": "跳过"}
        rows = [[n, acts[a], why] for n, a, why in plan]
        intro = "共 %d 个参数，%s参数，分组「%s」，类别：%s。\n确认后一次写入，可以 Ctrl+Z 撤销。" % (
            len(defs), "实例" if is_inst else "类型", gname.split("（")[0], "、".join(picked[:12]) + ("…" if len(picked) > 12 else ""))
        if not ui_preview(TITLE, intro, [("参数", 200), ("动作", 80), ("说明", 520)], rows, ok_text="写入"):
            return
        catset = app.Create.NewCategorySet()
        for n in picked:
            catset.Insert(cats[n])
        byname = dict((d.Name, d) for d in defs)
        done, bad = 0, []
        with revit.Transaction(TITLE, doc=doc):
            for n, a, _ in plan:
                try:
                    if a == "new":
                        b = app.Create.NewInstanceBinding(catset) if is_inst else app.Create.NewTypeBinding(catset)
                        if thl_bind(doc, byname[n], b, gkey):
                            done += 1
                        else:
                            bad.append(n + "（同名的项目参数已存在？）")
                    elif a == "add":
                        _, _, d0, b0 = exist[n]
                        for c in picked:
                            b0.Categories.Insert(cats[c])
                        if doc.ParameterBindings.ReInsert(d0, b0, thl_group(gkey)):
                            done += 1
                        else:
                            bad.append(n)
                except Exception as ex:
                    bad.append("%s（%s）" % (n, ex))
        msg = "已写入 %d 个参数。" % done
        if bad:
            msg += "\n没写进去 %d 个：\n%s" % (len(bad), "\n".join(bad[:15]))
        forms.alert(msg, title=TITLE)
    finally:
        if old_path is not None and app.SharedParametersFilename != old_path:
            try:
                app.SharedParametersFilename = old_path
            except Exception:
                pass


if __name__ == "__main__":
    main()
