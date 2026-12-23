using System.Text.Json;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace KaifaTools.DuctRoute;

public static partial class Jogger
{
    /// <summary>Lets go of whatever hangs on the P1 end, so that shortening the run does not drag that fitting or equipment along. Returns the connectors to join again.</summary>
    static List<Connector> LetGo(MEPCurve m, XYZ p1)
    {
        var far = new List<Connector>();
        foreach (Connector c in m.ConnectorManager.Connectors)
        {
            if (c.ConnectorType == ConnectorType.Logical || c.Origin.DistanceTo(p1) >= 0.02) continue;
            foreach (var r in c.AllRefs.Cast<Connector>().Where(r => r.Owner.Id != m.Id && r.ConnectorType != ConnectorType.Logical && r.Owner is not (MEPSystem or InsulationLiningBase)).ToList())
            { far.Add(r); try { if (c.IsConnectedTo(r)) c.DisconnectFrom(r); } catch { } }
        }
        return far;
    }

    /// <summary>Rebuilds one straight run along the given points (first and last are its own ends): new pieces, elbows at every bend, far end joined again.
    /// One transaction of its own; on any error only this run is left as it was. A backup for 管线还原 is written like in Apply.</summary>
    public static (bool ok, string message, List<ElementId> made) ApplyRoute(Document doc, MEPCurve m, IList<XYZ> pts, string stamp, int index)
    {
        var made = new List<ElementId>(); var pre = new Writer.DropWarnings(); XYZ p0 = pts[0], p1 = pts[pts.Count - 1]; List<long> owners; var ins = InsulationOf(doc, m); var lin = LiningOf(doc, m);
        using var t = new Transaction(doc, "管线翻弯");
        try
        {
            t.Start(); var fo = t.GetFailureHandlingOptions(); fo.SetFailuresPreprocessor(pre); fo.SetClearAfterRollback(true); t.SetFailureHandlingOptions(fo);
            var far = LetGo(m, p1); owners = far.Select(c => c.Owner.Id.V()).ToList();
            ((LocationCurve)m.Location).Curve = Line.CreateBound(pts[0], pts[1]); var pieces = new List<MEPCurve> { m };
            for (int i = 1; i + 1 < pts.Count; i++) { var n = Create(doc, m, pts[i], pts[i + 1]); pieces.Add(n); made.Add(n.Id); AddInsulation(doc, n, ins); AddLining(doc, n, lin); }
            doc.Regenerate();
            for (int i = 1; i + 1 < pts.Count; i++) made.Add(doc.Create.NewElbowFitting(Near(pieces[i - 1], pts[i]), Near(pieces[i], pts[i])).Id);
            var end = Near(pieces[pieces.Count - 1], p1); foreach (var r in far) end.ConnectTo(r);
            if (t.Commit() != TransactionStatus.Committed) return (false, pre.Errors.FirstOrDefault() ?? "Revit 没接受这次翻弯", new List<ElementId>());
        }
        catch (Exception ex) { if (t.HasStarted() && !t.HasEnded()) t.RollBack(); return (false, ex.Message.Split('\n')[0], new List<ElementId>()); }
        try
        {
            Directory.CreateDirectory(Writer.BackupDir);
            File.WriteAllText(Path.Combine(Writer.BackupDir, $"jog-{stamp}-{index:0000}.json"), JsonSerializer.Serialize(new { doc = doc.Title, time = DateTime.Now, id = m.Id.V(), p0 = new[] { p0.X, p0.Y, p0.Z }, p1 = new[] { p1.X, p1.Y, p1.Z }, created = made.Select(i => i.V()).ToList(), farOwners = owners }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }      // 备份写不了不影响模型，Ctrl+Z 仍可撤销
        return (true, "", made);
    }
}
