# ---- rv_family（天河落共用片段，打包时内联进脚本）--------------------------------
# 批量处理族和项目文件时共用：清除未使用项、清 CAD、载回项目的选项、后台打开保存。先 include compat.py、rv_kit.py。
RF_PURGE_RULE = 'e8c63650-70b7-435a-9010-ec97660c1bda'


def rf_unused(doc):
    """Revit 判定「没有用到」的图元编号（和「清除未使用项」同一套规则）。"""
    if hasattr(doc, 'GetUnusedElements'):      # 2024 起
        from System.Collections.Generic import HashSet as _HS
        return list(doc.GetUnusedElements(_HS[DB.ElementId]()))
    adv = DB.PerformanceAdviser.GetPerformanceAdviser()
    want = System.Guid(RF_PURGE_RULE)
    rules = _rk_List[DB.PerformanceAdviserRuleId]()
    for r in adv.GetAllRuleIds():
        if r.Guid == want:
            rules.Add(r)
    if not rules.Count:
        return []
    out = []
    for m in adv.ExecuteRules(doc, rules):
        out += list(m.GetFailingElements())
    return out


def rf_purge(doc, rounds=3):
    """清除未使用项；清掉一层后可能又露出一层，最多清 rounds 遍。返回删掉的数量。要在事务外调用。"""
    n = 0
    for _ in range(rounds):
        k = 0
        ids = rf_unused(doc)
        if not ids:
            break
        with RkTx(doc, '清除未使用项'):
            for i in ids:
                if doc.GetElement(i) is None:
                    continue
                st = DB.SubTransaction(doc)
                st.Start()
                try:
                    doc.Delete(i)
                    st.Commit()
                    k += 1
                except Exception:
                    st.RollBack()
        n += k
        if not k:
            break
    return n


def rf_drop_cad(doc, links=True):
    """删掉导入（和链接）的 CAD，返回数量。要在事务外调用。"""
    es = [e for e in DB.FilteredElementCollector(doc).OfClass(DB.ImportInstance) if links or not e.IsLinked]
    if not es:
        return 0
    done, _ = rk_each(doc, '删除 CAD', es, lambda e: (doc.Delete(e.Id), None)[1], lambda e: '', bar=False)
    return len(done)


class RfOver(DB.IFamilyLoadOptions):
    """载回项目：更新族定义，保留项目里已填的参数值。"""
    def OnFamilyFound(self, inUse, ow):
        ow.Value = False
        return True

    def OnSharedFamilyFound(self, fam, inUse, src, ow):
        src.Value = DB.FamilySource.Family
        ow.Value = False
        return True


def rf_files(folder, exts, sub=True):
    """文件夹里的文件（跳过 Revit 的 .0001 备份和 ~ 开头的临时文件）。"""
    import re as _r
    out = []
    for d, _, fs in _rk_os.walk(folder):
        for f in fs:
            low = f.lower()
            if any(low.endswith(x) for x in exts) and not f.startswith('~') and not _r.search(r'\.\d{4}\.\w{3}$', low):
                out.append(_rk_os.path.join(d, f))
        if not sub:
            break
    return sorted(out, key=natural_key)


def rf_size(path):
    try:
        return _rk_os.path.getsize(path)
    except Exception:
        return 0


def rf_mb(n):
    return '%.2f MB' % (n / 1048576.0) if n >= 1048576 else '%d KB' % max(1, n // 1024)


def rf_save_as(doc, path, overwrite=True, preview=None):
    """另存（压缩、不留多份备份）。中心文件另存成新的中心文件。"""
    d = _rk_os.path.dirname(path)
    if not _rk_os.path.isdir(d):
        _rk_os.makedirs(d)
    o = DB.SaveAsOptions()
    o.OverwriteExistingFile = overwrite
    o.Compact = True
    o.MaximumBackups = 1
    if preview is not None:
        o.PreviewViewId = preview
    if not doc.IsFamilyDocument and doc.IsWorkshared:
        w = DB.WorksharingSaveAsOptions()
        w.SaveAsCentral = True
        o.SetWorksharingOptions(w)
    doc.SaveAs(path, o)
# ---- rv_family 结束 -------------------------------------------------------------
