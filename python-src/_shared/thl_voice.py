# ---- thl_voice（天河落共用片段，打包时内联进脚本）------------------------------
# Windows 自带的 SAPI 语音朗读。用 COM 后期绑定（Type.InvokeMember）调用，Revit 2018–2026（.NET Framework / .NET 8）都能用。
import System


class Voice(object):
    """Windows 自带的 SAPI 语音（COM），用后期绑定调用，Revit 2018–2026 都能用；没有语音组件时 ok=False。"""
    def __init__(self):
        self.obj, self.ok = None, False
        try:
            self.t = System.Type.GetTypeFromProgID("SAPI.SpVoice")
            if self.t is not None:
                self.obj = System.Activator.CreateInstance(self.t)
                self.ok = True
        except Exception:
            self.ok = False

    def _call(self, name, *args):
        arr = System.Array[System.Object](list(args))
        return self.t.InvokeMember(name, System.Reflection.BindingFlags.InvokeMethod, None, self.obj, arr)

    def speak(self, text):
        if self.ok:
            self._call("Speak", text, 1 | 2)      # 异步 + 打断前一段

    def stop(self):
        if self.ok:
            self._call("Speak", "", 1 | 2)

    def prefer(self, lang):
        """优先用某种语言的语音：'409' 英语(美国)、'804' 中文(简体)。没装对应语音就保持默认。"""
        if not self.ok:
            return False
        BF = System.Reflection.BindingFlags
        try:
            toks = self._call("GetVoices", "Language=" + lang, "")
            tt = toks.GetType()
            if int(tt.InvokeMember("Count", BF.GetProperty, None, toks, None)) < 1:
                return False
            item = tt.InvokeMember("Item", BF.InvokeMethod, None, toks, System.Array[System.Object]([0]))
            self.t.InvokeMember("Voice", BF.PutRefDispProperty, None, self.obj, System.Array[System.Object]([item]))
            return True
        except Exception:
            return False
