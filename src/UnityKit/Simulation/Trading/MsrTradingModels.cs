using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.Genetics;
using Assets.Scripts.Objects.Electrical;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    public enum MsrTradingFactionId
    {
        RecursoEspaciais = 0,
        ExMin            = 1,
        TkSystemsXigo    = 2,
        Agrizero         = 3,
        AsuraBiomedia    = 4,
        Sinotai          = 5,
        Norsec           = 6
    }

    public enum MsrPadSizeTier
    {
        None   = 0,
        Small  = 1, // 3x3 tiles (up to 10 stacks)
        Medium = 2, // 5x5 tiles (up to 30 stacks)
        Large  = 3  // 6x6 tiles (up to 80 stacks — matches vanilla TraderContact.RequiredPadSize!)
    }

    public enum MsrFreightCargoKind
    {
        SolidItem = 0,
        BulkGas   = 1
    }

    public enum MsrFreightDeliveryPhase
    {
        InTransit         = 0, // Orbital transfer burn before entering planet atmosphere
        Approaching       = 1,
        Landing           = 2,
        OpeningDoors      = 3,
        Unloading         = 4,
        PausedVendingFull = 5,
        PausedAtmosphere  = 6,
        PausedPipeFull    = 7,
        ClosingDoors      = 8,
        Departing         = 9,
        Completed         = 10,
        Aborted           = 11,
        HoldingOrbit      = 12, // Transit done; holding in orbit awaiting Landing Clearance (UI or Activate = 1)
        AwaitingDeparture = 13  // Unload complete (doors closed); parked on pad awaiting Liftoff Clearance (UI or Activate = 1)
    }

    public readonly struct MsrGeneModifier
    {
        public readonly Gene Gene;
        public readonly float Value;

        public MsrGeneModifier(Gene gene, float value)
        {
            Gene = gene;
            Value = value;
        }
    }

    /// <summary>
    /// Single deterministic catalog item offered by a commissioned Stationeers Faction.
    /// Maps 1:1 to either a verified vanilla PrefabName (solid item/seed/plant/equipment)
    /// or a bulk Chemistry.GasType chunk pumped into LandingPadNetwork.Atmosphere.
    /// </summary>
    public sealed class MsrTradingCatalogItem
    {
        public readonly string ItemId;
        public readonly string RouteId;
        public readonly string DisplayName;
        public readonly string Category;
        public readonly string Note;
        public readonly MsrFreightCargoKind CargoKind;
        public readonly string PrefabName;
        public readonly int MaxStackSize;           // Max individual items packed into 1 Vending Machine slot
        public readonly Chemistry.GasType GasType;  // Bulk gas/liquid type (Sinotai tankers)
        public readonly float GasMolesPerUnit;      // Moles per ordered lot (100 mol standard)
        public readonly float GasTempCelsius;       // Delivery temperature (°C)
        public readonly int PricePerUnitCr;         // Cost in Credits per 1 single item (or 1x 100 mol gas lot)
        public readonly bool RequiresRefrigerated;  // Prefers/requires VendingMachineRefrigerated
        public readonly bool FillBatteryFull;       // Sets IChargable to BatteryCellState.Full (Nuclear cells)
        public readonly MsrGeneModifier[] Genes;    // Optional vanilla Gene modifiers (Agrizero super-cultivars)

        public MsrTradingCatalogItem(
            string itemId,
            string routeId,
            string displayName,
            string category,
            string note,
            string prefabName,
            int maxStackSize,
            int pricePerUnitCr,
            bool requiresRefrigerated = false,
            bool fillBatteryFull = false,
            MsrGeneModifier[] genes = null)
        {
            ItemId = itemId;
            RouteId = routeId;
            DisplayName = displayName;
            Category = category;
            Note = note ?? string.Empty;
            CargoKind = MsrFreightCargoKind.SolidItem;
            PrefabName = prefabName;
            MaxStackSize = Math.Max(1, maxStackSize);
            GasType = Chemistry.GasType.Undefined;
            GasMolesPerUnit = 0f;
            GasTempCelsius = 20f;
            PricePerUnitCr = Math.Max(1, pricePerUnitCr);
            RequiresRefrigerated = requiresRefrigerated;
            FillBatteryFull = fillBatteryFull;
            Genes = genes;
        }

        public int ComputeRequiredStacks(int unitCount)
        {
            if (unitCount <= 0) return 0;
            if (CargoKind == MsrFreightCargoKind.BulkGas) return unitCount;
            int cap = Math.Max(1, MaxStackSize);
            return (unitCount + cap - 1) / cap;
        }

        public static MsrTradingCatalogItem CreateGas(
            string itemId,
            string routeId,
            string displayName,
            string category,
            string note,
            Chemistry.GasType gasType,
            float molesPerUnit,
            float tempCelsius,
            int pricePerUnitCr)
        {
            return new MsrTradingCatalogItem(
                itemId, routeId, displayName, category, note,
                gasType, molesPerUnit, tempCelsius, pricePerUnitCr);
        }

        private MsrTradingCatalogItem(
            string itemId,
            string routeId,
            string displayName,
            string category,
            string note,
            Chemistry.GasType gasType,
            float molesPerUnit,
            float tempCelsius,
            int pricePerUnitCr)
        {
            ItemId = itemId;
            RouteId = routeId;
            DisplayName = displayName;
            Category = category;
            Note = note ?? string.Empty;
            CargoKind = MsrFreightCargoKind.BulkGas;
            PrefabName = string.Empty;
            MaxStackSize = 1;
            GasType = gasType;
            GasMolesPerUnit = Math.Max(10f, molesPerUnit);
            GasTempCelsius = tempCelsius;
            PricePerUnitCr = Math.Max(1, pricePerUnitCr);
            RequiresRefrigerated = false;
            FillBatteryFull = false;
            Genes = null;
        }
    }

    /// <summary>
    /// Definition of one Faction Supply Route &amp; its Qualification Trial (Route Commissioning).
    /// Players can run and complete Qualification Trials BEFORE building any Landing Pad;
    /// physical pad/hangar/vending/gas gates are verified live when dispatching a cargo shuttle.
    /// </summary>
    public sealed class MsrTradingRouteDef
    {
        public readonly int Index;
        public readonly string RouteId;
        public readonly MsrTradingFactionId Faction;
        public readonly string FactionName;
        public readonly string FactionTag;
        public readonly int Tier;
        public readonly string PrereqRouteId;
        public readonly string RouteTitle;
        public readonly string TrialTitle;
        public readonly string LoreBrief;
        public readonly string UnlockSummary;

        // Physical Logistics Gates (checked at Shuttle Dispatch — NOT blocking Qualification Trials!)
        public readonly MsrPadSizeTier MinPadSize;
        public readonly bool IsGasTankerRoute;
        public readonly bool RequiresBreathableHangar;
        public readonly bool RequiresRefrigeratedVending;
        public readonly bool RequiresL2SecurityForDispatch;

        // Qualification Trial Server Workload Spec
        public readonly MsrHostingPathKind TrialPath;
        public readonly MsrWorkloadMode TrialMode;
        public readonly int TrialVmCount;
        public readonly int VmCpuCores;
        public readonly int VmRamGb;
        public readonly int VmGpuCores;
        public readonly int VmGpuVramGb;
        public readonly float VmStorageTb;
        public readonly float VmStorageIoGbps;
        public readonly float VmWanGbps;
        public readonly float ExtraStorageTb;
        public readonly int MinWanTier;
        public readonly bool RequiresPinFirewall;
        public readonly bool RequiresBlackBoxL2;
        public readonly bool StrictZeroThrottle;
        public readonly float InitialDownloadGb;
        public readonly float UploadResultGb;
        public readonly float BatchWorkUnits;       // Used when TrialMode == BatchJob
        public readonly float BatchDeadlineSec;     // Used when TrialMode == BatchJob
        public readonly int SlaTermDays;            // Used when TrialMode == SlaContinuous (1 day = 1200s)
        public readonly int ReputationReward;

        public MsrTradingRouteDef(
            int index,
            string routeId,
            MsrTradingFactionId faction,
            string factionName,
            string factionTag,
            int tier,
            string prereqRouteId,
            string routeTitle,
            string trialTitle,
            string loreBrief,
            string unlockSummary,
            MsrPadSizeTier minPadSize,
            bool isGasTankerRoute,
            bool requiresBreathableHangar,
            bool requiresRefrigeratedVending,
            bool requiresL2SecurityForDispatch,
            MsrHostingPathKind trialPath,
            MsrWorkloadMode trialMode,
            int trialVmCount,
            int vmCpuCores,
            int vmRamGb,
            int vmGpuCores,
            int vmGpuVramGb,
            float vmStorageTb,
            float vmStorageIoGbps,
            float vmWanGbps,
            float extraStorageTb,
            int minWanTier,
            bool requiresPinFirewall,
            bool requiresBlackBoxL2,
            bool strictZeroThrottle,
            float initialDownloadGb,
            float uploadResultGb,
            float batchWorkUnits,
            float batchDeadlineSec,
            int slaTermDays,
            int reputationReward)
        {
            Index = index;
            RouteId = routeId;
            Faction = faction;
            FactionName = factionName;
            FactionTag = factionTag;
            Tier = tier;
            PrereqRouteId = prereqRouteId ?? string.Empty;
            RouteTitle = routeTitle;
            TrialTitle = trialTitle;
            LoreBrief = loreBrief;
            UnlockSummary = unlockSummary;
            MinPadSize = minPadSize;
            IsGasTankerRoute = isGasTankerRoute;
            RequiresBreathableHangar = requiresBreathableHangar;
            RequiresRefrigeratedVending = requiresRefrigeratedVending;
            RequiresL2SecurityForDispatch = requiresL2SecurityForDispatch;
            TrialPath = trialPath;
            TrialMode = trialMode;
            TrialVmCount = Math.Max(1, trialVmCount);
            VmCpuCores = vmCpuCores;
            VmRamGb = vmRamGb;
            VmGpuCores = vmGpuCores;
            VmGpuVramGb = vmGpuVramGb;
            VmStorageTb = vmStorageTb;
            VmStorageIoGbps = vmStorageIoGbps;
            VmWanGbps = vmWanGbps;
            ExtraStorageTb = extraStorageTb;
            MinWanTier = minWanTier;
            RequiresPinFirewall = requiresPinFirewall;
            RequiresBlackBoxL2 = requiresBlackBoxL2;
            StrictZeroThrottle = strictZeroThrottle;
            InitialDownloadGb = initialDownloadGb;
            UploadResultGb = uploadResultGb;
            BatchWorkUnits = batchWorkUnits;
            BatchDeadlineSec = batchDeadlineSec;
            SlaTermDays = slaTermDays;
            ReputationReward = reputationReward;
        }

        public int ReservedOfferId => -1000 - Index;
    }

    public sealed class MsrFreightManifestLine
    {
        public string ItemId = string.Empty;
        public string DisplayName = string.Empty;
        public int OrderedUnits;
        public int DeliveredUnits;
        public int PricePerUnitCr;

        public int RemainingUnits => Math.Max(0, OrderedUnits - DeliveredUnits);
    }

    /// <summary>
    /// Live in-flight or unloading orbital cargo shuttle order tracked by <see cref="MsrTradingEngine"/>.
    /// Persisted via TRDL| records so save/load mid-delivery resumes cleanly.
    /// </summary>
    public sealed class MsrFreightDelivery
    {
        public int DeliveryId;
        public long NetworkScopeId;
        public long PadCenterRefId;
        public string PadName = string.Empty;
        public string RouteId = string.Empty;
        public string FactionName = string.Empty;
        public ShuttleType ShuttleType = ShuttleType.Small;
        public bool RequiresBreathableHangar;
        public bool RequiresRefrigeratedVending;
        public bool IsGasTanker;
        public MsrFreightDeliveryPhase Phase = MsrFreightDeliveryPhase.InTransit;
        public string StatusNote = "Orbital transfer burn...";
        public int TotalCostCr;
        public int RefundedCr;
        public float TransitTotalSec;
        public float TransitRemainingSec;
        public float UnloadTimerSec;
        public float StallTimerSec;
        public float PhaseElapsedSec;
        public bool RecallRequested;
        public bool HoldForClearance;
        public bool LandingCleared;
        public bool DepartureCleared;
        public bool HistoryRecorded;
        public readonly List<MsrFreightManifestLine> Lines = new List<MsrFreightManifestLine>(8);

        // Runtime-only 3D shuttle reference (null in headless preview / before spawn)
        [NonSerialized]
        internal TraderShuttle ActiveShuttle;
        [NonSerialized]
        internal bool CoroutineRunning;
        [NonSerialized]
        internal bool HoldingAtTaxiTile;
        [NonSerialized]
        internal bool TaxiClearanceGranted;

        public float TransitFraction => TransitTotalSec > 0.1f
            ? Mathf.Clamp01(1f - (TransitRemainingSec / TransitTotalSec))
            : 1f;

        public int TotalUnits
        {
            get
            {
                int sum = 0;
                for (int i = 0; i < Lines.Count; i++) sum += Lines[i].OrderedUnits;
                return sum;
            }
        }

        public int DeliveredUnits
        {
            get
            {
                int sum = 0;
                for (int i = 0; i < Lines.Count; i++) sum += Lines[i].DeliveredUnits;
                return sum;
            }
        }

        public int RemainingUnits => Math.Max(0, TotalUnits - DeliveredUnits);

        public float ProgressFraction
        {
            get
            {
                int tot = TotalUnits;
                return tot > 0 ? Mathf.Clamp01((float)DeliveredUnits / tot) : 1f;
            }
        }

        public bool IsStalled =>
            Phase == MsrFreightDeliveryPhase.PausedVendingFull ||
            Phase == MsrFreightDeliveryPhase.PausedAtmosphere ||
            Phase == MsrFreightDeliveryPhase.PausedPipeFull;

        public bool IsAwaitingClearance =>
            Phase == MsrFreightDeliveryPhase.HoldingOrbit ||
            Phase == MsrFreightDeliveryPhase.AwaitingDeparture ||
            HoldingAtTaxiTile;

        public bool IsActive =>
            Phase != MsrFreightDeliveryPhase.Completed &&
            Phase != MsrFreightDeliveryPhase.Aborted;
    }

    public sealed class MsrFreightHistoryEntry
    {
        public string FactionName = string.Empty;
        public string PadName = string.Empty;
        public int DeliveredUnits;
        public int OrderedUnits;
        public int NetCostCr;
        public bool CompletedFull;
        public string Summary = string.Empty;
    }

    /// <summary>
    /// Lightweight snapshot of a wired Stationeers Landing Pad on the current Data Cable network.
    /// Populated by <see cref="MsrLandingPadScanner"/> (or seeded in UiPreview).
    /// </summary>
    public sealed class MsrLandingPadSnapshot
    {
        public long PadCenterRefId;
        public string PadName = "Landing Pad";
        public bool IsPowered;
        public bool HasPadError;
        public bool IsCompleted;
        public MsrPadSizeTier MaxPadSize;
        public bool HasTaxiThreshold;
        public bool IsStormBlocked;
        public bool HangarControlEnabled;

        // Atmosphere diagnostics (exact vanilla TraderContact.EnvironmentRequirementMet math!)
        public bool IsBreathableHangar;
        public float PressureKpa;
        public float TemperatureC;
        public float OxygenKpa;
        public float ToxinsKpa;
        public string AtmosphereNote = "Vacuum";

        // Connected Vending Machines on the pad's Data Cable network
        public int StandardVendingCount;
        public int StandardFreeSlots;
        public int StandardTotalSlots;
        public int RefrigeratedVendingCount;
        public int RefrigeratedFreeSlots;
        public int RefrigeratedTotalSlots;

        // Connected Gas/Liquid Pad infrastructure
        public bool HasGasConnector;
        public float PadPipePressureKpa;

        // Live occupancy
        public bool HasVanillaTrader;
        public int ActiveMsrDeliveryId;
        public string BusyReason = string.Empty;

        public int TotalVendingCount => StandardVendingCount + RefrigeratedVendingCount;
        public int TotalFreeSlots => StandardFreeSlots + RefrigeratedFreeSlots;
        public int TotalVendingSlots => StandardTotalSlots + RefrigeratedTotalSlots;
        public bool IsOperational => IsPowered && !HasPadError && IsCompleted;
        public bool IsFree => !HasVanillaTrader && ActiveMsrDeliveryId == 0;
    }
}
