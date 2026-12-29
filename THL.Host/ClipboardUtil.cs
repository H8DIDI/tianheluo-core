using System;
using System.Windows;

namespace THL.Host
{
    /// <summary>写剪贴板。别的程序占着剪贴板时 WPF 会抛异常，不接住会让 Revit 闪退。</summary>
    internal static class ClipboardUtil
    {
        internal static bool TrySet(string text)
        {
            try { Clipboard.SetDataObject(text ?? "", true); return true; }
            catch (Exception) { return false; }
        }
    }
}
