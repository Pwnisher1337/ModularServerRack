using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.Genetics;
using Assets.Scripts.Objects.Electrical;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Authoritative catalog of official Stationeers Faction Supply Routes, their Qualification Trials
    /// (Route Commissioning), and their deterministic single-unit vanilla item / gas freight catalogs.
    /// No pre-smelted Alloys or complex craftable machines — players still smelt alloys and fabricate
    /// electronics in Stationeers while sourcing raw ores, logistics parts, seeds, exotic plants,
    /// bulk gases, and classified endgame gear deterministically through their Datacenter!
    /// </summary>
    public static class MsrTradingCatalog
    {
        // Shuttle cargo hold capacity measured in packed Vending Machine slots (or 100-mol gas lots)
        public const int MaxSmallStacks  = 10;
        public const int MaxMediumStacks = 30;
        public const int MaxLargeStacks  = 80;

        // Orbital transfer transit duration (seconds) before shuttle enters atmosphere & lands
        public const float SmallTransitSeconds  = 45f;
        public const float MediumTransitSeconds = 75f;
        public const float LargeTransitSeconds  = 110f;

        public static readonly MsrTradingRouteDef[] Routes;
        public static readonly MsrTradingCatalogItem[] AllItems;

        private static readonly Dictionary<string, MsrTradingRouteDef> _routeById =
            new Dictionary<string, MsrTradingRouteDef>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, MsrTradingCatalogItem> _itemById =
            new Dictionary<string, MsrTradingCatalogItem>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, List<MsrTradingCatalogItem>> _itemsByRoute =
            new Dictionary<string, List<MsrTradingCatalogItem>>(StringComparer.OrdinalIgnoreCase);

        static MsrTradingCatalog()
        {
            Routes = new[]
            {
                // ------------------------------------------------------------------
                // TIER 1 — RECURSO ESPACIAIS: Bulk Raw Ores & Common Ice
                // ------------------------------------------------------------------
                new MsrTradingRouteDef(
                    index: 0,
                    routeId: "recurso_ores",
                    faction: MsrTradingFactionId.RecursoEspaciais,
                    factionName: "Recurso Espaciais",
                    factionTag: "RECURSO",
                    tier: 1,
                    prereqRouteId: "",
                    routeTitle: "Bulk Raw Ores & Ice",
                    trialTitle: "Recurso Espaciais — Manaus Manifest Backfill",
                    loreBrief: "Recurso's Manaus Space Elevator customs hub is drowning in unindexed bulk-mineral manifests. Process their archival mirror batch to earn permanent Tier-1 raw ore & common ice dispatch.",
                    unlockSummary: "Raw Bulk Ores (Iron, Copper, Silicon, Coal, Lead) + Common Ice (Water, Oxite, Volatiles, Salt)",
                    minPadSize: MsrPadSizeTier.Small,
                    isGasTankerRoute: false,
                    requiresBreathableHangar: false,
                    requiresRefrigeratedVending: false,
                    requiresL2SecurityForDispatch: false,
                    trialPath: MsrHostingPathKind.ColdStorage,
                    trialMode: MsrWorkloadMode.BatchJob,
                    trialVmCount: 2,
                    vmCpuCores: 2, vmRamGb: 8, vmGpuCores: 0, vmGpuVramGb: 0,
                    vmStorageTb: 0.5f, vmStorageIoGbps: 0.8f, vmWanGbps: 0.6f,
                    extraStorageTb: 1.0f,
                    minWanTier: 1,
                    requiresPinFirewall: false,
                    requiresBlackBoxL2: false,
                    strictZeroThrottle: false,
                    initialDownloadGb: 24f,
                    uploadResultGb: 8f,
                    batchWorkUnits: 240f,
                    batchDeadlineSec: 3600f,
                    slaTermDays: 0,
                    reputationReward: 45),

                // ------------------------------------------------------------------
                // TIER 2 — EXMIN: Deep-Core Rare Ores ONLY (NO Alloys — smelt your own!)
                // ------------------------------------------------------------------
                new MsrTradingRouteDef(
                    index: 1,
                    routeId: "exmin_rare",
                    faction: MsrTradingFactionId.ExMin,
                    factionName: "ExMin",
                    factionTag: "EXMIN",
                    tier: 2,
                    prereqRouteId: "recurso_ores",
                    routeTitle: "Deep-Core Rare Ores",
                    trialTitle: "ExMin — Sisyphus Belt Core Survey",
                    loreBrief: "Since the 2079 asteroid-shift moratorium, ExMin relies on off-world compute farms for deep-core seismic inversions. Complete their sustained GPU/CPU survey batch to qualify for raw rare-earth ore freight (smelt your own alloys on-base).",
                    unlockSummary: "Raw Rare Ores Only (Gold, Silver, Nickel, Cobalt, Uranium) + Nitrice Ice",
                    minPadSize: MsrPadSizeTier.Medium,
                    isGasTankerRoute: false,
                    requiresBreathableHangar: false,
                    requiresRefrigeratedVending: false,
                    requiresL2SecurityForDispatch: false,
                    trialPath: MsrHostingPathKind.ScientificSims,
                    trialMode: MsrWorkloadMode.BatchJob,
                    trialVmCount: 4,
                    vmCpuCores: 8, vmRamGb: 32, vmGpuCores: 4, vmGpuVramGb: 24,
                    vmStorageTb: 2.0f, vmStorageIoGbps: 2.4f, vmWanGbps: 2.0f,
                    extraStorageTb: 6.0f,
                    minWanTier: 2,
                    requiresPinFirewall: false,
                    requiresBlackBoxL2: false,
                    strictZeroThrottle: false,
                    initialDownloadGb: 110f,
                    uploadResultGb: 35f,
                    batchWorkUnits: 1200f,
                    batchDeadlineSec: 7200f,
                    slaTermDays: 0,
                    reputationReward: 95),

                // ------------------------------------------------------------------
                // TIER 2 — TK SYSTEMS & XIGO: Chutes, Logistics & Colony Consumables
                // ------------------------------------------------------------------
                new MsrTradingRouteDef(
                    index: 2,
                    routeId: "tksys_logistics",
                    faction: MsrTradingFactionId.TkSystemsXigo,
                    factionName: "TK Systems & Xigo",
                    factionTag: "TK-XIGO",
                    tier: 2,
                    prereqRouteId: "recurso_ores",
                    routeTitle: "Logistics, Building & Rations",
                    trialTitle: "TK Systems — Conveyor Routing & Xigo Index Sync",
                    loreBrief: "TK Systems and Xigo operate high-speed chute logistics and off-world provisions depots. Hold their continuous routing telemetry SLA for 2 full contract days to commission chutes, structural kits, and food ingredients.",
                    unlockSummary: "Chutes, Sorters, Stackers, Silos, Vending Units, Frames/Sheets/Glass & Colony Rations",
                    minPadSize: MsrPadSizeTier.Medium,
                    isGasTankerRoute: false,
                    requiresBreathableHangar: false,
                    requiresRefrigeratedVending: false,
                    requiresL2SecurityForDispatch: false,
                    trialPath: MsrHostingPathKind.CloudVms,
                    trialMode: MsrWorkloadMode.SlaContinuous,
                    trialVmCount: 4,
                    vmCpuCores: 6, vmRamGb: 24, vmGpuCores: 0, vmGpuVramGb: 0,
                    vmStorageTb: 1.5f, vmStorageIoGbps: 1.8f, vmWanGbps: 2.0f,
                    extraStorageTb: 3.0f,
                    minWanTier: 2,
                    requiresPinFirewall: false,
                    requiresBlackBoxL2: false,
                    strictZeroThrottle: false,
                    initialDownloadGb: 65f,
                    uploadResultGb: 15f,
                    batchWorkUnits: 0f,
                    batchDeadlineSec: 0f,
                    slaTermDays: 2,
                    reputationReward: 90),

                // ------------------------------------------------------------------
                // TIER 3 (STAGE 1) — AGRIZERO: All 15 Crop Seed Packs
                // ------------------------------------------------------------------
                new MsrTradingRouteDef(
                    index: 3,
                    routeId: "agrizero_seeds",
                    faction: MsrTradingFactionId.Agrizero,
                    factionName: "Agrizero",
                    factionTag: "AGRIZERO",
                    tier: 3,
                    prereqRouteId: "tksys_logistics",
                    routeTitle: "Orbital Crop Seeds",
                    trialTitle: "Agrizero — Belt Bio-Dome Seed Qualification",
                    loreBrief: "Agrizero strictly vets off-world colonies before shipping live seeds. Hold a PIN-secured 2-day greenhouse micro-climate SLA trial to certify your outpost for all 15 vanilla crop & fruit seed packs.",
                    unlockSummary: "All 15 Vanilla Seed Packs (Staples, Grains, Switchgrass, Cocoa, Watermelon, Berries)",
                    minPadSize: MsrPadSizeTier.Medium,
                    isGasTankerRoute: false,
                    requiresBreathableHangar: true,
                    requiresRefrigeratedVending: true,
                    requiresL2SecurityForDispatch: false,
                    trialPath: MsrHostingPathKind.ScientificSims,
                    trialMode: MsrWorkloadMode.SlaContinuous,
                    trialVmCount: 6,
                    vmCpuCores: 8, vmRamGb: 32, vmGpuCores: 4, vmGpuVramGb: 24,
                    vmStorageTb: 3.0f, vmStorageIoGbps: 2.8f, vmWanGbps: 3.0f,
                    extraStorageTb: 8.0f,
                    minWanTier: 2,
                    requiresPinFirewall: true,
                    requiresBlackBoxL2: false,
                    strictZeroThrottle: false,
                    initialDownloadGb: 140f,
                    uploadResultGb: 30f,
                    batchWorkUnits: 0f,
                    batchDeadlineSec: 0f,
                    slaTermDays: 2,
                    reputationReward: 135),

                // ------------------------------------------------------------------
                // TIER 3 (STAGE 2) — AGRIZERO: Exotic Thermal Plants & Super-Cultivars
                // ------------------------------------------------------------------
                new MsrTradingRouteDef(
                    index: 4,
                    routeId: "agrizero_exotics",
                    faction: MsrTradingFactionId.Agrizero,
                    factionName: "Agrizero",
                    factionTag: "AGRIZERO",
                    tier: 3,
                    prereqRouteId: "agrizero_seeds",
                    routeTitle: "Exotic Plants & Super-Cultivars",
                    trialTitle: "Agrizero — Extremophile Genome Folding Run",
                    loreBrief: "Agrizero's closed-vault bio-factories maintain endothermic, thermogenic, and filter-fern strains rarely seen outside the Belt. Complete a heavy multi-GPU genome-folding campaign to earn Exotic Cultivar clearance.",
                    unlockSummary: "Endothermic & Thermogenic Plants, Filter Fern, Alien Mushroom, Super Corn, Resilient Fern, Fertilized Eggs",
                    minPadSize: MsrPadSizeTier.Medium,
                    isGasTankerRoute: false,
                    requiresBreathableHangar: true,
                    requiresRefrigeratedVending: true,
                    requiresL2SecurityForDispatch: false,
                    trialPath: MsrHostingPathKind.AiTrainingHosting,
                    trialMode: MsrWorkloadMode.BatchJob,
                    trialVmCount: 8,
                    vmCpuCores: 10, vmRamGb: 64, vmGpuCores: 8, vmGpuVramGb: 64,
                    vmStorageTb: 6.0f, vmStorageIoGbps: 4.5f, vmWanGbps: 4.0f,
                    extraStorageTb: 14.0f,
                    minWanTier: 3,
                    requiresPinFirewall: true,
                    requiresBlackBoxL2: false,
                    strictZeroThrottle: false,
                    initialDownloadGb: 280f,
                    uploadResultGb: 85f,
                    batchWorkUnits: 2800f,
                    batchDeadlineSec: 10800f,
                    slaTermDays: 0,
                    reputationReward: 195),

                // ------------------------------------------------------------------
                // TIER 3 — ASURA BIOMEDIA: Medical Supplies & Bio-Injectors
                // ------------------------------------------------------------------
                new MsrTradingRouteDef(
                    index: 5,
                    routeId: "asura_biotech",
                    faction: MsrTradingFactionId.AsuraBiomedia,
                    factionName: "Asura Biomedia",
                    factionTag: "ASURA",
                    tier: 3,
                    prereqRouteId: "exmin_rare",
                    routeTitle: "Medical & Bio-Injectors",
                    trialTitle: "Asura Biomedia — ReadyMed Clinical Archive Audit",
                    loreBrief: "Following the ReadyMed shielding recall, Asura requires PIN-isolated clinical verification before supplying off-world pharmacies. Pass their 2-day L1 PIN archival SLA to unlock bio-injectors & medical consumables.",
                    unlockSummary: "Health, Epi & Stun Bio-Injectors, Heal/Stun Pills, Droid Repair Kits & Clinic Supplies",
                    minPadSize: MsrPadSizeTier.Medium,
                    isGasTankerRoute: false,
                    requiresBreathableHangar: true,
                    requiresRefrigeratedVending: false,
                    requiresL2SecurityForDispatch: false,
                    trialPath: MsrHostingPathKind.ColdStorage,
                    trialMode: MsrWorkloadMode.SlaContinuous,
                    trialVmCount: 5,
                    vmCpuCores: 8, vmRamGb: 48, vmGpuCores: 0, vmGpuVramGb: 0,
                    vmStorageTb: 10.0f, vmStorageIoGbps: 4.0f, vmWanGbps: 3.5f,
                    extraStorageTb: 20.0f,
                    minWanTier: 3,
                    requiresPinFirewall: true,
                    requiresBlackBoxL2: false,
                    strictZeroThrottle: false,
                    initialDownloadGb: 220f,
                    uploadResultGb: 40f,
                    batchWorkUnits: 0f,
                    batchDeadlineSec: 0f,
                    slaTermDays: 2,
                    reputationReward: 150),

                // ------------------------------------------------------------------
                // TIER 4 — SINOTAI: Bulk Gas & Cryo-Liquid Tankers
                // ------------------------------------------------------------------
                new MsrTradingRouteDef(
                    index: 6,
                    routeId: "sinotai_tankers",
                    faction: MsrTradingFactionId.Sinotai,
                    factionName: "Sinotai",
                    factionTag: "SINOTAI",
                    tier: 4,
                    prereqRouteId: "exmin_rare",
                    routeTitle: "Bulk Gas & Cryo-Liquid Tankers",
                    trialTitle: "Sinotai — Gigawatt Refinery SCADA Load-Balance",
                    loreBrief: "Sinotai's orbital refineries dispatch heavy pressurized gas tankers only to outposts that pass strict zero-throttle SCADA certification. Sustain a 3-day T4 SCADA SLA to commission bulk gas & liquid tankers.",
                    unlockSummary: "Bulk O2, N2, CO2, Volatiles, H2, He, N2O, Ozone, Silanol & Water pumped directly into pad pipes",
                    minPadSize: MsrPadSizeTier.Large,
                    isGasTankerRoute: true,
                    requiresBreathableHangar: false,
                    requiresRefrigeratedVending: false,
                    requiresL2SecurityForDispatch: false,
                    trialPath: MsrHostingPathKind.FinancialTrading,
                    trialMode: MsrWorkloadMode.SlaContinuous,
                    trialVmCount: 6,
                    vmCpuCores: 16, vmRamGb: 64, vmGpuCores: 0, vmGpuVramGb: 0,
                    vmStorageTb: 6.0f, vmStorageIoGbps: 5.5f, vmWanGbps: 6.0f,
                    extraStorageTb: 12.0f,
                    minWanTier: 3,
                    requiresPinFirewall: true,
                    requiresBlackBoxL2: false,
                    strictZeroThrottle: true,
                    initialDownloadGb: 340f,
                    uploadResultGb: 55f,
                    batchWorkUnits: 0f,
                    batchDeadlineSec: 0f,
                    slaTermDays: 3,
                    reputationReward: 220),

                // ------------------------------------------------------------------
                // TIER 4 — NORSEC: Classified Endgame Gear, Infinite Filters & Nuclear Cells
                // ------------------------------------------------------------------
                new MsrTradingRouteDef(
                    index: 7,
                    routeId: "norsec_classified",
                    faction: MsrTradingFactionId.Norsec,
                    factionName: "Norsec",
                    factionTag: "NORSEC",
                    tier: 4,
                    prereqRouteId: "asura_biotech",
                    routeTitle: "Classified Gear & Infinite Filters",
                    trialTitle: "Norsec — Black-Box Fabricator Security Audit",
                    loreBrief: "Under ODA post-Chengdu containment treaties, Norsec will not ship infinite catalytic filters, nuclear cells, or heavy rocket engines without Hardened L2 air-gap proof. Complete their zero-interruption T4 Black-Box enclave campaign.",
                    unlockSummary: "Infinite Gas Filters (All Gases), Full-Charge Nuclear Battery Cells & Heavy Rocket Engines",
                    minPadSize: MsrPadSizeTier.Large,
                    isGasTankerRoute: false,
                    requiresBreathableHangar: false,
                    requiresRefrigeratedVending: false,
                    requiresL2SecurityForDispatch: true,
                    trialPath: MsrHostingPathKind.BlackBoxDefense,
                    trialMode: MsrWorkloadMode.BatchJob,
                    trialVmCount: 8,
                    vmCpuCores: 16, vmRamGb: 96, vmGpuCores: 10, vmGpuVramGb: 80,
                    vmStorageTb: 12.0f, vmStorageIoGbps: 8.0f, vmWanGbps: 8.0f,
                    extraStorageTb: 24.0f,
                    minWanTier: 4,
                    requiresPinFirewall: true,
                    requiresBlackBoxL2: true,
                    strictZeroThrottle: true,
                    initialDownloadGb: 480f,
                    uploadResultGb: 140f,
                    batchWorkUnits: 4500f,
                    batchDeadlineSec: 14400f,
                    slaTermDays: 0,
                    reputationReward: 300)
            };

            // ALL Solid Items priced & ordered per 1 SINGLE ITEM; MaxStackSize controls automatic Vending slot packing!
            var items = new List<MsrTradingCatalogItem>(96)
            {
                // ==================================================================
                // 1. RECURSO ESPACIAIS — Bulk Raw Ores & Common Ice (T1)
                // ==================================================================
                new MsrTradingCatalogItem("rec_iron",      "recurso_ores", "Iron Ore",       "Raw Ore", "Packs 50/slot · structural smelting",   "ItemIronOre",                     50, 3),
                new MsrTradingCatalogItem("rec_copper",    "recurso_ores", "Copper Ore",     "Raw Ore", "Packs 50/slot · cabling & PCBs",        "ItemCopperOre",                   50, 4),
                new MsrTradingCatalogItem("rec_silicon",   "recurso_ores", "Silicon Ore",    "Raw Ore", "Packs 50/slot · wafers & glass",        "ItemSiliconOre",                  50, 5),
                new MsrTradingCatalogItem("rec_coal",      "recurso_ores", "Coal Ore",       "Raw Ore", "Packs 50/slot · steel carbon",          "ItemCoalOre",                     50, 4),
                new MsrTradingCatalogItem("rec_lead",      "recurso_ores", "Lead Ore",       "Raw Ore", "Packs 50/slot · solder & shielding",    "ItemLeadOre",                     50, 7),
                new MsrTradingCatalogItem("rec_ice",       "recurso_ores", "Water Ice",      "Ice",     "Packs 50/slot · hydration & coolant",   "ItemIce",                         50, 4),
                new MsrTradingCatalogItem("rec_oxite",     "recurso_ores", "Oxite Ice",      "Ice",     "Packs 50/slot · breathable O2",         "ItemOxite",                       50, 3),
                new MsrTradingCatalogItem("rec_volatiles", "recurso_ores", "Volatiles Ice",  "Ice",     "Packs 50/slot · furnace fuel",          "ItemVolatiles",                   50, 4),
                new MsrTradingCatalogItem("rec_salt",      "recurso_ores", "Salt",           "Mineral", "Packs 50/slot · chemical reagent",      "ItemPureIceLiquidSodiumChloride", 50, 8),

                // ==================================================================
                // 2. EXMIN — Deep-Core Rare Ores ONLY (T2 — Zero Pre-Smelted Alloys!)
                // ==================================================================
                new MsrTradingCatalogItem("exm_gold",      "exmin_rare", "Gold Ore",         "Rare Ore", "Packs 50/slot · high-tier interconnects", "ItemGoldOre",    50, 9),
                new MsrTradingCatalogItem("exm_silver",    "exmin_rare", "Silver Ore",       "Rare Ore", "Packs 50/slot · alloy & precision PCBs",  "ItemSilverOre",  50, 12),
                new MsrTradingCatalogItem("exm_nickel",    "exmin_rare", "Nickel Ore",       "Rare Ore", "Packs 50/slot · smelt Invar/Constantan",  "ItemNickelOre",  50, 14),
                new MsrTradingCatalogItem("exm_cobalt",    "exmin_rare", "Cobalt Ore",       "Rare Ore", "Packs 50/slot · smelt T3/T4 super-alloys","ItemCobaltOre",  50, 18),
                new MsrTradingCatalogItem("exm_uranium",   "exmin_rare", "Uranium Ore",      "Rare Ore", "Packs 50/slot · deep-space radioisotope", "ItemUraniumOre", 50, 28),
                new MsrTradingCatalogItem("exm_nitrice",   "exmin_rare", "Nitrice Ice",      "Rare Ice", "Packs 50/slot · nitrogen & N2O source",   "ItemNitrice",    50, 7),

                // ==================================================================
                // 3. TK SYSTEMS & XIGO — Logistics Kits, Bulk Building & Colony Rations (T2)
                // ==================================================================
                new MsrTradingCatalogItem("tk_chute",       "tksys_logistics", "Windowed Chute Kit",       "Logistics",    "Packs 10/slot · windowed cargo chute",  "ItemKitChute",                      10, 22),
                new MsrTradingCatalogItem("tk_stdchute",    "tksys_logistics", "Standard Chute Kit",       "Logistics",    "Packs 10/slot · solid cargo chute",     "ItemKitStandardChute",              10, 18),
                new MsrTradingCatalogItem("tk_sorter",      "tksys_logistics", "Sorter Kit",               "Logistics",    "Packs 2/slot · automated ore sorting",  "ItemKitSorter",                      2, 160),
                new MsrTradingCatalogItem("tk_stacker",     "tksys_logistics", "Stacker Kit",              "Logistics",    "Packs 2/slot · furnace batch metering", "ItemKitStacker",                     2, 140),
                new MsrTradingCatalogItem("tk_silo",        "tksys_logistics", "SDB Silo Kit",             "Logistics",    "1/slot · 600-slot bulk chute buffer",   "KitSDBSilo",                         1, 650),
                new MsrTradingCatalogItem("tk_vend",        "tksys_logistics", "Vending Machine Kit",      "Logistics",    "1/slot · 100-slot pad receiver",        "ItemKitVendingMachine",              1, 550),
                new MsrTradingCatalogItem("tk_vend_fridge", "tksys_logistics", "Refrigerated Vending Kit", "Logistics",    "1/slot · cold-chain receiver",          "ItemKitVendingMachineRefrigerated",  1, 950),
                new MsrTradingCatalogItem("tk_frames",      "tksys_logistics", "Steel Frame",              "Construction", "Packs 30/slot · fast hall expansion",   "ItemSteelFrames",                   30, 14),
                new MsrTradingCatalogItem("tk_sheets",      "tksys_logistics", "Steel Sheet",              "Construction", "Packs 50/slot · welded cladding",       "ItemSteelSheets",                   50, 5),
                new MsrTradingCatalogItem("tk_plastic",     "tksys_logistics", "Plastic Sheet",            "Construction", "Packs 50/slot · wall & interior trim",  "ItemPlasticSheets",                 50, 5),
                new MsrTradingCatalogItem("tk_glass",       "tksys_logistics", "Glass Sheet",              "Construction", "Packs 50/slot · hangar windows",        "ItemGlassSheets",                   50, 8),
                new MsrTradingCatalogItem("tk_pipe_gas",    "tksys_logistics", "Gas Pipe",                 "Piping",       "Packs 20/slot · gas & cooling runs",    "ItemKitPipe",                       20, 10),
                new MsrTradingCatalogItem("tk_pipe_liq",    "tksys_logistics", "Liquid Pipe",              "Piping",       "Packs 20/slot · water & liquid runs",   "ItemKitPipeLiquid",                 20, 12),
                new MsrTradingCatalogItem("tk_tape",        "tksys_logistics", "Duct Tape",                "Consumable",   "1/slot · emergency suit patch",         "ItemDuctTape",                       1, 45),
                new MsrTradingCatalogItem("tk_flare",       "tksys_logistics", "Road Flare",               "Consumable",   "Packs 5/slot · EVA visibility marker",  "ItemRoadFlare",                      5, 12),
                new MsrTradingCatalogItem("tk_cereal",      "tksys_logistics", "Cereal Bar",               "Rations",      "1/slot · ready-to-eat EVA ration",      "ItemCerealBar",                      1, 35),
                new MsrTradingCatalogItem("tk_waterpkt",    "tksys_logistics", "Water Bottle",             "Rations",      "1/slot · sealed drinking water",        "ItemWaterPacket",                    1, 25),
                new MsrTradingCatalogItem("tk_milk",        "tksys_logistics", "Carton of Milk",           "Rations",      "1/slot · culinary ingredient",          "ItemMilk",                           1, 90),
                new MsrTradingCatalogItem("tk_eggs",        "tksys_logistics", "Egg Carton",               "Rations",      "1/slot · culinary ingredient",          "ItemEggCarton",                      1, 120),

                // ==================================================================
                // 4. AGRIZERO STAGE 1 — All 15 Crop Seed Packs (T3 — Single Seed Bags!)
                // ==================================================================
                new MsrTradingCatalogItem("agr_potato",      "agrizero_seeds", "Potato Seed",       "Basic Seed",  "Packs 5/slot · fast staple crop",        "SeedBag_Potato",      5, 140, requiresRefrigerated: true),
                new MsrTradingCatalogItem("agr_tomato",      "agrizero_seeds", "Tomato Seed",       "Basic Seed",  "Packs 5/slot · greenhouse crop",         "SeedBag_Tomato",      5, 140, requiresRefrigerated: true),
                new MsrTradingCatalogItem("agr_wheat",       "agrizero_seeds", "Wheat Seed",        "Basic Seed",  "Packs 5/slot · flour & rations",         "SeedBag_Wheet",       5, 140, requiresRefrigerated: true),
                new MsrTradingCatalogItem("agr_fern",        "agrizero_seeds", "Fern Seed",         "Basic Seed",  "Packs 5/slot · high O2 biomass",         "SeedBag_Fern",        5, 180, requiresRefrigerated: true),
                new MsrTradingCatalogItem("agr_soybean",     "agrizero_seeds", "Soybean Seed",      "Crop Seed",   "Packs 5/slot · soy oil & protein",       "SeedBag_Soybean",     5, 240, requiresRefrigerated: true),
                new MsrTradingCatalogItem("agr_rice",        "agrizero_seeds", "Rice Seed",         "Crop Seed",   "Packs 5/slot · dense calorie grain",     "SeedBag_Rice",        5, 240, requiresRefrigerated: true),
                new MsrTradingCatalogItem("agr_switchgrass", "agrizero_seeds", "Switchgrass Seed",  "Crop Seed",   "Packs 5/slot · biofuel biomass",         "SeedBag_Switchgrass", 5, 260, requiresRefrigerated: true),
                new MsrTradingCatalogItem("agr_sugarcane",   "agrizero_seeds", "Sugarcane Seed",    "Crop Seed",   "Packs 5/slot · sugar & ethanol",         "SeedBag_SugarCane",   5, 260, requiresRefrigerated: true),
                new MsrTradingCatalogItem("agr_corn",        "agrizero_seeds", "Corn Seed",         "Rare Seed",   "Packs 5/slot · high-yield grain",        "SeedBag_Corn",        5, 360, requiresRefrigerated: true),
                new MsrTradingCatalogItem("agr_mushroom",    "agrizero_seeds", "Mushroom Spore",    "Rare Seed",   "Packs 5/slot · low-light fungi",         "SeedBag_Mushroom",    5, 360, requiresRefrigerated: true),
                new MsrTradingCatalogItem("agr_pumpkin",     "agrizero_seeds", "Pumpkin Seed",      "Rare Seed",   "Packs 5/slot · high-calorie gourd",      "SeedBag_Pumpkin",     5, 440, requiresRefrigerated: true),
                new MsrTradingCatalogItem("agr_cocoa",       "agrizero_seeds", "Cocoa Seed",        "Luxury Seed", "Packs 5/slot · chocolate cultivar",      "SeedBag_Cocoa",       5, 520, requiresRefrigerated: true),
                new MsrTradingCatalogItem("agr_watermelon",  "agrizero_seeds", "Watermelon Seed",   "Luxury Seed", "Packs 5/slot · hydrating melon",         "SeedBag_Watermelon",  5, 520, requiresRefrigerated: true),
                new MsrTradingCatalogItem("agr_blueberry",   "agrizero_seeds", "Blueberry Seed",    "Luxury Seed", "Packs 5/slot · orbital berry",           "SeedBag_Blueberry",   5, 520, requiresRefrigerated: true),
                new MsrTradingCatalogItem("agr_strawberry",  "agrizero_seeds", "Strawberry Seed",   "Luxury Seed", "Packs 5/slot · luxury fruit",            "SeedBag_Strawberry",  5, 520, requiresRefrigerated: true),

                // ==================================================================
                // 5. AGRIZERO STAGE 2 — Exotic Thermal Plants & Engineered Super-Cultivars (T3/T4)
                // ==================================================================
                new MsrTradingCatalogItem("exo_endo1",       "agrizero_exotics", "Endothermic Plant (Genepool I)",  "Thermal Plant", "1/slot · absorbs ambient heat",             "ItemPlantEndothermic_Genepool1", 1, 5500,  requiresRefrigerated: true),
                new MsrTradingCatalogItem("exo_endo2",       "agrizero_exotics", "Endothermic Plant (Genepool II)", "Thermal Plant", "1/slot · advanced biological chiller",      "ItemPlantEndothermic_Genepool2", 1, 11000, requiresRefrigerated: true),
                new MsrTradingCatalogItem("exo_thermo1",     "agrizero_exotics", "Thermogenic Plant (Genepool I)",  "Thermal Plant", "1/slot · radiates biological heat",         "ItemPlantThermogenic_Genepool1", 1, 5500,  requiresRefrigerated: true),
                new MsrTradingCatalogItem("exo_thermo2",     "agrizero_exotics", "Thermogenic Plant (Genepool II)", "Thermal Plant", "1/slot · high-output bio-heater",           "ItemPlantThermogenic_Genepool2", 1, 11000, requiresRefrigerated: true),
                new MsrTradingCatalogItem("exo_filterfern",  "agrizero_exotics", "Filter Fern (Darga Strain)",      "Exotic Plant",  "1/slot · scrubs atmospheric toxins",        "ItemFilterFern",                 1, 7000,  requiresRefrigerated: true),
                new MsrTradingCatalogItem("exo_alienmush",   "agrizero_exotics", "Alien Mushroom Specimen",         "Exotic Plant",  "1/slot · rare off-world fungus",            "ItemAlienMushroom",              1, 12500, requiresRefrigerated: true),
                new MsrTradingCatalogItem("exo_tropical",    "agrizero_exotics", "Tropical Decorative Plant",       "Exotic Plant",  "1/slot · habitat greenery",                 "ItemTropicalPlant",              1, 2200,  requiresRefrigerated: true),
                new MsrTradingCatalogItem("exo_egg",         "agrizero_exotics", "Fertilized Poultry Egg",          "Livestock",     "Packs 2/slot · incubate live chickens!",    "ItemFertilizedEgg",              2, 1800,  requiresRefrigerated: true),
                new MsrTradingCatalogItem("exo_fastpotato",  "agrizero_exotics", "Engineered Fast-Growth Potato",   "Super-Cultivar","1/slot · gene-spliced 0.8x grow time",      "ItemPotato",                     1, 4800,  requiresRefrigerated: true, fillBatteryFull: false,
                    genes: new[] { new MsrGeneModifier(Gene.GrowthSpeedMultiplier, 0.8f) }),
                new MsrTradingCatalogItem("exo_supercorn",   "agrizero_exotics", "Engineered Super Corn",           "Super-Cultivar","1/slot · 2x speed, -50% water, low dark",   "ItemCorn",                       1, 7200,  requiresRefrigerated: true, fillBatteryFull: false,
                    genes: new[]
                    {
                        new MsrGeneModifier(Gene.DarkPerDay, -0.9f),
                        new MsrGeneModifier(Gene.WaterUsage, -0.5f),
                        new MsrGeneModifier(Gene.GrowthSpeedMultiplier, 0.5f)
                    }),
                new MsrTradingCatalogItem("exo_resilfern",   "agrizero_exotics", "Engineered Resilient Fern",       "Super-Cultivar","1/slot · extreme temp/pressure hardy O2",   "ItemFern",                       1, 8400,  requiresRefrigerated: true, fillBatteryFull: false,
                    genes: new[]
                    {
                        new MsrGeneModifier(Gene.DroughtTolerance, 0.9f),
                        new MsrGeneModifier(Gene.WaterUsage, -0.5f),
                        new MsrGeneModifier(Gene.GasProduction, 0.5f),
                        new MsrGeneModifier(Gene.LowPressureResistance, 0.8f),
                        new MsrGeneModifier(Gene.LowTemperatureResistance, 0.8f),
                        new MsrGeneModifier(Gene.HighPressureResistance, 0.8f),
                        new MsrGeneModifier(Gene.HighTemperatureResistance, 0.8f),
                        new MsrGeneModifier(Gene.LightTolerance, 0.8f),
                        new MsrGeneModifier(Gene.DarknessTolerance, 0.8f)
                    }),

                // ==================================================================
                // 6. ASURA BIOMEDIA — Medical Supplies & Bio-Injectors (T3)
                // ==================================================================
                new MsrTradingCatalogItem("asu_sanitizer",  "asura_biotech", "Hand Sanitizer",           "Hygiene",  "1/slot · clinic decontamination",       "ItemHandSanitizer",    1, 140),
                new MsrTradingCatalogItem("asu_pill_heal",  "asura_biotech", "Medical Heal Pill",        "Pharma",   "Packs 10/slot · trauma recovery pill",  "ItemPillHeal",        10, 260),
                new MsrTradingCatalogItem("asu_pill_stun",  "asura_biotech", "Sedative Stun Pill",       "Pharma",   "Packs 10/slot · clinical sedative",     "ItemPillStun",        10, 190),
                new MsrTradingCatalogItem("asu_inj_epi",    "asura_biotech", "Epi Stim Injector",        "Biotech",  "1/slot · emergency cardiac revival",    "ItemInjectorEpi",      1, 2800),
                new MsrTradingCatalogItem("asu_inj_stun",   "asura_biotech", "Stun Bio-Injector",        "Biotech",  "1/slot · non-lethal tranquilizer",      "ItemInjectorStun",     1, 1600),
                new MsrTradingCatalogItem("asu_inj_health", "asura_biotech", "Health Recovery Injector", "Biotech",  "1/slot · rapid trauma restoration",     "ItemInjectorHealth",   1, 5600),
                new MsrTradingCatalogItem("asu_droid_rep",  "asura_biotech", "HEM Droid Repair Kit",     "Robotics", "1/slot · robot chassis repair pack",    "ItemHEMDroidRepairKit",1, 1500),

                // ==================================================================
                // 7. SINOTAI — Bulk Gas & Cryo-Liquid Tankers (T4 — 100 mol per unit!)
                // ==================================================================
                MsrTradingCatalogItem.CreateGas("sin_o2",      "sinotai_tankers", "Oxygen (100 mol)",         "Life Support", "20°C pure O2 -> pad pipe network",     Chemistry.GasType.Oxygen,        100f, 20f, 120),
                MsrTradingCatalogItem.CreateGas("sin_n2",      "sinotai_tankers", "Nitrogen (100 mol)",       "Atmos Buffer", "20°C pure N2 -> pad pipe network",     Chemistry.GasType.Nitrogen,      100f, 20f, 95),
                MsrTradingCatalogItem.CreateGas("sin_co2",     "sinotai_tankers", "Carbon Dioxide (100 mol)", "Greenhouse",   "20°C pure CO2 -> pad pipe network",    Chemistry.GasType.CarbonDioxide, 100f, 20f, 170),
                MsrTradingCatalogItem.CreateGas("sin_vol",     "sinotai_tankers", "Volatiles (100 mol)",      "Fuel",         "20°C pure Volatiles -> pad network",   Chemistry.GasType.Methane,       100f, 20f, 190),
                MsrTradingCatalogItem.CreateGas("sin_h2",      "sinotai_tankers", "Hydrogen (100 mol)",       "Fuel",         "20°C pure H2 -> pad pipe network",     Chemistry.GasType.Hydrogen,      100f, 20f, 250),
                MsrTradingCatalogItem.CreateGas("sin_he",      "sinotai_tankers", "Helium (100 mol)",         "Cryo-Coolant", "20°C pure He -> pad pipe network",     Chemistry.GasType.Helium,        100f, 20f, 280),
                MsrTradingCatalogItem.CreateGas("sin_n2o",     "sinotai_tankers", "Nitrous Oxide (100 mol)",  "Super-Fuel",   "20°C pure N2O -> pad pipe network",    Chemistry.GasType.NitrousOxide,  100f, 20f, 520),
                MsrTradingCatalogItem.CreateGas("sin_ozone",   "sinotai_tankers", "Ozone (100 mol)",          "Industrial",   "40°C pure O3 -> pad pipe network",     Chemistry.GasType.Ozone,         100f, 40f, 700),
                MsrTradingCatalogItem.CreateGas("sin_silanol", "sinotai_tankers", "Silanol (100 mol)",        "Semiconductor","20°C rare Silanol -> pad network",     Chemistry.GasType.Silanol,       100f, 20f, 920),
                MsrTradingCatalogItem.CreateGas("sin_water",   "sinotai_tankers", "Water (100 mol / ~1.8 L)", "Liquid",       "20°C Water -> Liquid pad network",     Chemistry.GasType.Water,         100f, 20f, 320),

                // ==================================================================
                // 8. NORSEC — Classified Endgame Gear, Nuclear Cells & Infinite Filters (T4 L2)
                // ==================================================================
                new MsrTradingCatalogItem("nor_nuc_cell",    "norsec_classified", "Nuclear Battery Cell (Full)",       "Power",      "1/slot · long-endurance cell",          "ItemBatteryCellNuclear",               1, 6500,  requiresRefrigerated: false, fillBatteryFull: true),
                new MsrTradingCatalogItem("nor_eng_gas",     "norsec_classified", "Heavy Gas Rocket Engine Kit",       "Aerospace",  "1/slot · pressure-fed heavy thruster",  "ItemKitPressureFedGasEngineHeavy",     1, 14000),
                new MsrTradingCatalogItem("nor_eng_liq",     "norsec_classified", "Heavy Liquid Rocket Engine Kit",    "Aerospace",  "1/slot · high-Isp cryo rocket engine",  "ItemKitPressureFedLiquidEngineHeavy",  1, 14000),
                new MsrTradingCatalogItem("nor_flt_o2",      "norsec_classified", "Infinite Gas Filter (Oxygen)",      "Inf Filter", "1/slot · zero-wear O2 core",            "ItemGasFilterOxygenInfinite",          1, 12000),
                new MsrTradingCatalogItem("nor_flt_co2",     "norsec_classified", "Infinite Gas Filter (CO2)",         "Inf Filter", "1/slot · zero-wear CO2 core",           "ItemGasFilterCarbonDioxideInfinite",   1, 12000),
                new MsrTradingCatalogItem("nor_flt_n2",      "norsec_classified", "Infinite Gas Filter (Nitrogen)",    "Inf Filter", "1/slot · zero-wear N2 core",            "ItemGasFilterNitrogenInfinite",        1, 12000),
                new MsrTradingCatalogItem("nor_flt_pol",     "norsec_classified", "Infinite Gas Filter (Pollutants)",  "Inf Filter", "1/slot · zero-wear Pollutant core",     "ItemGasFilterPollutantsInfinite",      1, 13000),
                new MsrTradingCatalogItem("nor_flt_vol",     "norsec_classified", "Infinite Gas Filter (Volatiles)",   "Inf Filter", "1/slot · zero-wear Volatiles core",     "ItemGasFilterVolatilesInfinite",       1, 13000),
                new MsrTradingCatalogItem("nor_flt_water",   "norsec_classified", "Infinite Gas Filter (Water)",       "Inf Filter", "1/slot · zero-wear Water vapor core",   "ItemGasFilterWaterInfinite",           1, 12000),
                new MsrTradingCatalogItem("nor_flt_n2o",     "norsec_classified", "Infinite Gas Filter (Nitrous)",     "Inf Filter", "1/slot · zero-wear N2O core",           "ItemGasFilterNitrousOxideInfinite",    1, 14000),
                new MsrTradingCatalogItem("nor_flt_h2",      "norsec_classified", "Infinite Gas Filter (Hydrogen)",    "Inf Filter", "1/slot · zero-wear H2 core",            "ItemGasFilterHydrogenInfinite",        1, 14000),
                new MsrTradingCatalogItem("nor_flt_he",      "norsec_classified", "Infinite Gas Filter (Helium)",      "Inf Filter", "1/slot · zero-wear He core",            "ItemGasFilterHeliumInfinite",          1, 14000),
                new MsrTradingCatalogItem("nor_flt_ozone",   "norsec_classified", "Infinite Gas Filter (Ozone)",       "Inf Filter", "1/slot · zero-wear Ozone core",         "ItemGasFilterOzoneInfinite",           1, 15000),
                new MsrTradingCatalogItem("nor_flt_silanol", "norsec_classified", "Infinite Gas Filter (Silanol)",     "Inf Filter", "1/slot · zero-wear Silanol core",       "ItemGasFilterSilanolInfinite",         1, 15000)
            };

            AllItems = items.ToArray();

            for (int i = 0; i < Routes.Length; i++)
            {
                MsrTradingRouteDef r = Routes[i];
                _routeById[r.RouteId] = r;
                _itemsByRoute[r.RouteId] = new List<MsrTradingCatalogItem>(16);
            }

            for (int i = 0; i < AllItems.Length; i++)
            {
                MsrTradingCatalogItem it = AllItems[i];
                _itemById[it.ItemId] = it;
                if (_itemsByRoute.TryGetValue(it.RouteId, out List<MsrTradingCatalogItem> list))
                    list.Add(it);
            }
        }

        public static MsrTradingRouteDef FindRoute(string routeId)
        {
            if (string.IsNullOrEmpty(routeId)) return null;
            return _routeById.TryGetValue(routeId, out MsrTradingRouteDef r) ? r : null;
        }

        public static MsrTradingCatalogItem FindItem(string itemId)
        {
            if (string.IsNullOrEmpty(itemId)) return null;
            return _itemById.TryGetValue(itemId, out MsrTradingCatalogItem it) ? it : null;
        }

        public static List<MsrTradingCatalogItem> GetItemsForRoute(string routeId)
        {
            if (!string.IsNullOrEmpty(routeId) && _itemsByRoute.TryGetValue(routeId, out List<MsrTradingCatalogItem> list))
                return list;
            return EmptyItemList;
        }

        private static readonly List<MsrTradingCatalogItem> EmptyItemList = new List<MsrTradingCatalogItem>(0);

        public static bool TryGetClearanceOfferById(int offerId, out MsrContractOffer offer, out MsrTradingRouteDef route)
        {
            offer = null;
            route = null;
            if (offerId >= 0) return false;
            int idx = -1000 - offerId;
            if (idx < 0 || idx >= Routes.Length) return false;
            route = Routes[idx];
            offer = BuildClearanceTrialOffer(route);
            return true;
        }

        public static MsrContractOffer BuildClearanceTrialOffer(MsrTradingRouteDef route)
        {
            if (route == null) return null;
            float diffBatchMul = MsrDifficultyProfile.BatchDurationMult;
            float scaledWork = route.BatchWorkUnits > 0f
                ? Math.Max(60f, (float)Math.Round(route.BatchWorkUnits * diffBatchMul))
                : 0f;
            float scaledDeadline = route.BatchDeadlineSec > 0f
                ? Math.Max(120f, (float)Math.Round(route.BatchDeadlineSec * diffBatchMul))
                : 0f;
            MsrFactionId routeFaction = MsrFactionCatalog.ResolveFaction(MsrFactionId.None, route.FactionName, route.TrialPath);

            return new MsrContractOffer
            {
                OfferId = route.ReservedOfferId,
                Faction = routeFaction,
                ClientName = route.FactionName,
                Title = route.TrialTitle,
                StoryBrief = route.LoreBrief,
                Path = route.TrialPath,
                Mode = route.TrialMode,
                Tier = route.Tier,
                Size = route.TrialVmCount <= 3 ? MsrContractSize.Low : MsrContractSize.Medium,
                DiurnalProfile = MsrDiurnalProfile.AlwaysOn,
                MinVms = route.TrialVmCount,
                StartVms = route.TrialVmCount,
                MaxVms = route.TrialVmCount,
                MinExtraStorageTb = route.ExtraStorageTb,
                StartExtraStorageTb = route.ExtraStorageTb,
                MaxExtraStorageTb = route.ExtraStorageTb,
                VmCpuCores = route.VmCpuCores,
                VmRamGb = route.VmRamGb,
                VmGpuCores = route.VmGpuCores,
                VmGpuVramGb = route.VmGpuVramGb,
                VmStorageTb = route.VmStorageTb,
                VmStorageIoGbps = route.VmStorageIoGbps,
                VmWanGbps = route.VmWanGbps,
                MinWanTier = route.MinWanTier,
                RequiresPinFirewall = route.RequiresPinFirewall,
                RequiresBlackBoxL2 = route.RequiresBlackBoxL2,
                StrictZeroThrottle = route.StrictZeroThrottle,
                InitialDownloadGb = route.InitialDownloadGb,
                ExpansionVmDownloadGb = 0f,
                UploadResultGb = route.UploadResultGb,
                BatchComputeWorkUnits = scaledWork,
                BatchDeadlineSeconds = scaledDeadline,
                BatchForbidInterruptions = route.RequiresBlackBoxL2,
                PayoutPerCycle = 0,
                ReputationReward = route.ReputationReward,
                TermDays = route.SlaTermDays,
                ClearanceRouteId = route.RouteId
            };
        }

        public static int GetEffectiveUnitPrice(MsrTradingCatalogItem item)
        {
            return item != null ? MsrDifficultyProfile.ScaleFreightUnitPrice(item.PricePerUnitCr) : 0;
        }

        public static MsrPadSizeTier ResolveRequiredPadSize(MsrTradingRouteDef route, int totalCargoStacks)
        {
            MsrPadSizeTier minTier = route != null ? route.MinPadSize : MsrPadSizeTier.Small;
            if (route != null && route.IsGasTankerRoute)
                return minTier;

            MsrPadSizeTier cargoTier = totalCargoStacks > MaxMediumStacks
                ? MsrPadSizeTier.Large
                : (totalCargoStacks > MaxSmallStacks ? MsrPadSizeTier.Medium : MsrPadSizeTier.Small);
            return cargoTier > minTier ? cargoTier : minTier;
        }

        public static int GetMaxCargoStacksForPad(MsrPadSizeTier size, bool isGasTanker)
        {
            if (isGasTanker)
                return size >= MsrPadSizeTier.Large ? 80 : (size == MsrPadSizeTier.Medium ? 40 : 20);
            switch (size)
            {
                case MsrPadSizeTier.Large:  return MaxLargeStacks;
                case MsrPadSizeTier.Medium: return MaxMediumStacks;
                case MsrPadSizeTier.Small:  return MaxSmallStacks;
                default:                    return 0;
            }
        }

        public static float GetTransitDurationSeconds(MsrPadSizeTier padTier)
        {
            switch (padTier)
            {
                case MsrPadSizeTier.Large:  return LargeTransitSeconds;
                case MsrPadSizeTier.Medium: return MediumTransitSeconds;
                default:                    return SmallTransitSeconds;
            }
        }

        public static ShuttleType ResolveShuttleType(MsrPadSizeTier padTier, bool isGasTanker)
        {
            if (isGasTanker)
            {
                switch (padTier)
                {
                    case MsrPadSizeTier.Large:  return ShuttleType.LargeGas;
                    case MsrPadSizeTier.Medium: return ShuttleType.MediumGas;
                    default:                    return ShuttleType.SmallGas;
                }
            }
            switch (padTier)
            {
                case MsrPadSizeTier.Large:  return ShuttleType.Large;
                case MsrPadSizeTier.Medium: return ShuttleType.Medium;
                default:                    return ShuttleType.Small;
            }
        }

        public static string FormatPadSize(MsrPadSizeTier size)
        {
            switch (size)
            {
                case MsrPadSizeTier.Small:  return "Small (3x3)";
                case MsrPadSizeTier.Medium: return "Medium (5x5)";
                case MsrPadSizeTier.Large:  return "Large (6x6)";
                default:                    return "Too Small (<3x3)";
            }
        }
    }
}
