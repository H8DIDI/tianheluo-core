// 天河落补丁：Floor.Create / Floor.GetDefaultFloorType 是 Revit 2022 才有的接口，
// Document.NewFloor 在 2023 起又被删掉。net472 包（给 2018~2024）一律反射调用，两头都不直接引用；
// .NET 8 包（2025/2026）直接调用新接口。
using System;
using System.Collections.Generic;
using System.Reflection;
using Autodesk.Revit.DB;

namespace RoadBuilder
{
    internal static class ThlFloorCompat
    {
        public static ElementId DefaultFloorType(Document doc)
        {
#if NETFRAMEWORK
            MethodInfo m = typeof(Floor).GetMethod("GetDefaultFloorType", new[] { typeof(Document), typeof(bool) });
            if (m == null) return ElementId.InvalidElementId;
            return (ElementId)m.Invoke(null, new object[] { doc, false });
#else
            return Floor.GetDefaultFloorType(doc, false);
#endif
        }

        public static Floor Create(Document doc, IList<CurveLoop> loops, ElementId typeId, ElementId levelId)
        {
#if NETFRAMEWORK
            MethodInfo m = typeof(Floor).GetMethod("Create",
                new[] { typeof(Document), typeof(IList<CurveLoop>), typeof(ElementId), typeof(ElementId) });
            try
            {
                if (m != null) return (Floor)m.Invoke(null, new object[] { doc, loops, typeId, levelId });
                return CreateLegacy(doc, loops, typeId, levelId);
            }
            catch (TargetInvocationException ex)
            {
                throw ex.InnerException ?? ex;
            }
#else
            return Floor.Create(doc, loops, typeId, levelId);
#endif
        }

#if NETFRAMEWORK
        // Revit 2018~2021：doc.Create.NewFloor(外环) + NewOpening(内环 = 洞口)
        private static Floor CreateLegacy(Document doc, IList<CurveLoop> loops, ElementId typeId, ElementId levelId)
        {
            if (loops == null || loops.Count == 0) return null;
            var ft = doc.GetElement(typeId) as FloorType;
            var lv = doc.GetElement(levelId) as Level;
            object creator = doc.Create;
            MethodInfo nf = creator.GetType().GetMethod("NewFloor",
                new[] { typeof(CurveArray), typeof(FloorType), typeof(Level), typeof(bool) });
            if (nf == null) throw new InvalidOperationException("这个 Revit 版本既没有 Floor.Create 也没有 NewFloor");
            var floor = (Floor)nf.Invoke(creator, new object[] { ToArray(loops[0]), ft, lv, false });
            if (floor == null) return null;
            if (loops.Count > 1)
            {
                MethodInfo no = creator.GetType().GetMethod("NewOpening",
                    new[] { typeof(Element), typeof(CurveArray), typeof(bool) });
                if (no != null)
                {
                    doc.Regenerate();
                    for (int i = 1; i < loops.Count; i++)
                    {
                        try { no.Invoke(creator, new object[] { floor, ToArray(loops[i]), true }); }
                        catch (Exception ex) { RoadStore.Diag("楼板洞口失败：" + (ex.InnerException ?? ex).Message); }
                    }
                }
            }
            return floor;
        }

        private static CurveArray ToArray(CurveLoop loop)
        {
            var arr = new CurveArray();
            foreach (Curve c in loop) arr.Append(c);
            return arr;
        }
#endif
    }
}
