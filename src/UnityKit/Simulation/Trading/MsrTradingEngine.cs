using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Util;
using Cysharp.Threading.Tasks;
using ModularServerRack.UI;
using Objects.Electrical;
using Trading;
using Trading.Waypoints;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Authoritative simulation engine for Stationeers Faction Route Commissioning &amp; Deterministic
    /// Orbital Freight Shuttles. Drives native <see cref="TraderShuttle"/> 3D vehicles directly via
    /// <see cref="TraderShuttlePool"/> and <see cref="TraderShuttleAnimationHandler"/> (zero alien
    /// NPC pilots, zero vanilla Satellite Dish contact pollution), unloads stack-by-stack into wired
    /// <see cref="VendingMachine"/> / <see cref="VendingMachineRefrigerated"/> slots or pumps bulk gas
    /// into <see cref="Networks.LandingPadNetwork.Atmosphere"/>, handles full-vending pauses &amp; 85%
    /// recall refunds, and persists cleanly via <c>TRUN|</c> / <c>TRDL|</c> / <c>TRLN|</c> / <c>TRHS|</c>.
    /// </summary>
    public static class MsrTradingEngine
    {
        public const float SolidUnloadIntervalSec  = 1.6f;
        public const float GasUnloadIntervalSec    = 1.5f;
        public const float StallTimeoutSec         = 180f;
        public const float RecallRefundFraction    = 0.85f; // 15% orbital fuel/restock fee on aborted cargo
        public const float GasPipeSafetyCapKpa     = 45000f; // Pause tanker below 45 MPa (vanilla max pipe = 60 MPa)
        private const int MaxHistoryEntries        = 24;

        private static readonly HashSet<string> _commissionedRoutes =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<long, bool> _padHangarControl =
            new Dictionary<long, bool>();
        private static readonly List<MsrFreightDelivery> _activeDeliveries =
            new List<MsrFreightDelivery>(4);
        private static readonly List<MsrFreightHistoryEntry> _recentDeliveries =
            new List<MsrFreightHistoryEntry>(MaxHistoryEntries);
        private static int _nextDeliveryId = 1;

        public static int TradingRevision { get; private set; }
        public static List<MsrFreightDelivery> ActiveDeliveries => _activeDeliveries;
        public static List<MsrFreightHistoryEntry> RecentDeliveries => _recentDeliveries;

        public static int CommissionedCount => _commissionedRoutes.Count;
        public static int TotalRouteCount => MsrTradingCatalog.Routes.Length;

        public static bool IsRouteCommissioned(string routeId)
        {
            if (string.IsNullOrEmpty(routeId)) return false;
            return _commissionedRoutes.Contains(routeId);
        }

        public static bool AreRoutePrereqsMet(MsrTradingRouteDef route)
        {
            if (route == null) return false;
            if (string.IsNullOrEmpty(route.PrereqRouteId)) return true;
            return _commissionedRoutes.Contains(route.PrereqRouteId);
        }

        public static MsrActiveContract FindActiveTrialContract(string routeId)
        {
            if (string.IsNullOrEmpty(routeId)) return null;
            var contracts = MsrHypervisorContext.ActiveContracts;
            for (int i = 0; i < contracts.Count; i++)
            {
                MsrActiveContract c = contracts[i];
                if (c != null && string.Equals(c.ClearanceRouteId, routeId, StringComparison.OrdinalIgnoreCase))
                    return c;
            }
            return null;
        }

        public static MsrFreightDelivery FindActiveDeliveryForPad(long padCenterRefId)
        {
            if (padCenterRefId == 0L) return null;
            for (int i = 0; i < _activeDeliveries.Count; i++)
            {
                MsrFreightDelivery d = _activeDeliveries[i];
                if (d != null && d.IsActive && d.PadCenterRefId == padCenterRefId)
                    return d;
            }
            return null;
        }

        public static bool OwnsShuttle(TraderShuttle shuttle)
        {
            if (shuttle == null) return false;
            for (int i = 0; i < _activeDeliveries.Count; i++)
            {
                if (_activeDeliveries[i]?.ActiveShuttle == shuttle)
                    return true;
            }
            return false;
        }

        public static bool HasStalledDelivery(long scopeId = 0L)
        {
            for (int i = 0; i < _activeDeliveries.Count; i++)
            {
                MsrFreightDelivery d = _activeDeliveries[i];
                if (d != null && d.IsActive && d.IsStalled && (scopeId == 0L || d.NetworkScopeId == scopeId))
                    return true;
            }
            return false;
        }

        public static bool HasShuttleAwaitingClearance(long scopeId = 0L)
        {
            for (int i = 0; i < _activeDeliveries.Count; i++)
            {
                MsrFreightDelivery d = _activeDeliveries[i];
                if (d != null && d.IsActive && d.IsAwaitingClearance && (scopeId == 0L || d.NetworkScopeId == scopeId))
                    return true;
            }
            return false;
        }

        public static bool GetPadHangarControl(long padCenterRefId, bool defaultIfUnset = false)
        {
            if (padCenterRefId != 0L && _padHangarControl.TryGetValue(padCenterRefId, out bool saved))
                return saved;
            return defaultIfUnset;
        }

        public static void SetPadHangarControl(long padCenterRefId, bool enabled)
        {
            if (padCenterRefId == 0L) return;
            _padHangarControl[padCenterRefId] = enabled;

            MsrFreightDelivery active = FindActiveDeliveryForPad(padCenterRefId);
            if (active != null && active.IsActive)
            {
                active.HoldForClearance = enabled;
                if (!enabled)
                {
                    if (active.Phase == MsrFreightDeliveryPhase.HoldingOrbit)
                        active.LandingCleared = true;
                    else if (active.Phase == MsrFreightDeliveryPhase.AwaitingDeparture)
                        active.DepartureCleared = true;
                }
            }

            TradingRevision++;
            MsrHypervisorContext.StateRevision++;
            MsrHypervisorContext.RequestImmediateNetworkSync();
        }

        public static bool GrantShuttleClearance(int deliveryId, out string feedback)
        {
            for (int i = 0; i < _activeDeliveries.Count; i++)
            {
                MsrFreightDelivery d = _activeDeliveries[i];
                if (d == null || d.DeliveryId != deliveryId || !d.IsActive) continue;

                if (d.HoldingAtTaxiTile)
                {
                    d.TaxiClearanceGranted = true;
                    d.StatusNote = "Taxi hold cleared — proceeding through hangar threshold...";
                    TradingRevision++;
                    MsrHypervisorContext.StateRevision++;
                    MsrHypervisorContext.RequestImmediateNetworkSync();
                    feedback = $"Cleared {d.FactionName} shuttle through taxi hold on '{d.PadName}'.";
                    return true;
                }

                if (d.Phase == MsrFreightDeliveryPhase.HoldingOrbit)
                {
                    d.LandingCleared = true;
                    d.StatusNote = "Landing clearance granted — starting atmospheric de-orbit...";
                    TradingRevision++;
                    MsrHypervisorContext.StateRevision++;
                    MsrHypervisorContext.RequestImmediateNetworkSync();
                    feedback = $"Cleared {d.FactionName} shuttle to land on '{d.PadName}'.";
                    return true;
                }

                if (d.Phase == MsrFreightDeliveryPhase.AwaitingDeparture)
                {
                    d.DepartureCleared = true;
                    d.StatusNote = "Liftoff clearance granted — departing to orbit...";
                    TradingRevision++;
                    MsrHypervisorContext.StateRevision++;
                    MsrHypervisorContext.RequestImmediateNetworkSync();
                    feedback = $"Cleared {d.FactionName} shuttle for liftoff from '{d.PadName}'.";
                    return true;
                }

                feedback = "Shuttle is not currently holding for clearance.";
                return false;
            }

            feedback = "Active freight shuttle not found.";
            return false;
        }

        internal static void OnPadActivatePulsed(long padCenterRefId)
        {
            MsrFreightDelivery d = FindActiveDeliveryForPad(padCenterRefId);
            if (d != null && d.IsActive && d.IsAwaitingClearance)
                GrantShuttleClearance(d.DeliveryId, out _);
        }

        public static void ResetAll()
        {
            for (int i = 0; i < _activeDeliveries.Count; i++)
            {
                MsrFreightDelivery d = _activeDeliveries[i];
                if (d == null) continue;
                if (d.PadCenterRefId != 0L && GameManager.GameState == GameState.Running)
                {
                    try
                    {
                        LandingPadCenter pad = MsrLandingPadScanner.FindPadCenterByRefId(d.PadCenterRefId);
                        if (pad != null && !pad.IsBeingDestroyed && pad.CurrentTradingContact == null)
                            SetPadContactMode(pad, ContactStatus.NoContact);
                    }
                    catch { }
                }
                if (d.ActiveShuttle != null)
                {
                    try { d.ActiveShuttle.DestroyShuttle(); } catch { }
                    d.ActiveShuttle = null;
                }
            }
            _commissionedRoutes.Clear();
            _padHangarControl.Clear();
            _activeDeliveries.Clear();
            _recentDeliveries.Clear();
            _nextDeliveryId = 1;
            TradingRevision++;
        }

        /// <summary>
        /// Preview / test seeding helper so UiPreview can showcase commissioned routes and active shuttles.
        /// </summary>
        internal static void SeedPreviewState(
            IEnumerable<string> commissionedRouteIds,
            MsrFreightDelivery activeDelivery = null,
            IEnumerable<MsrFreightHistoryEntry> history = null)
        {
            ResetAll();
            if (commissionedRouteIds != null)
            {
                foreach (string rid in commissionedRouteIds)
                {
                    if (!string.IsNullOrEmpty(rid))
                        _commissionedRoutes.Add(rid);
                }
            }
            if (activeDelivery != null)
            {
                if (activeDelivery.DeliveryId <= 0)
                    activeDelivery.DeliveryId = _nextDeliveryId++;
                else if (activeDelivery.DeliveryId >= _nextDeliveryId)
                    _nextDeliveryId = activeDelivery.DeliveryId + 1;
                _activeDeliveries.Add(activeDelivery);
            }
            if (history != null)
            {
                foreach (var h in history)
                {
                    if (h != null) _recentDeliveries.Add(h);
                }
            }
            TradingRevision++;
        }

        public static void CompleteRouteCommissioning(string routeId)
        {
            if (string.IsNullOrEmpty(routeId)) return;
            if (_commissionedRoutes.Add(routeId))
            {
                TradingRevision++;
                MsrHypervisorContext.StateRevision++;
                MsrHypervisorContext.RequestImmediateNetworkSync();
            }
        }

        public static bool CreativeSetRouteCommissioned(string routeId, bool unlocked, out string feedback)
        {
            MsrTradingRouteDef route = MsrTradingCatalog.FindRoute(routeId);
            if (route == null)
            {
                feedback = "Unknown supply route.";
                return false;
            }
            if (unlocked)
                _commissionedRoutes.Add(route.RouteId);
            else
                _commissionedRoutes.Remove(route.RouteId);

            TradingRevision++;
            MsrHypervisorContext.StateRevision++;
            MsrHypervisorContext.RequestImmediateNetworkSync();
            feedback = unlocked
                ? $"[Creative] Commissioned '{route.FactionName} — {route.RouteTitle}'."
                : $"[Creative] Revoked '{route.FactionName} — {route.RouteTitle}'.";
            return true;
        }

        // =====================================================================
        // DISPATCH & RECALL COMMANDS
        // =====================================================================
        internal static bool CanDispatchOrder(
            MsrNetworkSnapshot snap,
            MsrLandingPadSnapshot padSnap,
            MsrTradingRouteDef route,
            IList<MsrFreightManifestLine> lines,
            out int totalUnits,
            out int totalStacks,
            out int totalCostCr,
            out MsrPadSizeTier requiredPadSize,
            out ShuttleType shuttleType,
            out string blockReason)
        {
            totalUnits = 0;
            totalStacks = 0;
            totalCostCr = 0;
            requiredPadSize = route != null ? route.MinPadSize : MsrPadSizeTier.Small;
            shuttleType = ShuttleType.Small;
            blockReason = string.Empty;

            if (snap == null)
            {
                blockReason = "No datacenter network snapshot available.";
                return false;
            }
            if (route == null)
            {
                blockReason = "Select a supply route.";
                return false;
            }
            if (!IsRouteCommissioned(route.RouteId))
            {
                blockReason = $"Complete '{route.FactionName}' Qualification Trial in Route Commissioning first.";
                return false;
            }
            if (lines == null || lines.Count == 0)
            {
                blockReason = "Add at least 1 item to the manifest.";
                return false;
            }

            bool anyRefrigItem = route.RequiresRefrigeratedVending;
            for (int i = 0; i < lines.Count; i++)
            {
                MsrFreightManifestLine ln = lines[i];
                if (ln == null || ln.OrderedUnits <= 0) continue;
                MsrTradingCatalogItem cat = MsrTradingCatalog.FindItem(ln.ItemId);
                if (cat == null || !string.Equals(cat.RouteId, route.RouteId, StringComparison.OrdinalIgnoreCase))
                {
                    blockReason = $"Invalid catalog item '{ln.ItemId}' for route '{route.RouteTitle}'.";
                    return false;
                }
                if (cat.RequiresRefrigerated) anyRefrigItem = true;
                totalUnits += ln.OrderedUnits;
                totalStacks += cat.ComputeRequiredStacks(ln.OrderedUnits);
                totalCostCr += ln.OrderedUnits * MsrTradingCatalog.GetEffectiveUnitPrice(cat);
            }

            if (totalUnits <= 0 || totalStacks <= 0)
            {
                blockReason = "Add at least 1 item to the manifest.";
                return false;
            }

            requiredPadSize = MsrTradingCatalog.ResolveRequiredPadSize(route, totalStacks);
            shuttleType = MsrTradingCatalog.ResolveShuttleType(requiredPadSize, route.IsGasTankerRoute);

            if (snap.TotalWanBandwidthGbps <= 0.01f)
            {
                blockReason = "Requires at least 1 online WAN Uplink on this datacenter network.";
                return false;
            }
            if (route.RequiresL2SecurityForDispatch &&
                (snap.SecurityLevel != MsrSecurityLevel.HardenedBlackBox || snap.IsBridgedAirGapBroken))
            {
                blockReason = "Norsec Classified dispatch requires Hardened L2 Security (PIN ON + Wireless OFF, no bridged air-gap).";
                return false;
            }
            if (padSnap == null)
            {
                blockReason = "Wire a Landing Pad Data/Power Connection to this Data Cable network to dispatch shuttles.";
                return false;
            }
            if (!padSnap.IsPowered)
            {
                blockReason = $"Pad '{padSnap.PadName}' is unpowered or switched OFF.";
                return false;
            }
            if (!padSnap.IsCompleted || padSnap.HasPadError)
            {
                blockReason = $"Pad '{padSnap.PadName}' has a construction or pad-network error.";
                return false;
            }
            if (!padSnap.IsFree)
            {
                blockReason = $"Pad '{padSnap.PadName}' is currently occupied ({padSnap.BusyReason}).";
                return false;
            }
            if (padSnap.IsStormBlocked)
            {
                blockReason = "Active storm prevents open-pad landing (wait for clear weather or build an enclosed hangar with Taxi Threshold).";
                return false;
            }
            int maxForPad = MsrTradingCatalog.GetMaxCargoStacksForPad(padSnap.MaxPadSize, route.IsGasTankerRoute);
            if (padSnap.MaxPadSize < requiredPadSize)
            {
                blockReason = $"Pad '{padSnap.PadName}' is {MsrTradingCatalog.FormatPadSize(padSnap.MaxPadSize)} — order ({totalStacks} stacks) needs {MsrTradingCatalog.FormatPadSize(requiredPadSize)}.";
                return false;
            }
            if (totalStacks > maxForPad)
            {
                string unitWord = route.IsGasTankerRoute ? "lots" : "stacks";
                blockReason = $"Manifest ({totalStacks} {unitWord}) exceeds {MsrTradingCatalog.FormatPadSize(padSnap.MaxPadSize)} shuttle hold ({maxForPad} max).";
                return false;
            }
            // Note: Breathable Hangar atmosphere is NOT required before dispatch so players can keep their
            // Hangar depressurized for door opening & landing, then seal and pressurize once landed to unload!
            if (route.IsGasTankerRoute)
            {
                if (!padSnap.HasGasConnector)
                {
                    blockReason = $"Sinotai Gas Tankers require a Landing Pad Gas Pump or Tank Connector attached to '{padSnap.PadName}'.";
                    return false;
                }
            }
            else
            {
                if (anyRefrigItem)
                {
                    if (padSnap.RefrigeratedVendingCount <= 0)
                    {
                        blockReason = "Bio/Perishable cargo requires at least 1 powered Refrigerated Vending Machine on the pad's Data Cable network.";
                        return false;
                    }
                    if (padSnap.RefrigeratedFreeSlots <= 0)
                    {
                        blockReason = "Connected Refrigerated Vending Machine(s) are 100% full — drain or clear slots first.";
                        return false;
                    }
                }
                else
                {
                    if (padSnap.TotalVendingCount <= 0)
                    {
                        blockReason = "Connect at least 1 powered Vending Machine to the Landing Pad's Data Cable network.";
                        return false;
                    }
                    if (padSnap.TotalFreeSlots <= 0)
                    {
                        blockReason = "All connected Vending Machines are full — drain chutes or clear slots first.";
                        return false;
                    }
                }
            }

            if (MsrHypervisorContext.AccountCredits < totalCostCr)
            {
                blockReason = $"Insufficient Datacenter Credits (need {totalCostCr:N0} Cr, have {MsrHypervisorContext.AccountCredits:N0} Cr).";
                return false;
            }

            return true;
        }

        internal static bool DispatchOrder(
            MsrNetworkSnapshot snap,
            long padCenterRefId,
            string routeId,
            List<MsrFreightManifestLine> requestedLines,
            out string feedback)
        {
            MsrTradingRouteDef route = MsrTradingCatalog.FindRoute(routeId);
            LandingPadCenter padCenter = MsrLandingPadScanner.FindPadCenterByRefId(padCenterRefId);
            MsrLandingPadSnapshot padSnap = padCenter != null
                ? MsrLandingPadScanner.CaptureSinglePad(padCenter)
                : FindPadInSnapshot(snap, padCenterRefId);

            if (!CanDispatchOrder(
                    snap, padSnap, route, requestedLines,
                    out int totalUnits, out int totalStacks, out int totalCostCr, out MsrPadSizeTier reqPadSize, out ShuttleType shuttleType, out string reason))
            {
                feedback = reason;
                return false;
            }

            // Deduct credits atomically
            MsrHypervisorContext.AccountCredits -= totalCostCr;

            float transitSec = MsrTradingCatalog.GetTransitDurationSeconds(reqPadSize);
            bool anyRefrig = route.RequiresRefrigeratedVending;
            bool defaultHangarHold = route.RequiresBreathableHangar || padSnap.HasTaxiThreshold || padSnap.IsBreathableHangar;
            bool holdForClearance = GetPadHangarControl(padSnap.PadCenterRefId, defaultIfUnset: defaultHangarHold);
            var delivery = new MsrFreightDelivery
            {
                DeliveryId = _nextDeliveryId++,
                NetworkScopeId = snap.ScopeId,
                PadCenterRefId = padSnap.PadCenterRefId,
                PadName = padSnap.PadName,
                RouteId = route.RouteId,
                FactionName = route.FactionName,
                ShuttleType = shuttleType,
                RequiresBreathableHangar = route.RequiresBreathableHangar,
                RequiresRefrigeratedVending = anyRefrig,
                IsGasTanker = route.IsGasTankerRoute,
                Phase = MsrFreightDeliveryPhase.InTransit,
                HoldForClearance = holdForClearance,
                TransitTotalSec = transitSec,
                TransitRemainingSec = transitSec,
                StatusNote = $"{route.FactionName} {shuttleType} in orbital transit — ETA {FormatEta(transitSec)}",
                TotalCostCr = totalCostCr
            };

            for (int i = 0; i < requestedLines.Count; i++)
            {
                MsrFreightManifestLine src = requestedLines[i];
                if (src == null || src.OrderedUnits <= 0) continue;
                MsrTradingCatalogItem cat = MsrTradingCatalog.FindItem(src.ItemId);
                if (cat == null) continue;
                if (cat.RequiresRefrigerated) delivery.RequiresRefrigeratedVending = true;
                delivery.Lines.Add(new MsrFreightManifestLine
                {
                    ItemId = cat.ItemId,
                    DisplayName = cat.DisplayName,
                    OrderedUnits = src.OrderedUnits,
                    DeliveredUnits = 0,
                    PricePerUnitCr = MsrTradingCatalog.GetEffectiveUnitPrice(cat)
                });
            }

            _activeDeliveries.Add(delivery);
            TradingRevision++;
            MsrHypervisorContext.StateRevision++;
            MsrHypervisorContext.RequestImmediateNetworkSync();

            string unitDesc = route.IsGasTankerRoute
                ? $"{totalUnits} lot{(totalUnits == 1 ? "" : "s")}"
                : $"{totalUnits} item{(totalUnits == 1 ? "" : "s")} ({totalStacks} stack{(totalStacks == 1 ? "" : "s")})";
            feedback = $"Dispatched {route.FactionName} {shuttleType} ({unitDesc} · {totalCostCr:N0} Cr) -> {padSnap.PadName} · ETA {FormatEta(transitSec)}!";
            return true;
        }

        public static bool RecallDelivery(int deliveryId, out string feedback)
        {
            for (int i = 0; i < _activeDeliveries.Count; i++)
            {
                MsrFreightDelivery d = _activeDeliveries[i];
                if (d == null || d.DeliveryId != deliveryId) continue;

                if (d.Phase == MsrFreightDeliveryPhase.AwaitingDeparture)
                    return GrantShuttleClearance(deliveryId, out feedback);

                if (!d.IsActive || d.Phase == MsrFreightDeliveryPhase.Departing || d.Phase == MsrFreightDeliveryPhase.ClosingDoors)
                {
                    feedback = "Shuttle is already departing.";
                    return false;
                }

                d.RecallRequested = true;
                d.StatusNote = "Recall ordered — preparing departure & 85% refund on remaining cargo...";
                TradingRevision++;
                MsrHypervisorContext.StateRevision++;
                MsrHypervisorContext.RequestImmediateNetworkSync();
                feedback = $"Recalling {d.FactionName} shuttle from '{d.PadName}'...";
                return true;
            }

            feedback = "Active freight shuttle not found.";
            return false;
        }

        // =====================================================================
        // 0.5-SECOND HYPERVISOR TICK: STACK-BY-STACK UNLOADING & GAS PUMPING
        // =====================================================================
        internal static void TickDeliveries(float dt)
        {
            if (_activeDeliveries.Count == 0 || MsrUiRuntime.IsPreviewMode) return;

            bool changed = false;
            for (int i = _activeDeliveries.Count - 1; i >= 0; i--)
            {
                MsrFreightDelivery del = _activeDeliveries[i];
                if (del == null)
                {
                    _activeDeliveries.RemoveAt(i);
                    changed = true;
                    continue;
                }

                del.PhaseElapsedSec += dt;

                if (!del.IsActive)
                {
                    _activeDeliveries.RemoveAt(i);
                    changed = true;
                    continue;
                }

                LandingPadCenter pad = MsrLandingPadScanner.FindPadCenterByRefId(del.PadCenterRefId);
                if (pad == null || pad.IsBeingDestroyed)
                {
                    AbortDeliveryWithRefund(del, pad: null, "Landing Pad dismantled mid-delivery");
                    _activeDeliveries.RemoveAt(i);
                    changed = true;
                    continue;
                }

                // Phase 0: Orbital Transfer Burn (wait realistic transit ETA before entering atmosphere!)
                if (del.Phase == MsrFreightDeliveryPhase.InTransit)
                {
                    if (del.RecallRequested)
                    {
                        SetPadContactMode(pad, ContactStatus.NoContact);
                        AbortDeliveryWithRefund(del, pad: null, "Recalled during orbital transit");
                        _activeDeliveries.RemoveAt(i);
                        changed = true;
                        continue;
                    }

                    del.TransitRemainingSec = Mathf.Max(0f, del.TransitRemainingSec - dt);
                    if (del.TransitRemainingSec > 0.01f)
                    {
                        del.StatusNote = $"{del.FactionName} {del.ShuttleType} in orbital transit — arrival in {FormatEta(del.TransitRemainingSec)}";
                        changed = true;
                        continue;
                    }

                    // Hangar Control: hold cleanly in orbit until player clicks 'Clear to Land' or pulses Activate = 1
                    if (del.HoldForClearance && !del.LandingCleared)
                    {
                        del.Phase = MsrFreightDeliveryPhase.HoldingOrbit;
                        SetPadContactMode(pad, ContactStatus.Holding);
                        del.StatusNote = "Holding in orbit — depressurize & open hangar door, then Clear to Land (or Activate = 1)";
                        changed = true;
                        continue;
                    }

                    // Auto Open-Pad arrival: check pad clear & weather before starting atmospheric de-orbit
                    if (!TryStartShuttleApproach(del, pad))
                    {
                        changed = true;
                        continue;
                    }
                    changed = true;
                    continue;
                }

                // Phase 12: Holding in High Orbit awaiting operator / IC10 Landing Clearance
                if (del.Phase == MsrFreightDeliveryPhase.HoldingOrbit)
                {
                    if (del.RecallRequested)
                    {
                        SetPadContactMode(pad, ContactStatus.NoContact);
                        AbortDeliveryWithRefund(del, pad: null, "Recalled while holding in orbit");
                        _activeDeliveries.RemoveAt(i);
                        changed = true;
                        continue;
                    }

                    SetPadContactMode(pad, ContactStatus.Holding);
                    if (del.HoldForClearance && !del.LandingCleared)
                        continue;

                    if (TryStartShuttleApproach(del, pad))
                        changed = true;
                    continue;
                }

                // Resume shuttle visual cleanly after save/load
                if (del.ActiveShuttle == null && !del.CoroutineRunning)
                {
                    if (del.Phase == MsrFreightDeliveryPhase.Approaching ||
                        del.Phase == MsrFreightDeliveryPhase.Landing ||
                        del.Phase == MsrFreightDeliveryPhase.OpeningDoors)
                    {
                        RunShuttleApproachAsync(del, pad).Forget();
                    }
                    else if (del.Phase == MsrFreightDeliveryPhase.Unloading ||
                             del.Phase == MsrFreightDeliveryPhase.PausedVendingFull ||
                             del.Phase == MsrFreightDeliveryPhase.PausedAtmosphere ||
                             del.Phase == MsrFreightDeliveryPhase.PausedPipeFull ||
                             del.Phase == MsrFreightDeliveryPhase.AwaitingDeparture)
                    {
                        SpawnShuttleParkedOnPad(del, pad);
                    }
                    else if (del.Phase == MsrFreightDeliveryPhase.ClosingDoors ||
                             del.Phase == MsrFreightDeliveryPhase.Departing)
                    {
                        SetPadContactMode(pad, ContactStatus.NoContact);
                        del.Phase = del.RecallRequested ? MsrFreightDeliveryPhase.Aborted : MsrFreightDeliveryPhase.Completed;
                        _activeDeliveries.RemoveAt(i);
                        changed = true;
                        continue;
                    }
                }

                // Phase 13: Unload complete (bay doors closed) — waiting on pad for Depressurize + Door Open + Liftoff Clearance
                if (del.Phase == MsrFreightDeliveryPhase.AwaitingDeparture)
                {
                    SetPadContactMode(pad, ContactStatus.Holding);
                    if (del.DepartureCleared || !del.HoldForClearance || del.RecallRequested)
                    {
                        CompleteDeliveryAndDepart(del, pad);
                        changed = true;
                    }
                    continue;
                }

                // Only unload once landed & doors open
                bool inUnloadPhase = del.Phase == MsrFreightDeliveryPhase.Unloading ||
                                     del.Phase == MsrFreightDeliveryPhase.PausedVendingFull ||
                                     del.Phase == MsrFreightDeliveryPhase.PausedAtmosphere ||
                                     del.Phase == MsrFreightDeliveryPhase.PausedPipeFull;
                if (!inUnloadPhase) continue;

                SetPadContactMode(pad, ContactStatus.Landed);

                // Player Recall check
                if (del.RecallRequested)
                {
                    AbortDeliveryWithRefund(del, pad, "Recalled by operator");
                    changed = true;
                    continue;
                }

                // Pad power / integrity check
                if (!pad.OnOff || pad.Error != 0)
                {
                    del.StallTimerSec += dt;
                    del.StatusNote = $"Pad offline/error — waiting ({Mathf.CeilToInt(Mathf.Max(0f, StallTimeoutSec - del.StallTimerSec))}s before auto-return)";
                    changed = true;
                    if (del.StallTimerSec >= StallTimeoutSec)
                        AbortDeliveryWithRefund(del, pad, "Pad remained offline — returned to orbit");
                    continue;
                }

                // Breathable atmosphere check for pressurized bio/medical cargo
                if (del.RequiresBreathableHangar)
                {
                    MsrLandingPadScanner.EvaluateAtmosphere(pad, out bool breathOk, out _, out _, out _, out _, out string atmNote);
                    if (!breathOk)
                    {
                        if (del.Phase != MsrFreightDeliveryPhase.PausedAtmosphere)
                        {
                            del.Phase = MsrFreightDeliveryPhase.PausedAtmosphere;
                            CloseShuttleDoorsQuietly(del);
                        }
                        if (del.HoldForClearance)
                        {
                            // Under Hangar Control, never auto-abort while the player seals & pressurizes their hangar!
                            del.StallTimerSec = 0f;
                            del.StatusNote = $"Awaiting breathable hangar ({atmNote}) — seal door & pressurize to unload";
                            changed = true;
                            continue;
                        }
                        del.StallTimerSec += dt;
                        int remSec = Mathf.CeilToInt(Mathf.Max(0f, StallTimeoutSec - del.StallTimerSec));
                        del.StatusNote = $"HANGAR ATMOS LOST ({atmNote}) — doors sealed ({remSec}s timeout)";
                        changed = true;
                        if (del.StallTimerSec >= StallTimeoutSec)
                            AbortDeliveryWithRefund(del, pad, "Hangar atmosphere lost — cargo returned to orbit");
                        continue;
                    }
                    else if (del.Phase == MsrFreightDeliveryPhase.PausedAtmosphere)
                    {
                        del.Phase = MsrFreightDeliveryPhase.Unloading;
                        del.StallTimerSec = 0f;
                        del.StatusNote = "Breathable atmosphere ready — opening bay doors & unloading...";
                        OpenShuttleDoorsQuietly(del);
                        changed = true;
                    }
                }

                // Step stack-by-stack or chunk-by-chunk unloading
                float interval = del.IsGasTanker ? GasUnloadIntervalSec : SolidUnloadIntervalSec;
                del.UnloadTimerSec += dt;
                if (del.UnloadTimerSec < interval) continue;
                del.UnloadTimerSec -= interval;

                MsrFreightManifestLine nextLine = FindNextUndeliveredLine(del);
                if (nextLine == null)
                {
                    FinishUnloadOrHoldForDeparture(del, pad);
                    changed = true;
                    continue;
                }

                MsrTradingCatalogItem catItem = MsrTradingCatalog.FindItem(nextLine.ItemId);
                if (catItem == null)
                {
                    nextLine.DeliveredUnits = nextLine.OrderedUnits;
                    changed = true;
                    continue;
                }

                if (catItem.CargoKind == MsrFreightCargoKind.BulkGas)
                {
                    Atmosphere padAtmos = pad.LandingPadNetwork?.Atmosphere;
                    if (padAtmos == null || padAtmos.PressureGassesAndLiquids.ToFloat() >= GasPipeSafetyCapKpa)
                    {
                        del.Phase = MsrFreightDeliveryPhase.PausedPipeFull;
                        del.StallTimerSec += interval;
                        int remSec = Mathf.CeilToInt(Mathf.Max(0f, StallTimeoutSec - del.StallTimerSec));
                        float pMpa = padAtmos != null ? padAtmos.PressureGassesAndLiquids.ToFloat() / 1000f : 0f;
                        del.StatusNote = $"PAD PIPE FULL ({pMpa:F1} MPa) — pump out gas/liquid ({remSec}s timeout)";
                        changed = true;
                        if (del.StallTimerSec >= StallTimeoutSec)
                            AbortDeliveryWithRefund(del, pad, "Pad pipe pressure cap reached — tanker returned to orbit");
                        continue;
                    }

                    InjectGasChunk(padAtmos, catItem);
                    nextLine.DeliveredUnits++;
                    del.Phase = MsrFreightDeliveryPhase.Unloading;
                    del.StallTimerSec = 0f;
                    del.StatusNote = $"Pumping {catItem.DisplayName} ({del.DeliveredUnits}/{del.TotalUnits} lots)";
                    changed = true;
                }
                else
                {
                    bool needRefrig = catItem.RequiresRefrigerated || del.RequiresRefrigeratedVending;
                    Slot freeSlot = MsrLandingPadScanner.FindNextFreeVendorSlot(pad, needRefrig);
                    if (freeSlot == null)
                    {
                        del.Phase = MsrFreightDeliveryPhase.PausedVendingFull;
                        del.StallTimerSec += interval;
                        int remSec = Mathf.CeilToInt(Mathf.Max(0f, StallTimeoutSec - del.StallTimerSec));
                        string vendLbl = needRefrig ? "REFRIGERATED VENDING FULL" : "VENDING FULL";
                        del.StatusNote = $"{vendLbl} — drain chutes or clear slots ({remSec}s timeout)";
                        changed = true;
                        if (del.StallTimerSec >= StallTimeoutSec)
                            AbortDeliveryWithRefund(del, pad, $"{vendLbl} timeout — remaining cargo returned to orbit");
                        continue;
                    }

                    int batchQty = Math.Min(nextLine.RemainingUnits, Math.Max(1, catItem.MaxStackSize));
                    int spawnedQty = SpawnFreightItemInSlot(catItem, batchQty, freeSlot);
                    if (spawnedQty > 0)
                    {
                        nextLine.DeliveredUnits += spawnedQty;
                        del.Phase = MsrFreightDeliveryPhase.Unloading;
                        del.StallTimerSec = 0f;
                        del.StatusNote = $"Unloaded {spawnedQty}x {catItem.DisplayName} ({del.DeliveredUnits}/{del.TotalUnits} items)";
                        changed = true;
                    }
                    else
                    {
                        Debug.LogWarning($"[ModularServerRack] Trading failed to spawn prefab '{catItem.PrefabName}' — skipping & refunding {batchQty} unit(s).");
                        int refundAmt = batchQty * nextLine.PricePerUnitCr;
                        MsrHypervisorContext.AccountCredits += refundAmt;
                        del.RefundedCr += refundAmt;
                        nextLine.DeliveredUnits += batchQty;
                        changed = true;
                    }
                }

                if (del.RemainingUnits == 0)
                {
                    FinishUnloadOrHoldForDeparture(del, pad);
                    changed = true;
                }
            }

            if (changed)
            {
                TradingRevision++;
                MsrHypervisorContext.StateRevision++;
                MsrHypervisorContext.RequestImmediateNetworkSync();
            }
        }

        private static MsrFreightManifestLine FindNextUndeliveredLine(MsrFreightDelivery del)
        {
            for (int i = 0; i < del.Lines.Count; i++)
            {
                if (del.Lines[i] != null && del.Lines[i].RemainingUnits > 0)
                    return del.Lines[i];
            }
            return null;
        }

        private static int SpawnFreightItemInSlot(MsrTradingCatalogItem catItem, int requestedQty, Slot targetSlot)
        {
            if (catItem == null || targetSlot == null || requestedQty <= 0 || string.IsNullOrEmpty(catItem.PrefabName))
                return 0;

            Thing prefab = Prefab.Find(catItem.PrefabName);
            if (prefab == null)
            {
                Debug.LogWarning($"[ModularServerRack] Vanilla prefab '{catItem.PrefabName}' not found in Prefab table.");
                return 0;
            }

            DynamicThing spawned = Thing.Create<DynamicThing>(
                prefab,
                targetSlot.Location.position,
                targetSlot.Location.rotation,
                0L);
            if (spawned == null) return 0;

            int deliveredQty = 1;
            if (spawned is IQuantity qty)
            {
                int maxCap = Math.Max(1, Mathf.FloorToInt(qty.GetMaxQuantity));
                deliveredQty = Mathf.Clamp(requestedQty, 1, maxCap);
                qty.SetQuantity(deliveredQty);
            }

            // Apply engineered plant genetics (Agrizero Super-Cultivars!)
            if (catItem.Genes != null && catItem.Genes.Length > 0 && spawned is Stackable stackable)
            {
                for (int g = 0; g < catItem.Genes.Length; g++)
                    stackable.SetGene(catItem.Genes[g].Gene, catItem.Genes[g].Value);
            }

            // Fill Nuclear Battery Cells to Full charge (Norsec!)
            if (catItem.FillBatteryFull && spawned is IChargable chargable)
                IChargable.SetPower(chargable, BatteryCellState.Full);

            OnServer.MoveToSlot(spawned, targetSlot);
            return deliveredQty;
        }

        private static string FormatEta(float seconds)
        {
            int s = Mathf.Max(0, Mathf.CeilToInt(seconds));
            int m = s / 60;
            int r = s % 60;
            return m > 0 ? $"{m}m {r:00}s" : $"{r}s";
        }

        private static void InjectGasChunk(Atmosphere padAtmos, MsrTradingCatalogItem catItem)
        {
            GasMixture mix = GasMixtureHelper.Create();
            var moles = new MoleQuantity(catItem.GasMolesPerUnit);
            var tempK = new TemperatureKelvin(catItem.GasTempCelsius + 273.15f);
            Mole mole = new Mole(catItem.GasType, moles, MoleEnergy.Zero);
            mix.Add(mole);
            mix.AddEnergy(IdealGas.Energy(mix.HeatCapacity, tempK));
            AtmosphericEventInstance.CreateAdd(padAtmos, mix);
        }

        private static bool TryStartShuttleApproach(MsrFreightDelivery del, LandingPadCenter pad)
        {
            bool hasThresh = pad.GetTaxiThresholdPiece(out _);
            if (!pad.OnOff || pad.Error != 0)
            {
                del.StatusNote = $"Holding in high orbit — pad '{del.PadName}' is offline/error";
                return false;
            }
            if (Weather.WeatherManager.IsWeatherEventRunning && !hasThresh)
            {
                del.StatusNote = "Holding in high orbit — waiting for storm to clear";
                return false;
            }
            if (pad.CurrentTradingContact != null || (pad.Shuttle != null && !OwnsShuttle(pad.Shuttle)))
            {
                del.StatusNote = "Holding in high orbit — waiting for landing pad to clear";
                return false;
            }

            del.Phase = MsrFreightDeliveryPhase.Approaching;
            SetPadContactMode(pad, ContactStatus.Moving);
            del.StatusNote = $"{del.FactionName} {del.ShuttleType} starting atmospheric de-orbit...";
            RunShuttleApproachAsync(del, pad).Forget();
            return true;
        }

        private static void SetPadContactMode(LandingPadCenter pad, ContactStatus status)
        {
            if (pad == null || pad.IsBeingDestroyed || !GameManager.RunSimulation) return;
            if (pad.CurrentTradingContact != null) return;
            int target = (int)status;
            if (pad.Mode != target && pad.InteractMode != null)
                OnServer.Interact(pad.InteractMode, target);
        }

        private static void FinishUnloadOrHoldForDeparture(MsrFreightDelivery del, LandingPadCenter pad)
        {
            if (!del.HistoryRecorded)
            {
                RecordHistory(
                    del,
                    completedFull: true,
                    $"Delivered {del.DeliveredUnits}/{del.TotalUnits} lots ({del.TotalCostCr:N0} Cr)");
                del.HistoryRecorded = true;
            }

            if (del.HoldForClearance && !del.DepartureCleared)
            {
                CloseShuttleDoorsQuietly(del);
                del.Phase = MsrFreightDeliveryPhase.AwaitingDeparture;
                SetPadContactMode(pad, ContactStatus.Holding);
                del.StatusNote = "Unload complete — depressurize hangar, open door & Clear for Liftoff (or Activate = 1)";
                return;
            }

            CompleteDeliveryAndDepart(del, pad);
        }

        private static void CompleteDeliveryAndDepart(MsrFreightDelivery del, LandingPadCenter pad)
        {
            if (!del.HistoryRecorded)
            {
                RecordHistory(
                    del,
                    completedFull: true,
                    $"Delivered {del.DeliveredUnits}/{del.TotalUnits} lots ({del.TotalCostCr:N0} Cr)");
                del.HistoryRecorded = true;
            }
            del.Phase = MsrFreightDeliveryPhase.ClosingDoors;
            del.StatusNote = "Departing to orbit...";
            if (pad != null && del.ActiveShuttle != null)
                RunShuttleDepartAsync(del, pad, aborted: false).Forget();
            else
            {
                SetPadContactMode(pad, ContactStatus.NoContact);
                del.Phase = MsrFreightDeliveryPhase.Completed;
            }
        }

        private static void AbortDeliveryWithRefund(MsrFreightDelivery del, LandingPadCenter pad, string reason)
        {
            int undeliveredCost = 0;
            for (int i = 0; i < del.Lines.Count; i++)
            {
                MsrFreightManifestLine ln = del.Lines[i];
                if (ln != null && ln.RemainingUnits > 0)
                    undeliveredCost += ln.RemainingUnits * ln.PricePerUnitCr;
            }
            int refundCr = Mathf.RoundToInt(undeliveredCost * RecallRefundFraction);
            if (refundCr > 0)
            {
                MsrHypervisorContext.AccountCredits += refundCr;
                del.RefundedCr += refundCr;
            }

            RecordHistory(
                del,
                completedFull: false,
                $"{reason} — {del.DeliveredUnits}/{del.TotalUnits} delivered · +{refundCr:N0} Cr refunded (85%)");
            del.HistoryRecorded = true;

            if (pad != null && del.ActiveShuttle != null && del.HoldForClearance && !del.DepartureCleared && !del.RecallRequested)
            {
                CloseShuttleDoorsQuietly(del);
                del.Phase = MsrFreightDeliveryPhase.AwaitingDeparture;
                SetPadContactMode(pad, ContactStatus.Holding);
                del.StatusNote = $"{reason} (+{refundCr:N0} Cr refunded) — depressurize hangar, open door & Clear for Liftoff (or Activate = 1)";
                return;
            }

            del.Phase = MsrFreightDeliveryPhase.ClosingDoors;
            del.StatusNote = $"Departing early (+{refundCr:N0} Cr refunded on undelivered cargo)...";

            if (pad != null && del.ActiveShuttle != null)
                RunShuttleDepartAsync(del, pad, aborted: true).Forget();
            else
            {
                SetPadContactMode(pad, ContactStatus.NoContact);
                del.Phase = MsrFreightDeliveryPhase.Aborted;
            }
        }

        private static void RecordHistory(MsrFreightDelivery del, bool completedFull, string summary)
        {
            _recentDeliveries.Insert(0, new MsrFreightHistoryEntry
            {
                FactionName = del.FactionName,
                PadName = del.PadName,
                DeliveredUnits = del.DeliveredUnits,
                OrderedUnits = del.TotalUnits,
                NetCostCr = Math.Max(0, del.TotalCostCr - del.RefundedCr),
                CompletedFull = completedFull,
                Summary = summary
            });
            while (_recentDeliveries.Count > MaxHistoryEntries)
                _recentDeliveries.RemoveAt(_recentDeliveries.Count - 1);
        }

        // =====================================================================
        // NATIVE 3D SHUTTLE ANIMATION PIPELINE (REAL STATIONEERS SHUTTLES!)
        // =====================================================================
        private static Vector2 GetDeorbitDistance(ShuttleType type)
        {
            switch (type)
            {
                case ShuttleType.Small:
                case ShuttleType.SmallGas:
                    return new Vector2(100f, 75f);
                case ShuttleType.Medium:
                case ShuttleType.MediumGas:
                    return new Vector2(200f, 150f);
                case ShuttleType.Large:
                case ShuttleType.LargeGas:
                    return new Vector2(300f, 260f);
                default:
                    return new Vector2(120f, 90f);
            }
        }

        private static IWaypoint GetFirstApproachWaypoint(LandingPadCenter pad)
        {
            IWaypoint wp = pad;
            while (wp.PreviousWaypoint != null)
                wp = wp.PreviousWaypoint;
            if (!ReferenceEquals(wp, pad))
                return wp;
            float h = Mathf.Max(8f, pad.VirtualWaypointHeight);
            return new VirtualWaypoint(pad.WaypointPosition + Vector3.up * h, pad.WaypointForward, WaypointType.PadCenterHeight)
            {
                NextWaypoint = pad
            };
        }

        private static void SpawnShuttleParkedOnPad(MsrFreightDelivery del, LandingPadCenter pad)
        {
            try
            {
                if (Singleton<TraderShuttlePool>.Instance == null) return;
                TraderShuttle sh = Singleton<TraderShuttlePool>.Instance.RequestShuttle(del.ShuttleType);
                sh.LandingPadCenter = pad;
                del.ActiveShuttle = sh;
                Vector3 rot = Quaternion.LookRotation(pad.WaypointForward).eulerAngles;
                sh.AnimationHandler.SetShuttlePositionAndRotation(pad.WaypointPosition, rot);
                sh.AnimationHandler.LandImmediate(pad);
                if (del.Phase != MsrFreightDeliveryPhase.PausedAtmosphere &&
                    del.Phase != MsrFreightDeliveryPhase.AwaitingDeparture)
                    sh.AnimationHandler.SetAnimationState(ShuttleAnimationState.OpenDoors);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ModularServerRack] Failed to respawn landed freight shuttle on load: {ex.Message}");
            }
        }

        private static void CloseShuttleDoorsQuietly(MsrFreightDelivery del)
        {
            if (del?.ActiveShuttle == null || del.ActiveShuttle.IsBeingDestroyed) return;
            try
            {
                del.ActiveShuttle.AnimationHandler.CloseDoors().Forget();
            }
            catch { }
        }

        private static void OpenShuttleDoorsQuietly(MsrFreightDelivery del)
        {
            if (del?.ActiveShuttle == null || del.ActiveShuttle.IsBeingDestroyed) return;
            try
            {
                del.ActiveShuttle.AnimationHandler.OpenDoors().Forget();
            }
            catch { }
        }

        private static async UniTaskVoid RunShuttleApproachAsync(MsrFreightDelivery del, LandingPadCenter pad)
        {
            if (del == null || pad == null || del.CoroutineRunning) return;
            del.CoroutineRunning = true;
            try
            {
                await UniTask.SwitchToMainThread();
                if (Singleton<TraderShuttlePool>.Instance == null || pad.IsBeingDestroyed)
                {
                    del.Phase = MsrFreightDeliveryPhase.Unloading;
                    del.CoroutineRunning = false;
                    return;
                }

                // Ensure virtual center offset matches the ordered shuttle size
                pad.CheckPadSize(del.ShuttleType == ShuttleType.Large || del.ShuttleType == ShuttleType.LargeGas
                    ? new Vector2(6f, 6f)
                    : (del.ShuttleType == ShuttleType.Medium || del.ShuttleType == ShuttleType.MediumGas
                        ? new Vector2(5f, 5f)
                        : new Vector2(3f, 3f)));

                TraderShuttle shuttle = Singleton<TraderShuttlePool>.Instance.RequestShuttle(del.ShuttleType);
                shuttle.LandingPadCenter = pad;
                del.ActiveShuttle = shuttle;

                Vector2 deorbit = GetDeorbitDistance(del.ShuttleType);
                IWaypoint firstWp = GetFirstApproachWaypoint(pad);
                var spawnWp = new VirtualWaypoint(
                    firstWp.WaypointPosition + firstWp.WaypointForward.normalized * (-1f * deorbit.x) + new Vector3(0f, deorbit.y, 0f),
                    firstWp.WaypointForward,
                    WaypointType.BeaconDeorbit)
                {
                    NextWaypoint = firstWp
                };

                Vector3 spawnRot = (firstWp as Thing)?.ThingTransform.eulerAngles
                    ?? Quaternion.LookRotation(firstWp.WaypointForward).eulerAngles;

                del.Phase = MsrFreightDeliveryPhase.Approaching;
                SetPadContactMode(pad, ContactStatus.Moving);
                del.StatusNote = $"{del.FactionName} shuttle entering atmosphere...";
                TradingRevision++;

                shuttle.AnimationHandler.SetShuttlePositionAndRotation(spawnWp.WaypointPosition, spawnRot);
                await shuttle.AnimationHandler.EnterAtmosphere(spawnWp);

                IWaypoint fromWp = spawnWp;
                IWaypoint toWp = spawnWp.NextWaypoint;
                while (toWp != null)
                {
                    if (!IsShuttleAlive(del, pad))
                    {
                        del.CoroutineRunning = false;
                        return;
                    }
                    if (toWp.WaypointType == WaypointType.RunwayStart || toWp.WaypointType == WaypointType.RunwayStop)
                    {
                        fromWp = toWp;
                        toWp = toWp.NextWaypoint;
                        continue;
                    }
                    if (toWp.WaypointType == WaypointType.PadCenter && fromWp.WaypointType == WaypointType.Beacon)
                    {
                        float h = Mathf.Max(8f, pad.VirtualWaypointHeight);
                        var hoverWp = new VirtualWaypoint(toWp.WaypointPosition + Vector3.up * h, toWp.WaypointForward, WaypointType.PadCenterHeight)
                        {
                            NextWaypoint = toWp
                        };
                        toWp = hoverWp;
                    }
                    if (!toWp.IsLinkedToCenter())
                    {
                        await shuttle.DepartInvalid(shuttle.AnimationHandler.GetAnimationState());
                        del.ActiveShuttle = null;
                        AbortDeliveryWithRefund(del, null, "Approach path broken");
                        del.CoroutineRunning = false;
                        return;
                    }

                    await shuttle.AnimationHandler.MoveTo(toWp, fromWp);
                    if (!IsShuttleAlive(del, pad))
                    {
                        del.CoroutineRunning = false;
                        return;
                    }

                    // Respect Hangar Taxi Hold doors! Wait for pad.Activate == 1 or UI clearance
                    if (toWp.WaypointType == WaypointType.TaxiHold)
                    {
                        del.HoldingAtTaxiTile = true;
                        del.TaxiClearanceGranted = false;
                        SetPadContactMode(pad, ContactStatus.Holding);
                        del.StatusNote = "Holding at hangar threshold — open door & Clear Taxi Hold (or Activate = 1)";
                        TradingRevision++;
                        MsrHypervisorContext.RequestImmediateNetworkSync();
                        while (pad != null && !pad.IsBeingDestroyed && pad.Activate == 0 && !del.TaxiClearanceGranted && IsShuttleAlive(del, pad) && !del.RecallRequested)
                            await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate);
                        del.HoldingAtTaxiTile = false;
                        del.TaxiClearanceGranted = false;
                        if (!IsShuttleAlive(del, pad))
                        {
                            del.CoroutineRunning = false;
                            return;
                        }
                        if (del.RecallRequested)
                        {
                            AbortDeliveryWithRefund(del, pad, "Recalled while holding at hangar");
                            del.CoroutineRunning = false;
                            return;
                        }
                        SetPadContactMode(pad, ContactStatus.Moving);
                    }

                    fromWp = toWp;
                    toWp = toWp.NextWaypoint;
                }

                if (!IsShuttleAlive(del, pad))
                {
                    del.CoroutineRunning = false;
                    return;
                }

                del.Phase = MsrFreightDeliveryPhase.Landing;
                del.StatusNote = $"Touching down on '{pad.DisplayName}'...";
                TradingRevision++;

                await shuttle.AnimationHandler.RotateTowards(pad.WaypointForward);
                if (!IsShuttleAlive(del, pad)) { del.CoroutineRunning = false; return; }

                await shuttle.AnimationHandler.TouchDown();
                if (!IsShuttleAlive(del, pad)) { del.CoroutineRunning = false; return; }

                SetPadContactMode(pad, ContactStatus.Landed);

                // If route requires breathable atmosphere and the hangar is still depressurized from landing,
                // keep cargo doors sealed until the player closes the hangar door & pressurizes the room!
                if (del.RequiresBreathableHangar)
                {
                    MsrLandingPadScanner.EvaluateAtmosphere(pad, out bool breathOk, out _, out _, out _, out _, out string atmNote);
                    if (!breathOk)
                    {
                        del.Phase = MsrFreightDeliveryPhase.PausedAtmosphere;
                        del.UnloadTimerSec = 0f;
                        del.StallTimerSec = 0f;
                        del.StatusNote = $"Landed (doors sealed) — seal hangar & pressurize to breathable O2 ({atmNote})";
                        TradingRevision++;
                        MsrHypervisorContext.RequestImmediateNetworkSync();
                        return;
                    }
                }

                del.Phase = MsrFreightDeliveryPhase.OpeningDoors;
                del.StatusNote = "Opening automated cargo bay doors...";
                TradingRevision++;

                await shuttle.AnimationHandler.OpenDoors();
                if (!IsShuttleAlive(del, pad)) { del.CoroutineRunning = false; return; }

                del.Phase = MsrFreightDeliveryPhase.Unloading;
                del.UnloadTimerSec = 0f;
                del.StallTimerSec = 0f;
                del.StatusNote = $"Unloading {del.TotalUnits} cargo lot(s) into pad network...";
                TradingRevision++;
                MsrHypervisorContext.RequestImmediateNetworkSync();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ModularServerRack] Shuttle approach error on '{del.PadName}': {ex.Message}");
                if (del.Phase == MsrFreightDeliveryPhase.Approaching ||
                    del.Phase == MsrFreightDeliveryPhase.Landing ||
                    del.Phase == MsrFreightDeliveryPhase.OpeningDoors)
                {
                    // Fall back cleanly to unloading so player never loses credits to a path glitch
                    del.Phase = MsrFreightDeliveryPhase.Unloading;
                    del.StatusNote = "Cargo transfer active (fallback link)";
                    TradingRevision++;
                }
            }
            finally
            {
                del.CoroutineRunning = false;
            }
        }

        private static async UniTaskVoid RunShuttleDepartAsync(MsrFreightDelivery del, LandingPadCenter pad, bool aborted)
        {
            if (del == null || del.CoroutineRunning) return;
            del.CoroutineRunning = true;
            try
            {
                await UniTask.SwitchToMainThread();
                TraderShuttle shuttle = del.ActiveShuttle;
                if (shuttle != null && !shuttle.IsBeingDestroyed && pad != null && !pad.IsBeingDestroyed)
                {
                    del.Phase = MsrFreightDeliveryPhase.Departing;
                    SetPadContactMode(pad, ContactStatus.Moving);
                    TradingRevision++;

                    try { await shuttle.AnimationHandler.CloseDoors(); } catch { }
                    if (!IsShuttleAlive(del, pad)) return;

                    await shuttle.AnimationHandler.LiftUp();

                    IWaypoint fromWp = null;
                    IWaypoint toWp = pad;
                    if (IsShuttleAlive(del, pad) && toWp.PreviousWaypoint != null)
                    {
                        while (toWp != null && IsShuttleAlive(del, pad))
                        {
                            if (ReferenceEquals(toWp, pad) && toWp.PreviousWaypoint != null && toWp.PreviousWaypoint.WaypointType == WaypointType.Beacon)
                            {
                                float h = Mathf.Max(8f, pad.VirtualWaypointHeight);
                                toWp = new VirtualWaypoint(pad.WaypointPosition + Vector3.up * h, pad.WaypointForward, WaypointType.PadCenterHeight)
                                {
                                    PreviousWaypoint = toWp.PreviousWaypoint
                                };
                            }
                            if (toWp.WaypointType == WaypointType.RunwayStart || toWp.WaypointType == WaypointType.RunwayStop)
                            {
                                toWp = toWp.PreviousWaypoint;
                                continue;
                            }
                            await shuttle.AnimationHandler.MoveTo(toWp, toWp.NextWaypoint);
                            if (toWp.WaypointType == WaypointType.TaxiHold && IsShuttleAlive(del, pad))
                            {
                                del.HoldingAtTaxiTile = true;
                                del.TaxiClearanceGranted = false;
                                SetPadContactMode(pad, ContactStatus.Holding);
                                del.StatusNote = "Holding at hangar exit threshold — open door & Clear Taxi Hold (or Activate = 1)";
                                TradingRevision++;
                                MsrHypervisorContext.RequestImmediateNetworkSync();
                                while (pad != null && !pad.IsBeingDestroyed && pad.Activate == 0 && !del.TaxiClearanceGranted && IsShuttleAlive(del, pad))
                                    await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate);
                                del.HoldingAtTaxiTile = false;
                                del.TaxiClearanceGranted = false;
                                SetPadContactMode(pad, ContactStatus.Moving);
                            }
                            fromWp = toWp;
                            toWp = toWp.PreviousWaypoint;
                        }
                    }
                    else if (IsShuttleAlive(del, pad))
                    {
                        float h = Mathf.Max(8f, pad.VirtualWaypointHeight);
                        var climbWp = new VirtualWaypoint(pad.WaypointPosition + Vector3.up * h, pad.WaypointForward, WaypointType.Taxi);
                        await shuttle.AnimationHandler.MoveTo(climbWp, pad);
                        if (IsShuttleAlive(del, pad))
                            await shuttle.AnimationHandler.RotateTowards(-pad.WaypointForward);
                    }

                    if (shuttle != null && !shuttle.IsBeingDestroyed)
                    {
                        if (fromWp != null)
                            await shuttle.AnimationHandler.RotateTowards(-fromWp.WaypointForward);
                        await shuttle.AnimationHandler.LeaveAtmosphere();
                        shuttle.LandingPadCenter = null;
                        shuttle.DestroyShuttle();
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ModularServerRack] Shuttle departure error: {ex.Message}");
                if (del.ActiveShuttle != null)
                {
                    try { del.ActiveShuttle.DestroyShuttle(); } catch { }
                }
            }
            finally
            {
                SetPadContactMode(pad, ContactStatus.NoContact);
                del.HoldingAtTaxiTile = false;
                del.TaxiClearanceGranted = false;
                del.ActiveShuttle = null;
                del.Phase = aborted ? MsrFreightDeliveryPhase.Aborted : MsrFreightDeliveryPhase.Completed;
                del.CoroutineRunning = false;
                TradingRevision++;
                MsrHypervisorContext.StateRevision++;
                MsrHypervisorContext.RequestImmediateNetworkSync();
            }
        }

        private static bool IsShuttleAlive(MsrFreightDelivery del, LandingPadCenter pad)
        {
            return del != null &&
                   del.ActiveShuttle != null &&
                   !del.ActiveShuttle.IsBeingDestroyed &&
                   pad != null &&
                   !pad.IsBeingDestroyed &&
                   GameManager.GameState == GameState.Running;
        }

        private static MsrLandingPadSnapshot FindPadInSnapshot(MsrNetworkSnapshot snap, long padCenterRefId)
        {
            if (snap?.LandingPads == null) return null;
            for (int i = 0; i < snap.LandingPads.Count; i++)
            {
                if (snap.LandingPads[i] != null && snap.LandingPads[i].PadCenterRefId == padCenterRefId)
                    return snap.LandingPads[i];
            }
            return null;
        }

        // =====================================================================
        // PERSISTENCE & MULTIPLAYER SYNC (TRUN / TRDL / TRLN / TRHS)
        // =====================================================================
        public static void AppendSerializedLines(StringBuilder sb)
        {
            var inv = CultureInfo.InvariantCulture;
            foreach (string routeId in _commissionedRoutes)
                sb.AppendLine($"TRUN|{Esc(routeId)}");

            foreach (var kv in _padHangarControl)
                sb.AppendLine(string.Format(inv, "TRPD|{0}|{1}", kv.Key, kv.Value ? 1 : 0));

            for (int i = 0; i < _activeDeliveries.Count; i++)
            {
                MsrFreightDelivery d = _activeDeliveries[i];
                if (d == null || !d.IsActive) continue;
                sb.AppendLine(string.Format(inv,
                    "TRDL|{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}|{8}|{9}|{10}|{11}|{12}|{13}|{14:R}|{15}|{16:R}|{17:R}|{18}|{19}|{20}|{21}",
                    d.DeliveryId, d.NetworkScopeId, d.PadCenterRefId, Esc(d.PadName),
                    Esc(d.RouteId), Esc(d.FactionName), (int)d.ShuttleType,
                    d.RequiresBreathableHangar ? 1 : 0,
                    d.RequiresRefrigeratedVending ? 1 : 0,
                    d.IsGasTanker ? 1 : 0,
                    (int)d.Phase, Esc(d.StatusNote), d.TotalCostCr, d.RefundedCr,
                    d.StallTimerSec, d.RecallRequested ? 1 : 0,
                    d.TransitTotalSec, d.TransitRemainingSec,
                    d.HoldForClearance ? 1 : 0,
                    d.LandingCleared ? 1 : 0,
                    d.DepartureCleared ? 1 : 0,
                    d.HistoryRecorded ? 1 : 0));

                for (int k = 0; k < d.Lines.Count; k++)
                {
                    MsrFreightManifestLine ln = d.Lines[k];
                    if (ln == null) continue;
                    sb.AppendLine(string.Format(inv,
                        "TRLN|{0}|{1}|{2}|{3}|{4}|{5}",
                        d.DeliveryId, Esc(ln.ItemId), Esc(ln.DisplayName),
                        ln.OrderedUnits, ln.DeliveredUnits, ln.PricePerUnitCr));
                }
            }

            for (int i = 0; i < _recentDeliveries.Count; i++)
            {
                MsrFreightHistoryEntry h = _recentDeliveries[i];
                if (h == null) continue;
                sb.AppendLine(string.Format(inv,
                    "TRHS|{0}|{1}|{2}|{3}|{4}|{5}|{6}",
                    Esc(h.FactionName), Esc(h.PadName), h.DeliveredUnits, h.OrderedUnits,
                    h.NetCostCr, h.CompletedFull ? 1 : 0, Esc(h.Summary)));
            }
        }

        public static void ImportSerializedLine(string[] p)
        {
            if (p == null || p.Length < 2) return;
            switch (p[0])
            {
                case "TRUN":
                    string rid = Unesc(p[1]);
                    if (!string.IsNullOrEmpty(rid))
                        _commissionedRoutes.Add(rid);
                    break;

                case "TRPD":
                    if (p.Length >= 3)
                    {
                        long padId = ParseLong(p[1]);
                        if (padId != 0L)
                            _padHangarControl[padId] = ParseInt(p[2]) != 0;
                    }
                    break;

                case "TRDL":
                    if (p.Length >= 16)
                    {
                        int id = ParseInt(p[1]);
                        if (id >= _nextDeliveryId) _nextDeliveryId = id + 1;
                        var del = new MsrFreightDelivery
                        {
                            DeliveryId = id,
                            NetworkScopeId = ParseLong(p[2]),
                            PadCenterRefId = ParseLong(p[3]),
                            PadName = Unesc(p[4]),
                            RouteId = Unesc(p[5]),
                            FactionName = Unesc(p[6]),
                            ShuttleType = (ShuttleType)ParseInt(p[7]),
                            RequiresBreathableHangar = ParseInt(p[8]) != 0,
                            RequiresRefrigeratedVending = ParseInt(p[9]) != 0,
                            IsGasTanker = ParseInt(p[10]) != 0,
                            Phase = (MsrFreightDeliveryPhase)Mathf.Clamp(ParseInt(p[11]), 0, 13),
                            StatusNote = Unesc(p[12]),
                            TotalCostCr = ParseInt(p[13]),
                            RefundedCr = ParseInt(p[14]),
                            StallTimerSec = ParseFloat(p[15]),
                            RecallRequested = p.Length >= 17 && ParseInt(p[16]) != 0,
                            TransitTotalSec = p.Length >= 18 ? Math.Max(0f, ParseFloat(p[17])) : 0f,
                            TransitRemainingSec = p.Length >= 19 ? Math.Max(0f, ParseFloat(p[18])) : 0f,
                            HoldForClearance = p.Length >= 20 && ParseInt(p[19]) != 0,
                            LandingCleared = p.Length >= 21 && ParseInt(p[20]) != 0,
                            DepartureCleared = p.Length >= 22 && ParseInt(p[21]) != 0,
                            HistoryRecorded = p.Length >= 23 && ParseInt(p[22]) != 0
                        };
                        _activeDeliveries.Add(del);
                    }
                    break;

                case "TRLN":
                    if (p.Length >= 7)
                    {
                        int delId = ParseInt(p[1]);
                        MsrFreightDelivery owner = null;
                        for (int i = _activeDeliveries.Count - 1; i >= 0; i--)
                        {
                            if (_activeDeliveries[i].DeliveryId == delId) { owner = _activeDeliveries[i]; break; }
                        }
                        if (owner != null)
                        {
                            owner.Lines.Add(new MsrFreightManifestLine
                            {
                                ItemId = Unesc(p[2]),
                                DisplayName = Unesc(p[3]),
                                OrderedUnits = ParseInt(p[4]),
                                DeliveredUnits = ParseInt(p[5]),
                                PricePerUnitCr = ParseInt(p[6])
                            });
                        }
                    }
                    break;

                case "TRHS":
                    if (p.Length >= 8)
                    {
                        _recentDeliveries.Add(new MsrFreightHistoryEntry
                        {
                            FactionName = Unesc(p[1]),
                            PadName = Unesc(p[2]),
                            DeliveredUnits = ParseInt(p[3]),
                            OrderedUnits = ParseInt(p[4]),
                            NetCostCr = ParseInt(p[5]),
                            CompletedFull = ParseInt(p[6]) != 0,
                            Summary = Unesc(p[7])
                        });
                    }
                    break;
            }
            TradingRevision++;
        }

        private static string Esc(string s) => string.IsNullOrEmpty(s) ? string.Empty : s.Replace("|", "/").Replace("\r", " ").Replace("\n", " ");
        private static string Unesc(string s) => s ?? string.Empty;
        private static int ParseInt(string s) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;
        private static long ParseLong(string s) => long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : 0L;
        private static float ParseFloat(string s) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : 0f;
    }
}
