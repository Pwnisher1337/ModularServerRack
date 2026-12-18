using System;
using System.Collections.Generic;
using ModularServerRack.UI;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Strict single-host multi-dimensional bin-packing and Distributed Resource Scheduler (DRS)
    /// for Balanced vs. Consolidated VM placement and dry-run admission checks.
    /// </summary>
    internal static class MsrVmPlacementScheduler
    {
        private const float ConsolidatedMhzSoftTarget = 0.80f;

        private sealed class SimPackHost
        {
            public long HostRefId;
            public int CapCpu;
            public int MaxVcpu;
            public int FreeCpu;
            public float CapCpuMhz;
            public float AvgCpuClockGhz;
            public float AvgGpuClockGhz;
            public float UsedEstMhz;
            public int CapRam;
            public int FreeRam;
            public int MaxVgpu;
            public int FreeGpuCores;
            public int CapGpuVram;
            public int FreeGpuVram;
            public int AssignedVmCount;
            public MsrHostAffinityRole AffinityRole;
        }

        private struct SimPackVm
        {
            public long PinnedHostRefId;
            public bool IsHardPinned;
            public int ContractTier;
            public MsrVmClass Class;
            public MsrHostAffinityRole AffinityRole;
            public int CpuCores;
            public int RamGb;
            public int GpuCores;
            public int GpuVramGb;
            public float EstMhz;
            public float Weight;
        }

        // Reusable zero-GC buffers for PlaceGroupVmsStrict & SimulateStrictGroupPack
        private static int _bufHostCap;
        private static int[] _baseCpu = new int[16];
        private static int[] _baseRam = new int[16];
        private static int[] _baseGpu = new int[16];
        private static int[] _baseVram = new int[16];
        private static int[] _baseVmCnt = new int[16];
        private static float[] _baseEstMhz = new float[16];
        private static int[] _freeCpu = new int[16];
        private static int[] _freeRam = new int[16];
        private static int[] _freeGpu = new int[16];
        private static int[] _freeVram = new int[16];
        private static int[] _vmCnt = new int[16];
        private static float[] _usedEstMhz = new float[16];
        private static readonly List<MsrVmInstance> _pinnedScratch = new List<MsrVmInstance>(32);
        private static readonly List<MsrVmInstance> _unpinnedScratch = new List<MsrVmInstance>(32);
        private static readonly Dictionary<MsrVmInstance, int> _mapSticky = new Dictionary<MsrVmInstance, int>(64);
        private static readonly Dictionary<MsrVmInstance, int> _mapPol = new Dictionary<MsrVmInstance, int>(64);
        private static readonly Dictionary<MsrVmInstance, int> _mapCons = new Dictionary<MsrVmInstance, int>(64);
        private static readonly Dictionary<MsrVmInstance, int> _mapTight = new Dictionary<MsrVmInstance, int>(64);

        private static void EnsureHostScratchCapacity(int hc)
        {
            if (hc <= _bufHostCap) return;
            int newCap = Math.Max(16, Math.Max(hc, _bufHostCap * 2));
            _baseCpu = new int[newCap];
            _baseRam = new int[newCap];
            _baseGpu = new int[newCap];
            _baseVram = new int[newCap];
            _baseVmCnt = new int[newCap];
            _baseEstMhz = new float[newCap];
            _freeCpu = new int[newCap];
            _freeRam = new int[newCap];
            _freeGpu = new int[newCap];
            _freeVram = new int[newCap];
            _vmCnt = new int[newCap];
            _usedEstMhz = new float[newCap];
            _bufHostCap = newCap;
        }

        /// <summary>
        /// Clears host affinity on unpinned operational VMs in the target Server Group so the next tick immediately
        /// re-places all of them in Largest-First order according to the Group's chosen Placement Policy
        /// (Balanced = spread load evenly, Consolidated = pack fewest hosts) while strictly obeying
        /// physical per-host RAM, GPU VRAM, and overcommit vCPU / vGPU caps. User-pinned VMs keep their pins.
        /// </summary>
        public static int RebalanceGroup(long scopeId, HashSet<long> networkRackIds, string groupName)
        {
            string clean = MsrServerGroups.SanitizeGroupName(groupName);
            if (string.IsNullOrEmpty(clean)) return 0;

            int rebalanced = 0;
            for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[i];
                if (!string.Equals(c.GroupName, clean, StringComparison.OrdinalIgnoreCase)) continue;
                if (c.Phase == MsrContractPhase.Downloading || c.Phase == MsrContractPhase.Uploading ||
                    (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice))
                    continue;
                if (networkRackIds != null && networkRackIds.Count > 0 && c.AnchorRackRefId != 0L && !networkRackIds.Contains(c.AnchorRackRefId))
                    continue;
                if (networkRackIds == null && scopeId > 0L && c.AnchorRackRefId != 0L && c.AnchorRackRefId != scopeId)
                    continue;

                for (int v = 0; v < c.Vms.Count; v++)
                {
                    MsrVmInstance vm = c.Vms[v];
                    if (vm.Status == MsrVmStatus.ShuttingDown || vm.IsDownloadingExpansion) continue;
                    if (vm.IsHostPinned) continue;
                    vm.HostComputeRefId = 0L;
                    rebalanced++;
                }
            }

            if (rebalanced > 0)
            {
                // Run placement immediately on next UpdateFrame so UI reflects rebalanced hosts right away
                MsrHypervisorContext.TickAccumulator = MsrHypervisorContext.TickIntervalSeconds;
                MsrHypervisorContext.StateRevision++;
                MsrHypervisorContext.RequestImmediateNetworkSync();
            }
            return rebalanced;
        }

        public static bool CanGroupStrictBinPack(
            MsrNetworkSnapshot snap,
            MsrGroupSnapshot grp,
            List<MsrVmSpec> incomingSpecs,
            int incomingTier,
            MsrHostingPathKind incomingPath,
            int overcommitCap,
            int excludeContractId,
            out string reason,
            MsrDiurnalProfile incomingDiurnalProfile = MsrDiurnalProfile.AlwaysOn)
        {
            reason = string.Empty;
            var baseHosts = new List<SimPackHost>();
            int maxHostVcpu = 0, maxHostRam = 0, maxHostVgpu = 0, maxHostVram = 0;

            for (int i = 0; i < grp.Members.Count; i++)
            {
                MsrGroupMemberSnapshot m = grp.Members[i];
                if (!m.Unit.IsCompute) continue;
                bool hostOnline = m.Rack != null && m.Rack.IsOnline && !m.Rack.IsHalted &&
                                  MsrHypervisorContext.GetHostMaintenanceState(m.Unit.ReferenceId) == MsrHostMaintenanceState.Active;
                if (!hostOnline) continue;

                int mv = m.Unit.Specs.CpuCores * overcommitCap;
                int mg = m.Unit.Specs.GpuCores * overcommitCap;
                if (mv > maxHostVcpu) maxHostVcpu = mv;
                if (m.Unit.Specs.RamGb > maxHostRam) maxHostRam = m.Unit.Specs.RamGb;
                if (mg > maxHostVgpu) maxHostVgpu = mg;
                if (m.Unit.Specs.GpuVramGb > maxHostVram) maxHostVram = m.Unit.Specs.GpuVramGb;

                baseHosts.Add(new SimPackHost
                {
                    HostRefId = m.Unit.ReferenceId,
                    CapCpu = m.Unit.Specs.CpuCores,
                    MaxVcpu = mv,
                    FreeCpu = mv,
                    CapCpuMhz = m.Unit.Specs.CpuMhz,
                    AvgCpuClockGhz = m.Unit.Specs.AvgCpuClockGhz,
                    AvgGpuClockGhz = m.Unit.Specs.AvgGpuClockGhz,
                    UsedEstMhz = 0f,
                    CapRam = m.Unit.Specs.RamGb,
                    FreeRam = m.Unit.Specs.RamGb,
                    MaxVgpu = mg,
                    FreeGpuCores = mg,
                    CapGpuVram = m.Unit.Specs.GpuVramGb,
                    FreeGpuVram = m.Unit.Specs.GpuVramGb,
                    AffinityRole = m.Unit.AffinityRole
                });
            }

            if (baseHosts.Count == 0)
            {
                reason = "No online Active Compute host in cluster";
                return false;
            }

            // 1. Check whether EVERY incoming VM can fit on at least one single physical server when empty
            for (int i = 0; i < incomingSpecs.Count; i++)
            {
                MsrVmSpec s = incomingSpecs[i];
                bool anyHostBigEnough = false;
                for (int h = 0; h < baseHosts.Count; h++)
                {
                    var bh = baseHosts[h];
                    if (bh.MaxVcpu >= s.CpuCores && bh.CapRam >= s.RamGb &&
                        bh.MaxVgpu >= s.GpuCores && bh.CapGpuVram >= s.GpuVramGb)
                    {
                        anyHostBigEnough = true;
                        break;
                    }
                }
                if (!anyHostBigEnough)
                {
                    string tag = MsrContractGenerator.GetVmClassTag(s.Class);
                    if (s.GpuCores > maxHostVgpu || s.GpuVramGb > maxHostVram)
                        reason = $"No single host fits [{tag}] VM (needs {s.GpuCores} vGPU/{s.GpuVramGb}G VRAM; max host {maxHostVgpu} vGPU/{maxHostVram}G at {overcommitCap}:1)";
                    else if (s.RamGb > maxHostRam)
                        reason = $"No single host fits [{tag}] VM (needs {s.RamGb} GB RAM; max host {maxHostRam} GB)";
                    else if (s.CpuCores > maxHostVcpu)
                        reason = $"No single host fits [{tag}] VM (needs {s.CpuCores} vCPU; max host {maxHostVcpu} vCPU at {overcommitCap}:1)";
                    else
                        reason = $"No single host fits [{tag}] VM ({s.CpuCores}v/{s.RamGb}G" +
                                 (s.GpuCores > 0 ? $"/{s.GpuCores}g" : string.Empty) + ")";
                    return false;
                }
            }

            // 2. Gather all committed VMs already in this Group + incoming VMs and test strict single-host bin-packing
            var allVms = new List<SimPackVm>(incomingSpecs.Count + 16);
            var netRackIds = new HashSet<long>();
            for (int i = 0; i < snap.Racks.Count; i++) netRackIds.Add(snap.Racks[i].ReferenceId);

            long scopeId = MsrHypervisorContext.GetNetworkScopeId(snap);
            for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[ci];
                if (c.ContractId == excludeContractId) continue;
                if (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice) continue;

                bool migInCrossSite = c.Phase == MsrContractPhase.Migrating &&
                                      c.MigratingToScopeId != 0L && c.MigratingToScopeId == scopeId &&
                                      string.Equals(c.MigratingToGroup, grp.GroupName, StringComparison.OrdinalIgnoreCase);

                if (!migInCrossSite && c.AnchorRackRefId != 0L && netRackIds.Count > 0 && !netRackIds.Contains(c.AnchorRackRefId)) continue;
                bool inGrp = (!migInCrossSite) && string.Equals(c.GroupName, grp.GroupName, StringComparison.OrdinalIgnoreCase);
                bool migInSameSite = c.Phase == MsrContractPhase.Migrating &&
                                     (c.MigratingToScopeId == 0L || c.MigratingToScopeId == scopeId) &&
                                     string.Equals(c.MigratingToGroup, grp.GroupName, StringComparison.OrdinalIgnoreCase);
                if (!inGrp && !migInSameSite && !migInCrossSite) continue;

                for (int vi = 0; vi < c.Vms.Count; vi++)
                {
                    MsrVmInstance vm = c.Vms[vi];
                    if (vm.Status == MsrVmStatus.ShuttingDown) continue;
                    var pCls = MsrContractGenerator.GetEffectiveVmClass(vm.Name, vm.GpuCores);
                    allVms.Add(new SimPackVm
                    {
                        PinnedHostRefId = inGrp ? vm.HostComputeRefId : 0L,
                        IsHardPinned = inGrp && vm.IsHostPinned,
                        ContractTier = c.Tier,
                        Class = pCls,
                        AffinityRole = MsrHostAffinityHelper.ClassifyVmAffinity(pCls, c.Archetype),
                        CpuCores = vm.CpuCores,
                        RamGb = vm.RamGb,
                        GpuCores = vm.GpuCores,
                        GpuVramGb = vm.GpuVramGb,
                        EstMhz = MsrContractGenerator.EstimateVmBaselineMhz(c.Tier, c.Path, vm.Name, vm.CpuCores, c.DiurnalProfile),
                        Weight = ComputeVmPackingWeight(vm.GpuCores, vm.GpuVramGb, vm.RamGb, vm.CpuCores, c.Tier)
                    });
                }
            }

            MsrWorkloadArchetype incomingArch = MsrComputePhysics.ResolveWorkloadArchetype(incomingPath, MsrWorkloadMode.SlaContinuous, false);
            for (int i = 0; i < incomingSpecs.Count; i++)
            {
                MsrVmSpec s = incomingSpecs[i];
                allVms.Add(new SimPackVm
                {
                    PinnedHostRefId = 0L,
                    IsHardPinned = false,
                    ContractTier = incomingTier,
                    Class = s.Class,
                    AffinityRole = MsrHostAffinityHelper.ClassifyVmAffinity(s.Class, incomingArch),
                    CpuCores = s.CpuCores,
                    RamGb = s.RamGb,
                    GpuCores = s.GpuCores,
                    GpuVramGb = s.GpuVramGb,
                    EstMhz = MsrContractGenerator.EstimateVmBaselineMhz(incomingTier, incomingPath, s.Role, s.CpuCores, incomingDiurnalProfile),
                    Weight = ComputeVmPackingWeight(s.GpuCores, s.GpuVramGb, s.RamGb, s.CpuCores, incomingTier)
                });
            }

            MsrPlacementPolicy policy = MsrHypervisorContext.GetGroupPlacementPolicy(scopeId, grp.GroupName);

            // Try sticky first, then MHz-aware Consolidated defrag, then pure tight physical packing fallback
            if (TryPackSimVms(baseHosts, allVms, policy, honorPins: true, ignoreMhzSoftCap: false, out _) ||
                TryPackSimVms(baseHosts, allVms, MsrPlacementPolicy.Consolidated, honorPins: false, ignoreMhzSoftCap: false, out _) ||
                TryPackSimVms(baseHosts, allVms, MsrPlacementPolicy.Consolidated, honorPins: false, ignoreMhzSoftCap: true, out SimPackVm blockedVm))
            {
                return true;
            }

            string bTag = MsrContractGenerator.GetVmClassTag(blockedVm.Class);
            string bFoot = blockedVm.GpuCores > 0
                ? $"{blockedVm.RamGb} GB RAM, {blockedVm.GpuCores} vGPU/{blockedVm.GpuVramGb}G"
                : $"{blockedVm.CpuCores} vCPU, {blockedVm.RamGb} GB RAM";
            reason = $"No single host has contiguous room for [{bTag}] VM ({bFoot}) — add a Compute host";
            return false;
        }

        private static bool TryPackSimVms(
            List<SimPackHost> templateHosts,
            List<SimPackVm> vms,
            MsrPlacementPolicy policy,
            bool honorPins,
            bool ignoreMhzSoftCap,
            out SimPackVm firstFailed)
        {
            firstFailed = default;
            var hosts = new List<SimPackHost>(templateHosts.Count);
            for (int i = 0; i < templateHosts.Count; i++)
            {
                var t = templateHosts[i];
                hosts.Add(new SimPackHost
                {
                    HostRefId = t.HostRefId,
                    CapCpu = t.CapCpu,
                    MaxVcpu = t.MaxVcpu,
                    FreeCpu = t.MaxVcpu,
                    CapCpuMhz = t.CapCpuMhz,
                    AvgCpuClockGhz = t.AvgCpuClockGhz,
                    AvgGpuClockGhz = t.AvgGpuClockGhz,
                    UsedEstMhz = 0f,
                    CapRam = t.CapRam,
                    FreeRam = t.CapRam,
                    MaxVgpu = t.MaxVgpu,
                    FreeGpuCores = t.MaxVgpu,
                    CapGpuVram = t.CapGpuVram,
                    FreeGpuVram = t.CapGpuVram,
                    AssignedVmCount = 0,
                    AffinityRole = t.AffinityRole
                });
            }

            var pinned = new List<SimPackVm>();
            var unpinned = new List<SimPackVm>();
            for (int i = 0; i < vms.Count; i++)
            {
                if ((honorPins || vms[i].IsHardPinned) && vms[i].PinnedHostRefId != 0L) pinned.Add(vms[i]);
                else unpinned.Add(vms[i]);
            }

            pinned.Sort((a, b) =>
            {
                int pinCmp = (b.IsHardPinned ? 1 : 0).CompareTo(a.IsHardPinned ? 1 : 0);
                return pinCmp != 0 ? pinCmp : b.Weight.CompareTo(a.Weight);
            });
            unpinned.Sort((a, b) => b.Weight.CompareTo(a.Weight));

            for (int i = 0; i < pinned.Count; i++)
            {
                SimPackVm v = pinned[i];
                SimPackHost match = null;
                for (int h = 0; h < hosts.Count; h++)
                {
                    var cand = hosts[h];
                    if (cand.HostRefId == v.PinnedHostRefId &&
                        cand.FreeCpu >= v.CpuCores && cand.FreeRam >= v.RamGb &&
                        cand.FreeGpuCores >= v.GpuCores && cand.FreeGpuVram >= v.GpuVramGb)
                    {
                        match = cand;
                        break;
                    }
                }
                if (match != null)
                {
                    match.FreeCpu -= v.CpuCores;
                    match.FreeRam -= v.RamGb;
                    match.FreeGpuCores -= v.GpuCores;
                    match.FreeGpuVram -= v.GpuVramGb;
                    match.UsedEstMhz += v.EstMhz;
                    match.AssignedVmCount++;
                }
                else
                {
                    unpinned.Add(v);
                }
            }

            if (pinned.Count > 0)
                unpinned.Sort((a, b) => b.Weight.CompareTo(a.Weight));

            for (int i = 0; i < unpinned.Count; i++)
            {
                SimPackVm v = unpinned[i];
                SimPackHost best = null;
                float bestScore = float.NegativeInfinity;
                for (int h = 0; h < hosts.Count; h++)
                {
                    var cand = hosts[h];
                    if (cand.FreeCpu < v.CpuCores || cand.FreeRam < v.RamGb ||
                        cand.FreeGpuCores < v.GpuCores || cand.FreeGpuVram < v.GpuVramGb)
                        continue;

                    float sc = ScoreHostPlacement(
                        cand.MaxVcpu, cand.FreeCpu, cand.CapRam, cand.FreeRam,
                        cand.MaxVgpu, cand.FreeGpuCores, cand.CapGpuVram, cand.FreeGpuVram,
                        cand.CapCpuMhz, cand.UsedEstMhz, v.EstMhz,
                        cand.AssignedVmCount, v.CpuCores, v.RamGb, v.GpuCores, v.GpuVramGb,
                        policy, ignoreMhzSoftCap, cand.AffinityRole, v.AffinityRole,
                        v.ContractTier, cand.AvgCpuClockGhz, cand.AvgGpuClockGhz);
                    if (sc > bestScore)
                    {
                        bestScore = sc;
                        best = cand;
                    }
                }
                if (best == null)
                {
                    firstFailed = v;
                    return false;
                }
                best.FreeCpu -= v.CpuCores;
                best.FreeRam -= v.RamGb;
                best.FreeGpuCores -= v.GpuCores;
                best.FreeGpuVram -= v.GpuVramGb;
                best.UsedEstMhz += v.EstMhz;
                best.AssignedVmCount++;
            }

            return true;
        }

        private static float ComputeVmPackingWeight(int gpuCores, int gpuVram, int ramGb, int cpuCores, int contractTier = 0)
        {
            // Place hardest-to-fit VMs first: GPU workers -> higher contract tier (claims high-clock silicon first) -> high-RAM -> high-vCPU
            return (gpuCores > 0 ? 10_000_000f : 0f)
                 + Math.Max(0, contractTier) * 500_000f
                 + gpuCores * 1500f
                 + gpuVram * 250f
                 + ramGb * 40f
                 + cpuCores * 8f;
        }

        /// <summary>
        /// Evaluates whether a host's effective CPU/GPU clock speeds meet a contract tier's reference clocks
        /// (matching <see cref="MsrComputePhysics.EvaluateSlaVmClockScaling"/> / <see cref="MsrComputePhysics.EvaluateBatchVmRunnable"/>).
        /// </summary>
        internal static void EvaluateHostClockTier(
            int contractTier,
            bool needsGpu,
            float hostCpuGhz,
            float hostGpuGhz,
            out bool meetsTier,
            out float worstRatio)
        {
            if (contractTier <= 0 || hostCpuGhz <= 0.01f)
            {
                meetsTier = true;
                worstRatio = 1f;
                return;
            }

            float refCpu = MsrComputePhysics.GetRefCpuClockGhz(contractTier);
            float refGpu = MsrComputePhysics.GetRefGpuClockGhz(contractTier);
            float cpuRatio = refCpu > 0.01f ? hostCpuGhz / refCpu : 1f;
            float gpuRatio = (needsGpu && refGpu > 0.01f) ? hostGpuGhz / refGpu : 1f;
            bool cpuOk = hostCpuGhz >= refCpu * 0.98f;
            bool gpuOk = !needsGpu || hostGpuGhz >= refGpu * 0.98f;
            meetsTier = cpuOk && gpuOk;
            worstRatio = needsGpu ? Math.Min(cpuRatio, gpuRatio) : cpuRatio;
        }

        /// <summary>
        /// Shared clock-tier placement score delta used by strict bin-packing, Deployment Matrix suggestions,
        /// and live host evacuation. Strongly penalizes hosts that would clock-cap the VM while still allowing
        /// fallback when no full-speed host fits, and gently right-sizes lower-tier VMs onto matching-tier silicon.
        /// </summary>
        internal static float ComputeClockTierScoreDelta(
            int contractTier,
            bool needsGpu,
            float hostCpuGhz,
            float hostGpuGhz)
        {
            if (contractTier <= 0 || hostCpuGhz <= 0.01f)
                return 0f;

            EvaluateHostClockTier(contractTier, needsGpu, hostCpuGhz, hostGpuGhz, out bool meetsTier, out float worstRatio);
            if (!meetsTier)
            {
                float deficit = Mathf.Clamp01(1f - worstRatio);
                return -650f - deficit * 250f;
            }

            float refCpu = MsrComputePhysics.GetRefCpuClockGhz(contractTier);
            float excessCpu = Math.Max(0f, hostCpuGhz - refCpu);
            float rightSize = -Mathf.Clamp(excessCpu * 14f, 0f, 35f);
            if (needsGpu && hostGpuGhz > 0.01f)
            {
                float refGpu = MsrComputePhysics.GetRefGpuClockGhz(contractTier);
                float excessGpu = Math.Max(0f, hostGpuGhz - refGpu);
                rightSize -= Mathf.Clamp(excessGpu * 10f, 0f, 25f);
            }
            return rightSize;
        }

        private static float EstimateClockOverrunMs(
            int contractTier,
            bool needsGpu,
            float hostEffCpuGhz,
            float hostEffGpuGhz)
        {
            if (contractTier <= 0 || hostEffCpuGhz <= 0.01f)
                return 0f;

            float refCpu = MsrComputePhysics.GetRefCpuClockGhz(contractTier);
            float cpuRatio = refCpu > 0.01f ? hostEffCpuGhz / refCpu : 1f;
            float cpuOverrun = cpuRatio < 0.995f
                ? 10.0f * ((1.0f / Math.Max(0.15f, cpuRatio)) - 1.0f)
                : 0f;

            float gpuOverrun = 0f;
            if (needsGpu)
            {
                float refGpu = MsrComputePhysics.GetRefGpuClockGhz(contractTier);
                float gpuRatio = refGpu > 0.01f ? hostEffGpuGhz / refGpu : 1f;
                if (gpuRatio < 0.995f)
                    gpuOverrun = 10.0f * ((1.0f / Math.Max(0.15f, gpuRatio)) - 1.0f);
            }

            return Math.Max(cpuOverrun, gpuOverrun);
        }

        private static float ScoreHostPlacement(
            int maxVcpu, int freeCpu,
            int capRam, int freeRam,
            int maxVgpu, int freeGpuCores,
            int capGpuVram, int freeGpuVram,
            float totalCpuMhz, float usedEstMhz, float vmEstMhz,
            int assignedVmCount,
            int vmCpu, int vmRam, int vmGpuCores, int vmGpuVram,
            MsrPlacementPolicy policy,
            bool ignoreMhzSoftCap = false,
            MsrHostAffinityRole hostAffinityRole = MsrHostAffinityRole.Any,
            MsrHostAffinityRole vmAffinityRole = MsrHostAffinityRole.Any,
            int contractTier = 0,
            float hostCpuGhz = 0f,
            float hostGpuGhz = 0f)
        {
            bool needsGpu = vmGpuCores > 0;
            float roleAffinity = MsrHostAffinityHelper.ComputeAffinityScoreDelta(hostAffinityRole, vmAffinityRole);
            float clockScore = ComputeClockTierScoreDelta(contractTier, needsGpu, hostCpuGhz, hostGpuGhz);

            // Strong hardware-affinity rule (applies in BOTH policies):
            // CPU-only VMs (CTL/APP/MEM/STO/NET) strongly avoid GPU-equipped servers whenever CPU-only servers exist!
            float gpuAffinity = roleAffinity + clockScore;
            if (!needsGpu && maxVgpu > 0)
                gpuAffinity -= 1000f + maxVgpu * 2f;

            // Compute normalized free headroom fraction across the relevant physical dimensions AFTER placing vm
            float postCpuFrac = maxVcpu > 0 ? Mathf.Clamp01((float)(freeCpu - vmCpu) / maxVcpu) : 0f;
            float postRamFrac = capRam > 0 ? Mathf.Clamp01((float)(freeRam - vmRam) / capRam) : 0f;
            float postMhzFrac = totalCpuMhz > 1f ? (usedEstMhz + vmEstMhz) / totalCpuMhz : 0f;
            float postMhzFreeFrac = totalCpuMhz > 1f ? Mathf.Clamp01(1f - postMhzFrac) : postCpuFrac;

            float headroomFrac;
            if (needsGpu)
            {
                float postGpuFrac = maxVgpu > 0 ? Mathf.Clamp01((float)(freeGpuCores - vmGpuCores) / maxVgpu) : 0f;
                float postVrFrac = capGpuVram > 0 ? Mathf.Clamp01((float)(freeGpuVram - vmGpuVram) / capGpuVram) : 0f;
                headroomFrac = postGpuFrac * 0.40f + postVrFrac * 0.22f + postMhzFreeFrac * 0.20f + postRamFrac * 0.12f + postCpuFrac * 0.06f;
            }
            else
            {
                headroomFrac = postMhzFreeFrac * 0.40f + postRamFrac * 0.35f + postCpuFrac * 0.25f;
            }

            if (policy == MsrPlacementPolicy.Consolidated)
            {
                if (ignoreMhzSoftCap)
                {
                    float activeBonus = assignedVmCount > 0 ? 200f : 0f;
                    return gpuAffinity + activeBonus + (1f - headroomFrac) * 100f;
                }

                // MHz-aware Consolidated bin-packing:
                // Band 1 [300..400]: Pack tightly onto active hosts up to 80% baseline physical CPU MHz (keeps bursts green!)
                // Band 2 [150..250]: Spill cleanly onto an idle host once active hosts reach 80% MHz
                // Band 3 [<= 0]:     If ALL hosts exceed 80% MHz, spread excess pressure onto the least-loaded host
                if (postMhzFrac <= ConsolidatedMhzSoftTarget)
                {
                    float bandBase = assignedVmCount > 0 ? 300f : 150f;
                    return gpuAffinity + bandBase + (1f - headroomFrac) * 100f;
                }
                return gpuAffinity - (postMhzFrac - ConsolidatedMhzSoftTarget) * 300f;
            }
            else
            {
                // Balanced (Spread): prefer hosts with highest free MHz/RAM/GPU headroom & fewest VMs for even load/heat
                float vmSpreadPenalty = assignedVmCount * 6f;
                float mhzOverflowPenalty = postMhzFrac > 0.90f ? (postMhzFrac - 0.90f) * 200f : 0f;
                return gpuAffinity + headroomFrac * 100f - vmSpreadPenalty - mhzOverflowPenalty;
            }
        }

        public static void PlaceGroupVmsStrict(
            List<MsrComputeHostSlot> hosts,
            List<MsrVmInstance> vms,
            Dictionary<MsrVmInstance, float> vmEstMhzByVm,
            MsrPlacementPolicy policy,
            Dictionary<MsrVmInstance, MsrComputeHostSlot> placedHostByVm,
            Dictionary<MsrVmInstance, int> vmTierByVm = null)
        {
            if (hosts == null || hosts.Count == 0 || vms == null || vms.Count == 0) return;

            int hc = hosts.Count;
            EnsureHostScratchCapacity(hc);
            for (int i = 0; i < hc; i++)
            {
                _baseCpu[i] = hosts[i].FreeCpu;
                _baseRam[i] = hosts[i].FreeRam;
                _baseGpu[i] = hosts[i].FreeGpuCores;
                _baseVram[i] = hosts[i].FreeGpuVram;
                _baseVmCnt[i] = hosts[i].AssignedVmCount;
                _baseEstMhz[i] = hosts[i].UsedCpuMhz;
            }

            // Attempt 1: Sticky strict placement (honors explicit pins first, then sticky affinity)
            _mapSticky.Clear();
            int stickyPlaced = SimulateStrictGroupPack(
                hosts, hc, vms, vmEstMhzByVm, vmTierByVm, policy, honorSticky: true, ignoreMhzSoftCap: false, _mapSticky);

            Dictionary<MsrVmInstance, int> chosenMap = _mapSticky;
            int chosenPlaced = stickyPlaced;

            // Attempt 2: Automatic DRS Defragmentation ONLY if Sticky left >= 1 VM unplaced due to fragmentation
            // (explicit user pins stay locked onto their pinned hosts first!)
            if (chosenPlaced < vms.Count)
            {
                _mapPol.Clear();
                int defragPolPlaced = SimulateStrictGroupPack(
                    hosts, hc, vms, vmEstMhzByVm, vmTierByVm, policy, honorSticky: false, ignoreMhzSoftCap: false, _mapPol);
                if (defragPolPlaced > chosenPlaced)
                {
                    chosenPlaced = defragPolPlaced;
                    chosenMap = _mapPol;
                }

                if (chosenPlaced < vms.Count && policy != MsrPlacementPolicy.Consolidated)
                {
                    _mapCons.Clear();
                    int defragConsPlaced = SimulateStrictGroupPack(
                        hosts, hc, vms, vmEstMhzByVm, vmTierByVm, MsrPlacementPolicy.Consolidated, honorSticky: false, ignoreMhzSoftCap: false, _mapCons);
                    if (defragConsPlaced > chosenPlaced)
                    {
                        chosenPlaced = defragConsPlaced;
                        chosenMap = _mapCons;
                    }
                }

                if (chosenPlaced < vms.Count)
                {
                    _mapTight.Clear();
                    int defragTightPlaced = SimulateStrictGroupPack(
                        hosts, hc, vms, vmEstMhzByVm, vmTierByVm, MsrPlacementPolicy.Consolidated, honorSticky: false, ignoreMhzSoftCap: true, _mapTight);
                    if (defragTightPlaced > chosenPlaced)
                    {
                        chosenPlaced = defragTightPlaced;
                        chosenMap = _mapTight;
                    }
                }
            }

            // Commit winning strict 1:1 physical host placements (guaranteed <= 100% RAM/VRAM and overcommit vCPU/vGPU!)
            foreach (var kv in chosenMap)
            {
                MsrVmInstance vm = kv.Key;
                MsrComputeHostSlot h = hosts[kv.Value];
                h.FreeCpu -= vm.CpuCores;
                h.FreeRam -= vm.RamGb;
                h.FreeGpuCores -= vm.GpuCores;
                h.FreeGpuVram -= vm.GpuVramGb;
                h.AssignedVmCount++;
                placedHostByVm[vm] = h;
            }
        }

        private static int SimulateStrictGroupPack(
            List<MsrComputeHostSlot> hosts,
            int hc,
            List<MsrVmInstance> vms,
            Dictionary<MsrVmInstance, float> vmEstMhzByVm,
            Dictionary<MsrVmInstance, int> vmTierByVm,
            MsrPlacementPolicy policy,
            bool honorSticky,
            bool ignoreMhzSoftCap,
            Dictionary<MsrVmInstance, int> assignment)
        {
            Array.Copy(_baseCpu, _freeCpu, hc);
            Array.Copy(_baseRam, _freeRam, hc);
            Array.Copy(_baseGpu, _freeGpu, hc);
            Array.Copy(_baseVram, _freeVram, hc);
            Array.Copy(_baseVmCnt, _vmCnt, hc);
            Array.Copy(_baseEstMhz, _usedEstMhz, hc);

            _pinnedScratch.Clear();
            _unpinnedScratch.Clear();
            for (int i = 0; i < vms.Count; i++)
            {
                MsrVmInstance v = vms[i];
                if ((v.IsHostPinned || honorSticky) && v.HostComputeRefId != 0L)
                    _pinnedScratch.Add(v);
                else
                    _unpinnedScratch.Add(v);
            }

            _pinnedScratch.Sort((a, b) =>
            {
                int pinCmp = (b.IsHostPinned ? 1 : 0).CompareTo(a.IsHostPinned ? 1 : 0);
                if (pinCmp != 0) return pinCmp;
                int ta = vmTierByVm != null && vmTierByVm.TryGetValue(a, out int tav) ? tav : 0;
                int tb = vmTierByVm != null && vmTierByVm.TryGetValue(b, out int tbv) ? tbv : 0;
                return ComputeVmPackingWeight(b.GpuCores, b.GpuVramGb, b.RamGb, b.CpuCores, tb)
                    .CompareTo(ComputeVmPackingWeight(a.GpuCores, a.GpuVramGb, a.RamGb, a.CpuCores, ta));
            });

            // 1. Place explicit user pins first, then sticky affinity hosts if they fit
            for (int i = 0; i < _pinnedScratch.Count; i++)
            {
                MsrVmInstance vm = _pinnedScratch[i];
                int hitIdx = -1;
                for (int h = 0; h < hc; h++)
                {
                    if (hosts[h].Host.HostRefId == vm.HostComputeRefId &&
                        _freeCpu[h] >= vm.CpuCores && _freeRam[h] >= vm.RamGb &&
                        _freeGpu[h] >= vm.GpuCores && _freeVram[h] >= vm.GpuVramGb)
                    {
                        hitIdx = h;
                        break;
                    }
                }
                if (hitIdx >= 0)
                {
                    float vmEstMhz = (vmEstMhzByVm != null && vmEstMhzByVm.TryGetValue(vm, out float est))
                        ? est : vm.CpuCores * MsrComputePhysics.GetRefCpuClockMhz(2) * 0.20f;
                    _freeCpu[hitIdx] -= vm.CpuCores;
                    _freeRam[hitIdx] -= vm.RamGb;
                    _freeGpu[hitIdx] -= vm.GpuCores;
                    _freeVram[hitIdx] -= vm.GpuVramGb;
                    _usedEstMhz[hitIdx] += vmEstMhz;
                    _vmCnt[hitIdx]++;
                    assignment[vm] = hitIdx;
                }
                else if (!vm.IsHostPinned)
                {
                    _unpinnedScratch.Add(vm);
                }
            }

            // 2. Place unpinned / newly deployed / rebalanced VMs Largest/Highest-Tier First using chosen Policy
            _unpinnedScratch.Sort((a, b) =>
            {
                int ta = vmTierByVm != null && vmTierByVm.TryGetValue(a, out int tav) ? tav : 0;
                int tb = vmTierByVm != null && vmTierByVm.TryGetValue(b, out int tbv) ? tbv : 0;
                return ComputeVmPackingWeight(b.GpuCores, b.GpuVramGb, b.RamGb, b.CpuCores, tb)
                    .CompareTo(ComputeVmPackingWeight(a.GpuCores, a.GpuVramGb, a.RamGb, a.CpuCores, ta));
            });

            for (int i = 0; i < _unpinnedScratch.Count; i++)
            {
                MsrVmInstance vm = _unpinnedScratch[i];
                float vmEstMhz = (vmEstMhzByVm != null && vmEstMhzByVm.TryGetValue(vm, out float est))
                    ? est : vm.CpuCores * MsrComputePhysics.GetRefCpuClockMhz(2) * 0.20f;
                int vmTier = (vmTierByVm != null && vmTierByVm.TryGetValue(vm, out int tv)) ? tv : 0;
                int bestIdx = -1;
                float bestScore = float.NegativeInfinity;
                for (int h = 0; h < hc; h++)
                {
                    if (hosts[h].IsDraining) continue;
                    if (_freeCpu[h] < vm.CpuCores || _freeRam[h] < vm.RamGb ||
                        _freeGpu[h] < vm.GpuCores || _freeVram[h] < vm.GpuVramGb)
                        continue;

                    MsrComputeHostSlot slot = hosts[h];
                    MsrHostAffinityRole vmRole = MsrHostAffinityHelper.ClassifyVmAffinity(
                        MsrContractGenerator.GetEffectiveVmClass(vm.Name, vm.GpuCores),
                        MsrWorkloadArchetype.InteractiveBurst);
                    float sc = ScoreHostPlacement(
                        slot.MaxVcpu, _freeCpu[h], slot.Cap.RamGb, _freeRam[h],
                        slot.MaxVgpu, _freeGpu[h], slot.Cap.GpuVramGb, _freeVram[h],
                        slot.TotalCpuMhz, _usedEstMhz[h], vmEstMhz,
                        _vmCnt[h], vm.CpuCores, vm.RamGb, vm.GpuCores, vm.GpuVramGb,
                        policy, ignoreMhzSoftCap, slot.AffinityRole, vmRole,
                        vmTier, slot.Cap.AvgCpuClockGhz, slot.Cap.AvgGpuClockGhz);
                    if (sc > bestScore)
                    {
                        bestScore = sc;
                        bestIdx = h;
                    }
                }
                if (bestIdx >= 0)
                {
                    _freeCpu[bestIdx] -= vm.CpuCores;
                    _freeRam[bestIdx] -= vm.RamGb;
                    _freeGpu[bestIdx] -= vm.GpuCores;
                    _freeVram[bestIdx] -= vm.GpuVramGb;
                    _usedEstMhz[bestIdx] += vmEstMhz;
                    _vmCnt[bestIdx]++;
                    assignment[vm] = bestIdx;
                }
            }

            return assignment.Count;
        }

        public static string DescribeHostPlacementShortfall(List<MsrComputeHostSlot> hosts, MsrVmInstance vm)
        {
            if (hosts == null || hosts.Count == 0) return "No online Compute host";
            int maxVcpu = 0, maxRam = 0, maxVgpu = 0, maxVram = 0;
            bool anyBigEnough = false;
            for (int i = 0; i < hosts.Count; i++)
            {
                MsrComputeHostSlot h = hosts[i];
                if (h.MaxVcpu > maxVcpu) maxVcpu = h.MaxVcpu;
                if (h.Cap.RamGb > maxRam) maxRam = h.Cap.RamGb;
                if (h.MaxVgpu > maxVgpu) maxVgpu = h.MaxVgpu;
                if (h.Cap.GpuVramGb > maxVram) maxVram = h.Cap.GpuVramGb;
                if (h.MaxVcpu >= vm.CpuCores && h.Cap.RamGb >= vm.RamGb &&
                    h.MaxVgpu >= vm.GpuCores && h.Cap.GpuVramGb >= vm.GpuVramGb)
                    anyBigEnough = true;
            }
            if (!anyBigEnough)
            {
                if (vm.GpuCores > maxVgpu || vm.GpuVramGb > maxVram)
                    return $"No host fits ({vm.GpuCores} vGPU/{vm.GpuVramGb}G > max {maxVgpu} vGPU/{maxVram}G)";
                if (vm.RamGb > maxRam)
                    return $"No host fits ({vm.RamGb} GB RAM > max {maxRam} GB)";
                if (vm.CpuCores > maxVcpu)
                    return $"No host fits ({vm.CpuCores} vCPU > max {maxVcpu} vCPU)";
            }
            return "Group hosts full — add Compute host or Rebalance";
        }

        public static MsrComputeHostSlot PickMostAvailableHost(List<MsrComputeHostSlot> hosts)
        {
            MsrComputeHostSlot best = null;
            float bestScore = -9999f;
            for (int i = 0; i < hosts.Count; i++)
            {
                if (hosts[i].IsDraining) continue;
                float s = hosts[i].FreeCpu + hosts[i].FreeRam * 0.2f + hosts[i].FreeGpuCores * 1.2f;
                if (best == null || s > bestScore) { bestScore = s; best = hosts[i]; }
            }
            return best ?? hosts[0];
        }

        private static readonly Dictionary<MsrVmInstance, MsrActiveContract> _drsContractByVmScratch =
            new Dictionary<MsrVmInstance, MsrActiveContract>(256);

        /// <summary>
        /// Cooldown-gated (15.0 s per cluster, 0 ms steady-state overhead on 29/30 ticks) single-move
        /// Auto-DRS optimizer that relieves noisy neighbors and clock-capped VMs once AutoDrs is unlocked.
        /// </summary>
        public static void TickClusterAutoDrs(MsrNetworkBucket net, List<MsrActiveContract> netContracts, float dt)
        {
            if (net == null || net.HasPendingBridgeMerge || netContracts == null || netContracts.Count == 0) return;
            bool drsUnlocked = MsrResearchEngine.IsUnlocked(MsrResearchNodeId.AutoDrs);

            bool contractsMapped = false;
            foreach (var kv in net.ComputeByGroup)
            {
                string clusterName = kv.Key;
                List<MsrComputeHostSlot> hosts = kv.Value;
                MsrVeClusterConfig cfg = MsrHypervisorContext.FindClusterConfig(net.ScopeId, clusterName);
                if (cfg == null) continue;

                if (cfg.DrsCooldownRemainingSec > 0f)
                    cfg.DrsCooldownRemainingSec = Math.Max(0f, cfg.DrsCooldownRemainingSec - dt);

                if (!drsUnlocked || cfg.DrsMode != MsrClusterDrsMode.AutoLatencyAware || cfg.DrsCooldownRemainingSec > 0f)
                    continue;

                int activeNonDrain = 0;
                float maxActiveCpuGhz = 0f;
                float maxActiveGpuGhz = 0f;
                for (int i = 0; i < hosts.Count; i++)
                {
                    if (hosts[i].IsDraining) continue;
                    activeNonDrain++;
                    float hp = Mathf.Clamp01(hosts[i].PerformanceScale);
                    float effCpu = hosts[i].Cap.AvgCpuClockGhz * hp;
                    float effGpu = hosts[i].Cap.AvgGpuClockGhz * hp;
                    if (effCpu > maxActiveCpuGhz) maxActiveCpuGhz = effCpu;
                    if (effGpu > maxActiveGpuGhz) maxActiveGpuGhz = effGpu;
                }
                if (activeNonDrain < 2) continue;

                if (!contractsMapped)
                {
                    _drsContractByVmScratch.Clear();
                    for (int ci = 0; ci < netContracts.Count; ci++)
                    {
                        MsrActiveContract con = netContracts[ci];
                        for (int vi = 0; vi < con.Vms.Count; vi++)
                            _drsContractByVmScratch[con.Vms[vi]] = con;
                    }
                    contractsMapped = true;
                }

                // Evaluate all feasible (troubled VM -> non-downgrading peer host) moves so an unrelievable VM
                // never blocks a clock-capped or latency-stressed VM that DOES have a valid target.
                MsrVmInstance bestMoveVm = null;
                MsrComputeHostSlot bestTarget = null;
                string bestMoveReason = "Auto-DRS migrated (latency relief)";
                float bestUrgency = 0f;
                float bestPairScore = float.NegativeInfinity;

                for (int i = 0; i < hosts.Count; i++)
                {
                    MsrComputeHostSlot src = hosts[i];
                    if (src.IsDraining) continue;
                    if (!MsrHypervisorContext.VmsByHostRefId.TryGetValue(src.Host.HostRefId, out var hVms) || hVms == null)
                        continue;

                    float srcPerf = Mathf.Clamp01(src.PerformanceScale);
                    float srcEffCpuGhz = src.Cap.AvgCpuClockGhz * srcPerf;
                    float srcEffGpuGhz = src.Cap.AvgGpuClockGhz * srcPerf;

                    bool hasDelayedLatCrit = false;
                    for (int vi = 0; vi < hVms.Count; vi++)
                    {
                        MsrVmInstance v = hVms[vi];
                        if (_drsContractByVmScratch.TryGetValue(v, out MsrActiveContract vc) &&
                            vc.Archetype == MsrWorkloadArchetype.LatencyCritical && v.EffectiveDelayMs > 10f)
                        {
                            hasDelayedLatCrit = true;
                            break;
                        }
                    }

                    for (int vi = 0; vi < hVms.Count; vi++)
                    {
                        MsrVmInstance vm = hVms[vi];
                        if (vm.IsHostPinned || vm.Status != MsrVmStatus.Running || vm.IsMaintenanceParked) continue;
                        if (!_drsContractByVmScratch.TryGetValue(vm, out MsrActiveContract con)) continue;

                        bool needsGpu = vm.GpuCores > 0;
                        MsrWorkloadArchetype arch = con.Archetype;
                        EvaluateHostClockTier(con.Tier, needsGpu, srcEffCpuGhz, srcEffGpuGhz, out bool srcMeetsClock, out float srcClockRatio);

                        bool latTrouble = arch == MsrWorkloadArchetype.LatencyCritical && vm.EffectiveDelayMs > 12f;
                        bool burstTrouble = arch == MsrWorkloadArchetype.InteractiveBurst && vm.EffectiveDelayMs > 20f;
                        bool batchCoHost = arch == MsrWorkloadArchetype.ThroughputBatch && hasDelayedLatCrit;
                        bool clockCapTrouble = !srcMeetsClock &&
                                               ((srcEffCpuGhz < MsrComputePhysics.GetRefCpuClockGhz(con.Tier) * 0.98f && maxActiveCpuGhz > srcEffCpuGhz + 0.10f) ||
                                                (needsGpu && srcEffGpuGhz < MsrComputePhysics.GetRefGpuClockGhz(con.Tier) * 0.98f && maxActiveGpuGhz > srcEffGpuGhz + 0.10f));
                        MsrHostAffinityRole vmRole = MsrHostAffinityHelper.ClassifyVmAffinity(
                            MsrContractGenerator.GetEffectiveVmClass(vm.Name, vm.GpuCores), arch);
                        bool affMismatch = src.AffinityRole != MsrHostAffinityRole.Any && src.AffinityRole != vmRole;
                        if (!latTrouble && !burstTrouble && !batchCoHost && !clockCapTrouble && !affMismatch) continue;

                        float urgency = latTrouble ? (200f + vm.EffectiveDelayMs)
                                      : burstTrouble ? (120f + vm.EffectiveDelayMs)
                                      : batchCoHost ? (90f + src.HostCpuDelayMs)
                                      : clockCapTrouble ? 80f
                                      : 35f;
                        if (urgency < bestUrgency - 0.01f)
                            continue;

                        float srcSchedDelay = Math.Max(src.HostCpuDelayMs, needsGpu ? src.HostGpuDelayMs : 0f);
                        float srcEffDelay = srcSchedDelay + EstimateClockOverrunMs(con.Tier, needsGpu, srcEffCpuGhz, srcEffGpuGhz);

                        MsrComputeHostSlot localBestTarget = null;
                        float localBestScore = float.NegativeInfinity;
                        string localBestReason = "Auto-DRS migrated (latency relief)";

                        for (int j = 0; j < hosts.Count; j++)
                        {
                            MsrComputeHostSlot cand = hosts[j];
                            if (cand == src || cand.IsDraining) continue;
                            if (cand.FreeCpu < vm.CpuCores || cand.FreeRam < vm.RamGb ||
                                cand.FreeGpuCores < vm.GpuCores || cand.FreeGpuVram < vm.GpuVramGb)
                                continue;

                            float candPerf = Mathf.Clamp01(cand.PerformanceScale);
                            float candEffCpuGhz = cand.Cap.AvgCpuClockGhz * candPerf;
                            float candEffGpuGhz = cand.Cap.AvgGpuClockGhz * candPerf;
                            EvaluateHostClockTier(con.Tier, needsGpu, candEffCpuGhz, candEffGpuGhz, out bool candMeetsClock, out float candClockRatio);

                            // Hard Clock-Tier Guard:
                            // 1) Never migrate a VM from a host that meets its tier clock onto slower hardware that would clock-cap it.
                            // 2) If already clock-capped on a lower-tier host, never downgrade it onto even slower silicon.
                            if (srcMeetsClock && !candMeetsClock) continue;
                            if (!srcMeetsClock && candClockRatio < srcClockRatio - 0.02f) continue;

                            float candPostCpuDelay = MsrComputePhysics.EvaluateHostSchedulingDelayMs(
                                cand.AllocatedCustomerVcpu + vm.CpuCores, cand.Cap.CpuCores,
                                cand.UsedCpuMhz + vm.HostRunnableCpuMhz, cand.TotalCpuMhz * candPerf);
                            float candPostGpuDelay = (needsGpu && cand.Cap.GpuCores > 0)
                                ? MsrComputePhysics.EvaluateHostSchedulingDelayMs(
                                    cand.AllocatedCustomerVgpu + vm.GpuCores, cand.Cap.GpuCores,
                                    cand.UsedGpuMhz + vm.HostRunnableGpuMhz, cand.TotalGpuMhz * candPerf)
                                : 0f;
                            float candPostDelay = Math.Max(candPostCpuDelay, candPostGpuDelay);
                            float candEffDelay = candPostDelay + EstimateClockOverrunMs(con.Tier, needsGpu, candEffCpuGhz, candEffGpuGhz);

                            bool targetHasLatCrit = false;
                            if (MsrHypervisorContext.VmsByHostRefId.TryGetValue(cand.Host.HostRefId, out var candVms) && candVms != null)
                            {
                                for (int cvi = 0; cvi < candVms.Count; cvi++)
                                {
                                    if (_drsContractByVmScratch.TryGetValue(candVms[cvi], out MsrActiveContract cvc) &&
                                        cvc.Archetype == MsrWorkloadArchetype.LatencyCritical)
                                    {
                                        targetHasLatCrit = true;
                                        break;
                                    }
                                }
                            }
                            if (targetHasLatCrit && candPostDelay > 10.0f) continue;

                            bool affImprove = src.AffinityRole != MsrHostAffinityRole.Any && cand.AffinityRole == vmRole;
                            bool delayGain = (srcEffDelay - candEffDelay) >= 8.0f;
                            float clockUpgradeDelayCap = arch == MsrWorkloadArchetype.LatencyCritical
                                ? 10.0f
                                : Math.Max(18.0f, srcSchedDelay + 4.0f);
                            bool clockGain = !srcMeetsClock &&
                                             (candMeetsClock || candClockRatio > srcClockRatio + 0.04f) &&
                                             candPostDelay <= clockUpgradeDelayCap;
                            if (!delayGain && !clockGain && !(affImprove && candEffDelay <= srcEffDelay + 4.0f)) continue;

                            float gpuAffinity = (!needsGpu && cand.Cap.GpuCores > 0) ? -25f : 0f;
                            float roleBonus = MsrHostAffinityHelper.ComputeAffinityScoreDelta(cand.AffinityRole, vmRole);
                            float rightSize = ComputeClockTierScoreDelta(con.Tier, needsGpu, candEffCpuGhz, candEffGpuGhz);
                            float sc = (srcEffDelay - candEffDelay) * 4f
                                     + (clockGain ? (candMeetsClock ? 80f : 40f) : 0f)
                                     + gpuAffinity + roleBonus + rightSize - candPostDelay;
                            if (sc > localBestScore)
                            {
                                localBestScore = sc;
                                localBestTarget = cand;
                                localBestReason = clockGain
                                    ? "Auto-DRS migrated (clock-tier upgrade)"
                                    : (affImprove && !delayGain
                                        ? "Auto-DRS migrated (host role affinity)"
                                        : "Auto-DRS migrated (latency relief)");
                            }
                        }

                        if (localBestTarget != null &&
                            (urgency > bestUrgency + 0.01f || (Math.Abs(urgency - bestUrgency) <= 0.01f && localBestScore > bestPairScore)))
                        {
                            bestUrgency = urgency;
                            bestPairScore = localBestScore;
                            bestMoveVm = vm;
                            bestTarget = localBestTarget;
                            bestMoveReason = localBestReason;
                        }
                    }
                }

                if (bestMoveVm != null && bestTarget != null)
                {
                    bestMoveVm.HostComputeRefId = bestTarget.Host.HostRefId;
                    bestMoveVm.StatusNote = bestMoveReason;
                    cfg.DrsCooldownRemainingSec = 15.0f;
                    MsrHypervisorContext.StateRevision++;
                }
            }
            if (contractsMapped) _drsContractByVmScratch.Clear();
        }

        /// <summary>
        /// Latency-aware initial host pre-fill helper for the Offer Deployment Matrix once AutoDrs is unlocked.
        /// </summary>
        public static Dictionary<int, long> SuggestLatencyAwareInitialHosts(
            MsrNetworkSnapshot snap,
            MsrGroupSnapshot grp,
            MsrContractOffer offer,
            List<MsrVmSpec> specs)
        {
            var result = new Dictionary<int, long>();
            if (snap == null || grp == null || offer == null || specs == null || specs.Count == 0)
                return result;

            long scopeId = MsrHypervisorContext.GetNetworkScopeId(snap);
            int overcommitCap = MsrHypervisorContext.GetGroupOvercommitRatio(scopeId, grp.GroupName);
            MsrWorkloadArchetype offerArch = MsrComputePhysics.ResolveWorkloadArchetype(offer.Path, offer.Mode, offer.StrictZeroThrottle);

            var hosts = new List<SimPackHost>();
            var hostCpuGhz = new Dictionary<long, float>();
            var hostGpuGhz = new Dictionary<long, float>();
            var hostDelay = new Dictionary<long, float>();
            var hostHasBatch = new HashSet<long>();
            var hostHasLatCrit = new HashSet<long>();

            for (int i = 0; i < grp.Members.Count; i++)
            {
                MsrGroupMemberSnapshot m = grp.Members[i];
                if (!m.Unit.IsCompute || m.Rack == null || !m.Rack.IsOnline || m.Rack.IsHalted) continue;
                if (MsrHypervisorContext.GetHostMaintenanceState(m.Unit.ReferenceId) != MsrHostMaintenanceState.Active) continue;

                long hid = m.Unit.ReferenceId;
                int maxVcpu = m.Unit.Specs.CpuCores * overcommitCap;
                int maxVgpu = m.Unit.Specs.GpuCores * overcommitCap;
                var sh = new SimPackHost
                {
                    HostRefId = hid,
                    CapCpu = m.Unit.Specs.CpuCores,
                    MaxVcpu = maxVcpu,
                    FreeCpu = maxVcpu,
                    CapCpuMhz = m.Unit.Specs.CpuMhz,
                    AvgCpuClockGhz = m.Unit.Specs.AvgCpuClockGhz,
                    AvgGpuClockGhz = m.Unit.Specs.AvgGpuClockGhz,
                    UsedEstMhz = 0f,
                    CapRam = m.Unit.Specs.RamGb,
                    FreeRam = m.Unit.Specs.RamGb,
                    MaxVgpu = maxVgpu,
                    FreeGpuCores = maxVgpu,
                    CapGpuVram = m.Unit.Specs.GpuVramGb,
                    FreeGpuVram = m.Unit.Specs.GpuVramGb,
                    AffinityRole = m.Unit.AffinityRole
                };
                hosts.Add(sh);
                hostCpuGhz[hid] = m.Unit.Specs.AvgCpuClockGhz;
                hostGpuGhz[hid] = m.Unit.Specs.AvgGpuClockGhz;
                hostDelay[hid] = Math.Max(m.Unit.HostCpuDelayMs, m.Unit.HostGpuDelayMs);
            }
            if (hosts.Count == 0) return result;

            // Subtract current active VMs from host capacities and tag co-hosted workloads
            for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[ci];
                if (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice) continue;
                for (int vi = 0; vi < c.Vms.Count; vi++)
                {
                    MsrVmInstance vm = c.Vms[vi];
                    if (vm.Status == MsrVmStatus.ShuttingDown || vm.HostComputeRefId == 0L) continue;
                    for (int h = 0; h < hosts.Count; h++)
                    {
                        if (hosts[h].HostRefId == vm.HostComputeRefId)
                        {
                            hosts[h].FreeCpu -= vm.CpuCores;
                            hosts[h].FreeRam -= vm.RamGb;
                            hosts[h].FreeGpuCores -= vm.GpuCores;
                            hosts[h].FreeGpuVram -= vm.GpuVramGb;
                            hosts[h].AssignedVmCount++;
                            if (c.Archetype == MsrWorkloadArchetype.ThroughputBatch) hostHasBatch.Add(hosts[h].HostRefId);
                            if (c.Archetype == MsrWorkloadArchetype.LatencyCritical) hostHasLatCrit.Add(hosts[h].HostRefId);
                            break;
                        }
                    }
                }
            }

            for (int s = 0; s < specs.Count; s++)
            {
                MsrVmSpec spec = specs[s];
                SimPackHost best = null;
                float bestScore = float.NegativeInfinity;
                for (int h = 0; h < hosts.Count; h++)
                {
                    SimPackHost cand = hosts[h];
                    if (cand.FreeCpu < spec.CpuCores || cand.FreeRam < spec.RamGb ||
                        cand.FreeGpuCores < spec.GpuCores || cand.FreeGpuVram < spec.GpuVramGb)
                        continue;

                    MsrHostAffinityRole specRole = MsrHostAffinityHelper.ClassifyVmAffinity(spec.Class, offerArch);
                    float cpuGhz = hostCpuGhz.TryGetValue(cand.HostRefId, out float cg) ? cg : 2f;
                    float gpuGhz = hostGpuGhz.TryGetValue(cand.HostRefId, out float gg) ? gg : 0f;
                    float sc = MsrHostAffinityHelper.ComputeAffinityScoreDelta(cand.AffinityRole, specRole);
                    sc += ComputeClockTierScoreDelta(offer.Tier, spec.GpuCores > 0, cpuGhz, gpuGhz);
                    if (spec.GpuCores == 0 && cand.MaxVgpu > 0) sc -= 300f;
                    if (offerArch == MsrWorkloadArchetype.LatencyCritical && hostHasBatch.Contains(cand.HostRefId)) sc -= 120f;
                    if (offerArch == MsrWorkloadArchetype.ThroughputBatch && hostHasLatCrit.Contains(cand.HostRefId)) sc -= 120f;
                    sc -= (hostDelay.TryGetValue(cand.HostRefId, out float d) ? d : 0f) * 2f;
                    sc -= cand.AssignedVmCount * 10f;
                    if (sc > bestScore) { bestScore = sc; best = cand; }
                }
                if (best != null)
                {
                    best.FreeCpu -= spec.CpuCores;
                    best.FreeRam -= spec.RamGb;
                    best.FreeGpuCores -= spec.GpuCores;
                    best.FreeGpuVram -= spec.GpuVramGb;
                    best.AssignedVmCount++;
                    if (offerArch == MsrWorkloadArchetype.ThroughputBatch) hostHasBatch.Add(best.HostRefId);
                    if (offerArch == MsrWorkloadArchetype.LatencyCritical) hostHasLatCrit.Add(best.HostRefId);
                    result[s] = best.HostRefId;
                }
            }
            return result;
        }
    }
}
