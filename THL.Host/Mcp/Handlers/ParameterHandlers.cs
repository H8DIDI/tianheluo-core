#nullable disable
using System;
using System.Linq;
using Autodesk.Revit.DB;
using Newtonsoft.Json.Linq;

namespace THL.Host.Mcp.Handlers
{
    internal static class ParameterHandlers
    {
        public static JToken SetParametersBatch(Document doc, JObject p)
        {
            var updates = p["updates"] as JArray;
            if (updates == null || updates.Count == 0)
                throw new InvalidOperationException("updates 不能为空，格式：[{\"elementId\": 123, \"parameters\": {\"注释\": \"xxx\"}, \"isType\": false}]");

            int ok = 0, failed = 0;
            var errors = new JArray();

            using (var tx = new Transaction(doc, "THL MCP - 批量修改参数"))
            {
                tx.Start();
                Compat.MakeSilent(tx);
                foreach (JObject item in updates.OfType<JObject>())
                {
                    long eidVal = item.Value<long>("elementId");
                    bool isType = item.Value<bool?>("isType") ?? false;
                    var pMap = item["parameters"] as JObject;
                    var elem = doc.GetElement(Compat.NewId(eidVal));
                    if (elem == null)
                    {
                        failed++;
                        errors.Add($"Element {eidVal} not found");
                        continue;
                    }
                    Element target = isType ? (doc.GetElement(elem.GetTypeId()) ?? elem) : elem;
                    if (pMap == null) continue;

                    foreach (var prop in pMap.Properties())
                    {
                        var pr = target.LookupParameter(prop.Name);
                        if (Compat.SetParameterValue(doc, pr, prop.Value, out string err))
                            ok++;
                        else
                        {
                            failed++;
                            errors.Add($"ID {eidVal} [{prop.Name}]: {err}");
                        }
                    }
                }
                tx.Commit();
            }

            return new JObject
            {
                ["updated"] = ok,
                ["failed"] = failed,
                ["errors"] = new JArray(errors.Take(30))
            };
        }

        public static JToken ListMaterials(Document doc, JObject p)
        {
            string filter = p.Value<string>("nameContains");
            var arr = new JArray();
            foreach (Material m in new FilteredElementCollector(doc).OfClass(typeof(Material)).Cast<Material>().OrderBy(x => x.Name))
            {
                if (!string.IsNullOrWhiteSpace(filter) &&
                    m.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                arr.Add(new JObject
                {
                    ["id"] = Compat.IdVal(m.Id),
                    ["name"] = m.Name,
                    ["color"] = m.Color != null ? $"#{m.Color.Red:X2}{m.Color.Green:X2}{m.Color.Blue:X2}" : "",
                    ["transparency"] = m.Transparency
                });
            }
            return new JObject { ["count"] = arr.Count, ["materials"] = arr };
        }

        public static JToken CreateOrUpdateMaterial(Document doc, JObject p)
        {
            string name = p.Value<string>("name");
            if (string.IsNullOrWhiteSpace(name))
                throw new InvalidOperationException("必须提供材质名称 name。");

            byte r = (byte)(p.Value<int?>("r") ?? 180);
            byte g = (byte)(p.Value<int?>("g") ?? 180);
            byte b = (byte)(p.Value<int?>("b") ?? 180);
            int transparency = p.Value<int?>("transparency") ?? 0;

            ElementId matId;
            using (var tx = new Transaction(doc, "THL MCP - 创建/更新材质"))
            {
                tx.Start();
                Compat.MakeSilent(tx);
                var existing = new FilteredElementCollector(doc)
                    .OfClass(typeof(Material))
                    .Cast<Material>()
                    .FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));

                if (existing != null)
                {
                    matId = existing.Id;
                }
                else
                {
                    matId = Material.Create(doc, name);
                    existing = doc.GetElement(matId) as Material;
                }

                if (existing != null)
                {
                    var solidPatId = Compat.FindSolidFillPatternId(doc);
                    Compat.SetMaterialSolidSurface(existing, solidPatId, new Color(r, g, b));
                    existing.Transparency = Math.Max(0, Math.Min(100, transparency));
                }
                tx.Commit();
            }

            return new JObject { ["materialId"] = Compat.IdVal(matId), ["name"] = name };
        }
    }
}
