// 天河落 · 让 AutoCAD 工具能直接用 plugins/ 里不碰 Revit 的计算代码（那边默认打开了这些 using）。
global using System;
global using System.Collections.Generic;
global using System.IO;
global using System.Linq;

namespace KaifaTools.Kit
{
    /// <summary>和 Revit 那边同名：给用户看的提示。</summary>
    internal sealed class KitException : Exception { public KitException(string m) : base(m) { } }
}
