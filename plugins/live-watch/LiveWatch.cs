using KaifaTools.Kit;
using KaifaTools.LiveWatch;

namespace KaifaTools.Commands;

/// <summary>打开实时助手小窗。</summary>
public class LiveWatchCommand : KitCommand
{
    protected override string Title => "实时助手";
    internal override void Run(Ctx c) { if (!Resident.Reuse(WatchPanel.Id)) new WatchPanel().Open(c.App); }
}
