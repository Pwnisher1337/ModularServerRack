using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Shared neutral contract specification tables:
    /// <list type="bullet">
    ///   <item><see cref="DrawClientRfpSpecsTable"/>: pure client requirements for the Available Offers RFP board (zero target-cluster grading).</item>
    ///   <item><see cref="DrawNeutralTargetTelemetryTable"/>: factual side-by-side comparison of Client Spec vs Selected Cluster / Site raw telemetry inside the Onboarding Deploy modal (zero PASS/BLOCKED spoilers).</item>
    /// </list>
    /// </summary>
    internal static class MsrContractCompatChecklist
    {
        public struct SpecComparisonRow
        {
            public string Metric;
            public string ClientSpec;
            public string TargetTelemetry;
        }

        /// <summary>
        /// Renders pure client RFP specifications on the Available Offers board without grading or
        /// comparing against any cluster.
        /// </summary>
        public static void DrawClientRfpSpecsTable(MsrContractOffer o, MsrVmAggregateSpec startAgg)
        {
            if (o == null) return;

            MsrImGuiWidgets.BadgedSectionHeader(
                "CLIENT TECHNICAL SPECIFICATION",
                "Workload footprint, network & security requirements",
                o.IsDedicatedGroup ? "EXCLUSIVE LEASE" : (o.RequiresBlackBoxL2 ? "L2 ENCLAVE" : o.RequiresPinFirewall ? "PIN GATED" : "STANDARD"),
                o.IsDedicatedGroup ? MsrImGuiStyle.GetTierVec(4)
                    : o.RequiresBlackBoxL2 ? MsrImGuiStyle.StatusOk
                    : o.RequiresPinFirewall ? MsrImGuiStyle.AccentCyan
                    : MsrImGuiStyle.TextSecondary,
                null,
                MsrImGuiStyle.TextPrimary);
            ImGui.Spacing();

            float refCpuGhz = MsrComputePhysics.GetRefCpuClockGhz(o.Tier);
            float refGpuGhz = MsrComputePhysics.GetRefGpuClockGhz(o.Tier);

            ImGuiTableFlags flags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersOuter | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable($"##OfferRfpSpecTbl_{o.OfferId}", 2, flags))
            {
                ImGui.TableSetupColumn("Requirement", ImGuiTableColumnFlags.WidthFixed, 175f);
                ImGui.TableSetupColumn("Client Specification", ImGuiTableColumnFlags.WidthStretch, 1.0f);
                MsrKit.TableHeaders();

                float rH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 10f);

                if (o.IsDedicatedGroup)
                {
                    string floorCpu = o.MinGroupCpuCores > 0 ? $"{o.MinGroupCpuCores} pCPU" : $"{startAgg.CpuCores} vCPU";
                    string floorHosts = o.MinGroupComputeHosts > 0 ? $"{o.MinGroupComputeHosts}+ Compute Hosts · " : string.Empty;
                    string ovcPart = o.MaxGroupOvercommitRatio > 0 ? $" · Max {o.MaxGroupOvercommitRatio}:1 vCPU" : string.Empty;
                    AddTwoColRow("Dedicated Compute Floor", $"{floorHosts}{floorCpu} (Ref T{o.Tier} @ {refCpuGhz:F2} GHz){ovcPart}", MsrImGuiStyle.TextPrimary, rH);
                    AddTwoColRow("Dedicated Memory Floor", $"{MsrHardwareSpecs.FormatCapacityGb(Math.Max(o.MinGroupRamGb, startAgg.RamGb))} ECC RAM (1:1)", MsrImGuiStyle.TextPrimary, rH);
                    if (o.MinGroupGpuCores > 0 || o.MinGroupGpuVramGb > 0 || startAgg.GpuCores > 0)
                    {
                        AddTwoColRow("Dedicated GPU Floor",
                            $"{Math.Max(o.MinGroupGpuCores, startAgg.GpuCores)} pGPU · {Math.Max(o.MinGroupGpuVramGb, startAgg.GpuVramGb)} GB VRAM (Ref T{o.Tier} @ {refGpuGhz:F2} GHz)",
                            MsrImGuiStyle.TextPrimary, rH);
                    }
                    AddTwoColRow("Dedicated SAN Floor",
                        $"{MsrHardwareSpecs.FormatStorageTb(Math.Max(o.MinGroupStorageTb, o.StartTotalStorageTb))} (scales {MsrHardwareSpecs.FormatStorageTb(o.MinTotalStorageTb)}–{MsrHardwareSpecs.FormatStorageTb(o.MaxTotalStorageTb)}) · {Math.Max(o.MinGroupStorageIoGbps, startAgg.StorageIoGbps):F1} GB/s I/O",
                        MsrImGuiStyle.TextPrimary, rH);
                }
                else
                {
                    string scaleNote = o.MaxVms > o.MinVms ? $" (scales {o.MinVms}–{o.MaxVms} VMs)" : string.Empty;
                    AddTwoColRow("Starting Compute", $"{startAgg.CpuCores} vCPU across {o.StartVms} VMs{scaleNote} · Ref T{o.Tier} @ {refCpuGhz:F2} GHz", MsrImGuiStyle.TextPrimary, rH);
                    AddTwoColRow("Memory (Strict 1:1)", MsrHardwareSpecs.FormatCapacityGb(startAgg.RamGb), MsrImGuiStyle.TextPrimary, rH);
                    if (startAgg.GpuCores > 0 || startAgg.GpuVramGb > 0)
                    {
                        AddTwoColRow("GPU & VRAM (1:1 VRAM)",
                            $"{startAgg.GpuCores} vGPU · {startAgg.GpuVramGb} GB VRAM · Ref T{o.Tier} @ {refGpuGhz:F2} GHz",
                            MsrImGuiStyle.TextPrimary, rH);
                    }
                    string sanScale = o.MaxTotalStorageTb > o.StartTotalStorageTb + 0.05f
                        ? $" (up to {MsrHardwareSpecs.FormatStorageTb(o.MaxTotalStorageTb)})"
                        : string.Empty;
                    AddTwoColRow("SAN Storage & I/O",
                        $"{MsrHardwareSpecs.FormatStorageTb(o.StartTotalStorageTb)}{sanScale} · {startAgg.StorageIoGbps:F1} GB/s",
                        MsrImGuiStyle.TextPrimary, rH);
                }

                string wanTierPart = o.MinWanTier >= 2
                    ? $" · Min T{o.MinWanTier} WAN (<={MsrHardwareSpecs.GetWan(o.MinWanTier).LatencyMs} ms)"
                    : string.Empty;
                string upPart = o.Mode == MsrWorkloadMode.BatchJob && o.UploadResultGb > 0.01f
                    ? $" · Upload {o.UploadResultGb:F1} GB"
                    : string.Empty;
                AddTwoColRow("WAN & Transfer",
                    $"{startAgg.WanGbps:F1} Gbps sustained{wanTierPart} · Initial Image {o.InitialDownloadGb:F1} GB{upPart}",
                    MsrImGuiStyle.TextPrimary, rH);

                string workSig = MsrWorkloadDirector.GetOfferWorkloadSignature(o.Path, o.Mode, o.DiurnalProfile);
                AddTwoColRow("Workload Behavior", workSig, MsrImGuiStyle.AccentCyan, rH);

                string vlanSpec = (o.IsDedicatedGroup || o.RequiresBlackBoxL2)
                    ? "Single-Client Isolated VLAN (Dedicated tenancy)"
                    : "Shared or Isolated Site VLAN";
                AddTwoColRow("Network Isolation", vlanSpec,
                    (o.IsDedicatedGroup || o.RequiresBlackBoxL2) ? MsrImGuiStyle.GetTierVec(4) : MsrImGuiStyle.TextSecondary, rH);

                string secSpec = o.RequiresBlackBoxL2
                    ? "Hardened L2 Air-Gap (Online Firewall · PIN ON · Wireless OFF)"
                    : o.RequiresPinFirewall
                        ? "Authenticated Perimeter (Online Firewall · PIN ON)"
                        : "Standard Network (No Firewall required)";
                Vector4 secCol = o.RequiresBlackBoxL2 ? MsrImGuiStyle.StatusOk
                               : o.RequiresPinFirewall ? MsrImGuiStyle.AccentCyan
                               : MsrImGuiStyle.TextSecondary;
                AddTwoColRow("Security Perimeter", secSpec, secCol, rH);

                ImGui.EndTable();
            }
        }

        private static readonly List<MsrZpoolOptionInfo> _zpoolTelemetryScratch = new List<MsrZpoolOptionInfo>(8);

        /// <summary>
        /// Renders a compact, neutral side-by-side table comparing Client Spec vs Selected Cluster / Site / zpool
        /// raw telemetry inside Step 1 of the Contract Onboarding modal (no PASS/FAIL or BLOCKED grades).
        /// </summary>
        public static void DrawNeutralTargetTelemetryTable(
            MsrNetworkSnapshot snap,
            MsrContractOffer o,
            MsrGroupSnapshot grp,
            int selectedVlanId,
            MsrVmAggregateSpec startAgg,
            List<SpecComparisonRow> rowBuffer,
            string selectedPoolPref = null,
            long selectedDedicatedFwRefId = 0L)
        {
            if (snap == null || o == null || grp == null) return;

            rowBuffer.Clear();
            long scopeId = MsrHypervisorEngine.GetNetworkScopeId(snap);
            int ovcCap = MsrHypervisorEngine.GetGroupOvercommitRatio(scopeId, grp.GroupName);
            MsrGroupAllocation used = MsrHypervisorEngine.ComputeGroupAllocation(snap, grp.GroupName);
            float sanThin = MsrHypervisorEngine.GetGroupSanThinRatio(scopeId, grp.GroupName);
            float netWanUsed = MsrHypervisorEngine.ComputeNetworkCommittedWanGbps(snap);

            float refCpuGhz = MsrComputePhysics.GetRefCpuClockGhz(o.Tier);
            float refGpuGhz = MsrComputePhysics.GetRefGpuClockGhz(o.Tier);

            if (o.IsDedicatedGroup)
            {
                rowBuffer.Add(new SpecComparisonRow
                {
                    Metric = "Compute & Silicon",
                    ClientSpec = $"{o.MinGroupComputeHosts}+ H · {o.MinGroupCpuCores} pCPU (T{o.Tier} {refCpuGhz:F1}GHz)",
                    TargetTelemetry = $"{grp.OnlineActiveComputeHosts} H · {grp.OnlineCpuCores} pCPU (avg {grp.AvgCpuClockGhz:F2} GHz · {ovcCap}:1)"
                });
                rowBuffer.Add(new SpecComparisonRow
                {
                    Metric = "ECC RAM (1:1)",
                    ClientSpec = MsrHardwareSpecs.FormatCapacityGb(Math.Max(o.MinGroupRamGb, startAgg.RamGb)),
                    TargetTelemetry = $"{MsrHardwareSpecs.FormatCapacityGb(grp.OnlineRamGb)} online ({MsrHardwareSpecs.FormatCapacityGb(Math.Max(0, grp.OnlineRamGb - used.CommittedRamGb))} free)"
                });
                if (o.MinGroupGpuCores > 0 || o.MinGroupGpuVramGb > 0 || startAgg.GpuCores > 0)
                {
                    rowBuffer.Add(new SpecComparisonRow
                    {
                        Metric = "GPU & VRAM",
                        ClientSpec = $"{Math.Max(o.MinGroupGpuCores, startAgg.GpuCores)} pGPU · {Math.Max(o.MinGroupGpuVramGb, startAgg.GpuVramGb)}G (T{o.Tier} {refGpuGhz:F1}GHz)",
                        TargetTelemetry = $"{grp.OnlineGpuCores} pGPU · {grp.OnlineGpuVramGb}G VRAM (avg {grp.AvgGpuClockGhz:F2} GHz)"
                    });
                }
            }
            else
            {
                int maxVcpu = grp.OnlineCpuCores * ovcCap;
                int freeVcpu = Math.Max(0, maxVcpu - used.CommittedCpuCores);
                rowBuffer.Add(new SpecComparisonRow
                {
                    Metric = "vCPU & Silicon",
                    ClientSpec = $"{startAgg.CpuCores} vCPU (Ref T{o.Tier} {refCpuGhz:F1} GHz)",
                    TargetTelemetry = $"{freeVcpu} / {maxVcpu} vCPU free ({ovcCap}:1 · avg {grp.AvgCpuClockGhz:F2} GHz)"
                });

                int freeRam = Math.Max(0, grp.OnlineRamGb - used.CommittedRamGb);
                rowBuffer.Add(new SpecComparisonRow
                {
                    Metric = "ECC RAM (1:1)",
                    ClientSpec = MsrHardwareSpecs.FormatCapacityGb(startAgg.RamGb),
                    TargetTelemetry = $"{MsrHardwareSpecs.FormatCapacityGb(freeRam)} free / {MsrHardwareSpecs.FormatCapacityGb(grp.OnlineRamGb)}"
                });

                if (startAgg.GpuCores > 0 || startAgg.GpuVramGb > 0)
                {
                    int maxVgpu = grp.OnlineGpuCores * ovcCap;
                    int freeVgpu = Math.Max(0, maxVgpu - used.CommittedGpuCores);
                    int freeVram = Math.Max(0, grp.OnlineGpuVramGb - used.CommittedGpuVramGb);
                    rowBuffer.Add(new SpecComparisonRow
                    {
                        Metric = "vGPU & VRAM",
                        ClientSpec = $"{startAgg.GpuCores} vGPU · {startAgg.GpuVramGb}G VRAM (Ref T{o.Tier} {refGpuGhz:F1}GHz)",
                        TargetTelemetry = $"{freeVgpu}/{maxVgpu} vGPU · {freeVram}G free (avg {grp.AvgGpuClockGhz:F2} GHz)"
                    });
                }
            }

            MsrZpoolPicker.CollectClusterZpools(snap, grp, _zpoolTelemetryScratch);
            string sanTargetTelemetry;
            if (grp.OnlineStorageCount <= 0)
            {
                sanTargetTelemetry = "0 online VDEVs";
            }
            else if (MsrZpoolPicker.TryFindSelectedPool(_zpoolTelemetryScratch, selectedPoolPref, out MsrZpoolOptionInfo selPool))
            {
                string topo = MsrStorageArrayMath.FormatRaidModeShort(selPool.VdevMode);
                float pFreeVirt = Mathf.Max(0f, selPool.UsableTb * sanThin - selPool.AllocatedTb);
                float pFreePhys = Mathf.Max(0f, selPool.UsableTb - selPool.LiveUsedTb);
                float pFreeTb = Mathf.Min(pFreeVirt, pFreePhys * sanThin);
                float pFreeIo = Mathf.Max(0f, selPool.EffectiveIoGbps - selPool.LiveIoGbps);
                string thinSuffix = sanThin > 1.01f ? $" · {MsrHypervisorEngine.FormatSanThinRatioShort(sanThin)}" : string.Empty;
                sanTargetTelemetry = $"{selPool.DisplayName} ({topo}) · {MsrHardwareSpecs.FormatStorageTb(pFreeTb)} free · {pFreeIo:F1} GB/s free{thinSuffix}";
            }
            else
            {
                float virtSanTb = grp.OnlineStorageTb * sanThin;
                float freeSanTb = Math.Max(0f, virtSanTb - used.CommittedStorageTb);
                float freeIo = Math.Max(0f, grp.OnlineStorageThroughputGbps - used.CommittedStorageIoGbps);
                string thinSuffix = sanThin > 1.01f ? $" · {MsrHypervisorEngine.FormatSanThinRatioShort(sanThin)}" : string.Empty;
                sanTargetTelemetry = $"Auto ({_zpoolTelemetryScratch.Count} zpools) · {MsrHardwareSpecs.FormatStorageTb(freeSanTb)} free · {freeIo:F1} GB/s free{thinSuffix}";
            }
            rowBuffer.Add(new SpecComparisonRow
            {
                Metric = "ZFS Pool & I/O",
                ClientSpec = $"{MsrHardwareSpecs.FormatStorageTb(Math.Max(o.MinGroupStorageTb, o.StartTotalStorageTb))} · {Math.Max(o.MinGroupStorageIoGbps, startAgg.StorageIoGbps):F1} GB/s",
                TargetTelemetry = sanTargetTelemetry
            });

            float freeWan = Math.Max(0f, snap.TotalWanBandwidthGbps - netWanUsed);
            string wanNeed = o.MinWanTier >= 2
                ? $"{startAgg.WanGbps:F1} Gbps · T{o.MinWanTier}+ (<={MsrHardwareSpecs.GetWan(o.MinWanTier).LatencyMs} ms)"
                : $"{startAgg.WanGbps:F1} Gbps WAN";
            string tierCapPart = string.Empty;
            if (o.MinWanTier >= 2 && snap.LiveEnterpriseFabric != null && snap.LiveEnterpriseFabric.TieredWan.TotalCardGbps > 0.01f)
            {
                float tierCap = snap.LiveEnterpriseFabric.TieredWan.GetEffectiveGbpsForMinTier(o.MinWanTier);
                tierCapPart = $" · T{o.MinWanTier}+ Cap {tierCap:F0}G";
            }
            int dispLanUsed = snap.LiveEnterpriseFabric != null && snap.LiveEnterpriseFabric.Access.TotalServerPorts > 0
                ? snap.LiveEnterpriseFabric.Access.UsedServerPorts
                : snap.ManagedLanPorts;
            int dispLanMax = snap.LiveEnterpriseFabric != null && snap.LiveEnterpriseFabric.Access.TotalServerPorts > 0
                ? snap.LiveEnterpriseFabric.Access.TotalServerPorts
                : snap.TotalLanMaxServers;
            string wanHave = snap.TotalWanBandwidthGbps > 0.01f
                ? $"{freeWan:F1} / {snap.TotalWanBandwidthGbps:F1} Gbps free (T{snap.BestWanTier} · {snap.BestWanLatencyMs} ms{tierCapPart}) · LAN {dispLanUsed}/{dispLanMax}"
                : $"0 Gbps WAN · LAN {dispLanUsed}/{dispLanMax}";
            rowBuffer.Add(new SpecComparisonRow
            {
                Metric = "Site WAN & LAN",
                ClientSpec = wanNeed,
                TargetTelemetry = wanHave
            });

            string secNeed = o.RequiresBlackBoxL2 ? "Dedicated 1U FW (L2 PIN+WiFi OFF)"
                           : o.RequiresDedicatedFirewall ? "Dedicated 1U FW" + (o.RequiresPinFirewall ? " (PIN ON)" : string.Empty)
                           : o.RequiresPinFirewall ? "Firewall PIN ON"
                           : "Standard";
            string vlanNeed = (o.IsDedicatedGroup || o.RequiresBlackBoxL2) ? "Isolated VLAN" : "Any VLAN";
            string secHave;
            if (o.RequiresDedicatedFirewall && snap.LiveEnterpriseFabric != null && snap.LiveEnterpriseFabric.HasEnterpriseAppliances)
            {
                MsrFirewallNode chosenNode = default;
                bool foundDed = false;
                if (selectedDedicatedFwRefId != 0L && snap.LiveEnterpriseFabric.TryGetFirewallNode(selectedDedicatedFwRefId, out chosenNode) &&
                    chosenNode.IsOperational && chosenNode.IsDedicated && chosenNode.BoundContractId <= 0)
                {
                    foundDed = true;
                }
                else
                {
                    for (int f = 0; f < snap.LiveEnterpriseFabric.FirewallCount; f++)
                    {
                        MsrFirewallNode cand = snap.LiveEnterpriseFabric.Firewalls[f];
                        if (cand.IsOperational && cand.IsDedicated && cand.BoundContractId <= 0)
                        {
                            chosenNode = cand;
                            foundDed = true;
                            break;
                        }
                    }
                }
                secHave = foundDed
                    ? $"Ded FW ({chosenNode.InspectedGbps:F0}G · PIN {(chosenNode.HasPin ? "ON" : "OFF")} · WiFi {(chosenNode.WirelessEnabled ? "ON" : "OFF")})"
                    : "No Idle Dedicated 1U FW";
            }
            else
            {
                secHave = !snap.HasFirewall ? "No Firewall"
                        : !snap.PrimaryFirewallRackOnline ? "FW Standby"
                        : $"PIN {(snap.HasPin ? "ON" : "OFF")} · WiFi {(snap.WirelessEnabled ? "ON" : "OFF")}" + (snap.IsBridgedAirGapBroken ? " (Bridged)" : string.Empty);
            }
            string vlanHave;
            if (selectedVlanId <= 0)
            {
                vlanHave = "VLAN not selected";
            }
            else
            {
                MsrVlanConfig v = MsrHypervisorEngine.GetSiteVlan(scopeId, selectedVlanId);
                string tTag = v.TenancyMode == MsrVlanTenancyMode.SingleClientIsolated ? "Iso" : "Shared";
                string rTag = MsrVeVlansView.FormatRoutingCompact(v.RoutingMode);
                vlanHave = $"VLAN {v.VlanId} {v.Name} [{rTag} · {tTag} · {v.WanQosCapPct}%]";
            }
            rowBuffer.Add(new SpecComparisonRow
            {
                Metric = "Security & VLAN",
                ClientSpec = $"{secNeed} · {vlanNeed}",
                TargetTelemetry = $"{secHave} | {vlanHave}"
            });

            ImGuiTableFlags flags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersOuter | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable($"##DeployTelemetryTbl_{o.OfferId}", 3, flags))
            {
                ImGui.TableSetupColumn("Metric", ImGuiTableColumnFlags.WidthFixed, 124f);
                ImGui.TableSetupColumn("Client Spec", ImGuiTableColumnFlags.WidthStretch, 0.78f);
                ImGui.TableSetupColumn($"Selected Target ({grp.GroupName})", ImGuiTableColumnFlags.WidthStretch, 1.28f);
                MsrKit.TableHeaders();

                float rH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 7f);
                for (int i = 0; i < rowBuffer.Count; i++)
                {
                    SpecComparisonRow row = rowBuffer[i];
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);
                    ImGui.TableSetColumnIndex(0);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, row.Metric);
                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, row.ClientSpec);
                    ImGui.TableSetColumnIndex(2);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.AccentCyan, row.TargetTelemetry);
                }

                ImGui.EndTable();
            }
        }

        private static void AddTwoColRow(string label, string value, Vector4 valColor, float rowH)
        {
            ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);
            ImGui.TableSetColumnIndex(0);
            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, label);
            ImGui.TableSetColumnIndex(1);
            MsrImGuiWidgets.TextEllipsis(valColor, value);
        }

        public static int CountActiveContractsInGroup(MsrNetworkSnapshot snap, string groupName)
        {
            List<MsrActiveContract> list = MsrHypervisorEngine.GetContractsForSnapshot(snap);
            int count = 0;
            for (int i = 0; i < list.Count; i++)
            {
                MsrActiveContract c = list[i];
                if (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice) continue;
                bool inGrp = string.Equals(c.GroupName, groupName, StringComparison.OrdinalIgnoreCase);
                bool migIn = c.Phase == MsrContractPhase.Migrating && string.Equals(c.MigratingToGroup, groupName, StringComparison.OrdinalIgnoreCase);
                if (inGrp || migIn) count++;
            }
            return count;
        }
    }
}
