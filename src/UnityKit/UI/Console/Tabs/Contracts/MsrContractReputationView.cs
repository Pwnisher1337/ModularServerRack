using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Contracts Sub-Tab 3: 8 Hosting Paths Sector Reputation table and Recent Contract History log.
    /// </summary>
    internal sealed class MsrContractReputationView
    {
        public void Draw()
        {
            MsrImGuiWidgets.SectionHeader(
                "8 HOSTING PATHS — SECTOR REPUTATION",
                "Unlocks higher-paying Contracts (Hardware Tiers unlock via Research)",
                MsrImGuiStyle.AccentOrange);
            ImGui.Spacing();

            ImGuiStylePtr st = ImGui.GetStyle();
            float rankW = Mathf.Max(110f, MsrImGuiWidgets.MeasureBadgeWidth("RANK 4 / 4") + st.CellPadding.x * 2f + 6f);
            float compW = Mathf.Max(115f, ImGui.CalcTextSize("999 Completed").x + st.CellPadding.x * 2f + 10f);

            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable("##RepTable", 4, flags))
            {
                ImGui.TableSetupColumn("Hosting Path", ImGuiTableColumnFlags.WidthStretch, 1.3f);
                ImGui.TableSetupColumn("Sector Rank", ImGuiTableColumnFlags.WidthFixed, rankW);
                ImGui.TableSetupColumn("XP Progress", ImGuiTableColumnFlags.WidthStretch, 1.4f);
                ImGui.TableSetupColumn("Completed", ImGuiTableColumnFlags.WidthFixed, compW);
                ImGui.TableHeadersRow();

                float rH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 14f);
                for (int i = 0; i < MsrHypervisorEngine.Reputations.Length; i++)
                {
                    MsrPathReputation rep = MsrHypervisorEngine.Reputations[i];
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);
                    ImGui.TableSetColumnIndex(0);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, MsrContractGenerator.GetPathShortName(rep.Path));
                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.Badge($"RANK {rep.Rank} / 4", MsrImGuiStyle.GetTierVec(rep.Rank));
                    ImGui.TableSetColumnIndex(2);
                    string xpTxt = rep.Rank >= 4
                        ? $"{rep.Xp} / {MsrPathReputation.MaxXp} XP (MAX RANK)"
                        : $"{rep.Xp} / {rep.NextRankXp} XP";
                    MsrImGuiWidgets.UsageBar(rep.RankProgress, xpTxt, MsrImGuiStyle.GetTierVec(rep.Rank));
                    ImGui.TableSetColumnIndex(3);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, $"{rep.CompletedContracts} Completed");
                }
                ImGui.EndTable();
            }

            ImGui.Spacing();

            int histCount = MsrHypervisorEngine.RecentHistory.Count;
            int succeededCnt = 0;
            int breachedCnt = 0;
            long netHistoryCr = 0L;
            for (int i = 0; i < histCount; i++)
            {
                MsrCompletedLogEntry h = MsrHypervisorEngine.RecentHistory[i];
                if (h.Succeeded) succeededCnt++;
                else if (h.RepDelta < 0) breachedCnt++;
                netHistoryCr += h.TotalEarnedCredits;
            }

            string histHint = histCount > 0
                ? $"{succeededCnt} completed · {breachedCnt} breached · Net {(netHistoryCr >= 0 ? "+" : "")}{netHistoryCr:N0} Cr"
                : null;
            MsrImGuiWidgets.SectionHeader($"RECENT CONTRACT HISTORY ({histCount})", histHint);
            ImGui.Spacing();

            if (histCount == 0)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "No completed or terminated contracts yet.");
                return;
            }

            if (ImGui.BeginTable("##HistoryTable", 5, flags))
            {
                float outW = Mathf.Max(104f, MsrImGuiWidgets.MeasureBadgeWidth("COMPLETED") + st.CellPadding.x * 2f + 6f);
                ImGui.TableSetupColumn("Outcome", ImGuiTableColumnFlags.WidthFixed, outW);
                ImGui.TableSetupColumn("Contract", ImGuiTableColumnFlags.WidthStretch, 1.3f);
                ImGui.TableSetupColumn("Path", ImGuiTableColumnFlags.WidthFixed, 140f);
                ImGui.TableSetupColumn("Net Cr", ImGuiTableColumnFlags.WidthFixed, 125f);
                ImGui.TableSetupColumn("Details", ImGuiTableColumnFlags.WidthStretch, 1.5f);
                ImGui.TableHeadersRow();

                float rH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 12f);
                for (int i = 0; i < histCount; i++)
                {
                    MsrCompletedLogEntry h = MsrHypervisorEngine.RecentHistory[i];
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);
                    ImGui.TableSetColumnIndex(0);
                    string histBadge = h.Succeeded ? "COMPLETED" : (h.RepDelta < 0 ? "BREACHED" : "CANCELLED");
                    Vector4 histCol = h.Succeeded ? MsrImGuiStyle.StatusOk : (h.RepDelta < 0 ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn);
                    MsrImGuiWidgets.Badge(histBadge, histCol);
                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, $"{h.Title} ({h.ClientName})");
                    ImGui.TableSetColumnIndex(2);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, MsrContractGenerator.GetPathShortName(h.Path));
                    ImGui.TableSetColumnIndex(3);
                    Vector4 crCol = h.TotalEarnedCredits < 0L ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.AccentOrange;
                    string crStr = h.TotalEarnedCredits > 0L ? $"+{h.TotalEarnedCredits:N0} Cr" : $"{h.TotalEarnedCredits:N0} Cr";
                    MsrImGuiWidgets.TextColored(crCol, crStr);
                    ImGui.TableSetColumnIndex(4);
                    MsrImGuiWidgets.TextEllipsis(h.RepDelta < 0 ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.TextSecondary, h.OutcomeNote);
                }
                ImGui.EndTable();
            }
        }
    }
}
