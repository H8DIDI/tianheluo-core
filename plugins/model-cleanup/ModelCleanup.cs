using Autodesk.Revit.Attributes;
using KaifaTools.Cleanup;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

[Transaction(TransactionMode.Manual)]
public sealed class ModelCleanupCommand : KitCommand
{
    protected override string Title => "模型清理";
    internal override void Run(Ctx c)
    {
        if (c.Doc.IsReadOnly) throw new KitException("这个文件是只读的，清理不了。");
        using var f = new CleanForm(new CleanModel(c.Ui), CleanSettings.Load());
        f.ShowDialog(Owner.Me);
        c.Changed = f.Changed;
    }
}
