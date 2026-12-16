using System;
using System.Collections.Generic;
using Assets.Scripts.Networks;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Pipes;
using ModularServerRack.UI;

namespace ModularServerRack.Simulation
{
    internal sealed class MsrDiscoverableFirewallInfo
    {
        public long FirewallRefId;
        public long ScopeId;
        public string NetworkId = string.Empty;
        public string DisplayName = string.Empty;
        public bool Online;
        public bool HasPin;
        public bool WirelessEnabled;
        public float WanBandwidthGbps;
        public MsrSecurityLevel SecurityLevel;
        public bool IsAlreadyPaired;
    }

    internal sealed class MsrLinkedSiteSnapshot
    {
        public long ScopeId;
        public string SiteName = string.Empty;
        public MsrSiteTunnelRecord Tunnel;
        public MsrTunnelStatus TunnelStatus;
        public string TunnelReason = string.Empty;
        public MsrNetworkSnapshot Snapshot;
        public bool IsUp => MsrSiteTunnelService.IsTunnelUp(TunnelStatus);
    }

    /// <summary>
    /// Evaluates and manages WAN/Management Control-Plane Firewall-to-Firewall tunnels across
    /// physically separate Data Cable networks (zero physical cable bridges, zero IC10 bus pollution).
    /// Enforces L1 &lt;-&gt; L1 encrypted tunneling, L2 &lt;-&gt; L2 Hardened Black-Box tunneling, L2 &lt;-&gt; L1
    /// security quarantine without downgrading local vaults, and automatic AuthEpoch revocation.
    /// </summary>
    internal static class MsrSiteTunnelService
    {
        public static MsrSiteTunnelRecord FindTunnelForFirewalls(long fwIdA, long fwIdB)
        {
            if (fwIdA == 0L || fwIdB == 0L || fwIdA == fwIdB) return null;
            for (int i = 0; i < MsrHypervisorContext.SiteTunnels.Count; i++)
            {
                MsrSiteTunnelRecord rec = MsrHypervisorContext.SiteTunnels[i];
                if (rec == null) continue;
                if ((rec.FirewallARefId == fwIdA && rec.FirewallBRefId == fwIdB) ||
                    (rec.FirewallARefId == fwIdB && rec.FirewallBRefId == fwIdA))
                {
                    return rec;
                }
            }
            return null;
        }

        public static MsrFirewallModuleItem FindActiveFirewall(long fwRefId)
        {
            if (fwRefId == 0L) return null;
            foreach (MsrFirewallModuleItem fw in MsrFirewallModuleItem.ActiveModules)
            {
                if (fw != null && !fw.IsBeingDestroyed && fw.ReferenceId == fwRefId)
                    return fw;
            }
            return null;
        }

        public static bool CanPairTunnel(
            MsrFirewallModuleItem localFw,
            bool localOnline,
            float localWanGbps,
            MsrFirewallModuleItem remoteFw,
            bool remoteOnline,
            float remoteWanGbps,
            string enteredNetworkId,
            string enteredPin,
            out string reason)
        {
            reason = string.Empty;
            if (localFw == null || !localOnline)
            {
                reason = "Local site requires an installed, online Primary Firewall Module.";
                return false;
            }
            if (!localFw.HasPin)
            {
                reason = "Set an Access PIN on your local Firewall before pairing multi-site tunnels.";
                return false;
            }
            if (localWanGbps < 0.99f)
            {
                reason = "Local site requires at least one online WAN Uplink (>= 1 Gbps).";
                return false;
            }

            if (remoteFw == null || !remoteOnline)
            {
                reason = "Remote Firewall is offline or unseated.";
                return false;
            }
            if (remoteFw.ReferenceId == localFw.ReferenceId)
            {
                reason = "Cannot pair a Firewall with itself.";
                return false;
            }
            MsrRack12U localRack = localFw.GetParentRack();
            MsrRack12U remoteRack = remoteFw.GetParentRack();
            if (localRack != null && remoteRack != null &&
                localRack.DataCableNetwork != null &&
                localRack.DataCableNetwork == remoteRack.DataCableNetwork)
            {
                reason = "Remote Firewall shares the same Data Cable network (no tunnel needed).";
                return false;
            }
            if (!remoteFw.HasPin)
            {
                reason = "Remote Firewall must have an Access PIN enabled before pairing.";
                return false;
            }
            if (remoteWanGbps < 0.99f)
            {
                reason = "Remote site requires an online WAN Uplink (>= 1 Gbps).";
                return false;
            }
            if (remoteFw.HideNetworkId &&
                !string.Equals(MsrFirewallModuleItem.SanitizeNetworkId(enteredNetworkId), remoteFw.MgmtNetworkId, StringComparison.OrdinalIgnoreCase))
            {
                reason = "Entered remote Network ID does not match stealth Firewall.";
                return false;
            }
            if (!remoteFw.VerifyPin(enteredPin))
            {
                reason = "Incorrect Access PIN for remote Firewall.";
                return false;
            }
            return true;
        }

        public static bool TryPairTunnel(
            MsrFirewallModuleItem localFw,
            bool localOnline,
            float localWanGbps,
            MsrFirewallModuleItem remoteFw,
            bool remoteOnline,
            float remoteWanGbps,
            string enteredNetworkId,
            string enteredPin,
            out string feedback)
        {
            if (!CanPairTunnel(localFw, localOnline, localWanGbps, remoteFw, remoteOnline, remoteWanGbps, enteredNetworkId, enteredPin, out string reason))
            {
                feedback = reason;
                return false;
            }

            long minId = localFw.ReferenceId < remoteFw.ReferenceId ? localFw.ReferenceId : remoteFw.ReferenceId;
            long maxId = localFw.ReferenceId < remoteFw.ReferenceId ? remoteFw.ReferenceId : localFw.ReferenceId;
            int minEpoch = localFw.ReferenceId < remoteFw.ReferenceId ? localFw.AuthEpoch : remoteFw.AuthEpoch;
            int maxEpoch = localFw.ReferenceId < remoteFw.ReferenceId ? remoteFw.AuthEpoch : localFw.AuthEpoch;

            MsrSiteTunnelRecord existing = FindTunnelForFirewalls(minId, maxId);
            if (existing != null)
            {
                existing.FirewallARefId = minId;
                existing.EpochA = minEpoch;
                existing.FirewallBRefId = maxId;
                existing.EpochB = maxEpoch;
            }
            else
            {
                MsrHypervisorContext.SiteTunnels.Add(new MsrSiteTunnelRecord
                {
                    FirewallARefId = minId,
                    EpochA = minEpoch,
                    FirewallBRefId = maxId,
                    EpochB = maxEpoch,
                    CreatedOrder = MsrHypervisorContext.NextTunnelCreatedOrder++
                });
            }

            MsrHypervisorContext.StateRevision++;
            feedback = $"Established tunnel with '{remoteFw.MgmtNetworkId}'.";
            return true;
        }

        public static bool UnlinkTunnel(long fwIdA, long fwIdB, out string feedback)
        {
            for (int i = MsrHypervisorContext.SiteTunnels.Count - 1; i >= 0; i--)
            {
                MsrSiteTunnelRecord rec = MsrHypervisorContext.SiteTunnels[i];
                if (rec == null) continue;
                if ((rec.FirewallARefId == fwIdA && rec.FirewallBRefId == fwIdB) ||
                    (rec.FirewallARefId == fwIdB && rec.FirewallBRefId == fwIdA))
                {
                    MsrHypervisorContext.SiteTunnels.RemoveAt(i);
                    MsrHypervisorContext.StateRevision++;
                    feedback = "Site tunnel unlinked.";
                    return true;
                }
            }
            feedback = "Tunnel not found.";
            return false;
        }

        public static void EvaluateTunnel(
            MsrSiteTunnelRecord rec,
            MsrFirewallModuleItem fwLocal,
            bool localOnline,
            MsrSecurityLevel localSec,
            bool localBridgedBroken,
            float localWanGbps,
            MsrFirewallModuleItem fwPeer,
            bool peerOnline,
            MsrSecurityLevel peerSec,
            bool peerBridgedBroken,
            float peerWanGbps,
            out MsrTunnelStatus status,
            out string note)
        {
            if (rec == null || fwLocal == null || fwPeer == null || !localOnline || !peerOnline || !fwLocal.HasPin || !fwPeer.HasPin)
            {
                status = MsrTunnelStatus.PausedFirewallOrWanDown;
                note = "Paused — Firewall offline or missing PIN";
                return;
            }

            bool localIsA = rec.FirewallARefId == fwLocal.ReferenceId;
            int expectedLocalEpoch = localIsA ? rec.EpochA : rec.EpochB;
            int expectedPeerEpoch = localIsA ? rec.EpochB : rec.EpochA;
            if (fwLocal.AuthEpoch != expectedLocalEpoch || fwPeer.AuthEpoch != expectedPeerEpoch)
            {
                status = MsrTunnelStatus.InvalidatedAuthEpoch;
                note = "Invalidated — Auth PIN/Token changed since pairing";
                return;
            }

            if (localWanGbps < 0.99f || peerWanGbps < 0.99f)
            {
                status = MsrTunnelStatus.PausedFirewallOrWanDown;
                note = "Paused — requires online WAN Uplink (>= 1 Gbps) on both sites";
                return;
            }

            bool localL2 = localSec == MsrSecurityLevel.HardenedBlackBox && !localBridgedBroken;
            bool peerL2 = peerSec == MsrSecurityLevel.HardenedBlackBox && !peerBridgedBroken;
            if (localL2 && peerL2)
            {
                status = MsrTunnelStatus.UpHardenedL2;
                note = "UP — Hardened L2 <-> L2 Enclave Tunnel (Black-Box Safe)";
                return;
            }
            if (!localL2 && !peerL2)
            {
                status = MsrTunnelStatus.UpEncryptedL1;
                note = "UP — Encrypted L1 <-> L1 WAN Tunnel";
                return;
            }

            status = MsrTunnelStatus.BlockedSecurityMismatch;
            note = localL2
                ? $"BLOCKED: Peer '{fwPeer.MgmtNetworkId}' has Wireless ON — disable Wireless for L2 tunnel"
                : $"BLOCKED: Local Wireless is ON while peer '{fwPeer.MgmtNetworkId}' requires Hardened L2";
        }

        public static bool FindTunnelBetweenBuckets(
            List<MsrNetworkBucket> allBuckets,
            long srcScopeId,
            long dstScopeId,
            out MsrNetworkBucket srcBucket,
            out MsrNetworkBucket dstBucket,
            out MsrSiteTunnelRecord record,
            out MsrTunnelStatus status,
            out string note)
        {
            srcBucket = null;
            dstBucket = null;
            record = null;
            status = MsrTunnelStatus.PausedFirewallOrWanDown;
            note = "Destination site offline";

            if (allBuckets == null || srcScopeId == 0L || dstScopeId == 0L || srcScopeId == dstScopeId)
                return false;

            for (int i = 0; i < allBuckets.Count; i++)
            {
                MsrNetworkBucket b = allBuckets[i];
                if (b.ScopeId == srcScopeId) srcBucket = b;
                else if (b.ScopeId == dstScopeId) dstBucket = b;
            }

            if (srcBucket == null || dstBucket == null)
            {
                note = "Tunnel site unreachable or offline";
                return false;
            }
            if (srcBucket.PrimaryFirewall == null || dstBucket.PrimaryFirewall == null)
            {
                note = "Missing Primary Firewall on paired site";
                return false;
            }

            record = FindTunnelForFirewalls(srcBucket.PrimaryFirewall.ReferenceId, dstBucket.PrimaryFirewall.ReferenceId);
            if (record == null)
            {
                note = "No Firewall tunnel paired between these sites";
                return false;
            }

            EvaluateTunnel(
                record,
                srcBucket.PrimaryFirewall, srcBucket.PrimaryFirewallOnline, srcBucket.SecurityLevel, srcBucket.IsBridgedAirGapBroken, srcBucket.TotalWanBandwidthGbps,
                dstBucket.PrimaryFirewall, dstBucket.PrimaryFirewallOnline, dstBucket.SecurityLevel, dstBucket.IsBridgedAirGapBroken, dstBucket.TotalWanBandwidthGbps,
                out status, out note);
            return true;
        }

        public static bool FindTunnelBetweenSnapshots(
            MsrNetworkSnapshot srcSnap,
            MsrNetworkSnapshot dstSnap,
            out MsrSiteTunnelRecord record,
            out MsrTunnelStatus status,
            out string note)
        {
            record = null;
            status = MsrTunnelStatus.PausedFirewallOrWanDown;
            note = "No Firewall tunnel paired";

            if (srcSnap?.PrimaryFirewall == null || dstSnap?.PrimaryFirewall == null)
                return false;

            record = FindTunnelForFirewalls(srcSnap.PrimaryFirewall.ReferenceId, dstSnap.PrimaryFirewall.ReferenceId);
            if (record == null) return false;

            EvaluateTunnel(
                record,
                srcSnap.PrimaryFirewall, srcSnap.PrimaryFirewallRackOnline, srcSnap.SecurityLevel, srcSnap.IsBridgedAirGapBroken, srcSnap.TotalWanBandwidthGbps,
                dstSnap.PrimaryFirewall, dstSnap.PrimaryFirewallRackOnline, dstSnap.SecurityLevel, dstSnap.IsBridgedAirGapBroken, dstSnap.TotalWanBandwidthGbps,
                out status, out note);
            return true;
        }

        public static bool IsTunnelUp(MsrTunnelStatus status) =>
            status == MsrTunnelStatus.UpEncryptedL1 || status == MsrTunnelStatus.UpHardenedL2;

        public static bool IsScopeReachableViaUpTunnel(long localFwRefId, long targetScopeId)
        {
            if (localFwRefId == 0L || targetScopeId == 0L) return false;
            MsrFirewallModuleItem localFw = FindActiveFirewall(localFwRefId);
            if (localFw == null || !localFw.IsSeatedInOnlineRack(out MsrRack12U localRack)) return false;

            for (int i = 0; i < MsrHypervisorContext.SiteTunnels.Count; i++)
            {
                MsrSiteTunnelRecord rec = MsrHypervisorContext.SiteTunnels[i];
                if (rec == null || !rec.Involves(localFwRefId)) continue;
                long peerFwId = rec.GetPeerRefId(localFwRefId);
                MsrFirewallModuleItem peerFw = FindActiveFirewall(peerFwId);
                if (peerFw == null || !peerFw.IsSeatedInOnlineRack(out MsrRack12U peerRack)) continue;

                long peerScope = MsrHypervisorContext.GetNetworkScopeId(peerRack.DataCableNetwork, peerRack);
                if (peerScope != targetScopeId) continue;

                MsrNetworkSnapshot localSnap = MsrNetworkSnapshot.CaptureFromCableNetwork(localRack.DataCableNetwork);
                MsrNetworkSnapshot peerSnap = MsrNetworkSnapshot.CaptureFromCableNetwork(peerRack.DataCableNetwork);
                EvaluateTunnel(
                    rec,
                    localSnap.PrimaryFirewall, localSnap.PrimaryFirewallRackOnline, localSnap.SecurityLevel, localSnap.IsBridgedAirGapBroken, localSnap.TotalWanBandwidthGbps,
                    peerSnap.PrimaryFirewall, peerSnap.PrimaryFirewallRackOnline, peerSnap.SecurityLevel, peerSnap.IsBridgedAirGapBroken, peerSnap.TotalWanBandwidthGbps,
                    out MsrTunnelStatus st, out _);
                return IsTunnelUp(st);
            }
            return false;
        }

        private static readonly List<string> _scratchScopeClusters = new List<string>(16);

        private static void CollectClusterNamesForScope(long scopeId, List<string> outNames)
        {
            outNames.Clear();
            if (scopeId == 0L) return;
            foreach (var kv in MsrHypervisorContext.ClusterConfigs)
            {
                if (MsrHypervisorContext.TryParseScopedGroupKey(kv.Key, out long cfgScope, out string clusterName) &&
                    cfgScope == scopeId &&
                    !string.IsNullOrEmpty(clusterName))
                {
                    outNames.Add(clusterName);
                }
            }
        }

        public static MsrNetworkSnapshot CaptureSnapshotForScope(long targetScopeId)
        {
            if (targetScopeId == 0L) return null;
            foreach (MsrRack12U r in MsrRack12U.ActiveRacks)
            {
                if (r == null || r.IsBeingDestroyed) continue;
                long scope = MsrHypervisorContext.GetNetworkScopeId(r.DataCableNetwork, r);
                if (scope != targetScopeId) continue;

                CollectClusterNamesForScope(targetScopeId, _scratchScopeClusters);
                return r.DataCableNetwork != null
                    ? MsrNetworkSnapshot.CaptureFromCableNetwork(r.DataCableNetwork, r.DisplayName, _scratchScopeClusters)
                    : MsrNetworkSnapshot.CaptureSingleRack(r, _scratchScopeClusters);
            }
            return null;
        }

        public static void CollectDiscoverableRemoteFirewalls(
            MsrNetworkSnapshot localSnap, List<MsrDiscoverableFirewallInfo> outList)
        {
            if (outList == null) return;
            outList.Clear();

            CableNetwork localNet = localSnap != null ? localSnap.SourceCableNetwork : null;
            long localScope = localSnap != null ? localSnap.ScopeId : 0L;
            long localPrimaryFwId = localSnap?.PrimaryFirewall != null ? localSnap.PrimaryFirewall.ReferenceId : 0L;

            foreach (MsrFirewallModuleItem fw in MsrFirewallModuleItem.ActiveModules)
            {
                if (fw == null || fw.IsBeingDestroyed || fw.HideNetworkId) continue;
                MsrRack12U fwRack = fw.GetParentRack();
                if (fwRack == null || fwRack.IsBeingDestroyed) continue;
                if (localNet != null && fwRack.DataCableNetwork == localNet) continue;

                long peerScope = MsrHypervisorContext.GetNetworkScopeId(fwRack.DataCableNetwork, fwRack);
                if (peerScope == 0L || peerScope == localScope) continue;

                MsrNetworkSnapshot peerSnap = fwRack.DataCableNetwork != null
                    ? MsrNetworkSnapshot.CaptureFromCableNetwork(fwRack.DataCableNetwork, fw.MgmtNetworkId)
                    : MsrNetworkSnapshot.CaptureSingleRack(fwRack);

                // Only list the primary Firewall of each remote Data Cable network cleanly
                if (peerSnap.PrimaryFirewall != null && peerSnap.PrimaryFirewall.ReferenceId != fw.ReferenceId)
                    continue;

                outList.Add(new MsrDiscoverableFirewallInfo
                {
                    FirewallRefId = fw.ReferenceId,
                    ScopeId = peerSnap.ScopeId,
                    NetworkId = string.IsNullOrWhiteSpace(fw.MgmtNetworkId) ? MsrFirewallModuleItem.DefaultNetworkId : fw.MgmtNetworkId,
                    DisplayName = fw.DisplayName,
                    Online = fw.IsSeatedInOnlineRack(out _),
                    HasPin = fw.HasPin,
                    WirelessEnabled = fw.WirelessEnabled,
                    WanBandwidthGbps = peerSnap.TotalWanBandwidthGbps,
                    SecurityLevel = peerSnap.SecurityLevel,
                    IsAlreadyPaired = localPrimaryFwId != 0L && FindTunnelForFirewalls(localPrimaryFwId, fw.ReferenceId) != null
                });
            }

            outList.Sort((a, b) =>
            {
                int cmp = string.Compare(a.NetworkId, b.NetworkId, StringComparison.OrdinalIgnoreCase);
                return cmp != 0 ? cmp : a.FirewallRefId.CompareTo(b.FirewallRefId);
            });
        }

        public static void CaptureLinkedSites(MsrNetworkSnapshot localSnap, List<MsrLinkedSiteSnapshot> outList)
        {
            if (outList == null) return;
            outList.Clear();
            if (localSnap?.PrimaryFirewall == null) return;

            long localFwId = localSnap.PrimaryFirewall.ReferenceId;
            CableNetwork localNet = localSnap.SourceCableNetwork;

            for (int i = 0; i < MsrHypervisorContext.SiteTunnels.Count; i++)
            {
                MsrSiteTunnelRecord rec = MsrHypervisorContext.SiteTunnels[i];
                if (rec == null || !rec.Involves(localFwId)) continue;

                long peerFwId = rec.GetPeerRefId(localFwId);
                MsrFirewallModuleItem peerFw = FindActiveFirewall(peerFwId);
                MsrRack12U peerRack = peerFw != null ? peerFw.GetParentRack() : null;
                if (peerFw == null || peerRack == null || peerRack.IsBeingDestroyed)
                {
                    outList.Add(new MsrLinkedSiteSnapshot
                    {
                        ScopeId = 0L,
                        SiteName = $"OFFLINE-FW-{peerFwId}",
                        Tunnel = rec,
                        TunnelStatus = MsrTunnelStatus.PausedFirewallOrWanDown,
                        TunnelReason = "Remote Firewall offline or removed",
                        Snapshot = null
                    });
                    continue;
                }

                if (localNet != null && peerRack.DataCableNetwork == localNet)
                    continue;

                long peerScope = MsrHypervisorContext.GetNetworkScopeId(peerRack.DataCableNetwork, peerRack);
                bool dupScope = peerScope != 0L && peerScope == localSnap.ScopeId;
                if (!dupScope)
                {
                    for (int k = 0; k < outList.Count; k++)
                    {
                        if (outList[k].ScopeId == peerScope) { dupScope = true; break; }
                    }
                }
                if (dupScope) continue;

                CollectClusterNamesForScope(peerScope, _scratchScopeClusters);
                MsrNetworkSnapshot peerSnap = peerRack.DataCableNetwork != null
                    ? MsrNetworkSnapshot.CaptureFromCableNetwork(peerRack.DataCableNetwork, peerFw.MgmtNetworkId, _scratchScopeClusters)
                    : MsrNetworkSnapshot.CaptureSingleRack(peerRack, _scratchScopeClusters);

                EvaluateTunnel(
                    rec,
                    localSnap.PrimaryFirewall, localSnap.PrimaryFirewallRackOnline, localSnap.SecurityLevel, localSnap.IsBridgedAirGapBroken, localSnap.TotalWanBandwidthGbps,
                    peerSnap.PrimaryFirewall, peerSnap.PrimaryFirewallRackOnline, peerSnap.SecurityLevel, peerSnap.IsBridgedAirGapBroken, peerSnap.TotalWanBandwidthGbps,
                    out MsrTunnelStatus st, out string note);

                outList.Add(new MsrLinkedSiteSnapshot
                {
                    ScopeId = peerSnap.ScopeId,
                    SiteName = peerSnap.NetworkName,
                    Tunnel = rec,
                    TunnelStatus = st,
                    TunnelReason = note,
                    Snapshot = peerSnap
                });
            }

            outList.Sort((a, b) =>
            {
                int ordA = a.Tunnel != null ? a.Tunnel.CreatedOrder : int.MaxValue;
                int ordB = b.Tunnel != null ? b.Tunnel.CreatedOrder : int.MaxValue;
                int cmp = ordA.CompareTo(ordB);
                return cmp != 0 ? cmp : string.Compare(a.SiteName, b.SiteName, StringComparison.OrdinalIgnoreCase);
            });
        }
    }
}
