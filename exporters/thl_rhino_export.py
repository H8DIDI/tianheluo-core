# -*- coding: utf-8 -*-
# 天河落 · 犀牛 Rhino 导出到 Revit（导出包）  v0.1.0   MIT License
#
# 用法：犀牛 7 / 8 里输入命令 RunPythonScript（犀牛 8 也可以用 ScriptEditor），选本文件运行。
#       选中要导出的物体 → 选导出方式 → 选文件夹。
#       然后在 Revit 里运行天河落插件「SU/犀牛转族」→「选 SU/犀牛导出包文件夹」。
# 导出内容：每个族一个 OBJ（毫米、Z 朝上）+ 材质颜色 + manifest.json：
#   物体名称、图层、属性用户文字（Attribute User Text）、块定义名称/描述/用户文字 → Revit 族参数；
#   同一个块的多个实例用户文字不同 → Revit 里的多个族类型。块按块定义原点导出（= 族插入点）。
# 只读模型，不修改犀牛文件。
from __future__ import print_function
import io
import json
import os
import re

import Rhino
import rhinoscriptsyntax as rs
import scriptcontext as sc

VERSION = u"0.1.0"


def safe(name):
    s = re.sub(u'[\\\\/:*?"<>|\\r\\n\\t]', u"_", u"%s" % (name or u"")).strip()
    return (s or u"物体")[:80]


def user_strings(obj):
    out = {}
    try:
        nvc = obj.GetUserStrings()
        for k in nvc.AllKeys:
            out[u"%s" % k] = u"%s" % nvc[k]
    except Exception:
        pass
    return out


def to_meshes(geo):
    mp = Rhino.Geometry.MeshingParameters.Default
    if isinstance(geo, Rhino.Geometry.Mesh):
        return [geo]
    if isinstance(geo, Rhino.Geometry.Extrusion):
        geo = geo.ToBrep()
    if isinstance(geo, Rhino.Geometry.Surface):
        geo = geo.ToBrep()
    if isinstance(geo, Rhino.Geometry.Brep):
        ms = Rhino.Geometry.Mesh.CreateFromBrep(geo, mp)
        return list(ms) if ms else []
    try:
        if isinstance(geo, Rhino.Geometry.SubD):
            m = Rhino.Geometry.Mesh.CreateFromSubD(geo, 2)
            return [m] if m else []
    except Exception:
        pass
    return []


def color_of(obj):
    doc = sc.doc
    try:
        idx = obj.Attributes.MaterialIndex
        src = obj.Attributes.MaterialSource
        if src == Rhino.DocObjects.ObjectMaterialSource.MaterialFromLayer:
            idx = doc.Layers[obj.Attributes.LayerIndex].RenderMaterialIndex
        if idx >= 0:
            m = doc.Materials[idx]
            c = m.DiffuseColor
            return (m.Name or u"材质%d" % idx), (c.R, c.G, c.B, 1.0 - m.Transparency)
    except Exception:
        pass
    try:
        c = obj.Attributes.DrawColor(doc)
    except Exception:
        c = doc.Layers[obj.Attributes.LayerIndex].Color
    return u"颜色_%02X%02X%02X" % (c.R, c.G, c.B), (c.R, c.G, c.B, 1.0)


class Acc(object):
    def __init__(self, scale):
        self.scale = scale
        self.verts, self.index, self.groups, self.mats = [], {}, {}, {}

    def vid(self, p):
        key = (round(p.X * self.scale, 2), round(p.Y * self.scale, 2), round(p.Z * self.scale, 2))
        i = self.index.get(key)
        if i is None:
            i = len(self.verts)
            self.index[key] = i
            self.verts.append(key)
        return i

    def add_obj(self, obj, xform):
        geo = obj.Geometry
        if isinstance(geo, Rhino.Geometry.InstanceReferenceGeometry):
            idef = sc.doc.InstanceDefinitions.FindId(geo.ParentIdefId)
            if idef is not None:
                x2 = xform * geo.Xform
                for sub in idef.GetObjects():
                    self.add_obj(sub, x2)
            return
        name, rgba = color_of(obj)
        self.mats.setdefault(name, rgba)
        lst = self.groups.setdefault(name, [])
        for m in to_meshes(geo):
            m = m.DuplicateMesh()
            m.Transform(xform)
            ids = [self.vid(m.Vertices[i]) for i in range(m.Vertices.Count)]
            for f in m.Faces:
                tris = [(f.A, f.B, f.C)] + ([(f.A, f.C, f.D)] if f.IsQuad else [])
                for a, b, c in tris:
                    t = (ids[a], ids[b], ids[c])
                    if len(set(t)) == 3:
                        lst.append(t)

    def write(self, folder, base):
        obj_name, mtl_name = base + u".obj", base + u".mtl"
        with io.open(os.path.join(folder, mtl_name), "w", encoding="utf-8") as f:
            for n, c in self.mats.items():
                f.write(u"newmtl %s\nKd %.4f %.4f %.4f\nd %.3f\n\n" % (n, c[0] / 255.0, c[1] / 255.0, c[2] / 255.0, c[3]))
        with io.open(os.path.join(folder, obj_name), "w", encoding="utf-8") as f:
            f.write(u"# 天河落 犀牛导出（毫米，Z 朝上）\nmtllib %s\n" % mtl_name)
            for v in self.verts:
                f.write(u"v %.2f %.2f %.2f\n" % v)
            for g, tris in self.groups.items():
                if not tris:
                    continue
                f.write(u"usemtl %s\n" % g)
                for a, b, c in tris:
                    f.write(u"f %d %d %d\n" % (a + 1, b + 1, c + 1))
        return obj_name


def main():
    ids = rs.GetObjects(u"选择要导出到 Revit 的物体（块按块定义各导出一个族）", preselect=True)
    if not ids:
        return
    mode = rs.ListBox([u"块按块定义各一个族，其余每个物体各一个族", u"选中的全部合成一个族"], u"怎么分成 Revit 族？",
                      u"天河落导出", u"块按块定义各一个族，其余每个物体各一个族")
    if not mode:
        return
    folder = rs.BrowseForFolder(message=u"导出包存到哪个文件夹（建议新建一个空文件夹）")
    if not folder:
        return
    scale = Rhino.RhinoMath.UnitScale(sc.doc.ModelUnitSystem, Rhino.UnitSystem.Millimeters)
    objs = [sc.doc.Objects.FindId(i) for i in ids]
    objs = [o for o in objs if o is not None]
    items, used = [], {}

    def base_name(n):
        b = safe(n)
        if b in used:
            used[b] += 1
            b = u"%s_%d" % (b, used[b])
        else:
            used[b] = 1
        return b

    ident = Rhino.Geometry.Transform.Identity
    src = os.path.basename(sc.doc.Path or u"") if sc.doc.Path else u""
    if mode.startswith(u"选中的全部"):
        acc = Acc(scale)
        params = {}
        for o in objs:
            acc.add_obj(o, ident)
            params.update(user_strings(o.Attributes))
        if acc.verts:
            nm = os.path.splitext(src)[0] or u"犀牛模型"
            items.append({u"name": nm, u"obj": acc.write(folder, base_name(nm)), u"params": params, u"types": [],
                          u"source_file": src})
    else:
        blocks = {}
        for o in objs:
            g = o.Geometry
            if isinstance(g, Rhino.Geometry.InstanceReferenceGeometry):
                blocks.setdefault(g.ParentIdefId, []).append(o)
                continue
            acc = Acc(scale)
            acc.add_obj(o, ident)
            if not acc.verts:
                continue
            nm = o.Attributes.Name or u"%s_%s" % (sc.doc.Layers[o.Attributes.LayerIndex].Name, o.ObjectType)
            params = user_strings(o.Attributes)
            params[u"图层"] = sc.doc.Layers[o.Attributes.LayerIndex].FullPath
            items.append({u"name": nm, u"obj": acc.write(folder, base_name(nm)), u"params": params, u"types": [],
                          u"source_file": src})
        for idef_id, insts in blocks.items():
            idef = sc.doc.InstanceDefinitions.FindId(idef_id)
            if idef is None:
                continue
            acc = Acc(scale)
            for sub in idef.GetObjects():
                acc.add_obj(sub, ident)
            if not acc.verts:
                continue
            params = {u"块名": idef.Name}
            if idef.Description:
                params[u"描述"] = idef.Description
            params.update(user_strings(idef))
            types, seen = [], set()
            for inst in insts:
                us = user_strings(inst.Attributes)
                sig = json.dumps(sorted(us.items()))
                if sig in seen:
                    continue
                seen.add(sig)
                types.append({u"name": inst.Attributes.Name or u"%s %d" % (idef.Name, len(types) + 1), u"params": us})
            if len(types) == 1:
                params.update(types[0][u"params"])
                types = []
            items.append({u"name": idef.Name, u"obj": acc.write(folder, base_name(idef.Name)), u"params": params,
                          u"types": types, u"source_file": src})
    man = {u"format": u"thl-model-pack", u"version": 1, u"source": u"rhino", u"source_version": u"%s" % Rhino.RhinoApp.Version,
           u"exporter": VERSION, u"unit": u"mm", u"up": u"z", u"origin": u"component", u"file": src, u"items": items}
    with io.open(os.path.join(folder, u"manifest.json"), "w", encoding="utf-8") as f:
        f.write(u"%s" % json.dumps(man, ensure_ascii=False, indent=1))
    rs.MessageBox(u"导出了 %d 个到：\n%s\n\n在 Revit 里运行天河落插件「SU/犀牛转族」→「选 SU/犀牛导出包文件夹」，选这个文件夹。" % (len(items), folder),
                  0, u"天河落导出")


if __name__ == "__main__":
    main()
