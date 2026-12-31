# -*- coding: utf-8 -*-
__title__  = u"图纸管理"
__author__ = "Sendit"
__doc__    = u"""图纸管理

图纸列在一张表里：直接改图号、图名，批量编号、查找替换、从 CSV 批量建图、复制、删除、
修订、图纸集，按文件名模板导出 PDF / CSV。"""

import codecs

from pyrevit import revit, DB, forms, script

from System import DateTime
from System.Collections.ObjectModel import ObservableCollection
from System.Collections.Generic import List

from sendit import safe
from sendit import theme, dialogs, bulk, prefs
from sendit import multicheck
from sendit.compat import eidv
from sendit.bindable import Notifiable
from sendit.shell import open_path
from sendit.sheets import (collect_sheets, get_current_rev, get_name,
                             sanitize, view_count, export_pdf)

doc    = revit.doc
logger = script.get_logger()

NO_TITLEBLOCK = u"（不带图框）"

DEFAULTS = {"titleblock": u"", "mode": u"每张图纸一个 PDF", "template": u"{number} - {name}",
            "folder": u"", "open_after": True, "confirm_delete": True, "width": 0, "height": 0}
CFG = prefs.load("sheet-manager", DEFAULTS)


# ---------------------------------------------------------------------------
# Helpers
# ---------------------------------------------------------------------------
def get_titleblock_symbols():
    syms = (DB.FilteredElementCollector(doc)
              .OfCategory(DB.BuiltInCategory.OST_TitleBlocks)
              .WhereElementIsElementType()
              .ToElements())
    return dict((u"{0} : {1}".format(s.FamilyName, get_name(s)), s) for s in syms)


def ask_titleblock(owner):
    """Pick a title block. Returns (symbol_or_None, cancelled)."""
    syms = get_titleblock_symbols()
    items = [NO_TITLEBLOCK] + sorted(syms.keys())
    last = CFG.get("titleblock")
    if last in items:  # 上次用的排第一个，回车就行
        items.remove(last)
        items.insert(0, last)
    choice = dialogs.pick_item(u"选图框", items, owner=owner,
                               message=u"新图纸使用的图框：")
    if choice is None:
        return None, True
    CFG["titleblock"] = choice
    prefs.save("sheet-manager", CFG)
    return syms.get(choice), False


def ensure_active(symbol):
    if symbol and not symbol.IsActive:
        symbol.Activate()
        doc.Regenerate()


def new_sheet(tbid, number, name):
    """Create one sheet with the given number and name.

    If Revit rejects either value, the half-made sheet is deleted again so no
    sheet with a wrong number is left behind. Call inside a transaction.
    Returns (sheet, None) or (None, exception)."""
    sheet = None
    try:
        sheet = DB.ViewSheet.Create(doc, tbid)
        sheet.SheetNumber = number
        sheet.Name = name
        return sheet, None
    except Exception as ex:
        if sheet is not None:
            try:
                doc.Delete(sheet.Id)
            except Exception:
                pass
        return None, ex


def staged_edits(rows):
    """Staged number/name values that differ from the model.

    Returns {sheet id: {"Number": ..., "Name": ...}} with only the changed fields."""
    out = {}
    for r in rows:
        try:
            d = {}
            if r.Number != r.sheet.SheetNumber:
                d["Number"] = r.Number
            if r.Name != r.sheet.Name:
                d["Name"] = r.Name
            if d:
                out[eidv(r.sheet.Id)] = d
        except Exception:
            pass  # sheet no longer exists (deleted in this session)
    return out


def read_batch_rows(path):
    """Read 'number,name' lines from a CSV file. Returns a list of (number, name).

    Only the first comma separates the two, so a name may contain commas.
    utf-8-sig also strips the BOM that Excel writes."""
    items = []
    with codecs.open(path, "r", "utf-8-sig") as f:
        for line in f:
            line = line.strip()
            if not line:
                continue
            parts = line.split(",", 1)
            number = parts[0].strip()
            name = parts[1].strip() if len(parts) > 1 else u"未命名"
            items.append((number, name))
    return items


def csv_cell(value):
    """Text for one quoted CSV field (doubles any double quote)."""
    text = u"" if value is None else u"{0}".format(value)
    return text.replace(u'"', u'""')


def listing(lines, limit=12):
    """Join message lines, showing at most `limit` of them."""
    text = u"\n".join(lines[:limit])
    if len(lines) > limit:
        text += u"\n... 另有 {0} 项".format(len(lines) - limit)
    return text


# ---------------------------------------------------------------------------
# Sheet-set operations (PrintManager / ViewSheetSetting workflow)
# ---------------------------------------------------------------------------
def list_sheet_sets():
    sets = (DB.FilteredElementCollector(doc)
              .OfClass(DB.ViewSheetSet)
              .ToElements())
    return dict((get_name(s), s) for s in sets)


def save_sheet_set(name, sheets):
    vset = DB.ViewSet()
    for s in sheets:
        vset.Insert(s)
    pm = doc.PrintManager
    pm.PrintRange = DB.PrintRange.Select
    vss = pm.ViewSheetSetting
    vss.CurrentViewSheetSet.Views = vset
    with revit.Transaction(u"图纸管理：保存图纸集"):
        vss.SaveAs(name)  # throws if the name already exists


def sheets_in_set(sheet_set):
    ids = []
    it = sheet_set.Views.ForwardIterator()
    it.Reset()
    while it.MoveNext():
        v = it.Current
        if isinstance(v, DB.ViewSheet):
            ids.append(eidv(v.Id))  # 天河落：eidv 兼容 2018~2026
    return set(ids)


# ---------------------------------------------------------------------------
# Row models
# ---------------------------------------------------------------------------
class SheetRow(Notifiable):
    def __init__(self, sheet):
        Notifiable.__init__(self)
        self.sheet = sheet
        self._selected = False
        self._number = sheet.SheetNumber
        self._name = sheet.Name
        self.CurrentRev = get_current_rev(sheet)
        self.ViewCount = view_count(sheet)
        self.IsPlaceholder = sheet.IsPlaceholder

    def is_dirty(self):
        return (self._number != self.sheet.SheetNumber
                or self._name != self.sheet.Name)

    @property
    def Selected(self):
        return self._selected

    @Selected.setter
    def Selected(self, v):
        self._selected = bool(v); self._notify("Selected")

    @property
    def Number(self):
        return self._number

    @Number.setter
    def Number(self, v):
        self._number = v; self._notify("Number")

    @property
    def Name(self):
        return self._name

    @Name.setter
    def Name(self, v):
        self._name = v; self._notify("Name")


class RevRow(Notifiable):
    def __init__(self, rev):
        Notifiable.__init__(self)
        self.rev = rev
        self._selected = False
        self.Seq = rev.SequenceNumber
        self._date = rev.RevisionDate
        self._desc = rev.Description
        self._by = rev.IssuedBy
        self._to = rev.IssuedTo
        self._issued = rev.Issued

    @property
    def Selected(self): return self._selected
    @Selected.setter
    def Selected(self, v): self._selected = bool(v); self._notify("Selected")

    @property
    def Date(self): return self._date
    @Date.setter
    def Date(self, v): self._date = v; self._notify("Date")

    @property
    def Description(self): return self._desc
    @Description.setter
    def Description(self, v): self._desc = v; self._notify("Description")

    @property
    def IssuedBy(self): return self._by
    @IssuedBy.setter
    def IssuedBy(self, v): self._by = v; self._notify("IssuedBy")

    @property
    def IssuedTo(self): return self._to
    @IssuedTo.setter
    def IssuedTo(self, v): self._to = v; self._notify("IssuedTo")

    @property
    def Issued(self): return self._issued
    @Issued.setter
    def Issued(self, v): self._issued = bool(v); self._notify("Issued")

    def edits(self):
        """The edited values if any of them differ from the model, else None."""
        rev = self.rev
        try:
            changed = (self._date != rev.RevisionDate
                       or self._desc != rev.Description
                       or self._by != rev.IssuedBy
                       or self._to != rev.IssuedTo
                       or bool(self._issued) != bool(rev.Issued))
        except Exception:
            return None  # revision was deleted
        if not changed:
            return None
        return {"Date": self._date, "Description": self._desc,
                "IssuedBy": self._by, "IssuedTo": self._to,
                "Issued": self._issued}


# ---------------------------------------------------------------------------
# Revision manager window
# ---------------------------------------------------------------------------
REV_XAML = """
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="修订管理" Height="500" Width="780"
        MinHeight="320" MinWidth="640"
        WindowStartupLocation="CenterScreen"
        UseLayoutRounding="True" TextOptions.TextFormattingMode="Display">
  <DockPanel Margin="10">
    <DockPanel DockPanel.Dock="Bottom" Margin="0,10,0,0">
      <Button x:Name="r_close" Content="关闭" Width="80" DockPanel.Dock="Right"/>
      <StackPanel Orientation="Horizontal">
        <Button x:Name="r_add"   Content="新建"         Width="74" Margin="0,0,6,0"
                ToolTip="新建一条修订"/>
        <Button x:Name="r_apply" Content="应用修改" Width="92" Margin="0,0,6,0"
                Style="{DynamicResource AccentButton}"
                ToolTip="把改过的日期、说明写进模型"/>
        <Button x:Name="r_up"    Content="上移"     Width="80" Margin="0,0,6,0"/>
        <Button x:Name="r_down"  Content="下移"   Width="86" Margin="0,0,6,0"/>
        <Button x:Name="r_del"   Content="删除"      Width="74" Margin="0,0,6,0" Style="{DynamicResource WarnButton}"
                ToolTip="删除勾选的修订"/>
      </StackPanel>
    </DockPanel>
    <DataGrid x:Name="rev_grid" AutoGenerateColumns="False"
              SelectionMode="Single">
      <DataGrid.Columns>
        <DataGridTemplateColumn Header="" Width="34">
          <DataGridTemplateColumn.CellTemplate>
            <DataTemplate>
              <CheckBox IsChecked="{Binding Selected, Mode=TwoWay,
                        UpdateSourceTrigger=PropertyChanged}"
                        HorizontalAlignment="Center" VerticalAlignment="Center"/>
            </DataTemplate>
          </DataGridTemplateColumn.CellTemplate>
        </DataGridTemplateColumn>
        <DataGridTextColumn Header="序号" Binding="{Binding Seq}" Width="44" IsReadOnly="True"/>
        <DataGridTextColumn Header="日期" Binding="{Binding Date}" Width="110"/>
        <DataGridTextColumn Header="说明" Binding="{Binding Description}" Width="*"/>
        <DataGridTextColumn Header="发布人" Binding="{Binding IssuedBy}" Width="100"/>
        <DataGridTextColumn Header="接收人" Binding="{Binding IssuedTo}" Width="100"/>
        <DataGridTemplateColumn Header="已发布" Width="60">
          <DataGridTemplateColumn.CellTemplate>
            <DataTemplate>
              <CheckBox IsChecked="{Binding Issued, Mode=TwoWay,
                        UpdateSourceTrigger=PropertyChanged}"
                        HorizontalAlignment="Center" VerticalAlignment="Center"/>
            </DataTemplate>
          </DataGridTemplateColumn.CellTemplate>
        </DataGridTemplateColumn>
      </DataGrid.Columns>
    </DataGrid>
  </DockPanel>
</Window>
"""


class RevisionManager(forms.WPFWindow):
    def __init__(self, xaml):
        forms.WPFWindow.__init__(self, xaml, literal_string=True)
        theme.style_window(self)
        self.rows = []
        self.reload()
        self.r_add.Click += self.on_add
        self.r_apply.Click += self.on_apply
        self.r_up.Click += lambda s, a: self.move(-1)
        self.r_down.Click += lambda s, a: self.move(1)
        self.r_del.Click += self.on_delete
        self.r_close.Click += lambda s, a: self.Close()
        self.Closing += self.on_closing

    def reload(self, keep=None):
        """Re-read the revisions. Unapplied edits are kept unless `keep` is given."""
        if keep is None:
            keep = {}
            for r in self.rows:
                changed = r.edits()
                if changed:
                    keep[eidv(r.rev.Id)] = changed
        rev_ids = list(DB.Revision.GetAllRevisionIds(doc))
        self.rows = [RevRow(doc.GetElement(rid)) for rid in rev_ids]
        for r in self.rows:
            for name, value in keep.get(eidv(r.rev.Id), {}).items():
                setattr(r, name, value)
        coll = ObservableCollection[object]()
        for r in self.rows:
            coll.Add(r)
        self.rev_grid.ItemsSource = coll

    def checked(self):
        return [r for r in self.rows if r.Selected]

    def on_add(self, sender, args):
        try:
            with revit.Transaction(u"新建修订"):
                rev = DB.Revision.Create(doc)
                rev.Description = u"新修订"
                rev.RevisionDate = DateTime.Now.ToString("yyyy-MM-dd")
        except Exception as ex:
            dialogs.message(u"新建修订", u"无法新建修订：{0}".format(ex), owner=self)
        self.reload()

    def on_apply(self, sender, args):
        errs = []
        try:
            with revit.Transaction(u"修改修订"):
                for r in self.rows:
                    try:
                        r.rev.RevisionDate = r.Date
                        r.rev.Description = r.Description
                        r.rev.IssuedBy = r.IssuedBy
                        r.rev.IssuedTo = r.IssuedTo
                        r.rev.Issued = r.Issued
                    except Exception as ex:
                        errs.append(u"修订 {0}：{1}".format(r.Seq, ex))
        except Exception as ex:
            errs.append(u"写入模型失败，修订都未保存：{0}".format(ex))
        if errs:
            # keep the typed values on screen (reload() keeps unapplied edits)
            self.reload()
            dialogs.message(u"修订",
                            u"以下修订未保存（修改仍保留在表格中，改对后再点「应用修改」）：\n\n{0}".format(
                                listing(errs)),
                            owner=self)
        else:
            self.reload(keep={})

    def move(self, delta):
        sel = self.rev_grid.SelectedItem
        if sel is None:
            dialogs.message(u"调整顺序", u"请先在表格中选中一行修订。", owner=self)
            return
        ids = list(DB.Revision.GetAllRevisionIds(doc))
        idx = next((i for i, rid in enumerate(ids) if eidv(rid) == eidv(sel.rev.Id)), -1)
        new = idx + delta
        if idx < 0 or new < 0 or new >= len(ids):
            return
        ids[idx], ids[new] = ids[new], ids[idx]
        try:
            with revit.Transaction(u"调整修订顺序"):
                DB.Revision.ReorderRevisionSequence(doc, List[DB.ElementId](ids))
        except Exception as ex:
            dialogs.message(u"调整顺序", u"无法调整顺序：{0}".format(ex), owner=self)
        self.reload()

    def on_delete(self, sender, args):
        rows = self.checked()
        if not rows:
            dialogs.message(u"删除修订", u"请先勾选要删除的修订。", owner=self)
            return
        if not dialogs.confirm(u"删除修订",
                               u"删除 {0} 个修订？".format(len(rows)),
                               owner=self, ok_label=u"删除"):
            return
        failed = []
        try:
            with revit.Transaction(u"删除修订"):
                for r in rows:
                    try:
                        doc.Delete(r.rev.Id)
                    except Exception as ex:
                        logger.error("delete rev %s: %s", r.Seq, ex)
                        failed.append(u"修订 {0}：{1}".format(r.Seq, ex))
        except Exception as ex:
            failed.append(u"写入模型失败：{0}".format(ex))
        self.reload()
        if failed:
            dialogs.message(u"删除修订",
                            u"以下修订没有删除（仍保留在模型中）：\n\n{0}".format(listing(failed)),
                            owner=self)

    def on_closing(self, sender, args):
        # closing with unapplied edits would silently throw them away
        if any(r.edits() for r in self.rows) and not dialogs.confirm(
                u"修订", u"有未应用的修订修改，关闭后会丢失。\n\n仍要关闭吗？",
                owner=self, ok_label=u"不要了", cancel_label=u"继续编辑"):
            args.Cancel = True


# ---------------------------------------------------------------------------
# 「怎么用」动画
# ---------------------------------------------------------------------------
def _clip_tick(s, t, button):
    for i in range(3):
        s.Row(i, u"图纸 水施-0%d" % (i + 1), t > 0.3 and i < 2, False)
    s.Button(button, 180, 92, 86, t > 0.7)
    s.Mouse(t, 0.0, 150, 110, 0.25, 32, 22, 0.45, 32, 46, 0.68, 222, 104)
    s.Click(t, 0.28, 32, 22)
    s.Click(t, 0.48, 32, 46)
    s.Click(t, 0.7, 222, 104)
    if t > 0.8:
        s.Done(t)


def _clip_edit(s, t):
    s.Row(0, u"水施-01  给排水平面图" if t < 0.45 else u"水施-01  一层给排水平面图", False, 0.2 < t < 0.55)
    s.Button(u"应用修改", 180, 92, 86, t > 0.75)
    s.Mouse(t, 0.0, 200, 70, 0.2, 110, 22, 0.55, 110, 22, 0.72, 222, 104)
    s.Click(t, 0.25, 110, 22)
    s.Click(t, 0.75, 222, 104)
    if t > 0.85:
        s.Done(t)


def show_help():
    from sendit import look
    look.lk_howto_form(u"图纸管理", [
        look.lk_clip(u"批量编号", u"打勾选图纸，点「批量编号」，填起始号，再点「应用修改」。",
                     lambda s, t: _clip_tick(s, t, u"批量编号")),
        look.lk_clip(u"直接改图名", u"在表格里双击图号或图名改，改完点「应用修改」才写进模型。", _clip_edit),
        look.lk_clip(u"导出 PDF", u"打勾选图纸，点「导出 PDF」，选文件夹。",
                     lambda s, t: _clip_tick(s, t, u"导出 PDF"))]).ShowDialog()


# ---------------------------------------------------------------------------
# Main sheet manager window
# ---------------------------------------------------------------------------
XAML = """
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="图纸管理" Height="700" Width="1040"
        MinHeight="500" MinWidth="880"
        WindowStartupLocation="CenterScreen"
        UseLayoutRounding="True" TextOptions.TextFormattingMode="Display">
  <DockPanel Margin="10">

    <WrapPanel DockPanel.Dock="Top" Margin="0,0,0,8">
      <Button x:Name="apply_btn" Content="应用修改" Margin="0,0,6,4"
              Style="{DynamicResource AccentButton}" IsEnabled="False"
              ToolTip="把表格里改过的图号、图名写进模型（Ctrl+Z 可撤销）"/>
      <Border Width="1" Height="22" Background="{DynamicResource Border}" Margin="4,3,10,7"/>
      <Button x:Name="add_btn"   Content="新建"        Margin="0,0,6,4"
              ToolTip="新建一张图纸"/>
      <Button x:Name="batch_btn" Content="CSV 批量建"  Margin="0,0,6,4"
              ToolTip="从 CSV 文件批量新建，每行：图号,图名"/>
      <Button x:Name="dup_btn"   Content="复制"  Margin="0,0,6,4"
              ToolTip="复制勾选的图纸（沿用图框，不带视口）"/>
      <Button x:Name="del_btn"   Content="删除"     Margin="0,0,6,4" Style="{DynamicResource WarnButton}"
              ToolTip="删除勾选的图纸"/>
      <Border Width="1" Height="22" Background="{DynamicResource Border}" Margin="4,3,10,7"/>
      <Button x:Name="renum_btn" Content="批量编号"     Margin="0,0,6,4"
              ToolTip="给勾选的图纸按顺序编号，先改在表格里"/>
      <Button x:Name="frep_btn"  Content="查找替换" Margin="0,0,6,4"
              ToolTip="批量替换图号或图名里的字，先改在表格里"/>
      <Border Width="1" Height="22" Background="{DynamicResource Border}" Margin="4,3,10,7"/>
      <Button x:Name="rev_btn"    Content="加修订" Margin="0,0,6,4"
              ToolTip="给勾选的图纸挂上一条已有的修订"/>
      <Button x:Name="revmgr_btn" Content="修订管理" Margin="0,0,6,4"
              ToolTip="新建、修改、排序、删除修订"/>
      <Button x:Name="sets_btn"   Content="图纸集" Margin="0,0,6,4"
              ToolTip="保存勾选为图纸集、按图纸集勾选、删除图纸集"/>
      <Border Width="1" Height="22" Background="{DynamicResource Border}" Margin="4,3,10,7"/>
      <Button x:Name="export_btn" Content="导出 PDF" Margin="0,0,6,4"
              ToolTip="把勾选的图纸导出成 PDF"/>
      <Button x:Name="csv_btn"    Content="导出清单"    Margin="0,0,6,4"
              ToolTip="把图纸清单导出成 CSV（Excel 能打开）"/>
      <Border Width="1" Height="22" Background="{DynamicResource Border}" Margin="4,3,10,7"/>
      <Button x:Name="open_btn"   Content="打开图纸" Margin="0,0,6,4"
              ToolTip="关掉本窗口，在 Revit 里打开选中行的图纸"/>
      <Button x:Name="help_btn"   Content="怎么用" Margin="0,0,6,4" ToolTip="看动画演示"/>
      <Button x:Name="set_btn"    Content="设置" Margin="0,0,6,4"
              ToolTip="默认文件名、导出后打开文件夹、删除前确认"/>
    </WrapPanel>

    <TextBlock DockPanel.Dock="Top" Margin="0,0,0,8" TextWrapping="Wrap"
               Foreground="{DynamicResource FgMuted}"
               Text="怎么用：① 在左边打勾选图纸；② 点上面的按钮。图号、图名也能在表格里双击直接改，改完点蓝色的「应用修改」。"/>

    <DockPanel DockPanel.Dock="Top" Margin="0,0,0,8">
      <TextBlock Text="查找：" VerticalAlignment="Center" Margin="0,0,6,0"/>
      <CheckBox x:Name="select_all" Content="全选（当前列出的）"
                DockPanel.Dock="Right" Margin="12,0,0,0"/>
      <TextBox x:Name="search_box" MaxWidth="280" HorizontalAlignment="Left"
               MinWidth="220"/>
    </DockPanel>

    <Border DockPanel.Dock="Bottom" BorderBrush="{DynamicResource Border}"
            BorderThickness="0,1,0,0" Padding="0,7,0,0" Margin="0,8,0,0">
      <DockPanel>
        <TextBlock x:Name="staged_note" DockPanel.Dock="Right"
                   Foreground="{DynamicResource FgMuted}"/>
        <TextBlock x:Name="status" Foreground="{DynamicResource FgMuted}"/>
      </DockPanel>
    </Border>

    <DataGrid x:Name="sheets_grid" AutoGenerateColumns="False"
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
        <DataGridTextColumn Header="图号" Binding="{Binding Number}" Width="140"/>
        <DataGridTextColumn Header="图名" Binding="{Binding Name}" Width="*"/>
        <DataGridTextColumn Header="当前修订" Binding="{Binding CurrentRev}" Width="76" IsReadOnly="True"/>
        <DataGridTextColumn Header="视图数" Binding="{Binding ViewCount}" Width="60" IsReadOnly="True"/>
        <DataGridCheckBoxColumn Header="占位" Binding="{Binding IsPlaceholder}" Width="46" IsReadOnly="True"/>
      </DataGrid.Columns>
    </DataGrid>
  </DockPanel>
</Window>
"""


class SheetManagerWindow(forms.WPFWindow):
    def __init__(self, xaml):
        forms.WPFWindow.__init__(self, xaml, literal_string=True)
        theme.style_window(self)
        prefs.keep_size(self, CFG)
        self.all_rows = []
        self.loaded = False
        self.open_sheet = None
        self.status.Text = u"正在读图纸…"
        self.ContentRendered += self.on_first_show
        self.Closing += self.on_closing
        self.open_btn.Click += self.on_open
        multicheck.attach(self.sheets_grid)
        self.set_btn.Click += self.on_settings
        self.help_btn.Click += lambda s, a: show_help()
        self.search_box.TextChanged += self.on_filter
        self.select_all.Click += self.on_select_all
        self.apply_btn.Click += self.on_apply
        self.renum_btn.Click += self.on_renumber
        self.frep_btn.Click += self.on_find_replace
        self.add_btn.Click += self.on_add
        self.batch_btn.Click += self.on_batch
        self.dup_btn.Click += self.on_duplicate
        self.del_btn.Click += self.on_delete
        self.rev_btn.Click += self.on_add_revision
        self.revmgr_btn.Click += self.on_revision_manager
        self.sets_btn.Click += self.on_sheet_sets
        self.export_btn.Click += self.on_export
        self.csv_btn.Click += self.on_export_csv

    # ---- data ----
    def on_first_show(self, sender, args):
        if self.loaded:
            return
        self.loaded = True
        self.reload()  # 窗口先出来，再读模型

    def on_closing(self, sender, args):
        staged = len(self.staged_rows())
        if staged and not dialogs.confirm(
                u"关闭", u"有 {0} 项修改还没写进模型，关掉就丢了。".format(staged),
                owner=self, ok_label=u"不要了", cancel_label=u"继续编辑"):
            args.Cancel = True
            return
        prefs.take_size(self, CFG)
        prefs.save("sheet-manager", CFG)

    def on_open(self, sender, args):
        row = self.sheets_grid.SelectedItem
        if row is None:
            self.say(u"先在表格里点一行，再点「打开图纸」。")
            return
        if row.IsPlaceholder:
            self.say(u"占位图纸没有内容，打不开。")
            return
        self.open_sheet = row.sheet
        self.Close()

    def on_settings(self, sender, args):
        vals = dialogs.ask_form(
            u"设置",
            [{"key": "template", "label": u"导出 PDF 的文件名", "default": CFG["template"],
              "hint": u"可用：{number} 图号、{name} 图名、{rev} 修订、{project} 项目名、{date} 日期"},
             {"key": "open_after", "label": u"导出后打开文件夹", "type": "check", "default": CFG["open_after"]},
             {"key": "confirm_delete", "label": u"删除图纸前确认", "type": "check", "default": CFG["confirm_delete"]},
             {"key": "reset", "label": u"全部恢复默认", "type": "check", "default": False}],
            owner=self)
        if not vals:
            return
        if vals.pop("reset"):
            vals = dict((k, DEFAULTS[k]) for k in ("template", "open_after", "confirm_delete", "titleblock", "folder", "mode"))
        CFG.update(vals)
        prefs.save("sheet-manager", CFG)
        self.say(u"设置已保存。")

    def reload(self, keep=None):
        """Re-read the sheets from the model.

        Staged edits are carried over, so Add / Duplicate / Delete no longer
        drop them. Pass keep={} to start clean, or a dict from staged_edits()
        to keep only some edits (Apply edits uses this for what it could not write)."""
        if keep is None:
            keep = staged_edits(self.all_rows)
        self.all_rows = [SheetRow(s) for s in collect_sheets(doc)]
        for r in self.all_rows:
            r.add_PropertyChanged(self.on_row_changed)
            d = keep.get(eidv(r.sheet.Id))
            if d:
                if "Number" in d:
                    r.Number = d["Number"]
                if "Name" in d:
                    r.Name = d["Name"]
        self.apply_filter()
        self.refresh_status()

    def apply_filter(self):
        q = (self.search_box.Text or "").lower() if hasattr(self, "search_box") else ""
        coll = ObservableCollection[object]()
        for r in self.all_rows:
            if not q or q in (r.Number or "").lower() or q in (r.Name or "").lower():
                coll.Add(r)
        self.sheets_grid.ItemsSource = coll
        self.refresh_status()

    def visible_rows(self):
        return list(self.sheets_grid.ItemsSource or [])

    def selected_rows(self):
        return [r for r in self.all_rows if r.Selected]

    def staged_rows(self):
        return [r for r in self.all_rows if r.is_dirty()]

    def refresh_status(self):
        shown = len(self.visible_rows())
        ticked = len(self.selected_rows())
        self.status.Text = u"共 {0} 张图纸　显示 {1}　已勾选 {2}".format(
            len(self.all_rows), shown, ticked)
        staged = len(self.staged_rows())
        self.apply_btn.IsEnabled = staged > 0
        self.staged_note.Text = (
            u"{0} 项修改未写入模型 - 点「应用修改」写入".format(staged)
            if staged else "")

    def say(self, text):
        """One-line result in the status bar. The counts come back on the next refresh."""
        self.status.Text = text

    def on_row_changed(self, sender, args):
        if args.PropertyName in ("Selected", "Number", "Name"):
            self.refresh_status()

    # ---- editing ----
    def on_filter(self, sender, args):
        self.apply_filter()

    def on_select_all(self, sender, args):
        state = bool(self.select_all.IsChecked)
        for r in self.visible_rows():
            r.Selected = state

    def on_apply(self, sender, args):
        changes = self.staged_rows()
        if not changes:
            return
        errors = []
        written = 0
        unwritten = {}  # edits that did not reach the model; they stay staged
        try:
            with revit.Transaction(u"图纸管理：改图号图名"):
                originals = {}
                for i, r in enumerate(changes):
                    if r.Number != r.sheet.SheetNumber:
                        originals[r] = r.sheet.SheetNumber
                        try:
                            r.sheet.SheetNumber = "~TMP~{0}".format(i)
                        except Exception:
                            pass
                for r in changes:
                    sid = eidv(r.sheet.Id)
                    if r in originals:
                        try:
                            r.sheet.SheetNumber = r.Number
                            written += 1
                        except Exception as ex:
                            unwritten.setdefault(sid, {})["Number"] = r.Number
                            try:
                                r.sheet.SheetNumber = originals[r]
                                errors.append(u"编号 '{0}' 未写入（原编号不变）：{1}".format(r.Number, ex))
                            except Exception:
                                errors.append(u"编号 '{0}' 未写入，原编号也无法恢复（当前为临时编号），请修正后重试：{1}".format(
                                    r.Number, ex))
                    if r.Name != r.sheet.Name:
                        try:
                            r.sheet.Name = r.Name
                            written += 1
                        except Exception as ex:
                            unwritten.setdefault(sid, {})["Name"] = r.Name
                            errors.append(u"名称 '{0}' 未写入：{1}".format(r.Name, ex))
        except Exception as ex:
            # the whole transaction failed, so nothing from this batch reached the model
            written = 0
            unwritten = staged_edits(changes)
            errors = [u"写入模型失败，本次修改全部未写入：{0}".format(ex)]
        self.reload(keep=unwritten)
        if errors:
            dialogs.message(u"应用修改",
                            u"已写入 {0} 项修改，{1} 项未写入（未写入的仍保留在表格中）：\n\n{2}".format(
                                written, len(errors), listing(errors)),
                            owner=self)
        else:
            self.say(u"已写入 {0} 项修改。".format(written))

    def on_renumber(self, sender, args):
        rows = self.selected_rows()
        if not rows:
            self.say(u"先在左边打勾选图纸。")
            return
        vals = dialogs.ask_form(
            u"批量编号（{0} 张）".format(len(rows)),
            [{"key": "prefix", "label": u"前缀（如 水施-）", "default": ""},
             {"key": "start", "label": u"起始号", "type": "int", "default": 1,
              "hint": u"请输入整数"},
             {"key": "pad", "label": u"补零到几位（0 = 不补）",
              "type": "int", "default": "0", "hint": u"请输入整数，0 表示不补零"},
             {"key": "suffix", "label": u"后缀", "default": ""}],
            owner=self,
            message=u"按现在的图号顺序编。新编号先改在表格里，点「应用修改」才写进模型。")
        if not vals:
            return
        n = vals["start"]
        for r in sorted(rows, key=lambda x: x.Number):
            r.Number = u"{0}{1}{2}".format(vals["prefix"],
                                          str(n).zfill(vals["pad"]),
                                          vals["suffix"])
            n += 1

    def on_find_replace(self, sender, args):
        rows = self.selected_rows()
        if not rows:
            self.say(u"先在左边打勾选图纸。")
            return
        vals = bulk.ask_find_replace(rows, u"张图纸", owner=self,
                                     scopes=[u"图号", u"图名", u"都换"],
                                     default_scope=u"图名")
        if not vals:
            return
        attrs = bulk.scope_attrs(vals["scope"], {u"图号": ["Number"],
                                                 u"图名": ["Name"],
                                                 u"都换": ["Number", "Name"]})
        changed = bulk.replace_in_rows(rows, vals["find"], vals["repl"], attrs)
        if changed:
            self.say(u"已替换 {0} 处（还没写进模型，点「应用修改」）。".format(changed))
        else:
            self.say(u"勾选的 {0} 张图纸里没有「{1}」。".format(len(rows), vals["find"]))

    def on_add(self, sender, args):
        vals = dialogs.ask_form(
            u"新建图纸",
            [{"key": "number", "label": u"图号"},
             {"key": "name", "label": u"图名", "default": u"未命名"}],
            owner=self)
        if not vals:
            return
        sym, cancelled = ask_titleblock(self)
        if cancelled:
            return
        err = None
        try:
            with revit.Transaction(u"图纸管理：新建图纸"):
                ensure_active(sym)
                tbid = sym.Id if sym else DB.ElementId.InvalidElementId
                _sheet, err = new_sheet(tbid, vals["number"], vals["name"] or u"未命名")
        except Exception as ex:
            err = ex
        self.reload()
        if err is not None:
            dialogs.message(u"新建图纸",
                            u"未创建图纸（编号 '{0}'）：{1}".format(vals["number"], err),
                            owner=self)
        else:
            self.say(u"已添加图纸 '{0}'。".format(vals["number"]))

    def on_batch(self, sender, args):
        path = forms.pick_file(file_ext="csv")
        if not path:
            return
        try:
            items = read_batch_rows(path)
        except UnicodeDecodeError:
            dialogs.message(u"CSV 批量建",
                            u"无法读取 CSV：文件不是 UTF-8 编码。\n请用 Excel 或记事本另存为 UTF-8 格式后重试。",
                            owner=self)
            return
        except Exception as ex:
            dialogs.message(u"CSV 批量建", u"无法读取 CSV：{0}".format(ex), owner=self)
            return
        if not items:
            dialogs.message(u"CSV 批量建", u"CSV 中没有可用的行（每行格式：编号,名称）。",
                            owner=self)
            return
        sym, cancelled = ask_titleblock(self)
        if cancelled:
            return
        created, errors, remaining = 0, [], 0
        try:
            with revit.Transaction(u"图纸管理：批量新建"):
                ensure_active(sym)
                tbid = sym.Id if sym else DB.ElementId.InvalidElementId
                with forms.ProgressBar(title=u"正在创建图纸... ({value}/{max_value})",
                                       cancellable=True) as pb:
                    for i, (number, name) in enumerate(items):
                        if pb.cancelled:
                            break
                        _sheet, err = new_sheet(tbid, number, name)
                        if err is None:
                            created += 1
                        else:
                            errors.append(u"{0}: {1}".format(number, err))
                        pb.update_progress(i + 1, len(items))
                remaining = len(items) - created - len(errors)
        except Exception as ex:
            created, errors, remaining = 0, [u"写入模型失败，没有创建任何图纸：{0}".format(ex)], 0
        self.reload()
        msg = u"已创建 {0} 张图纸。".format(created)
        if errors:
            msg += u"\n\n{0} 行失败（这些行没有创建图纸）：\n{1}".format(len(errors), listing(errors))
        if remaining:
            msg += u"\n\n已取消，剩余 {0} 行未处理。".format(remaining)
        dialogs.message(u"CSV 批量建", msg, owner=self)

    def on_duplicate(self, sender, args):
        rows = self.selected_rows()
        if not rows:
            self.say(u"先在左边打勾选图纸。")
            return
        existing = set(r.sheet.SheetNumber for r in self.all_rows)

        def sheet_titleblock_typeid(sheet):
            tbs = (DB.FilteredElementCollector(doc, sheet.Id)
                     .OfCategory(DB.BuiltInCategory.OST_TitleBlocks)
                     .WhereElementIsNotElementType()
                     .ToElements())
            for tb in tbs:
                return tb.GetTypeId()
            return DB.ElementId.InvalidElementId

        made, errors = 0, []
        try:
            with revit.Transaction(u"图纸管理：复制图纸"):
                for r in rows:
                    tbid = sheet_titleblock_typeid(r.sheet)
                    base = r.sheet.SheetNumber + "-COPY"
                    num, i = base, 1
                    while num in existing:
                        i += 1
                        num = u"{0}{1}".format(base, i)
                    existing.add(num)
                    _sheet, err = new_sheet(tbid, num, r.sheet.Name)
                    if err is None:
                        made += 1
                    else:
                        errors.append(u"{0}: {1}".format(num, err))
        except Exception as ex:
            made, errors = 0, [u"写入模型失败，没有复制任何图纸：{0}".format(ex)]
        self.reload()
        if errors:
            dialogs.message(u"复制图纸",
                            u"已复制 {0} 张图纸，{1} 张失败（失败的没有创建）：\n\n{2}".format(
                                made, len(errors), listing(errors)),
                            owner=self)
        else:
            self.say(u"已复制 {0} 张图纸（编号加 -COPY 后缀，视口不复制）。".format(made))

    def on_delete(self, sender, args):
        rows = self.selected_rows()
        if not rows:
            self.say(u"先在左边打勾选要删除的图纸。")
            return
        preview = u"\n".join(u"{0} - {1}".format(r.Number, r.Name)
                             for r in rows[:8])
        if len(rows) > 8:
            preview += u"\n... 另有 {0} 张".format(len(rows) - 8)
        if CFG["confirm_delete"] and not dialogs.confirm(
                u"删除图纸", u"删除 {0} 张图纸？（Ctrl+Z 可撤销）\n\n{1}".format(len(rows), preview),
                owner=self, ok_label=u"删除"):
            return
        deleted, errors, remaining = 0, [], 0
        try:
            with revit.Transaction(u"图纸管理：删除图纸"):
                with forms.ProgressBar(title=u"正在删除图纸... ({value}/{max_value})",
                                       cancellable=True) as pb:
                    for i, r in enumerate(rows):
                        if pb.cancelled:
                            break
                        try:
                            doc.Delete(r.sheet.Id)
                            deleted += 1
                        except Exception as ex:
                            logger.error("delete %s: %s", r.Number, ex)
                            errors.append(u"{0} - {1}：{2}".format(r.Number, r.Name, ex))
                        pb.update_progress(i + 1, len(rows))
                remaining = len(rows) - deleted - len(errors)
        except Exception as ex:
            deleted, errors, remaining = 0, [u"写入模型失败，没有删除任何图纸：{0}".format(ex)], 0
        self.reload()
        if errors or remaining:
            msg = u"已删除 {0} 张图纸。".format(deleted)
            if errors:
                msg += u"\n\n{0} 张没有删除（仍保留在模型中）：\n{1}".format(
                    len(errors), listing(errors))
            if remaining:
                msg += u"\n\n已取消，剩余 {0} 张未删除。".format(remaining)
            dialogs.message(u"删除图纸", msg, owner=self)
        else:
            self.say(u"已删除 {0} 张图纸。".format(deleted))

    def on_add_revision(self, sender, args):
        rows = self.selected_rows()
        if not rows:
            self.say(u"先在左边打勾选图纸。")
            return
        rev_ids = list(DB.Revision.GetAllRevisionIds(doc))
        if not rev_ids:
            dialogs.message(u"加修订",
                            u"还没有任何修订，请先点「修订管理」新建。",
                            owner=self)
            return
        labels = {}
        for rid in rev_ids:
            rev = doc.GetElement(rid)
            labels[u"{0} | {1} | {2}".format(
                rev.SequenceNumber, rev.RevisionDate, rev.Description)] = rid
        choice = dialogs.pick_item(u"给 {0} 张图纸加修订".format(len(rows)),
                                   sorted(labels.keys()), owner=self)
        if not choice:
            return
        rev_id = labels[choice]
        added, skipped, errors = 0, 0, []
        try:
            with revit.Transaction(u"图纸管理：加修订"):
                for r in rows:
                    try:
                        addl = list(r.sheet.GetAdditionalRevisionIds())
                        if any(eidv(a) == eidv(rev_id) for a in addl):
                            skipped += 1
                            continue
                        addl.append(rev_id)
                        r.sheet.SetAdditionalRevisionIds(List[DB.ElementId](addl))
                        added += 1
                    except Exception as ex:
                        errors.append(u"{0}: {1}".format(r.Number, ex))
        except Exception as ex:
            added, skipped, errors = 0, 0, [u"写入模型失败，没有添加修订：{0}".format(ex)]
        self.reload()
        if errors:
            dialogs.message(u"加修订",
                            u"已为 {0} 张图纸添加修订，{1} 张失败：\n\n{2}".format(
                                added, len(errors), listing(errors)),
                            owner=self)
        else:
            self.say(u"已为 {0} 张图纸添加修订（{1} 张已有该修订）。".format(added, skipped))

    def on_revision_manager(self, sender, args):
        RevisionManager(REV_XAML).show_dialog()
        self.reload()  # Cur Rev column may have changed

    def on_sheet_sets(self, sender, args):
        action = dialogs.pick_item(
            u"图纸集",
            [u"把勾选的图纸存成图纸集",
             u"按图纸集勾选",
             u"删除图纸集"],
            owner=self, allow_filter=False)
        if not action:
            return

        if action == u"把勾选的图纸存成图纸集":
            rows = self.selected_rows()
            if not rows:
                dialogs.message(u"图纸集", u"请先勾选要放入图纸集的图纸。",
                                owner=self)
                return
            name = dialogs.ask_string(u"图纸集", u"图纸集名称", default=u"新图纸集",
                                      owner=self)
            if not name:
                return
            try:
                save_sheet_set(name, [r.sheet for r in rows])
                dialogs.message(u"图纸集",
                                u"已保存图纸集 '{0}'，共 {1} 张图纸。".format(
                                    name, len(rows)), owner=self)
            except Exception as ex:
                dialogs.message(u"图纸集",
                                u"未能保存图纸集（名称可能已存在）：\n{0}".format(ex),
                                owner=self)

        elif action == u"按图纸集勾选":
            sets = list_sheet_sets()
            if not sets:
                dialogs.message(u"图纸集", u"模型中没有图纸集。", owner=self)
                return
            choice = dialogs.pick_item(u"选图纸集", sorted(sets.keys()),
                                       owner=self)
            if not choice:
                return
            ids = sheets_in_set(sets[choice])
            for r in self.all_rows:
                r.Selected = (eidv(r.sheet.Id) in ids)
            self.say(u"已按图纸集 '{0}' 勾选 {1} 张图纸。".format(
                choice, len(self.selected_rows())))

        elif action == u"删除图纸集":
            sets = list_sheet_sets()
            if not sets:
                dialogs.message(u"图纸集", u"模型中没有图纸集。", owner=self)
                return
            choice = dialogs.pick_item(u"删除哪个图纸集？", sorted(sets.keys()),
                                       owner=self)
            if not choice:
                return
            try:
                with revit.Transaction(u"图纸管理：删除图纸集"):
                    doc.Delete(sets[choice].Id)
            except Exception as ex:
                dialogs.message(u"图纸集",
                                u"无法删除图纸集 '{0}'：{1}".format(choice, ex),
                                owner=self)
                return
            self.say(u"已删除图纸集 '{0}'。".format(choice))

    def on_export(self, sender, args):
        rows = self.selected_rows()
        if not rows:
            self.say(u"先在左边打勾选要导出的图纸。")
            return
        vals = dialogs.ask_form(
            u"导出 PDF（{0} 张）".format(len(rows)),
            [{"key": "mode", "label": u"方式", "type": "choice",
              "choices": [u"每张图纸一个 PDF", u"合并成一个 PDF"],
              "default": CFG["mode"]},
             {"key": "template", "label": u"单张的文件名",
              "default": CFG["template"],
              "hint": u"可用：{number} 图号、{name} 图名、{rev} 修订、{project} 项目名、{date} 日期"},
             {"key": "combined", "label": u"合并时的文件名",
              "default": u"{0}_{1}".format(sanitize(doc.Title),
                                           DateTime.Now.ToString("yyyy-MM-dd"))}],
            owner=self, ok_label=u"选文件夹并导出")
        if not vals:
            return
        folder = forms.pick_folder(title=u"导出到哪个文件夹")
        if not folder:
            return
        CFG.update({"mode": vals["mode"], "template": vals["template"] or DEFAULTS["template"], "folder": folder})
        prefs.save("sheet-manager", CFG)

        sheets = [r.sheet for r in rows]
        done, fail = [], []
        processed, cancelled = 0, False
        try:
            if vals["mode"] == u"每张图纸一个 PDF":
                template = CFG["template"]
                with forms.ProgressBar(title=u"正在导出 PDF... ({value}/{max_value})",
                                       cancellable=True) as pb:
                    for s in sheets:
                        if pb.cancelled:
                            cancelled = True
                            break
                        ok_files, bad = export_pdf(doc, [s], folder, template=template)
                        done.extend(ok_files)
                        fail.extend(bad)
                        processed += 1
                        pb.update_progress(processed, len(sheets))
            else:
                # one Revit call for the whole set, so it cannot be cancelled part way
                with forms.ProgressBar(title=u"正在导出合并 PDF，请稍候（无法中途取消）...",
                                       cancellable=False):
                    done, fail = export_pdf(doc, sheets, folder, combine=True,
                                            combined_name=vals["combined"])
        except Exception as ex:
            fail.append(u"导出中断：{0}".format(ex))

        msg = u"已导出 {0} 个文件到:\n{1}".format(len(done), folder)
        if cancelled:
            msg += u"\n\n已取消，未导出 {0} 张图纸。".format(len(sheets) - processed)
        if fail:
            msg += u"\n\n失败 {0} 项:\n{1}".format(len(fail), listing(fail))
        if fail or cancelled:
            dialogs.message(u"导出 PDF", msg, owner=self)
        else:
            self.say(u"已导出 {0} 个文件到 {1}".format(len(done), folder))
        if CFG["open_after"] and done:
            open_path(folder)

    def on_export_csv(self, sender, args):
        path = forms.save_file(file_ext="csv")
        if not path:
            return
        staged = len(self.staged_rows())
        try:
            with codecs.open(path, "w", "utf-8-sig") as f:
                f.write(u"图号,图名,当前修订,视图数,占位\r\n")
                for r in self.all_rows:
                    f.write(u'"{0}","{1}","{2}",{3},{4}\r\n'.format(
                        csv_cell(r.Number), csv_cell(r.Name), csv_cell(r.CurrentRev),
                        r.ViewCount, r.IsPlaceholder))
        except Exception as ex:
            dialogs.message(u"导出清单",
                            u"无法写入 CSV（文件可能正被 Excel 打开）：\n{0}".format(ex),
                            owner=self)
            return
        msg = u"已导出 {0} 张图纸到:\n{1}".format(len(self.all_rows), path)
        if staged:
            msg += u"\n\n注意：有 {0} 项修改尚未写入模型，CSV 中是表格里的新值。".format(staged)
        dialogs.message(u"导出清单", msg, owner=self)


if not doc:
    forms.alert(u"请先打开一个 Revit 文档。", exitscript=True)

_window = SheetManagerWindow(XAML)
safe.show(_window)

# 模态窗口开着时切不了视图，关掉以后再打开
if _window.open_sheet is not None:
    try:
        revit.uidoc.ActiveView = _window.open_sheet
    except Exception as ex:
        forms.alert(u"打不开这张图纸：{0}".format(ex))
