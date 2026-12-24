using System;
using System.Collections.Generic;
using Assets.Scripts.Objects;
using ModularServerRack.Models;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    internal struct MsrVeTreeSelection : IEquatable<MsrVeTreeSelection>
    {
        public MsrVeNodeKind Kind;
        public long SiteScopeId;
        public string ClusterName;

        public bool Equals(MsrVeTreeSelection other) =>
            Kind == other.Kind &&
            SiteScopeId == other.SiteScopeId &&
            string.Equals(ClusterName ?? string.Empty, other.ClusterName ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Shared session context, lookup helpers, and typed cross-tab navigation bus passed to all
    /// console tabs, shared components, and detachable popup windows.
    /// </summary>
    internal sealed class MsrConsoleContext
    {
        private readonly Action<bool> _requestRefresh;
        private string _pendingGroupName;
        private string _pendingGroupFallbackOldName;
        private float _pendingGroupExpireTime;

        public MsrConsoleContext(Action<bool> requestRefreshCallback)
        {
            _requestRefresh = requestRefreshCallback;
            TelemetryPopup = new MsrTelemetryPopupWindow(Telemetry);
        }

        public MsrTelemetrySampler Telemetry { get; } = new MsrTelemetrySampler();
        public MsrTelemetryPopupWindow TelemetryPopup { get; }
        public MsrSatelliteRadarPopupWindow SatelliteRadarPopup { get; } = new MsrSatelliteRadarPopupWindow();
        public MsrHardwareAssignPopup HardwareAssignPopup { get; } = new MsrHardwareAssignPopup();
        public MsrContractDeployPopup ContractDeployPopup { get; } = new MsrContractDeployPopup();
        public MsrHostMigratePopup HostMigratePopup { get; } = new MsrHostMigratePopup();
        public MsrNetworkMergePopup NetworkMergePopup { get; } = new MsrNetworkMergePopup();
        public MsrFreightOrderPopup FreightOrderPopup { get; } = new MsrFreightOrderPopup();
        public MsrClusterCreatePopup ClusterCreatePopup { get; } = new MsrClusterCreatePopup();
        public MsrZpoolCreatePopup ZpoolCreatePopup { get; } = new MsrZpoolCreatePopup();
        public MsrZpoolTopologyPopup ZpoolTopologyPopup { get; } = new MsrZpoolTopologyPopup();
        public MsrZpoolReplicationPopup ZpoolReplicationPopup { get; } = new MsrZpoolReplicationPopup();
        public MsrGuidePopup GuidePopup { get; } = new MsrGuidePopup();
        public MsrAutoNamePopup AutoNamePopup { get; } = new MsrAutoNamePopup();
        public MsrComponentGalleryPopup ComponentGallery { get; } = new MsrComponentGalleryPopup();

        public MsrRackControlMotherboard Motherboard { get; internal set; }
        public MsrNetworkSnapshot Snapshot { get; internal set; }
        public readonly List<MsrLinkedSiteSnapshot> LinkedSites = new List<MsrLinkedSiteSnapshot>();
        public bool IsLaptop => Motherboard != null && Motherboard.IsLaptopHost;
        public bool ViewOnly { get; internal set; }
        public string ViewOnlyReason { get; internal set; } = string.Empty;

        public MsrConsoleTabId ActiveTab { get; internal set; } = MsrConsoleTabId.Overview;
        public long SelectedHardwareScopeId { get; set; }
        public long SelectedRackId { get; set; }
        public long SelectedUnitId { get; set; }
        public MsrVeTreeSelection MsrVeSelection;
        public MsrSiteNetworkSubTab SiteNetworkSubTab { get; set; } = MsrSiteNetworkSubTab.VlansAndTraffic;
        public bool FocusSiteTunnels { get; set; }
        public string SelectedGroupName { get; set; } = string.Empty;
        public bool HasExplicitGroupSelection { get; set; }
        public MsrGroupSubTab GroupSubTab { get; set; } = MsrGroupSubTab.Members;
        public MsrMonitoringSubTab MonitoringSubTab { get; set; } = MsrMonitoringSubTab.HealthAndTriage;
        public string MonitoringGroupFilter { get; set; } = string.Empty;
        public long MonitoringHostFilterRefId { get; set; }
        public MsrVmTriageFilter MonitoringVmFilter { get; set; } = MsrVmTriageFilter.All;
        public MsrContractsSubTab ContractsSubTab { get; set; } = MsrContractsSubTab.Active;
        public MsrResearchSubTab ResearchSubTab { get; set; } = MsrResearchSubTab.TechTree;
        public MsrTradingSubTab TradingSubTab { get; set; } = MsrTradingSubTab.SupplyCatalog;
        public string SelectedTradingRouteId { get; set; } = "recurso_ores";
        public long SelectedTradingPadRefId { get; set; }
        public int SelectedContractId { get; set; }

        public bool HasUpLinkedSites
        {
            get
            {
                for (int i = 0; i < LinkedSites.Count; i++)
                {
                    if (LinkedSites[i] != null && LinkedSites[i].IsUp && LinkedSites[i].Snapshot != null)
                        return true;
                }
                return false;
            }
        }

        public MsrNetworkSnapshot GetSiteSnapshot(long scopeId, bool allowPaused = false)
        {
            if (Snapshot != null && (scopeId == 0L || scopeId == Snapshot.ScopeId))
                return Snapshot;

            for (int i = 0; i < LinkedSites.Count; i++)
            {
                MsrLinkedSiteSnapshot ls = LinkedSites[i];
                if (ls == null || ls.Snapshot == null || ls.ScopeId != scopeId) continue;
                if (allowPaused || ls.IsUp)
                    return ls.Snapshot;
            }
            return null;
        }

        public MsrNetworkSnapshot GetActiveHardwareSnapshot()
        {
            if (SelectedHardwareScopeId != 0L && Snapshot != null && SelectedHardwareScopeId != Snapshot.ScopeId)
            {
                MsrNetworkSnapshot linked = GetSiteSnapshot(SelectedHardwareScopeId, allowPaused: false);
                if (linked != null)
                    return linked;
            }
            return Snapshot;
        }

        public MsrRack12U GetAnchorRackForSnapshot(MsrNetworkSnapshot snap)
        {
            if (snap == null || snap.Racks.Count == 0) return null;
            for (int i = 0; i < snap.Racks.Count; i++)
            {
                MsrRack12U r = snap.Racks[i].RackRef;
                if (r != null && !r.IsBeingDestroyed)
                    return r;
            }
            return null;
        }

        public void RequestRefresh(bool refreshWireless = false)
        {
            _requestRefresh?.Invoke(refreshWireless);
        }

        public bool ControlButton(string label, MsrButtonTone tone, float minWidth = 0f, float fixedHeight = 0f)
        {
            return ControlButton(label, tone, disabled: false, minWidth: minWidth, fixedHeight: fixedHeight);
        }

        public bool ControlButton(string label, MsrButtonTone tone, bool disabled, float minWidth = 0f, float fixedHeight = 0f)
        {
            bool clicked = MsrImGuiWidgets.ControlButton(label, tone, ViewOnly || disabled, minWidth, fixedHeight);
            if (clicked && MsrUiRuntime.IsPreviewMode && Motherboard == null)
            {
                MsrUiRuntime.OnPreviewControlAction?.Invoke(label);
                return false;
            }
            return clicked;
        }

        /// <summary>
        /// Guards non-button interactive mutations (combos, checkboxes, inline Enter submits, popup actions)
        /// when running in offline UiPreview without a live Stationeers Motherboard.
        /// Returns true if the mutation was intercepted and the caller should skip Motherboard.Send*.
        /// </summary>
        public bool GuardPreviewMutation(string actionLabel)
        {
            if (Motherboard != null) return false;
            if (MsrUiRuntime.IsPreviewMode)
                MsrUiRuntime.OnPreviewControlAction?.Invoke(actionLabel);
            return true;
        }

        // =====================================================================
        // TYPED CROSS-TAB NAVIGATION
        // =====================================================================
        public void SwitchTab(MsrConsoleTabId tab)
        {
            ActiveTab = tab;
        }

        public void InspectRack(long rackId, long unitId = 0L)
        {
            if (rackId != 0L)
            {
                if (FindRack(Snapshot, rackId) != null)
                {
                    SelectedHardwareScopeId = Snapshot != null ? Snapshot.ScopeId : 0L;
                }
                else
                {
                    for (int i = 0; i < LinkedSites.Count; i++)
                    {
                        MsrLinkedSiteSnapshot ls = LinkedSites[i];
                        if (ls != null && ls.IsUp && ls.Snapshot != null && FindRack(ls.Snapshot, rackId) != null)
                        {
                            SelectedHardwareScopeId = ls.ScopeId;
                            break;
                        }
                    }
                }
            }
            SelectedRackId = rackId;
            SelectedUnitId = unitId;
            ActiveTab = MsrConsoleTabId.Hardware;
            EnsureValidSelections();
        }

        public void InspectHostByRefId(long unitRefId)
        {
            if (unitRefId == 0L) return;
            MsrRackSnapshot rack = FindRackContainingUnit(Snapshot, unitRefId);
            if (rack != null)
            {
                InspectRack(rack.ReferenceId, unitRefId);
                return;
            }
            for (int i = 0; i < LinkedSites.Count; i++)
            {
                MsrLinkedSiteSnapshot ls = LinkedSites[i];
                if (ls == null || !ls.IsUp || ls.Snapshot == null) continue;
                MsrRackSnapshot remoteRack = FindRackContainingUnit(ls.Snapshot, unitRefId);
                if (remoteRack != null)
                {
                    InspectRack(remoteRack.ReferenceId, unitRefId);
                    return;
                }
            }
        }

        public static bool IsClusterSection(MsrVeNodeKind kind) =>
            kind == MsrVeNodeKind.ClusterRoot ||
            kind == MsrVeNodeKind.ClusterNodes ||
            kind == MsrVeNodeKind.ClusterStorage ||
            kind == MsrVeNodeKind.ClusterWorkloads ||
            kind == MsrVeNodeKind.ClusterPolicies;

        public void OpenCluster(
            string clusterName,
            MsrVeNodeKind section = MsrVeNodeKind.ClusterRoot,
            long siteScopeId = 0L)
        {
            long scope = siteScopeId != 0L ? siteScopeId : (Snapshot != null ? Snapshot.ScopeId : 0L);
            if (section == MsrVeNodeKind.ClusterVlans)
            {
                OpenSiteNetwork(scope, MsrSiteNetworkSubTab.VlansAndTraffic);
                return;
            }
            string clean = clusterName ?? string.Empty;
            if (string.IsNullOrEmpty(clean))
            {
                MsrVeSelection = new MsrVeTreeSelection
                {
                    Kind = section == MsrVeNodeKind.SiteUnassigned ? MsrVeNodeKind.SiteUnassigned : MsrVeNodeKind.SiteRoot,
                    SiteScopeId = scope,
                    ClusterName = string.Empty
                };
            }
            else
            {
                MsrVeNodeKind kind = IsClusterSection(section)
                    ? section
                    : MsrVeNodeKind.ClusterRoot;
                MsrVeSelection = new MsrVeTreeSelection
                {
                    Kind = kind,
                    SiteScopeId = scope,
                    ClusterName = clean
                };
                if (Snapshot != null && scope == Snapshot.ScopeId)
                {
                    SelectedGroupName = clean;
                    HasExplicitGroupSelection = true;
                }
            }
            _pendingGroupName = null;
            _pendingGroupFallbackOldName = null;
            _pendingGroupExpireTime = 0f;
            ActiveTab = MsrConsoleTabId.MsrVe;
        }

        public void OpenSiteNetwork(long siteScopeId = 0L, MsrSiteNetworkSubTab subTab = MsrSiteNetworkSubTab.VlansAndTraffic)
        {
            long scope = siteScopeId != 0L ? siteScopeId : (Snapshot != null ? Snapshot.ScopeId : 0L);
            MsrVeSelection = new MsrVeTreeSelection
            {
                Kind = MsrVeNodeKind.SiteFirewallAndTunnels,
                SiteScopeId = scope,
                ClusterName = string.Empty
            };
            SiteNetworkSubTab = subTab;
            FocusSiteTunnels = subTab == MsrSiteNetworkSubTab.MultiSiteTunnels;
            ActiveTab = MsrConsoleTabId.MsrVe;
        }

        public void OpenSiteSecurity(long siteScopeId = 0L, bool focusTunnels = false)
        {
            OpenSiteNetwork(
                siteScopeId,
                focusTunnels ? MsrSiteNetworkSubTab.MultiSiteTunnels : MsrSiteNetworkSubTab.FirewallAndSecurity);
        }

        public void OpenGroup(string groupName)
        {
            if (string.IsNullOrEmpty(groupName))
                OpenCluster(string.Empty, MsrVeNodeKind.SiteUnassigned, 0L);
            else
                OpenCluster(groupName, MsrVeNodeKind.ClusterRoot, 0L);
        }

        public void SelectGroupOptimistic(string targetGroupName, string previousGroupName = null, float holdSec = 2.5f)
        {
            SelectedGroupName = targetGroupName ?? string.Empty;
            HasExplicitGroupSelection = true;
            _pendingGroupName = SelectedGroupName;
            _pendingGroupFallbackOldName = previousGroupName;
            _pendingGroupExpireTime = MsrUiRuntime.UnscaledTime + holdSec;
        }

        public void OpenSecurity()
        {
            OpenSiteSecurity(0L, focusTunnels: false);
        }

        public void OpenMonitoring(MsrMonitoringSubTab subTab = MsrMonitoringSubTab.HealthAndTriage, string groupFilter = null)
        {
            MonitoringSubTab = subTab;
            if (groupFilter != null)
                MonitoringGroupFilter = groupFilter;
            ActiveTab = MsrConsoleTabId.Monitoring;
        }

        public void OpenTrading(MsrTradingSubTab subTab = MsrTradingSubTab.SupplyCatalog, string routeId = null)
        {
            TradingSubTab = subTab;
            if (!string.IsNullOrEmpty(routeId))
                SelectedTradingRouteId = routeId;
            ActiveTab = MsrConsoleTabId.Trading;
        }

        public void OpenMonitoringForHost(long hostUnitRefId, string groupFilter = null, MsrVmTriageFilter vmFilter = MsrVmTriageFilter.All)
        {
            MonitoringSubTab = MsrMonitoringSubTab.AllVms;
            MonitoringHostFilterRefId = hostUnitRefId;
            MonitoringGroupFilter = groupFilter ?? string.Empty;
            MonitoringVmFilter = vmFilter;
            ActiveTab = MsrConsoleTabId.Monitoring;
        }

        public void OpenMonitoringVms(MsrVmTriageFilter vmFilter, string groupFilter = null)
        {
            MonitoringSubTab = MsrMonitoringSubTab.AllVms;
            MonitoringHostFilterRefId = 0L;
            if (groupFilter != null)
                MonitoringGroupFilter = groupFilter;
            MonitoringVmFilter = vmFilter;
            ActiveTab = MsrConsoleTabId.Monitoring;
        }

        public void OpenContracts(MsrContractsSubTab subTab = MsrContractsSubTab.Active)
        {
            ContractsSubTab = subTab;
            ActiveTab = MsrConsoleTabId.Contracts;
        }

        public void OpenContract(int contractId)
        {
            SelectedContractId = contractId;
            ContractsSubTab = MsrContractsSubTab.Active;
            ActiveTab = MsrConsoleTabId.Contracts;
        }

        public void OpenResearch(MsrResearchSubTab subTab = MsrResearchSubTab.TechTree)
        {
            ResearchSubTab = subTab;
            ActiveTab = MsrConsoleTabId.Research;
        }

        // =====================================================================
        // SNAPSHOT LOOKUPS & COMMON MUTATION HELPERS
        // =====================================================================
        public static MsrRackSnapshot FindRack(MsrNetworkSnapshot snap, long refId)
        {
            if (snap == null) return null;
            for (int i = 0; i < snap.Racks.Count; i++)
            {
                if (snap.Racks[i].ReferenceId == refId)
                    return snap.Racks[i];
            }
            return null;
        }

        public MsrRackSnapshot FindRack(long refId) => FindRack(Snapshot, refId);

        public static MsrUnitSnapshot FindUnit(MsrRackSnapshot rack, long refId)
        {
            if (rack == null) return null;
            for (int i = 0; i < rack.Units.Count; i++)
            {
                MsrUnitSnapshot u = rack.Units[i];
                if (u.ReferenceId == refId)
                    return u;
                if (u.Blades != null)
                {
                    for (int b = 0; b < u.Blades.Length; b++)
                    {
                        if (u.Blades[b] != null && u.Blades[b].ReferenceId == refId)
                            return u.Blades[b];
                    }
                }
            }
            return null;
        }

        public static MsrRackSnapshot FindRackContainingUnit(MsrNetworkSnapshot snap, long unitRefId)
        {
            if (snap == null || unitRefId == 0L) return null;
            for (int r = 0; r < snap.Racks.Count; r++)
            {
                MsrRackSnapshot rack = snap.Racks[r];
                if (FindUnit(rack, unitRefId) != null)
                    return rack;
            }
            return null;
        }

        public MsrRackSnapshot FindRackContainingUnit(long unitRefId) => FindRackContainingUnit(Snapshot, unitRefId);

        public static MsrGroupSnapshot FindGroup(MsrNetworkSnapshot snap, string name)
        {
            if (snap == null || string.IsNullOrEmpty(name)) return null;
            for (int i = 0; i < snap.Groups.Count; i++)
            {
                if (string.Equals(snap.Groups[i].GroupName, name, StringComparison.OrdinalIgnoreCase))
                    return snap.Groups[i];
            }
            return null;
        }

        public MsrGroupSnapshot FindGroup(string name) => FindGroup(Snapshot, name);

        public MsrGroupSnapshot FindSelectedOrPendingGroup(MsrNetworkSnapshot targetSnap = null)
        {
            MsrNetworkSnapshot snap = targetSnap ?? Snapshot;
            string name = targetSnap != null && MsrVeSelection.SiteScopeId == targetSnap.ScopeId
                ? MsrVeSelection.ClusterName
                : SelectedGroupName;
            MsrGroupSnapshot grp = FindGroup(snap, name);
            if (grp != null) return grp;

            if (!string.IsNullOrEmpty(_pendingGroupName) &&
                MsrUiRuntime.UnscaledTime < _pendingGroupExpireTime &&
                !string.IsNullOrEmpty(_pendingGroupFallbackOldName))
            {
                return FindGroup(snap, _pendingGroupFallbackOldName);
            }
            return null;
        }

        public MsrRack12U GetAnchorRackForGroupOps() => GetAnchorRackForSnapshot(Snapshot);

        public void EnsureValidSelections()
        {
            if (Snapshot == null)
            {
                SelectedHardwareScopeId = 0L;
                SelectedRackId = 0L;
                SelectedUnitId = 0L;
                SelectedGroupName = string.Empty;
                MsrVeSelection = default;
                return;
            }

            if (SelectedHardwareScopeId == 0L ||
                (SelectedHardwareScopeId != Snapshot.ScopeId && GetSiteSnapshot(SelectedHardwareScopeId, allowPaused: false) == null))
            {
                SelectedHardwareScopeId = Snapshot.ScopeId;
            }

            if (!string.IsNullOrEmpty(_pendingGroupName) &&
                (MsrUiRuntime.UnscaledTime >= _pendingGroupExpireTime || FindGroup(_pendingGroupName) != null))
            {
                _pendingGroupName = null;
                _pendingGroupFallbackOldName = null;
                _pendingGroupExpireTime = 0f;
            }

            if (!HasExplicitGroupSelection)
            {
                SelectedGroupName = Snapshot.Groups.Count > 0 ? Snapshot.Groups[0].GroupName : string.Empty;
            }
            else if (!string.IsNullOrEmpty(SelectedGroupName) && FindGroup(SelectedGroupName) == null)
            {
                bool awaitingPending = !string.IsNullOrEmpty(_pendingGroupName) &&
                                       MsrUiRuntime.UnscaledTime < _pendingGroupExpireTime &&
                                       string.Equals(SelectedGroupName, _pendingGroupName, StringComparison.OrdinalIgnoreCase);
                if (!awaitingPending)
                    SelectedGroupName = Snapshot.Groups.Count > 0 ? Snapshot.Groups[0].GroupName : string.Empty;
            }

            // Ensure MSR-VE tree selection points to an existing site & cluster
            if (MsrVeSelection.SiteScopeId == 0L && MsrVeSelection.Kind != MsrVeNodeKind.DatacenterRoot)
            {
                MsrVeSelection = new MsrVeTreeSelection
                {
                    Kind = Snapshot.Groups.Count > 0 ? MsrVeNodeKind.ClusterRoot : MsrVeNodeKind.SiteRoot,
                    SiteScopeId = Snapshot.ScopeId,
                    ClusterName = Snapshot.Groups.Count > 0 ? Snapshot.Groups[0].GroupName : string.Empty
                };
            }
            else if (MsrVeSelection.Kind != MsrVeNodeKind.DatacenterRoot)
            {
                MsrNetworkSnapshot selSite = GetSiteSnapshot(MsrVeSelection.SiteScopeId, allowPaused: true);
                if (selSite == null)
                {
                    MsrVeSelection = new MsrVeTreeSelection
                    {
                        Kind = MsrVeNodeKind.SiteRoot,
                        SiteScopeId = Snapshot.ScopeId,
                        ClusterName = string.Empty
                    };
                }
                else if (IsClusterSection(MsrVeSelection.Kind))
                {
                    bool awaitingPending = selSite == Snapshot &&
                                           !string.IsNullOrEmpty(_pendingGroupName) &&
                                           MsrUiRuntime.UnscaledTime < _pendingGroupExpireTime &&
                                           string.Equals(MsrVeSelection.ClusterName, _pendingGroupName, StringComparison.OrdinalIgnoreCase);
                    if (!awaitingPending && FindGroup(selSite, MsrVeSelection.ClusterName) == null)
                    {
                        if (selSite.Groups.Count > 0)
                            MsrVeSelection.ClusterName = selSite.Groups[0].GroupName;
                        else
                        {
                            MsrVeSelection.Kind = MsrVeNodeKind.SiteRoot;
                            MsrVeSelection.ClusterName = string.Empty;
                        }
                    }
                }
            }

            if (!string.IsNullOrEmpty(MonitoringGroupFilter) && FindGroup(MonitoringGroupFilter) == null)
            {
                bool awaitingPendingFilter = !string.IsNullOrEmpty(_pendingGroupName) &&
                                             MsrUiRuntime.UnscaledTime < _pendingGroupExpireTime &&
                                             string.Equals(MonitoringGroupFilter, _pendingGroupName, StringComparison.OrdinalIgnoreCase);
                bool matchLinked = false;
                if (!awaitingPendingFilter)
                {
                    for (int i = 0; i < LinkedSites.Count; i++)
                    {
                        MsrLinkedSiteSnapshot ls = LinkedSites[i];
                        if (ls != null && ls.IsUp && ls.Snapshot != null && FindGroup(ls.Snapshot, MonitoringGroupFilter) != null)
                        {
                            matchLinked = true;
                            break;
                        }
                    }
                }
                if (!awaitingPendingFilter && !matchLinked)
                    MonitoringGroupFilter = string.Empty;
            }

            if (MonitoringHostFilterRefId != 0L)
            {
                bool hostExists = FindRackContainingUnit(Snapshot, MonitoringHostFilterRefId) != null;
                if (!hostExists)
                {
                    for (int i = 0; i < LinkedSites.Count; i++)
                    {
                        MsrLinkedSiteSnapshot ls = LinkedSites[i];
                        if (ls != null && ls.IsUp && ls.Snapshot != null && FindRackContainingUnit(ls.Snapshot, MonitoringHostFilterRefId) != null)
                        {
                            hostExists = true;
                            break;
                        }
                    }
                }
                if (!hostExists)
                    MonitoringHostFilterRefId = 0L;
            }

            MsrNetworkSnapshot hwSnap = GetActiveHardwareSnapshot();
            if (hwSnap == null || hwSnap.Racks.Count == 0)
            {
                SelectedRackId = 0L;
                SelectedUnitId = 0L;
                return;
            }

            MsrRackSnapshot rack = FindRack(hwSnap, SelectedRackId);
            if (rack == null)
            {
                rack = hwSnap.Racks[0];
                SelectedRackId = rack.ReferenceId;
            }

            if (rack.Units.Count == 0)
                SelectedUnitId = 0L;
            else if (FindUnit(rack, SelectedUnitId) == null)
                SelectedUnitId = rack.Units[0].ReferenceId;
        }

        public static string GetInitialRenameText(Thing target)
        {
            if (target == null || target.IsBeingDestroyed) return string.Empty;
            return DiegeticLabelKit.TryGetCustomLabel(target, out string custom)
                ? custom
                : (target.DisplayName ?? string.Empty);
        }

        public void CommitThingRename(Thing target, string newName, bool refreshNow = true)
        {
            if (target != null && !target.IsBeingDestroyed && Motherboard != null)
            {
                Motherboard.SendRenameThing(target, newName, refreshNow: refreshNow);
                if (refreshNow)
                    RequestRefresh();
            }
        }

        public void FlushMonitorRefresh()
        {
            Motherboard?.RefreshMonitorNow(force: true);
            RequestRefresh();
        }

        public void ResetForNewComputer()
        {
            LinkedSites.Clear();
            SelectedHardwareScopeId = 0L;
            SelectedRackId = 0L;
            SelectedUnitId = 0L;
            MsrVeSelection = default;
            SiteNetworkSubTab = MsrSiteNetworkSubTab.VlansAndTraffic;
            FocusSiteTunnels = false;
            SelectedGroupName = string.Empty;
            HasExplicitGroupSelection = false;
            GroupSubTab = MsrGroupSubTab.Members;
            ResearchSubTab = MsrResearchSubTab.TechTree;
            SelectedContractId = 0;
            MonitoringSubTab = MsrMonitoringSubTab.HealthAndTriage;
            MonitoringGroupFilter = string.Empty;
            MonitoringHostFilterRefId = 0L;
            MonitoringVmFilter = MsrVmTriageFilter.All;
            Telemetry.Clear();
            TelemetryPopup?.Close();
            HardwareAssignPopup?.Close();
            ClusterCreatePopup?.Close();
            ZpoolCreatePopup?.Close();
            ZpoolTopologyPopup?.Close();
            ZpoolReplicationPopup?.Close();
            GuidePopup?.Close();
            AutoNamePopup?.Close();
            ContractDeployPopup?.Reset();
            HostMigratePopup?.Close();
            _pendingGroupName = null;
            _pendingGroupFallbackOldName = null;
            _pendingGroupExpireTime = 0f;
        }

        public void DrawNoRacksNotice()
        {
            if (Snapshot == null) return;
            MsrImGuiWidgets.InfoBox(
                "NoRacksNotice",
                Snapshot.HasDataNetwork ? "No 12U Server Racks detected on this Data Cable network" : "Computer Data port is not connected to a Cable Network",
                "Wire a Data Cable from this Computer to the rear-right DATA port of one or more 12U Server Racks. Separate Computers on separate Data Cable networks control completely independent datacenter zones.",
                MsrImGuiStyle.StatusWarn,
                badgeText: "NO RACKS");
        }
    }
}
