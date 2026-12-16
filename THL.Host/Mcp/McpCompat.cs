#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Newtonsoft.Json.Linq;

namespace THL.Host.Mcp
{
    internal static class Compat
    {
        public const double MM = 304.8;
        public const double FT2_M2 = 0.09290304;
        public const double FT3_M3 = 0.028316846592;

        /// <summary>
        /// 静默事务失败预处理器：自动消除 Revit 警告弹窗（如房间未闭合/墙微偏/标记重复等），防止阻塞 AI 调用。
        /// </summary>
        private sealed class SilentFailureSwallower : IFailuresPreprocessor
        {
            public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
            {
                var msgs = failuresAccessor.GetFailureMessages();
                if (msgs == null || msgs.Count == 0)
                    return FailureProcessingResult.Continue;

                bool hasErrors = false;
                foreach (var f in msgs)
                {
                    if (f.GetSeverity() == FailureSeverity.Warning)
                    {
                        // 不弹窗，但把警告原文记下来随结果返回给 AI（不能把模型问题悄悄埋掉）
                        try { Warnings?.Add(f.GetDescriptionText()); } catch { }
                        failuresAccessor.DeleteWarning(f);
                    }
                    else
                    {
                        hasErrors = true;
                    }
                }
                return hasErrors
                    ? FailureProcessingResult.ProceedWithRollBack
                    : FailureProcessingResult.Continue;
            }
        }

        /// <summary>当前这条 AI 指令执行期间被静默处理掉的 Revit 警告（RevitDispatcher 每条指令前清空、执行后放进返回结果）。</summary>
        [ThreadStatic] public static List<string> Warnings;

        public static void MakeSilent(Transaction tx)
        {
            if (tx == null) return;
            var opts = tx.GetFailureHandlingOptions();
            opts.SetFailuresPreprocessor(new SilentFailureSwallower());
            opts.SetClearAfterRollback(true);
            tx.SetFailureHandlingOptions(opts);
        }

        public static long IdVal(ElementId id)
        {
            if (id == null) return -1;
            // 宿主一套 net472 二进制跑 Revit 2018~2024（对着 2018 接口编译），net8/net10 跑 2025+（对着 2025 接口编译）
#if NETFRAMEWORK
            return id.IntegerValue;
#else
            return id.Value;
#endif
        }

        public static ElementId NewId(long val)
        {
#if NETFRAMEWORK
            return new ElementId((int)val);
#else
            return new ElementId(val);
#endif
        }

        public static ElementId CatId(BuiltInCategory bic)
        {
            return new ElementId(bic);
        }

        public static bool IsCategory(Element elem, BuiltInCategory bic)
        {
            if (elem?.Category == null) return false;
            return IdVal(elem.Category.Id) == (long)bic;
        }

        public static double MmToFt(double mm) => mm / MM;
        public static double FtToMm(double ft) => ft * MM;

        public static XYZ ParseXyzMm(JToken tok, double defaultZ = 0.0)
        {
            if (tok == null) return new XYZ(0, 0, MmToFt(defaultZ));
            if (tok is JArray arr && arr.Count >= 2)
            {
                double x = arr[0].Value<double>();
                double y = arr[1].Value<double>();
                double z = arr.Count >= 3 ? arr[2].Value<double>() : defaultZ;
                return new XYZ(MmToFt(x), MmToFt(y), MmToFt(z));
            }
            if (tok is JObject obj)
            {
                double x = obj.Value<double?>("x") ?? 0.0;
                double y = obj.Value<double?>("y") ?? 0.0;
                double z = obj.Value<double?>("z") ?? defaultZ;
                return new XYZ(MmToFt(x), MmToFt(y), MmToFt(z));
            }
            return new XYZ(0, 0, MmToFt(defaultZ));
        }

        public static JObject XyzToMmJson(XYZ p)
        {
            if (p == null) return null;
            return new JObject
            {
                ["x"] = Math.Round(FtToMm(p.X), 3),
                ["y"] = Math.Round(FtToMm(p.Y), 3),
                ["z"] = Math.Round(FtToMm(p.Z), 3)
            };
        }

        public static JObject BBoxToMmJson(BoundingBoxXYZ bb)
        {
            if (bb == null) return null;
            return new JObject
            {
                ["min"] = XyzToMmJson(bb.Min),
                ["max"] = XyzToMmJson(bb.Max)
            };
        }

        public static string GetParamValueString(Parameter p)
        {
            if (p == null || !p.HasValue) return "";
            try
            {
                switch (p.StorageType)
                {
                    case StorageType.String:
                        return p.AsString() ?? "";
                    case StorageType.Integer:
                        return p.AsValueString() ?? p.AsInteger().ToString();
                    case StorageType.Double:
                        return p.AsValueString() ?? Math.Round(p.AsDouble(), 6).ToString();
                    case StorageType.ElementId:
                        var vs = p.AsValueString();
                        if (!string.IsNullOrEmpty(vs)) return vs;
                        return IdVal(p.AsElementId()).ToString();
                    default:
                        return "";
                }
            }
            catch
            {
                return "";
            }
        }

        public static bool SetParameterValue(Document doc, Parameter p, JToken val, out string error)
        {
            error = null;
            if (p == null) { error = "Parameter not found"; return false; }
            if (p.IsReadOnly) { error = "Parameter is read-only: " + p.Definition?.Name; return false; }
            try
            {
                switch (p.StorageType)
                {
                    case StorageType.String:
                        return p.Set(val?.Type == JTokenType.Null ? "" : val.ToString());
                    case StorageType.Integer:
                        if (val.Type == JTokenType.Boolean)
                            return p.Set(val.Value<bool>() ? 1 : 0);
                        return p.Set(Convert.ToInt32(val.ToString()));
                    case StorageType.Double:
                        if (val.Type == JTokenType.String)
                        {
                            string s = val.ToString().Trim();
                            if (p.SetValueString(s)) return true;
                            if (double.TryParse(s, out double dParsed))
                                return p.Set(dParsed);
                            error = "Cannot parse double value: " + s;
                            return false;
                        }
                        double d = val.Value<double>();
                        if (IsLengthParam(p))
                            return p.Set(MmToFt(d));
                        return p.Set(d);
                    case StorageType.ElementId:
                        long eidVal = Convert.ToInt64(val.ToString());
                        return p.Set(NewId(eidVal));
                    default:
                        error = "Unsupported StorageType: " + p.StorageType;
                        return false;
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static bool IsLengthParam(Parameter p)
        {
            try
            {
                var def = p?.Definition;
                if (def == null) return false;
#if NETFRAMEWORK
                // 2018~2021 只有 ParameterType；2022+ 用 GetDataType()（2023 起 ParameterType 已删除），按运行时版本反射取
                var gdt = def.GetType().GetMethod("GetDataType", Type.EmptyTypes);
                if (gdt != null)
                {
                    var spec = gdt.Invoke(def, null);
                    var lenProp = Type.GetType("Autodesk.Revit.DB.SpecTypeId, RevitAPI")?.GetProperty("Length");
                    return spec != null && lenProp != null && spec.Equals(lenProp.GetValue(null));
                }
                var pt = def.GetType().GetProperty("ParameterType")?.GetValue(def);
                return pt != null && pt.ToString() == "Length";
#else
                return def.GetDataType() == SpecTypeId.Length;
#endif
            }
            catch
            {
                return false;
            }
        }

        public static void SetMaterialSolidSurface(Material mat, ElementId solidPatternId, Color color)
        {
            if (mat == null || color == null) return;
            mat.Color = color;
            try { mat.UseRenderAppearanceForShading = false; } catch { }
            if (solidPatternId == null || solidPatternId == ElementId.InvalidElementId) return;
#if NETFRAMEWORK
            // 2019 起改名为 SurfaceForeground*（2020 起旧名删除）
            var t = mat.GetType();
            var pid = t.GetProperty("SurfaceForegroundPatternId") ?? t.GetProperty("SurfacePatternId");
            var pcol = t.GetProperty("SurfaceForegroundPatternColor") ?? t.GetProperty("SurfacePatternColor");
            pid?.SetValue(mat, solidPatternId);
            pcol?.SetValue(mat, color);
#else
            mat.SurfaceForegroundPatternId = solidPatternId;
            mat.SurfaceForegroundPatternColor = color;
#endif
        }

        public static void SetOverrideSolidColor(OverrideGraphicSettings ogs, ElementId solidPatternId, Color color, int transparency)
        {
            if (color != null)
            {
                ogs.SetProjectionLineColor(color);
                ogs.SetCutLineColor(color);   // 平面里墙/楼板是被剖切的，只改投影线看不出颜色
                if (solidPatternId != null && solidPatternId != ElementId.InvalidElementId)
                {
#if NETFRAMEWORK
                    var t = ogs.GetType();
                    var mId = t.GetMethod("SetSurfaceForegroundPatternId") ?? t.GetMethod("SetProjectionFillPatternId");
                    var mCol = t.GetMethod("SetSurfaceForegroundPatternColor") ?? t.GetMethod("SetProjectionFillColor");
                    mId?.Invoke(ogs, new object[] { solidPatternId });
                    mCol?.Invoke(ogs, new object[] { color });
                    var cId = t.GetMethod("SetCutForegroundPatternId") ?? t.GetMethod("SetCutFillPatternId");
                    var cCol = t.GetMethod("SetCutForegroundPatternColor") ?? t.GetMethod("SetCutFillColor");
                    cId?.Invoke(ogs, new object[] { solidPatternId });
                    cCol?.Invoke(ogs, new object[] { color });
#else
                    ogs.SetSurfaceForegroundPatternId(solidPatternId);
                    ogs.SetSurfaceForegroundPatternColor(color);
                    ogs.SetCutForegroundPatternId(solidPatternId);
                    ogs.SetCutForegroundPatternColor(color);
#endif
                }
            }
            if (transparency >= 0 && transparency <= 100)
                ogs.SetSurfaceTransparency(transparency);
        }

        public static ElementId FindSolidFillPatternId(Document doc)
        {
            foreach (FillPatternElement fpe in new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement)))
            {
                try
                {
                    var pat = fpe.GetFillPattern();
                    if (pat != null && pat.IsSolidFill) return fpe.Id;
                }
                catch { }
            }
            return ElementId.InvalidElementId;
        }

        public static BuiltInCategory? ResolveBuiltInCategory(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            string n = name.Trim();
            if (Enum.TryParse<BuiltInCategory>(n, true, out var parsed))
                return parsed;
            if (!n.StartsWith("OST_", StringComparison.OrdinalIgnoreCase) &&
                Enum.TryParse<BuiltInCategory>("OST_" + n, true, out var parsed2))
                return parsed2;

            // 英文显示名（AI 常这么传，中文版 Revit 的类别名却是中文）："Structural Framing" → OST_StructuralFraming，
            // 复数去 s："Generic Models" → OST_GenericModel；再补几个名字和枚举对不上的
            string compact = n.Replace(" ", "").Replace("_", "").Replace("-", "");
            var enMap = new Dictionary<string, BuiltInCategory>(StringComparer.OrdinalIgnoreCase)
            {
                ["Pipes"] = BuiltInCategory.OST_PipeCurves,
                ["Pipe"] = BuiltInCategory.OST_PipeCurves,
                ["Ducts"] = BuiltInCategory.OST_DuctCurves,
                ["Duct"] = BuiltInCategory.OST_DuctCurves,
                ["CableTrays"] = BuiltInCategory.OST_CableTray,
                ["Conduits"] = BuiltInCategory.OST_Conduit,
                ["Beams"] = BuiltInCategory.OST_StructuralFraming,
                ["Railings"] = BuiltInCategory.OST_StairsRailing,
                ["Topography"] = BuiltInCategory.OST_Topography,
            };
            if (enMap.TryGetValue(compact, out var en)) return en;
            if (Enum.TryParse<BuiltInCategory>("OST_" + compact, true, out var parsed3)) return parsed3;
            if (compact.EndsWith("s", StringComparison.OrdinalIgnoreCase) &&
                Enum.TryParse<BuiltInCategory>("OST_" + compact.Substring(0, compact.Length - 1), true, out var parsed4))
                return parsed4;

            var cnMap = new Dictionary<string, BuiltInCategory>(StringComparer.OrdinalIgnoreCase)
            {
                ["墙"] = BuiltInCategory.OST_Walls,
                ["楼板"] = BuiltInCategory.OST_Floors,
                ["屋顶"] = BuiltInCategory.OST_Roofs,
                ["天花板"] = BuiltInCategory.OST_Ceilings,
                ["柱"] = BuiltInCategory.OST_Columns,
                ["结构柱"] = BuiltInCategory.OST_StructuralColumns,
                ["梁"] = BuiltInCategory.OST_StructuralFraming,
                ["结构框架"] = BuiltInCategory.OST_StructuralFraming,
                ["门"] = BuiltInCategory.OST_Doors,
                ["窗"] = BuiltInCategory.OST_Windows,
                ["房间"] = BuiltInCategory.OST_Rooms,
                ["空间"] = BuiltInCategory.OST_MEPSpaces,
                ["楼梯"] = BuiltInCategory.OST_Stairs,
                ["栏杆"] = BuiltInCategory.OST_StairsRailing,
                ["幕墙嵌板"] = BuiltInCategory.OST_CurtainWallPanels,
                ["幕墙竖梃"] = BuiltInCategory.OST_CurtainWallMullions,
                ["家具"] = BuiltInCategory.OST_Furniture,
                ["常规模型"] = BuiltInCategory.OST_GenericModel,
                ["管道"] = BuiltInCategory.OST_PipeCurves,
                ["管件"] = BuiltInCategory.OST_PipeFitting,
                ["管路附件"] = BuiltInCategory.OST_PipeAccessory,
                ["卫浴装置"] = BuiltInCategory.OST_PlumbingFixtures,
                ["喷头"] = BuiltInCategory.OST_Sprinklers,
                ["风管"] = BuiltInCategory.OST_DuctCurves,
                ["风管管件"] = BuiltInCategory.OST_DuctFitting,
                ["风管附件"] = BuiltInCategory.OST_DuctAccessory,
                ["风道末端"] = BuiltInCategory.OST_DuctTerminal,
                ["机械设备"] = BuiltInCategory.OST_MechanicalEquipment,
                ["电缆桥架"] = BuiltInCategory.OST_CableTray,
                ["桥架配件"] = BuiltInCategory.OST_CableTrayFitting,
                ["线管"] = BuiltInCategory.OST_Conduit,
                ["电气设备"] = BuiltInCategory.OST_ElectricalEquipment,
                ["电气装置"] = BuiltInCategory.OST_ElectricalFixtures,
                ["照明设备"] = BuiltInCategory.OST_LightingFixtures,
                ["消防设备"] = BuiltInCategory.OST_FireAlarmDevices,
                ["轴网"] = BuiltInCategory.OST_Grids,
                ["标高"] = BuiltInCategory.OST_Levels,
                ["视图"] = BuiltInCategory.OST_Views,
                ["图纸"] = BuiltInCategory.OST_Sheets,
                ["详图项目"] = BuiltInCategory.OST_DetailComponents,
            };
            if (cnMap.TryGetValue(n, out var bic)) return bic;
            return null;
        }

        public static string GetThlDataDir(string revitYear)
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (revitYear == "2026")
                return Path.Combine(appData, "Tianheluo");
            return Path.Combine(appData, "Tianheluo", "Revit" + revitYear);
        }

        public static string GetThlRegistryFile()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string dir = Path.Combine(appData, "Tianheluo");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            return Path.Combine(dir, "mcp-instances.json");
        }
    }
}
