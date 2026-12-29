# -*- coding: utf-8 -*-
# 连接器发给 Revit 的外壳脚本（在宿主的 IronPython 3.4 里执行）。用户脚本在 params['code'] 里。
# 作用：整段脚本合成一步撤销、出错整体回滚、记录增删改了哪些构件、拦住弹窗、保留出错行号。
import os, sys, time

_p = params
_t0 = time.time()
_out = {'ok': False, 'value': None}
_changes = {'added': set(), 'modified': set(), 'deleted': set()}
_tx = []
_dialogs = []
_warnings = []
_LIMIT = 200


def _eid(i):
    v = getattr(i, 'Value', None)
    return int(v if v is not None else i.IntegerValue)


def _on_changed(sender, e):
    try:
        for n in e.GetTransactionNames():
            _tx.append(str(n))
        for k, ids in (('added', e.GetAddedElementIds()), ('modified', e.GetModifiedElementIds()), ('deleted', e.GetDeletedElementIds())):
            for i in ids:
                _changes[k].add(_eid(i))
    except Exception:
        pass


def _on_dialog(sender, e):
    try:
        msg = getattr(e, 'Message', None) or ''
        _dialogs.append({'id': str(getattr(e, 'DialogId', '') or ''), 'message': str(msg), 'answered': 'cancel'})
        e.OverrideResult(2)  # IDCANCEL：一律按取消，绝不替用户确认
    except Exception:
        pass


def _on_failures(sender, e):
    try:
        fa = e.GetFailuresAccessor()
        errors = False
        for f in list(fa.GetFailureMessages()):
            text = str(f.GetDescriptionText())
            if f.GetSeverity() == DB.FailureSeverity.Warning:
                _warnings.append(text)
                fa.DeleteWarning(f)
            else:
                _warnings.append(u'[错误] ' + text)
                errors = True
        if errors:
            e.SetProcessingResult(DB.FailureProcessingResult.ProceedWithRollBack)
    except Exception:
        pass


def _shot(tag):
    """导出预览视图为 PNG，返回文件路径；出不了图只记一句，不影响脚本。"""
    try:
        vid = _p.get('preview_view_id')
        view = doc.GetElement(DB.ElementId(int(vid))) if vid else doc.ActiveView
        if view is None or not view.CanBePrinted:
            _out['preview_note'] = u'当前视图出不了图，传 preview_view_id 指定平面/三维视图。'
            return None
        folder = _p['job_file'] + '.' + tag
        if not os.path.isdir(folder):
            os.makedirs(folder)
        from System.Collections.Generic import List
        ids = List[DB.ElementId]()
        ids.Add(view.Id)
        o = DB.ImageExportOptions()
        o.FilePath = os.path.join(folder, tag)
        o.ExportRange = DB.ExportRange.SetOfViews
        o.ZoomType = DB.ZoomFitType.FitToPage
        o.PixelSize = 1100
        o.HLRandWFViewsFileType = DB.ImageFileType.PNG
        o.ShadowViewsFileType = DB.ImageFileType.PNG
        o.SetViewsAndSheets(ids)
        doc.ExportImage(o)
        for name in os.listdir(folder):
            if name.lower().endswith('.png'):
                return os.path.join(folder, name)
        _out['preview_note'] = u'导出没有生成图片。'
    except Exception as ex:
        _out['preview_note'] = u'出预览图失败：%s' % ex
    return None


def _run():
    marker = _p.get('job_file')
    if marker:
        if os.path.exists(marker + '.cancel'):
            _out['error'] = u'任务在开始前已取消，没有执行。'
            return
        try:
            with open(marker + '.started', 'w') as fh:
                fh.write('1')
        except Exception:
            pass

    subs = []

    def sub(owner, name, handler):
        try:
            ev = getattr(owner, name)
            ev += handler
            subs.append((owner, name, handler))
        except Exception as ex:
            _warnings.append(u'无法监听 %s：%s' % (name, ex))

    sub(app, 'DocumentChanged', _on_changed)
    sub(app, 'FailuresProcessing', _on_failures)
    if _p.get('dialogs', 'cancel') == 'cancel':
        sub(uiapp, 'DialogBoxShowing', _on_dialog)

    group = None
    dry = bool(_p.get('dry_run'))
    try:
        if (dry or _p.get('single_undo', True)) and doc is not None and not doc.IsModifiable and not doc.IsReadOnly:
            group = DB.TransactionGroup(doc, _p.get('undo_name') or u'AI 脚本')
            group.Start()
        if dry and group is None:
            _out['error'] = u'当前没有可建事务组的文档，无法试运行（dry_run）。'
            return
        before = _shot('before') if dry and marker and _p.get('preview', True) else None
        g = {'__name__': '__main__', '__revit__': uiapp, 'uiapp': uiapp, 'uidoc': uidoc, 'doc': doc,
             'app': app, 'DB': DB, 'UI': UI, 'params': _p.get('args') or {}, 'result': None}
        try:
            exec(compile(_p['code'], '<script>', 'exec'), g)
        except SystemExit:
            pass
        _out['value'] = g.get('result')
        _out['ok'] = True
        if before:
            after = _shot('after')  # 事务组还没回滚，图里是改过的样子
            if after:
                _out['preview'] = [before, after]
    except Exception as ex:
        import traceback  # 用到才导入：新引擎里编译它要花时间
        tb = sys.exc_info()[2]
        line = None
        while tb is not None:
            if tb.tb_frame.f_code.co_filename == '<script>':
                line = tb.tb_lineno
            tb = tb.tb_next
        if line is None:
            line = getattr(ex, 'lineno', None)
        _out['error'] = u'%s: %s' % (type(ex).__name__, ex)
        _out['line'] = line
        _out['traceback'] = traceback.format_exc()[-4000:]
    finally:
        # 回滚之前先停止记录，否则回滚本身会被记成改动
        for owner, name, handler in [s for s in subs if s[1] == 'DocumentChanged']:
            ev = getattr(owner, name)
            ev -= handler
        if group is not None:
            try:
                if _out['ok'] and not dry:
                    group.Assimilate()
                    _out['undo'] = u'整段脚本合成一步撤销'
                else:
                    group.RollBack()
                    _out['rolled_back'] = True
            except Exception as ex:
                _out['ok'] = False
                _out['error'] = (_out.get('error') or u'') + u' | 事务组收尾失败（脚本里可能有没提交的事务）：%s' % ex
        for owner, name, handler in [s for s in subs if s[1] != 'DocumentChanged']:
            ev = getattr(owner, name)
            ev -= handler


_run()
_out['transactions'] = _tx
_out['changes'] = dict((k, {'count': len(v), 'ids': sorted(v)[:_LIMIT]}) for k, v in _changes.items() if v)
if _dialogs:
    _out['dialogs'] = _dialogs
if _warnings:
    _out['revitWarnings'] = sorted(set(_warnings))
_out['elapsed_ms'] = int((time.time() - _t0) * 1000)
# 结果另存一份：调用超时、连接断开或连接器重启后还能取回
if _p.get('job_file'):
    try:
        import json
        with open(_p['job_file'] + '.result', 'wb') as fh:
            fh.write(json.dumps(_out, ensure_ascii=True, default=str).encode('ascii'))
    except Exception:
        pass
result = _out
