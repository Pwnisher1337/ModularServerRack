using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    internal struct MsrZpoolOptionInfo
    {
        public string PoolKey;       // "" for Default zpool, or sanitized custom pool name
        public string StoredPref;    // "Default" for Default zpool, or sanitized custom pool name
        public string DisplayName;   // "Default zpool" or custom pool name
        public MsrRaidMode VdevMode;
        public MsrStoragePoolRedundancyMode RedundancyMode;
        public int TotalVdevs;
        public int OnlineActiveVdevs;
        public float UsableTb;
        public float LiveUsedTb;
        public float AllocatedTb;
        public float ReplicaReservedTb;
        public float EffectiveIoGbps;
        public float LiveIoGbps;
        public bool IsDefaultPool;
        public bool IsStripeOnly;
        public bool IsReplicaTarget;
        internal float Max1UsableTb;
        internal float Max2UsableTb;
        internal int OnlinePopulatedVdevs;
    }

    /// <summary>
    /// Shared zero-GC OpenZFS Pool (<c>zpool</c>) discovery, dropdown picker, and RPC dispatcher
    /// used across Contract Onboarding, Route Commissioning, Active Contracts, Live Migration,
    /// Research Project Start, and Federated R&amp;D Lab Cluster views.
    /// </summary>
    internal static class MsrZpoolPicker
    {
        public static void CollectClusterZpools(
            MsrNetworkSnapshot snap,
            MsrGroupSnapshot grp,
            List<MsrZpoolOptionInfo> dst)
        {
            if (dst == null) return;
            dst.Clear();
            if (snap == null || grp == null) return;

            long scopeId = snap.ScopeId;
            string groupName = grp.GroupName;
            MsrVeClusterConfig cfg = MsrHypervisorContext.FindClusterConfig(scopeId, groupName);

            int defaultMemberCount = 0;
            for (int i = 0; i < grp.Members.Count; i++)
            {
                MsrUnitSnapshot u = grp.Members[i].Unit;
                if (u == null || u.Kind != MsrUnitKind.Storage2U) continue;
                if (MsrStorageArrayMath.IsDefaultPoolName(u.ArrayPoolName))
                    defaultMemberCount++;
            }

            bool hasConfiguredCustom = cfg != null && cfg.StoragePools.Count > 0;
            if (defaultMemberCount > 0 || !hasConfiguredCustom)
            {
                dst.Add(new MsrZpoolOptionInfo
                {
                    PoolKey = string.Empty,
                    StoredPref = "Default",
                    DisplayName = MsrStorageArrayMath.DefaultPoolLabel,
                    VdevMode = MsrHypervisorEngine.GetStoragePoolVdevMode(scopeId, groupName, string.Empty),
                    IsDefaultPool = true
                });
            }

            if (cfg != null)
            {
                for (int i = 0; i < cfg.StoragePools.Count; i++)
                {
                    MsrStoragePoolConfig sp = cfg.StoragePools[i];
                    if (sp == null || string.IsNullOrEmpty(sp.PoolName)) continue;
                    string clean = MsrStorageArrayMath.SanitizePoolName(sp.PoolName);
                    if (string.IsNullOrEmpty(clean) || ContainsPoolKey(dst, clean)) continue;
                    dst.Add(new MsrZpoolOptionInfo
                    {
                        PoolKey = clean,
                        StoredPref = clean,
                        DisplayName = clean,
                        VdevMode = sp.VdevMode,
                        IsDefaultPool = false
                    });
                }
            }

            for (int i = 0; i < grp.Members.Count; i++)
            {
                MsrGroupMemberSnapshot m = grp.Members[i];
                MsrUnitSnapshot u = m.Unit;
                if (u == null || u.Kind != MsrUnitKind.Storage2U) continue;

                string pKey = MsrStorageArrayMath.SanitizePoolName(u.ArrayPoolName);
                int idx = FindPoolIndex(dst, pKey);
                if (idx < 0)
                {
                    bool isDef = string.IsNullOrEmpty(pKey);
                    dst.Add(new MsrZpoolOptionInfo
                    {
                        PoolKey = pKey,
                        StoredPref = isDef ? "Default" : pKey,
                        DisplayName = MsrStorageArrayMath.FormatPoolDisplayName(pKey),
                        VdevMode = MsrHypervisorEngine.GetStoragePoolVdevMode(scopeId, groupName, pKey),
                        IsDefaultPool = isDef
                    });
                    idx = dst.Count - 1;
                }

                MsrZpoolOptionInfo info = dst[idx];
                info.TotalVdevs++;
                bool rackOnline = m.Rack == null || (m.Rack.IsOnline && !m.Rack.IsHalted);
                bool inMaint = u.IsDraining || u.IsInMaintenance;
                bool isFmt = u.ArrayRebuildingBayIndex == MsrStorageArrayState.VdevFormatInitIndex;
                float effUsable = u.ArrayUsableTb > 0.01f || u.ArrayHealth == MsrArrayHealth.Offline || isFmt
                    ? u.ArrayUsableTb
                    : u.Specs.StorageTb;
                float effIo = u.ArrayEffectiveIoGbps > 0.01f || u.ArrayHealth == MsrArrayHealth.Offline || isFmt
                    ? u.ArrayEffectiveIoGbps
                    : u.Specs.StorageThroughputGbps;

                if (rackOnline && u.ArrayHealth != MsrArrayHealth.Offline && !inMaint)
                {
                    info.OnlineActiveVdevs++;
                    info.EffectiveIoGbps += effIo;
                    if (effUsable > 0.001f && !isFmt && u.ArrayHealth != MsrArrayHealth.Empty)
                    {
                        info.OnlinePopulatedVdevs++;
                        info.UsableTb += effUsable;
                        if (effUsable >= info.Max1UsableTb)
                        {
                            info.Max2UsableTb = info.Max1UsableTb;
                            info.Max1UsableTb = effUsable;
                        }
                        else if (effUsable > info.Max2UsableTb)
                        {
                            info.Max2UsableTb = effUsable;
                        }
                    }
                }
                info.LiveUsedTb += u.ArrayLiveUsedTb;
                info.AllocatedTb += u.ArrayAllocatedTb;
                info.ReplicaReservedTb += u.ArrayReplicaReservedTb;
                info.LiveIoGbps += u.ArrayLiveIoGbps;
                dst[idx] = info;
            }

            for (int i = 0; i < dst.Count; i++)
            {
                MsrZpoolOptionInfo info = dst[i];
                info.RedundancyMode = MsrHypervisorEngine.GetStoragePoolRedundancyMode(scopeId, groupName, info.PoolKey);
                info.IsReplicaTarget = MsrHypervisorEngine.IsPoolReplicaTarget(scopeId, groupName, info.PoolKey);
                if (info.RedundancyMode != MsrStoragePoolRedundancyMode.SingleHostOpenZfs)
                {
                    int rf = MsrStorageHaMirrorMath.GetReplicationFactor(info.RedundancyMode);
                    info.UsableTb = MsrStorageHaMirrorMath.ComputePoolEffectiveUsableTb(
                        info.UsableTb, info.Max1UsableTb, info.Max2UsableTb, info.OnlinePopulatedVdevs, info.RedundancyMode);
                    info.LiveUsedTb /= rf;
                    info.AllocatedTb /= rf;
                    info.ReplicaReservedTb /= rf;
                }
                info.IsStripeOnly = info.VdevMode == MsrRaidMode.Jbod;
                dst[i] = info;
            }
        }

        public static string ValidatePoolPref(List<MsrZpoolOptionInfo> pools, string rawPref)
        {
            string norm = MsrStorageArrayMath.NormalizePreferredPoolStored(rawPref);
            if (string.IsNullOrEmpty(norm))
                return string.Empty;
            if (pools == null || pools.Count == 0)
                return string.Empty;

            string wantKey = MsrStorageArrayMath.IsDefaultPoolName(norm) ? string.Empty : norm;
            return FindPoolIndex(pools, wantKey) >= 0 ? norm : string.Empty;
        }

        public static bool TryFindSelectedPool(
            List<MsrZpoolOptionInfo> pools,
            string rawPref,
            out MsrZpoolOptionInfo found)
        {
            found = default;
            if (pools == null || pools.Count == 0) return false;
            string norm = ValidatePoolPref(pools, rawPref);
            if (string.IsNullOrEmpty(norm))
            {
                if (pools.Count == 1)
                {
                    found = pools[0];
                    return true;
                }
                return false;
            }
            string wantKey = MsrStorageArrayMath.IsDefaultPoolName(norm) ? string.Empty : norm;
            int idx = FindPoolIndex(pools, wantKey);
            if (idx >= 0)
            {
                found = pools[idx];
                return true;
            }
            return false;
        }

        public static string FormatTopologyCompact(MsrRaidMode mode)
        {
            switch (mode)
            {
                case MsrRaidMode.Raid5:  return "RZ1";
                case MsrRaidMode.Raid6:  return "RZ2";
                case MsrRaidMode.Raid10: return "MIR";
                default:                 return "STR";
            }
        }

        public static bool DrawZpoolCombo(
            string comboId,
            MsrNetworkSnapshot snap,
            MsrGroupSnapshot grp,
            ref string selectedPrefStored,
            List<MsrZpoolOptionInfo> scratch,
            float minWidth = 175f,
            float maxWidth = 320f,
            string autoLabel = "Auto zpool")
        {
            CollectClusterZpools(snap, grp, scratch);
            string origNorm = MsrStorageArrayMath.NormalizePreferredPoolStored(selectedPrefStored);
            string validPref = ValidatePoolPref(scratch, selectedPrefStored);
            bool hasOrphanedPin = !string.IsNullOrEmpty(origNorm) && string.IsNullOrEmpty(validPref);
            if (!hasOrphanedPin)
                selectedPrefStored = validPref;

            if (scratch.Count == 0 || grp == null || grp.StorageCount == 0)
            {
                ImGui.BeginDisabled(true);
                if (MsrImGuiWidgets.BeginAutoCombo(comboId, "No Storage VDEVs", minWidth: minWidth, maxWidth: maxWidth))
                    ImGui.EndCombo();
                ImGui.EndDisabled();
                return false;
            }

            float thin = snap != null
                ? MsrHypervisorEngine.GetGroupSanThinRatio(snap.ScopeId, grp.GroupName)
                : 1.0f;

            string preview;
            if (hasOrphanedPin)
            {
                preview = $"{MsrStorageArrayMath.FormatPreferredPoolDisplayName(origNorm)} (0 VDEVs)";
            }
            else if (string.IsNullOrEmpty(selectedPrefStored))
            {
                preview = scratch.Count == 1
                    ? $"{scratch[0].DisplayName} · {FormatTopologyCompact(scratch[0].VdevMode)}"
                    : $"{autoLabel} ({scratch.Count} pools)";
            }
            else if (TryFindSelectedPool(scratch, selectedPrefStored, out MsrZpoolOptionInfo selOpt))
            {
                preview = $"{selOpt.DisplayName} · {FormatTopologyCompact(selOpt.VdevMode)}";
            }
            else
            {
                preview = autoLabel;
            }

            bool changed = false;
            if (MsrImGuiWidgets.BeginAutoCombo(comboId, preview, minWidth: minWidth, maxWidth: maxWidth))
            {
                bool hasNonBackup = false;
                for (int i = 0; i < scratch.Count; i++)
                {
                    if (!scratch[i].IsReplicaTarget) { hasNonBackup = true; break; }
                }

                float totFreeVirtTb = 0f;
                float totFreeIo = 0f;
                for (int i = 0; i < scratch.Count; i++)
                {
                    MsrZpoolOptionInfo p = scratch[i];
                    if (hasNonBackup && p.IsReplicaTarget) continue;
                    float pFreeVirt = Mathf.Max(0f, p.UsableTb * thin - p.AllocatedTb);
                    float pFreePhys = Mathf.Max(0f, p.UsableTb - p.LiveUsedTb);
                    totFreeVirtTb += Mathf.Min(pFreeVirt, pFreePhys * thin);
                    totFreeIo += Mathf.Max(0f, p.EffectiveIoGbps - p.LiveIoGbps);
                }

                bool isAuto = !hasOrphanedPin && string.IsNullOrEmpty(selectedPrefStored);
                string autoItem = $"{autoLabel} (Best Headroom)  ·  {MsrHardwareSpecs.FormatStorageTb(totFreeVirtTb)} free · {totFreeIo:F1} GB/s##zpo_auto";
                if (ImGui.Selectable(autoItem, isAuto) && !isAuto)
                {
                    selectedPrefStored = string.Empty;
                    changed = true;
                }

                for (int i = 0; i < scratch.Count; i++)
                {
                    MsrZpoolOptionInfo p = scratch[i];
                    string topo = MsrStorageArrayMath.FormatRaidModeShort(p.VdevMode);
                    float freeVirt = Mathf.Max(0f, p.UsableTb * thin - p.AllocatedTb);
                    float freePhys = Mathf.Max(0f, p.UsableTb - p.LiveUsedTb);
                    float effFreeTb = Mathf.Min(freeVirt, freePhys * thin);
                    float freeIo = Mathf.Max(0f, p.EffectiveIoGbps - p.LiveIoGbps);
                    float physFrac = p.UsableTb > 0.01f ? (p.LiveUsedTb / p.UsableTb) : 0f;
                    string cowWarn = p.OnlineActiveVdevs == 0 ? " · [0 active VDEVs]"
                                   : physFrac >= 0.995f ? " · [FULL]"
                                   : physFrac >= MsrStorageArrayMath.ZfsCowOptimalCeilingFrac ? $" · [{physFrac * 100f:F0}% >80% CoW]"
                                   : string.Empty;
                    string extraTag = p.IsReplicaTarget ? " · [BACKUP]" : string.Empty;
                    string rfTag = p.RedundancyMode != MsrStoragePoolRedundancyMode.SingleHostOpenZfs
                        ? $" {MsrStorageHaMirrorMath.FormatRedundancyModeCompact(p.RedundancyMode)}"
                        : string.Empty;

                    bool isSel = !isAuto && string.Equals(selectedPrefStored, p.StoredPref, StringComparison.OrdinalIgnoreCase);
                    string optLbl = $"{p.DisplayName}  [{topo}{rfTag} · {p.OnlineActiveVdevs} VDEV · {MsrHardwareSpecs.FormatStorageTb(effFreeTb)} free / {MsrHardwareSpecs.FormatStorageTb(p.UsableTb)} · {freeIo:F1} GB/s]{extraTag}{cowWarn}##zpo_{i}";
                    if (ImGui.Selectable(optLbl, isSel) && !isSel)
                    {
                        selectedPrefStored = p.StoredPref;
                        changed = true;
                    }
                }

                ImGui.EndCombo();
            }

            return changed;
        }

        public static void DispatchContractPoolChange(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot siteSnap,
            MsrRack12U anchorRack,
            MsrActiveContract contract,
            string newPrefStored,
            ref MsrTimedBanner feedback)
        {
            if (ctx == null || siteSnap == null || contract == null) return;
            if (ctx.GuardPreviewMutation("Set Contract ZFS Pool")) return;

            string sendPool = string.IsNullOrEmpty(newPrefStored) ? "Auto" : newPrefStored;
            string dispPool = MsrStorageArrayMath.FormatPreferredPoolDisplayName(newPrefStored);

            if (ctx.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
            {
                ctx.Motherboard.SendStoragePoolAction(
                    anchorRack,
                    MsrStoragePoolOp.SetContractPool,
                    contract.GroupName,
                    sendPool,
                    MsrPlacementPolicy.Balanced,
                    null,
                    contract.ContractId);
                feedback.Show(
                    string.IsNullOrEmpty(newPrefStored)
                        ? $"Set '{contract.Title}' to Auto zpool selection."
                        : $"Migrating ZVOL '{contract.Title}' -> '{dispPool}'.",
                    4.5f,
                    MsrImGuiStyle.AccentCyan);
            }
            else
            {
                MsrHypervisorEngine.ExecuteStoragePoolAction(
                    siteSnap.ScopeId,
                    contract.GroupName,
                    MsrStoragePoolOp.SetContractPool,
                    sendPool,
                    MsrPlacementPolicy.Balanced,
                    null,
                    contract.ContractId,
                    out string fb);
                if (!string.IsNullOrEmpty(fb))
                    feedback.Show(fb, 4.5f, MsrImGuiStyle.AccentCyan);
            }
            ctx.RequestRefresh();
        }

        public static void DispatchRdPoolChange(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot siteSnap,
            MsrRack12U anchorRack,
            string groupName,
            string newPrefStored,
            ref MsrTimedBanner feedback)
        {
            if (ctx == null || siteSnap == null || string.IsNullOrEmpty(groupName)) return;
            if (ctx.GuardPreviewMutation("Set R&D Lab ZFS Pool")) return;

            string sendPool = string.IsNullOrEmpty(newPrefStored) ? "Auto" : newPrefStored;
            string dispPool = MsrStorageArrayMath.FormatPreferredPoolDisplayName(newPrefStored);

            if (ctx.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
            {
                ctx.Motherboard.SendStoragePoolAction(
                    anchorRack,
                    MsrStoragePoolOp.SetRdPool,
                    groupName,
                    sendPool,
                    MsrPlacementPolicy.Balanced,
                    null,
                    0);
                feedback.Show(
                    string.IsNullOrEmpty(newPrefStored)
                        ? $"Set R&D Lab '{groupName}' to Auto zpool selection."
                        : $"Targeted R&D Lab '{groupName}' dataset -> '{dispPool}'.",
                    4.5f,
                    MsrImGuiStyle.AccentCyan);
            }
            else
            {
                MsrHypervisorEngine.ExecuteStoragePoolAction(
                    siteSnap.ScopeId,
                    groupName,
                    MsrStoragePoolOp.SetRdPool,
                    sendPool,
                    MsrPlacementPolicy.Balanced,
                    null,
                    0,
                    out string fb);
                if (!string.IsNullOrEmpty(fb))
                    feedback.Show(fb, 4.5f, MsrImGuiStyle.AccentCyan);
            }
            ctx.RequestRefresh();
        }

        private static bool ContainsPoolKey(List<MsrZpoolOptionInfo> list, string poolKey) =>
            FindPoolIndex(list, poolKey) >= 0;

        private static int FindPoolIndex(List<MsrZpoolOptionInfo> list, string poolKey)
        {
            string want = poolKey ?? string.Empty;
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].PoolKey ?? string.Empty, want, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
            return -1;
        }
    }
}
