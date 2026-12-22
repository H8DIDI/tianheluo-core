// 天河落 AutoCAD 插件共用：批量处理一批图纸时存到哪里。默认存进新文件夹，原图不动；要改原图就先备份。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;

namespace Thl.Acad
{
    sealed class BatchOut
    {
        readonly string _root, _stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        readonly bool _inPlace;
        public readonly string OutDir;

        /// <summary>what：文件夹名字用，如「替换文字」。inPlace：改原图，先把原图备份到同样的文件夹结构里。</summary>
        public BatchOut(IEnumerable<string> files, string what, bool inPlace, string outDir = null)
        {
            _inPlace = inPlace; _root = CommonDir(files);
            OutDir = !string.IsNullOrEmpty(outDir) ? outDir : Path.Combine(_root, (inPlace ? "THL-原图备份-" : "THL-") + what + "-" + _stamp);
        }

        public static string CommonDir(IEnumerable<string> files)
        {
            var ds = files.Select(f => Path.GetDirectoryName(Path.GetFullPath(f)) ?? "").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var c = ds[0];
            while (c.Length > 0 && !ds.All(d => d.Equals(c, StringComparison.OrdinalIgnoreCase) || d.StartsWith(c.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))) c = Path.GetDirectoryName(c) ?? "";
            return c.Length > 0 ? c : ds[0];
        }

        string Rel(string src)
        {
            var full = Path.GetFullPath(src); var r = _root.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            return full.StartsWith(r, StringComparison.OrdinalIgnoreCase) ? full.Substring(r.Length) : Path.GetFileName(full);
        }

        /// <summary>改原图时先看文件有没有被占用；没被占用返回 null，否则返回原因。</summary>
        public string Busy(string src)
        {
            if (!_inPlace) return null;
            if ((File.GetAttributes(src) & FileAttributes.ReadOnly) != 0) return "文件是只读的";
            try { using (new FileStream(src, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } return null; }
            catch (IOException) { return "正被打开着，请先关掉"; }
            catch (UnauthorizedAccessException) { return "没有写入权限"; }
        }

        /// <summary>把改好的数据库存出去，返回最后的文件。存新图失败时原图还在。</summary>
        public string Save(Database db, string src, DwgVersion? ver = null, string ext = null)
        {
            var v = ver ?? Keep(db);
            if (!_inPlace)
            {
                var dst = Path.Combine(OutDir, Rel(src)); if (ext != null) dst = Path.ChangeExtension(dst, ext);
                Directory.CreateDirectory(Path.GetDirectoryName(dst)); dst = Files.Free(dst);
                if (ext == ".dxf") db.DxfOut(dst, 16, v); else db.SaveAs(dst, v);
                return dst;
            }
            var tmp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(src)), "~thl-" + Guid.NewGuid().ToString("N") + ".dwg");
            try
            {
                db.SaveAs(tmp, v);
                var bak = Path.Combine(OutDir, Rel(src)); Directory.CreateDirectory(Path.GetDirectoryName(bak));
                File.Copy(src, bak, false);
                File.Copy(tmp, src, true);
                return src;
            }
            finally { try { File.Delete(tmp); } catch { } }
        }

        /// <summary>尽量存回原来的版本；太老或太新的版本用当前版本。</summary>
        public static DwgVersion Keep(Database db)
        {
            var v = db.OriginalFileVersion;
            return v == DwgVersion.AC1015 || v == DwgVersion.AC1800 || v == DwgVersion.AC1021 || v == DwgVersion.AC1024 || v == DwgVersion.AC1027 || v == DwgVersion.AC1032 ? v : DwgVersion.Current;
        }
    }
}
