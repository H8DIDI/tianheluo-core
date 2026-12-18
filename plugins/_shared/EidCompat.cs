// ElementId 新旧写法兼容（2024 起 ElementId 是 long 的 .Value；Revit 2020 只有 int 的 .IntegerValue）。
// 插件代码统一写 id.V() 和 MakeEid(n)，两个版本都能编。放在全局命名空间，任何插件不用 using 就能用。
internal static class EidCompat
{
#if NETFRAMEWORK
    public static long V(this Autodesk.Revit.DB.ElementId id) => id.IntegerValue;
    public static Autodesk.Revit.DB.ElementId MakeEid(long v) => new Autodesk.Revit.DB.ElementId((int)v);
#else
    public static long V(this Autodesk.Revit.DB.ElementId id) => id.Value;
    public static Autodesk.Revit.DB.ElementId MakeEid(long v) => new Autodesk.Revit.DB.ElementId(v);
#endif
}

internal static class TagCompat
{
    /// <summary>标记指向的本文档构件（2022+ 可多个，用 GetTaggedLocalElementIds；2018~2021 只有一个 TaggedLocalElementId，2023 起已删）。</summary>
    public static System.Collections.Generic.ICollection<Autodesk.Revit.DB.ElementId> TaggedIds(this Autodesk.Revit.DB.IndependentTag t)
    {
#if NETFRAMEWORK
        // 同一个 net472 DLL 要在 2018~2024 都能跑：两种写法都用反射按「在不在」取，不在编译期绑死某一个。
        var tp = t.GetType();
        var m = tp.GetMethod("GetTaggedLocalElementIds", System.Type.EmptyTypes);
        if (m != null && m.Invoke(t, null) is System.Collections.Generic.ICollection<Autodesk.Revit.DB.ElementId> ids) return ids;
        var list = new System.Collections.Generic.List<Autodesk.Revit.DB.ElementId>();
        var pr = tp.GetProperty("TaggedLocalElementId");
        if (pr?.GetValue(t) is Autodesk.Revit.DB.ElementId id && id != Autodesk.Revit.DB.ElementId.InvalidElementId) list.Add(id);
        return list;
#else
        return t.GetTaggedLocalElementIds();
#endif
    }
}
