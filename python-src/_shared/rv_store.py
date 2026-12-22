# ---- rv_store（天河落共用片段，打包时内联进脚本）---------------------------------
# 把一小段 JSON 文字存在图元身上（扩展存储），下次打开模型还能读回来。先 include compat.py；脚本里已有 DB、System。
from Autodesk.Revit.DB import ExtensibleStorage as _rs_ES


def _rs_schema(guid, name):
    g = System.Guid(guid)
    s = _rs_ES.Schema.Lookup(g)
    if s is not None:
        return s
    b = _rs_ES.SchemaBuilder(g)
    b.SetReadAccessLevel(_rs_ES.AccessLevel.Public)
    b.SetWriteAccessLevel(_rs_ES.AccessLevel.Public)
    b.SetSchemaName(name)
    b.AddSimpleField('json', clr.GetClrType(System.String))
    return b.Finish()


def rs_put(e, guid, name, text):
    s = _rs_schema(guid, name)
    ent = _rs_ES.Entity(s)
    ent.Set[System.String](s.GetField('json'), text)
    e.SetEntity(ent)


def rs_get(e, guid):
    """没存过返回空串。"""
    s = _rs_ES.Schema.Lookup(System.Guid(guid))
    if s is None:
        return ''
    ent = e.GetEntity(s)
    if ent is None or not ent.IsValid():
        return ''
    return ent.Get[System.String](s.GetField('json')) or ''
# ---- rv_store 结束 --------------------------------------------------------------
