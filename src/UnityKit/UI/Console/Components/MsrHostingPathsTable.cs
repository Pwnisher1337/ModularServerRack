using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Shared 8-Hosting-Paths hardware and security readiness matrix (used by Groups and Workloads tabs).
    /// </summary>
    internal static class MsrHostingPathsTable
    {
        public static void Draw(string tableId, List<MsrHostingPathReadiness> paths)
        {
            if (paths == null) return;

            ImGuiStylePtr st = ImGui.GetStyle();
            float colModeW  = Mathf.Max(118f, ImGui.CalcTextSize("Hardened SLA").x + st.CellPadding.x * 2f + 12f);
            float colReadyW = Mathf.Max(124f, MsrImGuiWidgets.MeasureBadgeWidth("SET POLICY") + st.CellPadding.x * 2f + 8f);

            ImGuiTableFlags flags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersOuter | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable(tableId, 4, flags))
            {
                ImGui.TableSetupColumn("Hosting Path", ImGuiTableColumnFlags.WidthStretch, 1.3f);
                ImGui.TableSetupColumn("Mode", ImGuiTableColumnFlags.WidthFixed, colModeW);
                ImGui.TableSetupColumn("Readiness", ImGuiTableColumnFlags.WidthFixed, colReadyW);
                ImGui.TableSetupColumn("Hardware Focus & Missing Requirements", ImGuiTableColumnFlags.WidthStretch, 2.0f);
                MsrKit.TableHeaders();

                float rowH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 12f);
                for (int i = 0; i < paths.Count; i++)
                {
                    MsrHostingPathReadiness p = paths[i];
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                    ImGui.TableSetColumnIndex(0);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, p.Name, Mathf.Max(80f, ImGui.GetContentRegionAvail().x));

                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, p.Mode);

                    ImGui.TableSetColumnIndex(2);
                    string readyBadge = p.IsReady ? "READY" : (p.IsPolicyOnly ? "SET POLICY" : "NEEDS HW");
                    Vector4 readyCol  = p.IsReady ? MsrImGuiStyle.StatusOk : (p.IsPolicyOnly ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.StatusWarn);
                    MsrImGuiWidgets.Badge(readyBadge, readyCol);

                    ImGui.TableSetColumnIndex(3);
                    string detailRaw = p.IsReady
                        ? p.FocusSummary
                        : p.IsPolicyOnly
                            ? p.MissingSummary
                            : $"Missing: {p.MissingSummary}";
                    MsrImGuiWidgets.TextEllipsis(p.IsReady ? MsrImGuiStyle.TextSecondary : readyCol, detailRaw, Mathf.Max(80f, ImGui.GetContentRegionAvail().x));
                }

                ImGui.EndTable();
            }
        }
    }
}
