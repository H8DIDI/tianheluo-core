#nullable disable
using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Newtonsoft.Json.Linq;

namespace THL.Host.Mcp.Handlers
{
    internal static class CommandRouter
    {
        private static readonly HashSet<string> ReadOnlyCommands = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "get_project_overview",
            "list_levels",
            "list_grids",
            "list_links",
            "list_worksets_phases_options",
            "query_elements",
            "get_element_details",
            "get_selection",
            "list_categories",
            "list_family_types",
            "trace_mep_network",
            "model_statistics",
            "list_materials",
            "list_loaded_families",
            "list_views",
            "list_sheets",
            "list_schedules",
            "read_schedule",
            "get_warnings",
            "audit_purgeable_elements",
            "export_view_image",
            "thl_list_plugins",
            "set_active_view",
            "set_selection"
        };

        private static readonly HashSet<string> FullOnlyCommands = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "revit_run_python",
            "thl_run_plugin"
        };

        public static JToken Dispatch(UIApplication app, string method, JObject p, PermissionMode perm)
        {
            if (string.IsNullOrWhiteSpace(method))
                throw new InvalidOperationException("method 不能为空。");

            if (FullOnlyCommands.Contains(method) && perm < PermissionMode.Full)
                throw new UnauthorizedAccessException($"命令 {method} 需要「全权限模式 (Full)」，请在 Revit「天河落 → AI 端口」面板切换权限。");

            if (!ReadOnlyCommands.Contains(method) && perm < PermissionMode.ReadWrite)
                throw new UnauthorizedAccessException($"命令 {method} 会修改模型/文件，当前为「只读模式 (ReadOnly)」，请在 Revit「天河落 → AI 端口」面板切换为读写或全权限模式。");

            if (method == "get_project_overview") return DocumentHandlers.GetProjectOverview(app, p);
            if (method == "set_active_view") return DocumentHandlers.SetActiveView(app, p);
            if (method == "get_selection") return QueryHandlers.GetSelection(app, p);
            if (method == "set_selection") return QueryHandlers.SetSelection(app, p);
            if (method == "thl_list_plugins") return ThlBridgeHandlers.ListThlPlugins(app, p);
            if (method == "thl_run_plugin") return ThlBridgeHandlers.RunThlPlugin(app, p);
            if (method == "revit_run_python") return ThlBridgeHandlers.RunIronPythonCode(app, p);

            Document doc = app.ActiveUIDocument?.Document
                ?? throw new InvalidOperationException("当前 Revit 没有打开任何活动文档。");

            switch (method)
            {
                // 1. Document & Project
                case "list_levels": return DocumentHandlers.ListLevels(doc, p);
                case "list_grids": return DocumentHandlers.ListGrids(doc, p);
                case "list_links": return DocumentHandlers.ListLinks(doc, p);
                case "list_worksets_phases_options": return DocumentHandlers.ListWorksetsPhasesOptions(doc, p);
                case "save_document": return DocumentHandlers.SaveDocument(doc, p);

                // 2. Query & Inspection
                case "query_elements": return QueryHandlers.QueryElements(doc, p);
                case "get_element_details": return QueryHandlers.GetElementDetails(doc, p);
                case "list_categories": return QueryHandlers.ListCategories(doc, p);
                case "list_family_types": return QueryHandlers.ListFamilyTypes(doc, p);
                case "trace_mep_network": return QueryHandlers.TraceMepNetwork(doc, p);
                case "model_statistics": return QueryHandlers.ModelStatistics(doc, p);

                // 3. Parameters & Materials
                case "set_parameters_batch": return ParameterHandlers.SetParametersBatch(doc, p);
                case "list_materials": return ParameterHandlers.ListMaterials(doc, p);
                case "create_or_update_material": return ParameterHandlers.CreateOrUpdateMaterial(doc, p);

                // 4. Modeling & Editing
                case "create_levels": return ModelingHandlers.CreateLevels(doc, p);
                case "create_grids": return ModelingHandlers.CreateGrids(doc, p);
                case "create_walls": return ModelingHandlers.CreateWalls(doc, p);
                case "create_floors": return ModelingHandlers.CreateFloors(doc, p);
                case "place_family_instances": return ModelingHandlers.PlaceFamilyInstances(doc, p);
                case "create_mep_curves": return ModelingHandlers.CreateMepCurves(doc, p);
                case "create_rooms": return ModelingHandlers.CreateRooms(doc, p);
                case "edit_elements": return ModelingHandlers.EditElements(doc, p);

                // 5. Families
                case "list_loaded_families": return FamilyHandlers.ListLoadedFamilies(doc, p);
                case "load_family": return FamilyHandlers.LoadFamily(doc, p);
                case "duplicate_family_type": return FamilyHandlers.DuplicateFamilyType(doc, p);

                // 6. Views, Sheets, Schedules, Annotations
                case "list_views": return DocumentationHandlers.ListViews(doc, p);
                case "create_view": return DocumentationHandlers.CreateView(doc, p);
                case "set_view_overrides": return DocumentationHandlers.SetViewOverrides(doc, p);
                case "list_sheets": return DocumentationHandlers.ListSheets(doc, p);
                case "create_sheet_and_place_views": return DocumentationHandlers.CreateSheetAndPlaceViews(doc, p);
                case "list_schedules": return DocumentationHandlers.ListSchedules(doc, p);
                case "read_schedule": return DocumentationHandlers.ReadSchedule(doc, p);
                case "annotate_elements": return DocumentationHandlers.AnnotateElements(doc, p);

                // 7. QA & Export
                case "get_warnings": return QaExportHandlers.GetWarnings(doc, p);
                case "audit_purgeable_elements": return QaExportHandlers.AuditPurgeableElements(doc, p);
                case "export_view_image": return QaExportHandlers.ExportViewImage(doc, p);
                case "export_cad_or_pdf": return QaExportHandlers.ExportCadOrPdf(doc, p);

                default:
                    throw new InvalidOperationException("未知命令：" + method);
            }
        }
    }
}
