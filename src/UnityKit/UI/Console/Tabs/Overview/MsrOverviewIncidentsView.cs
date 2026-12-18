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

        private const int DefaultVisibleRows = 3;
        private bool _showAll;
        private readonly List<NocIncident> _incidents = new List<NocIncident>();

        public int TotalCount => _incidents.Count;
        public int CriticalCount { get; private set; }
        public int WarningCount { get; private set; }

        public void Reset()
        {
            _showAll = false;
            _incidents.Clear();
            CriticalCount = 0;
            WarningCount = 0;
        }

        public void Collect(MsrNetworkSnapshot snap, List<MsrActiveContract> contracts)
        {
            _incidents.Clear();
            CriticalCount = 0;
            WarningCount = 0;
            if (snap == null) return;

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

            // 1B. Stalled Orbital Freight Shuttles (VENDING FULL / HANGAR ATMOS / PIPE FULL)
            var activeShuttles = MsrTradingEngine.ActiveDeliveries;
            for (int i = 0; i < activeShuttles.Count; i++)
            {
                MsrFreightDelivery del = activeShuttles[i];
                if (del == null || !del.IsActive || !del.IsStalled) continue;
                if (del.NetworkScopeId != 0L && snap.ScopeId != 0L && del.NetworkScopeId != snap.ScopeId) continue;
                string badge = del.Phase == MsrFreightDeliveryPhase.PausedVendingFull ? "VENDING FULL"
                             : del.Phase == MsrFreightDeliveryPhase.PausedAtmosphere ? "HANGAR ATMOS"
                             : "PIPE FULL";
                string rid = del.RouteId;
                Add(new NocIncident(
                    IncidentSeverity.Warning,
                    badge,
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

                    if (con.IsDedicatedFloorBreached)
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
                    Add(new NocIncident(
                        IncidentSeverity.Warning,
                        "SAN WAIT",
                        MsrImGuiStyle.StatusWarn,
                        $"Group '{gName}' SAN I/O queue delay at +{alloc.GroupSanIoDelayMs:F0} ms — add NVMe SSDs or Storage nodes.",
                        "Group",
                        c => c.OpenGroup(gName)));
                }
                if (alloc.IsSanFull)
                {
                    Add(new NocIncident(
                        IncidentSeverity.Critical,
                        "SAN FULL",
                        MsrImGuiStyle.StatusErr,
                        $"Group '{gName}' physical SAN at 100% ({MsrHardwareSpecs.FormatStorageTb(alloc.LiveTotalStorageTb)} / {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)}) — contracts draining SLA; add SSDs or evacuate!",
                        "Group",
                        c => c.OpenGroup(gName)));
                }
                else if (alloc.IsSanHigh)
                {
                    Add(new NocIncident(
                        IncidentSeverity.Warning,
                        "SAN HIGH",
                        MsrImGuiStyle.StatusWarn,
                        $"Group '{gName}' oversubscribed SAN >= 85% physical fill ({MsrHardwareSpecs.FormatStorageTb(alloc.LiveTotalStorageTb)} / {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)} · {MsrHardwareSpecs.FormatStorageTb(alloc.CommittedStorageTb)} reserved).",
                        "Group",
                        c => c.OpenGroup(gName)));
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

            _incidents.Sort((a, b) => a.Severity.CompareTo(b.Severity));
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
            float badgeW = Mathf.Max(104f, MsrImGuiWidgets.MeasureBadgeWidth("FLOOR BREACH") + st.CellPadding.x * 2f + 4f);
            float actBtnW = Mathf.Max(82f, MsrImGuiWidgets.MeasureButtonWidth("Workloads"));
            float actColW = actBtnW + st.CellPadding.x * 2f + 6f;

            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable("##OvIncidentsTbl", 3, flags))
            {
                ImGui.TableSetupColumn("Alert", ImGuiTableColumnFlags.WidthFixed, badgeW);
                ImGui.TableSetupColumn("Incident Details", ImGuiTableColumnFlags.WidthStretch, 1f);
                ImGui.TableSetupColumn("Jump", ImGuiTableColumnFlags.WidthFixed, actColW);

                float rowH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 6f);
                int limit = _showAll ? _incidents.Count : Math.Min(DefaultVisibleRows, _incidents.Count);
                for (int i = 0; i < limit; i++)
                {
                    NocIncident inc = _incidents[i];
                    ImGui.PushID(i);
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                    ImGui.TableSetColumnIndex(0);
                    MsrImGuiWidgets.Badge(inc.Badge, inc.Color);

                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, inc.Message);

                    ImGui.TableSetColumnIndex(2);
                    MsrButtonTone tone = inc.Severity == IncidentSeverity.Critical ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.TonePrimary;
                    if (MsrImGuiWidgets.Button($"{inc.ActionLabel}##incact_{i}", tone, minWidth: actBtnW))
                        inc.OnAction?.Invoke(ctx);

                    ImGui.PopID();
                }

                ImGui.EndTable();
            }
        }
    }
}
