#nullable disable
using System;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Newtonsoft.Json.Linq;

namespace THL.Host.Mcp.Handlers
{
    internal class SimpleFamilyLoadOptions : IFamilyLoadOptions
    {
        public bool OverwriteParams { get; set; } = false;
        public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues)
        {
            overwriteParameterValues = OverwriteParams;
            return true;
        }
        public bool OnSharedFamilyFound(Family sharedFamily, bool familyInUse, out FamilySource source, out bool overwriteParameterValues)
        {
            source = FamilySource.Family;
            overwriteParameterValues = OverwriteParams;
            return true;
        }
    }

    internal static class FamilyHandlers
    {
        public static JToken ListLoadedFamilies(Document doc, JObject p)
        {
            string category = p.Value<string>("category");
            string nameContains = p.Value<string>("nameContains");
            int limit = Math.Max(1, Math.Min(1000, p.Value<int?>("limit") ?? 200));

            BuiltInCategory? bicFilter = Compat.ResolveBuiltInCategory(category);
            var arr = new JArray();
            int total = 0;
            foreach (Family fam in new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>().OrderBy(f => f.Name))
            {
                string catName = fam.FamilyCategory?.Name ?? "";
                if (!string.IsNullOrWhiteSpace(category))
                {
                    // 支持中文名、英文名、OST_ 枚举名
                    bool hit = bicFilter.HasValue
                        ? fam.FamilyCategory != null && Compat.IdVal(fam.FamilyCategory.Id) == (long)bicFilter.Value
                        : catName.IndexOf(category, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!hit) continue;
                }
                if (!string.IsNullOrWhiteSpace(nameContains) && fam.Name.IndexOf(nameContains, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                total++;
                if (arr.Count >= limit) continue;

                var syms = new JArray();
                foreach (var sid in fam.GetFamilySymbolIds().Take(15))
                {
                    var s = doc.GetElement(sid) as FamilySymbol;
                    if (s != null) syms.Add(new JObject { ["id"] = Compat.IdVal(sid), ["name"] = s.Name });
                }

                arr.Add(new JObject
                {
                    ["id"] = Compat.IdVal(fam.Id),
                    ["name"] = fam.Name,
                    ["category"] = catName,
                    ["isEditable"] = fam.IsEditable,
                    ["symbolCount"] = fam.GetFamilySymbolIds().Count,
                    ["symbols"] = syms
                });
            }
            return new JObject { ["total"] = total, ["returned"] = arr.Count, ["families"] = arr };
        }

        public static JToken LoadFamily(Document doc, JObject p)
        {
            string rfaPath = p.Value<string>("rfaPath");
            if (string.IsNullOrWhiteSpace(rfaPath) || !File.Exists(rfaPath))
                throw new InvalidOperationException("找不到族文件：" + rfaPath);

            bool overwriteParams = p.Value<bool?>("overwriteParameters") ?? false;
            Family loaded = null;
            using (var tx = new Transaction(doc, "THL MCP - 载入族"))
            {
                tx.Start();
                Compat.MakeSilent(tx);
                doc.LoadFamily(rfaPath, new SimpleFamilyLoadOptions { OverwriteParams = overwriteParams }, out loaded);
                tx.Commit();
            }
            if (loaded == null) throw new InvalidOperationException("载入族返回空，可能该族已存在且未变更或文件损坏。");

            var syms = new JArray();
            foreach (var sid in loaded.GetFamilySymbolIds())
            {
                var s = doc.GetElement(sid) as FamilySymbol;
                if (s != null) syms.Add(new JObject { ["id"] = Compat.IdVal(sid), ["name"] = s.Name });
            }
            return new JObject
            {
                ["familyId"] = Compat.IdVal(loaded.Id),
                ["familyName"] = loaded.Name,
                ["category"] = loaded.FamilyCategory?.Name ?? "",
                ["symbols"] = syms
            };
        }

        public static JToken DuplicateFamilyType(Document doc, JObject p)
        {
            long sourceTypeId = p.Value<long>("sourceTypeId");
            string newTypeName = p.Value<string>("newTypeName");
            if (string.IsNullOrWhiteSpace(newTypeName))
                throw new InvalidOperationException("必须指定 newTypeName。");

            var src = doc.GetElement(Compat.NewId(sourceTypeId)) as ElementType
                ?? throw new InvalidOperationException("找不到源类型 ID: " + sourceTypeId);

            ElementType dup;
            using (var tx = new Transaction(doc, "THL MCP - 复制族类型"))
            {
                tx.Start();
                Compat.MakeSilent(tx);
                dup = src.Duplicate(newTypeName);
                if (p["parameters"] is JObject pMap)
                {
                    foreach (var prop in pMap.Properties())
                        Compat.SetParameterValue(doc, dup.LookupParameter(prop.Name), prop.Value, out _);
                }
                tx.Commit();
            }
            return new JObject
            {
                ["newTypeId"] = Compat.IdVal(dup.Id),
                ["familyName"] = dup.FamilyName ?? "",
                ["typeName"] = dup.Name
            };
        }
    }
}
