using System.Reflection;
using Autodesk.Revit.DB;

namespace KaifaTools.Kit;

/// <summary>楼板、屋面、地形实体的「修改子图元」。接口 2024 改过名、2026 删了旧名，统一走反射。</summary>
internal sealed class Slab
{
    private readonly SlabShapeEditor _s; private readonly MethodInfo _pt;
    public Slab(Element e)
    {
        var t = e.GetType(); object? o = t.GetMethod("GetSlabShapeEditor", Type.EmptyTypes)?.Invoke(e, null) ?? t.GetProperty("SlabShapeEditor")?.GetValue(e);
        _s = o as SlabShapeEditor ?? throw new KitException("这个构件不能修改子图元");
        _pt = typeof(SlabShapeEditor).GetMethod("AddPoint", new[] { typeof(XYZ) }) ?? typeof(SlabShapeEditor).GetMethod("DrawPoint", new[] { typeof(XYZ) })!;
        if (!_s.IsEnabled) { _s.Enable(); e.Document.Regenerate(); }
    }
    public void Reset() => _s.ResetSlabShape();
    /// <summary>加一个点，返回是否成功（和已有顶点重合、落在板外时会失败）。</summary>
    public bool Add(XYZ p) { try { return K.Invoke(_pt, _s, p) != null; } catch (InvalidOperationException) { return false; } }
    public List<SlabShapeVertex> Vertices() => _s.SlabShapeVertices.Cast<SlabShapeVertex>().ToList();
    /// <summary>顶点相对原始板面的偏移。</summary>
    public void Set(SlabShapeVertex v, double offset) => _s.ModifySubElement(v, offset);
}
