using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Groups Sub-Tab 2: Active Contracts hosted on the selected Group, cluster-wide
    /// evacuation / quick jumps, and live Hypervisor VMs (Contract + R&amp;D) filtered to this Group.
    /// </summary>
    internal sealed class MsrGroupWorkloadsView
    {
        private readonly List<MsrActiveContract> _groupContracts = new List<MsrActiveContract>();
        private readonly MsrVmViewState _vmViewState = new MsrVmViewState();

        public void Reset()
        {
            _vmViewState.Reset();
        }

        public void Draw(
            MsrConsoleContext ctx,
            MsrGroupSnapshot grp,
            MsrGroupAllocation grpAlloc,
            List<MsrActiveContract> netContracts,
            List<MsrHypervisorEngine.MsrRdVmEntry> netRdVms,
            ref MsrTimedBanner feedback)
        {
            MsrNetworkSnapshot snap = ctx.Snapshot;
            if (snap == null || grp == null) return;

            _groupContracts.Clear();
            int groupRdVmCount = 0;
            for (int i = 0; i < netContracts.Count; i++)
            {
                MsrActiveContract c = netContracts[i];
                bool inGrp = string.Equals(c.GroupName, grp.GroupName, StringComparison.OrdinalIgnoreCase);
                bool migIn = c.Phase == MsrContractPhase.Migrating &&
                             string.Equals(c.MigratingToGroup, grp.GroupName, StringComparison.OrdinalIgnoreCase);
                if (inGrp || migIn)
                    _groupContracts.Add(c);
            }
            for (int i = 0; i < netRdVms.Count; i++)
            {
                if (string.Equals(netRdVms[i].GroupName, grp.GroupName, StringComparison.OrdinalIgnoreCase))
                    groupRdVmCount++;
            }

            // =================================================================
            // 1. ACTIVE CONTRACTS ON THIS GROUP
            // =================================================================
            MsrImGuiWidgets.BadgedSectionHeader(
                $"CONTRACTS ON '{grp.GroupName}' ({_groupContracts.Count})",
                grpAlloc.IncomingMigrationCount > 0 ? $"+{grpAlloc.IncomingMigrationCount} migrating in" : "Click Inspect to manage scaling, migration, or offboarding",
                _groupContracts.Count > 0 ? $"{_groupContracts.Count} ACTIVE" : "IDLE",
                _groupContracts.Count > 0 ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.TextMuted,
                null,
                MsrImGuiStyle.TextPrimary);
            ImGui.Spacing();

            // Quick cluster workload toolbar
            bool hasEvacuate = !ctx.ViewOnly && grpAlloc.ActiveContractCount > 0 && snap.Groups.Count > 1;
            if (hasEvacuate)
            {
                if (MsrGroupPicker.DrawAnnotatedGroupCombo(
                        snap,
                        "##GrpWkEvacCombo",
                        "Evacuate All Contracts to...",
                        selectedGroup: null,
                        evaluateGroup: dst =>
                        {
                            MsrActiveContract ded = MsrHypervisorEngine.FindDedicatedContractForGroup(snap, dst.GroupName);
                            bool ok = ded == null && dst.OnlineComputeCount > 0;
                            string lbl = ded != null
                                ? $"{dst.GroupName}  [Exclusively leased]"
                                : dst.OnlineComputeCount <= 0
                                    ? $"{dst.GroupName}  [No online Compute]"
                                    : $"{dst.GroupName}  ({dst.OnlineComputeCount}C · {MsrHardwareSpecs.FormatCapacityGb(dst.OnlineRamGb)} · {MsrHardwareSpecs.FormatStorageTb(dst.OnlineStorageTb)})";
                            return (ok, lbl);
                        },
                        out string destGroup,
                        excludeGroup: grp.GroupName,
                        disableNonReady: true,
                        minWidth: 230f))
                {
                    ctx.Motherboard.SendEvacuateGroup(ctx.GetAnchorRackForGroupOps(), grp.GroupName, destGroup);
                    feedback.Show($"Started evacuating '{grp.GroupName}' -> '{destGroup}'.", 4.5f, MsrImGuiStyle.AccentOrange);
                    ctx.RequestRefresh();
                }
                ImGui.SameLine();
            }

            if (MsrImGuiWidgets.Button("Browse Offers##GrpWkToOffers", MsrImGuiStyle.TonePrimary))
                ctx.OpenContracts(MsrContractsSubTab.Offers);

            if (grpAlloc.TotalVmCount + groupRdVmCount > 0)
            {
                ImGui.SameLine();
                if (MsrImGuiWidgets.Button("Open in Workloads Tab##GrpWkToTab", MsrImGuiStyle.ToneDark))
                    ctx.OpenWorkloads(grp.GroupName);
            }

            ImGui.Spacing();

            if (_groupContracts.Count == 0)
            {
                MsrImGuiWidgets.InfoBox(
                    "GrpNoContractsInfo",
                    $"No active client contracts on '{grp.GroupName}'",
                    groupRdVmCount > 0
                        ? $"This group is currently running {groupRdVmCount} preemptible R&D worker VM(s) on idle headroom. Accept an Offer in the Contracts tab to start earning Credits."
                        : "Accept an Offer in the Contracts tab targeting this Group to start hosting VMs and earning Credits.",
                    MsrImGuiStyle.TextSecondary,
                    badgeText: "IDLE");
            }
            else
            {
                DrawGroupContractsTable(ctx, grp);
            }

            ImGui.Spacing();

            // =================================================================
            // 2. LIVE HYPERVISOR VMs IN THIS GROUP (REUSES SHARED MsrVmTableView)
            // =================================================================
            int totalGroupVms = grpAlloc.TotalVmCount + groupRdVmCount;
            string vmHint = groupRdVmCount > 0
                ? $"{grpAlloc.RunningVmCount}/{grpAlloc.TotalVmCount} contract VMs + {groupRdVmCount} preemptible R&D VMs (yield automatically)"
                : $"{grpAlloc.RunningVmCount}/{grpAlloc.TotalVmCount} contract VMs online · Click any host to inspect";
            MsrImGuiWidgets.BadgedSectionHeader(
                $"LIVE VMs IN '{grp.GroupName}' ({totalGroupVms})",
                vmHint,
                grpAlloc.HasCpuContention ? "CPU OVER!" : (totalGroupVms > 0 ? "LIVE" : "NONE"),
                grpAlloc.HasCpuContention ? MsrImGuiStyle.StatusErr : (totalGroupVms > 0 ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.TextMuted),
                null,
                MsrImGuiStyle.AccentCyan);
            ImGui.Spacing();

            if (totalGroupVms == 0)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "No VMs are currently running in this Server Group.");
            }
            else
            {
                MsrVmTableView.DrawGroupedOrFlatNetworkVms(
                    ctx,
                    $"##GrpLiveVmsTbl_{grp.GroupName}",
                    netContracts,
                    netRdVms,
                    grp.GroupName,
                    _vmViewState);
            }
        }

        private void DrawGroupContractsTable(MsrConsoleContext ctx, MsrGroupSnapshot grp)
        {
            ImGuiStylePtr st = ImGui.GetStyle();
            float stW = Mathf.Max(110f, MsrImGuiWidgets.MeasureBadgeWidth("FLOOR BREACH") + st.CellPadding.x * 2f + 4f);
            float rateW = Mathf.Max(105f, ImGui.CalcTextSize("+99,999 Cr/hr").x + st.CellPadding.x * 2f + 8f);
            float inspectW = MsrImGuiWidgets.MeasureButtonWidth("Inspect");
            float actW = inspectW + st.CellPadding.x * 2f + 6f;

            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable($"##GrpContractsTbl_{grp.GroupName}", 6, flags))
            {
                ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, stW);
                ImGui.TableSetupColumn("Contract & Client", ImGuiTableColumnFlags.WidthStretch, 1.35f);
                ImGui.TableSetupColumn("Payout", ImGuiTableColumnFlags.WidthFixed, rateW);
                ImGui.TableSetupColumn("SLA / Progress", ImGuiTableColumnFlags.WidthStretch, 0.95f);
                ImGui.TableSetupColumn("Footprint", ImGuiTableColumnFlags.WidthStretch, 1.15f);
                ImGui.TableSetupColumn("Action", ImGuiTableColumnFlags.WidthFixed, actW);
                ImGui.TableHeadersRow();

                float rowH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 10f);
                for (int i = 0; i < _groupContracts.Count; i++)
                {
                    MsrActiveContract c = _groupContracts[i];
                    (string phTxt, Vector4 phCol) = MsrConsoleFormatters.GetContractPhaseBadge(c);
                    int dispPay = Math.Max(1, Mathf.RoundToInt(c.CurrentPayoutPerCycle * MsrConfig.ContractPayoutMultiplier));

                    ImGui.PushID(c.ContractId);
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                    ImGui.TableSetColumnIndex(0);
                    MsrImGuiWidgets.Badge(phTxt, phCol);

                    ImGui.TableSetColumnIndex(1);
                    MsrConsoleFormatters.DrawDiurnalBadge(c.DiurnalProfile);
                    ImGui.SameLine(0f, 5f);
                    if (c.IsDedicatedGroup)
                    {
                        MsrImGuiWidgets.Badge("DED", MsrImGuiStyle.GetTierVec(4));
                        ImGui.SameLine(0f, 5f);
                    }
                    bool migIn = c.Phase == MsrContractPhase.Migrating &&
                                 string.Equals(c.MigratingToGroup, grp.GroupName, StringComparison.OrdinalIgnoreCase);
                    string titleTxt = migIn ? $"[Incoming] {c.Title} ({c.ClientName})" : $"{c.Title} ({c.ClientName})";
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, titleTxt);

                    ImGui.TableSetColumnIndex(2);
                    if (c.Mode == MsrWorkloadMode.SlaContinuous)
                    {
                        if (c.Phase == MsrContractPhase.Downloading)
                        {
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, $"Nom +{dispPay:N0}/hr");
                        }
                        else if (c.IsSlaPayoutSuspended)
                        {
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusErr, "0 Cr/hr");
                        }
                        else
                        {
                            int livePay = MsrMeteredBilling.GetDisplayLiveSlaRateInt(
                                c, MsrConfig.ContractPayoutMultiplier, MsrHypervisorEngine.MarketRateMultiplier);
                            Vector4 rateCol = c.SlaFaultSeverity == MsrSlaFaultSeverity.MildTrouble
                                ? MsrImGuiStyle.StatusWarn
                                : MsrImGuiStyle.AccentOrange;
                            MsrImGuiWidgets.TextColored(rateCol, $"+{livePay:N0} Cr/hr");
                            if (ImGui.IsItemHovered())
                                MsrImGuiWidgets.ShowTooltip($"Live Metered: +{livePay:N0} Cr/hr ({c.LiveUsageIndex:F2}x usage)\nNominal: +{dispPay:N0} Cr/hr · SLA {c.SlaHealth:F0}%");
                        }
                    }
                    else
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.UnitCompute, $"{dispPay:N0} Cr");
                    }

                    ImGui.TableSetColumnIndex(3);
                    if (c.Phase == MsrContractPhase.Downloading || c.Phase == MsrContractPhase.Uploading || (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice))
                    {
                        string xLbl = c.Phase == MsrContractPhase.Downloading ? "DL" : c.Phase == MsrContractPhase.Uploading ? "UP" : "EXIT";
                        MsrImGuiWidgets.UsageBar(c.TransferFraction, $"{xLbl} {c.TransferFraction * 100f:F0}%", phCol);
                    }
                    else if (c.Phase == MsrContractPhase.Migrating)
                    {
                        MsrImGuiWidgets.UsageBar(c.MigrationFraction, $"MIG {c.MigrationFraction * 100f:F0}%", MsrImGuiStyle.AccentOrange);
                    }
                    else if (c.Mode == MsrWorkloadMode.BatchJob)
                    {
                        MsrImGuiWidgets.UsageBar(c.BatchFraction, $"Batch {c.BatchFraction * 100f:F0}%", MsrImGuiStyle.UnitCompute);
                    }
                    else
                    {
                        Vector4 slaCol = c.SlaHealth < 50f ? MsrImGuiStyle.StatusErr
                                       : c.SlaHealth < MsrHypervisorEngine.SlaPayoutMinHealth ? MsrImGuiStyle.StatusWarn
                                       : MsrImGuiStyle.StatusOk;
                        MsrImGuiWidgets.UsageBar(c.SlaHealth / 100f, $"SLA {c.SlaHealth:F0}%", slaCol);
                    }

                    ImGui.TableSetColumnIndex(4);
                    string gpu = c.TotalGpuTflops > 0.01f ? $" · {c.TotalGpuTflops:F0} TF" : string.Empty;
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary,
                        $"{c.RunningVmCount}/{c.Vms.Count} VM · {c.TotalCpuCores}v · {MsrHardwareSpecs.FormatCapacityGb(c.TotalRamGb)}{gpu} · {MsrHardwareSpecs.FormatStorageTb(c.TotalStorageTb)}");

                    ImGui.TableSetColumnIndex(5);
                    if (MsrImGuiWidgets.Button($"Inspect##gc_{c.ContractId}", MsrImGuiStyle.TonePrimary, minWidth: inspectW))
                        ctx.OpenContract(c.ContractId);

                    ImGui.PopID();
                }

                ImGui.EndTable();
            }
        }
    }
}
