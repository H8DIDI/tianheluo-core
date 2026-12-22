namespace THL.Host;

/// <summary>代替 THL.Acad/App.cs：这里没有 AutoCAD，只记下调用。</summary>
public static class App
{
    public static readonly List<string> Lines = new();
    public static int Synced;
    public static string LogPath => Path.Combine(Store.Root, "logs", "startup.log");
    public static void Log(string text) => Lines.Add(text);
    public static void SyncRibbon() => Synced++;
}

/// <summary>代替 THL.Acad/AcadInfo.cs：当作 2018（net48）或 2025（net8）。</summary>
public static class AcadInfo
{
    public static string Fx => Environment.Version.Major >= 5 ? "net8" : "net48";
    public static int Year => Environment.Version.Major >= 5 ? 2025 : 2018;
}
