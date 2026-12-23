using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Prioritized Datacenter NOC Incident / Attention Feed on the Overview dashboard.
    /// Collapses to a slim green nominal bar when healthy; expands into an actionable alert
    /// table with 1-click jumps to the exact Rack, Group, Contract, or Research tab when issues exist.
    /// </summary>
    internal sealed class MsrOverviewIncidentsView
    {
        private enum IncidentSeverity
        {
            Critical = 0,
            Warning = 1,
            Action = 2
        }

        private readonly struct NocIncident
        {
            public readonly IncidentSeverity Severity;
            public readonly string Badge;
            public readonly Vector4 Color;
            public readonly string Message;
            public readonly string ActionLabel;
            public readonly Action<MsrConsoleContext> OnAction;

            public NocIncident(
                IncidentSeverity severity,
                string badge,
                Vector4 color,
                string message,
                string actionLabel,
                Action<MsrConsoleContext> onAction)
            {
                Severity = severity;
                Badge = badge;
                Color = color;
                Message = message;
                ActionLabel = actionLabel;
                OnAction = onAction;
            }
        }

        private sealed class IncidentSeverityComparer : IComparer<NocIncident>
        {
            public int Compare(NocIncident a, NocIncident b) => a.Severity.CompareTo(b.Severity);
        }

        private static readonly IncidentSeverityComparer SeverityComparer = new IncidentSeverityComparer();

        private const int DefaultVisibleRows = 3;
        private bool _showAll;
        private readonly List<NocIncident> _incidents = new List<NocIncident>();
        private readonly HashSet<string> _groupsWithFullVdevScratch = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _seenPoolsScratch = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private MsrNetworkSnapshot _lastSnapRef;
        private int _lastSnapFingerprint;
        private int _lastHypRev = -1;
        private int _lastRdRev = -1;
        private int _lastTrdRev = -1;
        private int _lastContractCount = -1;
        private long _lastAccountCredits = long.MinValue;

        public int TotalCount => _incidents.Count;
        public int CriticalCount { get; private set; }
        public int WarningCount { get; private set; }

        public void Reset()
        {
            _showAll = false;
            _incidents.Clear();
            CriticalCount = 0;
            WarningCount = 0;
            _lastSnapRef = null;
            _lastHypRev = -1;
            _lastRdRev = -1;
            _lastTrdRev = -1;
            _lastContractCount = -1;
            _lastAccountCredits = long.MinValue;
        }

        public void Collect(MsrNetworkSnapshot snap, List<MsrActiveContract> contracts)
        {
            if (snap == null)
            {
                _incidents.Clear();
                CriticalCount = 0;
                WarningCount = 0;
                _lastSnapRef = null;
                return;
            }

            int snapFp = snap.StateFingerprint;
            int hypRev = MsrHypervisorEngine.StateRevision;
            int rdRev = MsrResearchEngine.ResearchRevision;
            int trdRev = MsrTradingEngine.TradingRevision;
            int cCnt = contracts != null ? contracts.Count : 0;
            long credits = MsrHypervisorEngine.AccountCredits;

            if (ReferenceEquals(snap, _lastSnapRef) &&
                snapFp == _lastSnapFingerprint &&
                hypRev == _lastHypRev &&
                rdRev == _lastRdRev &&
                trdRev == _lastTrdRev &&
                cCnt == _lastContractCount &&
                credits == _lastAccountCredits)
            {
                return;
            }

            _lastSnapRef = snap;
            _lastSnapFingerprint = snapFp;
            _lastHypRev = hypRev;
            _lastRdRev = rdRev;
            _lastTrdRev = trdRev;
            _lastContractCount = cCnt;
            _lastAccountCredits = credits;

            _incidents.Clear();
            CriticalCount = 0;
            WarningCount = 0;

            // 0. Non-Destructive Bridged Network Hold (highest priority — accidental cable touch vs explicit merge)
            if (snap.SdnDiagnostics.HasPendingBridgeMerge)
            {
                string bridgedDesc = !string.IsNullOrEmpty(snap.SdnDiagnostics.BridgedNetworksSummary)
                    ? snap.SdnDiagnostics.BridgedNetworksSummary
                    : $"{snap.SdnDiagnostics.BridgedEstablishedScopes.Count} established networks";
                Add(new NocIncident(
                    IncidentSeverity.Critical,
                    "BRIDGED NET",
                    MsrImGuiStyle.StatusErr,
                    $"Bridged cable detected: {bridgedDesc} — Auto-DRS & onboarding paused (nothing overwritten). Cut bridging wire to separate, or merge permanently.",
                    "Merge...",
                    c => c.NetworkMergePopup.Open(c.Snapshot)));
            }

            // 1. SLA Debt
            if (MsrHypervisorEngine.AccountCredits < 0L)
            {
                Add(new NocIncident(
                    IncidentSeverity.Critical,
                    "SLA DEBT",
                    MsrImGuiStyle.StatusErr,
                    $"Account owes {-MsrHypervisorEngine.AccountCredits:N0} Cr in unpaid SLA breach damages — payouts go to debt until settled.",
                    "Settle",
                    c => c.OpenContracts(MsrContractsSubTab.Active)));
            }

            // 1B. Stalled or Clearance-Waiting Orbital Freight Shuttles
            var activeShuttles = MsrTradingEngine.ActiveDeliveries;
            for (int i = 0; i < activeShuttles.Count; i++)
            {
                MsrFreightDelivery del = activeShuttles[i];
                if (del == null || !del.IsActive) continue;
                if (del.NetworkScopeId != 0L && snap.ScopeId != 0L && del.NetworkScopeId != snap.ScopeId) continue;

                string rid = del.RouteId;
                int delId = del.DeliveryId;
                if (del.IsAwaitingClearance)
                {
                    string badge = del.HoldingAtTaxiTile ? "TAXI HOLD"
                                 : del.Phase == MsrFreightDeliveryPhase.HoldingOrbit ? "ORBIT HOLD"
                                 : "READY LIFTOFF";
                    string actLbl = del.Phase == MsrFreightDeliveryPhase.AwaitingDeparture ? "Clear Liftoff"
                                  : (del.HoldingAtTaxiTile ? "Clear Hold" : "Clear Land");
                    Add(new NocIncident(
                        IncidentSeverity.Action,
                        badge,
                        MsrImGuiStyle.AccentOrange,
                        $"Freight shuttle '{del.FactionName}' on '{del.PadName}': {del.StatusNote}",
                        actLbl,
                        c =>
                        {
                            if (c.ViewOnly)
                            {
                                c.OpenTrading(MsrTradingSubTab.SupplyCatalog, rid);
                                return;
                            }
                            if (!c.GuardPreviewMutation(actLbl))
                            {
                                if (c.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
                                    c.Motherboard.SendGrantShuttleClearance(delId);
                                else
                                    MsrTradingEngine.GrantShuttleClearance(delId, out _);
                                c.RequestRefresh();
                            }
                        }));
                    continue;
                }

                if (!del.IsStalled) continue;
                string stallBadge = del.Phase == MsrFreightDeliveryPhase.PausedVendingFull ? "VENDING FULL"
                                  : del.Phase == MsrFreightDeliveryPhase.PausedAtmosphere ? "HANGAR ATMOS"
                                  : "PIPE FULL";
                Add(new NocIncident(
                    IncidentSeverity.Warning,
                    stallBadge,
                    MsrImGuiStyle.StatusWarn,
                    $"Freight shuttle '{del.FactionName}' on '{del.PadName}' stalled ({del.DeliveredUnits}/{del.TotalUnits}): {del.StatusNote}",
                    "Trading",
                    c => c.OpenTrading(MsrTradingSubTab.SupplyCatalog, rid)));
            }

            // 2. Contract SLA / Floor / Degraded / Pending Orders
            if (contracts != null)
            {
                for (int i = 0; i < contracts.Count; i++)
                {
                    MsrActiveContract con = contracts[i];
                    int cid = con.ContractId;

                    if (con.AwaitingReplicaFailover)
                    {
                        string conGrp = con.GroupName;
                        Add(new NocIncident(
                            IncidentSeverity.Critical,
                            "REPLICA FAILOVER",
                            MsrImGuiStyle.StatusErr,
                            $"'{con.Title}' ({conGrp}) lost its Primary zpool — local ZFS Replica is ready! Open Storage to Failover (~4s RTO).",
                            "Storage",
                            c => c.OpenCluster(conGrp, MsrVeNodeKind.ClusterStorage, c.Snapshot != null ? c.Snapshot.ScopeId : 0L)));
                    }
                    else if (con.HasAnyVolumeNeedingResync)
                    {
                        string conGrp = con.GroupName;
                        Add(new NocIncident(
                            IncidentSeverity.Critical,
                            "VOLUME LOST",
                            MsrImGuiStyle.StatusErr,
                            $"'{con.Title}' ({conGrp}) lost a storage volume — replace failed SSDs and Resync from WAN (35%).",
                            "Storage",
                            c => c.OpenCluster(conGrp, MsrVeNodeKind.ClusterStorage, c.Snapshot != null ? c.Snapshot.ScopeId : 0L)));
                    }
                    else if (con.IsDedicatedFloorBreached)
                    {
                        Add(new NocIncident(
                            IncidentSeverity.Critical,
                            "FLOOR BREACH",
                            MsrImGuiStyle.StatusErr,
                            $"'{con.Title}' on Group '{con.GroupName}' fell below its Dedicated Hardware Floor (payout suspended).",
                            "Inspect",
                            c => c.OpenContract(cid)));
                    }
                    else if (con.Mode == MsrWorkloadMode.SlaContinuous && con.SlaHealth < MsrHypervisorEngine.SlaPayoutMinHealth)
                    {
                        Add(new NocIncident(
                            IncidentSeverity.Critical,
                            con.SlaHealth < 50f ? "SLA BREACH" : "SLA RISK",
                            MsrImGuiStyle.StatusErr,
                            $"'{con.Title}' ({con.GroupName}) at {con.SlaHealth:F0}% SLA — {con.HealthNote}",
                            "Inspect",
                            c => c.OpenContract(cid)));
                    }
                    else if (con.Mode == MsrWorkloadMode.BatchJob && con.Phase == MsrContractPhase.Running &&
                             !string.IsNullOrEmpty(con.HealthNote) &&
                             (con.HealthNote.Contains("Rolled back") || con.HealthNote.Contains("stalled")))
                    {
                        Add(new NocIncident(
                            IncidentSeverity.Critical,
                            "BATCH FAULT",
                            MsrImGuiStyle.StatusErr,
                            $"'{con.Title}' ({con.GroupName}): {con.HealthNote}",
                            "Inspect",
                            c => c.OpenContract(cid)));
                    }
                    else if (con.Phase == MsrContractPhase.Running && con.RunningVmCount < con.ActiveVmCount)
                    {
                        Add(new NocIncident(
                            IncidentSeverity.Warning,
                            "DEGRADED",
                            MsrImGuiStyle.StatusWarn,
                            $"'{con.Title}' ({con.GroupName}): {con.RunningVmCount}/{con.ActiveVmCount} VMs online — {con.HealthNote}",
                            "Inspect",
                            c => c.OpenContract(cid)));
                    }
                    else if (con.Phase == MsrContractPhase.Running && con.WorstVmDelayMs > 20f)
                    {
                        bool critDelay = con.Archetype == MsrWorkloadArchetype.LatencyCritical || con.WorstVmDelayMs > 45f;
                        Add(new NocIncident(
                            critDelay ? IncidentSeverity.Critical : IncidentSeverity.Warning,
                            "VM DELAY",
                            critDelay ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn,
                            $"'{con.Title}' ({con.GroupName}): VM scheduling/SAN delay at {con.WorstVmDelayMs:F0} ms.",
                            "Inspect",
                            c => c.OpenContract(cid)));
                    }

                    if (con.PendingOrder != null)
                    {
                        MsrChangeOrder ord = con.PendingOrder;
                        string ordTag = ord.IsScaleUp ? "SCALE-UP" : "SCALE-DOWN";
                        Add(new NocIncident(
                            IncidentSeverity.Action,
                            ordTag,
                            ord.IsScaleUp ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.AccentCyan,
                            $"'{con.Title}' ({con.GroupName}): {ord.Reason}",
                            "Resolve",
                            c => c.OpenContract(cid)));
                    }

                    if (con.RenewalState == MsrRenewalState.OfferPending && con.Phase != MsrContractPhase.Terminating)
                    {
                        float renewMkt = con.RenewalProposedMarketMult > 0.01f
                            ? con.RenewalProposedMarketMult
                            : MsrGlobalMarketEngine.GetPathMarketMultiplier(con.Path);
                        float effRenew = renewMkt * MsrGlobalMarketEngine.GetLiveReputationYieldMultiplier(con.Path);
                        Add(new NocIncident(
                            IncidentSeverity.Action,
                            "RENEWAL",
                            MsrImGuiStyle.AccentOrange,
                            $"'{con.Title}' ({con.GroupName}): matures in {MsrCalendarAndMarketMath.FormatDaysShort(con.TermRemainingSeconds)} — renew +{con.RenewalProposedTermDays}d @ {renewMkt:F2}x ({effRenew:F2}x eff).",
                            "Respond",
                            c => c.OpenContract(cid)));
                    }
                }
            }

            // 3. Rack Environmental / Thermal / Power Faults
            for (int i = 0; i < snap.Racks.Count; i++)
            {
                MsrRackSnapshot r = snap.Racks[i];
                long rid = r.ReferenceId;
                if (r.IsOnline && !r.IsInSealedRoom)
                {
                    Add(new NocIncident(
                        IncidentSeverity.Critical,
                        "NO ROOM",
                        MsrImGuiStyle.StatusErr,
                        $"Rack '{r.DisplayName}' is outside a sealed pressurized room — servers halted.",
                        "Inspect",
                        c => c.InspectRack(rid)));
                }
                else if (r.IsOnline && r.IsLowPressureShutdown)
                {
                    Add(new NocIncident(
                        IncidentSeverity.Critical,
                        "LOW AIR",
                        MsrImGuiStyle.StatusErr,
                        $"Rack '{r.DisplayName}' halted at {r.AmbientPressureKpa:F0} kPa (requires >= 20 kPa).",
                        "Inspect",
                        c => c.InspectRack(rid)));
                }
                else if (r.IsThermalShutdown)
                {
                    Add(new NocIncident(
                        IncidentSeverity.Critical,
                        "OVERHEAT",
                        MsrImGuiStyle.StatusErr,
                        $"Rack '{r.DisplayName}' hit thermal shutdown ({r.ChassisTempC:F1}°C > 75°C).",
                        "Inspect",
                        c => c.InspectRack(rid)));
                }
                else if (r.HasPowerFault)
                {
                    Add(new NocIncident(
                        IncidentSeverity.Critical,
                        "NO PWR",
                        MsrImGuiStyle.StatusErr,
                        $"Rack '{r.DisplayName}' is switched ON but has insufficient electrical power.",
                        "Inspect",
                        c => c.InspectRack(rid)));
                }
                else if (r.ThermalStatus == MsrThermalStatus.Throttling)
                {
                    Add(new NocIncident(
                        IncidentSeverity.Warning,
                        "THROTTLE",
                        MsrImGuiStyle.StatusWarn,
                        $"Rack '{r.DisplayName}' is thermally throttling at {r.ChassisTempC:F1}°C — increase room cooling.",
                        "Inspect",
                        c => c.InspectRack(rid)));
                }
            }

            // 3b. Storage Array Faults (per-server isolation)
            _groupsWithFullVdevScratch.Clear();
            for (int g = 0; g < snap.Groups.Count; g++)
            {
                MsrGroupSnapshot gs = snap.Groups[g];
                string gName = gs.GroupName;
                for (int mi = 0; mi < gs.Members.Count; mi++)
                {
                    MsrGroupMemberSnapshot gm = gs.Members[mi];
                    MsrUnitSnapshot u = gm.Unit;
                    if (u == null || u.Kind != MsrUnitKind.Storage2U) continue;
                    long uRid = gm.Rack != null ? gm.Rack.ReferenceId : 0L;
                    long uUid = u.ReferenceId;
                    if (u.ArrayHealth == MsrArrayHealth.Offline)
                    {
                        Add(new NocIncident(
                            IncidentSeverity.Critical,
                            "VDEV FAULTED",
                            MsrImGuiStyle.StatusErr,
                            $"VDEV '{u.DisplayName}' ({gName}): {MsrStorageArrayMath.FormatRaidModeShort(u.ArrayMode)} VDEV faulted.",
                            "Storage",
                            c => c.OpenCluster(gName, MsrVeNodeKind.ClusterStorage, c.Snapshot != null ? c.Snapshot.ScopeId : 0L)));
                    }
                    else if (u.ArrayIsSanFull)
                    {
                        _groupsWithFullVdevScratch.Add(gName);
                        float uUsable = u.ArrayUsableTb > 0.01f ? u.ArrayUsableTb : u.Specs.StorageTb;
                        Add(new NocIncident(
                            IncidentSeverity.Critical,
                            "ZPOOL FULL",
                            MsrImGuiStyle.StatusErr,
                            $"VDEV '{u.DisplayName}' ({gName}) is 100% full ({MsrHardwareSpecs.FormatStorageTb(u.ArrayLiveUsedTb)} / {MsrHardwareSpecs.FormatStorageTb(uUsable)}) — add SSDs or another 2U VDEV.",
                            "Storage",
                            c => c.OpenCluster(gName, MsrVeNodeKind.ClusterStorage, c.Snapshot != null ? c.Snapshot.ScopeId : 0L)));
                    }
                    else if (u.ArrayHealth == MsrArrayHealth.Degraded)
                    {
                        Add(new NocIncident(
                            IncidentSeverity.Warning,
                            "VDEV DEGRADED",
                            MsrImGuiStyle.StatusWarn,
                            $"VDEV '{u.DisplayName}' ({gName}) is running degraded — replace failed SSD to resilver.",
                            uRid != 0L ? "Inspect" : "Storage",
                            uRid != 0L
                                ? (Action<MsrConsoleContext>)(c => c.InspectRack(uRid, uUid))
                                : (c => c.OpenCluster(gName, MsrVeNodeKind.ClusterStorage, c.Snapshot != null ? c.Snapshot.ScopeId : 0L))));
                    }
                }

                // Stage 2 ZFS Replication stale & Stage 3 HA degraded alerts per zpool
                _seenPoolsScratch.Clear();
                for (int mi = 0; mi < gs.Members.Count; mi++)
                {
                    MsrUnitSnapshot u = gs.Members[mi].Unit;
                    if (u == null || u.Kind != MsrUnitKind.Storage2U) continue;
                    string pk = MsrStorageArrayMath.SanitizePoolName(u.ArrayPoolName);
                    if (!_seenPoolsScratch.Add(pk)) continue;
                    string pDisp = MsrStorageArrayMath.FormatPoolDisplayName(pk);

                    MsrZpoolReplicationState repl = MsrHypervisorEngine.FindReplicationState(snap.ScopeId, gName, pk);
                    if (repl != null && repl.IsPausedStale)
                    {
                        Add(new NocIncident(
                            IncidentSeverity.Warning,
                            "REPLICA STALE",
                            MsrImGuiStyle.StatusWarn,
                            $"ZPool '{pDisp}' ({gName}) replication to '{MsrStorageArrayMath.FormatPoolDisplayName(repl.ReplicaPoolName)}' is paused/stale.",
                            "Storage",
                            c => c.OpenCluster(gName, MsrVeNodeKind.ClusterStorage, c.Snapshot != null ? c.Snapshot.ScopeId : 0L)));
                    }

                    MsrStoragePoolRedundancyMode rMode = MsrHypervisorEngine.GetStoragePoolRedundancyMode(snap.ScopeId, gName, pk);
                    if (rMode != MsrStoragePoolRedundancyMode.SingleHostOpenZfs)
                    {
                        int rf = MsrStorageHaMirrorMath.GetReplicationFactor(rMode);
                        int onlineShelves = 0;
                        for (int mj = 0; mj < gs.Members.Count; mj++)
                        {
                            MsrGroupMemberSnapshot gm2 = gs.Members[mj];
                            MsrUnitSnapshot u2 = gm2.Unit;
                            if (u2 == null || u2.Kind != MsrUnitKind.Storage2U) continue;
                            if (!string.Equals(MsrStorageArrayMath.SanitizePoolName(u2.ArrayPoolName), pk, StringComparison.OrdinalIgnoreCase)) continue;
                            if (u2.IsInMaintenance || u2.IsDraining || u2.ArrayHealth == MsrArrayHealth.Offline) continue;
                            if (gm2.Rack != null && (!gm2.Rack.IsOnline || gm2.Rack.IsHalted)) continue;
                            if ((u2.ArrayUsableTb > 0.01f ? u2.ArrayUsableTb : u2.Specs.StorageTb) > 0.05f) onlineShelves++;
                        }
                        if (onlineShelves < rf)
                        {
                            Add(new NocIncident(
                                IncidentSeverity.Warning,
                                "HA DEGRADED",
                                MsrImGuiStyle.StatusWarn,
                                $"HA zpool '{pDisp}' ({gName}) under-replicated ({onlineShelves}/{rf} online VDEVs for {MsrStorageHaMirrorMath.FormatRedundancyModeShort(rMode)}).",
                                "Storage",
                                c => c.OpenCluster(gName, MsrVeNodeKind.ClusterStorage, c.Snapshot != null ? c.Snapshot.ScopeId : 0L)));
                        }
                    }
                }
            }

            // 4. Shared LAN Fabric Oversubscription
            if (snap.LanCapacityShortfall)
            {
                Add(new NocIncident(
                    IncidentSeverity.Critical,
                    "LAN OVER",
                    MsrImGuiStyle.StatusErr,
                    $"LAN switch fabric over-subscribed ({snap.ManagedServers}/{snap.TotalLanMaxServers} servers) — install more LAN Switch Modules.",
                    "Monitor",
                    c => c.OpenMonitoring(MsrMonitoringSubTab.HealthAndTriage)));
            }

            // 4B. Enterprise SSD SMART Wear & Failure Alerts
            if (snap.FailedSsds > 0 || snap.WarnSsds > 0)
            {
                int failServers = 0, warnServers = 0;
                long onlyFailRack = 0L, onlyFailUnit = 0L, onlyWarnRack = 0L, onlyWarnUnit = 0L;
                string onlyFailLabel = string.Empty, onlyWarnLabel = string.Empty;

                for (int r = 0; r < snap.Racks.Count; r++)
                {
                    MsrRackSnapshot rk = snap.Racks[r];
                    for (int u = 0; u < rk.Units.Count; u++)
                    {
                        MsrUnitSnapshot un = rk.Units[u];
                        if (un.Kind != MsrUnitKind.Storage2U) continue;
                        if (un.FailedDriveCount > 0)
                        {
                            failServers++;
                            if (failServers == 1)
                            {
                                onlyFailRack = rk.ReferenceId;
                                onlyFailUnit = un.ReferenceId;
                                onlyFailLabel = $"{un.DisplayName} ({rk.DisplayName})";
                            }
                        }
                        if (un.WarnDriveCount > 0)
                        {
                            warnServers++;
                            if (warnServers == 1)
                            {
                                onlyWarnRack = rk.ReferenceId;
                                onlyWarnUnit = un.ReferenceId;
                                onlyWarnLabel = $"{un.DisplayName} ({rk.DisplayName})";
                            }
                        }
                    }
                }

                if (snap.FailedSsds > 0)
                {
                    long fRack = onlyFailRack, fUnit = onlyFailUnit;
                    bool singleFailSrv = failServers == 1;
                    string fMsg = singleFailSrv
                        ? $"{snap.FailedSsds} SSD{(snap.FailedSsds == 1 ? "" : "s")} failed (0% SMART) in {onlyFailLabel} — hot-swap fresh SSD and recycle dead drive."
                        : $"{snap.FailedSsds} SSD{(snap.FailedSsds == 1 ? "" : "s")} failed (0% SMART) across {failServers} Storage servers — inspect Health & Triage.";
                    Add(new NocIncident(
                        IncidentSeverity.Critical,
                        "SSD FAILED",
                        MsrImGuiStyle.StatusErr,
                        fMsg,
                        "Inspect",
                        singleFailSrv
                            ? (Action<MsrConsoleContext>)(c => c.InspectRack(fRack, fUnit))
                            : (Action<MsrConsoleContext>)(c => c.OpenMonitoring(MsrMonitoringSubTab.HealthAndTriage))));
                }

                if (snap.WarnSsds > 0)
                {
                    long wRack = onlyWarnRack, wUnit = onlyWarnUnit;
                    bool singleWarnSrv = warnServers == 1;
                    string wMsg = singleWarnSrv
                        ? $"{snap.WarnSsds} SSD{(snap.WarnSsds == 1 ? "" : "s")} below 15% SMART in {onlyWarnLabel} — schedule hot-swap replacement soon."
                        : $"{snap.WarnSsds} SSD{(snap.WarnSsds == 1 ? "" : "s")} below 15% SMART across {warnServers} Storage servers — review in Health & Triage.";
                    Add(new NocIncident(
                        IncidentSeverity.Warning,
                        "SMART WARN",
                        MsrImGuiStyle.StatusWarn,
                        wMsg,
                        "Inspect",
                        singleWarnSrv
                            ? (Action<MsrConsoleContext>)(c => c.InspectRack(wRack, wUnit))
                            : (Action<MsrConsoleContext>)(c => c.OpenMonitoring(MsrMonitoringSubTab.HealthAndTriage))));
                }
            }

            // 5. Group CPU Contention & SAN Capacity Alerts
            for (int g = 0; g < snap.Groups.Count; g++)
            {
                MsrGroupSnapshot grp = snap.Groups[g];
                MsrGroupAllocation alloc = MsrHypervisorEngine.ComputeGroupAllocation(snap, grp.GroupName);
                string gName = grp.GroupName;
                if (alloc.HasCpuContention)
                {
                    Add(new NocIncident(
                        IncidentSeverity.Warning,
                        "CPU OVER",
                        MsrImGuiStyle.StatusWarn,
                        $"Group '{gName}' physical CPU MHz saturated ({MsrHardwareSpecs.FormatCpuFreqMhz(alloc.ContractDemandCpuMhz)} demand vs {MsrHardwareSpecs.FormatCpuFreqMhz(grp.OnlineCpuMhz)} online).",
                        "Group",
                        c => c.OpenGroup(gName)));
                }
                if (alloc.HasGpuContention)
                {
                    Add(new NocIncident(
                        IncidentSeverity.Warning,
                        "GPU OVER",
                        MsrImGuiStyle.StatusWarn,
                        $"Group '{gName}' physical GPU MHz saturated ({MsrHardwareSpecs.FormatCpuFreqMhz(alloc.ContractDemandGpuMhz)} demand vs {MsrHardwareSpecs.FormatCpuFreqMhz(grp.OnlineGpuMhz)} online).",
                        "Group",
                        c => c.OpenGroup(gName)));
                }
                if (alloc.WorstHostCpuDelayMs > 20f || alloc.WorstHostGpuDelayMs > 20f)
                {
                    bool critHostDelay = alloc.WorstHostCpuDelayMs > 35f || alloc.WorstHostGpuDelayMs > 35f;
                    Add(new NocIncident(
                        critHostDelay ? IncidentSeverity.Critical : IncidentSeverity.Warning,
                        "HOST DELAY",
                        critHostDelay ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn,
                        $"Group '{gName}' host scheduling delay high (CPU {alloc.WorstHostCpuDelayMs:F0} ms · GPU {alloc.WorstHostGpuDelayMs:F0} ms) — lower overcommit or add fast hosts.",
                        "Group",
                        c => c.OpenGroup(gName)));
                }
                if (alloc.GroupSanIoDelayMs > 12f)
                {
                    MsrUnitSnapshot hotStor = null;
                    for (int mi = 0; mi < grp.Members.Count; mi++)
                    {
                        MsrGroupMemberSnapshot gm = grp.Members[mi];
                        MsrUnitSnapshot su = gm.Unit;
                        if (su == null || su.Kind != MsrUnitKind.Storage2U || gm.Rack == null || !gm.Rack.IsOnline || gm.Rack.IsHalted) continue;
                        if (su.IsDraining || su.IsInMaintenance || su.ArrayHealth == MsrArrayHealth.Offline) continue;
                        if (su.ArraySanIoDelayMs > 12f && (hotStor == null || su.ArraySanIoDelayMs > hotStor.ArraySanIoDelayMs))
                            hotStor = su;
                    }
                    int idleSibs = 0;
                    if (hotStor != null)
                    {
                        string hotPool = MsrStorageArrayMath.SanitizePoolName(hotStor.ArrayPoolName);
                        for (int mi = 0; mi < grp.Members.Count; mi++)
                        {
                            MsrGroupMemberSnapshot gm = grp.Members[mi];
                            MsrUnitSnapshot su = gm.Unit;
                            if (su == null || su.ReferenceId == hotStor.ReferenceId || su.Kind != MsrUnitKind.Storage2U) continue;
                            if (gm.Rack == null || !gm.Rack.IsOnline || gm.Rack.IsHalted || su.IsDraining || su.IsInMaintenance) continue;
                            if (su.ArrayHealth == MsrArrayHealth.Offline || su.ArrayHealth == MsrArrayHealth.Empty || su.ArrayIsSanFull) continue;
                            if (!string.Equals(MsrStorageArrayMath.SanitizePoolName(su.ArrayPoolName), hotPool, StringComparison.OrdinalIgnoreCase)) continue;
                            float effIo = su.ArrayEffectiveIoGbps > 0.01f ? su.ArrayEffectiveIoGbps : su.Specs.StorageThroughputGbps;
                            if (effIo > 0.1f && su.ArrayLiveIoGbps < effIo * 0.65f)
                                idleSibs++;
                        }
                    }
                    string waitMsg = (hotStor != null && idleSibs > 0)
                        ? $"'{hotStor.DisplayName}' in '{gName}' I/O hot-spot (+{alloc.GroupSanIoDelayMs:F0} ms; {idleSibs} sibling VDEV idle in zpool) — click Rebalance in MSR-VE -> Storage."
                        : $"Cluster '{gName}' ZFS I/O / CoW wait at +{alloc.GroupSanIoDelayMs:F0} ms — add NVMe SSDs or another 2U VDEV.";
                    Add(new NocIncident(
                        IncidentSeverity.Warning,
                        "ZFS WAIT",
                        MsrImGuiStyle.StatusWarn,
                        waitMsg,
                        "Storage",
                        c => c.OpenCluster(gName, MsrVeNodeKind.ClusterStorage)));
                }
                if (alloc.IsSanFull)
                {
                    if (!_groupsWithFullVdevScratch.Contains(gName))
                    {
                        Add(new NocIncident(
                            IncidentSeverity.Critical,
                            "ZPOOL FULL",
                            MsrImGuiStyle.StatusErr,
                            $"Cluster '{gName}' physical storage at 100% ({MsrHardwareSpecs.FormatStorageTb(alloc.LiveTotalStorageTb)} / {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)}) — contracts draining SLA; add SSDs or a 2U VDEV!",
                            "Storage",
                            c => c.OpenCluster(gName, MsrVeNodeKind.ClusterStorage)));
                    }
                }
                else if (alloc.IsSanHigh)
                {
                    Add(new NocIncident(
                        IncidentSeverity.Warning,
                        "LOW CoW SLACK",
                        MsrImGuiStyle.StatusWarn,
                        $"Cluster '{gName}' ZFS physical fill >= 80% CoW ceiling ({MsrHardwareSpecs.FormatStorageTb(alloc.LiveTotalStorageTb)} / {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)} · {MsrHardwareSpecs.FormatStorageTb(alloc.CommittedStorageTb)} reserved).",
                        "Storage",
                        c => c.OpenCluster(gName, MsrVeNodeKind.ClusterStorage)));
                }
            }

            // 6. R&D SAN Storage Stall (check all active Lab slots)
            var activeRds = MsrResearchEngine.FillActiveNodes();
            for (int ri = 0; ri < activeRds.Count; ri++)
            {
                MsrResearchNode activeRd = activeRds[ri];
                if (activeRd != null && activeRd.IsStorageStalled)
                {
                    Add(new NocIncident(
                        IncidentSeverity.Warning,
                        "SAN FULL (R&D)",
                        MsrImGuiStyle.StatusWarn,
                        $"Active R&D project '{activeRd.Title}' stalled — free R&D SAN capacity reached.",
                        "Research",
                        c => c.OpenResearch()));
                }
            }

            _incidents.Sort(SeverityComparer);
        }

        private void Add(NocIncident incident)
        {
            _incidents.Add(incident);
            if (incident.Severity == IncidentSeverity.Critical) CriticalCount++;
            else WarningCount++;
        }

        public void Draw(
            MsrConsoleContext ctx,
            bool showGuideButton = false,
            bool guideActive = false,
            Action onToggleGuide = null)
        {
            float sp = ImGui.GetStyle().ItemSpacing.x;
            string guideLbl = guideActive ? "Hide Guide##OvGuideToggle" : "? Guide##OvGuideToggle";
            float guideW = showGuideButton ? MsrImGuiWidgets.MeasureButtonWidth(guideLbl) : 0f;

            if (_incidents.Count == 0)
            {
                MsrImGuiWidgets.FramedCard(
                    "OvNominalStrip",
                    MsrImGuiStyle.CardBg,
                    MsrImGuiStyle.BorderSubtle,
                    MsrImGuiStyle.StatusOk,
                    3f,
                    padR =>
                    {
                        Vector2 dotPos = ImGui.GetCursorScreenPos();
                        ImGui.GetWindowDrawList().AddCircleFilled(
                            new Vector2(dotPos.x + 4f, dotPos.y + MsrImGuiWidgets.LineHeight * 0.5f),
                            3.5f,
                            MsrImGuiStyle.ToU32(MsrImGuiStyle.StatusOk));
                        ImGui.Dummy(new Vector2(10f, MsrImGuiWidgets.LineHeight));
                        ImGui.SameLine(0f, 4f);
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusOk, "Nominal");
                        ImGui.SameLine(0f, 8f);
                        MsrImGuiWidgets.TextEllipsis(
                            MsrImGuiStyle.TextMuted,
                            "No thermal, power, SLA, LAN, or scaling alerts on this datacenter network.",
                            Mathf.Max(120f, ImGui.GetContentRegionAvail().x - guideW - padR - 14f));

                        if (showGuideButton)
                        {
                            ImGui.SameLine();
                            MsrImGuiWidgets.AlignRight(guideW + padR, minGap: 8f);
                            if (MsrImGuiWidgets.Button(guideLbl, guideActive ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                                onToggleGuide?.Invoke();
                        }
                    });
                return;
            }

            Vector4 barCol = CriticalCount > 0 ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn;
            bool hasOverflow = _incidents.Count > DefaultVisibleRows;
            string moreLbl = _showAll
                ? "Collapse##OvIncMore"
                : $"Show All ({_incidents.Count})##OvIncMore";
            float moreW = hasOverflow ? MsrImGuiWidgets.MeasureButtonWidth(moreLbl) + (showGuideButton ? sp : 0f) : 0f;
            float rightW = guideW + moreW + 4f;

            MsrImGuiWidgets.FramedCard(
                "OvIncidentHdrStrip",
                MsrImGuiStyle.CardBg,
                barCol,
                barCol,
                4f,
                padR =>
                {
                    MsrImGuiWidgets.Badge(
                        CriticalCount > 0 ? $"{CriticalCount} CRITICAL" : $"{_incidents.Count} ALERTS",
                        barCol);
                    ImGui.SameLine();
                    string summary = CriticalCount > 0 && WarningCount > 0
                        ? $"{CriticalCount} critical · {WarningCount} warning/action item(s) require attention"
                        : $"{_incidents.Count} active alert(s) — click an action button to jump directly to the source";
                    MsrImGuiWidgets.TextEllipsis(
                        MsrImGuiStyle.TextPrimary,
                        summary,
                        Mathf.Max(120f, ImGui.GetContentRegionAvail().x - rightW - padR - 14f));

                    if (showGuideButton || hasOverflow)
                    {
                        ImGui.SameLine();
                        MsrImGuiWidgets.AlignRight(rightW + padR, minGap: 8f);
                        if (hasOverflow)
                        {
                            if (MsrImGuiWidgets.Button(moreLbl, MsrImGuiStyle.ToneDark))
                                _showAll = !_showAll;
                            if (showGuideButton) ImGui.SameLine();
                        }
                        if (showGuideButton)
                        {
                            if (MsrImGuiWidgets.Button(guideLbl, guideActive ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                                onToggleGuide?.Invoke();
                        }
                    }
                });

            ImGui.Spacing();

            // Render compact incident rows OUTSIDE FramedCard (never nest BeginTable inside FramedCard!)
            ImGuiStylePtr st = ImGui.GetStyle();
            float badgeW = MsrKit.MeasureCellStatus("REPLICA FAILOVER") + st.CellPadding.x * 2f + 4f;
            float actColW = MsrKit.MeasureRowAction("Clear Liftoff") + st.CellPadding.x * 2f + 6f;

            if (ImGui.BeginTable("##OvIncidentsTbl", 3, MsrKit.DataTableFlags))
            {
                ImGui.TableSetupColumn("Alert", ImGuiTableColumnFlags.WidthFixed, badgeW);
                ImGui.TableSetupColumn("Incident Details", ImGuiTableColumnFlags.WidthStretch, 1f);
                ImGui.TableSetupColumn("Jump", ImGuiTableColumnFlags.WidthFixed, actColW);

                float rowH = MsrKit.DataRowHeight;
                int limit = _showAll ? _incidents.Count : Math.Min(DefaultVisibleRows, _incidents.Count);
                for (int i = 0; i < limit; i++)
                {
                    NocIncident inc = _incidents[i];
                    ImGui.PushID(i);
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                    ImGui.TableSetColumnIndex(0);
                    MsrKit.CellAlignToFrame();
                    MsrKit.CellStatus(inc.Badge, inc.Color);

                    ImGui.TableSetColumnIndex(1);
                    MsrKit.CellAlignText();
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, inc.Message);
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint(inc.Message, MsrHintTone.Warn, inc.Badge);

                    ImGui.TableSetColumnIndex(2);
                    MsrKit.CellAlignToFrame(MsrKit.PillHeight);
                    if (MsrKit.RowAction($"##incact_{i}", inc.ActionLabel, inc.Severity == IncidentSeverity.Critical ? MsrTone.Warn : MsrTone.Info))
                        inc.OnAction?.Invoke(ctx);

                    ImGui.PopID();
                }

                ImGui.EndTable();
            }
        }
    }
}
