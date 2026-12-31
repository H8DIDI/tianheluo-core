namespace THL.Host;

/// <summary>
/// 功能区的线条图标：16×16 坐标里的两组路径，Ink 用墨色（深色主题换浅灰），Accent 用蓝色；
/// Warn 为真时 Accent 用橙色（删除、打断、清理一类）。整个项目只用这三种颜色。
/// 路径写法 WPF 和 SVG 都认（只用大写 M L H V C A Z），tools/draw_icons.py 照着出样图。
/// </summary>
public static class IconSet
{
    public readonly record struct Art(string Ink, string Accent, bool Warn = false);

    public static readonly Dictionary<string, Art> All = new()
    {
        // 机电管线
        ["mep-bridge"] = new("M1,8 H5 M11,8 H15", "M5,8 H11 M6.5,8 A1.5,1.5 0 1 1 9.5,8 A1.5,1.5 0 1 1 6.5,8 Z"),
        ["break-tool"] = new("M1,8 H5 M11,8 H15", "M10,3 L6,13", true),
        ["mep-tidy"] = new("M5,4 H14 M5,8 H11 M5,12 H13", "M2,2 V14"),
        ["mep-focus"] = new("M1,3.5 H15 M1,12.5 H15", "M1,7 H15 M1,9 H15"),
        ["mep-clash"] = new("M1,8 H4.5 M11.5,8 H15 M8,1 V4.5 M8,11.5 V15", "M4.5,8 A3.5,3.5 0 1 1 11.5,8 A3.5,3.5 0 1 1 4.5,8 Z"),
        ["clash-any"] = new("M1.5,3 H9 V10.5 H1.5 Z", "M7,6 H14.5 V13.5 H7 Z"),
        ["rebar-3d-view"] = new("M2,5 L6,2 H14 V11 L10,14 H2 Z", "M4.5,5 V14 M7.5,5 V14 M2,8 H10 M2,11 H10"),
        ["lan-view"] = new("M4.5,1.5 H11.5 V14.5 H4.5 Z M7,12.5 H9", "M6.5,4 H9.5 V7 H6.5 Z M6.5,9.5 H9.5"),
        ["hanger-auto"] = new("M2,2 H14 M4,2 V11 M12,2 V11 M3,11 H13", "M6.25,8.5 A1.75,1.75 0 1 1 9.75,8.5 A1.75,1.75 0 1 1 6.25,8.5 Z"),
        // 井与排管
        ["duct-snap"] = new("M2,2 V14 H14", "M2.5,11 A2.5,2.5 0 1 1 7.5,11 A2.5,2.5 0 1 1 2.5,11 Z M14,5 H9 M11,3 L9,5 L11,7"),
        ["duct-route"] = new("M6,11 H10 V15 H6 Z", "M1,9 H3 L5,4 H11 L13,9 H15"),
        ["duct-elev"] = new("M2,13 H9 M2,9 H9", "M12.5,2 V14 M10.5,4 L12.5,2 L14.5,4 M10.5,12 L12.5,14 L14.5,12"),
        ["bank-clash"] = new("M1.5,5 A2.5,2.5 0 1 1 6.5,5 A2.5,2.5 0 1 1 1.5,5 Z M1.5,11 A2.5,2.5 0 1 1 6.5,11 A2.5,2.5 0 1 1 1.5,11 Z", "M9,5 L15,11 M15,5 L9,11"),
        ["bank-restore"] = new("M2,12 H14 M2,14.5 H14", "M4,7 H11 C14,7 14,2 11,2 H9 M6.5,4.5 L4,7 L6.5,9.5"),
        ["well-depth"] = new("M2,2 H5 V14 H11 V2 H14", "M8,4 V11.5 M6.5,5.5 L8,4 L9.5,5.5 M6.5,10 L8,11.5 L9.5,10"),
        // 井大样
        ["well-annotate"] = new("M2,6 H10 V14 H2 Z", "M6,6 L9,2 H15"),
        ["well-sheets"] = new("M1,3 H15 V13 H1 Z", "M6,3 V13 M10.5,3 V13"),
        ["sheet-organize"] = new("M7,4 H14 M7,8 H14 M7,12 H14", "M2,4 L3.5,3 V6 M2,10 H4 L2,13 H4"),
        // 出图标注
        ["export-dwg"] = new("M9,1.5 H3 V14.5 H13 V5.5 Z M9,1.5 V5.5 H13", "M5,10 H11 M9,8 L11,10 L9,12"),
        ["web-preview"] = new("M1.5,3 H14.5 V13 H1.5 Z M1.5,6 H14.5", "M6.5,7.5 L10.5,9.5 L6.5,11.5 Z"),
        ["model-export"] = new("M2,5 L6,2.5 L10,5 V10 L6,12.5 L2,10 Z M2,5 L6,7.5 L10,5 M6,7.5 V12.5", "M9,13.5 H15 M13,11.5 L15,13.5 L13,15.5"),
        ["export-nwc"] = new("M2,5 L6,2.5 L10,5 V10 L6,12.5 L2,10 Z M2,5 L6,7.5 L10,5 M6,7.5 V12.5", "M9,13.5 H15 M13,11.5 L15,13.5 L13,15.5"),
        ["sheet-manager"] = new("M5,2 H14 V11 H5 Z", "M5,5 H2 V14 H11 V11"),
        ["tag-tidy"] = new("M5,2.5 H14 V6 H5 Z M5,10 H12 V13.5 H5 Z", "M2,1.5 V14.5"),
        ["anno-avoid"] = new("M1.5,2 H10 V7 H1.5 Z", "M6,9 H14.5 V14 H6 Z"),
        ["tag-check"] = new("M2,2.5 H9 L14,7.5 L9,12.5 H2 Z", "M4.5,7.5 L6.5,9.5 L9.5,5.5"),
        // 视图参数
        ["plan-batch"] = new("M4,4 H14 V14 H4 Z M9,4 V9 H14", "M2,11 V2 H11"),
        ["view-manager"] = new("M1,8 C4,3 12,3 15,8 C12,13 4,13 1,8 Z", "M6,8 A2,2 0 1 1 10,8 A2,2 0 1 1 6,8 Z"),
        ["schedule-excel"] = new("M1.5,2.5 H11 V11 H1.5 Z M1.5,6 H11 M6,2.5 V11", "M7,13.5 H15 M9,11.5 L7,13.5 L9,15.5 M13,11.5 L15,13.5 L13,15.5"),
        ["family-rename"] = new("M2,3 H10 M6,3 V13", "M9,13 L14,8 L12,6 L9,9 Z"),
        // 算量检查
        ["quantity-export"] = new("M1.5,4 V1.5 H4 M12,1.5 H14.5 V4 M14.5,12 V14.5 H12 M4,14.5 H1.5 V12", "M5,11 V8 M8,11 V5 M11,11 V7"),
        ["model-cleanup"] = new("M9,7 L14,2", "M7,6 L10,9 L7,14 L2,9 Z M4,11 L5.5,9.5", true),
        ["cmd-search"] = new("M10,10 L14.5,14.5", "M2,6.5 A4.5,4.5 0 1 1 11,6.5 A4.5,4.5 0 1 1 2,6.5 Z"),
        // 视图和高程
        ["link-bar"] = new("M7,5 H4.5 C0.5,5 0.5,11 4.5,11 H7 M9,5 H11.5 C15.5,5 15.5,11 11.5,11 H9", "M5,8 H11"),
        ["id-walk"] = new("M1.5,2.5 H9 M1.5,6 H6 M1.5,9.5 H5", "M7.5,10 A3,3 0 1 1 13.5,10 A3,3 0 1 1 7.5,10 Z M10.5,5 V8 M10.5,12 V15 M5.5,10 H8.5 M12.5,10 H15.5"),
        ["spot-level"] = new("M1,13.5 H15", "M4,4 H12 L8,9.5 Z M12,4 H15"),
        // 工位工具（画得俏皮一点）
        ["desk-cat"] = new("M4,10 C0.5,10 0.5,5.5 3.5,5.5 C3,2 7,1 8,3 C9,1 13,2 12.5,5.5 C15.5,5.5 15.5,10 12,10", "M4.5,7.5 H11.5 V10 C11.5,15.5 4.5,15.5 4.5,10 Z M6.75,9.5 V10.5 M9.25,9.5 V10.5 M7.25,12.5 H8.75"),
        ["news-nook"] = new("M1,9 C3,4.5 13,4.5 15,9 C13,13.5 3,13.5 1,9 Z M5,2 L5.5,3.5 M11,2 L10.5,3.5 M8,1.5 V3", "M8.5,9 A2,2 0 1 1 12.5,9 A2,2 0 1 1 8.5,9 Z"),
        ["desk-pulse"] = new("M6.5,3 A1.5,1.5 0 1 1 9.5,3 A1.5,1.5 0 1 1 6.5,3 Z M8,6 V11 M8,11 L5,15 M8,11 L11,15", "M2,3.5 L5,7.5 H11 L14,3.5"),
        ["task-hud"] = new("M2,2 H14 V11 H8 L4.5,14.5 V11 H2 Z", "M4.5,5 L6.5,6 M11.5,5 L9.5,6 M5.5,9 C7,7.5 9.5,7.5 11,8"),
        ["word-float"] = new("M3,8 C3,-0.5 13,-0.5 13,8 M3,8 C3,16.5 13,16.5 13,8", "M2.5,8 H13.5 M6,13 L8,9.5 L10,13 M7,12 H9"),
        // 宿主自带
        ["ai-port"] = new("M4,4 H12 V12 H4 Z M6,1.5 V4 M10,1.5 V4 M6,12 V14.5 M10,12 V14.5", "M1.5,8 H4 M12,8 H14.5 M7,8 H9"),
    };
}
