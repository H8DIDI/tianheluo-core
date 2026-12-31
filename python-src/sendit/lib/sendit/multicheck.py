# -*- coding: utf-8 -*-
"""Shift / Ctrl 选中多行后，勾一个就一起勾、取消一个就一起取消（空格键同样）。

表格的行对象要有可读写的 Selected 属性；勾选框放在第一列。"""

from System.Windows.Controls import CheckBox, DataGridCell, TextBox
from System.Windows.Input import Key
from System.Windows.Media import VisualTreeHelper


def _up(node, kind):
    while node is not None:
        if isinstance(node, kind):
            return node
        try:
            node = VisualTreeHelper.GetParent(node)
        except Exception:
            return None  # 不在可视树里的东西（如文字内部的 Run）
    return None


def _toggle(grid, row):
    """row 在多选里就整批改成和它点完之后一样的状态；返回是否处理了。"""
    picked = list(grid.SelectedItems)
    if len(picked) < 2 or row not in picked:
        return False
    state = not row.Selected
    for item in picked:
        item.Selected = state
    return True


def attach(grid):
    def on_mouse(sender, args):
        box = _up(args.OriginalSource, CheckBox)
        if box is None:
            return
        cell = _up(box, DataGridCell)
        if cell is None or cell.Column.DisplayIndex != 0:
            return
        if _toggle(grid, box.DataContext):
            args.Handled = True  # 不让这一下点击把多选清掉

    def on_key(sender, args):
        if args.Key != Key.Space or isinstance(args.OriginalSource, TextBox):
            return
        row = grid.CurrentItem
        if row is not None and _toggle(grid, row):
            args.Handled = True

    grid.PreviewMouseLeftButtonDown += on_mouse
    grid.PreviewKeyDown += on_key
