# -*- coding: utf-8 -*-
"""记住窗口里的设置（%APPDATA%\\Tianheluo\\prefs\\<工具>.json）。读写失败一律当作没有，不打扰使用。"""

import os
import json
import codecs


def _path(tool):
    root = os.environ.get("APPDATA") or os.path.expanduser("~")
    return os.path.join(root, "Tianheluo", "prefs", tool + ".json")


def load(tool, defaults):
    """defaults 的一份拷贝，存过的同名项盖上去（类型对不上的丢掉）。"""
    out = dict(defaults)
    try:
        with codecs.open(_path(tool), "r", "utf-8") as f:
            saved = json.load(f)
        for key, value in saved.items():
            if key in out and isinstance(value, bool) == isinstance(out[key], bool):
                out[key] = value
    except Exception:
        pass
    return out


def save(tool, values):
    try:
        path = _path(tool)
        folder = os.path.dirname(path)
        if not os.path.isdir(folder):
            os.makedirs(folder)
        with codecs.open(path, "w", "utf-8") as f:
            f.write(json.dumps(values, ensure_ascii=False, indent=1))
    except Exception:
        pass


def keep_size(window, values):
    """窗口按上次的大小打开，关的时候记下（values 是 load() 出来的那份，含 width / height）。"""
    try:
        if values.get("width") and values.get("height"):
            window.Width = max(window.MinWidth, float(values["width"]))
            window.Height = max(window.MinHeight, float(values["height"]))
    except Exception:
        pass


def take_size(window, values):
    try:
        values["width"] = int(window.ActualWidth)
        values["height"] = int(window.ActualHeight)
    except Exception:
        pass
