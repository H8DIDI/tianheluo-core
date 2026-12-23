using KaifaTools.Kit;
using KaifaTools.ViewHud;

namespace KaifaTools.Commands;

/// <summary>打开视图悬浮助手。</summary>
public class ViewHudCommand : KitCommand
{
    protected override string Title => "视图悬浮助手";
    internal override void Run(Ctx c) { if (!Resident.Reuse(HudPanel.Id)) new HudPanel().Open(c.App); }
}
