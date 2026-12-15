using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Assets.Scripts;
using ModularServerRack.UI;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Culture-invariant serialization to <c>world.xml</c> and live multiplayer network sync payloads.
    /// </summary>
    internal static class MsrHypervisorPersistence
    {
        public static MsrRack12U FindPrimaryPersistenceRack()
        {
            MsrRack12U best = null;
            foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
            {
                if (rack == null || rack.IsBeingDestroyed || rack.IsCursor || rack.ReferenceId <= 0L) continue;
                if (best == null || rack.ReferenceId < best.ReferenceId)
                    best = rack;
            }
            return best;
        }

        public static bool IsPrimaryPersistenceRack(MsrRack12U rack)
        {
            return rack != null && FindPrimaryPersistenceRack() == rack;
        }

        private static MsrRackControlMotherboard FindPrimaryFallbackMotherboard()
        {
            if (FindPrimaryPersistenceRack() != null) return null;
            MsrRackControlMotherboard best = null;
            foreach (MsrRackControlMotherboard mobo in MsrRackControlMotherboard.ActiveMotherboards)
            {
                if (mobo == null || mobo.IsBeingDestroyed || mobo.IsCursor || mobo.ReferenceId <= 0L) continue;
                if (best == null || mobo.ReferenceId < best.ReferenceId)
                    best = mobo;
            }
            return best;
        }

        public static bool IsPrimaryFallbackSyncMotherboard(MsrRackControlMotherboard mobo)
        {
            return mobo != null && FindPrimaryFallbackMotherboard() == mobo;
        }

        public static void DispatchNetworkSimSync()
        {
            MsrRack12U primaryRack = FindPrimaryPersistenceRack();
            if (primaryRack != null)
            {
                primaryRack.QueueNetworkSimSync();
                return;
            }
            FindPrimaryFallbackMotherboard()?.QueueNetworkSimSync();
        }

        public static string ExportSerializedState()
        {
            var sb = new StringBuilder(2048);
            AppendCoreSerializedLines(sb);
            return sb.ToString();
        }

        public static string ExportNetworkSyncState()
        {
            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder(4096);
            AppendCoreSerializedLines(sb);

            for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[i];
                sb.AppendLine(string.Format(inv, "CTEL|{0}|{1:R}|{2}|{3:R}|{4}|{5}|{6}|{7}|{8:R}|{9:R}|{10:R}",
                    c.ContractId, c.LastTransferRateGBps, Esc(c.TransferBottleneck),
                    c.LastMigrationRateGBps, Esc(c.MigrationBottleneck), Esc(c.HealthNote),
                    c.IsDedicatedFloorBreached ? 1 : 0,
                    (int)c.SlaFaultSeverity, c.LiveUsageIndex, c.LiveRateCrHr, c.LiveExtraStorageIoGbps));

                for (int v = 0; v < c.Vms.Count; v++)
                {
                    MsrVmInstance vm = c.Vms[v];
                    sb.AppendLine(string.Format(inv, "VTEL|{0}|{1}|{2}|{3}|{4:R}|{5:R}|{6:R}|{7:R}|{8}|{9:R}|{10:R}|{11:R}|{12:R}|{13:R}|{14:R}",
                        c.ContractId, v, Esc(vm.HostComputeName), Esc(vm.HostRackName),
                        vm.DemandCpuMhz, vm.LiveCpuMhz, vm.LiveCpuDuty, vm.ContentionPct, Esc(vm.StatusNote),
                        vm.LiveRamGb, vm.LiveGpuTflops, vm.LiveGpuDuty, vm.LiveStorageIoGbps, vm.LiveWanGbps, vm.LiveLanGbps));
                }
            }

            var utelIds = new HashSet<long>(MsrHypervisorContext.UnitLoadByRefId.Keys);
            foreach (long k in MsrHypervisorContext.UnitLedFlagsByRefId.Keys) utelIds.Add(k);
            foreach (long k in MsrHypervisorContext.HostLiveCpuMhzByRefId.Keys) utelIds.Add(k);
            foreach (long k in MsrHypervisorContext.HostAllocatedVcpuByRefId.Keys) utelIds.Add(k);
            foreach (long uid in utelIds)
            {
                float uLoad = MsrHypervisorContext.UnitLoadByRefId.TryGetValue(uid, out float l) ? l : 0f;
                byte uFlags = MsrHypervisorContext.UnitLedFlagsByRefId.TryGetValue(uid, out byte fl) ? fl : (byte)0;
                float uMhz = MsrHypervisorContext.HostLiveCpuMhzByRefId.TryGetValue(uid, out float m) ? m : 0f;
                int uVcpu = MsrHypervisorContext.HostAllocatedVcpuByRefId.TryGetValue(uid, out int vc) ? vc : 0;
                sb.AppendLine(string.Format(inv, "UTEL|{0}|{1:R}|{2}|{3:R}|{4}", uid, uLoad, (int)uFlags, uMhz, uVcpu));
            }

            for (int i = 0; i < MsrHypervisorContext.ActiveRdVms.Count; i++)
            {
                MsrHypervisorEngine.MsrRdVmEntry e = MsrHypervisorContext.ActiveRdVms[i];
                MsrVmInstance vm = e.Vm;
                sb.AppendLine(string.Format(inv,
                    "RDVM|{0}|{1}|{2}|{3}|{4:R}|{5}|{6}|{7}|{8}|{9}|{10}|{11}|{12}|{13}|{14}|{15}|{16:R}|{17:R}|{18:R}|{19:R}|{20:R}|{21}|{22:R}|{23:R}|{24:R}|{25:R}|{26:R}",
                    vm.VmId, Esc(vm.Name), vm.CpuCores, vm.RamGb, vm.GpuTflops, vm.GpuVramGb,
                    (int)vm.Status, vm.HostComputeRefId, Esc(vm.HostComputeName), Esc(vm.HostRackName),
                    e.HostRackRefId, e.ScopeId, Esc(e.GroupName), Esc(e.ProjectTitle), (int)e.NodeId,
                    e.IsTransferWorker ? 1 : 0, vm.LifecycleProgress, vm.LifecycleDurationSec,
                    vm.DemandCpuMhz, vm.LiveCpuMhz, vm.LiveCpuDuty, Esc(vm.StatusNote),
                    vm.LiveRamGb, vm.LiveGpuTflops,
                    vm.LiveStorageIoGbps, vm.LiveWanGbps, vm.LiveLanGbps));
            }

            MsrResearchEngine.AppendNetworkTelemetryLines(sb);
            return sb.ToString();
        }

        private static void AppendCoreSerializedLines(StringBuilder sb)
        {
            var inv = CultureInfo.InvariantCulture;
            sb.AppendLine($"V3|{MsrHypervisorContext.AccountCredits}|{MsrHypervisorContext.NextOfferId}|{MsrHypervisorContext.NextContractId}|{MsrHypervisorContext.NextVmId}|{MsrHypervisorContext.NextOrderId}");

            for (int i = 0; i < MsrHypervisorContext.Reputations.Length; i++)
                sb.AppendLine($"REP|{i}|{MsrHypervisorContext.Reputations[i].Xp}|{MsrHypervisorContext.Reputations[i].CompletedContracts}");

            for (int i = 0; i < MsrHypervisorContext.AvailableOffers.Count; i++)
            {
                MsrContractOffer o = MsrHypervisorContext.AvailableOffers[i];
                sb.AppendLine(string.Format(inv,
                    "OFF|{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}|{8}|{9}|{10:R}|{11:R}|{12:R}|{13}|{14}|{15:R}|{16}|{17:R}|{18:R}|{19:R}|{20}|{21}|{22}|{23}|{24:R}|{25:R}|{26:R}|{27:R}|{28:R}|{29}|{30}|{31}|{32}|{33}|{34}|{35:R}|{36}|{37:R}|{38:R}|{39}|{40}",
                    o.OfferId, Esc(o.ClientName), Esc(o.Title), Esc(o.VmPrefix), (int)o.Path, (int)o.Mode, o.Tier,
                    o.MinVms, o.StartVms, o.MaxVms,
                    o.MinExtraStorageTb, o.StartExtraStorageTb, o.MaxExtraStorageTb,
                    o.VmCpuCores, o.VmRamGb, o.VmGpuTflops, o.VmGpuVramGb,
                    o.VmStorageTb, o.VmStorageIoGbps, o.VmWanGbps,
                    o.MinWanTier, o.RequiresPinFirewall ? 1 : 0, o.RequiresBlackBoxL2 ? 1 : 0, o.StrictZeroThrottle ? 1 : 0,
                    o.InitialDownloadGb, o.ExpansionVmDownloadGb, o.UploadResultGb,
                    o.BatchComputeWorkUnits, o.BatchDeadlineSeconds,
                    o.PayoutPerCycle, o.ReputationReward,
                    (int)o.Size, o.MinGroupComputeHosts, o.MinGroupCpuCores, o.MinGroupRamGb,
                    o.MinGroupGpuTflops, o.MinGroupGpuVramGb, o.MinGroupStorageTb, o.MinGroupStorageIoGbps,
                    o.MaxGroupOvercommitRatio, (int)o.DiurnalProfile));
            }

            for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[i];
                sb.AppendLine(string.Format(inv,
                    "CON|{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}|{8}|{9}|{10}|{11}|{12:R}|{13:R}|{14:R}|{15}|{16}|{17:R}|{18}|{19:R}|{20:R}|{21:R}|{22}|{23}|{24}|{25}|{26:R}|{27:R}|{28}|{29:R}|{30:R}|{31:R}|{32:R}|{33:R}|{34:R}|{35:R}|{36:R}|{37}|{38:R}|{39:R}|{40}|{41}|{42}|{43}|{44}|{45}|{46:R}|{47:R}|{48:R}|{49}|{50}|{51}|{52}|{53:R}|{54}|{55:R}|{56:R}|{57}|{58:R}|{59:R}|{60:R}|{61}|{62:R}|{63:R}|{64:R}",
                    c.ContractId, Esc(c.ClientName), Esc(c.Title), Esc(c.VmPrefix), (int)c.Path, (int)c.Mode, c.Tier,
                    Esc(c.GroupName), c.AnchorRackRefId, c.AutoApproveScaling ? 1 : 0,
                    c.MinVms, c.MaxVms, c.MinExtraStorageTb, c.MaxExtraStorageTb, c.CurrentExtraStorageTb,
                    c.VmCpuCores, c.VmRamGb, c.VmGpuTflops, c.VmGpuVramGb,
                    c.VmStorageTb, c.VmStorageIoGbps, c.VmWanGbps,
                    c.MinWanTier, c.RequiresPinFirewall ? 1 : 0, c.RequiresBlackBoxL2 ? 1 : 0, c.StrictZeroThrottle ? 1 : 0,
                    c.ExpansionVmDownloadGb, c.UploadResultGb,
                    (int)c.Phase, c.AgeSeconds, c.CycleTimerSeconds, c.SlaHealth,
                    c.TransferTotalGb, c.TransferDoneGb,
                    c.BatchTotalUnits, c.BatchProgressUnits, c.BatchDeadlineRemainingSec,
                    Esc(c.MigratingToGroup), c.MigrationTotalGb, c.MigrationDoneGb,
                    c.BasePayoutPerCycle, c.CurrentPayoutPerCycle, c.ReputationReward,
                    c.TotalEarnedCredits, c.CyclesPaid, c.NextVmSequence, c.NextScalingTimerSec,
                    c.OffboardNoticeRemainingSec, c.OffboardNoticeTotalSec,
                    (int)c.Size, c.MinGroupComputeHosts, c.MinGroupCpuCores, c.MinGroupRamGb,
                    c.MinGroupGpuTflops, c.MinGroupGpuVramGb, c.MinGroupStorageTb, c.MinGroupStorageIoGbps,
                    c.MaxGroupOvercommitRatio, c.DynamicOrchestratorTimerSec, c.DynamicTargetLoadFrac, c.LiveExtraStorageTb,
                    (int)c.DiurnalProfile, c.CycleUsageIntegral, c.ContractTermSeconds, c.CyclePayableSeconds));

                for (int v = 0; v < c.Vms.Count; v++)
                {
                    MsrVmInstance vm = c.Vms[v];
                    sb.AppendLine(string.Format(inv,
                        "VM|{0}|{1}|{2}|{3}|{4:R}|{5}|{6:R}|{7:R}|{8:R}|{9}|{10}|{11:R}|{12:R}|{13:R}|{14:R}|{15:R}",
                        vm.VmId, Esc(vm.Name), vm.CpuCores, vm.RamGb, vm.GpuTflops, vm.GpuVramGb,
                        vm.StorageTb, vm.StorageIoGbps, vm.WanGbps, (int)vm.Status,
                        vm.HostComputeRefId, vm.DownloadTotalGb, vm.DownloadDoneGb,
                        vm.LifecycleProgress, vm.LifecycleDurationSec, vm.LiveStorageTb));
                }

                if (c.PendingOrder != null)
                {
                    MsrChangeOrder ord = c.PendingOrder;
                    sb.AppendLine(string.Format(inv,
                        "ORD|{0}|{1}|{2:R}|{3}|{4:R}|{5:R}|{6}",
                        ord.OrderId, ord.DeltaVms, ord.DeltaExtraStorageTb, ord.DeltaPayoutPerCycle,
                        ord.ExpiresInSeconds, ord.TotalWindowSeconds, Esc(ord.Reason)));
                }
            }

            for (int i = 0; i < MsrHypervisorContext.RecentHistory.Count; i++)
            {
                MsrCompletedLogEntry h = MsrHypervisorContext.RecentHistory[i];
                sb.AppendLine(string.Format(inv,
                    "HIS|{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}",
                    h.ContractId, Esc(h.Title), Esc(h.ClientName), (int)h.Path,
                    h.Succeeded ? 1 : 0, h.TotalEarnedCredits, h.RepDelta, Esc(h.OutcomeNote)));
            }

            foreach (var kv in MsrHypervisorContext.GroupOvercommitCap)
                sb.AppendLine($"GOVC|{Esc(kv.Key)}|{kv.Value}");

            foreach (var kv in MsrHypervisorContext.GroupPlacementPolicy)
                sb.AppendLine($"GPOL|{Esc(kv.Key)}|{(int)kv.Value}");

            foreach (var kv in MsrHypervisorContext.GroupSanThinRatio)
                sb.AppendLine(string.Format(inv, "GTHN|{0}|{1:R}", Esc(kv.Key), kv.Value));

            MsrResearchEngine.AppendSerializedLines(sb);
        }

        public static void ImportSerializedState(string payload)
        {
            if (string.IsNullOrWhiteSpace(payload)) return;
            try
            {
                MsrHypervisorContext.ResetAll();
                string[] lines = payload.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                ImportCoreSerializedLines(lines, allowTelemetry: false);

                UpgradeLegacyVmNames();
                MsrResearchEngine.RefreshAllElectronicsPrinters();
                MsrContractCommandService.EnsureOffersPopulated();
                MsrHypervisorContext.StateRevision++;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ModularServerRack] Failed to import simulation state (starting clean): {ex.Message}");
                MsrHypervisorContext.ResetAll();
                MsrContractCommandService.EnsureOffersPopulated();
            }
        }

        public static void ImportNetworkSyncState(string payload)
        {
            if (GameManager.RunSimulation || string.IsNullOrWhiteSpace(payload)) return;
            try
            {
                int prevUnlockedMask = MsrResearchEngine.GetUnlockedBitmask();
                string prevBanner = MsrResearchEngine.LastUnlockBanner;
                float prevBannerExp = MsrResearchEngine.LastUnlockBannerExpireTime;

                MsrHypervisorContext.SwapUnitLedBuffers();
                MsrHypervisorContext.ResetStateInternal(preservePrevLedsAndBeacon: true);
                MsrResearchEngine.ResetForNetworkSync();

                string[] lines = payload.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                ImportCoreSerializedLines(lines, allowTelemetry: true);

                for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
                {
                    var vms = MsrHypervisorContext.ActiveContracts[ci].Vms;
                    for (int vi = 0; vi < vms.Count; vi++)
                    {
                        MsrVmInstance vm = vms[vi];
                        if (vm.HostComputeRefId == 0L) continue;
                        if (!MsrHypervisorContext.VmsByHostRefId.TryGetValue(vm.HostComputeRefId, out var hList))
                        {
                            hList = new List<MsrVmInstance>();
                            MsrHypervisorContext.VmsByHostRefId[vm.HostComputeRefId] = hList;
                        }
                        hList.Add(vm);
                    }
                }

                UpgradeLegacyVmNames();
                int newUnlockedMask = MsrResearchEngine.GetUnlockedBitmask();
                if (newUnlockedMask != prevUnlockedMask)
                {
                    MsrResearchEngine.RefreshAllElectronicsPrinters();
                    MsrResearchEngine.ApplyClientUnlockDiff(prevUnlockedMask, newUnlockedMask);
                }
                else if (!string.IsNullOrEmpty(prevBanner) && Time.unscaledTime < prevBannerExp)
                {
                    MsrResearchEngine.RestoreBannerIfActive(prevBanner, prevBannerExp);
                }

                foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
                {
                    if (rack == null || rack.IsBeingDestroyed || rack.IsCursor) continue;
                    var structs = rack.RailBoard?.Structures;
                    if (structs == null) continue;
                    for (int i = 0; i < structs.Count; i++)
                    {
                        if (!(structs[i] is MsrRackUnit u) || u.IsBeingDestroyed) continue;
                        byte curF = MsrHypervisorContext.GetUnitLedFlags(u.ReferenceId);
                        byte prevF = MsrHypervisorContext.PrevUnitLedFlagsByRefId.TryGetValue(u.ReferenceId, out byte pf) ? pf : (byte)0;
                        if (curF != prevF)
                        {
                            rack.MarkLedsDirty();
                            break;
                        }
                        if (u is IMsrComputeHostContainer container)
                        {
                            var blades = new List<IMsrComputeHost>(8);
                            container.CollectComputeHosts(blades);
                            bool bladeChanged = false;
                            for (int b = 0; b < blades.Count; b++)
                            {
                                long bid = blades[b].HostRefId;
                                byte bCur = MsrHypervisorContext.GetUnitLedFlags(bid);
                                byte bPrev = MsrHypervisorContext.PrevUnitLedFlagsByRefId.TryGetValue(bid, out byte bpf) ? bpf : (byte)0;
                                if (bCur != bPrev) { bladeChanged = true; break; }
                            }
                            if (bladeChanged)
                            {
                                rack.MarkLedsDirty();
                                break;
                            }
                        }
                    }
                }

                MsrHypervisorContext.StateRevision++;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ModularServerRack] Failed to import network sync state: {ex.Message}");
            }
        }

        private static void ImportCoreSerializedLines(string[] lines, bool allowTelemetry)
        {
            bool legacyV1Payouts = false;
            bool isPreV3Save = false;
            MsrActiveContract curContract = null;
            Dictionary<int, MsrActiveContract> contractById = allowTelemetry
                ? new Dictionary<int, MsrActiveContract>()
                : null;

            for (int i = 0; i < lines.Length; i++)
            {
                string[] p = lines[i].Split('|');
                if (p.Length < 2) continue;

                switch (p[0])
                {
                    case "V1":
                        legacyV1Payouts = true;
                        isPreV3Save = true;
                        goto case "V3";

                    case "V2":
                        isPreV3Save = true;
                        goto case "V3";

                    case "V3":
                        if (p.Length >= 6)
                        {
                            MsrHypervisorContext.AccountCredits = ParseLong(p[1]);
                            MsrHypervisorContext.NextOfferId = Math.Max(100, ParseInt(p[2], 100));
                            MsrHypervisorContext.NextContractId = Math.Max(1, ParseInt(p[3], 1));
                            MsrHypervisorContext.NextVmId = Math.Max(1, ParseInt(p[4], 1));
                            MsrHypervisorContext.NextOrderId = Math.Max(1, ParseInt(p[5], 1));
                        }
                        break;

                    case "REP":
                        if (p.Length >= 4)
                        {
                            int idx = ParseInt(p[1], -1);
                            if (idx >= 0 && idx < MsrHypervisorContext.Reputations.Length)
                            {
                                MsrHypervisorContext.Reputations[idx].Xp = Mathf.Clamp(ParseInt(p[2]), 0, MsrPathReputation.MaxXp);
                                MsrHypervisorContext.Reputations[idx].CompletedContracts = Math.Max(0, ParseInt(p[3]));
                            }
                        }
                        break;

                    case "OFF":
                        if (p.Length >= 32)
                        {
                            int offId = ParseInt(p[1]);
                            var offPath = (MsrHostingPathKind)Mathf.Clamp(ParseInt(p[5]), 0, 7);
                            var offMode = (MsrWorkloadMode)Mathf.Clamp(ParseInt(p[6]), 0, 1);
                            MsrHypervisorContext.AvailableOffers.Add(new MsrContractOffer
                            {
                                OfferId = offId,
                                ClientName = Unesc(p[2]),
                                Title = Unesc(p[3]),
                                VmPrefix = Unesc(p[4]),
                                Path = offPath,
                                Mode = offMode,
                                Tier = Mathf.Clamp(ParseInt(p[7], 1), 1, 4),
                                MinVms = Math.Max(1, ParseInt(p[8], 1)),
                                StartVms = Math.Max(1, ParseInt(p[9], 1)),
                                MaxVms = Math.Max(1, ParseInt(p[10], 1)),
                                MinExtraStorageTb = ParseFloat(p[11]),
                                StartExtraStorageTb = ParseFloat(p[12]),
                                MaxExtraStorageTb = ParseFloat(p[13]),
                                VmCpuCores = ParseInt(p[14], 4),
                                VmRamGb = ParseInt(p[15], 8),
                                VmGpuTflops = ParseFloat(p[16]),
                                VmGpuVramGb = ParseInt(p[17]),
                                VmStorageTb = ParseFloat(p[18], 1f),
                                VmStorageIoGbps = ParseFloat(p[19], 0.5f),
                                VmWanGbps = ParseFloat(p[20]),
                                MinWanTier = ParseInt(p[21]),
                                RequiresPinFirewall = ParseInt(p[22]) != 0,
                                RequiresBlackBoxL2 = ParseInt(p[23]) != 0,
                                StrictZeroThrottle = ParseInt(p[24]) != 0,
                                InitialDownloadGb = ParseFloat(p[25], 4f),
                                ExpansionVmDownloadGb = ParseFloat(p[26], 1.5f),
                                UploadResultGb = ParseFloat(p[27]),
                                BatchComputeWorkUnits = ParseFloat(p[28]),
                                BatchDeadlineSeconds = ParseFloat(p[29]),
                                PayoutPerCycle = ParseInt(p[30], 250),
                                ReputationReward = ParseInt(p[31], 25),
                                Size = p.Length >= 33
                                    ? (MsrContractSize)Mathf.Clamp(ParseInt(p[32]), 0, 3)
                                    : MsrContractGenerator.InferSizeFromVmCount(Math.Max(1, ParseInt(p[9], 1)), Math.Max(1, ParseInt(p[10], 1))),
                                MinGroupComputeHosts = p.Length >= 34 ? ParseInt(p[33]) : 0,
                                MinGroupCpuCores = p.Length >= 35 ? ParseInt(p[34]) : 0,
                                MinGroupRamGb = p.Length >= 36 ? ParseInt(p[35]) : 0,
                                MinGroupGpuTflops = p.Length >= 37 ? ParseFloat(p[36]) : 0f,
                                MinGroupGpuVramGb = p.Length >= 38 ? ParseInt(p[37]) : 0,
                                MinGroupStorageTb = p.Length >= 39 ? ParseFloat(p[38]) : 0f,
                                MinGroupStorageIoGbps = p.Length >= 40 ? ParseFloat(p[39]) : 0f,
                                MaxGroupOvercommitRatio = p.Length >= 41 ? ParseInt(p[40]) : 0,
                                DiurnalProfile = p.Length >= 42
                                    ? (MsrDiurnalProfile)Mathf.Clamp(ParseInt(p[41]), 0, 2)
                                    : MsrLivingVmSim.InferDefaultDiurnalProfile(offPath, offMode, offId)
                            });
                        }
                        break;

                    case "CON":
                        if (p.Length >= 48)
                        {
                            int conId = ParseInt(p[1]);
                            var conPath = (MsrHostingPathKind)Mathf.Clamp(ParseInt(p[5]), 0, 7);
                            var conMode = (MsrWorkloadMode)Mathf.Clamp(ParseInt(p[6]), 0, 1);
                            float cycTimer = Math.Max(0f, ParseFloat(p[31]));
                            float parsedSla = Mathf.Clamp(ParseFloat(p[32], 100f), 0f, 100f);
                            float rawUsageInt = p.Length >= 64 ? Math.Max(0f, ParseFloat(p[63])) : cycTimer;
                            float initPaySec;
                            float initUsageInt;
                            if (p.Length >= 66)
                            {
                                initPaySec = Mathf.Clamp(ParseFloat(p[65]), 0f, cycTimer + 2f);
                                initUsageInt = rawUsageInt;
                            }
                            else if (parsedSla >= MsrHypervisorEngine.SlaPayoutMinHealth)
                            {
                                float sf = Mathf.Clamp(parsedSla / 100f, MsrHypervisorEngine.SlaPayoutMinHealth / 100f, 1.0f);
                                initPaySec = cycTimer * sf;
                                initUsageInt = rawUsageInt * sf;
                            }
                            else
                            {
                                initPaySec = 0f;
                                initUsageInt = 0f;
                            }
                            curContract = new MsrActiveContract
                            {
                                ContractId = conId,
                                ClientName = Unesc(p[2]),
                                Title = Unesc(p[3]),
                                VmPrefix = Unesc(p[4]),
                                Path = conPath,
                                Mode = conMode,
                                Tier = Mathf.Clamp(ParseInt(p[7], 1), 1, 4),
                                GroupName = Unesc(p[8]),
                                AnchorRackRefId = ParseLong(p[9]),
                                AutoApproveScaling = ParseInt(p[10]) != 0,
                                MinVms = Math.Max(1, ParseInt(p[11], 1)),
                                MaxVms = Math.Max(1, ParseInt(p[12], 1)),
                                MinExtraStorageTb = ParseFloat(p[13]),
                                MaxExtraStorageTb = ParseFloat(p[14]),
                                CurrentExtraStorageTb = ParseFloat(p[15]),
                                VmCpuCores = ParseInt(p[16], 4),
                                VmRamGb = ParseInt(p[17], 8),
                                VmGpuTflops = ParseFloat(p[18]),
                                VmGpuVramGb = ParseInt(p[19]),
                                VmStorageTb = ParseFloat(p[20], 1f),
                                VmStorageIoGbps = ParseFloat(p[21], 0.5f),
                                VmWanGbps = ParseFloat(p[22]),
                                MinWanTier = ParseInt(p[23]),
                                RequiresPinFirewall = ParseInt(p[24]) != 0,
                                RequiresBlackBoxL2 = ParseInt(p[25]) != 0,
                                StrictZeroThrottle = ParseInt(p[26]) != 0,
                                ExpansionVmDownloadGb = ParseFloat(p[27], 1.5f),
                                UploadResultGb = ParseFloat(p[28]),
                                Phase = (MsrContractPhase)Mathf.Clamp(ParseInt(p[29]), 0, 6),
                                AgeSeconds = ParseFloat(p[30]),
                                CycleTimerSeconds = cycTimer,
                                SlaHealth = parsedSla,
                                TransferTotalGb = ParseFloat(p[33]),
                                TransferDoneGb = ParseFloat(p[34]),
                                BatchTotalUnits = ParseFloat(p[35]),
                                BatchProgressUnits = ParseFloat(p[36]),
                                BatchDeadlineRemainingSec = ParseFloat(p[37]),
                                MigratingToGroup = Unesc(p[38]),
                                MigrationTotalGb = ParseFloat(p[39]),
                                MigrationDoneGb = ParseFloat(p[40]),
                                BasePayoutPerCycle = ParseInt(p[41], 250),
                                CurrentPayoutPerCycle = ParseInt(p[42], 250),
                                ReputationReward = ParseInt(p[43], 25),
                                TotalEarnedCredits = ParseLong(p[44]),
                                CyclesPaid = ParseInt(p[45]),
                                NextVmSequence = Math.Max(1, ParseInt(p[46], 1)),
                                NextScalingTimerSec = ParseFloat(p[47], 90f),
                                OffboardNoticeRemainingSec = p.Length >= 49 ? ParseFloat(p[48]) : 0f,
                                OffboardNoticeTotalSec = p.Length >= 50 ? ParseFloat(p[49]) : 0f,
                                Size = p.Length >= 51
                                    ? (MsrContractSize)Mathf.Clamp(ParseInt(p[50]), 0, 3)
                                    : MsrContractGenerator.InferSizeFromVmCount(Math.Max(1, ParseInt(p[11], 1)), Math.Max(1, ParseInt(p[12], 1))),
                                MinGroupComputeHosts = p.Length >= 52 ? ParseInt(p[51]) : 0,
                                MinGroupCpuCores = p.Length >= 53 ? ParseInt(p[52]) : 0,
                                MinGroupRamGb = p.Length >= 54 ? ParseInt(p[53]) : 0,
                                MinGroupGpuTflops = p.Length >= 55 ? ParseFloat(p[54]) : 0f,
                                MinGroupGpuVramGb = p.Length >= 56 ? ParseInt(p[55]) : 0,
                                MinGroupStorageTb = p.Length >= 57 ? ParseFloat(p[56]) : 0f,
                                MinGroupStorageIoGbps = p.Length >= 58 ? ParseFloat(p[57]) : 0f,
                                MaxGroupOvercommitRatio = p.Length >= 59 ? ParseInt(p[58]) : 0,
                                DynamicOrchestratorTimerSec = p.Length >= 60 ? ParseFloat(p[59], 45f) : 45f,
                                DynamicTargetLoadFrac = p.Length >= 61 ? ParseFloat(p[60], 0.55f) : 0.55f,
                                LiveExtraStorageTb = p.Length >= 62 ? Math.Max(0f, ParseFloat(p[61])) : 0f,
                                DiurnalProfile = p.Length >= 63
                                    ? (MsrDiurnalProfile)Mathf.Clamp(ParseInt(p[62]), 0, 2)
                                    : MsrLivingVmSim.InferDefaultDiurnalProfile(conPath, conMode, conId),
                                CycleUsageIntegral = initUsageInt,
                                ContractTermSeconds = p.Length >= 65 ? Math.Max(0f, ParseFloat(p[64])) : 0f,
                                CyclePayableSeconds = initPaySec
                            };
                            MsrHypervisorContext.ActiveContracts.Add(curContract);
                            if (contractById != null)
                                contractById[curContract.ContractId] = curContract;
                        }
                        break;

                    case "VM":
                        if (curContract != null && p.Length >= 14)
                        {
                            curContract.Vms.Add(new MsrVmInstance
                            {
                                VmId = ParseInt(p[1]),
                                Name = Unesc(p[2]),
                                CpuCores = ParseInt(p[3], 4),
                                RamGb = ParseInt(p[4], 8),
                                GpuTflops = ParseFloat(p[5]),
                                GpuVramGb = ParseInt(p[6]),
                                StorageTb = ParseFloat(p[7], 1f),
                                StorageIoGbps = ParseFloat(p[8], 0.5f),
                                WanGbps = ParseFloat(p[9]),
                                Status = (MsrVmStatus)Mathf.Clamp(ParseInt(p[10]), 0, 6),
                                HostComputeRefId = ParseLong(p[11]),
                                DownloadTotalGb = ParseFloat(p[12]),
                                DownloadDoneGb = ParseFloat(p[13]),
                                LifecycleProgress = p.Length >= 15 ? ParseFloat(p[14]) : 0f,
                                LifecycleDurationSec = p.Length >= 16 ? ParseFloat(p[15], 3.5f) : 3.5f,
                                LiveStorageTb = p.Length >= 17 ? Math.Max(0f, ParseFloat(p[16])) : 0f
                            });
                        }
                        break;

                    case "ORD":
                        if (curContract != null && p.Length >= 8)
                        {
                            curContract.PendingOrder = new MsrChangeOrder
                            {
                                OrderId = ParseInt(p[1]),
                                DeltaVms = ParseInt(p[2]),
                                DeltaExtraStorageTb = ParseFloat(p[3]),
                                DeltaPayoutPerCycle = ParseInt(p[4]),
                                ExpiresInSeconds = ParseFloat(p[5], 120f),
                                TotalWindowSeconds = ParseFloat(p[6], 240f),
                                Reason = Unesc(p[7])
                            };
                        }
                        break;

                    case "HIS":
                        if (p.Length >= 9)
                        {
                            MsrHypervisorContext.RecentHistory.Add(new MsrCompletedLogEntry
                            {
                                ContractId = ParseInt(p[1]),
                                Title = Unesc(p[2]),
                                ClientName = Unesc(p[3]),
                                Path = (MsrHostingPathKind)Mathf.Clamp(ParseInt(p[4]), 0, 7),
                                Succeeded = ParseInt(p[5]) != 0,
                                TotalEarnedCredits = ParseLong(p[6]),
                                RepDelta = ParseInt(p[7]),
                                OutcomeNote = Unesc(p[8])
                            });
                        }
                        break;

                    case "GOVC":
                        if (p.Length >= 3 && MsrHypervisorContext.TryParseScopedGroupKey(Unesc(p[1]), out long govcScope, out string govcGrp))
                            MsrHypervisorContext.SetGroupOvercommitRatio(govcScope, govcGrp, ParseInt(p[2], MsrHypervisorEngine.DefaultOvercommitRatio));
                        break;

                    case "GPOL":
                        if (p.Length >= 3 && MsrHypervisorContext.TryParseScopedGroupKey(Unesc(p[1]), out long gpolScope, out string gpolGrp))
                            MsrHypervisorContext.SetGroupPlacementPolicy(gpolScope, gpolGrp, MsrHypervisorContext.NormalizePlacementPolicy(ParseInt(p[2], (int)MsrHypervisorEngine.DefaultPlacementPolicy)));
                        break;

                    case "GTHN":
                        if (p.Length >= 3 && MsrHypervisorContext.TryParseScopedGroupKey(Unesc(p[1]), out long gthnScope, out string gthnGrp))
                            MsrHypervisorContext.SetGroupSanThinRatio(gthnScope, gthnGrp, ParseFloat(p[2], MsrHypervisorEngine.DefaultSanThinRatio));
                        break;

                    case "RACT":
                    case "RNOD":
                    case "RGRP":
                        MsrResearchEngine.ImportSerializedLine(p);
                        break;

                    case "CTEL":
                        if (allowTelemetry && p.Length >= 7 && contractById != null &&
                            contractById.TryGetValue(ParseInt(p[1]), out MsrActiveContract cTel))
                        {
                            cTel.LastTransferRateGBps = ParseFloat(p[2]);
                            cTel.TransferBottleneck = Unesc(p[3]);
                            cTel.LastMigrationRateGBps = ParseFloat(p[4]);
                            cTel.MigrationBottleneck = Unesc(p[5]);
                            cTel.HealthNote = Unesc(p[6]);
                            if (p.Length >= 8)
                                cTel.IsDedicatedFloorBreached = ParseInt(p[7]) != 0;
                            if (p.Length >= 9)
                                cTel.SlaFaultSeverity = (MsrSlaFaultSeverity)Mathf.Clamp(ParseInt(p[8]), 0, 2);
                            if (p.Length >= 11)
                            {
                                cTel.LiveUsageIndex = ParseFloat(p[9], 1f);
                                cTel.LiveRateCrHr = Math.Max(0f, ParseFloat(p[10]));
                            }
                            if (p.Length >= 12)
                                cTel.LiveExtraStorageIoGbps = Math.Max(0f, ParseFloat(p[11]));
                        }
                        break;

                    case "VTEL":
                        if (allowTelemetry && p.Length >= 10 && contractById != null &&
                            contractById.TryGetValue(ParseInt(p[1]), out MsrActiveContract vc))
                        {
                            int vmIdx = ParseInt(p[2], -1);
                            if (vmIdx >= 0 && vmIdx < vc.Vms.Count)
                            {
                                MsrVmInstance vm = vc.Vms[vmIdx];
                                vm.HostComputeName = Unesc(p[3]);
                                vm.HostRackName = Unesc(p[4]);
                                vm.DemandCpuMhz = ParseFloat(p[5]);
                                vm.LiveCpuMhz = ParseFloat(p[6]);
                                vm.LiveCpuDuty = ParseFloat(p[7]);
                                vm.ContentionPct = ParseFloat(p[8]);
                                vm.StatusNote = Unesc(p[9]);
                                if (p.Length >= 16)
                                {
                                    vm.LiveRamGb = ParseFloat(p[10]);
                                    vm.LiveGpuTflops = ParseFloat(p[11]);
                                    vm.LiveGpuDuty = ParseFloat(p[12]);
                                    vm.LiveStorageIoGbps = ParseFloat(p[13]);
                                    vm.LiveWanGbps = ParseFloat(p[14]);
                                    vm.LiveLanGbps = ParseFloat(p[15]);
                                    vm.GpuLoadProfile = MsrLivingVmSim.ResolveGpuLoadProfile(vm.Name, vc.Path, vc.Mode, vm.GpuTflops);
                                }
                            }
                        }
                        break;

                    case "UTEL":
                        if (allowTelemetry && p.Length >= 6)
                        {
                            long uid = ParseLong(p[1]);
                            if (uid != 0L)
                            {
                                MsrHypervisorContext.UnitLoadByRefId[uid] = ParseFloat(p[2]);
                                MsrHypervisorContext.UnitLedFlagsByRefId[uid] = (byte)Mathf.Clamp(ParseInt(p[3]), 0, 255);
                                MsrHypervisorContext.HostLiveCpuMhzByRefId[uid] = ParseFloat(p[4]);
                                MsrHypervisorContext.HostAllocatedVcpuByRefId[uid] = ParseInt(p[5]);
                            }
                        }
                        break;

                    case "RDVM":
                        if (allowTelemetry && p.Length >= 23)
                        {
                            var rdVm = new MsrVmInstance
                            {
                                VmId = ParseInt(p[1]),
                                Name = Unesc(p[2]),
                                CpuCores = ParseInt(p[3]),
                                RamGb = ParseInt(p[4]),
                                GpuTflops = ParseFloat(p[5]),
                                GpuVramGb = ParseInt(p[6]),
                                Status = (MsrVmStatus)Mathf.Clamp(ParseInt(p[7]), 0, 6),
                                HostComputeRefId = ParseLong(p[8]),
                                HostComputeName = Unesc(p[9]),
                                HostRackName = Unesc(p[10]),
                                LifecycleProgress = ParseFloat(p[17]),
                                LifecycleDurationSec = ParseFloat(p[18], 3.0f),
                                DemandCpuMhz = ParseFloat(p[19]),
                                LiveCpuMhz = ParseFloat(p[20]),
                                LiveCpuDuty = ParseFloat(p[21]),
                                StatusNote = Unesc(p[22]),
                                LiveRamGb = p.Length >= 25 ? ParseFloat(p[23]) : 0f,
                                LiveGpuTflops = p.Length >= 25 ? ParseFloat(p[24]) : 0f,
                                LiveStorageIoGbps = p.Length >= 28 ? ParseFloat(p[25]) : 0f,
                                LiveWanGbps = p.Length >= 28 ? ParseFloat(p[26]) : 0f,
                                LiveLanGbps = p.Length >= 28 ? ParseFloat(p[27]) : 0f
                            };
                            if (rdVm.GpuTflops > 0.01f && rdVm.LiveGpuTflops > 0f)
                                rdVm.LiveGpuDuty = Mathf.Clamp01(rdVm.LiveGpuTflops / rdVm.GpuTflops);
                            var rdEntry = new MsrHypervisorEngine.MsrRdVmEntry
                            {
                                Vm = rdVm,
                                HostRackRefId = ParseLong(p[11]),
                                ScopeId = ParseLong(p[12]),
                                GroupName = Unesc(p[13]),
                                ProjectTitle = Unesc(p[14]),
                                NodeId = (MsrResearchNodeId)Mathf.Clamp(ParseInt(p[15]), -1, MsrResearchEngine.Nodes.Length - 1),
                                IsTransferWorker = ParseInt(p[16]) != 0
                            };
                            MsrHypervisorContext.RegisterRdVm(rdEntry);
                        }
                        break;

                    case "RWLD":
                    case "RNTEL":
                    case "RGTEL":
                        if (allowTelemetry)
                            MsrResearchEngine.ImportNetworkTelemetryLine(p);
                        break;
                }
            }

            // Ensure legacy V1/V2 saves initialize persisted LiveStorageTb / LiveExtraStorageTb consistently
            for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[i];
                if (c.Phase == MsrContractPhase.Downloading) continue;
                float fill = c.Mode == MsrWorkloadMode.BatchJob ? 0.70f : 0.55f;
                if (c.CurrentExtraStorageTb > 0.001f && c.LiveExtraStorageTb <= 0.0001f)
                    c.LiveExtraStorageTb = c.CurrentExtraStorageTb * fill;
                for (int v = 0; v < c.Vms.Count; v++)
                {
                    MsrVmInstance vm = c.Vms[v];
                    if (vm.StorageTb > 0.001f && !vm.IsDownloadingExpansion && vm.LiveStorageTb <= 0.0001f)
                        vm.LiveStorageTb = vm.StorageTb * fill;
                }
            }

            // V1/V2 -> V3 migration guard: defer 4:1 seeding until BuildNetworkBuckets runs
            // RebindBridgedNetworkPolicies so bridged/lowest-ReferenceId explicit GOVC caps are preserved.
            if (isPreV3Save && !allowTelemetry)
            {
                MsrHypervisorContext.PendingLegacyV2GroupOvercommitMigration = true;
            }

            // One-time seamless migration for legacy V1 saves (SLA switched from Cr/min -> Cr/hr at 90x lower, Batch / 15)
            if (legacyV1Payouts && !allowTelemetry)
            {
                for (int i = 0; i < MsrHypervisorContext.AvailableOffers.Count; i++)
                {
                    MsrContractOffer o = MsrHypervisorContext.AvailableOffers[i];
                    o.PayoutPerCycle = o.Mode == MsrWorkloadMode.SlaContinuous
                        ? Math.Max(10, Mathf.RoundToInt(o.PayoutPerCycle * (2f / 3f)))
                        : Math.Max(5, Mathf.RoundToInt(o.PayoutPerCycle / 15f));
                }
                for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
                {
                    MsrActiveContract c = MsrHypervisorContext.ActiveContracts[i];
                    if (c.Mode == MsrWorkloadMode.SlaContinuous)
                    {
                        c.BasePayoutPerCycle = Math.Max(10, Mathf.RoundToInt(c.BasePayoutPerCycle * (2f / 3f)));
                        c.CurrentPayoutPerCycle = Math.Max(10, Mathf.RoundToInt(c.CurrentPayoutPerCycle * (2f / 3f)));
                        if (c.PendingOrder != null)
                            c.PendingOrder.DeltaPayoutPerCycle = Mathf.RoundToInt(c.PendingOrder.DeltaPayoutPerCycle * (2f / 3f));
                    }
                    else
                    {
                        c.BasePayoutPerCycle = Math.Max(5, Mathf.RoundToInt(c.BasePayoutPerCycle / 15f));
                        c.CurrentPayoutPerCycle = Math.Max(5, Mathf.RoundToInt(c.CurrentPayoutPerCycle / 15f));
                    }
                }
            }
        }

        private static void UpgradeLegacyVmNames()
        {
            var usedPrefixes = MsrHypervisorContext.CollectActiveDeploymentPrefixes();
            for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[i];
                if (!MsrContractGenerator.IsLegacyGenericPrefix(c.VmPrefix)) continue;

                string newPrefix = MsrContractGenerator.BuildDeploymentPrefix(c.ClientName, c.Title, c.ContractId, usedPrefixes);
                usedPrefixes.Add(newPrefix);
                c.VmPrefix = newPrefix;

                // Clear old names first so per-role numbering starts cleanly from -01
                for (int v = 0; v < c.Vms.Count; v++)
                    c.Vms[v].Name = string.Empty;
                for (int v = 0; v < c.Vms.Count; v++)
                    c.Vms[v].Name = MsrContractGenerator.NextTopologyVmName(c, forcedSlotIndex: v);

                c.NextVmSequence = Math.Max(c.NextVmSequence, c.Vms.Count + 1);
            }
        }

        public static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace("%", "%25").Replace("|", "%7C").Replace("\r", "").Replace("\n", " ");
        }

        public static string Unesc(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace("%7C", "|").Replace("%25", "%");
        }

        private static int ParseInt(string s, int def = 0) =>
            int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : def;

        private static long ParseLong(string s, long def = 0L) =>
            long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : def;

        private static float ParseFloat(string s, float def = 0f) =>
            float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : def;
    }
}
