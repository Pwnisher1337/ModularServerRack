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

        public static IMsrFirewallEndpoint FindActiveEndpoint(long fwRefId)
        {
            return MsrFirewallEndpoints.FindActive(fwRefId);
        }

        private static readonly List<long> _scratchSiteFwIdsA = new List<long>(8);
        private static readonly List<long> _scratchSiteFwIdsB = new List<long>(8);

        public static void ComputeSiteFirewallLimits(MsrNetworkSnapshot snap, out int maxVlans, out int maxTunnels)
        {
            maxVlans = MsrSiteNetworkConfig.MaxVlansPerSite;
            maxTunnels = 0;
            if (snap == null) return;

            if (snap.LiveEnterpriseFabric != null && snap.LiveEnterpriseFabric.Firewall.OnlineSharedFirewalls > 0)
            {
                maxVlans = Math.Min(MsrSiteNetworkConfig.MaxVlansPerSite, Math.Max(1, snap.LiveEnterpriseFabric.Firewall.SharedMaxVlans));
                maxTunnels = Math.Max(1, snap.LiveEnterpriseFabric.Firewall.SharedMaxTunnels);
                return;
            }

            int sumVlans = 0;
            int sumTunnels = 0;
            bool anyOnlineShared = false;
            for (int i = 0; i < snap.InstalledFirewallAppliances.Count; i++)
            {
                MsrFirewallAppliance app = snap.InstalledFirewallAppliances[i];
                if (app == null || app.IsBeingDestroyed || app.IsDedicated || !app.IsFirewallOnline(out _)) continue;
                MsrUnitCapacity cap = MsrHardwareSpecs.ComputeUnitCapacity(app);
                if (cap.FirewallCount > 0)
                {
                    anyOnlineShared = true;
                    sumVlans += cap.FirewallMaxVlans;
                    sumTunnels += cap.FirewallMaxTunnels;
                }
            }
            for (int i = 0; i < snap.InstalledFirewalls.Count; i++)
            {
                MsrFirewallModuleItem fw = snap.InstalledFirewalls[i];
                if (fw == null || fw.IsBeingDestroyed || !fw.IsFirewallOnline(out _)) continue;
                anyOnlineShared = true;
                MsrFirewallSpec sp = MsrHardwareSpecs.GetFirewall(fw.Tier);
                sumVlans += sp.MaxVlans;
                sumTunnels += sp.MaxTunnels;
            }

            if (anyOnlineShared)
            {
                maxVlans = Math.Min(MsrSiteNetworkConfig.MaxVlansPerSite, Math.Max(1, sumVlans));
                maxTunnels = Math.Max(1, sumTunnels);
            }
        }

        private static void CollectSharedFirewallIds(MsrNetworkSnapshot snap, List<long> outIds)
        {
            outIds.Clear();
            if (snap == null) return;
            for (int i = 0; i < snap.InstalledFirewallAppliances.Count; i++)
            {
                MsrFirewallAppliance app = snap.InstalledFirewallAppliances[i];
                if (app != null && !app.IsBeingDestroyed && !app.IsDedicated && !outIds.Contains(app.ReferenceId))
                    outIds.Add(app.ReferenceId);
            }
            for (int i = 0; i < snap.InstalledFirewalls.Count; i++)
            {
                MsrFirewallModuleItem fw = snap.InstalledFirewalls[i];
                if (fw != null && !fw.IsBeingDestroyed && !outIds.Contains(fw.ReferenceId))
                    outIds.Add(fw.ReferenceId);
            }
            IMsrFirewallEndpoint prim = snap.PrimaryFirewallEndpoint ?? snap.PrimaryFirewall;
            if (prim != null && !prim.IsDedicatedEnclave && !outIds.Contains(prim.FirewallRefId))
                outIds.Add(prim.FirewallRefId);
        }

        private static void CollectSharedFirewallIds(MsrNetworkBucket bucket, List<long> outIds)
        {
            outIds.Clear();
            if (bucket == null) return;
            var fws = bucket.Fabric.Firewalls;
            int cnt = bucket.Fabric.FirewallCount;
            for (int i = 0; i < cnt; i++)
            {
                if (!fws[i].IsDedicated && fws[i].UnitRefId != 0L && !outIds.Contains(fws[i].UnitRefId))
                    outIds.Add(fws[i].UnitRefId);
            }
            IMsrFirewallEndpoint prim = bucket.PrimaryFirewallEndpoint ?? bucket.PrimaryFirewall;
            if (prim != null && !prim.IsDedicatedEnclave && !outIds.Contains(prim.FirewallRefId))
                outIds.Add(prim.FirewallRefId);
        }

        private static MsrSiteTunnelRecord FindTunnelBetweenEndpointSets(
            List<long> idsA, List<long> idsB, out long matchedA, out long matchedB)
        {
            matchedA = 0L;
            matchedB = 0L;
            if (idsA == null || idsB == null || idsA.Count == 0 || idsB.Count == 0) return null;
            for (int i = 0; i < MsrHypervisorContext.SiteTunnels.Count; i++)
            {
                MsrSiteTunnelRecord rec = MsrHypervisorContext.SiteTunnels[i];
                if (rec == null) continue;
                if (idsA.Contains(rec.FirewallARefId) && idsB.Contains(rec.FirewallBRefId))
                {
                    matchedA = rec.FirewallARefId;
                    matchedB = rec.FirewallBRefId;
                    return rec;
                }
                if (idsA.Contains(rec.FirewallBRefId) && idsB.Contains(rec.FirewallARefId))
                {
                    matchedA = rec.FirewallBRefId;
                    matchedB = rec.FirewallARefId;
                    return rec;
                }
            }
            return null;
        }

        public static int CountSiteTunnels(MsrNetworkSnapshot snap, List<long> excludePeerFwIds = null)
        {
            if (snap == null) return 0;
            CollectSharedFirewallIds(snap, _scratchSiteFwIdsA);
            if (_scratchSiteFwIdsA.Count == 0) return 0;
            int count = 0;
            for (int i = 0; i < MsrHypervisorContext.SiteTunnels.Count; i++)
            {
                MsrSiteTunnelRecord rec = MsrHypervisorContext.SiteTunnels[i];
                if (rec == null) continue;
                long peerId = 0L;
                if (_scratchSiteFwIdsA.Contains(rec.FirewallARefId)) peerId = rec.FirewallBRefId;
                else if (_scratchSiteFwIdsA.Contains(rec.FirewallBRefId)) peerId = rec.FirewallARefId;
                else continue;
                if (excludePeerFwIds != null && excludePeerFwIds.Contains(peerId))
                    continue;
                count++;
            }
            return count;
        }

        public static bool CanPairTunnel(
            IMsrFirewallEndpoint localFw,
            bool localOnline,
            float localWanGbps,
            IMsrFirewallEndpoint remoteFw,
            bool remoteOnline,
            float remoteWanGbps,
            string enteredNetworkId,
            string enteredPin,
            out string reason)
        {
            return CanPairTunnel(
                localFw, localOnline, localWanGbps, remoteFw, remoteOnline, remoteWanGbps,
                enteredNetworkId, enteredPin, localSnap: null, remoteSnap: null, out reason);
        }

        public static bool CanPairTunnel(
            IMsrFirewallEndpoint localFw,
            bool localOnline,
            float localWanGbps,
            IMsrFirewallEndpoint remoteFw,
            bool remoteOnline,
            float remoteWanGbps,
            string enteredNetworkId,
            string enteredPin,
            MsrNetworkSnapshot localSnap,
            MsrNetworkSnapshot remoteSnap,
            out string reason)
        {
            reason = string.Empty;
            if (localFw == null || !localOnline)
            {
                reason = "Local site requires an installed, online Shared Firewall.";
                return false;
            }
            if (localFw.IsDedicatedEnclave)
            {
                reason = "Dedicated Customer Enclave Firewalls cannot terminate site-wide WAN tunnels (use a Shared Firewall).";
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
            if (remoteFw.IsDedicatedEnclave)
            {
                reason = "Remote Firewall is a Dedicated Customer Enclave (select a Shared Firewall).";
                return false;
            }
            if (remoteFw.FirewallRefId == localFw.FirewallRefId)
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

            // Enforce Shared Firewall Max Tunnels limit on both endpoints when creating a new tunnel
            if (FindTunnelForFirewalls(localFw.FirewallRefId, remoteFw.FirewallRefId) == null)
            {
                MsrNetworkSnapshot effLocal = localSnap ?? (localRack != null
                    ? (localRack.DataCableNetwork != null
                        ? MsrNetworkSnapshot.CaptureFromCableNetwork(localRack.DataCableNetwork)
                        : MsrNetworkSnapshot.CaptureSingleRack(localRack))
                    : null);
                MsrNetworkSnapshot effRemote = remoteSnap ?? (remoteRack != null
                    ? (remoteRack.DataCableNetwork != null
                        ? MsrNetworkSnapshot.CaptureFromCableNetwork(remoteRack.DataCableNetwork)
                        : MsrNetworkSnapshot.CaptureSingleRack(remoteRack))
                    : null);

                if (effLocal != null)
                {
                    CollectSharedFirewallIds(effRemote, _scratchSiteFwIdsB);
                    bool alreadySitePaired = effRemote != null &&
                        FindTunnelBetweenEndpointSets(
                            CopyIds(effLocal), _scratchSiteFwIdsB, out _, out _) != null;
                    if (!alreadySitePaired)
                    {
                        ComputeSiteFirewallLimits(effLocal, out _, out int localMaxTunnels);
                        int localActiveTunnels = CountSiteTunnels(effLocal);
                        if (localMaxTunnels > 0 && localActiveTunnels >= localMaxTunnels)
                        {
                            reason = $"Local Shared Firewall reached max {localMaxTunnels} tunnel(s) — upgrade Firewall tier or add a Shared HA Firewall.";
                            return false;
                        }
                    }
                }
                if (effRemote != null)
                {
                    CollectSharedFirewallIds(effLocal, _scratchSiteFwIdsB);
                    bool alreadySitePaired = effLocal != null &&
                        FindTunnelBetweenEndpointSets(
                            CopyIds(effRemote), _scratchSiteFwIdsB, out _, out _) != null;
                    if (!alreadySitePaired)
                    {
                        ComputeSiteFirewallLimits(effRemote, out _, out int remoteMaxTunnels);
                        int remoteActiveTunnels = CountSiteTunnels(effRemote);
                        if (remoteMaxTunnels > 0 && remoteActiveTunnels >= remoteMaxTunnels)
                        {
                            reason = $"Remote Shared Firewall reached max {remoteMaxTunnels} tunnel(s) — upgrade remote Firewall tier or add a Shared HA Firewall.";
                            return false;
                        }
                    }
                }
            }

            return true;
        }

        private static List<long> CopyIds(MsrNetworkSnapshot snap)
        {
            var list = new List<long>(4);
            CollectSharedFirewallIds(snap, list);
            return list;
        }

        public static bool TryPairTunnel(
            IMsrFirewallEndpoint localFw,
            bool localOnline,
            float localWanGbps,
            IMsrFirewallEndpoint remoteFw,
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

            long minId = localFw.FirewallRefId < remoteFw.FirewallRefId ? localFw.FirewallRefId : remoteFw.FirewallRefId;
            long maxId = localFw.FirewallRefId < remoteFw.FirewallRefId ? remoteFw.FirewallRefId : localFw.FirewallRefId;
            int minEpoch = localFw.FirewallRefId < remoteFw.FirewallRefId ? localFw.AuthEpoch : remoteFw.AuthEpoch;
            int maxEpoch = localFw.FirewallRefId < remoteFw.FirewallRefId ? remoteFw.AuthEpoch : localFw.AuthEpoch;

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
            IMsrFirewallEndpoint fwLocal,
            bool localOnline,
            MsrSecurityLevel localSec,
            bool localBridgedBroken,
            float localWanGbps,
            IMsrFirewallEndpoint fwPeer,
            bool peerOnline,
            MsrSecurityLevel peerSec,
            bool peerBridgedBroken,
            float peerWanGbps,
            out MsrTunnelStatus status,
            out string note,
            long recordedLocalFwId = 0L,
            long recordedPeerFwId = 0L)
        {
            if (rec == null || fwLocal == null || fwPeer == null || !localOnline || !peerOnline || !fwLocal.HasPin || !fwPeer.HasPin ||
                fwLocal.IsDedicatedEnclave || fwPeer.IsDedicatedEnclave)
            {
                status = MsrTunnelStatus.PausedFirewallOrWanDown;
                note = "Paused — Shared Firewall offline or missing PIN";
                return;
            }

            long checkLocalId = recordedLocalFwId != 0L ? recordedLocalFwId : fwLocal.FirewallRefId;
            long checkPeerId = recordedPeerFwId != 0L ? recordedPeerFwId : fwPeer.FirewallRefId;
            bool localIsA = rec.FirewallARefId == checkLocalId;
            int expectedLocalEpoch = localIsA ? rec.EpochA : rec.EpochB;
            int expectedPeerEpoch = localIsA ? rec.EpochB : rec.EpochA;

            IMsrFirewallEndpoint epochLocalEp = (checkLocalId != fwLocal.FirewallRefId ? FindActiveEndpoint(checkLocalId) : null) ?? fwLocal;
            IMsrFirewallEndpoint epochPeerEp = (checkPeerId != fwPeer.FirewallRefId ? FindActiveEndpoint(checkPeerId) : null) ?? fwPeer;
            if (epochLocalEp.AuthEpoch != expectedLocalEpoch || epochPeerEp.AuthEpoch != expectedPeerEpoch)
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
            IMsrFirewallEndpoint srcFw = srcBucket.PrimaryFirewallEndpoint ?? srcBucket.PrimaryFirewall;
            IMsrFirewallEndpoint dstFw = dstBucket.PrimaryFirewallEndpoint ?? dstBucket.PrimaryFirewall;
            if (srcFw == null || dstFw == null)
            {
                note = "Missing Primary Firewall on paired site";
                return false;
            }

            CollectSharedFirewallIds(srcBucket, _scratchSiteFwIdsA);
            CollectSharedFirewallIds(dstBucket, _scratchSiteFwIdsB);
            record = FindTunnelBetweenEndpointSets(_scratchSiteFwIdsA, _scratchSiteFwIdsB, out long recSrcId, out long recDstId);
            if (record == null)
            {
                note = "No Firewall tunnel paired between these sites";
                return false;
            }

            EvaluateTunnel(
                record,
                srcFw, srcBucket.PrimaryFirewallOnline, srcBucket.SecurityLevel, srcBucket.IsBridgedAirGapBroken, srcBucket.TotalWanBandwidthGbps,
                dstFw, dstBucket.PrimaryFirewallOnline, dstBucket.SecurityLevel, dstBucket.IsBridgedAirGapBroken, dstBucket.TotalWanBandwidthGbps,
                out status, out note, recSrcId, recDstId);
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

            IMsrFirewallEndpoint srcFw = srcSnap?.PrimaryFirewallEndpoint ?? srcSnap?.PrimaryFirewall;
            IMsrFirewallEndpoint dstFw = dstSnap?.PrimaryFirewallEndpoint ?? dstSnap?.PrimaryFirewall;
            if (srcFw == null || dstFw == null)
                return false;

            CollectSharedFirewallIds(srcSnap, _scratchSiteFwIdsA);
            CollectSharedFirewallIds(dstSnap, _scratchSiteFwIdsB);
            record = FindTunnelBetweenEndpointSets(_scratchSiteFwIdsA, _scratchSiteFwIdsB, out long recSrcId, out long recDstId);
            if (record == null) return false;

            EvaluateTunnel(
                record,
                srcFw, srcSnap.PrimaryFirewallRackOnline, srcSnap.SecurityLevel, srcSnap.IsBridgedAirGapBroken, srcSnap.TotalWanBandwidthGbps,
                dstFw, dstSnap.PrimaryFirewallRackOnline, dstSnap.SecurityLevel, dstSnap.IsBridgedAirGapBroken, dstSnap.TotalWanBandwidthGbps,
                out status, out note, recSrcId, recDstId);
            return true;
        }

        public static bool IsTunnelUp(MsrTunnelStatus status) =>
            status == MsrTunnelStatus.UpEncryptedL1 || status == MsrTunnelStatus.UpHardenedL2;

        public static bool IsScopeReachableViaUpTunnel(long localFwRefId, long targetScopeId)
        {
            if (localFwRefId == 0L || targetScopeId == 0L) return false;
            IMsrFirewallEndpoint localFw = FindActiveEndpoint(localFwRefId);
            if (localFw == null || !localFw.IsFirewallOnline(out MsrRack12U localRack) || localRack == null) return false;

            MsrNetworkSnapshot localSnap = localRack.DataCableNetwork != null
                ? MsrNetworkSnapshot.CaptureFromCableNetwork(localRack.DataCableNetwork)
                : MsrNetworkSnapshot.CaptureSingleRack(localRack);
            MsrNetworkSnapshot targetSnap = CaptureSnapshotForScope(targetScopeId);
            if (localSnap == null || targetSnap == null) return false;

            return FindTunnelBetweenSnapshots(localSnap, targetSnap, out _, out MsrTunnelStatus st, out _) && IsTunnelUp(st);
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
            IMsrFirewallEndpoint localPrimaryEp = localSnap?.PrimaryFirewallEndpoint ?? localSnap?.PrimaryFirewall;
            long localPrimaryFwId = localPrimaryEp != null ? localPrimaryEp.FirewallRefId : 0L;

            void TryAddDiscoverable(IMsrFirewallEndpoint ep)
            {
                if (ep == null || ep.IsEndpointDestroyed || ep.HideNetworkId || ep.IsDedicatedEnclave) return;
                MsrRack12U fwRack = ep.GetParentRack();
                if (fwRack == null || fwRack.IsBeingDestroyed) return;
                if (localNet != null && fwRack.DataCableNetwork == localNet) return;

                long peerScope = MsrHypervisorContext.GetNetworkScopeId(fwRack.DataCableNetwork, fwRack);
                if (peerScope == 0L || peerScope == localScope) return;

                MsrNetworkSnapshot peerSnap = fwRack.DataCableNetwork != null
                    ? MsrNetworkSnapshot.CaptureFromCableNetwork(fwRack.DataCableNetwork, ep.MgmtNetworkId)
                    : MsrNetworkSnapshot.CaptureSingleRack(fwRack);

                IMsrFirewallEndpoint peerPrimary = peerSnap.PrimaryFirewallEndpoint ?? peerSnap.PrimaryFirewall;
                if (peerPrimary == null || peerPrimary.FirewallRefId != ep.FirewallRefId)
                    return;

                for (int k = 0; k < outList.Count; k++)
                    if (outList[k].FirewallRefId == ep.FirewallRefId) return;

                bool alreadyPaired = false;
                if (localSnap != null)
                {
                    CollectSharedFirewallIds(localSnap, _scratchSiteFwIdsA);
                    CollectSharedFirewallIds(peerSnap, _scratchSiteFwIdsB);
                    alreadyPaired = FindTunnelBetweenEndpointSets(_scratchSiteFwIdsA, _scratchSiteFwIdsB, out _, out _) != null;
                }

                outList.Add(new MsrDiscoverableFirewallInfo
                {
                    FirewallRefId = ep.FirewallRefId,
                    ScopeId = peerSnap.ScopeId,
                    NetworkId = string.IsNullOrWhiteSpace(ep.MgmtNetworkId) ? MsrFirewallModuleItem.DefaultNetworkId : ep.MgmtNetworkId,
                    DisplayName = ep.FirewallDisplayName,
                    Online = ep.IsFirewallOnline(out _),
                    HasPin = ep.HasPin,
                    WirelessEnabled = ep.WirelessEnabled,
                    WanBandwidthGbps = peerSnap.TotalWanBandwidthGbps,
                    SecurityLevel = peerSnap.SecurityLevel,
                    IsAlreadyPaired = alreadyPaired
                });
            }

            foreach (MsrFirewallAppliance app in MsrFirewallAppliance.ActiveAppliances)
                TryAddDiscoverable(app);
            foreach (MsrFirewallModuleItem fw in MsrFirewallModuleItem.ActiveModules)
            {
                // Firewall cards seated inside a 1U Firewall Appliance are owned by the appliance endpoint (not standalone!)
                if (fw != null && fw.ParentSlot?.Parent is MsrFirewallAppliance)
                    continue;
                TryAddDiscoverable(fw);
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
            IMsrFirewallEndpoint localEp = localSnap?.PrimaryFirewallEndpoint ?? localSnap?.PrimaryFirewall;
            if (localEp == null) return;

            var localSharedIds = CopyIds(localSnap);
            CableNetwork localNet = localSnap.SourceCableNetwork;

            for (int i = 0; i < MsrHypervisorContext.SiteTunnels.Count; i++)
            {
                MsrSiteTunnelRecord rec = MsrHypervisorContext.SiteTunnels[i];
                if (rec == null) continue;
                long matchedLocalId = 0L;
                long peerFwId = 0L;
                if (localSharedIds.Contains(rec.FirewallARefId))
                {
                    matchedLocalId = rec.FirewallARefId;
                    peerFwId = rec.FirewallBRefId;
                }
                else if (localSharedIds.Contains(rec.FirewallBRefId))
                {
                    matchedLocalId = rec.FirewallBRefId;
                    peerFwId = rec.FirewallARefId;
                }
                else
                {
                    continue;
                }

                IMsrFirewallEndpoint peerFw = FindActiveEndpoint(peerFwId);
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

                IMsrFirewallEndpoint peerPrimary = peerSnap.PrimaryFirewallEndpoint ?? peerSnap.PrimaryFirewall;
                EvaluateTunnel(
                    rec,
                    localEp, localSnap.PrimaryFirewallRackOnline, localSnap.SecurityLevel, localSnap.IsBridgedAirGapBroken, localSnap.TotalWanBandwidthGbps,
                    peerPrimary, peerSnap.PrimaryFirewallRackOnline, peerSnap.SecurityLevel, peerSnap.IsBridgedAirGapBroken, peerSnap.TotalWanBandwidthGbps,
                    out MsrTunnelStatus st, out string note, matchedLocalId, peerFwId);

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
