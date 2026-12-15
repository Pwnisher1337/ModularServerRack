using System;
using Assets.Scripts.Objects;
using ModularServerRack.Models;
using UnityEngine;

namespace ModularServerRack.UI
{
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
        }

        public MsrRackControlMotherboard Motherboard { get; internal set; }
        public MsrNetworkSnapshot Snapshot { get; internal set; }
        public bool IsLaptop => Motherboard != null && Motherboard.IsLaptopHost;
        public bool ViewOnly { get; internal set; }
        public string ViewOnlyReason { get; internal set; } = string.Empty;

        public MsrConsoleTabId ActiveTab { get; internal set; } = MsrConsoleTabId.Overview;
        public long SelectedRackId { get; set; }
        public long SelectedUnitId { get; set; }
        public string SelectedGroupName { get; set; } = string.Empty;
        public bool HasExplicitGroupSelection { get; set; }
        public MsrGroupSubTab GroupSubTab { get; set; } = MsrGroupSubTab.Members;
        public MsrContractsSubTab ContractsSubTab { get; set; } = MsrContractsSubTab.Active;
        public MsrResearchSubTab ResearchSubTab { get; set; } = MsrResearchSubTab.TechTree;
        public int SelectedContractId { get; set; }
        public string WorkloadsGroupFilter { get; set; } = string.Empty;

        public void RequestRefresh(bool refreshWireless = false)
        {
            _requestRefresh?.Invoke(refreshWireless);
        }

        public bool ControlButton(string label, MsrButtonTone tone, float minWidth = 0f)
        {
            return MsrImGuiWidgets.ControlButton(label, tone, ViewOnly, minWidth);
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
            SelectedRackId = rackId;
            SelectedUnitId = unitId;
            ActiveTab = MsrConsoleTabId.RacksAndServers;
            EnsureValidSelections();
        }

        public void InspectHostByRefId(long unitRefId)
        {
            if (unitRefId == 0L) return;
            MsrRackSnapshot rack = FindRackContainingUnit(unitRefId);
            if (rack != null)
                InspectRack(rack.ReferenceId, unitRefId);
        }

        public void OpenGroup(string groupName)
        {
            SelectedGroupName = groupName ?? string.Empty;
            HasExplicitGroupSelection = true;
            _pendingGroupName = null;
            _pendingGroupFallbackOldName = null;
            _pendingGroupExpireTime = 0f;
            ActiveTab = MsrConsoleTabId.Groups;
        }

        public void SelectGroupOptimistic(string targetGroupName, string previousGroupName = null, float holdSec = 2.5f)
        {
            SelectedGroupName = targetGroupName ?? string.Empty;
            HasExplicitGroupSelection = true;
            _pendingGroupName = SelectedGroupName;
            _pendingGroupFallbackOldName = previousGroupName;
            _pendingGroupExpireTime = Time.unscaledTime + holdSec;
        }

        public void OpenSecurity()
        {
            ActiveTab = MsrConsoleTabId.Security;
        }

        public void OpenWorkloads(string groupFilter = null)
        {
            if (groupFilter != null)
                WorkloadsGroupFilter = groupFilter;
            ActiveTab = MsrConsoleTabId.Workloads;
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
        public MsrRackSnapshot FindRack(long refId)
        {
            if (Snapshot == null) return null;
            for (int i = 0; i < Snapshot.Racks.Count; i++)
            {
                if (Snapshot.Racks[i].ReferenceId == refId)
                    return Snapshot.Racks[i];
            }
            return null;
        }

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

        public MsrRackSnapshot FindRackContainingUnit(long unitRefId)
        {
            if (Snapshot == null || unitRefId == 0L) return null;
            for (int r = 0; r < Snapshot.Racks.Count; r++)
            {
                MsrRackSnapshot rack = Snapshot.Racks[r];
                if (FindUnit(rack, unitRefId) != null)
                    return rack;
            }
            return null;
        }

        public MsrGroupSnapshot FindGroup(string name)
        {
            if (Snapshot == null || string.IsNullOrEmpty(name)) return null;
            for (int i = 0; i < Snapshot.Groups.Count; i++)
            {
                if (string.Equals(Snapshot.Groups[i].GroupName, name, StringComparison.OrdinalIgnoreCase))
                    return Snapshot.Groups[i];
            }
            return null;
        }

        public MsrGroupSnapshot FindSelectedOrPendingGroup()
        {
            MsrGroupSnapshot grp = FindGroup(SelectedGroupName);
            if (grp != null) return grp;

            if (!string.IsNullOrEmpty(_pendingGroupName) &&
                Time.unscaledTime < _pendingGroupExpireTime &&
                !string.IsNullOrEmpty(_pendingGroupFallbackOldName))
            {
                return FindGroup(_pendingGroupFallbackOldName);
            }
            return null;
        }

        public MsrRack12U GetAnchorRackForGroupOps()
        {
            if (Snapshot == null || Snapshot.Racks.Count == 0) return null;
            for (int i = 0; i < Snapshot.Racks.Count; i++)
            {
                var r = Snapshot.Racks[i].RackRef;
                if (r != null && !r.IsBeingDestroyed)
                    return r;
            }
            return null;
        }

        public void EnsureValidSelections()
        {
            if (Snapshot == null)
            {
                SelectedRackId = 0L;
                SelectedUnitId = 0L;
                SelectedGroupName = string.Empty;
                return;
            }

            if (!string.IsNullOrEmpty(_pendingGroupName) &&
                (Time.unscaledTime >= _pendingGroupExpireTime || FindGroup(_pendingGroupName) != null))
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
                                       Time.unscaledTime < _pendingGroupExpireTime &&
                                       string.Equals(SelectedGroupName, _pendingGroupName, StringComparison.OrdinalIgnoreCase);
                if (!awaitingPending)
                    SelectedGroupName = Snapshot.Groups.Count > 0 ? Snapshot.Groups[0].GroupName : string.Empty;
            }

            if (!string.IsNullOrEmpty(WorkloadsGroupFilter) && FindGroup(WorkloadsGroupFilter) == null)
            {
                bool awaitingPendingFilter = !string.IsNullOrEmpty(_pendingGroupName) &&
                                             Time.unscaledTime < _pendingGroupExpireTime &&
                                             string.Equals(WorkloadsGroupFilter, _pendingGroupName, StringComparison.OrdinalIgnoreCase);
                if (!awaitingPendingFilter)
                    WorkloadsGroupFilter = string.Empty;
            }

            if (Snapshot.Racks.Count == 0)
            {
                SelectedRackId = 0L;
                SelectedUnitId = 0L;
                return;
            }

            MsrRackSnapshot rack = FindRack(SelectedRackId);
            if (rack == null)
            {
                rack = Snapshot.Racks[0];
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

        public void CommitThingRename(Thing target, string newName)
        {
            if (target != null && !target.IsBeingDestroyed && Motherboard != null)
            {
                Motherboard.SendRenameThing(target, newName);
                RequestRefresh();
            }
        }

        public void ResetForNewComputer()
        {
            SelectedRackId = 0L;
            SelectedUnitId = 0L;
            SelectedGroupName = string.Empty;
            HasExplicitGroupSelection = false;
            GroupSubTab = MsrGroupSubTab.Members;
            ResearchSubTab = MsrResearchSubTab.TechTree;
            SelectedContractId = 0;
            WorkloadsGroupFilter = string.Empty;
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
