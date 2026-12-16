using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.UI;
using HarmonyLib;
using ModularServerRack.Models;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    public enum MsrResearchBranch
    {
        Compute    = 0,
        Storage    = 1,
        Networking = 2
    }

    public enum MsrResearchNodeId
    {
        None       = -1,
        ComputeT2  = 0,
        ComputeT3  = 1,
        ComputeT4  = 2,
        StorageT2  = 3,
        StorageT3  = 4,
        StorageT4  = 5,
        NetworkT2  = 6,
        NetworkT3  = 7,
        NetworkT4  = 8,
        AutoDrs    = 9
    }

    public enum MsrResearchPhase
    {
        Idle        = 0, // Not started
        Downloading = 1, // Phase 1: Downloading reference schematics & datasets (WAN -> R&D SAN)
        Computing   = 2, // Phase 2: Crunching RP & accumulating research telemetry on R&D SAN
        Uploading   = 3, // Phase 3: Uploading final research dataset to Orbital Verification Lab (SAN -> WAN)
        Verifying   = 4, // Phase 4: Off-world Lab verification & blueprint signing (runs independently!)
        Unlocked    = 5  // Certified & live in every Electronics Printer
    }

    public sealed class MsrResearchNode
    {
        public MsrResearchNodeId Id;
        public MsrResearchBranch Branch;
        public int TargetTier; // 2, 3, 4
        public bool IsSoftwareNode;
        public MsrResearchNodeId Prerequisite;
        public string Title = string.Empty;
        public string UnlocksSummary = string.Empty;
        public string AlloyHint = string.Empty;

        // 4-Phase Requirements
        public float DownloadDatasetGb;     // Phase 1: WAN -> SAN ingest payload
        public double RequiredRp;           // Phase 2: Exponential compute work
        public float RequiredStorageTb;     // Phase 2: Peak SAN storage accumulated from 0 -> 100% compute!
        public float UploadTelemetryGb;     // Phase 3: Compressed dataset uploaded SAN -> WAN to Lab
        public float VerificationSeconds;   // Phase 4: Off-world Lab verification & blueprint certification

        // Live Persisted Progress
        public MsrResearchPhase Phase = MsrResearchPhase.Idle;
        public float DownloadDoneGb;
        public double ProgressRp;
        public float AccumulatedStorageTb;  // Grows live as Compute progresses; freed when Upload completes!
        public float UploadDoneGb;
        public float VerificationDoneSec;
        public bool Unlocked;

        // Live Transient Telemetry (updated every 0.5 s tick)
        public float LastTransferRateGBps;
        public string TransferBottleneck = string.Empty;
        public bool IsStorageStalled;
        public string PhaseStatusNote = string.Empty;

        public float DownloadFraction => DownloadDatasetGb > 0.01f
            ? Mathf.Clamp01(DownloadDoneGb / DownloadDatasetGb) : 1f;

        public float ComputeFraction => RequiredRp > 1.0
            ? (Unlocked ? 1f : (float)Math.Min(1.0, Math.Max(0.0, ProgressRp / RequiredRp)))
            : (Unlocked ? 1f : 0f);

        public float UploadFraction => UploadTelemetryGb > 0.01f
            ? Mathf.Clamp01(UploadDoneGb / UploadTelemetryGb) : 1f;

        public float VerifyFraction => VerificationSeconds > 0.01f
            ? Mathf.Clamp01(VerificationDoneSec / VerificationSeconds) : 1f;

        public float OverallFraction
        {
            get
            {
                if (Unlocked || Phase == MsrResearchPhase.Unlocked) return 1f;
                switch (Phase)
                {
                    case MsrResearchPhase.Downloading: return DownloadFraction * 0.10f;
                    case MsrResearchPhase.Computing:   return 0.10f + ComputeFraction * 0.75f;
                    case MsrResearchPhase.Uploading:   return 0.85f + UploadFraction * 0.10f;
                    case MsrResearchPhase.Verifying:   return 0.95f + VerifyFraction * 0.05f;
                    default:                           return 0f;
                }
            }
        }

        public double RemainingRp => (Unlocked || Phase >= MsrResearchPhase.Uploading) ? 0.0 : Math.Max(0.0, RequiredRp - ProgressRp);
        public float RemainingVerifySec => Phase == MsrResearchPhase.Verifying ? Math.Max(0f, VerificationSeconds - VerificationDoneSec) : 0f;
        public bool HoldsSanData => !Unlocked && AccumulatedStorageTb > 0.01f &&
                                    (Phase == MsrResearchPhase.Downloading || Phase == MsrResearchPhase.Computing || Phase == MsrResearchPhase.Uploading);
    }

    public struct MsrGroupRdTelemetry
    {
        public string GroupName;
        public bool RdEnabled;
        public float RpPerSec;
        public float Efficiency; // 0..1
        public int FreeCpuCores;
        public int FreeRamGb;
        public int FreeGpuCores;
        public float FreeGpuMhz;
        public float FreeStorageTb;
        public float PhysicalStorageTb;
        public float FreeStorageIoGbps;
        public float ReservedRdStorageTb;
        public string StatusNote;
    }

    /// <summary>
    /// World-wide 4-Phase Server R&amp;D Tech Tree (3 Branches x 3 Tiers: T2, T3, T4) with live Electronics Printer gating:
    ///   1. DOWNLOADING (WAN -> R&amp;D SAN): Ingest reference schematics &amp; seed datasets.
    ///   2. COMPUTING   (CPU/GPU + Accumulating SAN TB): Crunch exponential RP while writing live datasets onto R&amp;D SAN!
    ///   3. UPLOADING   (R&amp;D SAN -> WAN): Transmit final telemetry bundle to the Orbital Verification Lab (frees SAN on 100%).
    ///   4. VERIFYING   (Off-World Lab): Independent peer review &amp; blueprint signing (servers are freed immediately to start next node!).
    /// </summary>
    public static class MsrResearchEngine
    {
        public static readonly MsrResearchNode[] Nodes = CreateDefaultNodes();
        public static MsrResearchNodeId ActiveNodeId { get; private set; } = MsrResearchNodeId.None;

        public static readonly HashSet<string> RdEnabledGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public static readonly Dictionary<string, MsrGroupRdTelemetry> GroupTelemetry = new Dictionary<string, MsrGroupRdTelemetry>(StringComparer.OrdinalIgnoreCase);
        public static readonly Dictionary<string, float> RdStorageUsedByGroup = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

        public static float TotalWorldRpPerSec { get; private set; }
        public static float TotalWorldRdFreeStorageTb { get; private set; }
        public static float TotalWorldRdStorageIoGBps { get; private set; }
        public static float TotalWorldRdWanGBps { get; private set; }
        public static int ContributingGroupCount { get; private set; }
        public static string LastUnlockBanner { get; private set; } = string.Empty;
        public static float LastUnlockBannerExpireTime { get; private set; }
        public static int ResearchRevision { get; private set; }

        private static MsrResearchNode[] CreateDefaultNodes()
        {
            return new[]
            {
                // Branch 1: Compute Architecture (50% of each tier's compute cost; ~2 full Storage Racks of SAN scratch)
                // Late-game calibrated: 5 full T1 Compute Racks (30 servers = 1,380 RP/s) take ~5.5h real-time for all of Tier 2!
                new MsrResearchNode
                {
                    Id = MsrResearchNodeId.ComputeT2, Branch = MsrResearchBranch.Compute, TargetTier = 2,
                    Prerequisite = MsrResearchNodeId.None,
                    Title = "Tier 2 Compute Architecture",
                    UnlocksSummary = "CPU/RAM/GPU T2 · 4U Blade Enclosure · Blade Workbench · Blades S1 & G1",
                    AlloyHint = "Steel & Electrum",
                    DownloadDatasetGb = 6f,
                    RequiredRp = 14_000_000.0,
                    RequiredStorageTb = 320f,
                    UploadTelemetryGb = 6f,
                    VerificationSeconds = 180f
                },
                new MsrResearchNode
                {
                    Id = MsrResearchNodeId.ComputeT3, Branch = MsrResearchBranch.Compute, TargetTier = 3,
                    Prerequisite = MsrResearchNodeId.ComputeT2,
                    Title = "Tier 3 Enterprise Compute",
                    UnlocksSummary = "CPU/RAM/GPU T3 · Heavy Dual-Socket Blade H2 (2C / 16R)",
                    AlloyHint = "Invar, Constantan & Solder",
                    DownloadDatasetGb = 28f,
                    RequiredRp = 140_000_000.0,
                    RequiredStorageTb = 960f,
                    UploadTelemetryGb = 24f,
                    VerificationSeconds = 360f
                },
                new MsrResearchNode
                {
                    Id = MsrResearchNodeId.ComputeT4, Branch = MsrResearchBranch.Compute, TargetTier = 4,
                    Prerequisite = MsrResearchNodeId.ComputeT3,
                    Title = "Tier 4 Flagship Compute",
                    UnlocksSummary = "CPU T4 (64 pCPU @ 4.4 GHz) · RAM T4 (128 GB) · GPU T4 (64 pGPU @ 3.8 GHz / 96 GB)",
                    AlloyHint = "Astroloy, Stellite & Waspaloy",
                    DownloadDatasetGb = 120f,
                    RequiredRp = 1_600_000_000.0,
                    RequiredStorageTb = 2600f,
                    UploadTelemetryGb = 80f,
                    VerificationSeconds = 600f
                },

                // Branch 2: All-Flash Storage (25% compute cost, heaviest SAN accumulation: >2 full Storage Racks!)
                new MsrResearchNode
                {
                    Id = MsrResearchNodeId.StorageT2, Branch = MsrResearchBranch.Storage, TargetTier = 2,
                    Prerequisite = MsrResearchNodeId.None,
                    Title = "Tier 2 All-Flash SAN",
                    UnlocksSummary = "Enterprise SSD T2 (12 TB · 2.5 GB/s)",
                    AlloyHint = "Steel & Gold",
                    DownloadDatasetGb = 8f,
                    RequiredRp = 7_000_000.0,
                    RequiredStorageTb = 360f,
                    UploadTelemetryGb = 8f,
                    VerificationSeconds = 180f
                },
                new MsrResearchNode
                {
                    Id = MsrResearchNodeId.StorageT3, Branch = MsrResearchBranch.Storage, TargetTier = 3,
                    Prerequisite = MsrResearchNodeId.StorageT2,
                    Title = "Tier 3 Enterprise SAN",
                    UnlocksSummary = "Enterprise SSD T3 (32 TB · 6.0 GB/s)",
                    AlloyHint = "Invar, Constantan & Solder",
                    DownloadDatasetGb = 36f,
                    RequiredRp = 70_000_000.0,
                    RequiredStorageTb = 1100f,
                    UploadTelemetryGb = 30f,
                    VerificationSeconds = 360f
                },
                new MsrResearchNode
                {
                    Id = MsrResearchNodeId.StorageT4, Branch = MsrResearchBranch.Storage, TargetTier = 4,
                    Prerequisite = MsrResearchNodeId.StorageT3,
                    Title = "Tier 4 Flagship NVMe",
                    UnlocksSummary = "Enterprise SSD T4 (80 TB · 14.0 GB/s)",
                    AlloyHint = "Astroloy & Stellite",
                    DownloadDatasetGb = 160f,
                    RequiredRp = 800_000_000.0,
                    RequiredStorageTb = 3000f,
                    UploadTelemetryGb = 100f,
                    VerificationSeconds = 600f
                },

                // Branch 3: Spine Networking (25% compute cost, ~2 Storage Racks + compact Lab Upload!)
                new MsrResearchNode
                {
                    Id = MsrResearchNodeId.NetworkT2, Branch = MsrResearchBranch.Networking, TargetTier = 2,
                    Prerequisite = MsrResearchNodeId.None,
                    Title = "Tier 2 Spine Networking",
                    UnlocksSummary = "LAN T2 (14 Srv / 80 Gbps) · WAN T2 (5 Gbps / 20ms)",
                    AlloyHint = "Steel & Electrum",
                    DownloadDatasetGb = 9f,
                    RequiredRp = 7_000_000.0,
                    RequiredStorageTb = 280f,
                    UploadTelemetryGb = 8f,
                    VerificationSeconds = 180f
                },
                new MsrResearchNode
                {
                    Id = MsrResearchNodeId.NetworkT3, Branch = MsrResearchBranch.Networking, TargetTier = 3,
                    Prerequisite = MsrResearchNodeId.NetworkT2,
                    Title = "Tier 3 Optical Carrier Fabric",
                    UnlocksSummary = "LAN T3 (30 Srv / 250 Gbps) · WAN T3 (20 Gbps / 8ms)",
                    AlloyHint = "Invar, Constantan & Solder",
                    DownloadDatasetGb = 42f,
                    RequiredRp = 70_000_000.0,
                    RequiredStorageTb = 900f,
                    UploadTelemetryGb = 32f,
                    VerificationSeconds = 360f
                },
                new MsrResearchNode
                {
                    Id = MsrResearchNodeId.NetworkT4, Branch = MsrResearchBranch.Networking, TargetTier = 4,
                    Prerequisite = MsrResearchNodeId.NetworkT3,
                    Title = "Tier 4 Quantum-Sync Fabric",
                    UnlocksSummary = "LAN T4 (64 Srv / 800 Gbps) · WAN T4 (80 Gbps / 2ms)",
                    AlloyHint = "Astroloy, Stellite & Waspaloy",
                    DownloadDatasetGb = 180f,
                    RequiredRp = 800_000_000.0,
                    RequiredStorageTb = 2400f,
                    UploadTelemetryGb = 110f,
                    VerificationSeconds = 600f
                },
                new MsrResearchNode
                {
                    Id = MsrResearchNodeId.AutoDrs, Branch = MsrResearchBranch.Compute, TargetTier = 2,
                    IsSoftwareNode = true,
                    Prerequisite = MsrResearchNodeId.None,
                    Title = "MSR-VE Auto-DRS & Latency Scheduler",
                    UnlocksSummary = "Software: Auto-DRS rebalancing (15s cooldown) + latency-aware offer placement",
                    AlloyHint = "No Blueprints - Pure Hypervisor Firmware",
                    DownloadDatasetGb = 2.5f,
                    RequiredRp = 180_000.0,
                    RequiredStorageTb = 8.0f,
                    UploadTelemetryGb = 2.0f,
                    VerificationSeconds = 60f
                }
            };
        }

        public static void ResetAll()
        {
            ResetForNetworkSync();
            LastUnlockBanner = string.Empty;
            LastUnlockBannerExpireTime = 0f;
            ResearchRevision++;
            RefreshAllElectronicsPrinters();
        }

        internal static void ResetForNetworkSync()
        {
            for (int i = 0; i < Nodes.Length; i++)
            {
                MsrResearchNode n = Nodes[i];
                n.Phase = MsrResearchPhase.Idle;
                n.DownloadDoneGb = 0f;
                n.ProgressRp = 0.0;
                n.AccumulatedStorageTb = 0f;
                n.UploadDoneGb = 0f;
                n.VerificationDoneSec = 0f;
                n.Unlocked = false;
                n.LastTransferRateGBps = 0f;
                n.TransferBottleneck = string.Empty;
                n.IsStorageStalled = false;
                n.PhaseStatusNote = string.Empty;
            }
            ActiveNodeId = MsrResearchNodeId.None;
            RdEnabledGroups.Clear();
            GroupTelemetry.Clear();
            RdStorageUsedByGroup.Clear();
            TotalWorldRpPerSec = 0f;
            TotalWorldRdFreeStorageTb = 0f;
            TotalWorldRdStorageIoGBps = 0f;
            TotalWorldRdWanGBps = 0f;
            ContributingGroupCount = 0;
            ResearchRevision++;
        }

        public static int GetUnlockedBitmask()
        {
            int mask = 0;
            for (int i = 0; i < Nodes.Length && i < 31; i++)
                if (Nodes[i].Unlocked) mask |= (1 << i);
            return mask;
        }

        internal static void ApplyClientUnlockDiff(int prevMask, int newMask)
        {
            int gained = newMask & ~prevMask;
            if (gained == 0) return;
            for (int i = Nodes.Length - 1; i >= 0; i--)
            {
                if ((gained & (1 << i)) != 0)
                {
                    LastUnlockBanner = Nodes[i].IsSoftwareNode
                        ? $"LAB VERIFIED: {Nodes[i].Title} activated across all MSR-VE clusters!"
                        : $"LAB VERIFIED: {Nodes[i].Title} unlocked in all Electronics Printers!";
                    LastUnlockBannerExpireTime = Time.unscaledTime + 12f;
                    break;
                }
            }
        }

        internal static void RestoreBannerIfActive(string banner, float expireTime)
        {
            LastUnlockBanner = banner ?? string.Empty;
            LastUnlockBannerExpireTime = expireTime;
        }

        public static MsrResearchNode GetNode(MsrResearchNodeId id)
        {
            int idx = (int)id;
            return (idx >= 0 && idx < Nodes.Length) ? Nodes[idx] : null;
        }

        public static MsrResearchNode GetActiveNode() => GetNode(ActiveNodeId);

        public static bool IsUnlocked(MsrResearchNodeId id)
        {
            MsrResearchNode n = GetNode(id);
            return n != null && n.Unlocked;
        }

        public static bool CanStartNode(MsrResearchNodeId id, out string reason)
        {
            reason = string.Empty;
            MsrResearchNode n = GetNode(id);
            if (n == null)
            {
                reason = "Invalid research node";
                return false;
            }
            if (n.Unlocked || n.Phase == MsrResearchPhase.Unlocked)
            {
                reason = "Already unlocked";
                return false;
            }
            if (n.Phase == MsrResearchPhase.Verifying)
            {
                reason = "Currently verifying at Orbital Lab";
                return false;
            }
            if (n.Prerequisite != MsrResearchNodeId.None && !IsUnlocked(n.Prerequisite))
            {
                MsrResearchNode pre = GetNode(n.Prerequisite);
                reason = $"Requires {pre?.Title ?? n.Prerequisite.ToString()}";
                return false;
            }
            return true;
        }

        public static float GetTotalAccumulatedRdStorageTb()
        {
            float sum = 0f;
            for (int i = 0; i < Nodes.Length; i++)
                if (Nodes[i].HoldsSanData)
                    sum += Nodes[i].AccumulatedStorageTb;
            return sum;
        }

        public static float GetGroupRdStorageUsedTb(string groupName) => GetGroupRdStorageUsedTb(0L, groupName);

        public static float GetGroupRdStorageUsedTb(long scopeId, string groupName)
        {
            string scoped = MsrHypervisorEngine.MakeScopedGroupKey(scopeId, groupName);
            if (!string.IsNullOrEmpty(scoped) && RdStorageUsedByGroup.TryGetValue(scoped, out float v))
                return v;
            if (scopeId > 0L)
            {
                string legacy = MsrHypervisorEngine.MakeScopedGroupKey(0L, groupName);
                if (!string.IsNullOrEmpty(legacy) && RdStorageUsedByGroup.TryGetValue(legacy, out v))
                    return v;
            }
            return 0f;
        }

        public static bool TryGetGroupTelemetry(long scopeId, string groupName, out MsrGroupRdTelemetry tel)
        {
            string scoped = MsrHypervisorEngine.MakeScopedGroupKey(scopeId, groupName);
            if (!string.IsNullOrEmpty(scoped) && GroupTelemetry.TryGetValue(scoped, out tel))
                return true;
            if (scopeId > 0L)
            {
                string legacy = MsrHypervisorEngine.MakeScopedGroupKey(0L, groupName);
                if (!string.IsNullOrEmpty(legacy) && GroupTelemetry.TryGetValue(legacy, out tel))
                    return true;
            }
            tel = default;
            return false;
        }

        public static int CountVerifyingNodes()
        {
            int count = 0;
            for (int i = 0; i < Nodes.Length; i++)
                if (!Nodes[i].Unlocked && Nodes[i].Phase == MsrResearchPhase.Verifying)
                    count++;
            return count;
        }

        public static bool IsComponentUnlocked(MsrComponentKind kind, int tier)
        {
            if (tier <= 1 || kind == MsrComponentKind.FirewallModule || kind == MsrComponentKind.None)
                return true;

            switch (kind)
            {
                case MsrComponentKind.Cpu:
                case MsrComponentKind.Ram:
                case MsrComponentKind.Gpu:
                    if (tier == 2) return IsUnlocked(MsrResearchNodeId.ComputeT2);
                    if (tier == 3) return IsUnlocked(MsrResearchNodeId.ComputeT3);
                    return IsUnlocked(MsrResearchNodeId.ComputeT4);

                case MsrComponentKind.Drive:
                    if (tier == 2) return IsUnlocked(MsrResearchNodeId.StorageT2);
                    if (tier == 3) return IsUnlocked(MsrResearchNodeId.StorageT3);
                    return IsUnlocked(MsrResearchNodeId.StorageT4);

                case MsrComponentKind.LanModule:
                case MsrComponentKind.WanModule:
                    if (tier == 2) return IsUnlocked(MsrResearchNodeId.NetworkT2);
                    if (tier == 3) return IsUnlocked(MsrResearchNodeId.NetworkT3);
                    return IsUnlocked(MsrResearchNodeId.NetworkT4);

                default:
                    return true;
            }
        }

        public static int CountUnlockedNodes()
        {
            int c = 0;
            for (int i = 0; i < Nodes.Length; i++)
                if (Nodes[i].Unlocked) c++;
            return c;
        }

        public static int GetHighestUnlockedTier(MsrResearchBranch branch)
        {
            int highest = 1;
            for (int i = 0; i < Nodes.Length; i++)
                if (Nodes[i].Branch == branch && !Nodes[i].IsSoftwareNode && Nodes[i].Unlocked && Nodes[i].TargetTier > highest)
                    highest = Nodes[i].TargetTier;
            return highest;
        }

        public static bool IsGroupRdEnabled(string groupName) => IsGroupRdEnabled(0L, groupName);

        public static bool IsGroupRdEnabled(long scopeId, string groupName)
        {
            string scoped = MsrHypervisorEngine.MakeScopedGroupKey(scopeId, groupName);
            if (string.IsNullOrEmpty(scoped)) return false;
            if (RdEnabledGroups.Contains(scoped)) return true;
            if (scopeId > 0L)
            {
                string legacy = MsrHypervisorEngine.MakeScopedGroupKey(0L, groupName);
                if (!string.IsNullOrEmpty(legacy) && RdEnabledGroups.Contains(legacy))
                    return true;
            }
            return false;
        }

        public static void SetGroupRdEnabled(string groupName, bool enabled) => SetGroupRdEnabled(0L, groupName, enabled);

        public static void SetGroupRdEnabled(long scopeId, string groupName, bool enabled)
        {
            string clean = MsrServerGroups.SanitizeGroupName(groupName);
            if (string.IsNullOrEmpty(clean)) return;
            string scoped = MsrHypervisorEngine.MakeScopedGroupKey(scopeId, clean);
            string legacy = MsrHypervisorEngine.MakeScopedGroupKey(0L, clean);
            if (enabled)
            {
                RdEnabledGroups.Add(scoped);
            }
            else
            {
                RdEnabledGroups.Remove(scoped);
                if (scopeId > 0L && RdEnabledGroups.Remove(legacy))
                {
                    var otherScopes = MsrHypervisorEngine.CollectActiveNetworkScopeIdsWithGroup(scopeId, clean);
                    for (int i = 0; i < otherScopes.Count; i++)
                        RdEnabledGroups.Add(MsrHypervisorEngine.MakeScopedGroupKey(otherScopes[i], clean));
                }
            }
            ResearchRevision++;
        }

        public static void OnGroupRenamed(string oldName, string newName) => OnGroupRenamed(0L, oldName, newName);

        public static void OnGroupRenamed(long scopeId, string oldName, string newName)
        {
            string cleanOld = MsrServerGroups.SanitizeGroupName(oldName);
            string cleanNew = MsrServerGroups.SanitizeGroupName(newName);
            if (string.IsNullOrEmpty(cleanOld) || string.IsNullOrEmpty(cleanNew)) return;
            string oldScoped = MsrHypervisorEngine.MakeScopedGroupKey(scopeId, cleanOld);
            string newScoped = MsrHypervisorEngine.MakeScopedGroupKey(scopeId, cleanNew);
            bool changed = false;
            if (RdEnabledGroups.Remove(oldScoped))
            {
                RdEnabledGroups.Add(newScoped);
                changed = true;
            }
            string legacyOld = MsrHypervisorEngine.MakeScopedGroupKey(0L, cleanOld);
            if (scopeId > 0L && RdEnabledGroups.Remove(legacyOld))
            {
                RdEnabledGroups.Add(newScoped);
                var otherScopes = MsrHypervisorEngine.CollectActiveNetworkScopeIdsWithGroup(scopeId, cleanOld);
                for (int i = 0; i < otherScopes.Count; i++)
                    RdEnabledGroups.Add(MsrHypervisorEngine.MakeScopedGroupKey(otherScopes[i], cleanOld));
                changed = true;
            }
            if (changed) ResearchRevision++;
        }

        public static void OnGroupDeleted(string groupName) => OnGroupDeleted(0L, groupName);

        public static void OnGroupDeleted(long scopeId, string groupName)
        {
            string clean = MsrServerGroups.SanitizeGroupName(groupName);
            if (string.IsNullOrEmpty(clean)) return;
            bool changed = RdEnabledGroups.Remove(MsrHypervisorEngine.MakeScopedGroupKey(scopeId, clean));
            string legacy = MsrHypervisorEngine.MakeScopedGroupKey(0L, clean);
            if (scopeId > 0L && RdEnabledGroups.Remove(legacy))
            {
                var otherScopes = MsrHypervisorEngine.CollectActiveNetworkScopeIdsWithGroup(scopeId, clean);
                for (int i = 0; i < otherScopes.Count; i++)
                    RdEnabledGroups.Add(MsrHypervisorEngine.MakeScopedGroupKey(otherScopes[i], clean));
                changed = true;
            }
            if (changed) ResearchRevision++;
        }

        public static bool SelectActiveNode(MsrResearchNodeId id, out string feedback)
        {
            if (id == MsrResearchNodeId.None)
            {
                ActiveNodeId = MsrResearchNodeId.None;
                ResearchRevision++;
                feedback = "Paused active Research project (all progress & SAN data preserved).";
                return true;
            }

            if (!CanStartNode(id, out string reason))
            {
                feedback = reason;
                return false;
            }

            MsrResearchNode n = GetNode(id);
            if (n.Phase == MsrResearchPhase.Idle)
                n.Phase = MsrResearchPhase.Downloading;

            ActiveNodeId = id;
            ResearchRevision++;
            feedback = $"Active Research set to '{n.Title}' ({GetPhaseLabel(n.Phase)}).";
            return true;
        }

        public static bool CanCancelNode(MsrResearchNodeId id)
        {
            MsrResearchNode n = GetNode(id);
            if (n == null || n.Unlocked) return false;
            return n.Phase == MsrResearchPhase.Downloading
                || n.Phase == MsrResearchPhase.Computing
                || n.Phase == MsrResearchPhase.Uploading;
        }

        public static bool CancelResearchNode(MsrResearchNodeId id, out string feedback)
        {
            MsrResearchNode n = GetNode(id);
            if (n == null || !CanCancelNode(id))
            {
                feedback = "Research project is not currently in progress.";
                return false;
            }

            float freedTb = n.AccumulatedStorageTb;
            n.Phase = MsrResearchPhase.Idle;
            n.DownloadDoneGb = 0f;
            n.ProgressRp = 0.0;
            n.AccumulatedStorageTb = 0f;
            n.UploadDoneGb = 0f;
            n.VerificationDoneSec = 0f;
            n.LastTransferRateGBps = 0f;
            n.TransferBottleneck = string.Empty;
            n.IsStorageStalled = false;
            n.PhaseStatusNote = string.Empty;

            if (ActiveNodeId == n.Id)
                ActiveNodeId = MsrResearchNodeId.None;

            DistributeRdStorageToGroups();
            ResearchRevision++;
            feedback = freedTb > 0.05f
                ? $"Cancelled '{n.Title}' — all progress wiped and {MsrHardwareSpecs.FormatStorageTb(freedTb)} SAN freed."
                : $"Cancelled '{n.Title}' — all progress wiped.";
            return true;
        }

        public static void SetCreativeUnlockAll(bool unlockAll)
        {
            if (!WorldManager.IsCreative()) return;
            for (int i = 0; i < Nodes.Length; i++)
            {
                MsrResearchNode n = Nodes[i];
                n.Unlocked = unlockAll;
                n.Phase = unlockAll ? MsrResearchPhase.Unlocked : MsrResearchPhase.Idle;
                n.DownloadDoneGb = unlockAll ? n.DownloadDatasetGb : 0f;
                n.ProgressRp = unlockAll ? n.RequiredRp : 0.0;
                n.AccumulatedStorageTb = 0f;
                n.UploadDoneGb = unlockAll ? n.UploadTelemetryGb : 0f;
                n.VerificationDoneSec = unlockAll ? n.VerificationSeconds : 0f;
                n.IsStorageStalled = false;
                n.PhaseStatusNote = string.Empty;
            }
            ActiveNodeId = MsrResearchNodeId.None;
            LastUnlockBanner = unlockAll
                ? "Creative Mode: All Tier 2, Tier 3, and Tier 4 blueprints unlocked!"
                : "Creative Mode: Research reset to Tier 1 only.";
            LastUnlockBannerExpireTime = Time.unscaledTime + 6f;
            ResearchRevision++;
            RefreshAllElectronicsPrinters();
        }

        public static string GetPhaseLabel(MsrResearchPhase phase)
        {
            switch (phase)
            {
                case MsrResearchPhase.Downloading: return "1. DOWNLOADING";
                case MsrResearchPhase.Computing:   return "2. COMPUTING";
                case MsrResearchPhase.Uploading:   return "3. UPLOADING";
                case MsrResearchPhase.Verifying:   return "4. VERIFYING";
                case MsrResearchPhase.Unlocked:    return "UNLOCKED";
                default:                           return "IDLE";
            }
        }

        // =====================================================================
        // LIVE 4-PHASE R&D TICK INTERFACE (Called by MsrHypervisorEngine)
        // =====================================================================
        internal static void BeginTickTelemetry()
        {
            GroupTelemetry.Clear();
            TotalWorldRpPerSec = 0f;
            TotalWorldRdFreeStorageTb = 0f;
            TotalWorldRdStorageIoGBps = 0f;
            TotalWorldRdWanGBps = 0f;
            ContributingGroupCount = 0;
        }

        internal static void AddWorldRdWanGBps(float wanGBps)
        {
            if (wanGBps > 0f)
                TotalWorldRdWanGBps += wanGBps;
        }

        internal static void RecordGroupContribution(long scopeId, MsrGroupRdTelemetry tel)
        {
            if (string.IsNullOrEmpty(tel.GroupName)) return;
            string key = MsrHypervisorEngine.MakeScopedGroupKey(scopeId, tel.GroupName);
            if (string.IsNullOrEmpty(key)) return;
            if (GroupTelemetry.TryGetValue(key, out MsrGroupRdTelemetry prev))
            {
                tel.RpPerSec += prev.RpPerSec;
                tel.FreeCpuCores += prev.FreeCpuCores;
                tel.FreeRamGb += prev.FreeRamGb;
                tel.FreeGpuCores += prev.FreeGpuCores;
                tel.FreeGpuMhz += prev.FreeGpuMhz;
                tel.FreeStorageTb += prev.FreeStorageTb;
                tel.PhysicalStorageTb += prev.PhysicalStorageTb;
                tel.FreeStorageIoGbps += prev.FreeStorageIoGbps;
            }
            else if (tel.RdEnabled && (tel.RpPerSec > 0.01f || tel.FreeStorageTb > 0.01f))
            {
                ContributingGroupCount++;
            }
            GroupTelemetry[key] = tel;

            // Recompute world-wide R&D pool across all R&D-enabled groups
            float rpSum = 0f, tbSum = 0f, ioSum = 0f;
            foreach (var kv in GroupTelemetry)
            {
                if (!kv.Value.RdEnabled) continue;
                rpSum += kv.Value.RpPerSec;
                tbSum += kv.Value.FreeStorageTb;
                ioSum += kv.Value.FreeStorageIoGbps;
            }
            TotalWorldRpPerSec = rpSum;
            TotalWorldRdFreeStorageTb = tbSum;
            TotalWorldRdStorageIoGBps = ioSum;
        }

        /// <summary>
        /// Distributes accumulated R&amp;D SAN storage across all R&amp;D-enabled Groups proportionally
        /// to their available free Storage TB, and advances all 4 phases (including background Lab Verification!).
        /// </summary>
        internal static void AdvanceActiveResearch(float dt)
        {
            float speedMult = MsrConfig.ResearchSpeedMultiplier;

            // 1. Background Phase 4 (Orbital Lab Verification) runs independently for ANY verifying nodes!
            bool anyUnlockedNow = false;
            for (int i = 0; i < Nodes.Length; i++)
            {
                MsrResearchNode n = Nodes[i];
                if (n.Unlocked || n.Phase != MsrResearchPhase.Verifying) continue;

                n.VerificationDoneSec = Math.Min(n.VerificationSeconds, n.VerificationDoneSec + dt * speedMult);
                n.PhaseStatusNote = $"Orbital Lab peer-reviewing blueprints ({n.VerifyFraction * 100f:F0}%)";
                if (n.VerificationDoneSec >= n.VerificationSeconds - 0.01f)
                {
                    n.VerificationDoneSec = n.VerificationSeconds;
                    n.Phase = MsrResearchPhase.Unlocked;
                    n.Unlocked = true;
                    n.AccumulatedStorageTb = 0f;
                    n.IsStorageStalled = false;
                    n.PhaseStatusNote = n.IsSoftwareNode
                        ? "Certified & active across all MSR-VE clusters"
                        : "Certified & unlocked in Electronics Printer";
                    if (ActiveNodeId == n.Id) ActiveNodeId = MsrResearchNodeId.None;
                    LastUnlockBanner = n.IsSoftwareNode
                        ? $"LAB VERIFIED: {n.Title} activated across all MSR-VE clusters!"
                        : $"LAB VERIFIED: {n.Title} unlocked in all Electronics Printers!";
                    LastUnlockBannerExpireTime = Time.unscaledTime + 12f;
                    anyUnlockedNow = true;
                    Debug.Log($"[ModularServerRack] Research verified & unlocked: {n.Title}");
                }
            }
            if (anyUnlockedNow)
            {
                ResearchRevision++;
                RefreshAllElectronicsPrinters();
            }

            // 2. Allocate currently stored R&D SAN telemetry across R&D-enabled groups
            DistributeRdStorageToGroups();

            // 3. Advance the active local-datacenter Research node (Phase 1 -> 2 -> 3 -> handoff to Phase 4!)
            MsrResearchNode active = GetActiveNode();
            if (active == null || active.Unlocked) return;

            if (active.Phase == MsrResearchPhase.Idle)
                active.Phase = MsrResearchPhase.Downloading;

            float totalOtherRdTb = Math.Max(0f, GetTotalAccumulatedRdStorageTb() - active.AccumulatedStorageTb);
            float availTbForActive = Math.Max(0f, TotalWorldRdFreeStorageTb - totalOtherRdTb);

            if (active.Phase == MsrResearchPhase.Downloading)
            {
                // Phase 1: Download reference schematics & seed dataset (WAN -> R&D SAN)
                active.IsStorageStalled = false;
                if (TotalWorldRdWanGBps <= 0.001f)
                {
                    active.LastTransferRateGBps = 0f;
                    active.TransferBottleneck = "No online WAN Uplink on R&D network";
                    active.PhaseStatusNote = "Paused — install/power WAN Uplink on an R&D network";
                    return;
                }
                if (TotalWorldRdStorageIoGBps <= 0.001f || availTbForActive < 0.5f)
                {
                    active.LastTransferRateGBps = 0f;
                    active.IsStorageStalled = true;
                    active.TransferBottleneck = "Need free SAN Storage in R&D Group";
                    active.PhaseStatusNote = "Paused — add Storage Server to an R&D Group";
                    return;
                }

                float rate = Math.Min(TotalWorldRdWanGBps, TotalWorldRdStorageIoGBps) * speedMult;
                active.LastTransferRateGBps = rate;
                active.TransferBottleneck = TotalWorldRdWanGBps <= TotalWorldRdStorageIoGBps
                    ? $"WAN ({rate:F2} GB/s)"
                    : $"SAN Write ({rate:F2} GB/s)";
                active.DownloadDoneGb = Math.Min(active.DownloadDatasetGb, active.DownloadDoneGb + rate * dt);

                // Seed dataset occupies ~5% of total storage during ingest
                float seedTb = Math.Min(availTbForActive, active.RequiredStorageTb * 0.05f * active.DownloadFraction);
                if (seedTb > active.AccumulatedStorageTb) active.AccumulatedStorageTb = seedTb;

                active.PhaseStatusNote = $"Downloading schematics {active.DownloadFraction * 100f:F0}% via {active.TransferBottleneck}";
                if (active.DownloadDoneGb >= active.DownloadDatasetGb - 0.001f)
                {
                    active.DownloadDoneGb = active.DownloadDatasetGb;
                    active.Phase = MsrResearchPhase.Computing;
                    active.LastTransferRateGBps = 0f;
                    active.PhaseStatusNote = "Computing & writing simulation telemetry to SAN";
                    ResearchRevision++;
                }
            }
            else if (active.Phase == MsrResearchPhase.Computing)
            {
                // Phase 2: Compute RP & accumulate growing dataset on R&D SAN Storage (0% -> RequiredStorageTb!)
                float targetTbAtNow = active.RequiredStorageTb * Mathf.Max(0.05f, active.ComputeFraction);
                if (availTbForActive + 0.05f < targetTbAtNow && active.AccumulatedStorageTb >= availTbForActive - 0.05f)
                {
                    // SAN FULL! Stall cleanly until player adds more Storage Servers / SSDs to R&D Groups
                    active.IsStorageStalled = true;
                    active.PhaseStatusNote = $"SAN FULL (R&D): ({MsrHardwareSpecs.FormatStorageTb(active.AccumulatedStorageTb)} / {MsrHardwareSpecs.FormatStorageTb(active.RequiredStorageTb)} needed) — add Storage to R&D Group!";
                    return;
                }

                active.IsStorageStalled = false;
                if (TotalWorldRpPerSec <= 0.001f)
                {
                    active.PhaseStatusNote = "Waiting for free Compute headroom in an R&D-enabled Group";
                    return;
                }

                double gain = (double)TotalWorldRpPerSec * dt * speedMult;
                double nextRp = Math.Min(active.RequiredRp, active.ProgressRp + gain);
                float nextFraction = (float)Math.Min(1.0, nextRp / Math.Max(1.0, active.RequiredRp));
                float neededTb = active.RequiredStorageTb * Mathf.Max(0.05f, nextFraction);

                if (neededTb > availTbForActive + 0.05f)
                {
                    // Cap progress right at the exact SAN ceiling so player sees real filling up to 100% of their SAN!
                    float maxFrac = Mathf.Clamp01(availTbForActive / Math.Max(0.1f, active.RequiredStorageTb));
                    active.ProgressRp = Math.Max(active.ProgressRp, active.RequiredRp * maxFrac);
                    active.AccumulatedStorageTb = Math.Max(active.AccumulatedStorageTb, availTbForActive);
                    active.IsStorageStalled = true;
                    active.PhaseStatusNote = $"SAN FULL (R&D): ({MsrHardwareSpecs.FormatStorageTb(active.AccumulatedStorageTb)} / {MsrHardwareSpecs.FormatStorageTb(active.RequiredStorageTb)}) — add Storage Servers to continue!";
                    DistributeRdStorageToGroups();
                    return;
                }

                active.ProgressRp = nextRp;
                active.AccumulatedStorageTb = Math.Max(active.AccumulatedStorageTb, neededTb);
                active.PhaseStatusNote = $"Computing {active.ComputeFraction * 100f:F1}% · Dataset {MsrHardwareSpecs.FormatStorageTb(active.AccumulatedStorageTb)} / {MsrHardwareSpecs.FormatStorageTb(active.RequiredStorageTb)} on SAN";

                if (active.ProgressRp >= active.RequiredRp - 0.01)
                {
                    active.ProgressRp = active.RequiredRp;
                    active.AccumulatedStorageTb = active.RequiredStorageTb;
                    active.Phase = MsrResearchPhase.Uploading;
                    active.UploadDoneGb = 0f;
                    active.IsStorageStalled = false;
                    active.PhaseStatusNote = "Compute complete — uploading dataset to Orbital Lab";
                    ResearchRevision++;
                }
            }
            else if (active.Phase == MsrResearchPhase.Uploading)
            {
                // Phase 3: Upload final research telemetry (R&D SAN -> WAN to Orbital Lab)
                active.IsStorageStalled = false;
                if (TotalWorldRdWanGBps <= 0.001f)
                {
                    active.LastTransferRateGBps = 0f;
                    active.TransferBottleneck = "No online WAN Uplink on R&D network";
                    active.PhaseStatusNote = "Paused — power WAN Uplink to transmit to Orbital Lab";
                    return;
                }
                if (TotalWorldRdStorageIoGBps <= 0.001f)
                {
                    active.LastTransferRateGBps = 0f;
                    active.TransferBottleneck = "R&D SAN Offline";
                    active.PhaseStatusNote = "Paused — bring R&D Storage Server online to read dataset";
                    return;
                }

                float rate = Math.Min(TotalWorldRdWanGBps, TotalWorldRdStorageIoGBps) * speedMult;
                active.LastTransferRateGBps = rate;
                active.TransferBottleneck = TotalWorldRdWanGBps <= TotalWorldRdStorageIoGBps
                    ? $"WAN ({rate:F2} GB/s)"
                    : $"SAN Read ({rate:F2} GB/s)";
                active.UploadDoneGb = Math.Min(active.UploadTelemetryGb, active.UploadDoneGb + rate * dt);
                active.PhaseStatusNote = $"Uploading to Lab {active.UploadFraction * 100f:F0}% via {active.TransferBottleneck}";

                if (active.UploadDoneGb >= active.UploadTelemetryGb - 0.001f)
                {
                    // Upload finished! Purge local SAN telemetry & hand off to off-world Lab Verification!
                    active.UploadDoneGb = active.UploadTelemetryGb;
                    active.AccumulatedStorageTb = 0f;
                    active.LastTransferRateGBps = 0f;
                    active.Phase = MsrResearchPhase.Verifying;
                    active.VerificationDoneSec = 0f;
                    active.PhaseStatusNote = "Uploaded! Orbital Lab verifying blueprints (servers freed)";
                    // Free local R&D servers immediately so player can start the next branch right away!
                    ActiveNodeId = MsrResearchNodeId.None;
                    ResearchRevision++;
                }
            }

            DistributeRdStorageToGroups();
        }

        private static void DistributeRdStorageToGroups()
        {
            RdStorageUsedByGroup.Clear();
            float totalRdTb = GetTotalAccumulatedRdStorageTb();
            if (totalRdTb <= 0.01f) return;

            var keys = new List<string>(GroupTelemetry.Keys);
            float assignedTotal = 0f;
            float enabledPhysicalSum = 0f;
            int enabledCount = 0;

            for (int i = 0; i < keys.Count; i++)
            {
                string g = keys[i];
                MsrGroupRdTelemetry tel = GroupTelemetry[g];
                if (!tel.RdEnabled) continue;
                enabledCount++;
                enabledPhysicalSum += Math.Max(0f, tel.PhysicalStorageTb);

                if (TotalWorldRdFreeStorageTb > 0.01f && tel.FreeStorageTb > 0.01f)
                {
                    float share = totalRdTb * (tel.FreeStorageTb / TotalWorldRdFreeStorageTb);
                    float assigned = Math.Min(tel.FreeStorageTb, share);
                    RdStorageUsedByGroup[g] = assigned;
                    tel.ReservedRdStorageTb = assigned;
                    GroupTelemetry[g] = tel;
                    assignedTotal += assigned;
                }
            }

            // If customer growth under Thin Provisioning shrunk MaxRdSanTb below already-accumulated R&D data,
            // keep the existing R&D dataset accounted against physical SAN across participating R&D groups.
            float remaining = totalRdTb - assignedTotal;
            if (remaining > 0.01f && enabledCount > 0)
            {
                for (int i = 0; i < keys.Count; i++)
                {
                    string g = keys[i];
                    MsrGroupRdTelemetry tel = GroupTelemetry[g];
                    if (!tel.RdEnabled) continue;

                    float frac = enabledPhysicalSum > 0.01f
                        ? (Math.Max(0f, tel.PhysicalStorageTb) / enabledPhysicalSum)
                        : (1f / enabledCount);
                    float extra = remaining * frac;
                    float cur = RdStorageUsedByGroup.TryGetValue(g, out float c) ? c : 0f;
                    float next = cur + extra;
                    RdStorageUsedByGroup[g] = next;
                    tel.ReservedRdStorageTb = next;
                    GroupTelemetry[g] = tel;
                }
            }
        }

        public static void RefreshAllElectronicsPrinters()
        {
            try
            {
                ElectronicsPrinter[] printers = UnityEngine.Object.FindObjectsOfType<ElectronicsPrinter>();
                if (printers == null) return;
                for (int i = 0; i < printers.Length; i++)
                {
                    if (printers[i] == null || printers[i].IsBeingDestroyed) continue;
                    printers[i].NeedsValidate = true;
                    printers[i].RefreshDynamicThings();
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ModularServerRack] RefreshAllElectronicsPrinters warning: {ex.Message}");
            }
        }

        // =====================================================================
        // SERIALIZATION HELPERS (100% Backward Compatible with Earlier Saves!)
        // =====================================================================
        internal static void AppendSerializedLines(StringBuilder sb)
        {
            var inv = CultureInfo.InvariantCulture;
            sb.AppendLine($"RACT|{(int)ActiveNodeId}");
            for (int i = 0; i < Nodes.Length; i++)
            {
                MsrResearchNode n = Nodes[i];
                sb.AppendLine(string.Format(inv, "RNOD|{0}|{1:R}|{2}|{3}|{4:R}|{5:R}|{6:R}|{7:R}",
                    (int)n.Id, n.ProgressRp, n.Unlocked ? 1 : 0, (int)n.Phase,
                    n.DownloadDoneGb, n.AccumulatedStorageTb, n.UploadDoneGb, n.VerificationDoneSec));
            }
            foreach (string grp in RdEnabledGroups)
            {
                string esc = MsrHypervisorEngine.Esc(grp);
                sb.AppendLine($"RGRP|{esc}");
            }
        }

        internal static void AppendNetworkTelemetryLines(StringBuilder sb)
        {
            var inv = CultureInfo.InvariantCulture;
            sb.AppendLine(string.Format(inv, "RWLD|{0:R}|{1:R}|{2:R}|{3:R}|{4}",
                TotalWorldRpPerSec, TotalWorldRdFreeStorageTb, TotalWorldRdStorageIoGBps,
                TotalWorldRdWanGBps, ContributingGroupCount));

            for (int i = 0; i < Nodes.Length; i++)
            {
                MsrResearchNode n = Nodes[i];
                if (!n.Unlocked && n.Phase != MsrResearchPhase.Idle)
                {
                    sb.AppendLine(string.Format(inv, "RNTEL|{0}|{1:R}|{2}|{3}|{4}",
                        (int)n.Id, n.LastTransferRateGBps, MsrHypervisorEngine.Esc(n.TransferBottleneck),
                        n.IsStorageStalled ? 1 : 0, MsrHypervisorEngine.Esc(n.PhaseStatusNote)));
                }
            }

            foreach (var kv in GroupTelemetry)
            {
                MsrGroupRdTelemetry t = kv.Value;
                sb.AppendLine(string.Format(inv, "RGTEL|{0}|{1}|{2}|{3:R}|{4:R}|{5}|{6}|{7}|{8:R}|{9:R}|{10:R}|{11}|{12:R}",
                    MsrHypervisorEngine.Esc(kv.Key), MsrHypervisorEngine.Esc(t.GroupName), t.RdEnabled ? 1 : 0,
                    t.RpPerSec, t.Efficiency, t.FreeCpuCores, t.FreeRamGb, t.FreeGpuCores,
                    t.FreeStorageTb, t.FreeStorageIoGbps, t.ReservedRdStorageTb,
                    MsrHypervisorEngine.Esc(t.StatusNote), t.FreeGpuMhz));
            }
        }

        internal static void ImportNetworkTelemetryLine(string[] p)
        {
            if (p == null || p.Length < 2) return;
            var inv = CultureInfo.InvariantCulture;
            switch (p[0])
            {
                case "RWLD":
                    if (p.Length >= 6)
                    {
                        if (float.TryParse(p[1], NumberStyles.Float, inv, out float rp)) TotalWorldRpPerSec = rp;
                        if (float.TryParse(p[2], NumberStyles.Float, inv, out float stb)) TotalWorldRdFreeStorageTb = stb;
                        if (float.TryParse(p[3], NumberStyles.Float, inv, out float sio)) TotalWorldRdStorageIoGBps = sio;
                        if (float.TryParse(p[4], NumberStyles.Float, inv, out float wan)) TotalWorldRdWanGBps = wan;
                        if (int.TryParse(p[5], NumberStyles.Integer, inv, out int cnt)) ContributingGroupCount = cnt;
                    }
                    break;

                case "RNTEL":
                    if (p.Length >= 6 && int.TryParse(p[1], NumberStyles.Integer, inv, out int nid) && nid >= 0 && nid < Nodes.Length)
                    {
                        MsrResearchNode n = Nodes[nid];
                        if (float.TryParse(p[2], NumberStyles.Float, inv, out float rate)) n.LastTransferRateGBps = rate;
                        n.TransferBottleneck = MsrHypervisorEngine.Unesc(p[3]);
                        if (int.TryParse(p[4], NumberStyles.Integer, inv, out int stalled)) n.IsStorageStalled = stalled != 0;
                        n.PhaseStatusNote = MsrHypervisorEngine.Unesc(p[5]);
                    }
                    break;

                case "RGTEL":
                    if (p.Length >= 13)
                    {
                        string key = MsrHypervisorEngine.Unesc(p[1]);
                        if (string.IsNullOrEmpty(key)) break;
                        float.TryParse(p[4], NumberStyles.Float, inv, out float rp);
                        float.TryParse(p[5], NumberStyles.Float, inv, out float eff);
                        int.TryParse(p[6], NumberStyles.Integer, inv, out int fCpu);
                        int.TryParse(p[7], NumberStyles.Integer, inv, out int fRam);
                        float.TryParse(p[8], NumberStyles.Float, inv, out float fGpuRaw);
                        int fGpuCores = Math.Max(0, Mathf.RoundToInt(fGpuRaw));
                        float fGpuMhz = p.Length >= 14 && float.TryParse(p[13], NumberStyles.Float, inv, out float gm) ? gm : 0f;
                        float.TryParse(p[9], NumberStyles.Float, inv, out float fTb);
                        float.TryParse(p[10], NumberStyles.Float, inv, out float fIo);
                        float.TryParse(p[11], NumberStyles.Float, inv, out float rTb);
                        int.TryParse(p[3], NumberStyles.Integer, inv, out int rdEn);

                        GroupTelemetry[key] = new MsrGroupRdTelemetry
                        {
                            GroupName = MsrHypervisorEngine.Unesc(p[2]),
                            RdEnabled = rdEn != 0,
                            RpPerSec = rp,
                            Efficiency = eff,
                            FreeCpuCores = fCpu,
                            FreeRamGb = fRam,
                            FreeGpuCores = fGpuCores,
                            FreeGpuMhz = fGpuMhz,
                            FreeStorageTb = fTb,
                            FreeStorageIoGbps = fIo,
                            ReservedRdStorageTb = rTb,
                            StatusNote = MsrHypervisorEngine.Unesc(p[12])
                        };
                        if (rTb > 0.001f)
                            RdStorageUsedByGroup[key] = rTb;
                    }
                    break;
            }
        }

        internal static void ImportSerializedLine(string[] p)
        {
            if (p == null || p.Length < 2) return;
            var inv = CultureInfo.InvariantCulture;
            switch (p[0])
            {
                case "RACT":
                    if (int.TryParse(p[1], NumberStyles.Integer, inv, out int aid) && aid >= -1 && aid < Nodes.Length)
                        ActiveNodeId = (MsrResearchNodeId)aid;
                    break;

                case "RNOD":
                    if (p.Length >= 4 &&
                        int.TryParse(p[1], NumberStyles.Integer, inv, out int nid) &&
                        nid >= 0 && nid < Nodes.Length)
                    {
                        MsrResearchNode n = Nodes[nid];
                        if (double.TryParse(p[2], NumberStyles.Float, inv, out double prog))
                            n.ProgressRp = Math.Max(0.0, Math.Min(n.RequiredRp, prog));
                        if (int.TryParse(p[3], NumberStyles.Integer, inv, out int unl))
                            n.Unlocked = unl != 0;

                        if (p.Length >= 9)
                        {
                            if (int.TryParse(p[4], NumberStyles.Integer, inv, out int ph))
                                n.Phase = (MsrResearchPhase)Mathf.Clamp(ph, 0, 5);
                            if (float.TryParse(p[5], NumberStyles.Float, inv, out float dl))
                                n.DownloadDoneGb = Mathf.Clamp(dl, 0f, n.DownloadDatasetGb);
                            if (float.TryParse(p[6], NumberStyles.Float, inv, out float accTb))
                                n.AccumulatedStorageTb = Mathf.Clamp(accTb, 0f, n.RequiredStorageTb);
                            if (float.TryParse(p[7], NumberStyles.Float, inv, out float ul))
                                n.UploadDoneGb = Mathf.Clamp(ul, 0f, n.UploadTelemetryGb);
                            if (float.TryParse(p[8], NumberStyles.Float, inv, out float vf))
                                n.VerificationDoneSec = Mathf.Clamp(vf, 0f, n.VerificationSeconds);
                        }
                        else
                        {
                            // Upgrade smoothly from pre-4-phase saves
                            n.Phase = n.Unlocked ? MsrResearchPhase.Unlocked
                                    : n.ProgressRp > 0.5 ? MsrResearchPhase.Computing
                                    : MsrResearchPhase.Idle;
                            n.DownloadDoneGb = n.Phase >= MsrResearchPhase.Computing ? n.DownloadDatasetGb : 0f;
                            n.AccumulatedStorageTb = n.Phase == MsrResearchPhase.Computing ? n.RequiredStorageTb * n.ComputeFraction : 0f;
                        }

                        if (n.Unlocked)
                        {
                            n.Phase = MsrResearchPhase.Unlocked;
                            n.ProgressRp = n.RequiredRp;
                            n.AccumulatedStorageTb = 0f;
                        }
                    }
                    break;

                case "RGRP":
                {
                    string raw = p[1].Replace("%7C", "|").Replace("%25", "%");
                    if (MsrHypervisorEngine.TryParseScopedGroupKey(raw, out long rScope, out string rGrp))
                    {
                        string key = MsrHypervisorEngine.MakeScopedGroupKey(rScope, rGrp);
                        if (!string.IsNullOrEmpty(key))
                            RdEnabledGroups.Add(key);
                    }
                    break;
                }
            }
        }

        public static bool IsPrefabUnlocked(DynamicThing thing)
        {
            if (thing == null) return true;
            if (thing is MsrComponentItem comp)
                return IsComponentUnlocked(comp.Kind, comp.Tier);

            string pName = thing.PrefabName;
            if (string.IsNullOrEmpty(pName)) return true;

            if (pName == MsrPrefabNames.KitBladeChassis4U ||
                pName == MsrPrefabNames.KitBladeWorkbench ||
                pName == MsrPrefabNames.BladeStandard ||
                pName == MsrPrefabNames.BladeGpu)
            {
                return IsUnlocked(MsrResearchNodeId.ComputeT2);
            }

            if (pName == MsrPrefabNames.BladeHeavy)
                return IsUnlocked(MsrResearchNodeId.ComputeT3);

            return true;
        }

        public static string FormatRp(double rp)
        {
            if (rp >= 1_000_000_000.0) return $"{rp / 1_000_000_000.0:F2}B RP";
            if (rp >= 1_000_000.0) return $"{rp / 1_000_000.0:F2}M RP";
            if (rp >= 1_000.0) return $"{rp / 1_000.0:F1}k RP";
            return $"{rp:F0} RP";
        }
    }

    /// <summary>
    /// Live Electronics Printer recipe gate: hides unresearched T2/T3/T4 server component blueprints
    /// from the Printer's scroll dial, IC10 RecipeHash selection, AND the Search Recipe popup (InputPrefabs)
    /// until unlocked via Server R&amp;D.
    /// </summary>
    [HarmonyPatch(typeof(SimpleFabricatorBase), nameof(SimpleFabricatorBase.GetValidDynamicThings))]
    internal static class ResearchPrinterRecipeGatePatch
    {
        [HarmonyPostfix]
        private static void Postfix(SimpleFabricatorBase __instance, ref List<DynamicThing> list)
        {
            if (!(__instance is ElectronicsPrinter) || list == null || list.Count == 0)
                return;

            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (!MsrResearchEngine.IsPrefabUnlocked(list[i]))
                    list.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// Hides unresearched T2/T3/T4 blueprints completely from the Electronics Printer's Search Recipe popup
    /// (InputPrefabs.ShowInputPanel reads ElectronicsPrinter.DynamicThings directly rather than ValidDynamicThings).
    /// Creative Spawn Menu uses ShowInputPanelAllDynamicThings and is intentionally unaffected.
    /// </summary>
    [HarmonyPatch(typeof(InputPrefabs), nameof(InputPrefabs.GetAllDynamicThings))]
    internal static class ResearchInputPrefabsGatePatch
    {
        [HarmonyPostfix]
        private static void Postfix(ref List<DynamicThing> list)
        {
            if (!(InputPrefabs.Fabricator is ElectronicsPrinter) || list == null || list.Count == 0)
                return;

            for (int i = list.Count - 1; i >= 0; i--)
            {
                DynamicThing item = list[i];
                if (!MsrResearchEngine.IsPrefabUnlocked(item))
                {
                    if (item != null &&
                        InputPrefabs.PrefabReferences != null &&
                        InputPrefabs.PrefabReferences.TryGetValue(item.PrefabHash, out PrefabReference prefRef) &&
                        prefRef != null)
                    {
                        prefRef.SetVisible(false);
                    }
                    list.RemoveAt(i);
                }
            }
        }
    }
}
