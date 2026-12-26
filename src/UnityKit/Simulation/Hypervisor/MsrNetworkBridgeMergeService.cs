using System;
using System.Collections.Generic;
using ModularServerRack.UI;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Summary of one previously independent network sitting on a bridged Data Cable wire.
    /// </summary>
    internal sealed class MsrBridgedNetworkSide
    {
        public long ScopeId;
        public int SiteNumber;
        public string DefaultCode = "NET-01";
        public string DisplayName = "NET-01";
        public int RackCount;
        public int ActiveContractCount;
        public int FirewallCount;
        public readonly List<string> ClusterNames = new List<string>(4);
        public readonly List<int> CustomVlanIds = new List<int>(4);
        public readonly List<string> FirewallNames = new List<string>(2);
    }

    internal sealed class MsrBridgeVlanCollision
    {
        public int VlanId;
        public long PrimaryScopeId;
        public string PrimarySiteName;
        public string PrimaryVlanName;
        public MsrVlanRoutingMode PrimaryRouting;
        public MsrVlanTenancyMode PrimaryTenancy;

        public long SecondaryScopeId;
        public string SecondarySiteName;
        public string SecondaryVlanName;
        public MsrVlanRoutingMode SecondaryRouting;
        public MsrVlanTenancyMode SecondaryTenancy;

        public int RemapToVlanId;
        public int AffectedContractCount;
    }

    internal sealed class MsrBridgeClusterCollision
    {
        public string ClusterName;
        public long PrimaryScopeId;
        public string PrimarySiteName;
        public MsrClusterRole PrimaryRole;
        public int PrimaryOvercommit;

        public long SecondaryScopeId;
        public string SecondarySiteName;
        public MsrClusterRole SecondaryRole;
        public int SecondaryOvercommit;

        public string AutoRenameTarget;
        public int SecondaryContractCount;
    }

    /// <summary>
    /// Preview plan computed for the explicit Network Merge Wizard modal so the player can review
    /// every name, VLAN collision remap, cluster collision resolution, and Firewall conflict before committing.
    /// </summary>
    internal sealed class MsrBridgeMergePlan
    {
        public long ResolvedScopeId;
        public int WinningSiteNumber = 1;
        public string WinningDefaultCode = "NET-01";
        public int TotalOnlineFirewalls;
        public bool HasAirGapConflict;
        public readonly List<MsrBridgedNetworkSide> Sides = new List<MsrBridgedNetworkSide>(4);
        public readonly List<MsrBridgeVlanCollision> VlanCollisions = new List<MsrBridgeVlanCollision>(4);
        public readonly List<MsrBridgeClusterCollision> ClusterCollisions = new List<MsrBridgeClusterCollision>(4);
    }

    /// <summary>
    /// Non-Destructive Bridge Hold &amp; Explicit Network Merge service.
    /// Protects players from accidental cable bridges between two established networks (keeping both
    /// networks' SiteNetworkConfigs and ClusterConfigs intact until the wire is snipped or merged explicitly)
    /// while letting brand-new/unconfigured racks join an existing network silently with zero friction.
    /// </summary>
    internal static class MsrNetworkBridgeMergeService
    {
        private static readonly List<long> _scratchScopes = new List<long>(8);
        private static readonly HashSet<long> _scratchCandidateSet = new HashSet<long>();
        private static readonly HashSet<long> _scratchStrongScopes = new HashSet<long>();
        private static readonly HashSet<long> _scratchMemberSet = new HashSet<long>();
        private static readonly List<IMsrComputeHost> _scratchBlades = new List<IMsrComputeHost>(8);

        /// <summary>
        /// Evaluates whether a Data Cable Network bucket contains 2+ previously separate established networks.
        /// If so, enables Bridge Hold (preserving every network's SiteNetworkConfig and ClusterConfigs intact).
        /// Otherwise, records rack ownership and silently rebinds/absorbs trivial or brand-new racks.
        /// </summary>
        public static void EvaluateBucketBridgeState(MsrNetworkBucket bucket)
        {
            if (bucket == null) return;
            bucket.BridgedEstablishedScopes.Clear();
            if (bucket.ScopeId <= 0L || bucket.RackIds.Count == 0)
                return;

            CollectBridgedEstablishedScopes(bucket.RackIds, bucket.Racks, bucket.BridgedEstablishedScopes);

            if (bucket.BridgedEstablishedScopes.Count >= 2)
            {
                // Prune truly trivial empty stub configs on this wire while strictly preserving every
                // established bridged network's SiteNetworkConfig and ClusterConfigs untouched!
                PruneTrivialStubConfigsExcluding(bucket.RackIds, bucket.BridgedEstablishedScopes);

                // Non-destructive Bridge Hold: do NOT overwrite or delete any network's configs!
                // Seed LastKnownScopeByRackId only for anchor racks that aren't mapped yet.
                for (int i = 0; i < bucket.BridgedEstablishedScopes.Count; i++)
                {
                    long sc = bucket.BridgedEstablishedScopes[i];
                    if (!MsrHypervisorContext.LastKnownScopeByRackId.ContainsKey(sc))
                        MsrHypervisorContext.LastKnownScopeByRackId[sc] = sc;
                }
                return;
            }

            // 0 or 1 established network on this wire -> safe to silently attach new/empty racks!
            if (bucket.RackIds.Count > 1)
            {
                // Drop trivial unestablished SiteNetworkConfig stubs (empty racks that sat briefly unlinked)
                // so their dummy SiteNumbers don't collide with the real established network's identity.
                long establishedOnly = bucket.BridgedEstablishedScopes.Count == 1 ? bucket.BridgedEstablishedScopes[0] : 0L;
                if (establishedOnly > 0L)
                    PruneTrivialStubConfigs(bucket.RackIds, establishedOnly);

                MsrHypervisorContext.RebindBridgedNetworkPolicies(bucket.ScopeId, bucket.RackIds);
            }

            foreach (long rid in bucket.RackIds)
                MsrHypervisorContext.LastKnownScopeByRackId[rid] = bucket.ScopeId;
        }

        private static void PruneTrivialStubConfigs(HashSet<long> memberRackIds, long keepScopeId)
        {
            _scratchScopes.Clear();
            foreach (var kv in MsrHypervisorContext.SiteNetworkConfigs)
            {
                if (kv.Key > 0L && kv.Key != keepScopeId && memberRackIds.Contains(kv.Key))
                    _scratchScopes.Add(kv.Key);
            }
            for (int i = 0; i < _scratchScopes.Count; i++)
                MsrHypervisorContext.SiteNetworkConfigs.Remove(_scratchScopes[i]);
        }

        private static void PruneTrivialStubConfigsExcluding(HashSet<long> memberRackIds, List<long> keepScopes)
        {
            _scratchScopes.Clear();
            foreach (var kv in MsrHypervisorContext.SiteNetworkConfigs)
            {
                if (kv.Key <= 0L || !memberRackIds.Contains(kv.Key)) continue;
                if (keepScopes != null && keepScopes.Contains(kv.Key)) continue;
                if (IsSiteConfigCustomized(kv.Value)) continue;
                if (HasAnyClusterConfigForScope(kv.Key) || HasAnyActiveContractForScope(kv.Key)) continue;
                _scratchScopes.Add(kv.Key);
            }
            for (int i = 0; i < _scratchScopes.Count; i++)
                MsrHypervisorContext.SiteNetworkConfigs.Remove(_scratchScopes[i]);
        }

        /// <summary>
        /// Collects all distinct established network anchors present among <paramref name="memberRackIds"/>,
        /// sorted by SiteNumber ascending (then ScopeId ascending).
        /// </summary>
        public static void CollectBridgedEstablishedScopes(
            HashSet<long> memberRackIds,
            List<MsrRack12U> racks,
            List<long> outScopes)
        {
            outScopes.Clear();
            if (memberRackIds == null || memberRackIds.Count < 2)
                return;

            _scratchCandidateSet.Clear();

            foreach (var kv in MsrHypervisorContext.SiteNetworkConfigs)
            {
                if (kv.Key > 0L && memberRackIds.Contains(kv.Key))
                    _scratchCandidateSet.Add(kv.Key);
            }
            foreach (string key in MsrHypervisorContext.ClusterConfigs.Keys)
            {
                if (MsrHypervisorContext.TryExtractScopeIdFromKey(key, out long ks) &&
                    ks > 0L && memberRackIds.Contains(ks))
                {
                    _scratchCandidateSet.Add(ks);
                }
            }

            if (_scratchCandidateSet.Count < 2)
                return;

            _scratchStrongScopes.Clear();
            foreach (long cand in _scratchCandidateSet)
            {
                if (IsScopeStronglyEstablished(cand, racks))
                    _scratchStrongScopes.Add(cand);
            }

            foreach (long cand in _scratchCandidateSet)
            {
                if (_scratchStrongScopes.Contains(cand))
                {
                    outScopes.Add(cand);
                    continue;
                }
                if (HasAnyUnitGroupForScope(cand, racks) &&
                    !(_scratchStrongScopes.Count > 0 && AreAllUnitGroupsOwnedByStrongPeers(cand, racks, _scratchStrongScopes)))
                {
                    outScopes.Add(cand);
                }
            }

            if (outScopes.Count > 1)
            {
                outScopes.Sort((a, b) =>
                {
                    MsrSiteNetworkConfig ca = MsrHypervisorContext.FindSiteNetworkConfig(a);
                    MsrSiteNetworkConfig cb = MsrHypervisorContext.FindSiteNetworkConfig(b);
                    int na = ca != null && ca.SiteNumber > 0 ? ca.SiteNumber : int.MaxValue;
                    int nb = cb != null && cb.SiteNumber > 0 ? cb.SiteNumber : int.MaxValue;
                    int cmp = na.CompareTo(nb);
                    return cmp != 0 ? cmp : a.CompareTo(b);
                });
            }
        }

        /// <summary>
        /// Snapshot-based variant used by <see cref="MsrNetworkSnapshot"/> (works both in-game and in offline UiPreview).
        /// </summary>
        public static void CollectBridgedEstablishedScopesFromSnapshot(MsrNetworkSnapshot snap, List<long> outScopes)
        {
            outScopes.Clear();
            if (snap == null || snap.Racks.Count < 2)
                return;

            _scratchMemberSet.Clear();
            for (int i = 0; i < snap.Racks.Count; i++)
            {
                if (snap.Racks[i].ReferenceId > 0L)
                    _scratchMemberSet.Add(snap.Racks[i].ReferenceId);
            }
            if (_scratchMemberSet.Count < 2)
                return;

            _scratchCandidateSet.Clear();
            foreach (var kv in MsrHypervisorContext.SiteNetworkConfigs)
            {
                if (kv.Key > 0L && _scratchMemberSet.Contains(kv.Key))
                    _scratchCandidateSet.Add(kv.Key);
            }
            foreach (string key in MsrHypervisorContext.ClusterConfigs.Keys)
            {
                if (MsrHypervisorContext.TryExtractScopeIdFromKey(key, out long ks) &&
                    ks > 0L && _scratchMemberSet.Contains(ks))
                {
                    _scratchCandidateSet.Add(ks);
                }
            }
            if (_scratchCandidateSet.Count < 2)
                return;

            _scratchStrongScopes.Clear();
            foreach (long cand in _scratchCandidateSet)
            {
                if (IsScopeStronglyEstablishedInSnapshot(cand, snap))
                    _scratchStrongScopes.Add(cand);
            }

            foreach (long cand in _scratchCandidateSet)
            {
                if (_scratchStrongScopes.Contains(cand))
                {
                    outScopes.Add(cand);
                    continue;
                }
                if (HasAnyUnitGroupForScopeInSnapshot(cand, snap) &&
                    !(_scratchStrongScopes.Count > 0 && AreAllUnitGroupsOwnedByStrongPeersInSnapshot(cand, snap, _scratchStrongScopes)))
                {
                    outScopes.Add(cand);
                }
            }

            if (outScopes.Count > 1)
            {
                outScopes.Sort((a, b) =>
                {
                    MsrSiteNetworkConfig ca = MsrHypervisorContext.FindSiteNetworkConfig(a);
                    MsrSiteNetworkConfig cb = MsrHypervisorContext.FindSiteNetworkConfig(b);
                    int na = ca != null && ca.SiteNumber > 0 ? ca.SiteNumber : int.MaxValue;
                    int nb = cb != null && cb.SiteNumber > 0 ? cb.SiteNumber : int.MaxValue;
                    int cmp = na.CompareTo(nb);
                    return cmp != 0 ? cmp : a.CompareTo(b);
                });
            }
        }

        private static bool IsSiteConfigCustomized(MsrSiteNetworkConfig cfg)
        {
            if (cfg == null) return false;
            if (!string.IsNullOrWhiteSpace(cfg.CustomSiteName)) return true;
            if (cfg.RackOrder.Count > 0) return true;
            if (cfg.Vlans.Count > 1) return true;
            MsrVlanConfig v1 = cfg.FindVlan(1);
            if (v1 != null && (v1.RoutingMode != MsrVlanRoutingMode.PublicWan ||
                               v1.TenancyMode != MsrVlanTenancyMode.SharedMultiTenant ||
                               v1.WanQosCapPct != 100))
            {
                return true;
            }
            return false;
        }

        private static bool HasAnyClusterConfigForScope(long scopeId)
        {
            foreach (string key in MsrHypervisorContext.ClusterConfigs.Keys)
            {
                if (MsrHypervisorContext.TryExtractScopeIdFromKey(key, out long ks) && ks == scopeId)
                    return true;
            }
            return false;
        }

        private static bool HasAnyActiveContractForScope(long scopeId)
        {
            var contracts = MsrHypervisorContext.ActiveContracts;
            for (int i = 0; i < contracts.Count; i++)
            {
                long anchor = contracts[i].AnchorRackRefId;
                if (anchor == scopeId) return true;
                if (anchor > 0L && MsrHypervisorContext.LastKnownScopeByRackId.TryGetValue(anchor, out long ks) && ks == scopeId)
                    return true;
            }
            return false;
        }

        private static bool IsScopeStronglyEstablished(long scopeId, List<MsrRack12U> racks)
        {
            if (scopeId <= 0L) return false;
            if (IsSiteConfigCustomized(MsrHypervisorContext.FindSiteNetworkConfig(scopeId)))
                return true;
            if (HasAnyClusterConfigForScope(scopeId))
                return true;
            if (HasAnyActiveContractForScope(scopeId))
                return true;

            if (racks != null)
            {
                for (int ri = 0; ri < racks.Count; ri++)
                {
                    MsrRack12U r = racks[ri];
                    if (r == null || r.IsBeingDestroyed) continue;
                    bool belongs = r.ReferenceId == scopeId ||
                                   (MsrHypervisorContext.LastKnownScopeByRackId.TryGetValue(r.ReferenceId, out long ks) && ks == scopeId);
                    if (!belongs) continue;

                    var structs = r.RailBoard?.Structures;
                    if (structs == null) continue;
                    for (int si = 0; si < structs.Count; si++)
                    {
                        if (structs[si] is MsrNetworkChassis nc && !nc.IsBeingDestroyed && nc.Slots != null)
                        {
                            for (int sl = 0; sl < nc.Slots.Count; sl++)
                            {
                                if (nc.Slots[sl]?.Get() is MsrFirewallModuleItem fw && !fw.IsBeingDestroyed)
                                    return true;
                            }
                        }
                        else if (structs[si] is MsrFirewallAppliance fwApp && !fwApp.IsBeingDestroyed && fwApp.HasAnyInstalledFirewallModule)
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        private static bool HasAnyUnitGroupForScope(long scopeId, List<MsrRack12U> racks)
        {
            if (scopeId <= 0L || racks == null) return false;
            for (int ri = 0; ri < racks.Count; ri++)
            {
                MsrRack12U r = racks[ri];
                if (r == null || r.IsBeingDestroyed) continue;
                bool belongs = r.ReferenceId == scopeId ||
                               (MsrHypervisorContext.LastKnownScopeByRackId.TryGetValue(r.ReferenceId, out long ks) && ks == scopeId);
                if (!belongs) continue;

                var structs = r.RailBoard?.Structures;
                if (structs == null) continue;
                for (int si = 0; si < structs.Count; si++)
                {
                    if (!(structs[si] is MsrRackUnit unit) || unit.IsBeingDestroyed) continue;
                    if (unit is IMsrGroupAssignable ga && !string.IsNullOrEmpty(MsrServerGroups.SanitizeGroupName(ga.HostGroupName)))
                        return true;
                    if (unit is IMsrComputeHostContainer cont)
                    {
                        _scratchBlades.Clear();
                        cont.CollectComputeHosts(_scratchBlades);
                        for (int b = 0; b < _scratchBlades.Count; b++)
                        {
                            if (!string.IsNullOrEmpty(MsrServerGroups.SanitizeGroupName(_scratchBlades[b].HostGroupName)))
                                return true;
                        }
                    }
                }
            }
            return false;
        }

        private static bool IsGroupOwnedByAnyStrongPeer(string grp, long excludeScopeId, HashSet<long> strongScopes)
        {
            foreach (long peer in strongScopes)
            {
                if (peer != excludeScopeId && MsrHypervisorContext.FindClusterConfig(peer, grp) != null)
                    return true;
            }
            return false;
        }

        private static bool AreAllUnitGroupsOwnedByStrongPeers(long scopeId, List<MsrRack12U> racks, HashSet<long> strongScopes)
        {
            if (scopeId <= 0L || racks == null || strongScopes.Count == 0) return false;
            bool sawAny = false;
            for (int ri = 0; ri < racks.Count; ri++)
            {
                MsrRack12U r = racks[ri];
                if (r == null || r.IsBeingDestroyed) continue;
                bool belongs = r.ReferenceId == scopeId ||
                               (MsrHypervisorContext.LastKnownScopeByRackId.TryGetValue(r.ReferenceId, out long ks) && ks == scopeId);
                if (!belongs) continue;

                var structs = r.RailBoard?.Structures;
                if (structs == null) continue;
                for (int si = 0; si < structs.Count; si++)
                {
                    if (!(structs[si] is MsrRackUnit unit) || unit.IsBeingDestroyed) continue;
                    if (unit is IMsrGroupAssignable ga)
                    {
                        string g = MsrServerGroups.SanitizeGroupName(ga.HostGroupName);
                        if (!string.IsNullOrEmpty(g))
                        {
                            sawAny = true;
                            if (!IsGroupOwnedByAnyStrongPeer(g, scopeId, strongScopes))
                                return false;
                        }
                    }
                    if (unit is IMsrComputeHostContainer cont)
                    {
                        _scratchBlades.Clear();
                        cont.CollectComputeHosts(_scratchBlades);
                        for (int b = 0; b < _scratchBlades.Count; b++)
                        {
                            string g = MsrServerGroups.SanitizeGroupName(_scratchBlades[b].HostGroupName);
                            if (!string.IsNullOrEmpty(g))
                            {
                                sawAny = true;
                                if (!IsGroupOwnedByAnyStrongPeer(g, scopeId, strongScopes))
                                    return false;
                            }
                        }
                    }
                }
            }
            return sawAny;
        }

        private static bool IsScopeStronglyEstablishedInSnapshot(long scopeId, MsrNetworkSnapshot snap)
        {
            if (scopeId <= 0L) return false;
            if (IsSiteConfigCustomized(MsrHypervisorContext.FindSiteNetworkConfig(scopeId)))
                return true;
            if (HasAnyClusterConfigForScope(scopeId))
                return true;
            if (HasAnyActiveContractForScope(scopeId))
                return true;

            for (int ri = 0; ri < snap.Racks.Count; ri++)
            {
                MsrRackSnapshot r = snap.Racks[ri];
                bool belongs = r.ReferenceId == scopeId ||
                               (MsrHypervisorContext.LastKnownScopeByRackId.TryGetValue(r.ReferenceId, out long ks) && ks == scopeId);
                if (!belongs) continue;

                for (int ui = 0; ui < r.Units.Count; ui++)
                {
                    if (r.Units[ui].FirewallCount > 0)
                        return true;
                }
            }
            return false;
        }

        private static bool HasAnyUnitGroupForScopeInSnapshot(long scopeId, MsrNetworkSnapshot snap)
        {
            if (scopeId <= 0L || snap == null) return false;
            for (int ri = 0; ri < snap.Racks.Count; ri++)
            {
                MsrRackSnapshot r = snap.Racks[ri];
                bool belongs = r.ReferenceId == scopeId ||
                               (MsrHypervisorContext.LastKnownScopeByRackId.TryGetValue(r.ReferenceId, out long ks) && ks == scopeId);
                if (!belongs) continue;

                for (int ui = 0; ui < r.Units.Count; ui++)
                {
                    MsrUnitSnapshot u = r.Units[ui];
                    if (!string.IsNullOrEmpty(u.GroupName))
                        return true;
                    if (u.Blades != null)
                    {
                        for (int b = 0; b < u.Blades.Length; b++)
                        {
                            if (u.Blades[b] != null && !string.IsNullOrEmpty(u.Blades[b].GroupName))
                                return true;
                        }
                    }
                }
            }
            return false;
        }

        private static bool AreAllUnitGroupsOwnedByStrongPeersInSnapshot(long scopeId, MsrNetworkSnapshot snap, HashSet<long> strongScopes)
        {
            if (scopeId <= 0L || snap == null || strongScopes.Count == 0) return false;
            bool sawAny = false;
            for (int ri = 0; ri < snap.Racks.Count; ri++)
            {
                MsrRackSnapshot r = snap.Racks[ri];
                bool belongs = r.ReferenceId == scopeId ||
                               (MsrHypervisorContext.LastKnownScopeByRackId.TryGetValue(r.ReferenceId, out long ks) && ks == scopeId);
                if (!belongs) continue;

                for (int ui = 0; ui < r.Units.Count; ui++)
                {
                    MsrUnitSnapshot u = r.Units[ui];
                    if (!string.IsNullOrEmpty(u.GroupName))
                    {
                        sawAny = true;
                        if (!IsGroupOwnedByAnyStrongPeer(u.GroupName, scopeId, strongScopes))
                            return false;
                    }
                    if (u.Blades != null)
                    {
                        for (int b = 0; b < u.Blades.Length; b++)
                        {
                            if (u.Blades[b] != null && !string.IsNullOrEmpty(u.Blades[b].GroupName))
                            {
                                sawAny = true;
                                if (!IsGroupOwnedByAnyStrongPeer(u.Blades[b].GroupName, scopeId, strongScopes))
                                    return false;
                            }
                        }
                    }
                }
            }
            return sawAny;
        }

        /// <summary>
        /// Resolves which original bridged scope a rack belonged to before an accidental bridge.
        /// </summary>
        public static long ResolveOriginalScopeForRack(long rackRefId, List<long> bridgedScopes)
        {
            if (bridgedScopes == null || bridgedScopes.Count == 0)
                return 0L;
            if (rackRefId > 0L)
            {
                if (MsrHypervisorContext.LastKnownScopeByRackId.TryGetValue(rackRefId, out long known) &&
                    bridgedScopes.Contains(known))
                {
                    return known;
                }
                if (bridgedScopes.Contains(rackRefId))
                    return rackRefId;
            }
            return bridgedScopes[0];
        }

        /// <summary>
        /// Returns the active VLAN policy for a running contract, honoring its original network's
        /// SiteNetworkConfig while a Data Cable wire is held in non-destructive Bridge Hold so
        /// colliding VLAN IDs on two accidentally bridged wires never break running contracts.
        /// </summary>
        public static MsrVlanConfig GetEffectiveSiteVlanForContract(MsrNetworkBucket bucket, MsrActiveContract c)
        {
            if (bucket == null) return MsrVlanConfig.CreateDefault();
            int vlanId = c != null ? MsrVlanConfig.ClampVlanId(c.VlanId) : 1;
            if (bucket.HasPendingBridgeMerge && c != null && c.AnchorRackRefId > 0L)
            {
                long origScope = ResolveOriginalScopeForRack(c.AnchorRackRefId, bucket.BridgedEstablishedScopes);
                if (origScope > 0L)
                {
                    MsrSiteNetworkConfig origCfg = MsrHypervisorContext.FindSiteNetworkConfig(origScope);
                    if (origCfg != null)
                        return origCfg.GetVlan(vlanId);
                }
            }
            return MsrHypervisorContext.GetSiteVlan(bucket.ScopeId, vlanId);
        }

        /// <summary>
        /// Formats a short human-readable display name for one scope ID (e.g. "'Main Hall' (NET-01)" or "NET-02").
        /// </summary>
        public static string FormatScopeLabel(long scopeId, MsrNetworkSnapshot snap = null)
        {
            MsrSiteNetworkConfig cfg = MsrHypervisorContext.FindSiteNetworkConfig(scopeId);
            string code = MsrSiteNetworkConfig.FormatDefaultNetworkCode(cfg != null ? cfg.SiteNumber : 1);
            string customFw = null;
            if (snap != null)
            {
                for (int i = 0; i < snap.InstalledFirewallAppliances.Count; i++)
                {
                    MsrFirewallAppliance app = snap.InstalledFirewallAppliances[i];
                    if (app == null || app.IsBeingDestroyed || app.IsDedicated) continue;
                    MsrRack12U fwRack = app.GetParentRack();
                    if (fwRack == null) continue;
                    long fwOrig = ResolveOriginalScopeForRack(fwRack.ReferenceId, snap.SdnDiagnostics.BridgedEstablishedScopes);
                    if (fwOrig == scopeId && !string.IsNullOrWhiteSpace(app.MgmtNetworkId))
                    {
                        customFw = app.MgmtNetworkId;
                        break;
                    }
                }
                if (string.IsNullOrWhiteSpace(customFw))
                {
                    for (int i = 0; i < snap.InstalledFirewalls.Count; i++)
                    {
                        MsrFirewallModuleItem fw = snap.InstalledFirewalls[i];
                        MsrRack12U fwRack = fw != null ? fw.GetParentRack() : null;
                        if (fwRack == null) continue;
                        long fwOrig = ResolveOriginalScopeForRack(fwRack.ReferenceId, snap.SdnDiagnostics.BridgedEstablishedScopes);
                        if (fwOrig == scopeId && !string.IsNullOrWhiteSpace(fw.MgmtNetworkId))
                        {
                            customFw = fw.MgmtNetworkId;
                            break;
                        }
                    }
                }
            }
            string disp = cfg != null ? cfg.GetDisplayName(customFw) : code;
            return string.Equals(disp, code, StringComparison.OrdinalIgnoreCase) ? code : $"'{disp}' ({code})";
        }

        public static string BuildBridgedSummaryString(List<long> bridgedScopes, MsrNetworkSnapshot snap = null)
        {
            if (bridgedScopes == null || bridgedScopes.Count < 2)
                return string.Empty;
            string s = FormatScopeLabel(bridgedScopes[0], snap);
            for (int i = 1; i < bridgedScopes.Count; i++)
                s += "  <->  " + FormatScopeLabel(bridgedScopes[i], snap);
            return s;
        }

        /// <summary>
        /// Builds a deterministic preview of all bridged networks, VLAN collisions (with auto-remap IDs),
        /// cluster name collisions (with auto-rename suggestions), and Firewall conflicts for the Merge Modal.
        /// </summary>
        public static MsrBridgeMergePlan BuildMergePreview(MsrNetworkSnapshot snap)
        {
            var plan = new MsrBridgeMergePlan();
            if (snap == null) return plan;

            List<long> scopes = snap.SdnDiagnostics.BridgedEstablishedScopes;
            if (scopes.Count < 2)
                return plan;

            plan.ResolvedScopeId = snap.ScopeId;
            plan.TotalOnlineFirewalls = snap.SdnDiagnostics.OnlineFirewallCount;
            plan.HasAirGapConflict = snap.IsBridgedAirGapBroken;

            var sideByScope = new Dictionary<long, MsrBridgedNetworkSide>(scopes.Count);
            int minSiteNum = int.MaxValue;

            for (int i = 0; i < scopes.Count; i++)
            {
                long sc = scopes[i];
                MsrSiteNetworkConfig cfg = MsrHypervisorContext.FindSiteNetworkConfig(sc);
                int siteNum = cfg != null && cfg.SiteNumber > 0 ? cfg.SiteNumber : (i + 1);
                if (siteNum < minSiteNum) minSiteNum = siteNum;
                string code = MsrSiteNetworkConfig.FormatDefaultNetworkCode(siteNum);

                var side = new MsrBridgedNetworkSide
                {
                    ScopeId = sc,
                    SiteNumber = siteNum,
                    DefaultCode = code,
                    DisplayName = cfg != null ? cfg.GetDisplayName(null) : code
                };

                if (cfg != null)
                {
                    for (int vi = 0; vi < cfg.Vlans.Count; vi++)
                    {
                        if (cfg.Vlans[vi] != null && cfg.Vlans[vi].VlanId > 1)
                            side.CustomVlanIds.Add(cfg.Vlans[vi].VlanId);
                    }
                }

                foreach (string key in MsrHypervisorContext.ClusterConfigs.Keys)
                {
                    if (MsrHypervisorContext.TryParseScopedGroupKey(key, out long ks, out string grp) &&
                        ks == sc && !side.ClusterNames.Contains(grp))
                    {
                        side.ClusterNames.Add(grp);
                    }
                }

                sideByScope[sc] = side;
                plan.Sides.Add(side);
            }

            plan.WinningSiteNumber = minSiteNum != int.MaxValue ? minSiteNum : 1;
            plan.WinningDefaultCode = MsrSiteNetworkConfig.FormatDefaultNetworkCode(plan.WinningSiteNumber);

            // Tally racks, clusters, and Firewalls per bridged side
            for (int ri = 0; ri < snap.Racks.Count; ri++)
            {
                MsrRackSnapshot r = snap.Racks[ri];
                long orig = ResolveOriginalScopeForRack(r.ReferenceId, scopes);
                if (!sideByScope.TryGetValue(orig, out MsrBridgedNetworkSide side)) continue;
                side.RackCount++;

                for (int ui = 0; ui < r.Units.Count; ui++)
                {
                    MsrUnitSnapshot u = r.Units[ui];
                    if (!string.IsNullOrEmpty(u.GroupName) && !ContainsIgnoreCase(side.ClusterNames, u.GroupName))
                        side.ClusterNames.Add(u.GroupName);
                    if (u.Blades != null)
                    {
                        for (int b = 0; b < u.Blades.Length; b++)
                        {
                            if (u.Blades[b] != null && !string.IsNullOrEmpty(u.Blades[b].GroupName) &&
                                !ContainsIgnoreCase(side.ClusterNames, u.Blades[b].GroupName))
                            {
                                side.ClusterNames.Add(u.Blades[b].GroupName);
                            }
                        }
                    }
                    if (u.FirewallCount > 0)
                    {
                        side.FirewallCount += u.FirewallCount;
                        if (u.UnitRef is MsrFirewallAppliance fwApp && !fwApp.IsBeingDestroyed)
                        {
                            string fwId = fwApp.MgmtNetworkId ?? MsrFirewallModuleItem.DefaultNetworkId;
                            side.FirewallNames.Add(fwApp.IsDedicated ? $"{fwId} [Ded]" : fwId);
                            if (!fwApp.IsDedicated)
                            {
                                MsrSiteNetworkConfig cfg = MsrHypervisorContext.FindSiteNetworkConfig(orig);
                                if (cfg != null && string.IsNullOrWhiteSpace(cfg.CustomSiteName))
                                    side.DisplayName = cfg.GetDisplayName(fwId);
                            }
                        }
                        else
                        {
                            for (int sl = 0; sl < u.Slots.Count; sl++)
                            {
                                if (u.Slots[sl].FirewallRef != null)
                                {
                                    string fwId = u.Slots[sl].FirewallRef.MgmtNetworkId ?? MsrFirewallModuleItem.DefaultNetworkId;
                                    side.FirewallNames.Add(fwId);
                                    // Adopt custom firewall ID as display name if side had no custom name yet
                                    MsrSiteNetworkConfig cfg = MsrHypervisorContext.FindSiteNetworkConfig(orig);
                                    if (cfg != null && string.IsNullOrWhiteSpace(cfg.CustomSiteName))
                                        side.DisplayName = cfg.GetDisplayName(fwId);
                                }
                            }
                        }
                    }
                }
            }

            // Tally contracts per bridged side
            List<MsrActiveContract> allContracts = MsrHypervisorEngine.GetContractsForSnapshot(snap);
            for (int ci = 0; ci < allContracts.Count; ci++)
            {
                long orig = ResolveOriginalScopeForRack(allContracts[ci].AnchorRackRefId, scopes);
                if (sideByScope.TryGetValue(orig, out MsrBridgedNetworkSide side))
                    side.ActiveContractCount++;
            }

            // Detect VLAN ID collisions & compute safe auto-remap IDs
            var usedVlanIds = new HashSet<int> { 1 };
            var ownerByVlanId = new Dictionary<int, (long scopeId, string siteName, MsrVlanConfig vlan)>();

            for (int si = 0; si < plan.Sides.Count; si++)
            {
                MsrSiteNetworkConfig cfg = MsrHypervisorContext.FindSiteNetworkConfig(plan.Sides[si].ScopeId);
                if (cfg == null) continue;
                for (int vi = 0; vi < cfg.Vlans.Count; vi++)
                {
                    if (cfg.Vlans[vi] != null) usedVlanIds.Add(cfg.Vlans[vi].VlanId);
                }
            }

            for (int si = 0; si < plan.Sides.Count; si++)
            {
                MsrBridgedNetworkSide side = plan.Sides[si];
                MsrSiteNetworkConfig cfg = MsrHypervisorContext.FindSiteNetworkConfig(side.ScopeId);
                if (cfg == null) continue;

                for (int vi = 0; vi < cfg.Vlans.Count; vi++)
                {
                    MsrVlanConfig v = cfg.Vlans[vi];
                    if (v == null || v.VlanId <= 1) continue;

                    if (!ownerByVlanId.TryGetValue(v.VlanId, out var first))
                    {
                        ownerByVlanId[v.VlanId] = (side.ScopeId, side.DisplayName, v);
                    }
                    else
                    {
                        int remapId = PickNextFreeVlanId(usedVlanIds);
                        usedVlanIds.Add(remapId);

                        int affContracts = 0;
                        for (int ci = 0; ci < allContracts.Count; ci++)
                        {
                            MsrActiveContract c = allContracts[ci];
                            if (MsrVlanConfig.ClampVlanId(c.VlanId) == v.VlanId &&
                                ResolveOriginalScopeForRack(c.AnchorRackRefId, scopes) == side.ScopeId)
                            {
                                affContracts++;
                            }
                        }

                        plan.VlanCollisions.Add(new MsrBridgeVlanCollision
                        {
                            VlanId = v.VlanId,
                            PrimaryScopeId = first.scopeId,
                            PrimarySiteName = first.siteName,
                            PrimaryVlanName = first.vlan.Name,
                            PrimaryRouting = first.vlan.RoutingMode,
                            PrimaryTenancy = first.vlan.TenancyMode,
                            SecondaryScopeId = side.ScopeId,
                            SecondarySiteName = side.DisplayName,
                            SecondaryVlanName = v.Name,
                            SecondaryRouting = v.RoutingMode,
                            SecondaryTenancy = v.TenancyMode,
                            RemapToVlanId = remapId,
                            AffectedContractCount = affContracts
                        });
                    }
                }
            }

            // Detect Cluster name collisions & compute safe auto-rename targets
            var allClusterNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int si = 0; si < plan.Sides.Count; si++)
            {
                for (int gi = 0; gi < plan.Sides[si].ClusterNames.Count; gi++)
                    allClusterNames.Add(plan.Sides[si].ClusterNames[gi]);
            }

            var ownerByCluster = new Dictionary<string, (long scopeId, string siteName)>(StringComparer.OrdinalIgnoreCase);
            for (int si = 0; si < plan.Sides.Count; si++)
            {
                MsrBridgedNetworkSide side = plan.Sides[si];
                for (int gi = 0; gi < side.ClusterNames.Count; gi++)
                {
                    string grp = side.ClusterNames[gi];
                    if (!ownerByCluster.TryGetValue(grp, out var first))
                    {
                        ownerByCluster[grp] = (side.ScopeId, side.DisplayName);
                    }
                    else
                    {
                        string renamed = PickUniqueClusterRename(grp, allClusterNames);
                        allClusterNames.Add(renamed);

                        MsrVeClusterConfig pCfg = MsrHypervisorContext.FindClusterConfig(first.scopeId, grp);
                        MsrVeClusterConfig sCfg = MsrHypervisorContext.FindClusterConfig(side.ScopeId, grp);

                        int secContracts = 0;
                        for (int ci = 0; ci < allContracts.Count; ci++)
                        {
                            MsrActiveContract c = allContracts[ci];
                            if (string.Equals(c.GroupName, grp, StringComparison.OrdinalIgnoreCase) &&
                                ResolveOriginalScopeForRack(c.AnchorRackRefId, scopes) == side.ScopeId)
                            {
                                secContracts++;
                            }
                        }

                        plan.ClusterCollisions.Add(new MsrBridgeClusterCollision
                        {
                            ClusterName = grp,
                            PrimaryScopeId = first.scopeId,
                            PrimarySiteName = first.siteName,
                            PrimaryRole = pCfg != null ? pCfg.Role : MsrClusterRole.Production,
                            PrimaryOvercommit = pCfg != null ? pCfg.OvercommitRatio : MsrHypervisorEngine.DefaultOvercommitRatio,
                            SecondaryScopeId = side.ScopeId,
                            SecondarySiteName = side.DisplayName,
                            SecondaryRole = sCfg != null ? sCfg.Role : MsrClusterRole.Production,
                            SecondaryOvercommit = sCfg != null ? sCfg.OvercommitRatio : MsrHypervisorEngine.DefaultOvercommitRatio,
                            AutoRenameTarget = renamed,
                            SecondaryContractCount = secContracts
                        });
                    }
                }
            }

            return plan;
        }

        /// <summary>
        /// Atomically commits a permanent merge of all bridged established networks sharing one Data Cable wire:
        /// applies the chosen network name, auto-remaps colliding VLAN IDs (+ re-tags running contracts),
        /// renames or strictly combines colliding clusters, consolidates SiteNetworkConfigs &amp; ClusterConfigs
        /// onto the resolved ScopeId, and triggers immediate multiplayer sync.
        /// </summary>
        public static bool ExecuteBridgedNetworkMerge(
            List<MsrRack12U> wireRacks,
            string chosenNetworkName,
            bool autoRenameCollidingClusters,
            out string summary)
        {
            summary = string.Empty;
            if (wireRacks == null || wireRacks.Count < 2)
            {
                summary = "No bridged networks found on this cable.";
                return false;
            }

            var memberIds = new HashSet<long>();
            long resolvedScopeId = long.MaxValue;
            for (int i = 0; i < wireRacks.Count; i++)
            {
                MsrRack12U r = wireRacks[i];
                if (r == null || r.IsBeingDestroyed || r.IsCursor || r.ReferenceId <= 0L) continue;
                memberIds.Add(r.ReferenceId);
                if (r.ReferenceId < resolvedScopeId)
                    resolvedScopeId = r.ReferenceId;
            }
            if (resolvedScopeId == long.MaxValue || memberIds.Count < 2)
            {
                summary = "No valid racks found on this cable.";
                return false;
            }

            var scopes = new List<long>(4);
            CollectBridgedEstablishedScopes(memberIds, wireRacks, scopes);
            if (scopes.Count < 2)
            {
                summary = "Networks are no longer bridged.";
                return false;
            }

            // Build merged SiteNetworkConfig starting from primary (lowest SiteNumber) scope
            long primaryScope = scopes[0];
            MsrSiteNetworkConfig primaryCfg = MsrHypervisorContext.FindSiteNetworkConfig(primaryScope);
            int winSiteNum = primaryCfg != null && primaryCfg.SiteNumber > 0
                ? primaryCfg.SiteNumber
                : MsrHypervisorContext.AllocateNextSiteNumber();
            for (int i = 1; i < scopes.Count; i++)
            {
                MsrSiteNetworkConfig sc = MsrHypervisorContext.FindSiteNetworkConfig(scopes[i]);
                if (sc != null && sc.SiteNumber > 0 && sc.SiteNumber < winSiteNum)
                    winSiteNum = sc.SiteNumber;
            }

            var mergedSite = new MsrSiteNetworkConfig { SiteNumber = winSiteNum };
            string defaultCode = MsrSiteNetworkConfig.FormatDefaultNetworkCode(winSiteNum);
            string cleanChosen = MsrSiteNetworkConfig.SanitizeSiteName(chosenNetworkName);
            mergedSite.CustomSiteName = string.Equals(cleanChosen, defaultCode, StringComparison.OrdinalIgnoreCase)
                ? string.Empty
                : cleanChosen;

            var usedVlans = new HashSet<int> { 1 };
            if (primaryCfg != null)
            {
                for (int vi = 0; vi < primaryCfg.Vlans.Count; vi++)
                {
                    MsrVlanConfig v = primaryCfg.Vlans[vi];
                    if (v == null) continue;
                    mergedSite.UpsertVlan(v.VlanId, v.Name, v.RoutingMode, v.TenancyMode, v.WanQosCapPct);
                    usedVlans.Add(v.VlanId);
                }
                mergedSite.AppendRackOrder(primaryCfg.RackOrder);
                mergedSite.AppendIgnoredSatelliteDishes(primaryCfg.IgnoredSatelliteDishRefIds);
                mergedSite.MergeAccessTopologyPrefsFrom(primaryCfg);
                if (primaryCfg.AlmanacExpiresAtCalendarSec > mergedSite.AlmanacExpiresAtCalendarSec)
                    mergedSite.AlmanacExpiresAtCalendarSec = primaryCfg.AlmanacExpiresAtCalendarSec;
            }
            // Reserve all non-colliding secondary VLAN IDs first so remaps never stomp on another side's VLAN
            for (int si = 1; si < scopes.Count; si++)
            {
                MsrSiteNetworkConfig secCfg = MsrHypervisorContext.FindSiteNetworkConfig(scopes[si]);
                if (secCfg == null) continue;
                for (int vi = 0; vi < secCfg.Vlans.Count; vi++)
                {
                    if (secCfg.Vlans[vi] != null) usedVlans.Add(secCfg.Vlans[vi].VlanId);
                }
            }

            int remappedVlans = 0;
            int retaggedContracts = 0;
            var vlanRemapMap = new Dictionary<(long secScope, int oldVlan), int>();
            for (int si = 1; si < scopes.Count; si++)
            {
                long secScope = scopes[si];
                MsrSiteNetworkConfig secCfg = MsrHypervisorContext.FindSiteNetworkConfig(secScope);
                if (secCfg == null) continue;
                mergedSite.AppendRackOrder(secCfg.RackOrder);
                mergedSite.AppendIgnoredSatelliteDishes(secCfg.IgnoredSatelliteDishRefIds);
                mergedSite.MergeAccessTopologyPrefsFrom(secCfg);
                if (secCfg.AlmanacExpiresAtCalendarSec > mergedSite.AlmanacExpiresAtCalendarSec)
                    mergedSite.AlmanacExpiresAtCalendarSec = secCfg.AlmanacExpiresAtCalendarSec;

                for (int vi = 0; vi < secCfg.Vlans.Count; vi++)
                {
                    MsrVlanConfig v = secCfg.Vlans[vi];
                    if (v == null || v.VlanId <= 1) continue;

                    if (mergedSite.FindVlan(v.VlanId) == null)
                    {
                        mergedSite.UpsertVlan(v.VlanId, v.Name, v.RoutingMode, v.TenancyMode, v.WanQosCapPct);
                    }
                    else
                    {
                        int newVlanId = PickNextFreeVlanId(usedVlans);
                        usedVlans.Add(newVlanId);
                        if (mergedSite.UpsertVlan(newVlanId, v.Name, v.RoutingMode, v.TenancyMode, v.WanQosCapPct) != null)
                        {
                            remappedVlans++;
                            vlanRemapMap[(secScope, v.VlanId)] = newVlanId;
                            for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
                            {
                                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[ci];
                                if (MsrVlanConfig.ClampVlanId(c.VlanId) == v.VlanId &&
                                    memberIds.Contains(c.AnchorRackRefId) &&
                                    ResolveOriginalScopeForRack(c.AnchorRackRefId, scopes) == secScope)
                                {
                                    c.VlanId = newVlanId;
                                    retaggedContracts++;
                                }
                            }
                        }
                    }
                }
            }

            // Collect all existing cluster names across all racks & configs to guarantee unique auto-renames
            var allClusterNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var clustersByScope = new Dictionary<long, HashSet<string>>(scopes.Count);
            for (int i = 0; i < scopes.Count; i++)
                clustersByScope[scopes[i]] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string key in MsrHypervisorContext.ClusterConfigs.Keys)
            {
                if (MsrHypervisorContext.TryParseScopedGroupKey(key, out long ks, out string grp) &&
                    clustersByScope.TryGetValue(ks, out var set))
                {
                    set.Add(grp);
                    allClusterNames.Add(grp);
                }
            }
            for (int ri = 0; ri < wireRacks.Count; ri++)
            {
                MsrRack12U r = wireRacks[ri];
                if (r == null || r.IsBeingDestroyed) continue;
                long orig = ResolveOriginalScopeForRack(r.ReferenceId, scopes);
                if (!clustersByScope.TryGetValue(orig, out var set)) continue;
                CollectRackClusterNames(r, set, allClusterNames);
            }

            // Determine rename mapping for colliding clusters on secondary scopes
            var claimedClusters = new HashSet<string>(clustersByScope[primaryScope], StringComparer.OrdinalIgnoreCase);
            var renameMap = new Dictionary<(long scopeId, string oldGroup), string>();
            int renamedClusters = 0;

            for (int si = 1; si < scopes.Count; si++)
            {
                long secScope = scopes[si];
                foreach (string grp in clustersByScope[secScope])
                {
                    if (claimedClusters.Contains(grp))
                    {
                        if (autoRenameCollidingClusters)
                        {
                            string newGrp = PickUniqueClusterRename(grp, allClusterNames);
                            allClusterNames.Add(newGrp);
                            claimedClusters.Add(newGrp);
                            renameMap[(secScope, grp.ToLowerInvariant())] = newGrp;
                            renamedClusters++;
                        }
                    }
                    else
                    {
                        claimedClusters.Add(grp);
                    }
                }
            }

            // Apply physical server/blade GroupName renames and contract GroupName renames for secondary scopes
            if (renameMap.Count > 0)
            {
                for (int ri = 0; ri < wireRacks.Count; ri++)
                {
                    MsrRack12U r = wireRacks[ri];
                    if (r == null || r.IsBeingDestroyed) continue;
                    long orig = ResolveOriginalScopeForRack(r.ReferenceId, scopes);
                    if (orig == primaryScope) continue;
                    ApplyClusterRenamesToRack(r, orig, renameMap);
                }

                for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
                {
                    MsrActiveContract c = MsrHypervisorContext.ActiveContracts[ci];
                    if (memberIds.Contains(c.AnchorRackRefId))
                    {
                        long orig = ResolveOriginalScopeForRack(c.AnchorRackRefId, scopes);
                        if (orig != primaryScope)
                        {
                            if (!string.IsNullOrEmpty(c.GroupName) &&
                                renameMap.TryGetValue((orig, c.GroupName.ToLowerInvariant()), out string newGrp))
                            {
                                c.GroupName = newGrp;
                            }
                            if ((c.MigratingToScopeId == 0L || memberIds.Contains(c.MigratingToScopeId)) &&
                                !string.IsNullOrEmpty(c.MigratingToGroup) &&
                                renameMap.TryGetValue((orig, c.MigratingToGroup.ToLowerInvariant()), out string newMig))
                            {
                                c.MigratingToGroup = newMig;
                            }
                        }
                    }
                }
            }

            // Rebind any active cross-site migrations targeting one of the merged secondary scopes onto resolvedScopeId
            for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[ci];
                if (c.MigratingToScopeId <= 0L || !memberIds.Contains(c.MigratingToScopeId))
                    continue;
                long origMigScope = ResolveOriginalScopeForRack(c.MigratingToScopeId, scopes);
                c.MigratingToScopeId = resolvedScopeId;
                if (origMigScope != primaryScope)
                {
                    if (!string.IsNullOrEmpty(c.MigratingToGroup) &&
                        renameMap.TryGetValue((origMigScope, c.MigratingToGroup.ToLowerInvariant()), out string newMigGrp))
                    {
                        c.MigratingToGroup = newMigGrp;
                    }
                    int curMigVlan = MsrVlanConfig.ClampVlanId(c.MigratingToVlanId);
                    if (vlanRemapMap.TryGetValue((origMigScope, curMigVlan), out int newMigVlan))
                        c.MigratingToVlanId = newMigVlan;
                }
            }

            // Consolidate ClusterConfigs onto resolvedScopeId
            var toMove = new List<(string oldKey, long oldScope, string group, MsrVeClusterConfig cfg)>();
            foreach (var kv in MsrHypervisorContext.ClusterConfigs)
            {
                if (MsrHypervisorContext.TryParseScopedGroupKey(kv.Key, out long ks, out string grp) &&
                    ks > 0L && memberIds.Contains(ks))
                {
                    toMove.Add((kv.Key, ks, grp, kv.Value));
                }
            }
            for (int i = 0; i < toMove.Count; i++)
                MsrHypervisorContext.ClusterConfigs.Remove(toMove[i].oldKey);

            // Insert primaryScope configs first so their policies take precedence before strict merging
            toMove.Sort((a, b) =>
            {
                int pa = a.oldScope == primaryScope ? 0 : 1;
                int pb = b.oldScope == primaryScope ? 0 : 1;
                return pa.CompareTo(pb);
            });

            for (int i = 0; i < toMove.Count; i++)
            {
                var item = toMove[i];
                string targetGroup = item.group;
                if (item.oldScope != primaryScope &&
                    renameMap.TryGetValue((item.oldScope, item.group.ToLowerInvariant()), out string mapped))
                {
                    targetGroup = mapped;
                }
                string newKey = MsrHypervisorContext.MakeScopedGroupKey(resolvedScopeId, targetGroup);
                if (string.IsNullOrEmpty(newKey)) continue;

                if (MsrHypervisorContext.ClusterConfigs.TryGetValue(newKey, out MsrVeClusterConfig existing))
                    MsrHypervisorContext.MergeClusterConfigsStrict(existing, item.cfg);
                else
                    MsrHypervisorContext.ClusterConfigs[newKey] = item.cfg;
            }

            // Persist explicit ClusterConfig ownership under resolvedScopeId for any auto-renamed colliding clusters
            foreach (string renamedGrp in renameMap.Values)
                MsrHypervisorContext.GetOrCreateClusterConfig(resolvedScopeId, renamedGrp, allowAutoDrsDefault: false);

            // Consolidate R&D Lab volumes (RVOL|) onto resolvedScopeId using renameMap & re-normalize merged ShareWeights
            var rvolToMove = new List<(string oldKey, long oldScope, string group, List<MsrVolumeExtent> extents)>();
            foreach (var kv in MsrHypervisorContext.RdVolumeExtentsByGroup)
            {
                if (MsrHypervisorContext.TryParseScopedGroupKey(kv.Key, out long ks, out string grp) &&
                    ks > 0L && memberIds.Contains(ks))
                {
                    rvolToMove.Add((kv.Key, ks, grp, kv.Value));
                }
            }
            for (int i = 0; i < rvolToMove.Count; i++)
                MsrHypervisorContext.RdVolumeExtentsByGroup.Remove(rvolToMove[i].oldKey);
            for (int i = 0; i < rvolToMove.Count; i++)
            {
                var item = rvolToMove[i];
                if (item.extents == null || item.extents.Count == 0) continue;
                string targetGroup = item.group;
                if (item.oldScope != primaryScope &&
                    renameMap.TryGetValue((item.oldScope, item.group.ToLowerInvariant()), out string mapped))
                {
                    targetGroup = mapped;
                }
                string newKey = MsrHypervisorContext.MakeScopedGroupKey(resolvedScopeId, targetGroup);
                if (string.IsNullOrEmpty(newKey)) continue;

                if (MsrHypervisorContext.RdVolumeExtentsByGroup.TryGetValue(newKey, out List<MsrVolumeExtent> existingRvol))
                {
                    existingRvol.AddRange(item.extents);
                    MsrHypervisorContext.NormalizeExtentShareWeights(existingRvol);
                }
                else
                {
                    MsrHypervisorContext.RdVolumeExtentsByGroup[newKey] = item.extents;
                }
            }

            // Consolidate Stage 2 ZFS Replication states (ZREP|) onto resolvedScopeId using renameMap so valid snapshots survive bridge merge!
            if (MsrHypervisorContext.ZpoolReplicationStates.Count > 0)
            {
                var repToMove = new List<(string oldKey, long oldScope, string group, MsrZpoolReplicationState st)>();
                foreach (var kv in MsrHypervisorContext.ZpoolReplicationStates)
                {
                    if (kv.Value != null && kv.Value.ScopeId > 0L && memberIds.Contains(kv.Value.ScopeId))
                        repToMove.Add((kv.Key, kv.Value.ScopeId, kv.Value.GroupName, kv.Value));
                }
                // Match ClusterConfigs precedence: primaryScope entries ALWAYS win over secondary colliding scopes!
                repToMove.Sort((a, b) => (a.oldScope == primaryScope ? 0 : 1).CompareTo(b.oldScope == primaryScope ? 0 : 1));
                for (int i = 0; i < repToMove.Count; i++)
                    MsrHypervisorContext.ZpoolReplicationStates.Remove(repToMove[i].oldKey);
                for (int i = 0; i < repToMove.Count; i++)
                {
                    var item = repToMove[i];
                    string targetGroup = item.group;
                    if (item.oldScope != primaryScope &&
                        renameMap.TryGetValue((item.oldScope, item.group.ToLowerInvariant()), out string mapped))
                    {
                        targetGroup = mapped;
                    }
                    // Only retain replication states whose target still matches the merged cluster config (drops cycle/chain pruned states)
                    MsrVeClusterConfig mergedCfg = MsrHypervisorContext.FindClusterConfig(resolvedScopeId, targetGroup);
                    if (mergedCfg == null) continue;
                    mergedCfg.GetStoragePoolReplicationConfig(item.st.PrimaryPoolName, out string activeTgtStored, out _, out _);
                    if (string.IsNullOrEmpty(activeTgtStored) ||
                        !string.Equals(MsrStorageArrayMath.SanitizePoolName(activeTgtStored), item.st.ReplicaPoolName, StringComparison.OrdinalIgnoreCase))
                        continue;

                    item.st.ScopeId = resolvedScopeId;
                    item.st.GroupName = targetGroup;
                    string newKey = MsrHypervisorContext.MakeScopedPoolKey(resolvedScopeId, targetGroup, item.st.PrimaryPoolName);
                    if (!string.IsNullOrEmpty(newKey) && !MsrHypervisorContext.ZpoolReplicationStates.ContainsKey(newKey))
                        MsrHypervisorContext.ZpoolReplicationStates[newKey] = item.st;
                }
            }

            // Replace all old SiteNetworkConfigs on this wire with the unified mergedSite at resolvedScopeId
            var oldSiteKeys = new List<long>();
            foreach (long k in MsrHypervisorContext.SiteNetworkConfigs.Keys)
            {
                if (k > 0L && memberIds.Contains(k))
                    oldSiteKeys.Add(k);
            }
            for (int i = 0; i < oldSiteKeys.Count; i++)
                MsrHypervisorContext.SiteNetworkConfigs.Remove(oldSiteKeys[i]);
            MsrHypervisorContext.SiteNetworkConfigs[resolvedScopeId] = mergedSite;

            foreach (long rid in memberIds)
                MsrHypervisorContext.LastKnownScopeByRackId[rid] = resolvedScopeId;

            MsrHypervisorContext.StateRevision++;
            MsrHypervisorContext.RequestImmediateNetworkSync();

            string finalName = mergedSite.GetDisplayName(null);
            var details = new List<string>(3);
            if (remappedVlans > 0) details.Add($"{remappedVlans} VLAN(s) remapped ({retaggedContracts} contract(s) re-tagged)");
            if (renamedClusters > 0) details.Add($"{renamedClusters} colliding cluster(s) renamed");
            summary = details.Count > 0
                ? $"Merged {scopes.Count} networks into '{finalName}' — {string.Join(", ", details)}."
                : $"Merged {scopes.Count} networks into '{finalName}' cleanly.";
            Debug.Log($"[ModularServerRack] {summary}");
            return true;
        }

        private static void CollectRackClusterNames(MsrRack12U rack, HashSet<string> sideSet, HashSet<string> allSet)
        {
            var structs = rack.RailBoard?.Structures;
            if (structs == null) return;
            for (int si = 0; si < structs.Count; si++)
            {
                if (!(structs[si] is MsrRackUnit unit) || unit.IsBeingDestroyed) continue;
                if (unit is IMsrGroupAssignable ga)
                {
                    string g = MsrServerGroups.SanitizeGroupName(ga.HostGroupName);
                    if (!string.IsNullOrEmpty(g)) { sideSet.Add(g); allSet.Add(g); }
                }
                if (unit is IMsrComputeHostContainer cont)
                {
                    _scratchBlades.Clear();
                    cont.CollectComputeHosts(_scratchBlades);
                    for (int b = 0; b < _scratchBlades.Count; b++)
                    {
                        string g = MsrServerGroups.SanitizeGroupName(_scratchBlades[b].HostGroupName);
                        if (!string.IsNullOrEmpty(g)) { sideSet.Add(g); allSet.Add(g); }
                    }
                }
            }
        }

        private static void ApplyClusterRenamesToRack(
            MsrRack12U rack, long origScope, Dictionary<(long scopeId, string oldGroup), string> renameMap)
        {
            var structs = rack.RailBoard?.Structures;
            if (structs == null) return;
            for (int si = 0; si < structs.Count; si++)
            {
                if (!(structs[si] is MsrRackUnit unit) || unit.IsBeingDestroyed) continue;
                if (unit is IMsrGroupAssignable ga)
                {
                    string g = MsrServerGroups.SanitizeGroupName(ga.HostGroupName);
                    if (!string.IsNullOrEmpty(g) && renameMap.TryGetValue((origScope, g.ToLowerInvariant()), out string newG))
                        unit.SetGroupName(newG, preserveStoragePool: true);
                }
                if (unit is IMsrComputeHostContainer cont)
                {
                    _scratchBlades.Clear();
                    cont.CollectComputeHosts(_scratchBlades);
                    for (int b = 0; b < _scratchBlades.Count; b++)
                    {
                        string g = MsrServerGroups.SanitizeGroupName(_scratchBlades[b].HostGroupName);
                        if (!string.IsNullOrEmpty(g) && renameMap.TryGetValue((origScope, g.ToLowerInvariant()), out string newG))
                            _scratchBlades[b].SetHostGroupName(newG);
                    }
                }
            }
        }

        private static int PickNextFreeVlanId(HashSet<int> used)
        {
            for (int vid = 10; vid <= 4090; vid += 10)
            {
                if (!used.Contains(vid))
                    return vid;
            }
            for (int vid = 2; vid <= 4094; vid++)
            {
                if (!used.Contains(vid))
                    return vid;
            }
            return 4094;
        }

        private static string PickUniqueClusterRename(string baseName, HashSet<string> used)
        {
            string clean = MsrServerGroups.SanitizeGroupName(baseName);
            if (string.IsNullOrEmpty(clean)) clean = "cluster";
            for (int n = 2; n <= 99; n++)
            {
                string suffix = $"-{n}";
                string stem = clean.Length + suffix.Length > 20 ? clean.Substring(0, Math.Max(1, 20 - suffix.Length)) : clean;
                string cand = MsrServerGroups.SanitizeGroupName(stem + suffix);
                if (!string.IsNullOrEmpty(cand) && !used.Contains(cand))
                    return cand;
            }
            return clean + "-m";
        }

        private static bool ContainsIgnoreCase(List<string> list, string val)
        {
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i], val, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }
    }
}
