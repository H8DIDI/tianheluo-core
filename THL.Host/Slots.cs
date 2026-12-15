using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace THL.Host;

// Revit 需要真实的类才能做功能区按钮；这里预置 40 个“槽位”（前 18 个直显，其余进「更多 ▾」下拉），启动时按已安装插件分配。

[Transaction(TransactionMode.Manual)]
public class Slot01 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(1, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot02 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(2, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot03 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(3, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot04 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(4, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot05 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(5, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot06 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(6, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot07 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(7, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot08 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(8, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot09 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(9, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot10 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(10, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot11 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(11, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot12 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(12, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot13 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(13, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot14 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(14, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot15 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(15, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot16 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(16, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot17 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(17, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot18 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(18, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot19 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(19, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot20 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(20, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot21 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(21, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot22 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(22, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot23 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(23, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot24 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(24, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot25 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(25, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot26 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(26, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot27 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(27, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot28 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(28, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot29 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(29, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot30 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(30, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot31 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(31, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot32 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(32, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot33 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(33, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot34 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(34, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot35 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(35, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot36 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(36, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot37 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(37, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot38 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(38, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot39 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(39, data, ref message, elements);
}

[Transaction(TransactionMode.Manual)]
public class Slot40 : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        => Launcher.RunSlot(40, data, ref message, elements);
}
