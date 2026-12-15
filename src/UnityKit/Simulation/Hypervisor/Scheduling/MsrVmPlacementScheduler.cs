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
            public float UsedEstMhz;
            public int CapRam;
            public int FreeRam;
            public float CapGpuTf;
            public float FreeGpuTf;
            public int CapGpuVram;
            public int FreeGpuVram;
            public int AssignedVmCount;
        }

        private struct SimPackVm
        {
            public long PinnedHostRefId;
            public MsrVmClass Class;
            public int CpuCores;
            public int RamGb;
            public float GpuTflops;
            public int GpuVramGb;
            public float EstMhz;
            public float Weight;
        }

        /// <summary>
        /// Clears host affinity on operational VMs in the target Server Group so the next tick immediately
        /// re-places all of them in Largest-First order according to the Group's chosen Placement Policy
        /// (Balanced = spread load evenly, Consolidated = pack fewest hosts) while strictly obeying
        /// physical per-host RAM, GPU TFLOPS, GPU VRAM, and vCPU caps.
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
            int maxHostVcpu = 0, maxHostRam = 0, maxHostVram = 0;
            float maxHostTf = 0f;

            for (int i = 0; i < grp.Members.Count; i++)
            {
                MsrGroupMemberSnapshot m = grp.Members[i];
                if (m.Unit.Kind != MsrUnitKind.Compute2U) continue;
                bool hostOnline = m.Rack != null && m.Rack.IsOnline && !m.Rack.IsHalted;
                if (!hostOnline) continue;

                int mv = m.Unit.Specs.CpuCores * overcommitCap;
                if (mv > maxHostVcpu) maxHostVcpu = mv;
                if (m.Unit.Specs.RamGb > maxHostRam) maxHostRam = m.Unit.Specs.RamGb;
                if (m.Unit.Specs.GpuTflops > maxHostTf) maxHostTf = m.Unit.Specs.GpuTflops;
                if (m.Unit.Specs.GpuVramGb > maxHostVram) maxHostVram = m.Unit.Specs.GpuVramGb;

                baseHosts.Add(new SimPackHost
                {
                    HostRefId = m.Unit.ReferenceId,
                    CapCpu = m.Unit.Specs.CpuCores,
                    MaxVcpu = mv,
                    FreeCpu = mv,
                    CapCpuMhz = m.Unit.Specs.CpuMhz,
                    UsedEstMhz = 0f,
                    CapRam = m.Unit.Specs.RamGb,
                    FreeRam = m.Unit.Specs.RamGb,
                    CapGpuTf = m.Unit.Specs.GpuTflops,
                    FreeGpuTf = m.Unit.Specs.GpuTflops,
                    CapGpuVram = m.Unit.Specs.GpuVramGb,
                    FreeGpuVram = m.Unit.Specs.GpuVramGb
                });
            }

            if (baseHosts.Count == 0)
            {
                reason = "No online Compute Server in group";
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
                        bh.CapGpuTf >= s.GpuTflops - 0.05f && bh.CapGpuVram >= s.GpuVramGb)
                    {
                        anyHostBigEnough = true;
                        break;
                    }
                }
                if (!anyHostBigEnough)
                {
                    string tag = MsrContractGenerator.GetVmClassTag(s.Class);
                    if (s.GpuTflops > maxHostTf + 0.05f || s.GpuVramGb > maxHostVram)
                        reason = $"No single host fits [{tag}] VM (needs {s.GpuTflops:F0} TF/{s.GpuVramGb}G VRAM; max host {maxHostTf:F0} TF/{maxHostVram}G)";
                    else if (s.RamGb > maxHostRam)
                        reason = $"No single host fits [{tag}] VM (needs {s.RamGb} GB RAM; max host {maxHostRam} GB)";
                    else if (s.CpuCores > maxHostVcpu)
                        reason = $"No single host fits [{tag}] VM (needs {s.CpuCores} vCPU; max host {maxHostVcpu} vCPU at {overcommitCap}:1)";
                    else
                        reason = $"No single host fits [{tag}] VM ({s.CpuCores}v/{s.RamGb}G" +
                                 (s.GpuTflops > 0.01f ? $"/{s.GpuTflops:F0}TF" : string.Empty) + ")";
                    return false;
                }
            }

            // 2. Gather all committed VMs already in this Group + incoming VMs and test strict single-host bin-packing
            var allVms = new List<SimPackVm>(incomingSpecs.Count + 16);
            var netRackIds = new HashSet<long>();
            for (int i = 0; i < snap.Racks.Count; i++) netRackIds.Add(snap.Racks[i].ReferenceId);

            for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[ci];
                if (c.ContractId == excludeContractId) continue;
                if (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice) continue;
                if (c.AnchorRackRefId != 0L && netRackIds.Count > 0 && !netRackIds.Contains(c.AnchorRackRefId)) continue;
                bool inGrp = string.Equals(c.GroupName, grp.GroupName, StringComparison.OrdinalIgnoreCase);
                bool migIn = c.Phase == MsrContractPhase.Migrating && string.Equals(c.MigratingToGroup, grp.GroupName, StringComparison.OrdinalIgnoreCase);
                if (!inGrp && !migIn) continue;

                for (int vi = 0; vi < c.Vms.Count; vi++)
                {
                    MsrVmInstance vm = c.Vms[vi];
                    if (vm.Status == MsrVmStatus.ShuttingDown) continue;
                    allVms.Add(new SimPackVm
                    {
                        PinnedHostRefId = inGrp ? vm.HostComputeRefId : 0L,
                        Class = MsrContractGenerator.GetEffectiveVmClass(vm.Name, vm.GpuTflops),
                        CpuCores = vm.CpuCores,
                        RamGb = vm.RamGb,
                        GpuTflops = vm.GpuTflops,
                        GpuVramGb = vm.GpuVramGb,
                        EstMhz = MsrContractGenerator.EstimateVmBaselineMhz(c.Tier, c.Path, vm.Name, vm.CpuCores, c.DiurnalProfile),
                        Weight = ComputeVmPackingWeight(vm.GpuTflops, vm.GpuVramGb, vm.RamGb, vm.CpuCores)
                    });
                }
            }

            for (int i = 0; i < incomingSpecs.Count; i++)
            {
                MsrVmSpec s = incomingSpecs[i];
                allVms.Add(new SimPackVm
                {
                    PinnedHostRefId = 0L,
                    Class = s.Class,
                    CpuCores = s.CpuCores,
                    RamGb = s.RamGb,
                    GpuTflops = s.GpuTflops,
                    GpuVramGb = s.GpuVramGb,
                    EstMhz = MsrContractGenerator.EstimateVmBaselineMhz(incomingTier, incomingPath, s.Role, s.CpuCores, incomingDiurnalProfile),
                    Weight = ComputeVmPackingWeight(s.GpuTflops, s.GpuVramGb, s.RamGb, s.CpuCores)
                });
            }

            long scopeId = MsrHypervisorContext.GetNetworkScopeId(snap);
            MsrPlacementPolicy policy = MsrHypervisorContext.GetGroupPlacementPolicy(scopeId, grp.GroupName);

            // Try sticky first, then MHz-aware Consolidated defrag, then pure tight physical packing fallback
            if (TryPackSimVms(baseHosts, allVms, policy, honorPins: true, ignoreMhzSoftCap: false, out _) ||
                TryPackSimVms(baseHosts, allVms, MsrPlacementPolicy.Consolidated, honorPins: false, ignoreMhzSoftCap: false, out _) ||
                TryPackSimVms(baseHosts, allVms, MsrPlacementPolicy.Consolidated, honorPins: false, ignoreMhzSoftCap: true, out SimPackVm blockedVm))
            {
                return true;
            }

            string bTag = MsrContractGenerator.GetVmClassTag(blockedVm.Class);
            string bFoot = blockedVm.GpuTflops > 0.01f
                ? $"{blockedVm.RamGb} GB RAM, {blockedVm.GpuTflops:F0} TF/{blockedVm.GpuVramGb}G"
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
                    UsedEstMhz = 0f,
                    CapRam = t.CapRam,
                    FreeRam = t.CapRam,
                    CapGpuTf = t.CapGpuTf,
                    FreeGpuTf = t.CapGpuTf,
                    CapGpuVram = t.CapGpuVram,
                    FreeGpuVram = t.CapGpuVram,
                    AssignedVmCount = 0
                });
            }

            var pinned = new List<SimPackVm>();
            var unpinned = new List<SimPackVm>();
            for (int i = 0; i < vms.Count; i++)
            {
                if (honorPins && vms[i].PinnedHostRefId != 0L) pinned.Add(vms[i]);
                else unpinned.Add(vms[i]);
            }

            pinned.Sort((a, b) => b.Weight.CompareTo(a.Weight));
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
                        cand.FreeGpuTf >= v.GpuTflops - 0.05f && cand.FreeGpuVram >= v.GpuVramGb)
                    {
                        match = cand;
                        break;
                    }
                }
                if (match != null)
                {
                    match.FreeCpu -= v.CpuCores;
                    match.FreeRam -= v.RamGb;
                    match.FreeGpuTf -= v.GpuTflops;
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
                        cand.FreeGpuTf < v.GpuTflops - 0.05f || cand.FreeGpuVram < v.GpuVramGb)
                        continue;

                    float sc = ScoreHostPlacement(
                        cand.MaxVcpu, cand.FreeCpu, cand.CapRam, cand.FreeRam,
                        cand.CapGpuTf, cand.FreeGpuTf, cand.CapGpuVram, cand.FreeGpuVram,
                        cand.CapCpuMhz, cand.UsedEstMhz, v.EstMhz,
                        cand.AssignedVmCount, v.CpuCores, v.RamGb, v.GpuTflops, v.GpuVramGb,
                        policy, ignoreMhzSoftCap);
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
                best.FreeGpuTf -= v.GpuTflops;
                best.FreeGpuVram -= v.GpuVramGb;
                best.UsedEstMhz += v.EstMhz;
                best.AssignedVmCount++;
            }

            return true;
        }

        private static float ComputeVmPackingWeight(float gpuTf, int gpuVram, int ramGb, int cpuCores)
        {
            // Place hardest-to-fit VMs first: GPU workers -> high-RAM -> high-vCPU (classic multi-dim BFD)
            return (gpuTf > 0.01f ? 1_000_000f : 0f)
                 + gpuTf * 400f
                 + gpuVram * 250f
                 + ramGb * 40f
                 + cpuCores * 8f;
        }

        private static float ScoreHostPlacement(
            int maxVcpu, int freeCpu,
            int capRam, int freeRam,
            float capGpuTf, float freeGpuTf,
            int capGpuVram, int freeGpuVram,
            float totalCpuMhz, float usedEstMhz, float vmEstMhz,
            int assignedVmCount,
            int vmCpu, int vmRam, float vmGpuTf, int vmGpuVram,
            MsrPlacementPolicy policy,
            bool ignoreMhzSoftCap = false)
        {
            bool needsGpu = vmGpuTf > 0.01f;

            // Strong hardware-affinity rule (applies in BOTH policies):
            // CPU-only VMs (CTL/APP/MEM/STO/NET) strongly avoid GPU-equipped servers whenever CPU-only servers exist!
            float gpuAffinity = 0f;
            if (!needsGpu && capGpuTf > 0.01f)
                gpuAffinity = -1000f - capGpuTf * 0.5f;

            // Compute normalized free headroom fraction across the relevant physical dimensions AFTER placing vm
            float postCpuFrac = maxVcpu > 0 ? Mathf.Clamp01((float)(freeCpu - vmCpu) / maxVcpu) : 0f;
            float postRamFrac = capRam > 0 ? Mathf.Clamp01((float)(freeRam - vmRam) / capRam) : 0f;
            float postMhzFrac = totalCpuMhz > 1f ? (usedEstMhz + vmEstMhz) / totalCpuMhz : 0f;
            float postMhzFreeFrac = totalCpuMhz > 1f ? Mathf.Clamp01(1f - postMhzFrac) : postCpuFrac;

            float headroomFrac;
            if (needsGpu)
            {
                float postTfFrac = capGpuTf > 0.01f ? Mathf.Clamp01((freeGpuTf - vmGpuTf) / capGpuTf) : 0f;
                float postVrFrac = capGpuVram > 0 ? Mathf.Clamp01((float)(freeGpuVram - vmGpuVram) / capGpuVram) : 0f;
                headroomFrac = postTfFrac * 0.40f + postVrFrac * 0.22f + postMhzFreeFrac * 0.20f + postRamFrac * 0.12f + postCpuFrac * 0.06f;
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
            Dictionary<MsrVmInstance, MsrComputeHostSlot> placedHostByVm)
        {
            if (hosts == null || hosts.Count == 0 || vms == null || vms.Count == 0) return;

            // Snapshot baseline free resources (after draining ShuttingDown VMs) so simulations are pure
            int hc = hosts.Count;
            var baseCpu = new int[hc];
            var baseRam = new int[hc];
            var baseTf = new float[hc];
            var baseVram = new int[hc];
            var baseVmCnt = new int[hc];
            var baseEstMhz = new float[hc];
            for (int i = 0; i < hc; i++)
            {
                baseCpu[i] = hosts[i].FreeCpu;
                baseRam[i] = hosts[i].FreeRam;
                baseTf[i] = hosts[i].FreeGpuTf;
                baseVram[i] = hosts[i].FreeGpuVram;
                baseVmCnt[i] = hosts[i].AssignedVmCount;
                baseEstMhz[i] = hosts[i].UsedCpuMhz;
            }

            // Attempt 1: Sticky strict placement (preserves existing host pins whenever they strictly fit!)
            int stickyPlaced = SimulateStrictGroupPack(
                hosts, baseCpu, baseRam, baseTf, baseVram, baseVmCnt, baseEstMhz,
                vms, vmEstMhzByVm, policy, honorPins: true, ignoreMhzSoftCap: false, out var stickyMap);

            Dictionary<MsrVmInstance, int> chosenMap = stickyMap;
            int chosenPlaced = stickyPlaced;

            // Attempt 2: Automatic DRS Defragmentation ONLY if Sticky left >= 1 VM unplaced due to fragmentation
            if (chosenPlaced < vms.Count)
            {
                int defragPolPlaced = SimulateStrictGroupPack(
                    hosts, baseCpu, baseRam, baseTf, baseVram, baseVmCnt, baseEstMhz,
                    vms, vmEstMhzByVm, policy, honorPins: false, ignoreMhzSoftCap: false, out var defragPolMap);
                if (defragPolPlaced > chosenPlaced)
                {
                    chosenPlaced = defragPolPlaced;
                    chosenMap = defragPolMap;
                }

                if (chosenPlaced < vms.Count && policy != MsrPlacementPolicy.Consolidated)
                {
                    int defragConsPlaced = SimulateStrictGroupPack(
                        hosts, baseCpu, baseRam, baseTf, baseVram, baseVmCnt, baseEstMhz,
                        vms, vmEstMhzByVm, MsrPlacementPolicy.Consolidated, honorPins: false, ignoreMhzSoftCap: false, out var defragConsMap);
                    if (defragConsPlaced > chosenPlaced)
                    {
                        chosenPlaced = defragConsPlaced;
                        chosenMap = defragConsMap;
                    }
                }

                if (chosenPlaced < vms.Count)
                {
                    int defragTightPlaced = SimulateStrictGroupPack(
                        hosts, baseCpu, baseRam, baseTf, baseVram, baseVmCnt, baseEstMhz,
                        vms, vmEstMhzByVm, MsrPlacementPolicy.Consolidated, honorPins: false, ignoreMhzSoftCap: true, out var defragTightMap);
                    if (defragTightPlaced > chosenPlaced)
                    {
                        chosenPlaced = defragTightPlaced;
                        chosenMap = defragTightMap;
                    }
                }
            }

            // Commit winning strict 1:1 physical host placements (guaranteed <= 100% RAM/GPU/VRAM/MaxVcpu!)
            foreach (var kv in chosenMap)
            {
                MsrVmInstance vm = kv.Key;
                MsrComputeHostSlot h = hosts[kv.Value];
                h.FreeCpu -= vm.CpuCores;
                h.FreeRam -= vm.RamGb;
                h.FreeGpuTf -= vm.GpuTflops;
                h.FreeGpuVram -= vm.GpuVramGb;
                h.AssignedVmCount++;
                placedHostByVm[vm] = h;
            }
        }

        private static int SimulateStrictGroupPack(
            List<MsrComputeHostSlot> hosts,
            int[] baseCpu, int[] baseRam, float[] baseTf, int[] baseVram, int[] baseVmCnt, float[] baseEstMhz,
            List<MsrVmInstance> vms,
            Dictionary<MsrVmInstance, float> vmEstMhzByVm,
            MsrPlacementPolicy policy,
            bool honorPins,
            bool ignoreMhzSoftCap,
            out Dictionary<MsrVmInstance, int> assignment)
        {
            int hc = hosts.Count;
            var freeCpu = (int[])baseCpu.Clone();
            var freeRam = (int[])baseRam.Clone();
            var freeTf = (float[])baseTf.Clone();
            var freeVram = (int[])baseVram.Clone();
            var vmCnt = (int[])baseVmCnt.Clone();
            var usedEstMhz = (float[])baseEstMhz.Clone();

            assignment = new Dictionary<MsrVmInstance, int>(vms.Count);

            var pinned = new List<MsrVmInstance>();
            var unpinned = new List<MsrVmInstance>();
            for (int i = 0; i < vms.Count; i++)
            {
                if (honorPins && vms[i].HostComputeRefId != 0L) pinned.Add(vms[i]);
                else unpinned.Add(vms[i]);
            }

            pinned.Sort((a, b) => ComputeVmPackingWeight(b.GpuTflops, b.GpuVramGb, b.RamGb, b.CpuCores)
                .CompareTo(ComputeVmPackingWeight(a.GpuTflops, a.GpuVramGb, a.RamGb, a.CpuCores)));

            // 1. Honor existing pins strictly ONLY if the pinned host still physically fits the VM
            for (int i = 0; i < pinned.Count; i++)
            {
                MsrVmInstance vm = pinned[i];
                int hitIdx = -1;
                for (int h = 0; h < hc; h++)
                {
                    if (hosts[h].Host.HostRefId == vm.HostComputeRefId &&
                        freeCpu[h] >= vm.CpuCores && freeRam[h] >= vm.RamGb &&
                        freeTf[h] >= vm.GpuTflops - 0.05f && freeVram[h] >= vm.GpuVramGb)
                    {
                        hitIdx = h;
                        break;
                    }
                }
                if (hitIdx >= 0)
                {
                    float vmEstMhz = (vmEstMhzByVm != null && vmEstMhzByVm.TryGetValue(vm, out float est))
                        ? est : vm.CpuCores * MsrHardwareSpecs.ReferenceCoreClockMhz * 0.20f;
                    freeCpu[hitIdx] -= vm.CpuCores;
                    freeRam[hitIdx] -= vm.RamGb;
                    freeTf[hitIdx] -= vm.GpuTflops;
                    freeVram[hitIdx] -= vm.GpuVramGb;
                    usedEstMhz[hitIdx] += vmEstMhz;
                    vmCnt[hitIdx]++;
                    assignment[vm] = hitIdx;
                }
                else
                {
                    unpinned.Add(vm);
                }
            }

            // 2. Place unpinned / newly deployed / rebalanced VMs Largest-First using chosen Policy
            unpinned.Sort((a, b) => ComputeVmPackingWeight(b.GpuTflops, b.GpuVramGb, b.RamGb, b.CpuCores)
                .CompareTo(ComputeVmPackingWeight(a.GpuTflops, a.GpuVramGb, a.RamGb, a.CpuCores)));

            for (int i = 0; i < unpinned.Count; i++)
            {
                MsrVmInstance vm = unpinned[i];
                float vmEstMhz = (vmEstMhzByVm != null && vmEstMhzByVm.TryGetValue(vm, out float est))
                    ? est : vm.CpuCores * MsrHardwareSpecs.ReferenceCoreClockMhz * 0.20f;
                int bestIdx = -1;
                float bestScore = float.NegativeInfinity;
                for (int h = 0; h < hc; h++)
                {
                    if (freeCpu[h] < vm.CpuCores || freeRam[h] < vm.RamGb ||
                        freeTf[h] < vm.GpuTflops - 0.05f || freeVram[h] < vm.GpuVramGb)
                        continue;

                    MsrComputeHostSlot slot = hosts[h];
                    float sc = ScoreHostPlacement(
                        slot.MaxVcpu, freeCpu[h], slot.Cap.RamGb, freeRam[h],
                        slot.Cap.GpuTflops, freeTf[h], slot.Cap.GpuVramGb, freeVram[h],
                        slot.TotalCpuMhz, usedEstMhz[h], vmEstMhz,
                        vmCnt[h], vm.CpuCores, vm.RamGb, vm.GpuTflops, vm.GpuVramGb,
                        policy, ignoreMhzSoftCap);
                    if (sc > bestScore)
                    {
                        bestScore = sc;
                        bestIdx = h;
                    }
                }
                if (bestIdx >= 0)
                {
                    freeCpu[bestIdx] -= vm.CpuCores;
                    freeRam[bestIdx] -= vm.RamGb;
                    freeTf[bestIdx] -= vm.GpuTflops;
                    freeVram[bestIdx] -= vm.GpuVramGb;
                    usedEstMhz[bestIdx] += vmEstMhz;
                    vmCnt[bestIdx]++;
                    assignment[vm] = bestIdx;
                }
            }

            return assignment.Count;
        }

        public static string DescribeHostPlacementShortfall(List<MsrComputeHostSlot> hosts, MsrVmInstance vm)
        {
            if (hosts == null || hosts.Count == 0) return "No online Compute host";
            int maxVcpu = 0, maxRam = 0, maxVram = 0;
            float maxTf = 0f;
            bool anyBigEnough = false;
            for (int i = 0; i < hosts.Count; i++)
            {
                MsrComputeHostSlot h = hosts[i];
                if (h.MaxVcpu > maxVcpu) maxVcpu = h.MaxVcpu;
                if (h.Cap.RamGb > maxRam) maxRam = h.Cap.RamGb;
                if (h.Cap.GpuTflops > maxTf) maxTf = h.Cap.GpuTflops;
                if (h.Cap.GpuVramGb > maxVram) maxVram = h.Cap.GpuVramGb;
                if (h.MaxVcpu >= vm.CpuCores && h.Cap.RamGb >= vm.RamGb &&
                    h.Cap.GpuTflops >= vm.GpuTflops - 0.05f && h.Cap.GpuVramGb >= vm.GpuVramGb)
                    anyBigEnough = true;
            }
            if (!anyBigEnough)
            {
                if (vm.GpuTflops > maxTf + 0.05f || vm.GpuVramGb > maxVram)
                    return $"No host fits ({vm.GpuTflops:F0} TF/{vm.GpuVramGb}G > max {maxTf:F0} TF/{maxVram}G)";
                if (vm.RamGb > maxRam)
                    return $"No host fits ({vm.RamGb} GB RAM > max {maxRam} GB)";
                if (vm.CpuCores > maxVcpu)
                    return $"No host fits ({vm.CpuCores} vCPU > max {maxVcpu} vCPU)";
            }
            return "Group hosts full — add Compute host or Rebalance";
        }

        public static MsrComputeHostSlot PickMostAvailableHost(List<MsrComputeHostSlot> hosts)
        {
            MsrComputeHostSlot best = hosts[0];
            float bestScore = -9999f;
            for (int i = 0; i < hosts.Count; i++)
            {
                float s = hosts[i].FreeCpu + hosts[i].FreeRam * 0.2f + hosts[i].FreeGpuTf * 0.4f;
                if (s > bestScore) { bestScore = s; best = hosts[i]; }
            }
            return best;
        }
    }
}
