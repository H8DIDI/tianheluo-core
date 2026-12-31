# -*- coding: utf-8 -*-
__title__  = u"视图管理"
__author__ = "Sendit"
__doc__    = u"""视图管理

视图列在一张表里：按类型、名称、样板筛选，直接改名，批量套样板、设比例 / 详细程度 / 专业、
查找替换，打开视图，找出没上图纸的视图，删除。
「视图样板」里可以改样板的名称和比例、控制哪些参数和类别、删掉没人用的样板、导出 / 导入 JSON。"""

from pyrevit import revit, DB, forms, script

from System.Collections.ObjectModel import ObservableCollection
from System.Collections.Generic import List

from sendit import safe
from sendit import theme, dialogs, views, bulk, prefs
from sendit import multicheck
from sendit.compat import eidv
from sendit.bindable import Notifiable

doc    = revit.doc
uidoc  = revit.uidoc
logger = script.get_logger()

# set by "Open in Revit"; activated after the modal window closes
PENDING_OPEN = {"view": None}

ALL_TYPES = u"全部类型"
DEFAULTS = {"type": ALL_TYPES, "unplaced_only": False, "scale": 100, "confirm_delete": True,
            "width": 0, "height": 0}
CFG = prefs.load("view-manager", DEFAULTS)


# ---------------------------------------------------------------------------
# Row models
# ---------------------------------------------------------------------------
class ViewRow(Notifiable):
    def __init__(self, view, sheet_map):
        Notifiable.__init__(self)
        self.view = view
        self._selected = False
        self._name = views._safe_name(view)
        self.Type = views.type_label(view)
        self.Scale = views.scale_of(view)
        self.Detail = views.label(views.DETAIL_LABELS, views.detail_of(view))
        self.Discipline = views.label(views.DISCIPLINE_LABELS, views.discipline_of(view))
        self.Template = views.template_name(doc, view)
        self.OnSheet = sheet_map.get(eidv(view.Id), u"")

    def is_dirty(self):
        return self._name != views._safe_name(self.view)

    @property
    def Selected(self):
        return self._selected

    @Selected.setter
    def Selected(self, v):
        self._selected = bool(v); self._notify("Selected")

    @property
    def Name(self):
        return self._name

    @Name.setter
    def Name(self, v):
        self._name = v; self._notify("Name")


class TemplateRow(Notifiable):
    def __init__(self, template, usage):
        Notifiable.__init__(self)
        self.template = template
        self._selected = False
        self._name = views._safe_name(template)
        self._scale = views.scale_of(template)
        self.Type = views.type_label(template)
        self.Used = usage.get(eidv(template.Id), 0)

    def is_dirty(self):
        return (self._name != views._safe_name(self.template)
                or _text_differs(self._scale, views.scale_of(self.template)))

    @property
    def Selected(self):
        return self._selected

    @Selected.setter
    def Selected(self, v):
        self._selected = bool(v); self._notify("Selected")

    @property
    def Name(self):
        return self._name

    @Name.setter
    def Name(self, v):
        self._name = v; self._notify("Name")

    @property
    def Scale(self):
        return self._scale

    @Scale.setter
    def Scale(self, v):
        self._scale = v; self._notify("Scale")


# ---------------------------------------------------------------------------
# Shared rename helper (two-pass temp names avoid mid-batch clashes)
# ---------------------------------------------------------------------------
def apply_renames(rows, label):
    """Write the staged names of `rows` (objects with .Name, .is_dirty() and
    .view or .template) to Revit.

    Pass 1 gives every changed element a temp name and pass 2 its real name,
    so names can swap without clashing. If pass 2 is refused, the element is
    put back to its original name so no temp name is left in the model.
    Returns one message per name that was NOT written (empty list = all ok)."""
    changes = [r for r in rows if r.is_dirty()]
    if not changes:
        return []
    errors = []
    originals, moved = [], []
    with revit.Transaction(u"视图管理：" + label):
        for i, r in enumerate(changes):
            originals.append(views._safe_name(_elem_of(r)))
            try:
                _set_elem_name(r, u"~SENDIT_TMP~{0}".format(i))
                moved.append(True)
            except Exception:
                moved.append(False)
        for i, r in enumerate(changes):
            try:
                _set_elem_name(r, r.Name)
            except Exception as ex:
                errors.append(_rename_error(originals[i], r.Name, ex))
                if moved[i]:
                    try:
                        _set_elem_name(r, originals[i])
                    except Exception:
                        errors.append(u"「{0}」的原名没能改回来，Revit 里可能显示成 ~SENDIT_TMP~ 开头的临时名。"
                                      .format(originals[i]))
    return errors


def _elem_of(row):
    return getattr(row, "view", None) or getattr(row, "template", None)


def _set_elem_name(row, name):
    _elem_of(row).Name = name


def _rename_error(old, new, ex):
    if not u"{0}".format(new).strip():
        why = u"新名称是空的"
    else:
        why = u"可能和别的视图重名，或含有 Revit 不允许的字符"
    return u"「{0}」没能改成「{1}」：{2}。\n      Revit 原话：{3}".format(
        old, new, why, ex)


def _text_differs(staged, current):
    """True when a staged grid value (typed text) differs from the model value."""
    return u"{0}".format(staged).strip() != u"{0}".format(current).strip()


def _list_lines(items, limit=8):
    """The first `limit` items, one per line, plus an 'and N more' tail."""
    lines = [u"{0}".format(i) for i in items[:limit]]
    if len(items) > limit:
        lines.append(u"… 另有 {0} 项".format(len(items) - limit))
    return u"\n".join(lines)


def _commit_grid(grid):
    """Commit a cell that is still being typed in, so its text gets staged."""
    try:
        grid.CommitEdit()
    except Exception:
        pass


# ---------------------------------------------------------------------------
# Template power-editor window
# ---------------------------------------------------------------------------
TEMPLATES_XAML = """
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="视图样板" Height="580" Width="780"
        MinHeight="360" MinWidth="600"
        WindowStartupLocation="CenterOwner"
        UseLayoutRounding="True" TextOptions.TextFormattingMode="Display">
  <DockPanel Margin="10">
    <WrapPanel DockPanel.Dock="Top" Margin="0,0,0,8">
      <Button x:Name="t_apply" Content="应用修改" Margin="0,0,6,4"
              Style="{DynamicResource AccentButton}" IsEnabled="False"
              ToolTip="把改过的样板名称和比例写进模型"/>
      <Border Width="1" Height="22" Background="{DynamicResource Border}" Margin="4,3,10,7"/>
      <Button x:Name="t_includes" Content="控制哪些参数" Margin="0,0,6,4"
              ToolTip="先点选一个样板，再勾它控制的参数"/>
      <Button x:Name="t_cats" Content="显示哪些类别" Margin="0,0,6,4"
              ToolTip="先点选一个样板，再勾它显示的类别"/>
      <Border Width="1" Height="22" Background="{DynamicResource Border}" Margin="4,3,10,7"/>
      <Button x:Name="t_export" Content="导出" Margin="0,0,6,4"
              ToolTip="把勾选的样板（不勾就是全部）导出成 JSON"/>
      <Button x:Name="t_import" Content="导入" Margin="0,0,6,4"
              ToolTip="按样板名称套用 JSON 里的设置"/>
      <Border Width="1" Height="22" Background="{DynamicResource Border}" Margin="4,3,10,7"/>
      <Button x:Name="t_unused" Content="勾选没人用的" Margin="0,0,6,4"
              ToolTip="勾上所有没有视图在用的样板"/>
      <Button x:Name="t_del" Content="删除" Margin="0,0,6,4" Style="{DynamicResource WarnButton}"
              ToolTip="删除勾选的样板"/>
    </WrapPanel>
    <DockPanel DockPanel.Dock="Bottom" Margin="0,8,0,0">
      <Button x:Name="t_close" Content="关闭" Width="80" DockPanel.Dock="Right"/>
      <TextBlock x:Name="t_status" VerticalAlignment="Center"
                 Foreground="{DynamicResource FgMuted}"/>
    </DockPanel>
    <DataGrid x:Name="t_grid" AutoGenerateColumns="False" SelectionMode="Extended">
      <DataGrid.Columns>
        <DataGridTemplateColumn Width="34">
          <DataGridTemplateColumn.CellTemplate>
            <DataTemplate>
              <CheckBox IsChecked="{Binding Selected, Mode=TwoWay,
                        UpdateSourceTrigger=PropertyChanged}"
                        HorizontalAlignment="Center" VerticalAlignment="Center"/>
            </DataTemplate>
          </DataGridTemplateColumn.CellTemplate>
        </DataGridTemplateColumn>
        <DataGridTextColumn Header="样板名称" Binding="{Binding Name}" Width="*"/>
        <DataGridTextColumn Header="类型" Binding="{Binding Type}" Width="150" IsReadOnly="True"/>
        <DataGridTextColumn Header="比例 1:" Binding="{Binding Scale}" Width="70"/>
        <DataGridTextColumn Header="使用视图数" Binding="{Binding Used}" Width="64" IsReadOnly="True"/>
      </DataGrid.Columns>
    </DataGrid>
  </DockPanel>
</Window>
"""


class TemplateEditor(forms.WPFWindow):
    def __init__(self, xaml, owner):
        forms.WPFWindow.__init__(self, xaml, literal_string=True)
        theme.style_window(self)
        if owner is not None:
            self.Owner = owner
        self.rows = []
        self.reload()
        multicheck.attach(self.t_grid)
        self.t_apply.Click += self.on_apply
        self.t_includes.Click += self.on_includes
        self.t_cats.Click += self.on_categories
        self.t_export.Click += self.on_export
        self.t_import.Click += self.on_import
        self.t_unused.Click += self.on_tick_unused
        self.t_del.Click += self.on_delete
        self.t_close.Click += lambda s, a: self.Close()
        self.Closing += self.on_closing

    def reload(self, keep_staged=True):
        # staged (not yet applied) edits survive a reload unless the caller drops them
        staged = {}
        if keep_staged:
            staged = dict((eidv(r.template.Id), (r.Name, r.Scale))
                          for r in self.rows if r.is_dirty())
        usage = views.template_usage(doc)
        self.rows = [TemplateRow(t, usage) for t in views.collect_templates(doc)]
        for r in self.rows:
            key = eidv(r.template.Id)
            if key in staged:
                r.Name, r.Scale = staged[key]
            r.add_PropertyChanged(self.on_row_changed)
        coll = ObservableCollection[object]()
        for r in self.rows:
            coll.Add(r)
        self.t_grid.ItemsSource = coll
        self.refresh_status()

    def on_row_changed(self, sender, args):
        self.refresh_status()

    def on_closing(self, sender, args):
        _commit_grid(self.t_grid)
        staged = len([r for r in self.rows if r.is_dirty()])
        if staged and not dialogs.confirm(
                u"关闭", u"有 {0} 项修改还没写进模型，关掉就丢了。".format(staged),
                owner=self, ok_label=u"不要了", cancel_label=u"继续编辑"):
            args.Cancel = True

    def refresh_status(self):
        ticked = len([r for r in self.rows if r.Selected])
        staged = len([r for r in self.rows if r.is_dirty()])
        self.t_apply.IsEnabled = staged > 0
        self.t_status.Text = u"共 {0} 个样板　已勾选 {1}{2}".format(
            len(self.rows), ticked,
            u"　{0} 项待写入".format(staged) if staged else u"")

    def checked(self):
        return [r for r in self.rows if r.Selected]

    def selected_single(self):
        sel = self.t_grid.SelectedItem
        if sel is None:
            dialogs.message(u"视图样板", u"请先在表格里点一行样板。", owner=self)
        return sel

    def on_apply(self, sender, args):
        _commit_grid(self.t_grid)
        errors = apply_renames(self.rows, u"改样板名称")
        errors += self._apply_scales()
        self.reload()   # failed edits stay staged, so they can be fixed and applied again
        if errors:
            dialogs.message(u"应用修改",
                            u"{0} 项没写进去（仍留在表格里，改对后再应用）：\n\n{1}"
                            .format(len(errors), _list_lines(errors, 10)),
                            owner=self)

    def _apply_scales(self):
        errors = []
        with revit.Transaction(u"视图管理：改样板比例"):
            for r in self.rows:
                if not _text_differs(r.Scale, views.scale_of(r.template)):
                    continue
                try:
                    value = int(u"{0}".format(r.Scale).strip())
                except ValueError:
                    errors.append(u"「{0}」：比例「{1}」要填整数，例如 100。"
                                  .format(r.Name, r.Scale))
                    continue
                try:
                    r.template.Scale = value
                except Exception as ex:
                    errors.append(u"「{0}」：比例没改成：{1}".format(r.Name, ex))
        return errors

    def on_includes(self, sender, args):
        row = self.selected_single()
        if row is None:
            return
        t = row.template
        ids = list(t.GetTemplateParameterIds())
        labels, label_to_id = [], {}
        for eid in ids:
            lbl = views.display_label(doc, eid)
            base, n = lbl, 2
            while lbl in label_to_id:
                lbl = u"{0} ({1})".format(base, n); n += 1
            labels.append(lbl)
            label_to_id[lbl] = eid
        controlled = views.controlled_param_ids(t)
        pre = [lbl for lbl in labels if eidv(label_to_id[lbl]) in controlled]
        picked = dialogs.pick_checks(
            u"控制哪些参数：{0}".format(row.Name), sorted(labels),
            checked=pre, owner=self,
            message=u"打勾的参数由这个样板控制。")
        if picked is None:
            return
        picked_ids = set(eidv(label_to_id[lbl]) for lbl in picked)
        non_controlled = List[DB.ElementId](
            [label_to_id[lbl] for lbl in labels
             if eidv(label_to_id[lbl]) not in picked_ids])
        try:
            with revit.Transaction(u"视图管理：样板控制参数"):
                t.SetNonControlledTemplateParameterIds(non_controlled)
            self.t_status.Text = u"「{0}」现在控制 {1} 个参数。".format(row.Name, len(picked))
        except Exception as ex:
            dialogs.message(u"控制哪些参数",
                            u"「{0}」没改成：\n{1}".format(row.Name, ex),
                            owner=self)

    def on_categories(self, sender, args):
        row = self.selected_single()
        if row is None:
            return
        t = row.template
        vis = views.category_visibility(doc, t)
        names = sorted(vis.keys())
        shown = [n for n in names if not vis[n]]   # ticked = visible
        picked = dialogs.pick_checks(
            u"显示哪些类别：{0}".format(row.Name), names,
            checked=shown, owner=self,
            message=u"打勾的类别显示，不打勾的隐藏。")
        if picked is None:
            return
        picked_set = set(picked)
        cats = views.model_categories(doc)
        failed = []
        with revit.Transaction(u"视图管理：样板类别"):
            for name in names:
                cat = cats.get(name)
                if cat is None:
                    continue
                want_hidden = name not in picked_set
                try:
                    if t.GetCategoryHidden(cat.Id) != want_hidden:
                        t.SetCategoryHidden(cat.Id, want_hidden)
                except Exception:
                    failed.append(name)
        if failed:
            dialogs.message(u"显示哪些类别",
                            u"「{0}」已更新，有 {1} 个类别没改成：\n{2}".format(
                                row.Name, len(failed), _list_lines(failed, 10)), owner=self)
        else:
            self.t_status.Text = u"已更新「{0}」的类别显示。".format(row.Name)

    def on_export(self, sender, args):
        ticked = self.checked()
        targets = [r.template for r in ticked] or [r.template for r in self.rows]
        if not targets:
            dialogs.message(u"导出", u"没有可导出的样板。", owner=self)
            return
        path = forms.save_file(file_ext="json")
        if not path:
            return
        try:
            payload = views.export_templates(doc, targets)
            views.write_json(path, payload)
        except Exception as ex:
            dialogs.message(u"导出", u"文件写不进去：\n{0}".format(ex), owner=self)
            return
        if ticked:
            head = u"已导出勾选的 {0} 个样板到：".format(len(targets))
        else:
            head = u"没有勾选，已把全部 {0} 个样板导出到：".format(len(targets))
        dialogs.message(u"导出", u"{0}\n{1}".format(head, path), owner=self)

    def on_import(self, sender, args):
        path = forms.pick_file(file_ext="json")
        if not path:
            return
        try:
            payload = views.read_json(path)
            incoming = payload.get("sendit_templates", [])
        except Exception as ex:
            dialogs.message(u"导入", u"读不了这个文件：\n{0}".format(ex), owner=self)
            return
        if not incoming:
            dialogs.message(u"导入", u"这个文件里没有导出过的视图样板。", owner=self)
            return
        staged = len([r for r in self.rows if r.is_dirty()])
        if staged and not dialogs.confirm(
                u"导入", u"表格里还有 {0} 项修改没写进模型，导入后会丢掉。".format(staged),
                owner=self, ok_label=u"继续导入"):
            return

        by_name = dict((views._safe_name(r.template), r.template) for r in self.rows)
        target_index = self._build_param_index()
        target_cat_names = set(views.model_categories(doc).keys())

        reports, applied, skipped, problems = [], 0, [], []
        with revit.Transaction(u"视图管理：导入样板"):
            for spec in incoming:
                name = spec.get("name", "")
                target = by_name.get(name)
                if target is None:
                    skipped.append(name)
                    continue
                matched, unmatched = views.match_controlled(
                    spec.get("controlled", []), target_index)
                appliable, missing = views.match_categories(
                    spec.get("categories", {}), target_cat_names)
                for problem in self._apply_to_template(target, spec, matched, appliable):
                    problems.append(u"「{0}」：{1}".format(name, problem))
                applied += 1
                reports.append(views.merge_report(
                    name, matched, unmatched, appliable, missing))
        self.reload(keep_staged=False)   # the import wrote the model values

        msg = u"已套用 {0} 个样板。".format(applied)
        if reports:
            msg += u"\n\n" + u"\n".join(reports)
        if problems:
            msg += u"\n\n有 {0} 项设置没套上：\n{1}".format(len(problems), _list_lines(problems, 10))
        if skipped:
            msg += (u"\n\n本模型里没有同名样板，跳过：\n" + u"，".join(skipped)
                    + u"\n\n先建好同名样板，再导入一次。")
        dialogs.message(u"导入结果", msg, owner=self)

    def _build_param_index(self):
        """{'builtins': set(neg ids), 'by_name': {name: id_int}} for matching."""
        builtins, by_name = set(), {}
        for r in self.rows:
            try:
                for eid in r.template.GetTemplateParameterIds():
                    if eidv(eid) < 0:
                        builtins.add(eidv(eid))
                    else:
                        by_name[views.param_label(doc, eid)] = eidv(eid)
            except Exception:
                pass
        return {"builtins": builtins, "by_name": by_name}

    def _apply_to_template(self, target, spec, matched_param_ids, categories):
        """Apply one imported spec to a template. Returns the settings that
        could not be set (empty list = everything applied)."""
        problems = []
        # scale
        if spec.get("scale"):
            try:
                target.Scale = int(spec["scale"])
            except Exception:
                problems.append(u"比例「{0}」没设上".format(spec["scale"]))
        # controlled-parameter set
        try:
            all_ids = list(target.GetTemplateParameterIds())
            keep = set(matched_param_ids)
            non_controlled = List[DB.ElementId](
                [eid for eid in all_ids if eidv(eid) not in keep])
            target.SetNonControlledTemplateParameterIds(non_controlled)
        except Exception as ex:
            problems.append(u"控制参数没设上：{0}".format(ex))
        # category visibility
        cats = views.model_categories(doc)
        failed_cats = []
        for cname, hidden in categories.items():
            cat = cats.get(cname)
            if cat is None:
                continue
            try:
                if target.GetCategoryHidden(cat.Id) != bool(hidden):
                    target.SetCategoryHidden(cat.Id, bool(hidden))
            except Exception:
                failed_cats.append(cname)
        if failed_cats:
            problems.append(u"这些类别没设上：{0}".format(
                u"，".join(sorted(failed_cats)[:10])))
        return problems

    def on_tick_unused(self, sender, args):
        for r in self.rows:
            r.Selected = (r.Used == 0)

    def on_delete(self, sender, args):
        _commit_grid(self.t_grid)
        rows = self.checked()
        if not rows:
            dialogs.message(u"删除", u"先勾选要删除的样板。", owner=self)
            return
        in_use = [r for r in rows if r.Used > 0]
        warn = ""
        if in_use:
            warn = u"\n\n其中 {0} 个正在使用，{1} 个视图会变成没有样板。".format(
                len(in_use), sum(r.Used for r in in_use))
        if not dialogs.confirm(u"删除样板",
                               u"删除 {0} 个样板？（Ctrl+Z 可撤销）{1}".format(len(rows), warn),
                               owner=self, ok_label=u"删除"):
            return
        failed, deleted = [], 0
        with revit.Transaction(u"视图管理：删除样板"):
            for r in rows:
                try:
                    doc.Delete(r.template.Id)
                    deleted += 1
                except Exception as ex:
                    logger.error("delete template %s: %s", r.Name, ex)
                    failed.append(u"「{0}」：{1}".format(r.Name, ex))
        self.reload()
        if failed:
            dialogs.message(u"删除样板",
                            u"已删除 {0} / {1} 个。\n\n没删掉：\n{2}"
                            .format(deleted, len(rows), _list_lines(failed, 10)),
                            owner=self)


# ---------------------------------------------------------------------------
# Main view manager window
# ---------------------------------------------------------------------------
# ---------------------------------------------------------------------------
# 「怎么用」动画
# ---------------------------------------------------------------------------
def _clip_tick(s, t, button):
    for i in range(3):
        s.Row(i, u"楼层平面 %dF" % (i + 1), t > 0.3 and i < 2, False)
    s.Button(button, 180, 92, 86, t > 0.7)
    s.Mouse(t, 0.0, 150, 110, 0.25, 32, 22, 0.45, 32, 46, 0.68, 222, 104)
    s.Click(t, 0.28, 32, 22)
    s.Click(t, 0.48, 32, 46)
    s.Click(t, 0.7, 222, 104)
    if t > 0.8:
        s.Done(t)


def show_help():
    from sendit import look
    look.lk_howto_form(u"视图管理", [
        look.lk_clip(u"批量套样板", u"打勾选视图，点「套样板」，挑一个样板。",
                     lambda s, t: _clip_tick(s, t, u"套样板")),
        look.lk_clip(u"批量改比例", u"打勾选视图，点「设比例」，填数字。",
                     lambda s, t: _clip_tick(s, t, u"设比例")),
        look.lk_clip(u"清理没上图的视图", u"点「勾选未上图的」，看一眼清单，再点「删除」。",
                     lambda s, t: _clip_tick(s, t, u"删除"))]).ShowDialog()


XAML = """
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="视图管理" Height="700" Width="1100"
        MinHeight="500" MinWidth="940"
        WindowStartupLocation="CenterScreen"
        UseLayoutRounding="True" TextOptions.TextFormattingMode="Display">
  <DockPanel Margin="10">

    <WrapPanel DockPanel.Dock="Top" Margin="0,0,0,8">
      <Button x:Name="apply_btn" Content="应用改名" Margin="0,0,6,4"
              Style="{DynamicResource AccentButton}" IsEnabled="False"
              ToolTip="把表格里改过的视图名称写进模型（Ctrl+Z 可撤销）"/>
      <Border Width="1" Height="22" Background="{DynamicResource Border}" Margin="4,3,10,7"/>
      <Button x:Name="tmpl_btn" Content="套样板" Margin="0,0,6,4" ToolTip="给勾选的视图套用或取消视图样板"/>
      <Button x:Name="scale_btn" Content="设比例" Margin="0,0,6,4" ToolTip="批量设置勾选视图的比例"/>
      <Button x:Name="detail_btn" Content="详细程度" Margin="0,0,6,4" ToolTip="批量设置粗略 / 中等 / 精细"/>
      <Button x:Name="disc_btn" Content="专业" Margin="0,0,6,4" ToolTip="批量设置视图专业"/>
      <Button x:Name="frep_btn" Content="查找替换" Margin="0,0,6,4" ToolTip="批量替换视图名称里的字，先改在表格里"/>
      <Border Width="1" Height="22" Background="{DynamicResource Border}" Margin="4,3,10,7"/>
      <Button x:Name="open_btn" Content="打开视图" Margin="0,0,6,4" ToolTip="关掉本窗口，打开选中行的视图"/>
      <Button x:Name="templates_btn" Content="视图样板" Margin="0,0,6,4" ToolTip="管理视图样板：改名、比例、控制项、导入导出"/>
      <Button x:Name="unplaced_btn" Content="勾选未上图的" Margin="0,0,6,4" ToolTip="勾上所有没放到图纸上的视图（清理用）"/>
      <Button x:Name="del_btn" Content="删除" Margin="0,0,6,4" Style="{DynamicResource WarnButton}" ToolTip="删除勾选的视图"/>
      <Button x:Name="help_btn" Content="怎么用" Margin="0,0,6,4" ToolTip="看动画演示"/>
      <Button x:Name="set_btn" Content="设置" Margin="0,0,6,4" ToolTip="删除前确认、默认比例"/>
    </WrapPanel>

    <TextBlock DockPanel.Dock="Top" Margin="0,0,0,8" TextWrapping="Wrap"
               Foreground="{DynamicResource FgMuted}"
               Text="怎么用：① 用下面的查找和类型缩小范围，打勾选视图；② 点上面的按钮。改名可以在表格里双击直接改，改完点蓝色的「应用改名」。"/>

    <DockPanel DockPanel.Dock="Top" Margin="0,0,0,8">
      <CheckBox x:Name="select_all" Content="全选（当前列出的）"
                DockPanel.Dock="Right" Margin="12,0,0,0"/>
      <TextBlock Text="查找：" VerticalAlignment="Center" Margin="0,0,6,0"/>
      <TextBox x:Name="search_box" Width="240" ToolTip="按视图名称、类型、样板查找"/>
      <ComboBox x:Name="type_box" Width="150" Margin="10,0,0,0" ToolTip="只看某一类视图"/>
      <CheckBox x:Name="unplaced_only" Content="只看未上图的" Margin="12,0,0,0" HorizontalAlignment="Left"/>
    </DockPanel>

    <Border DockPanel.Dock="Bottom" BorderBrush="{DynamicResource Border}"
            BorderThickness="0,1,0,0" Padding="0,7,0,0" Margin="0,8,0,0">
      <DockPanel>
        <TextBlock x:Name="staged_note" DockPanel.Dock="Right" Foreground="{DynamicResource FgMuted}"/>
        <TextBlock x:Name="status" Foreground="{DynamicResource FgMuted}" TextWrapping="Wrap"/>
      </DockPanel>
    </Border>

    <DataGrid x:Name="views_grid" AutoGenerateColumns="False"
              SelectionMode="Extended">
      <DataGrid.Columns>
        <DataGridTemplateColumn Width="34">
          <DataGridTemplateColumn.CellTemplate>
            <DataTemplate>
              <CheckBox IsChecked="{Binding Selected, Mode=TwoWay,
                        UpdateSourceTrigger=PropertyChanged}"
                        HorizontalAlignment="Center" VerticalAlignment="Center"/>
            </DataTemplate>
          </DataGridTemplateColumn.CellTemplate>
        </DataGridTemplateColumn>
        <DataGridTextColumn Header="视图名称" Binding="{Binding Name}" Width="*"/>
        <DataGridTextColumn Header="类型" Binding="{Binding Type}" Width="120" IsReadOnly="True"/>
        <DataGridTextColumn Header="比例 1:" Binding="{Binding Scale}" Width="64" IsReadOnly="True"/>
        <DataGridTextColumn Header="详细程度" Binding="{Binding Detail}" Width="72" IsReadOnly="True"/>
        <DataGridTextColumn Header="专业" Binding="{Binding Discipline}" Width="92" IsReadOnly="True"/>
        <DataGridTextColumn Header="视图样板" Binding="{Binding Template}" Width="160" IsReadOnly="True"/>
        <DataGridTextColumn Header="所在图纸" Binding="{Binding OnSheet}" Width="80" IsReadOnly="True"/>
      </DataGrid.Columns>
    </DataGrid>
  </DockPanel>
</Window>
"""


class ViewManagerWindow(forms.WPFWindow):
    def __init__(self, xaml):
        forms.WPFWindow.__init__(self, xaml, literal_string=True)
        theme.style_window(self)
        prefs.keep_size(self, CFG)
        self.all_rows = []
        self.loaded = False
        self.filling_types = False
        self.note = u""
        self.status.Text = u"正在读视图…"
        self.ContentRendered += self.on_first_show
        self.unplaced_only.IsChecked = CFG["unplaced_only"]
        self.unplaced_only.Click += lambda s, a: self.apply_filter()
        self.type_box.SelectionChanged += self.on_type_changed
        multicheck.attach(self.views_grid)
        self.set_btn.Click += self.on_settings
        self.help_btn.Click += lambda s, a: show_help()
        self.search_box.TextChanged += lambda s, a: self.apply_filter()
        self.select_all.Click += self.on_select_all
        self.apply_btn.Click += self.on_apply
        self.tmpl_btn.Click += self.on_apply_template
        self.scale_btn.Click += self.on_set_scale
        self.detail_btn.Click += self.on_set_detail
        self.disc_btn.Click += self.on_set_discipline
        self.frep_btn.Click += self.on_find_replace
        self.templates_btn.Click += self.on_templates
        self.unplaced_btn.Click += self.on_tick_unplaced
        self.open_btn.Click += self.on_open
        self.del_btn.Click += self.on_delete
        self.Closing += self.on_closing

    # ---- data ----
    def on_first_show(self, sender, args):
        if self.loaded:
            return
        self.loaded = True
        self.reload()  # 窗口先出来，再读模型

    def fill_types(self):
        current = self.type_box.SelectedItem or CFG["type"]
        items = [ALL_TYPES] + sorted(set(r.Type for r in self.all_rows))
        self.filling_types = True
        self.type_box.Items.Clear()
        for item in items:
            self.type_box.Items.Add(item)
        self.type_box.SelectedItem = current if current in items else ALL_TYPES
        self.filling_types = False

    def on_type_changed(self, sender, args):
        if not self.filling_types:
            self.apply_filter()

    def say(self, text):
        """结果写在窗口底部，不再弹窗。"""
        self.note = text
        self.refresh_status()

    def on_settings(self, sender, args):
        vals = dialogs.ask_form(
            u"设置",
            [{"key": "scale", "label": u"「设比例」默认填的比例 1:", "type": "int", "default": CFG["scale"]},
             {"key": "confirm_delete", "label": u"删除视图前确认", "type": "check", "default": CFG["confirm_delete"]},
             {"key": "reset", "label": u"全部恢复默认", "type": "check", "default": False}],
            owner=self)
        if not vals:
            return
        if vals.pop("reset"):
            vals = {"scale": DEFAULTS["scale"], "confirm_delete": True}
        CFG.update(vals)
        prefs.save("view-manager", CFG)
        self.say(u"设置已保存。")

    def reload(self):
        # staged name edits survive a reload; a successful Apply edits clears them
        staged = dict((eidv(r.view.Id), r.Name) for r in self.all_rows if r.is_dirty())
        sheet_map = views.sheet_of_view(doc)
        self.all_rows = [ViewRow(v, sheet_map) for v in views.collect_views(doc)]
        for r in self.all_rows:
            key = eidv(r.view.Id)
            if key in staged:
                r.Name = staged[key]
            r.add_PropertyChanged(self.on_row_changed)
        self.fill_types()
        self.apply_filter()

    def hidden_in(self, rows):
        """The given rows that the current search filter is hiding."""
        shown = self.visible_rows()
        return [r for r in rows if r not in shown]

    def _scope_note(self, rows):
        """Extra text for a confirm box when some ticked views are filtered out."""
        hidden = len(self.hidden_in(rows))
        if not hidden:
            return u""
        return u"\n\n其中 {0} 个被筛选挡住没显示，也会一起处理。".format(hidden)

    def on_closing(self, sender, args):
        _commit_grid(self.views_grid)
        staged = len(self.staged_rows())
        if staged and not dialogs.confirm(
                u"关闭", u"有 {0} 个改名还没写进模型，关掉就丢了。".format(staged),
                owner=self, ok_label=u"不要了", cancel_label=u"继续编辑"):
            args.Cancel = True
            return
        prefs.take_size(self, CFG)
        CFG["type"] = self.type_box.SelectedItem or CFG["type"]
        CFG["unplaced_only"] = bool(self.unplaced_only.IsChecked)
        prefs.save("view-manager", CFG)

    def apply_filter(self):
        q = (self.search_box.Text or "").lower() if hasattr(self, "search_box") else ""
        kind = self.type_box.SelectedItem
        unplaced = bool(self.unplaced_only.IsChecked)
        coll = ObservableCollection[object]()
        for r in self.all_rows:
            if kind and kind != ALL_TYPES and r.Type != kind:
                continue
            if unplaced and r.OnSheet:
                continue
            if (not q or q in (r.Name or "").lower()
                    or q in (r.Type or "").lower()
                    or q in (r.Template or "").lower()):
                coll.Add(r)
        self.views_grid.ItemsSource = coll
        self.refresh_status()

    def visible_rows(self):
        return list(self.views_grid.ItemsSource or [])

    def selected_rows(self):
        return [r for r in self.all_rows if r.Selected]

    def staged_rows(self):
        return [r for r in self.all_rows if r.is_dirty()]

    def refresh_status(self):
        if not self.loaded:
            return
        counts = u"共 {0} 个视图　显示 {1}　已勾选 {2}".format(
            len(self.all_rows), len(self.visible_rows()),
            len(self.selected_rows()))
        self.status.Text = counts + (u"　｜　" + self.note if self.note else u"")
        staged = len(self.staged_rows())
        self.apply_btn.IsEnabled = staged > 0
        self.staged_note.Text = (u"{0} 个改名待写入，点「应用改名」".format(staged)
                                 if staged else u"")

    def on_row_changed(self, sender, args):
        if args.PropertyName in ("Selected", "Name"):
            self.refresh_status()

    def on_select_all(self, sender, args):
        state = bool(self.select_all.IsChecked)
        for r in self.visible_rows():
            r.Selected = state

    # ---- edits ----
    def on_apply(self, sender, args):
        _commit_grid(self.views_grid)
        errors = apply_renames(self.all_rows, u"改视图名称")
        self.reload()   # failed names stay staged, so they can be fixed and applied again
        if errors:
            dialogs.message(u"应用改名",
                            u"{0} 个名称没写进去（仍留在表格里，改对后再点「应用改名」）：\n\n{1}".format(
                                len(errors), _list_lines(errors, 10)), owner=self)
        else:
            self.say(u"名称已写入模型。")

    def need_rows(self):
        rows = self.selected_rows()
        if not rows:
            self.say(u"先在左边打勾选视图。")
        return rows

    def on_apply_template(self, sender, args):
        _commit_grid(self.views_grid)
        rows = self.need_rows()
        if not rows:
            return
        templates = views.collect_templates(doc)
        if not templates:
            self.say(u"这个模型里还没有视图样板。")
            return
        remove = u"（取消样板）"
        labels = {remove: None}
        for t in templates:
            labels[u"{0}（{1}）".format(views._safe_name(t), views.type_label(t))] = t
        choice = dialogs.pick_item(u"给 {0} 个视图套样板".format(len(rows)),
                                   [remove] + sorted(k for k in labels if k != remove), owner=self,
                                   message=self._scope_note(rows).strip() or None)
        if choice is None:
            return
        target = labels[choice]
        tid = target.Id if target is not None else DB.ElementId.InvalidElementId
        ok, fail = 0, []
        with revit.Transaction(u"视图管理：套样板"):
            for r in rows:
                try:
                    r.view.ViewTemplateId = tid
                    ok += 1
                except Exception as ex:
                    fail.append(u"「{0}」：{1}".format(r.Name, ex))
        self.reload()
        if target is None:
            self.say(u"已取消 {0} 个视图的样板。".format(ok))
        else:
            self.say(u"已给 {0} 个视图套用「{1}」。".format(ok, views._safe_name(target)))
        if fail:
            dialogs.message(u"套样板", u"{0} 个视图没改成：\n{1}".format(
                len(fail), _list_lines(fail, 10)), owner=self)

    def _bulk_field(self, title, getter_setter, value):
        """批量设一项；被样板控制的视图跳过并说明。"""
        rows = self.need_rows()
        if not rows:
            return
        done, templated, fail = 0, [], []
        with revit.Transaction(u"视图管理：" + title):
            for r in rows:
                governed, ok, err = getter_setter(r.view, value)
                if governed:
                    templated.append(r.Name)
                elif ok:
                    done += 1
                elif err:
                    fail.append(u"{0}：{1}".format(r.Name, err))
        self.reload()
        self.say(u"{0}：改了 {1} 个视图。".format(title, done))
        msg = u""
        if templated:
            msg += u"{0} 个视图由样板控制这一项，已跳过（要改请改样板）：\n{1}".format(
                len(templated), _list_lines(templated, 10))
        if fail:
            msg += u"\n\n{0} 个没改成：\n{1}".format(len(fail), _list_lines(fail, 8))
        if msg:
            dialogs.message(title, msg.strip(), owner=self)

    def on_set_scale(self, sender, args):
        if not self.need_rows():
            return
        vals = dialogs.ask_form(u"设比例",
                                [{"key": "scale", "label": u"比例 1:",
                                  "type": "int", "default": CFG["scale"],
                                  "hint": u"例如 50、100、150"}],
                                owner=self)
        if not vals:
            return

        def setter(view, value):
            if views.template_controls_param(doc, view, views.P_SCALE):
                return True, False, None
            try:
                view.Scale = int(value)
                return False, True, None
            except Exception as ex:
                return False, False, ex

        self._bulk_field(u"设比例", setter, vals["scale"])

    def on_set_detail(self, sender, args):
        if not self.need_rows():
            return
        choice = dialogs.pick_item(u"详细程度", [views.DETAIL_LABELS[k] for k in views.DETAIL_LEVELS],
                                   owner=self, allow_filter=False)
        if not choice:
            return

        def setter(view, value):
            if views.template_controls_param(doc, view, views.P_DETAIL):
                return True, False, None
            try:
                view.DetailLevel = getattr(DB.ViewDetailLevel, value)
                return False, True, None
            except Exception as ex:
                return False, False, ex

        self._bulk_field(u"详细程度", setter, views.key_of(views.DETAIL_LABELS, choice))

    def on_set_discipline(self, sender, args):
        if not self.need_rows():
            return
        choice = dialogs.pick_item(u"视图专业", [views.DISCIPLINE_LABELS[k] for k in views.DISCIPLINES],
                                   owner=self, allow_filter=False)
        if not choice:
            return

        def setter(view, value):
            if views.template_controls_param(doc, view, views.P_DISCIPLINE):
                return True, False, None
            try:
                view.Discipline = getattr(DB.ViewDiscipline, value)
                return False, True, None
            except Exception as ex:
                return False, False, ex

        self._bulk_field(u"视图专业", setter, views.key_of(views.DISCIPLINE_LABELS, choice))

    def on_find_replace(self, sender, args):
        _commit_grid(self.views_grid)
        rows = self.selected_rows()
        if not rows:
            self.say(u"先在左边打勾选视图。")
            return
        vals = bulk.ask_find_replace(rows, u"个视图名称", owner=self)
        if not vals:
            return
        changed = bulk.replace_in_rows(rows, vals["find"], vals["repl"], ["Name"])
        if changed:
            self.say(u"已替换 {0} 个名称（还没写进模型，点「应用改名」）。".format(changed))
        else:
            self.say(u"勾选的视图名称里没有「{0}」。".format(vals["find"]))

    def on_templates(self, sender, args):
        TemplateEditor(TEMPLATES_XAML, self).show_dialog()
        self.reload()   # names / applied templates may have changed

    def on_tick_unplaced(self, sender, args):
        for r in self.all_rows:
            r.Selected = (not r.OnSheet)

    def on_open(self, sender, args):
        sel = self.views_grid.SelectedItem
        if sel is None:
            self.say(u"先在表格里点一行，再点「打开视图」。")
            return
        PENDING_OPEN["view"] = sel.view
        self.Close()

    def on_delete(self, sender, args):
        _commit_grid(self.views_grid)
        rows = self.selected_rows()
        if not rows:
            self.say(u"先在左边打勾选要删除的视图。")
            return
        preview = _list_lines([u"{0}（{1}）".format(r.Name, r.Type) for r in rows])
        text = u"删除 {0} 个视图？（Ctrl+Z 可撤销）\n\n{1}".format(len(rows), preview)
        on_sheet = len([r for r in rows if r.OnSheet])
        if on_sheet:
            text += u"\n\n其中 {0} 个已经放在图纸上。".format(on_sheet)
        text += self._scope_note(rows)
        if CFG["confirm_delete"] and not dialogs.confirm(u"删除视图", text, owner=self, ok_label=u"删除"):
            return
        deleted, fail = 0, []
        with revit.Transaction(u"视图管理：删除视图"):
            for r in rows:
                try:
                    # a view already gone was removed along with another deleted view
                    if doc.GetElement(r.view.Id) is not None:
                        doc.Delete(r.view.Id)
                    deleted += 1
                except Exception as ex:
                    logger.error("delete view %s: %s", r.Name, ex)
                    fail.append(u"「{0}」（{1}）：{2}".format(r.Name, r.Type, ex))
        self.reload()
        if fail:
            dialogs.message(u"删除视图",
                            u"已删除 {0} / {1} 个。\n\n没删掉：\n{2}".format(
                                deleted, len(rows), _list_lines(fail, 10)),
                            owner=self)
        else:
            self.say(u"已删除 {0} 个视图。".format(deleted))


if not doc:
    forms.alert(u"请先打开一个 Revit 文档。", exitscript=True)

safe.show(ViewManagerWindow(XAML))

# activating a view can't happen while the modal window is up, so do it after
if PENDING_OPEN["view"] is not None:
    try:
        uidoc.ActiveView = PENDING_OPEN["view"]
    except Exception as ex:
        forms.alert(u"打不开这个视图：\n{0}".format(ex),
                    exitscript=False)
