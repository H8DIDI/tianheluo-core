# ---- rv_files（天河落共用片段，打包时内联进脚本）---------------------------------
# 选文件：forms.pick_file 只能选一个文件、一种扩展名，要多选或多种格式时用这个。脚本里已有 WF。


def rv_files(title, filt, multi=False):
    """filt 写法：「三维模型|*.obj;*.stl」。multi 时返回列表，否则返回路径；取消返回 None。"""
    d = WF.OpenFileDialog()
    d.Title = title
    d.Filter = filt
    d.Multiselect = multi
    if d.ShowDialog() != WF.DialogResult.OK:
        return None
    return list(d.FileNames) if multi else d.FileName
# ---- rv_files 结束 --------------------------------------------------------------
