# -*- coding: utf-8 -*-
"""天河落为 Revit 2018~2023 补的兼容层：ElementId 取整数（2024 起才有 .Value，更早只有 .IntegerValue，2026 删了 .IntegerValue）。"""


def eidv(eid):
    """ElementId -> int；None 返回 -1。"""
    if eid is None:
        return -1
    try:
        return int(eid.Value)
    except AttributeError:
        return int(eid.IntegerValue)
