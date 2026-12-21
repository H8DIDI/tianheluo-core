using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
#if NETFRAMEWORK
using System.Web.Script.Serialization;
#endif
using Autodesk.Revit.DB;

namespace RoadBuilder
{
    /// <summary>一条已生成道路（或一组中心线）的存档：中心线 + 各道路宽度 + 参数。</summary>
    public class RoadGroup
    {
        public List<List<double[]>> Polylines = new List<List<double[]>>();
        public List<double> Widths = new List<double>();
        public RoadParams Params = new RoadParams();
    }

    /// <summary>闭合轮廓生成道路的构造参数（米）。</summary>
    public class OutlineOptions
    {
        public double T = 0.30;
        public bool Bike = true;
        public double BikeW = 2.0;
        public double BikeT = 0.30;
        public bool Sep = true;
        public double SepH = 0.20;
        public bool Curb = true;
        public double CurbW = 0.15;
        public double CurbH = 0.45;
        public double CurbUp = 0.15;
        public bool Walk = true;
        public double WalkW = 1.5;
        public double WalkT = 0.30;
        public double WalkUp = 0.15;
        public bool Base = true;
        public double BaseT = 0.30;
        public bool Del = true;

        public void CopyFrom(OutlineOptions o)
        {
            if (o == null) return;
            T = o.T; Bike = o.Bike; BikeW = o.BikeW; BikeT = o.BikeT;
            Sep = o.Sep; SepH = o.SepH;
            Curb = o.Curb; CurbW = o.CurbW; CurbH = o.CurbH; CurbUp = o.CurbUp;
            Walk = o.Walk; WalkW = o.WalkW; WalkT = o.WalkT; WalkUp = o.WalkUp;
            Base = o.Base; BaseT = o.BaseT;
            Del = o.Del;
        }
    }

    public class RoadStoreData
    {
        public RoadParams Last;
        public Dictionary<string, RoadGroup> Groups = new Dictionary<string, RoadGroup>();
        public OutlineOptions Outline;
        public double MarkElev = 0.0;
    }

    /// <summary>按文档存 JSON（%APPDATA%\ActionPai\RoadBuilder\store_*.json），另写 diag.log。</summary>
    public static class RoadStore
    {
        public static string Dir
        {
            get
            {
                string app = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                return Path.Combine(Path.Combine(app, "ActionPai"), "RoadBuilder");
            }
        }

        private static string DocKey(Document doc)
        {
            if (doc == null) return "unknown";
            try
            {
                if (!string.IsNullOrEmpty(doc.PathName)) return doc.PathName;
                return "title:" + (doc.Title ?? "unknown");
            }
            catch { return "unknown"; }
        }

        private static string Hash(string s)
        {
            using (var md5 = MD5.Create())
            {
                byte[] b = md5.ComputeHash(Encoding.UTF8.GetBytes(s ?? ""));
                var sb = new StringBuilder();
                foreach (byte x in b) sb.Append(x.ToString("x2"));
                return sb.ToString();
            }
        }

#if !NETFRAMEWORK
        private static readonly System.Text.Json.JsonSerializerOptions JsonOpt =
            new System.Text.Json.JsonSerializerOptions { IncludeFields = true, NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };
#endif

        public static string StorePath(Document doc)
        {
            return Path.Combine(Dir, "store_" + Hash(DocKey(doc)) + ".json");
        }

        public static RoadStoreData Load(Document doc)
        {
            try
            {
                string p = StorePath(doc);
                if (!File.Exists(p)) return new RoadStoreData();
#if NETFRAMEWORK
                var ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 32 * 1024 * 1024;
                var data = ser.Deserialize<RoadStoreData>(File.ReadAllText(p, Encoding.UTF8));
#else
                // 天河落：.NET 8（Revit 2025/2026）没有 JavaScriptSerializer，改用 System.Text.Json（字段名与格式不变）
                var data = System.Text.Json.JsonSerializer.Deserialize<RoadStoreData>(File.ReadAllText(p, Encoding.UTF8), JsonOpt);
#endif
                if (data == null) return new RoadStoreData();
                if (data.Groups == null) data.Groups = new Dictionary<string, RoadGroup>();
                if (data.Outline == null) data.Outline = new OutlineOptions();
                return data;
            }
            catch (Exception ex)
            {
                Diag("读取存档失败：" + ex.Message);
                return new RoadStoreData();
            }
        }

        public static void Save(Document doc, RoadStoreData data)
        {
            try
            {
                string p = StorePath(doc);
                Directory.CreateDirectory(Path.GetDirectoryName(p));
#if NETFRAMEWORK
                var ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 32 * 1024 * 1024;
                File.WriteAllText(p, ser.Serialize(data), new UTF8Encoding(false));
#else
                File.WriteAllText(p, System.Text.Json.JsonSerializer.Serialize(data, JsonOpt), new UTF8Encoding(false));
#endif
            }
            catch (Exception ex)
            {
                Diag("保存存档失败：" + ex.Message);
            }
        }

        public static void Diag(string msg)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + msg + "\r\n";
            try
            {
                Directory.CreateDirectory(Dir);
                string p = Path.Combine(Dir, "diag.log");
                File.AppendAllText(p, line, Encoding.UTF8);
            }
            catch { }
            try
            {
                string p2 = Path.Combine(Path.GetTempPath(), "RoadBuilder_diag.log");
                File.AppendAllText(p2, line, Encoding.UTF8);
            }
            catch { }
        }
    }
}
