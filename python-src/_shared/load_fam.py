# ---- load_fam（天河落共用片段，打包时内联进脚本）------------------------------
# 设置窗里的「载入族…」：选一个 .rfa 载进当前项目；类别或放置方式不对时撤掉并说明原因。
# 依赖 compat（thl_eid）；脚本里已有 DB、forms。
import clr as _LF_clr
import System as _LFS


class LfOpts(DB.IFamilyLoadOptions):
    """项目里已有同名族时，不改它的类型参数。"""
    def OnFamilyFound(self, familyInUse, overwriteParameterValues):
        overwriteParameterValues.Value = False
        return True

    def OnSharedFamilyFound(self, sharedFamily, familyInUse, source, overwriteParameterValues):
        source.Value = DB.FamilySource.Project
        overwriteParameterValues.Value = False
        return True


class _LfFails(DB.IFailuresPreprocessor):
    def PreprocessFailures(self, acc):
        for m in list(acc.GetFailureMessages()):
            if m.GetSeverity() == DB.FailureSeverity.Warning:
                acc.DeleteWarning(m)
        return DB.FailureProcessingResult.Continue


def lf_load(doc, path, bic, ok, why):
    """载入 path，返回能用的族类型列表。bic 要求的类别，ok(类型) 判断用不用得了，why 说明要哪种族；不合适抛 ValueError。"""
    t = DB.Transaction(doc, "载入族")
    o = t.GetFailureHandlingOptions()
    o.SetFailuresPreprocessor(_LfFails())
    o.SetClearAfterRollback(True)
    t.SetFailureHandlingOptions(o)
    t.Start()
    try:
        ref = _LF_clr.Reference[DB.Family]()
        doc.LoadFamily(path, LfOpts(), ref)
        fam = ref.Value
        if fam is None:           # 和项目里的完全一样时 Revit 不给族，按文件名找
            base = _LFS.IO.Path.GetFileNameWithoutExtension(path)
            fam = next((f for f in DB.FilteredElementCollector(doc).OfClass(DB.Family) if f.Name == base), None)
        if fam is None:
            raise ValueError("Revit 没有载入这个族，可能是用更新版本的 Revit 存的。")
        c = fam.FamilyCategory
        if c is None or thl_eid(c.Id) != int(bic):
            raise ValueError("「{}」的类别是「{}」，这里用不上。{}".format(fam.Name, c.Name if c is not None else "", why))
        doc.Regenerate()
        syms = [s for s in (doc.GetElement(i) for i in fam.GetFamilySymbolIds()) if ok(s)]
        if not syms:
            raise ValueError("「{}」不合适。{}".format(fam.Name, why))
        if t.Commit() != DB.TransactionStatus.Committed:
            raise ValueError("Revit 没有接受这个族，已撤回。")
        return syms
    except Exception:
        if t.HasStarted() and not t.HasEnded():
            t.RollBack()
        raise


def lf_ask(doc, bic, ok, why, title):
    """弹文件框并载入；取消或失败（已提示原因）返回空列表。"""
    path = forms.pick_file(file_ext="rfa", title="选要载入的族")
    if not path:
        return []
    try:
        return lf_load(doc, path, bic, ok, why)
    except Exception as ex:
        forms.alert("%s" % ex, title=title)
        return []


def lf_put(combo, names):
    """把新名字加进下拉框并选中第一个。"""
    for n in names:
        if combo.Items.IndexOf(n) < 0:
            combo.Items.Add(n)
    if names:
        combo.SelectedIndex = combo.Items.IndexOf(names[0])
