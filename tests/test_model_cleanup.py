# -*- coding: utf-8 -*-
"""模型清理瘦身：用假的 Revit 跑完整流程。假对象被删后，读任何属性都报 Revit 那句
"The referenced object is not valid"，用来防止再出现「删完还去读旧对象」。
用法：python tests/test_model_cleanup.py [script.py 路径]"""
import copy, pathlib, sys, types

ROOT = pathlib.Path(__file__).resolve().parent.parent
SCRIPT = pathlib.Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "python-src/model-cleanup/script.py"
INVALID = "The referenced object is not valid, possibly because it has been deleted from the database, or its creation was undone."
fails = []


def check(name, ok, info=""):
    print(("PASS " if ok else "FAIL ") + name + ("" if ok else "  %s" % (info,)))
    if not ok:
        fails.append(name)


class Id(object):
    def __init__(self, v): self.v = v


class Guid(object):
    def __init__(self, s): self.s = s
    def __eq__(self, o): return self.s == o.s
    def __ne__(self, o): return self.s != o.s


class NS(object):
    def __init__(self, **k): self.__dict__.update(k)


class XYZ(object):
    def __init__(self, x, y, z): self.X, self.Y, self.Z = x, y, z


class Element(object):
    def __init__(self, doc, v, **k):
        self.__dict__["_d"] = dict(doc=doc, v=v, Pinned=False, Category=NS(Name="类别", Id=Id(-5)), GroupId=Id(-1), Location=None, **k)
        doc.live[v] = self

    def __getattr__(self, a):
        d = self.__dict__["_d"]
        if d["doc"].live.get(d["v"]) is not self:
            raise Exception(INVALID)
        if a == "Id":
            return Id(d["v"])
        if a in d:
            return d[a]
        raise AttributeError(a)

    def get_BoundingBox(self, _v):
        self.Id
        return NS(Min=XYZ(0, 0, 0), Max=XYZ(1, 1, 1))


for _n, _val in (("LevelId", -1), ("OwnerViewId", -1), ("CreatedPhaseId", 1), ("DemolishedPhaseId", -1)):
    setattr(Element, _n, property(lambda s, v=_val: (s.Id, Id(v))[1]))
Element.GetTypeId = lambda s: Id(7)


class View(Element): pass
class Family(Element): pass
class FamilyInstance(Element): pass
class SpatialElement(Element): pass
class Grid(Element): pass
class ReferencePlane(Element): pass
class CurveElement(Element): pass


class Line(object):
    def __init__(self, a, b): self.a, self.b = a, b
    Length = property(lambda s: ((s.a.X - s.b.X) ** 2 + (s.a.Y - s.b.Y) ** 2) ** .5)
    def GetEndPoint(self, i): return (self.a, self.b)[i]
    @staticmethod
    def CreateBound(a, b): return Line(a, b)


class LocationCurve(object):
    def __init__(self, c): self.Curve = c


class Doc(object):
    IsFamilyDocument = IsReadOnly = False

    def __init__(self):
        self.live, self.cascade, self.refuse, self.commit_error, self.warnings, self.unused = {}, {}, set(), set(), [], []
        self.locked, self.release, self.open_tx, self.open_group, self.undo, self.touched = set(), {}, None, None, 0, set()

    def GetElement(self, i): return self.live.get(i.v)

    def GetWarnings(self):
        return [w for w in self.warnings if all(i in self.live for i in w.ids)]

    def Delete(self, arg):
        assert self.open_tx, "没有事务就改模型"
        ids = [arg.v] if isinstance(arg, Id) else [i.v for i in arg]
        for v in ids:
            if v not in self.live:
                raise Exception(INVALID)
            if v in self.refuse:
                raise Exception("ElementId cannot be deleted.\n   at X")
        for v in ids:
            for x in [v] + self.cascade.get(v, []):
                self.live.pop(x, None)
                self.touched.add(x)


class Transaction(object):
    def __init__(self, doc, name): self.doc, self.pre, self.state = doc, None, 0
    def GetFailureHandlingOptions(self):
        me = self
        return NS(SetFailuresPreprocessor=lambda p: setattr(me, "pre", p), SetClearAfterRollback=lambda b: None, SetForcedModalHandling=lambda b: None)
    def SetFailureHandlingOptions(self, o): pass
    def Start(self):
        assert self.doc.open_tx is None
        self.doc.open_tx, self.saved, self.state = self, dict(self.doc.live), 1
        self.doc.touched = set()
    def HasStarted(self): return self.state > 0
    def HasEnded(self): return self.state == 2
    def RollBack(self):
        self.doc.live, self.doc.open_tx, self.state = self.saved, None, 2
    def Commit(self):
        if self.doc.touched & self.doc.commit_error:
            msg = NS(GetSeverity=lambda: "Error", GetDescriptionText=lambda: "提交时报错")
            if self.pre is None or self.pre.PreprocessFailures(NS(GetFailureMessages=lambda: [msg])) == "rollback":
                self.RollBack()
                return "RolledBack"
        self.doc.open_tx, self.state = None, 2
        if self.doc.open_group is None:
            self.doc.undo += 1
        return "Committed"


class SubTransaction(object):
    def __init__(self, doc): self.doc = doc
    def Start(self): self.saved = dict(self.doc.live), set(self.doc.touched)
    def Commit(self): pass
    def RollBack(self): self.doc.live, self.doc.touched = self.saved


class TransactionGroup(object):
    def __init__(self, doc, name): self.doc = doc
    def Start(self): self.doc.open_group, self.saved = self, dict(self.doc.live)
    def Assimilate(self): self.doc.open_group = None; self.doc.undo += 1
    def RollBack(self): self.doc.open_group, self.doc.live = None, self.saved


class Tx(object):          # revit.Transaction：旧版用的 with 写法
    def __init__(self, name): pass
    def __enter__(self): self.t = Transaction(REVIT.doc, ""); self.t.Start()
    def __exit__(self, et, ev, tb):
        self.t.RollBack() if et else self.t.Commit()
        return False


class NetList(list):
    def __class_getitem__(cls, _t): return cls
    Add = list.append
    Count = property(len)


class Collector(object):
    def __init__(self, doc): self.items = list(doc.live.values())
    def OfClass(self, c): self.items = [e for e in self.items if isinstance(e, c)]; return self
    def WhereElementIsNotElementType(self): return self
    def __iter__(self): return iter(self.items)


class Adviser(object):
    def GetAllRuleIds(self): return [NS(Guid=Guid("e8c63650-70b7-435a-9010-ec97660c1bda"))]
    def ExecuteRules(self, doc, rules):
        ids = [v for v in doc.unused if v in doc.live]
        for gone, freed in doc.release.items():
            if gone not in doc.live:
                ids += [v for v in freed if v in doc.live]
        return [NS(GetFailingElements=lambda: [Id(v) for v in ids])]


def move(doc, eid, *_a):
    assert doc.open_tx
    doc.GetElement(eid).Id
    if eid.v in doc.refuse:
        raise Exception("Can't move")


Element.Name = property(lambda s: (s.Id, "名称%d" % s.Id.v)[1])
Elem = type("Elem", (), {"Name": NS(GetValue=lambda e: e.Name)})
DUP = Guid("dup")
DB = NS(DocumentValidation=NS(CanDeleteElement=lambda d, i: i.v not in d.locked), Element=Elem, View=View, Family=Family, FamilyInstance=FamilyInstance, SpatialElement=SpatialElement, Grid=Grid,
        ReferencePlane=ReferencePlane, CurveElement=CurveElement, Line=Line, LocationCurve=LocationCurve, XYZ=XYZ, ElementId=Id,
        BuiltInCategory=NS(), Transaction=Transaction, SubTransaction=SubTransaction, TransactionGroup=TransactionGroup,
        TransactionStatus=NS(Committed="Committed"), IFailuresPreprocessor=object, FailureSeverity=NS(Warning="Warning"),
        FailureProcessingResult=NS(ProceedWithRollBack="rollback", Continue="continue"), FilteredElementCollector=Collector,
        PerformanceAdviser=NS(GetPerformanceAdviser=Adviser), PerformanceAdviserRuleId=object,
        BuiltInFailures=NS(OverlapFailures=NS(DuplicateInstances=NS(Guid=DUP))),
        ElementTransformUtils=NS(MoveElement=move, RotateElement=move),
        JoinGeometryUtils=NS(AreElementsJoined=lambda d, a, b: (a.Id, b.Id) and True, UnjoinGeometry=lambda d, a, b: None))
REVIT = NS(doc=None, Transaction=Tx)
alerts, choice = [], {}


def alert(msg, **k):
    alerts.append(msg)
    return True


FORMS = NS(alert=alert, CommandSwitchWindow=NS(show=lambda *a, **k: choice["mode"]),
           SelectFromList=NS(show=lambda items, **k: list(items)))


def load():
    mods = {"clr": types.ModuleType("clr"), "System": types.ModuleType("System"),
            "System.Collections": types.ModuleType("c"), "System.Collections.Generic": types.ModuleType("g"), "pyrevit": types.ModuleType("p")}
    mods["System"].Guid = Guid
    mods["System.Collections.Generic"].List = NetList
    mods["pyrevit"].revit, mods["pyrevit"].DB, mods["pyrevit"].forms = REVIT, DB, FORMS
    sys.modules.update(mods)
    ns = {"__name__": "x", "thl_eid": lambda i: -1 if i is None else i.v, "thl_make_eid": Id}
    exec(compile(SCRIPT.read_text(encoding="utf-8"), str(SCRIPT), "exec"), ns)
    return ns


def warn(doc, text, ids, guid="w"):
    doc.warnings.append(NS(ids=ids, GetFailureDefinitionId=lambda: NS(Guid=Guid(guid)), GetDescriptionText=lambda: text,
                           GetFailingElements=lambda: [Id(i) for i in ids], GetAdditionalElements=lambda: []))


def run(doc, mode):
    REVIT.doc, choice["mode"] = doc, mode
    del alerts[:]
    load()["main"]()
    return alerts[-1]


# 1. 用户遇到的情况：清未使用项，删族会连带删掉它的类型，删完还释放出新的未使用项
d = Doc()
for v in range(1, 9): Element(d, v)
d.unused, d.cascade, d.release = [1, 2, 3, 4], {1: [2]}, {4: [5]}
m = run(d, "只清未使用项")
check("连带删除不再报错", "清理完成" in m, m)
check("释放出来的也清了，用着的没动", sorted(d.live) == [6, 7, 8], sorted(d.live))
check("只算一步撤销", d.undo == 1, d.undo)

# 2. 一项直接删不掉、一项提交时才报错：都只跳过自己
d = Doc()
for v in range(1, 11): Element(d, v)
d.unused, d.refuse, d.commit_error, d.locked = list(range(1, 10)), {3}, {7}, {5}
m = run(d, "只清未使用项")
check("删不掉的跳过，其余照删", sorted(d.live) == [3, 5, 7, 10], sorted(d.live))
check("说明是哪个、为什么", "[3]：ElementId cannot be deleted." in m and "[7]：提交时报错" in m and "[5]：Revit 不允许删除" in m and "6 个" in m, m)
check("跳过后仍是一步撤销", d.undo == 1, d.undo)

# 3. 全部清理：删重复图元时连带删掉了清除清单里的项
d = Doc()
for v in range(1, 7): Element(d, v)
warn(d, "", [1, 2], "dup"); warn(d, "", [2, 3], "dup")
d.cascade, d.unused = {2: [5]}, [5, 6]
m = run(d, "全部清理")
check("全部清理", "清理完成" in m and 1 in d.live and not {2, 5, 6} & set(d.live), (m, sorted(d.live)))

# 4. 全都删不掉：模型不变、不留撤销记录
d = Doc()
Element(d, 1); d.unused, d.refuse = [1], {1}
m = run(d, "只清未使用项")
check("全删不掉时模型不变", sorted(d.live) == [1] and d.undo == 0 and "没处理成" in m, (m, d.undo))

# 5. 处理其它警告：每一类都跑一遍，互相连带
d = Doc()
ln = lambda a, b: LocationCurve(Line(XYZ(a, 0, 0), XYZ(b, 0, 0)))
for v in range(1, 40): Element(d, v)
for v, (a, b) in {1: (0, 10), 2: (2, 5), 3: (0, 10), 4: (3, 4)}.items(): d.live[v]._d["Location"] = ln(a, b)
for v in (10, 11, 12, 13): SpatialElement(d, v)
FamilyInstance(d, 30, Host=d.live[21])
warn(d, "线重叠", [1, 2]); warn(d, "线重叠", [3, 4])
warn(d, "多个房间在同一闭合区域", [10, 11]); warn(d, "房间不在闭合区域", [12, 13])
warn(d, "已连接，但不相交", [15, 16]); warn(d, "线稍微偏离轴", [17]); warn(d, "房间标记在房间之外", [18])
warn(d, "没见过的警告", [20, 21]); warn(d, "没见过的警告", [22, 23]); warn(d, "没见过的警告", [23, 24])
d.cascade = {12: [13], 23: [24]}
m = run(d, "处理其它警告")
check("警告处理完成", "处理完成" in m and "失败" not in m, m)
check("线重叠计数正确", "线重叠：处理 2 处" in m, m)
check("该删的删、该留的留", not {2, 4, 11, 12, 13, 23, 24} & set(d.live) and {1, 3, 10, 20, 22, 30} <= set(d.live), sorted(d.live))
check("带门窗依附的不删", 21 in d.live and 30 in d.live)
check("警告处理一步撤销", d.undo == 1, d.undo)

print("\n" + ("有 %d 项没过" % len(fails) if fails else "全部通过"))
sys.exit(1 if fails else 0)
