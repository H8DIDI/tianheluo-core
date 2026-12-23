using KaifaTools.Kit;

namespace KaifaTools.TrussBuild;

internal static class TrussPreview
{
    /// <summary>span、h、he、camber、gap 都是毫米；count 是并列榀数，最多画 4 榀。</summary>
    public static Scene Make(int shape, int web, double span, int n, double h, double he, double camber, int count, double gap)
    {
        var s = new Scene(); var rods = TrussMath.Make(shape, web, span, n, h, he, camber); double b = Math.Max(40, Math.Min(span / n, Math.Max(h, he)) * 0.07); int show = Math.Min(4, count); int[] col = { Scene.Steel, Scene.Steel, Scene.Rebar2, Scene.Accent };
        for (int k = 0; k < show; k++) foreach (var r in rods) { double t = r.Kind < 2 ? b : b * 0.7; s.Bar(col[r.Kind], new V3(r.A.X, k * gap, r.A.Y), new V3(r.B.X, k * gap, r.B.Y), t, t); }
        s.Note = $"跨度 {span:0} mm，{n} 个节间，每榀 {rods.Count} 根杆件，斜杆最长 {rods.Where(r => r.Kind == 3).Select(r => (r.B - r.A).Len).DefaultIfEmpty(0).Max():0} mm。杆件粗细只是示意。" + (count > show ? $"只画了 {show} 榀。" : ""); return s;
    }
}
