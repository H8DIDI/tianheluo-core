# ---- family_slot（天河落共用片段，打包时内联进脚本）------------------------------
# 「用自己的族」：每个用途（槽位）可以选项目里的族、当场载入 .rfa，把插件算出来的尺寸对应到族里的参数名，
# 再补几个固定参数、转角和偏移；窗口右边用真实的族几何预览（在事务里试放一个、取完几何就回滚，不留东西）。
# 依赖 compat、form_fit、scene3d、view3d；脚本里已有 DB、math、clr、List。
# 槽位 dict：key、label、sems [(键, 名称, [常见参数名…])]、sample {键: mm}、builtin 函数(值) -> 零件表（没有可省）、
#            scene 函数(场景, 值)：往预览里加管线等参照物（可省）、cats 允许的类别 [BuiltInCategory]（可省）。
# 配置 dict（可直接存 JSON）：src auto|builtin|family、family、type、map {键: 族参数名}、extra ["参数=值"]、rot、dx、dy、dz。
import clr as _FS_clr
import System as _FSS
import System.Windows.Forms as _FSW
import System.Drawing as _FSD

FS_EMPTY = {"src": "auto", "family": "", "type": "", "map": {}, "extra": [], "rot": 0.0, "dx": 0.0, "dy": 0.0, "dz": 0.0}
_FS_MM = 1.0 / 304.8


def fs_cfg(d):
    c = dict(FS_EMPTY)
    c["map"], c["extra"] = {}, []
    c.update(d or {})
    return c


def fs_guess(names, cands):
    """在族参数名里找最像的：先整名相同，再忽略大小写相同，再看包含。找不到返回空串。"""
    low = dict((n.lower(), n) for n in names)
    for c in cands:
        if c in names:
            return c
    for c in cands:
        if c.lower() in low:
            return low[c.lower()]
    for c in cands:
        if len(c) >= 2:
            hit = sorted((n for n in names if c.lower() in n.lower()), key=len)
            if hit:
                return hit[0]
    return u""


def fs_parse_extra(lines):
    """「参数=值」每行一条 → [(参数, 值文字)]；写错的行抛 ValueError。"""
    out = []
    for ln in lines or []:
        s = (u"%s" % ln).replace(u"＝", u"=").strip()
        if not s:
            continue
        if u"=" not in s or not s.split(u"=", 1)[0].strip():
            raise ValueError(u"固定参数「%s」要写成 参数名=值，长度按 mm 填。" % ln)
        a, b = s.split(u"=", 1)
        out.append((a.strip(), b.strip()))
    return out


class FsLoadOpts(DB.IFamilyLoadOptions):
    """重新载入同名族：用文件里的新图形，保留项目里已有类型的参数值。"""
    def OnFamilyFound(self, familyInUse, overwriteParameterValues):
        overwriteParameterValues.Value = False
        return True

    def OnSharedFamilyFound(self, sharedFamily, familyInUse, source, overwriteParameterValues):
        source.Value = DB.FamilySource.Family
        overwriteParameterValues.Value = False
        return True


class _FsFails(DB.IFailuresPreprocessor):
    def PreprocessFailures(self, acc):
        for m in list(acc.GetFailureMessages()):
            if m.GetSeverity() == DB.FailureSeverity.Warning:
                acc.DeleteWarning(m)
        return DB.FailureProcessingResult.Continue


def _fs_tx(doc, name):
    t = DB.Transaction(doc, name)
    o = t.GetFailureHandlingOptions()
    o.SetFailuresPreprocessor(_FsFails())
    o.SetClearAfterRollback(True)
    t.SetFailureHandlingOptions(o)
    return t


def fs_usable(fam):
    """只收能直接按点放的族（基于标高的）。依附墙、楼板、面的族插件没法替你找主体。"""
    try:
        return fam.IsEditable and fam.FamilyPlacementType == DB.FamilyPlacementType.OneLevelBased
    except Exception:
        return False


def fs_families(doc, cats=None):
    """{族名: [类型名…]}，只含能按点放的模型族。"""
    ids = None if not cats else set(thl_eid(thl_make_eid(c)) for c in cats)
    out = {}
    for f in DB.FilteredElementCollector(doc).OfClass(DB.Family):
        c = f.FamilyCategory
        if c is None or c.CategoryType != DB.CategoryType.Model or not fs_usable(f):
            continue
        if ids is not None and thl_eid(c.Id) not in ids:
            continue
        ts = [fs_type_name(doc.GetElement(i)) for i in f.GetFamilySymbolIds()]
        if ts:
            out[f.Name] = sorted(ts)
    return out


def fs_type_name(sym):
    p = sym.get_Parameter(DB.BuiltInParameter.SYMBOL_NAME_PARAM)
    return (p.AsString() if p is not None else None) or u""


def fs_symbol(doc, family, type_name=u""):
    """按名字找族类型；类型名对不上时用第一个类型。没有这个族返回 None。"""
    for f in DB.FilteredElementCollector(doc).OfClass(DB.Family):
        if f.Name == family:
            syms = sorted((doc.GetElement(i) for i in f.GetFamilySymbolIds()), key=fs_type_name)
            for s in syms:
                if fs_type_name(s) == type_name:
                    return s
            return syms[0] if syms else None
    return None


def fs_load(doc, path):
    """载入 .rfa，返回族名。不能按点放的族载入后撤掉并抛 ValueError。"""
    t = _fs_tx(doc, u"载入族")
    t.Start()
    try:
        ref = _FS_clr.Reference[DB.Family]()
        ok = doc.LoadFamily(path, FsLoadOpts(), ref)
        fam = ref.Value
        if fam is None:           # 和项目里的完全一样时返回 False、不给族，按文件名找
            base = _FSS.IO.Path.GetFileNameWithoutExtension(path)
            fam = next((f for f in DB.FilteredElementCollector(doc).OfClass(DB.Family) if f.Name == base), None)
        if fam is None:
            raise ValueError(u"Revit 没有载入这个族（可能是更新版本的 Revit 存的）。")
        if not fs_usable(fam):
            raise ValueError(u"「%s」要依附墙、楼板或面，不能直接按点放。请换成「基于标高」的族（族样板选公制常规模型）。" % fam.Name)
        name = fam.Name
        t.Commit()
        return name
    except Exception:
        if t.HasStarted() and not t.HasEnded():
            t.RollBack()
        raise




def _fs_params(e):
    """能改的自定义参数名 → 参数（不含 Revit 内置的）。"""
    out = {}
    for p in e.Parameters:
        try:
            if not p.IsReadOnly and p.Definition.BuiltInParameter == DB.BuiltInParameter.INVALID:
                out[p.Definition.Name] = p
        except Exception:
            pass
    return out


def fs_set(p, val):
    """给参数赋值：数字按类型换算（长度填 mm），文字原样，材质按名字找。成功返回 True。"""
    st = p.StorageType
    if st == DB.StorageType.String:
        return p.Set((u"%g" % val) if isinstance(val, float) else u"%s" % val)
    if st == DB.StorageType.ElementId:
        doc = p.Element.Document
        m = next((x for x in DB.FilteredElementCollector(doc).OfClass(DB.Material) if x.Name == u"%s" % val), None)
        return p.Set(m.Id) if m is not None else False
    if st == DB.StorageType.Integer:
        s = (u"%s" % val).strip()
        return p.Set(1 if s in (u"是", u"真", u"开") else 0 if s in (u"否", u"假", u"关") else int(round(float(s))))
    v = float(val)
    if thl_is_spec(p.Definition, 'Length'):
        return p.Set(v * _FS_MM)
    if thl_is_spec(p.Definition, 'Number'):
        return p.Set(v)
    return p.SetValueString(u"%g" % v)          # 角度、面积、力等：按项目显示单位填


def fs_apply(doc, inst, cfg, vals):
    """把算出来的尺寸和固定参数写进实例；写在类型上的参数，自动建（或复用）一个取值相同的类型。返回没写成的参数名。"""
    want = []
    for k, name in cfg["map"].items():
        if name and vals.get(k) is not None:
            want.append((name, float(vals[k])))
    want += fs_parse_extra(cfg["extra"])
    own, bad, typ = _fs_params(inst), [], []
    for name, v in want:
        if name in own:
            try:
                if not fs_set(own[name], v):
                    bad.append(name)
            except Exception:
                bad.append(name)
        else:
            typ.append((name, v))
    if typ:
        sym = inst.Symbol
        tp = _fs_params(sym)
        use = [(n, v) for n, v in typ if n in tp]
        bad += [n for n, v in typ if n not in tp]
        if use:
            base = fs_type_name(sym).split(u" · ")[0]
            tag = u",".join(u"%s=%s" % (n, (u"%g" % v) if isinstance(v, float) else v) for n, v in sorted(use))
            for ch in u'\\:{}[]|;<>?`~':
                tag = tag.replace(ch, u"_")
            full = (base + u" · " + tag)[:240]
            hit = None
            for i in sym.Family.GetFamilySymbolIds():
                s = doc.GetElement(i)
                if fs_type_name(s) == full:
                    hit = s
            if hit is None:
                hit = sym.Duplicate(full)
                tp = _fs_params(hit)
                for n, v in use:
                    try:
                        if not fs_set(tp[n], v):
                            bad.append(n)
                    except Exception:
                        bad.append(n)
            inst.Symbol = hit
    return bad


def fs_place(doc, sym, pt, ang, level, cfg, vals):
    """在 pt（绝对坐标，英尺）按转角 ang 放一个族并写参数。返回 (实例, 没写成的参数名)。"""
    if not sym.IsActive:
        sym.Activate()
        doc.Regenerate()
    a = ang + math.radians(float(cfg["rot"]))
    dx, dy, dz = [float(cfg[k]) * _FS_MM for k in ("dx", "dy", "dz")]
    p = DB.XYZ(pt.X + dx * math.cos(ang) - dy * math.sin(ang), pt.Y + dx * math.sin(ang) + dy * math.cos(ang), pt.Z + dz)
    # 基于标高的族：Z 是相对标高的偏移，不是绝对标高（实测过，直接给绝对值会抬高一个标高）
    inst = doc.Create.NewFamilyInstance(DB.XYZ(p.X, p.Y, p.Z - level.Elevation), sym, level, DB.Structure.StructuralType.NonStructural)
    if abs(a) > 1e-9:
        DB.ElementTransformUtils.RotateElement(doc, inst.Id, DB.Line.CreateBound(p, DB.XYZ(p.X, p.Y, p.Z + 1.0)), a)
    return inst, fs_apply(doc, inst, cfg, vals)


# ---- 内置零件 → DirectShape ----
def fs_solids(parts, ang, org):
    """零件表 → Revit 实体列表。ang 弧度，org 是插入点（XYZ，英尺）。"""
    f = s3_xf(ang, (org.X * 304.8, org.Y * 304.8, org.Z * 304.8))

    def P(q):
        w = f(q)
        return DB.XYZ(w[0] * _FS_MM, w[1] * _FS_MM, w[2] * _FS_MM)

    def ext(pts, q0, q1):
        lp = DB.CurveLoop()
        for i in range(len(pts)):
            lp.Append(DB.Line.CreateBound(P(pts[i]), P(pts[(i + 1) % len(pts)])))
        d = P(q1) - P(q0)
        return DB.GeometryCreationUtilities.CreateExtrusionGeometry(List[DB.CurveLoop]([lp]), d.Normalize(), d.GetLength())
    out = []
    for q in parts:
        if q[0] == "L":
            ax, a, b = s3_frame(q[1], q[2])
            out.append(ext([s3_add(s3_add(q[1], a, x), b, y) for x, y in s3_angle_prof(q[3], q[4], q[5], q[6])], q[1], q[2]))
        elif q[0] == "R":
            c, d = P(q[1]), P(q[2]) - P(q[1])
            fr = DB.Plane.CreateByNormalAndOrigin(d.Normalize(), c)
            r = q[3] / 2.0 * _FS_MM
            lp = DB.CurveLoop()
            lp.Append(DB.Arc.Create(c, r, 0.0, math.pi, fr.XVec, fr.YVec))
            lp.Append(DB.Arc.Create(c, r, math.pi, 2.0 * math.pi, fr.XVec, fr.YVec))
            out.append(DB.GeometryCreationUtilities.CreateExtrusionGeometry(List[DB.CurveLoop]([lp]), d.Normalize(), d.GetLength()))
        elif q[0] == "B":
            (x0, y0, z0), (x1, y1, z1) = q[1], q[2]
            out.append(ext([(x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0)], (x0, y0, z0), (x0, y0, z1)))
    return out


def fs_direct(doc, parts, ang, org, name, app_id, bic=None):
    """用内置零件造一个常规模型（DirectShape）。"""
    ds = DB.DirectShape.CreateElement(doc, thl_make_eid(bic if bic is not None else DB.BuiltInCategory.OST_GenericModel))
    ds.ApplicationId = app_id
    ds.SetShape(List[DB.GeometryObject](fs_solids(parts, ang, org)))
    try:
        ds.Name = name
    except Exception:
        pass
    return ds


# ---- 真实族几何 → 预览 ----
def _fs_walk(doc, geo, scene, org):
    for g in geo:
        if isinstance(g, DB.GeometryInstance):
            _fs_walk(doc, g.GetInstanceGeometry(), scene, org)
            continue
        meshes = []
        if isinstance(g, DB.Solid):
            meshes = [(fc.Triangulate(0.4), fc.MaterialElementId) for fc in g.Faces]
        elif isinstance(g, DB.Mesh):
            meshes = [(g, g.MaterialElementId)]
        for m, mid in meshes:
            if m is None:
                continue
            col = S3_STEEL
            mat = doc.GetElement(mid)
            if isinstance(mat, DB.Material) and mat.Color.IsValid:
                c = mat.Color
                col = (c.Red / 255.0, c.Green / 255.0, c.Blue / 255.0)
                if max(col) < 0.25:
                    col = S3_STEEL          # 默认的黑色材质在预览里看不清
            vs = [((v.X - org.X) * 304.8, (v.Y - org.Y) * 304.8, (v.Z - org.Z) * 304.8) for v in m.Vertices]
            ts = []
            for i in range(m.NumTriangles):
                t = m.get_Triangle(i)
                ts.append((int(t.get_Index(0)), int(t.get_Index(1)), int(t.get_Index(2))))
            scene.mesh(vs, ts, col)


def fs_probe(doc, cfg, vals, scene=None):
    """试放一个再撤销。scene 给了就把真实几何加进去；返回 (参数名列表, 没写成的参数名)。模型不会留下任何改动。"""
    sym = fs_symbol(doc, cfg["family"], cfg["type"])
    if sym is None:
        raise ValueError(u"项目里没有族「%s」，请重新载入。" % cfg["family"])
    lv = next(iter(DB.FilteredElementCollector(doc).OfClass(DB.Level)), None)
    if lv is None:
        raise ValueError(u"项目里没有标高。")
    t = _fs_tx(doc, u"预览族（会撤销）")
    t.Start()
    try:
        org = DB.XYZ(0, 0, lv.Elevation)
        inst, bad = fs_place(doc, sym, org, 0.0, lv, cfg, vals)
        doc.Regenerate()
        names = set(_fs_params(inst)) | set(_fs_params(inst.Symbol))
        if scene is not None:
            o = DB.Options()
            o.DetailLevel = DB.ViewDetailLevel.Fine
            _fs_walk(doc, inst.get_Geometry(o), scene, org)
        return sorted(names), bad
    finally:
        t.RollBack()


def fs_preview(doc, slot, cfg, vals):
    """一个槽位的预览场景：自己的族用真实几何，内置的用零件表。"""
    sc = S3Scene()
    if cfg["src"] == "family" and cfg["family"]:
        names, bad = fs_probe(doc, cfg, vals, sc)
        sc.note = u"真实族几何：%s" % cfg["family"]
        if bad:
            sc.note += u"\n没写成的参数：%s（公式控制、只读或名字不对）" % u"、".join(sorted(set(bad)))
        if sc.count() == 0:
            sc.note += u"\n这个族在精细程度「精细」下没有实体。"
    elif slot.get("builtin"):
        s3_parts(sc, slot["builtin"](vals))
        sc.note = u"内置简易支架（常规模型，按算出的尺寸直接生成）" if cfg["src"] == "builtin" else u"自动：项目里有认得的族就用族，没有就用这种内置形状。"
    if slot.get("scene"):
        slot["scene"](sc, vals)
    return sc


def fs_dialog(doc, title, slots, cfgs, intro=u""):
    """逐个用途选族、对参数。返回新的 {槽位键: 配置}，取消返回 None。"""
    A = _FSW.AnchorStyles
    W, H, LW, MW = 1180, 700, 170, 500
    cfgs = dict((s["key"], fs_cfg(cfgs.get(s["key"]))) for s in slots)
    vals = dict((s["key"], dict(s["sample"])) for s in slots)
    fams = fs_families(doc)
    names = {}                      # 族名 → 参数名（试放一次才知道，记住）
    st = {"slot": None, "busy": False, "ok": False}
    f = _FSW.Form()
    f.Text = title
    f.Font = _FSD.Font(u"Microsoft YaHei UI", 9.0)
    f.StartPosition = _FSW.FormStartPosition.CenterScreen
    f.FormBorderStyle = _FSW.FormBorderStyle.Sizable
    f.MinimizeBox = False
    f.ShowInTaskbar = False
    f.ClientSize = _FSD.Size(W, H)
    k = _ff_dpi(f) / 96.0

    def mk(cls, parent, x, y, w, h, text=None, anchor=None):
        c = cls()
        if text is not None:
            c.Text = text
        c.Location = _FSD.Point(x, y)
        c.Size = _FSD.Size(w, h)
        if anchor is not None:
            c.Anchor = anchor
        parent.Controls.Add(c)
        return c
    mk(_FSW.Label, f, 12, 8, W - 24, 36, intro, A.Top | A.Left | A.Right)
    lst = mk(_FSW.ListBox, f, 10, 48, LW, H - 104, None, A.Top | A.Bottom | A.Left)
    lst.IntegralHeight = False
    pan = mk(_FSW.Panel, f, LW + 18, 48, MW, H - 104, None, A.Top | A.Bottom | A.Left)
    pan.AutoScroll = True
    pan.BorderStyle = _FSW.BorderStyle.FixedSingle
    px = LW + MW + 28
    view = V3View()
    bx = px
    for text, name in ((u"轴测", u"iso"), (u"正面", u"front"), (u"侧面", u"side"), (u"俯视", u"top")):
        b = mk(_FSW.Button, f, bx, 47, 50, 25, text)
        b.Click += (lambda s, e, n=name: view.look(n))
        bx += 53
    b_draw = mk(_FSW.Button, f, W - 90, 47, 80, 25, u"刷新预览", A.Top | A.Right)
    view.host.Location = _FSD.Point(px, 78)
    view.host.Size = _FSD.Size(W - px - 10, H - 78 - 118)
    view.host.Anchor = A.Top | A.Bottom | A.Left | A.Right
    f.Controls.Add(view.host)
    note = mk(_FSW.Label, f, px, H - 114, W - px - 10, 60, u"", A.Bottom | A.Left | A.Right)
    ctl = {}

    def cur():
        return st["slot"], cfgs[st["slot"]["key"]], vals[st["slot"]["key"]]

    def num(t, label):
        try:
            return float((t.Text or u"").strip() or 0)
        except ValueError:
            raise ValueError(u"「%s」要填数字。" % label)

    def collect():
        """窗口 → 当前槽位的配置。"""
        if st["slot"] is None or st["busy"]:
            return
        slot, c, v = cur()
        c["src"] = ("auto", "builtin", "family")[ctl["src"].SelectedIndex] if slot.get("builtin") else ("auto", "family")[ctl["src"].SelectedIndex]
        c["family"] = ctl["fam"].SelectedItem or u""
        c["type"] = ctl["typ"].SelectedItem or u""
        c["map"] = dict((s[0], (ctl["m_" + s[0]].Text or u"").strip()) for s in slot["sems"])
        for s in slot["sems"]:
            v[s[0]] = num(ctl["v_" + s[0]], s[1])
        c["extra"] = [x.strip() for x in (ctl["extra"].Text or u"").splitlines() if x.strip()]
        fs_parse_extra(c["extra"])
        for key, label in (("rot", u"转角"), ("dx", u"横向偏移"), ("dy", u"沿管偏移"), ("dz", u"上下偏移")):
            c[key] = num(ctl[key], label)

    def draw():
        try:
            collect()
            slot, c, v = cur()
            sc = fs_preview(doc, slot, c, v)
            view.show(sc)
            note.ForeColor = _FSD.SystemColors.ControlText
            note.Text = sc.note
        except Exception as ex:
            note.ForeColor = _FSD.Color.FromArgb(190, 60, 40)
            note.Text = u"预览不了：%s" % ex

    def par_names(fam, typ):
        if fam and fam not in names:
            try:
                names[fam] = fs_probe(doc, fs_cfg({"src": "family", "family": fam, "type": typ}), {})[0]
            except Exception:
                names[fam] = []
        return names.get(fam, [])

    def fill_maps(guess):
        """族换了：刷新参数下拉；guess 时按常见名字自动对上。"""
        slot, c, v = cur()
        ns = par_names(ctl["fam"].SelectedItem, ctl["typ"].SelectedItem) if ctl["fam"].SelectedItem else []
        for s in slot["sems"]:
            cb = ctl["m_" + s[0]]
            old = u"" if guess else c["map"].get(s[0], u"")
            cb.Items.Clear()
            for n in ns:
                cb.Items.Add(n)
            cb.Text = old or (fs_guess(ns, s[2]) if guess else u"")

    def fill_types(sel):
        ctl["typ"].Items.Clear()
        for t in fams.get(ctl["fam"].SelectedItem, []):
            ctl["typ"].Items.Add(t)
        if ctl["typ"].Items.Count:
            i = ctl["typ"].Items.IndexOf(sel) if sel else 0
            ctl["typ"].SelectedIndex = max(0, i)

    def enable():
        on = ctl["src"].SelectedIndex == ctl["src"].Items.Count - 1
        for key, c in ctl.items():
            if key != "src" and not key.startswith("v_"):
                c.Enabled = on

    def on_fam(s, e):
        if not st["busy"]:
            st["busy"] = True
            fill_types(None)
            fill_maps(True)
            st["busy"] = False
            draw()

    def on_src(s, e):
        enable()
        if not st["busy"]:
            draw()

    def on_load(s, e):
        d = _FSW.OpenFileDialog()
        d.Title = u"载入族文件"
        d.Filter = u"Revit 族 (*.rfa)|*.rfa"
        if d.ShowDialog() != _FSW.DialogResult.OK:
            return
        try:
            name = fs_load(doc, d.FileName)
        except Exception as ex:
            _FSW.MessageBox.Show(u"没载入成：%s" % ex, title)
            return
        fams.clear()
        fams.update(fs_families(doc))
        names.pop(name, None)
        st["busy"] = True
        ctl["src"].SelectedIndex = ctl["src"].Items.Count - 1
        ctl["fam"].Items.Clear()
        for n in sorted(fams):
            ctl["fam"].Items.Add(n)
        ctl["fam"].SelectedIndex = ctl["fam"].Items.IndexOf(name)
        fill_types(None)
        fill_maps(True)
        st["busy"] = False
        enable()
        draw()

    def build(slot):
        st["busy"] = True
        st["slot"] = slot
        c, v = cfgs[slot["key"]], vals[slot["key"]]
        pan.SuspendLayout()
        for x in [x for x in pan.Controls]:
            pan.Controls.Remove(x)
            x.Dispose()
        ctl.clear()
        cw = MW - 26
        mk(_FSW.Label, pan, 8, 13, 70, 20, u"来源")
        s = ctl["src"] = mk(_FSW.ComboBox, pan, 80, 10, cw - 84, 24)
        s.DropDownStyle = _FSW.ComboBoxStyle.DropDownList
        srcs = [("auto", u"自动（认得的族优先，没有就用内置形状）" if slot.get("builtin") else u"自动（按族名识别）")]
        if slot.get("builtin"):
            srcs.append(("builtin", u"内置简易支架（不需要族）"))
        srcs.append(("family", u"用我指定的族"))
        for _k, t in srcs:
            s.Items.Add(t)
        s.SelectedIndex = [x[0] for x in srcs].index(c["src"]) if c["src"] in [x[0] for x in srcs] else 0
        mk(_FSW.Label, pan, 8, 45, 70, 20, u"族")
        cf = ctl["fam"] = mk(_FSW.ComboBox, pan, 80, 42, cw - 196, 24)
        cf.DropDownStyle = _FSW.ComboBoxStyle.DropDownList
        for n in sorted(fams):
            cf.Items.Add(n)
        b = mk(_FSW.Button, pan, cw - 110, 41, 106, 26, u"载入族文件…")
        b.Click += on_load
        mk(_FSW.Label, pan, 8, 77, 70, 20, u"类型")
        ct = ctl["typ"] = mk(_FSW.ComboBox, pan, 80, 74, cw - 84, 24)
        ct.DropDownStyle = _FSW.ComboBoxStyle.DropDownList
        if c["family"] in fams:
            cf.SelectedIndex = cf.Items.IndexOf(c["family"])
            fill_types(c["type"])
        y = 110
        for text, x, w in ((u"插件算出的尺寸", 8, 138), (u"写到族里的哪个参数", 150, 200), (u"示例值 mm", cw - 84, 80)):
            mk(_FSW.Label, pan, x, y, w, 20, text).ForeColor = _FSD.Color.DimGray
        y += 22
        for key, label, cands in slot["sems"]:
            mk(_FSW.Label, pan, 8, y + 3, 138, 20, label)
            m = ctl["m_" + key] = mk(_FSW.ComboBox, pan, 150, y, cw - 244, 24)
            m.DropDownStyle = _FSW.ComboBoxStyle.DropDown
            m.Text = c["map"].get(key, u"")
            t = ctl["v_" + key] = mk(_FSW.TextBox, pan, cw - 84, y, 80, 24)
            t.Text = u"%g" % v.get(key, 0)
            y += 29
        mk(_FSW.Label, pan, 8, y + 2, cw - 12, 36, u"留空的不写。写在类型上的参数会自动按尺寸建类型。示例值只用来看预览，不影响布置。").ForeColor = _FSD.Color.DimGray
        y += 42
        mk(_FSW.Label, pan, 8, y + 3, 138, 34, u"固定参数\n每行 参数名=值")
        t = ctl["extra"] = mk(_FSW.TextBox, pan, 150, y, cw - 154, 24)
        t.Multiline = True
        t.AcceptsReturn = True
        t.ScrollBars = _FSW.ScrollBars.Vertical
        t.Size = _FSD.Size(cw - 154, 74)
        t.Text = u"\r\n".join(c["extra"])
        y += 82
        for i, (key, label) in enumerate((("rot", u"转角 °"), ("dx", u"横向偏移 mm"), ("dy", u"沿管偏移 mm"), ("dz", u"上下偏移 mm"))):
            x = 8 + (i % 2) * (cw // 2)
            mk(_FSW.Label, pan, x, y + 3, 100, 20, label)
            t = ctl[key] = mk(_FSW.TextBox, pan, x + 104, y, 90, 24)
            t.Text = u"%g" % float(c[key])
            y += 30 * (i % 2)
        if k > 1.01:
            for x in pan.Controls:
                x.Scale(_FSD.SizeF(k, k))
        fill_maps(False)
        cf.SelectedIndexChanged += on_fam
        s.SelectedIndexChanged += on_src
        ct.SelectedIndexChanged += lambda s_, e_: None if st["busy"] else draw()
        for key, x in ctl.items():
            if key not in ("src", "fam", "typ"):
                x.Leave += lambda s_, e_: draw()
        for s_ in slot["sems"]:
            ctl["m_" + s_[0]].SelectedIndexChanged += lambda s_, e_: None if st["busy"] else draw()
        enable()
        pan.ResumeLayout()
        st["busy"] = False
        draw()

    def on_slot(s, e):
        i = lst.SelectedIndex
        if i < 0 or slots[i] is st["slot"]:
            return
        try:
            collect()
        except ValueError as ex:
            _FSW.MessageBox.Show(u"%s" % ex, title)
            lst.SelectedIndex = slots.index(st["slot"])
            return
        build(slots[i])
    for s in slots:
        lst.Items.Add(s["label"])
    lst.SelectedIndexChanged += on_slot
    b_draw.Click += lambda s, e: draw()

    def on_ok(s, e):
        try:
            collect()
        except ValueError as ex:
            _FSW.MessageBox.Show(u"%s" % ex, title)
            return
        for sl in slots:
            c = cfgs[sl["key"]]
            if c["src"] == "family" and not c["family"]:
                _FSW.MessageBox.Show(u"「%s」选了用指定的族，但还没选族。" % sl["label"], title)
                lst.SelectedIndex = slots.index(sl)
                return
        st["ok"] = True
        f.Close()
    b = mk(_FSW.Button, f, W - 200, H - 42, 90, 30, u"保存", A.Bottom | A.Right)
    b.Click += on_ok
    b = mk(_FSW.Button, f, W - 100, H - 42, 90, 30, u"取消", A.Bottom | A.Right)
    f.CancelButton = b
    b.Click += lambda s, e: f.Close()
    ff_fit(f)
    f.Shown += lambda s, e: lst.__setattr__("SelectedIndex", 0)
    f.ShowDialog()
    return cfgs if st["ok"] else None
# ---- family_slot 结束 ------------------------------------------------------------
