# Changelog

All notable changes to **Modular Server Rack** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html) while in Early Alpha (`0.x`).

---

## [Unreleased]

---

## [0.9.0] — 2026-12-19

### Added
- **Trading Hangar Control, Shuttle Clearance Gates & Native IC10 Automation (`MsrTradingModels`, `MsrTradingEngine`, `MsrLandingPadScanner`, `MsrTradingPatches`, `MsrHypervisorPersistence`, `MsrRackControlMotherboard`, `MsrTradingCatalogView`, `MsrFreightOrderPopup`, `MsrTradingTab`, `MsrOverviewIncidentsView`):**
  - Added optional per-pad **Hangar Control** (`TRPD|` save/MP persistence + `CmdSetPadHangarControl`, toggled directly in `MsrFreightOrderPopup` or `Trading -> Supply Catalog & Dispatch`) so players can depressurize and pressurize enclosed Landing Pad hangars on their own schedule.
  - Added two explicit clearance phases — **`HoldingOrbit`** (shuttle holds in orbit after transit until cleared to land) and **`AwaitingDeparture`** (shuttle stays parked with cargo doors sealed after unload until cleared for liftoff) — plus full **`WaypointType.TaxiHold`** waiting on departure (`CmdGrantShuttleClearance`), with clear action banners across `Trading` and `Overview`.
  - Removed the pre-dispatch Breathable Hangar Catch-22 in `CanDispatchOrder`: orders requiring a breathable hangar can now be dispatched into a vacuum/depressurized hangar, where the shuttle touches down with cargo doors sealed (`AWAIT ATMOS`) and waits indefinitely without `180 s` auto-abort while Hangar Control is active until the hangar is pressurized.
  - Wired native Stationeers Landing Pad automation compatibility: `LandingPadCenter.Mode` tracks vanilla `ContactStatus` (`1 = NoContact`, `3 = Holding`, `2 = Moving`, `4 = Landed`), and `MsrLandingPadActivateClearancePatch` captures instant rising-edge `Activate = 1` pulses from physical pad buttons or IC10 scripts without missing pulses between `0.5 s` simulation ticks.
- **Streamlined Cluster Policies Sub-Tab, Guided Create Cluster Wizard, `By Rack` Node Grouping & GPU-Aware Auto-Naming (`MsrClusterPolicyEditor`, `MsrVeClusterPoliciesView`, `MsrVeClusterSummaryView`, `MsrVeNodesView`, `MsrClusterCreatePopup`, `MsrAutoNamePopup`, `MsrAutoNamingService`, `MsrHardwareAssignView`, `MsrVeTab`, `MsrVeExplorerTreeView`, `MsrUnitInspectorView`, `MsrConsoleContext`, `MsrDatacenterConsole`, `MsrRackControlMotherboard`, `tools/UiPreview`):**
  - Split `MSR-VE` Cluster views into a calm, read-at-a-glance **`Summary`** dashboard (Header + Alerts + 4 KPIs + Live Pool Utilization + 8 Hosting Paths Eligibility) and a dedicated **`Policies`** sub-tab (also accessible directly from the Explorer Tree and clickable policy tags on Summary).
  - Created a reusable **`MsrClusterPolicyEditor`** component featuring clean 2-column setting rows, inline 16-color Cluster UI swatches, side-by-side Production / R&D Lab role cards, 1-click presets (`Recommended` / `1:1 Ded` / `Dense`), and unified segmented controls (`HA Quorum`, `Auto-DRS`, single `1:1–6:1` vCPU Overcommit, `Host Packing`, `SAN Provisioning`) — eliminating the old duplicate basic/advanced vCPU dropdowns and fitting cleanly on `1080p` with zero scrolling.
  - Replaced the bare inline Explorer name input with a guided 3-step **`Create New Cluster`** setup modal (`1. Identity & Role` → `2. Policies & Density` → `3. Hardware (Optional)`) backed by atomic `CmdCreateClusterConfigured` multiplayer sync; unassigned hardware can be batch-selected per rack with inline live auto-name previews (`-> MSR-02-GPU-01`), and creating an empty cluster is never blocked when no hardware is available or selected.
  - Added a standard UI Kit **`Auto-Name`** floating modal (`MsrAutoNamePopup : IMsrPopupWindow` + `MsrAutoNamingService`) launched from Racks (`Hardware` action bar), Clusters (`Policies -> Operations`), and `Hardware -> Order` (`Auto-Name Racks`), plus inline auto-naming in Create Cluster Step 3 and **`+ Assign Hardware`** (`MsrHardwareAssignView`) — featuring 2-column `FramedCard` settings, per-row selection checkboxes with `Unnamed` / `Select All` / `Clear` presets and a `Selected only` filter chip (unchecked rows stay `KEEP` and remain reserved against collisions), `MsrNav.FilterChip` toggles, `MsrKit.Callout` overwrite warnings, a full scrollable `MsrKit.BeginDataTable` preview showing every targeted item (`NEW` / `OVERWRITE` / `KEEP` tags), up to 12-char custom prefixes with 1-click Rack/Cluster/Site chips (suppressing raw `"12U Server Rack"` chips), **GPU-aware host tagging** (`GPU-01` for GPU-equipped 1U/2U Compute servers and `BLG-01` for `G1`/GPU Blades even before GPU slotting vs `SRV-01` / `BL-01` for CPU-only hosts, plus `SAN`, `NET`, `ENC`), optional **`Tier Tag · T1-T4`** (`SRV-T3-01`, `GPU-T4-01`), cross-site collision checks across linked tunnels, and single-flush batched renames (`CommitThingRename(..., refreshNow: false)` + `FlushMonitorRefresh`).
  - Added **`Flat` / `By Rack`** grouping to `MSR-VE -> Cluster -> Nodes` (`MsrVeNodesView`) with collapsible per-rack headers showing subtle Rack paint swatches, status/host/VM/temperature telemetry, `Expand All` / `Collapse All`, 1-click `Inspect` jumps to the Hardware tab, subtle per-server paint chips alongside untruncated host links, and 9 new `UiPreview` screenshot captures (`02e_Hardware_RackOrder`, `02f_Hardware_AutoNameRacks`, `04a_MsrVe_ClusterSummary`, `04f_MsrVe_ClusterPolicies`, `04g`–`04i_MsrVe_CreateStep1..3`, `04j_MsrVe_NodesByRack`, `04k_MsrVe_AutoNamePopover`).
- **Custom Physical Rack Ordering, Physical-Order `Auto-Name Racks` & Natural Rack Sorting (`MsrSiteNetworkConfig`, `MsrHypervisorContext`, `MsrHypervisorEngine`, `MsrHypervisorPersistence`, `MsrNetworkBridgeMergeService`, `MsrRackControlMotherboard`, `MsrNetworkSnapshot`, `MsrOverviewInfraView`, `MsrRacksTab`):**
  - Added player-defined per-site **Rack Order** via a dedicated **`Order` / `Done`** mode in `Hardware -> Racks` featuring drag-and-drop rows (with live orange insertion bar), `^` / `v` nudge buttons, live rack selection/inspection while reordering, a 1-click **`Auto-Name...`** racks modal (`RACK-01..N` or custom prefix like `ROW-A-01..N` numbered in your exact physical rack order), and a 1-click `Reset A-Z` button.
  - Persisted rack order backwards-compatibly per site (`RORD|` in save data, preserved across cable-network merges, and multiplayer-synced via `CmdSetSiteRackOrder`) and applied it globally at snapshot build time so `Hardware` (Flat & Grouped), `MSR-VE -> Cluster -> Nodes` (By Rack & Flat), `Create Cluster` / `+ Assign Hardware`, `Overview -> Rack Health` (fault-first tie-break), and Cluster `Auto-Name` numbering all follow the player's physical rack sequence.
  - Upgraded the default unordered fallback from ASCII `string.Compare` to natural numeric-aware sorting (`CompareNaturalNames`) so `Rack 2` sorts before `Rack 10`.
- **Subtle Hardware Paint Indicators & UI-Only Cluster Color Coding (`MsrPaintColors`, `MsrVeClusterModel`, `MsrHypervisorContext`, `MsrHypervisorPersistence`, `MsrRackControlMotherboard`, `MsrNetworkSnapshot`, `MsrImGuiWidgets`, `MsrRackSummaryCard`, `MsrRacksTab`, `MsrRackElevationView`, `MsrUnitInspectorView`, `MsrVeClusterSummaryView`, `MsrVeExplorerTreeView`, `MsrClusterCard`):**
  - Added subtle `2–2.5 px` top paint accent strips (echoing the physical 3D top `PaintableHull` bezel rail, with a brushed highlight sheen for the 4 Metallic paints) across custom-painted Racks, 1U/2U Servers, 4U Blade Enclosures, and seated Blades in `Hardware` (Rack List, 12U Rack Elevation, and Rack/Unit Inspector headers, plus compact inline paint chips/badges); unpainted default White units stay visually clean with zero extra chrome.
  - Added optional **UI-Only Cluster Color Coding** in `MSR-VE` (clickable swatch button beside each Cluster title opening a solid-opaque 16-color palette — `Default (Auto)`, 12 standard colors, and 4 metallic-styled UI swatches — persisted backwards-compatibly in `CLST|` and synced over MP via `CmdSetClusterColor`). Reflected subtly across `MSR-VE` Explorer & Summary, `Overview` cluster cards, and `Hardware` grouped Rack buckets without ever modifying 3D hardware paint or bypassing Stationeers' Metallic Spray Paint DLC.
- **In-Place Blade Spray Painting (`MsrBladeUnits`):**
  - Added `ISprayer` highlight and forwarding to `MsrBladeChassis4U` so aiming a Spray Can or Spray Gun at an occupied bay (`B1–B8`) paints that individual `MsrComputeBladeItem` in-place while aiming at the lower control bar or an empty bay continues to paint the 4U Blade Enclosure.
- **3D Rendering, Lighting & Shadow Profiler + 5-Second Benchmark Tool (`MsrRenderPerfMonitor`, `MsrRenderPerfHud`, `MsrPerfPopupWindow`, `MsrPerfProfiler`, `MsrDatacenterConsole`, `MsrDatacenterConsolePatches`):**
  - Added a live **3D Rendering, Lights & Shadows** diagnostics section inside `Performance Diagnostics` (gated behind `EnablePerfDiagnostics`) plus a toggleable click-through **`3D HUD`** overlay with **`F8`** 5-second benchmark capture (`1.5 s` warmup + `5.0 s` recording, Avg/P95/P99/1% Low FPS, Unity `ProfilerRecorder` Draw Calls / SetPass / Shadow Casters / Triangles, per-category MSR renderer / visible-submesh / `DynamicLeds` / shadow-caster / shadow-triangle breakdown, and automatic Before vs After delta logging to `BepInEx/LogOutput.log`).
- **Creative Mode SSD Wear Override & Live Difficulty Tooltip (`MsrConfig`, `MsrDifficultyProfile`):**
  - Added live-adjustable `[Simulation] AllowDiskWearInCreative` Mod Config toggle (default `false`) so players and testers can opt in to Enterprise SSD SMART write wear on Creative saves using `1.0×` Normal base scaling (composed cleanly with `DiskWearMode = Off / Realistic / Harsh`).
  - Added live `SSD Wear` status (`Off` or effective multiplier) to the Console's World Difficulty badge hover hint (`MsrDifficultyProfile.FormatSummaryHint`).

### Changed
- **Major 3D Lighting, Shadow & Draw-Call Performance Optimization (`UnityMeshBridge`, `VanillaKitbash`, `DynamicVisualKit`, `DiegeticLabelKit`, `MsrRackHost`, `MsrPrefabFactory.Core`, `MsrPrefabFactory.Servers`, `MsrWorkbench`, `MsrBladeWorkbench`):**
  - Replaced high-poly per-server shadow casting with cached, GPU-instanced, occupancy-matched **`ShadowsOnly` rack & workbench hull proxies** (3-bit-per-U shadow profiles matching empty bays, closed compute servers, front-bay storage/network chassis, 4U blade rear PSU plenums, and blanking plates, with 4 corner columns and 24-vertex orthogonal flat normals to prevent self-shadowing) while disabling shadow casting on interior mounted units, seated blades, slotted SSDs/network modules, switches, and rear cable lugs — cutting MSR shadow triangles by **`~99.3%`** (`~648k → ~4.5k` in a 37-rack datacenter) and shadow casters by **`~92.8%`**.
  - Collapsed 15 solid opaque PBR material roles into **3 shared GPU-instanced scalar-PBR palette buckets** (`MSR_PaletteMatte`, `MSR_PaletteSatin`, `MSR_PaletteMetal` over a shared `32×1` Point-filtered albedo texture, plus `enableInstancing = true` on matte paint and label ink materials) and collapsed all 4-channel **`DynamicLeds`** renderers (`LedGreen`/`LedCyan`/`LedAmber`/`LedRed`) into a **1-submesh 16-state GPU-instanced atlas** (`MSR_LedState_0..F`, matte-diffused `_Metallic = 0, _Glossiness = 0` matching vanilla `ColorWhiteEmissive.mat`) — cutting visible MSR submeshes by **`~40.6%`** and `DynamicLeds` submeshes by **`~65%`** with zero per-channel array allocations.
  - Replaced per-object `MsrLabellerNameplate.LateUpdate()` callbacks with a centralized zero-GC **`MsrNameplateManager`** (`ReferenceEquals` rename check + distance culling at `14 m` racks/benches, `6.5 m` servers/blades, `6 m` static rear port/blanking labels) and disabled light/reflection probes on `TextMesh` labels and `DynamicLeds`, cutting visible nameplates by **`~67%`**.
- **CPU Simulation, Atmospheric Tick & Wallboard GC Optimization (`MsrRackHost`, `MsrRackThermalSim`, `MsrHardwareSpecs`, `MsrServerUnits`, `MsrBladeUnits`, `MsrPowerTelemetryPublisher`, `MsrHypervisorPatches`, `MsrNetworkSnapshot`, `MsrRackControlMotherboard`, `MsrPrefabFactory.Core`):**
  - Added dirty-tracked per-unit and per-blade **`MsrUnitCapacity` caching** (invalidated on slot enter/exit, blade swaps, SMART warn/fail transitions, load, and network sync) and switched `MsrRack12U.OnAtmosphericTick()` from double full-rack `RecalculatePower()` slot scans to zero-scan thread-safe `UpdateCurrentWatts()` over cached idle/peak watts synced by `NotifyHardwareChanged()` and `ApplyRackLoads()` — cutting rack atmospheric tick CPU by **`~45%`** and hypervisor topology CPU by **`~32%`**.
  - Added lightweight **`includeDetailedSlots: false`** wallboard capture plus a shared `(CableNetwork, SimRev, HardwareRevision)` snapshot cache across wallboards on the same cable network, skipped refreshing distant Desktop wallboards (`> 20 m`), and used static sort delegates — eliminating ~1,700 per-refresh `MsrSlotSnapshot` allocations on active 3D wallboards.
  - Centralized per-rack `MsrRack12U.Update()` callbacks into a single static `MsrRack12U.TickAllRacksFrame(dt)` loop and switched `ThingDisplayNamePatch` from string dictionary lookups to O(1) integer `PrefabHash` lookups across vanilla Stationeers Things.
- **Clean Seated Blade Hover Parity (`MsrBladeUnits`):**
  - Removed the always-on `GetPassiveTooltip` hover popup on seated 4U Enclosure blades so looking at blades empty-handed stays clean like 1U/2U rack units (holding a Screwdriver, Labeller, or Spray Can still shows bay selection and live action/VM-pull prompts).

### Fixed
- **Phantom Network Site Creation & Lost Bridge Merges on Reload / Cable Edits (`MsrNetworkSnapshot`, `MsrRackControlMotherboard`, `MsrNetworkBridgeMergeService`, `MsrHypervisorNetworkTopology`, `MsrHypervisorPersistence`, `MsrServerUnits`):**
  - Removed `EnsureSiteIdentity` state mutation from read-only `MsrNetworkSnapshot.FinalizeSnapshot` (now uses pure read-only `FindSiteNetworkConfig`) and deferred `MsrRackControlMotherboard` cable/device list callbacks (`OnDeviceListChanged`, `RefreshDevice`, `OnRenamed`, `RefreshScreen`) to `Update()` while guarding `RefreshMonitorNow` to `GameState.Running` — preventing Stationeers' mid-BFS `CableNetwork.RebuildNetwork`, mid-merge `CableNetwork.Merge`, and mid-load `XmlSaveLoad.LoadWorld` callbacks from minting phantom `SITE|` entries on partial wires that re-triggered Bridge Hold after merging and reloading.
  - Restored `WorldLoadGraceRemainingSec = 3.0f` inside `ImportSerializedState`, guarded `TryAssignDefaultFirewallIdForSite` to `GameState.Running`, and delayed brand-new `SiteNetworkConfig` minting by `1 s` on world load so late-settling cables/devices never create bogus site IDs.
  - Hardened `MsrNetworkBridgeMergeService`: included custom `RackOrder` in `IsSiteConfigCustomized`, pruned empty trivial stub configs even during Bridge Hold, recognized temporarily snipped/reconnected member racks whose clusters belong to a strongly-established peer on the wire without false Bridge Holds, persisted explicit `ClusterConfig` ownership for auto-renamed colliding clusters, and rebound in-flight cross-site `MigratingToScopeId` targets cleanly onto `resolvedScopeId`.
- **Pilot Lamp Seam Clipping & Rack Power Switch Alignment (`IndustrialPrimitives`, `MsrPrefabFactory.Core`):**
  - Seated `AddPilotLamp` dome lenses watertight onto their tapered retaining collar rim (`collarInnerR = lensRadius`, `zLensBase = zRim`), eliminating hairline bezel/lens Z-fighting across all racks, servers, blades, SSDs, and network modules.
  - Recessed the 12U Rack's cloned vanilla `SwitchOnOff` `6.0 mm` inward (`-hd - 0.0165f → -hd - 0.0105f`) so the switch bezel embeds flush into the dark recessed top fascia cavity with zero floating gap.
- **Hangar Control Liftoff Hold Bypass (`MsrTradingEngine`):**
  - Fixed Hangar Control shuttles departing immediately after unloading their final stack/lot (`del.RemainingUnits == 0`) instead of holding in `AwaitingDeparture` (`LandingPadCenter.Mode = 3` / `ContactStatus.Holding`), preventing shuttles from flying through closed hangar doors before air evacuation completes (`FinishUnloadOrHoldForDeparture`).
  - Updated `AbortDeliveryWithRefund` so vending-full / pipe-full stall timeouts inside a Hangar Control bay refund undelivered cargo and seal cargo doors while holding cleanly in `AwaitingDeparture` until cleared for liftoff (`Activate = 1` or UI button).
- **Metallic Spray Paint Support & Paint Finish Preservation (`VanillaKitbash`, `UnityMeshBridge`, `MsrRackHost`, `MsrServerUnits`, `MsrWorkbench`, `MsrBladeWorkbench`):**
  - Fixed Stationeers' **Metallic Spray Paints** (**Obsidian**, **Silver**, **Bronze**, and **Gold** — `ColorSwatch.PaintOnly == true`) rendering as flat matte instead of reflective metal across all MSR racks, servers, blades, portable servers, and workbenches.
  - Added `VanillaKitbash.IsMetallicPaint`, `IsMetallicMaterial`, `GetPaintMaterial`, `ApplyPaintFinish`, and reverse material tracking (`MatteSourceCache`) so metallic paints restore Stationeers' native `TextureArrayColorSwatch` shader (keeping `_MetallicArray`, smoothness, micro-roughness, specular highlights, and reflection probes intact and `_DiffuseIndex` synced), while the 12 standard paints keep their dead-matte powder-coat finish — switching cleanly in both directions on spray, Workbench lid swap, portable pack/unpack (`OnServer.SetCustomColor`), build-state transitions, save/load, and multiplayer join.
  - Enabled explicit `LightProbeUsage.BlendProbes` and `ReflectionProbeUsage.BlendProbes` in `UnityMeshBridge.AttachMesh` and scoped `ApplyMatteHullToThing` strictly to `MeshRenderer`s owned by that `Thing` so painting a 4U Blade Enclosure or Workbench never overwrites the paint finish of slotted child blades or items.

---

## [0.8.0] — 2026-12-19

### Added
- **Enterprise SSD Disk Wear & SMART TBW Endurance (`MsrDiskWearService`, `MsrComponentSaveData`, `MsrServerUnits`, `MsrHardwareSpecs`, `MsrConfig`):**
  - Added physically grounded, write-only **SMART TBW Endurance** (`T1: 20 TBW`, `T2: 140 TBW`, `T3: 950 TBW`, `T4: 5,000 TBW`) with zero wear while idle, deterministic SplitMix64 per-drive endurance variance (`0.80×–1.20×`) so co-installed drives stagger naturally, and rack-temperature thermal stress scaling (`<= 45°C: 1.0×`, `45–60°C: 1.0×–2.5×`, `60–75°C: 2.5×–6.0×`) flushed on a zero-GC `5.0 s` batch tick.
  - Added `MsrConfig.DiskWearMode` (`Off` / `Realistic` / `Harsh` at `2.5×`, live-adjustable without restart) composed with native Stationeers World Difficulty (`Creative: 0.0×`, `Easy: 0.5×`, `Normal: 1.0×`, `Stationeer: 1.5×`).
  - Preserved zero-prefab backwards save compatibility via `MsrComponentSaveData : StackableSaveData` (`SmartHealth01`, defaults to `100%` on older saves) and native `Stackable` hooks: healthy drives (`>= 15%`) stack to `16` with weighted-average SMART merge and split preservation; `SMART WARN (< 15%)` and `FAILED (0%)` drives refuse stacking (`CanStack == false`), support 1-click live hot-swap, block re-insertion of `0%` failed drives (drop straight into Recyclers), and include `StackerDrivePassThroughPatch` so vanilla Stackers never stall behind worn/failed drives.
  - Upgraded 3D `ItemMsrDriveT1..T4` models (`ComponentItemsModel.BuildStorageDrive`) with dual stacked Amber (`SMART WARN`) & Red (`FAILED`) bezel pilot lamps driven by `MsrDynamicLedGroup.SetChannels` and propagated up to parent Storage Server & Rack amber indicators.
  - Integrated full-stack SMART telemetry across the 8-bay front schematic (`MsrServerBaySchematics`), Rack Elevation bay pips (`MsrRackElevationView`), `MSR-VE -> Storage Pool` (`1F`/`2W` tags), `Monitoring -> Health & Triage` (`SSD FAILED` / `SMART WARN` with `Inspect` & `Locate`), `Overview` incident banners, `3D NOC Wallboards`, and the `Server Diagnostic Tablet Cartridge` (plus `02d_Hardware_StorageServer.png` & `04e_MsrVe_ClusterStorage.png` captures in `UiPreview`).
- **Unified UI Kit, Declarative Tables, Action Bars & Interactive Gallery (`MsrImGuiKit`, `MsrImGuiKitActions`, `MsrImGuiKitTables`, `MsrImGuiNav`, `MsrComponentGalleryPopup`):**
  - Introduced semantic design tokens (`MsrTone`, `MsrTextRole`, spacing/radius ladder) and shared primitives (`EntityTitle`, `StatusPill`, `Tag` / `BeginTagRow`, `Meter`, `StatTile`, `BeginProps`, `Callout`, `EmptyState`).
  - Added declarative **Table** (`BeginDataTable` / `MsrTableColumn` / typed auto-aligned cells) and zero-GC **Action** (`MsrAction`, `RowActions`, `ActionBar` with smart `...` / `Actions` overflow menus) components across `MSR-VE` Nodes/VLANs/Datacenter, Trading Catalog, Freight Order Popup, and Unit Inspector.
  - Added a 3-tier navigation hierarchy (`MsrNav`): **Connected Folder Tabs** (`28 px` native Regular/Bold top-rounded tabs on a recessed rail with orange top accent cap and open baseline merge), segmented steel-blue **Sub-Tabs**, and outlined cyan **Filter Chips**, plus an interactive **UI Kit Gallery** popup (`Tokens`, `Typography`, `Navigation & Controls`, `Data Display`).
- **Native Baked Multi-Size ImGui Fonts & Smooth Pill Tessellation (`MsrImGuiFonts`, `MsrImGuiFontAtlasPatch`):**
  - Added a one-shot pre-frame Harmony hook on `ImGuiNET.Unity.TextureManager.PrepareFrame` that appends 5 native-pixel rasterized fonts (`RobotoMono-Bold.ttf` at `24/28/31/40 px` + `RobotoMono-Regular.ttf` at `28 px`) after Stationeers' existing fonts so Titles, Headings, KPI Metrics, Hero numbers, and Main Tabs stay razor-sharp at 1:1 native pixels under Stationeers' `FilterMode.Point` atlas.
  - Upgraded Stationeers' serialized `DefaultStyle.asset` `CircleTessellationMaxError` (`1.6f -> 0.30f`) via shared `MsrImGuiFonts.ApplyInGameStyleFixups`, eliminating chunky octagonal pill caps and rounded badges.
- **1:1 Stationeers-Parity Offline UI Simulator (`tools/UiPreview/NativeGlWindow`, `Program`):**
  - Synced `UiPreview` to Stationeers' exact `24 px` `RobotoMono-Regular.ttf` (`Oversample=(3,1)`, `PixelSnapH=false`, `FontGlobalScale=1.0`), `GL_NEAREST` (`FilterMode.Point`) font atlas filtering, exact `DefaultStyle.asset` baseline + shared runtime fixups, borderless `WS_POPUP` native `1440p`/`4K` headless PNG capture, dynamic `24 px`-safe toolbar height, resolution presets (`720p`–`4K`), exact in-game floating console window toggle (`--windowed` / `--full`), and `--laptop` / `--view-only` banner toggles.

### Changed
- **Orbital Supply Route Progression Tree (`MsrTradingCommissioningView`):**
  - Replaced the vertical scrolling Route Commissioning card wall with a visual **3-Track / 4-Column Progression Tree** (`1. Ores & Gas Tankers`, `2. Clinic & Black-Box`, `3. Logistics & Bio-Cultivars`) with non-crossing orthogonal prerequisite pipes and a paired `MsrKit` Route Commissioning & Shuttle Dispatch Gate inspector (all 8 routes visible at once on `1080p` in-game windowed with zero scrollbars).
- **Research Tech Tree & Lab Inspector Overhaul (`MsrResearchTreeView`, `MsrResearchProgressView`):**
  - Replaced the `180 px` left track rail with inline horizontal track headers so all 4 tier columns (`T2 Entry` → `T4 Flagship`) fit on `1080p` in-game windowed with zero horizontal scrolling, added native Bold card titles and `24 px`-safe Endgame teaser spacing, and upgraded the Lab Inspector to `MsrKit.EntityTitle`, clickable Prerequisite jump tags, `MsrKit.Callout`, `MsrKit.BeginProps`, `1080p`-safe 4-phase stepper labels (`1. Ingest`, `2. Lab`, `3. Upload`, `4. Verify`), and `MsrKit.Meter` bars.
- **Solid Opaque Console & Popup Surfaces (`MsrImGuiStyle`, `MsrImGuiNav`, `MsrDatacenterConsole`):**
  - Removed background transparency from the main Datacenter Console, child scroll panes, tables, dropdowns, tab rail, locked tree cards, and console popups (`alpha = 1.00f`) while keeping floating debug HUD overlays (`MsrAudioDebugOverlay`) and accent-tinted pills/callouts translucent.
- **Unified VM Live Migration & Host Migration Workbench (`MsrHostMigratePopup`, `MsrVmTableView`, `tools/UiPreview`):**
  - Overhauled the host-level migration modal into a roomy 2-pane solid-opaque workbench with compact `EntityTitle` + telemetry tags, a 1-row Auto-Migrate bar with live fit & clock-tier verdict pill, selectable per-VM checkboxes (`All` / `Unpinned` / `None`, `T1–T4`/`PIN`/`CAP` tags) for partial or full host evacuation, search & `Only fitting` filters, full-height sorted peer table (`ACTIVE` / `LOW CLK` / `DRAIN` / `MAINT` / `OFFLINE`), and bottom-docked Maintenance Mode footer.
  - Replaced the legacy unaligned single-VM corner popup (`##vmHostPinPopup`) with a centered `MsrHostMigratePopup.OpenForVm` modal featuring quick Pin/Unpin + 3D Locate controls, `Full Clock & Fits` filtering, full-clock peer ranking (`BEST FIT` / `READY` / `LOW CLK` / `CURRENT`), and clock-cap warnings across all `Move`, `Assign...`, and right-click host triggers (plus `04d_MsrVe_VmMovePopup` capture coverage in `UiPreview`).

### Fixed
- **Clock-Tier-Aware Auto-DRS & Mixed-Tier Cluster Placement (`MsrVmPlacementScheduler`, `MsrWorkloadSlaEvaluator`, `MsrContractCommandService`):**
  - Added a hard clock-tier guard in `TickClusterAutoDrs` so Auto-DRS never migrates a VM off a host meeting its tier CPU/GPU clock onto slower hardware that would clock-cap it (nor downgrades an already clock-capped VM onto even slower silicon).
  - Included thermally-scaled effective clocks (`AvgCpuClockGhz * PerformanceScale`) and single-thread clock overrun (`EstimateClockOverrunMs`) in Auto-DRS delay comparisons, switched DRS to evaluate all feasible `(troubled VM -> peer)` pairs so co-hosted lower-tier noisy neighbors get evicted instead of downgrading high-tier VMs, and added clean `clock-tier upgrade` promotion without 15 s ping-ponging.
  - Wired shared clock-tier scoring (`ComputeClockTierScoreDelta`) and tier-priority packing into `PlaceGroupVmsStrict`, `CanGroupStrictBinPack`, `SuggestLatencyAwareInitialHosts`, and `ExecuteOrSimulateHostVmMigration` so higher-tier VMs claim full-speed silicon first while lower-tier VMs naturally right-size onto matching-tier hosts on mixed clusters.
- **UI Kit & Widget Fixes (`MsrImGuiWidgets`, `MsrFreightOrderPopup`, `MsrComponentGalleryPopup`, `MsrVmTableView`):**
  - Fixed `SearchInput` placeholder overflow, `UsageBar` / `DualUsageBar` hover-bleed & vertical baseline alignment, `FreightOrderPopup` manifest hold bar height, `ComponentGalleryPopup` close-when-collapsed & `24 px` Typography column alignment, and bounded UI measurement caches.

---

## [0.7.0] — 2026-12-18

### Added
- **Deterministic Orbital Freight & Route Commissioning (`Trading` Tab — `MsrTradingCatalog`, `MsrTradingEngine`, `MsrLandingPadScanner`, `MsrTradingTab`, `MsrTradingCatalogView`, `MsrTradingCommissioningView`, `MsrFreightOrderPopup`, `MsrTradingPatches`):**
  - Added a new top-level **`Trading`** console tab with **`Supply Catalog & Dispatch`** and **`Route Commissioning`** sub-tabs connecting your Datacenter directly to Stationeers' real 3D Landing Pads, Cargo Shuttles, Breathable Hangars, Vending Machines, and Pad Gas Pipes with **zero RNG**.
  - Added **8 lore-driven Route Commissioning Qualification Trials** (`T1`–`T4`) across **7 official Stationeers Factions**: **Recurso Espaciais** (Raw Bulk Ores & Common Ice), **ExMin** (Deep-Core Raw Rare Ores & Nitrice — zero pre-smelted alloys so on-base smelting stays core), **TK Systems & Xigo** (Chutes, Sorters, Stackers, Silos, Vending Kits, Bulk Building & Rations), **Agrizero Stage 1 & 2** (all 15 Seed Packs, then Thermal/Exotic Plants & gene-spliced Super-Cultivars), **Asura Biomedia** (Medical & Bio-Injectors), **Sinotai** (Bulk Gas & Cryo-Liquid Tankers pumped directly into `LandingPadNetwork.Atmosphere`), and **Norsec** (Hardened `L2` Classified Gear: Infinite Gas Filters, full-charge Nuclear Cells, Heavy Rocket Engines).
  - Priced and ordered all solid items **per single individual unit** via the new centered **`MsrFreightOrderPopup`** modal (slider, numeric input, quick-step & `+1 Stack` buttons, multi-item manifest builder, live Vending slot packing calculation, and target pad readiness diagnostics), with automatic stack-packing on unload and a dynamically-sized slim catalog footer (`FrameHeight`-based) that stays visible without scrolling at both `1920×1080` and compact in-game console sizes.
  - Added realistic **Orbital Transit Transfer Burn** countdowns (`45 s` Small / `75 s` Medium / `110 s` Large) before shuttles de-orbit and land, driving real automated Stationeers `TraderShuttle` vehicles (zero alien NPC pilots, full taxi/hangar waypoint support, and vanilla pad occupancy guards) with **`VENDING FULL` / `HANGAR ATMOS` / `PIPE FULL`** stall alerts, `Overview` incident banners, `85%` Recall/timeout refunds, and full Save/Load + Multiplayer sync (`TRUN|`, `TRDL|`, `TRLN|`, `TRHS|`).
  - Qualification Trials run natively on Production clusters via `MsrContractDeployPopup` (`CLEARANCE` badge, penalty-free abort, **no Landing Pad required upfront**); physical Pad Size (`3×3` / `5×5` / `6×6`), Pressurized Breathable Hangar, Refrigerated Vending, Gas Pump, and WAN Uplink gates are enforced live at Shuttle Dispatch.
- **200 XML-Driven Contracts, 12 Official Stationeers Factions & 36 Story Arc Chapters (`MsrFactionCatalog`, `MsrStoryArcService`, `MsrContractXmlLoader`, `MsrFactionBadge`, `mod/Contracts/*.xml`):**
  - Replaced hardcoded generic client names with all **12 official Stationeers Factions** (`ODA`, `Xigo`, `Hiiragi`, `Sinotai`, `ExMin`, `Recurso Espaciais`, `Agrizero`, `Asura Biomedia`, `TK Systems`, `CHAC`, `GeFabrik`, `Norsec`) complete with color-coded badges, official lore bios, specialty tags, and graceful legacy-save fallback for existing active contracts.
  - Authored **200 total XML contracts** (`164` commercial contracts including **24 Stationeers-humor satire tenders** + **36 sequential 3-stage Faction Story Arc chapters**, 1 full 3-stage campaign per faction with persistent `STORY|` progress, custom completion reports, and MP sync).
  - Built a forward-compatible **`SchemaVersion="1"` XML Contract Pack Loader** (`MsrContractXmlLoader`) that loads built-in packs (`mod/Contracts/*.xml` with embedded DLL resource fallback), auto-scaffolds player custom packs in `BepInEx/config/ModularServerRack/Contracts/` (with `EXAMPLE_custom_contracts.xml.disabled`), discovers sibling Workshop mod packs (`<Mod>/ModularServerRackContracts/*.xml`), supports partial `Id` overrides, case-insensitive enum/alias normalization, per-entry error quarantine, and a live **`Reload XML Packs`** button in `Contracts -> Market & Factions`.
- **Organic Rolling Tender Board & Strict Dual-Gate Tier Progression (`MsrTenderBoardService`, `MsrContractTierGate`, `MsrContractOffersView`):**
  - Replaced manual Refresh-button reroll cheese with an organic **Rolling Tender Board** (`14–18` live tenders with staggered `20–55 min` bidding windows, `1` new tender arriving every `3–4 min` or `60–95 s` catch-up, live `NEW` / `EXPIRING` / `OPEN` countdown pills, and `TBRD|` save/MP persistence; manual reroll remains available exclusively in **Creative** worlds).
  - Enforced **Strict Dual-Gate `T1–T4` Tier Progression** (`MsrContractTierGate`) so Day-1 starter boards show clean `T1` Low/Med tenders and Stage-1 `T1` Story Arcs only — unlocking `T2` (`HIGH` criticality, Dedicated Clusters, T2 Story Arcs), `T3`, and `T4` only when **both** Hardware R&D (`>= 1` unlocked HW node of that tier) **and** Commercial Standing (`Path Rank N` OR `3/8/15` completed contracts + `200/700/1,600` total XP) are satisfied, surfaced via an `ACCESS T1..T4` pill with live `[OK]`/`[ ]` unlock checklist in the bottom hint bar, `(Locked)` tier filter labels, and an instant `<= 10 s` tender arrival nudge upon unlocking a new tier.
- **Native Stationeers World Difficulty Scaling (`MsrDifficultyProfile`, `MsrDatacenterConsole`, `MsrFactionBadge`):**
  - Automatically detects the active Stationeers world difficulty (`Creative`, `Easy`, `Normal`, `Stationeer`) from `DifficultySetting.Current` and composes it cleanly with `MsrConfig` sliders across R&D speed, contract payouts, Batch & Qualification Trial duration, SLA decay/recovery, Reputation XP, and Orbital Freight unit prices (`Creative` 10× R&D / 5× Payout / 0.25× Freight; `Easy` 1.75× R&D / 1.6× Payout / 0.75× Batch & Freight; `Normal` 1.0× baseline; `Stationeer` 0.67× R&D / 0.75× Payout / 1.45× Batch / 1.35× SLA decay / 1.25× Freight), displayed via a color-coded World Difficulty pill in the Console footer.
- **3-Motherboard Multi-Screen NOC Wallboard Suite (`MsrMonitorWallboardView`, `MsrRackControlMotherboard`, `MsrMonitoringMotherboard`, `MsrOperationsMotherboard`, `MsrDatacenterConsole`):**
  - **Card 1 — `Rack Control Motherboard` (Existing · Orange, `ItemMsrRackControlMotherboard`, PrefabHash 100% preserved):** Overhauled the 3D Computer/Laptop monitor from a generic rack list into a live **NOC Command & Alerts** wallboard featuring a deduplicated header, `L0`/`L1`/`L2` security pill, 20-tier operational verdict badge, 4 strictly equal-width zero-clip KPI cards (`REVENUE`, `WORKLOADS`, `ACTIVE R&D`, `SITE INFRA`), a prioritized **Active Incidents & MSR-VE Clusters** board, and a live site-load footer.
  - **Card 2 — `Datacenter Monitoring Motherboard` (New · Cyan, `ItemMsrMonitoringMotherboard`):** Dedicated **Live Telemetry & Thermal Wallboard** showing 5 color-coded site utilization bars (`CPU`, `RAM`, `GPU`, `SAN`, `WAN`), an auto-sorted **Rack Thermal & Power Watchlist** (faulted → hottest → highest load first), and tab-targeted **`OPEN MONITORING TAB`** + **`TELEMETRY CHARTS`** launch buttons.
  - **Card 3 — `Operations & R&D Motherboard` (New · Violet, `ItemMsrOperationsMotherboard`):** Dedicated **Economy, Contracts & Living R&D Wallboard** featuring 3 economy/market ticker cards (`REVENUE RATE`, `TREASURY`, `SOLAR MARKET`), live dual-slot **R&D Lab Progress** cards (`RP/s`, ETA, Clean Cert %, Lab SAN, Scale-Out Advisor), urgency-sorted **Active Client Contracts** with inline SLA/Batch progress bars, and tab-targeted **`OPEN RESEARCH LAB`** + **`OPEN CONTRACTS`** launch buttons.
  - Added Tier-1 unlocked **Electronics Printer** recipes and Stationpedia entries for both new Motherboards, full **Laptop Wireless Bridge** & PIN privacy-overlay support, and staggered `0.75 s` zero-GC wallboard refreshes across multi-monitor control rooms.
- **Non-Destructive Bridged Network Hold & Explicit Network Merge Wizard (`MsrNetworkBridgeMergeService`, `MsrNetworkMergePopup`, `MsrOverviewIncidentsView`, `MsrVeSiteSecurityView`):**
  - Replaced destructive tick-1 network merging with **Non-Destructive Bridge Hold** whenever 2+ established networks (`NET-01` ↔ `NET-02`) touch the same Stationeers Data Cable — keeping both networks' names, Site VLANs, cluster policies, and `R&D Lab` roles untouched, pausing Auto-DRS & new contract onboarding, and keeping running contracts on their original VLAN policies so snipping an accidental bridge cable gives instant 100% lossless recovery (while brand-new/empty racks still auto-join silently).
  - Added a **`BRIDGED NET`** incident banner on Overview, a **`BRIDGED NETWORKS — HOLD ACTIVE`** banner in `MSR-VE -> Network & SDN`, and a centered **`Merge Networks...`** modal (`CmdMergeBridgedNetworks`) previewing surviving name selection, automatic colliding VLAN ID remapping (+ automatic active contract re-tagging), colliding cluster resolution (**Auto-Rename** vs **Combine**), and duplicate Firewall air-gap warnings before committing atomically.
- **Auto-Numbered Network Identity (`NET-01`, `NET-02`, …), Safe Cosmetic Renaming & Live Wire ID (`MsrSiteNetworkConfig`, `MsrNetworkSnapshot`, `MsrVeSiteSecurityView`, `MsrDatacenterConsole`):**
  - Assigned every Data Cable network a persistent, unique auto-ID (`NET-01`, `NET-02`, …) persisted via `SITE|` records across saves, multiplayer sync, cable bridges, and rack dismantling — replacing generic `"Computer (Modern)"` computer names across the Console title bar, bottom bar, `MSR-VE` Explorer tree, Datacenter Overview, Hardware site switcher, and Tunnels.
  - Added an inline **Network Name** rename & reset bar inside **`MSR-VE -> Network & SDN`** (backed by `CmdRenameSiteNetwork`, works before crafting a Firewall, and never disconnects wireless laptops or active tunnels) alongside a compact **`WIRE #<CableNetworkId>`** badge matching Stationeers' Network Analyzer tablet.
  - Auto-initialized newly slotted untouched Firewall modules to their host network's code (`NET-01`, `NET-02`, …) instead of colliding on `"MSR-NET"`, while preserving all existing saved Firewall IDs and only appending a Computer's name to the Console title when explicitly labelled with a Labeller.

### Changed
- **0.5 s Simulation Tick & Snapshot Capture GC-Diet / Hot-Path Optimization (`MsrServerGroups`, `MsrHypervisorContext`, `MsrNetworkBridgeMergeService`, `MsrHypervisorNetworkTopology`, `MsrPowerTelemetryPublisher`, `MsrResearchWorkerScheduler`, `MsrResearchEngine`, `MsrResearchLabFleet`, `MsrWorkloadSlaEvaluator`, `MsrNetworkSnapshot`):**
  - Added a zero-allocation fast path to `MsrServerGroups.SanitizeGroupName`, cached `MakeScopedGroupKey(...)` lookups (cleared on reset), pre-cached `NET-01`..`NET-64` site codes, added zero-substring `TryExtractScopeIdFromKey(...)` for bridge/rebind checks, and replaced per-tick `RebindBridgedNetworkPolicies` lists with static scratch buffers.
  - Eliminated O(N²) worker scanning and per-tick string churn in `MsrResearchWorkerScheduler` / `MsrResearchEngine` / `MsrResearchLabFleet` (O(1) slot-map worker reuse without re-formatting `vmName`, pre-cached `ext`/`extc`/`extd` slot keys, per-host cached display names, dirty-value cached `StringBuilder` VM/cluster/node status notes & scale-out advice, reusable scratch buffers in `DistributeRdStorageToGroups` & `CheckHasMinimalLabOnline`, and skipped shutdown host-map rebuilds & redundant sorts on steady ticks).
  - Reused per-tick `UnitCapByRefId` capacity structs from `BuildNetworkBuckets` inside `ApplyRackLoads`, added dirty-value caching for running Contract VM status notes in `MsrWorkloadSlaEvaluator`, and eliminated triple/quadruple unit/rack capacity recomputations, slot-label string churn, and redundant `Animator.StringToHash` display-name lookups inside `MsrNetworkSnapshot.CaptureRack`.

### Fixed
- **Global Always-On-Top Popup Z-Order & Auto-Refocus (`MsrDatacenterConsole`, `IMsrPopupWindow`):**
  - Applied `ImGuiWindowFlags.NoBringToFrontOnFocus` to the main Datacenter Console whenever any `IMsrPopupWindow` (`Assign Hardware`, `Onboard Client`, `Migrate VMs`, `Merge Networks`, `Orbital Freight Order`, `Telemetry Monitor`, `Perf Diagnostics`) is open, and added global `FocusVersion` tracking with automatic `SetNextWindowCollapsed(false)` + `SetNextWindowFocus()`.
  - Prevents popups from ever slipping behind the Console when clicking Console tabs to inspect racks or re-clicking a popup's trigger button while keeping the Console fully interactive underneath.
- **Cable-Merge Power Blip Immunity via Built-In Rack PSU Hold-Up (`MsrRack12U`, `MsrHypervisorNetworkTopology`, `MsrRackThermalSim`, `MsrRackAudioSystem`, `MsrNetworkSnapshot`, `MsrTabletDiagScreenView`):**
  - Added a built-in **`3.0 s` PSU Capacitor Hold-Up** (`IsEffectivelyPowered` / `IsEffectivelyOnline`) with `PowerCable.CableNetwork` merge detection on every `12U Server Rack` so Stationeers' 1–3 tick `CableNetwork.Merge` / grid-rebuild power dips while switched ON no longer knock VMs offline, unbind unpinned VMs, trigger SLA decay, corrupt Strict Batch runs, churn HA failover, or false-alarm audio/IC10/wireless links.
  - Flipping `OnOff` OFF (or thermal/low-pressure halts) still cuts power immediately (`0 s`), and capacitors recharge at `0.5×` speed (`6.0 s` steady power for `3.0 s` hold-up) so genuine outages still require real Stationeers Batteries & APCs.

---

## [0.6.2] — 2026-12-18

### Fixed
- **Stationeers Hotfix `v0.2.6437.27829` Atmosphere ABI Compatibility (`MsrAtmosCompat`, `MsrRackAudioSystem`, `MsrRackHost`):**
  - Fixed per-frame `MissingMethodException` spam in `MsrRackAudioSystem` and per-tick errors in `MsrRack12U.OnAtmosphericTick` caused by Stationeers hotfix `v0.2.6437.27829` adding an optional `bool allowCrewModules = true` parameter to `AtmosphericsController.SampleGlobalAtmosphere`.
  - Added a zero-allocation, thread-safe `MsrAtmosCompat.SampleGlobalAtmosphere(...)` delegate bridge that binds once at startup to either the `(WorldGrid, bool)` or legacy `(WorldGrid)` signature (plus optional-parameter fallback), keeping the mod compatible across both updated and older/rolled-back game builds.

---

## [0.6.1] — 2026-12-17

### Added
- **HarmonyX Patch Audit & Mod Conflict Detector (`MsrPerfPopupWindow`, `ModularServerRackPlugin`):**
  - Added a collapsible **`HARMONYX PATCH AUDIT & MOD CONFLICT DETECTOR`** section inside the Perf Diagnostics popup (`Harmony.GetPatchInfo(...)`) displaying registered patch classes, patched target methods, hook counts, and `EXCLUSIVE` / `SHARED` mod overlap status with a `Rescan Patches` button.

### Changed
- **HarmonyX `v2.9.0` Patch Consolidation & Resilience Hardening (`MsrPlacementBoardPatches`, `ModularServerRackPlugin`, `MsrDatacenterConsolePatches`, `MsrPrefabFactory.Core`, `MsrHypervisorPatches`, `MsrServerUnits`, `MsrLaptopBridge`):**
  - Consolidated the 4 duplicate `[HarmonyPatch(typeof(PlacementBoard))]` classes (`RackRailBoard`, `WorkbenchMountBoard`, `BladeWorkbenchMountBoard`, `BladeEnclosureBoard`) into a single deterministic `MsrPlacementBoardPatches` class (`18` hooks → `7` hooks, `22` patch classes → `20`) with `bool __runOriginal` postfix guards.
  - Switched plugin patch discovery to HarmonyX's `AccessTools.GetTypesFromAssembly(...)` so optional soft-dependency load issues cannot break patch registration.
  - Applied `[HarmonyWrapSafe]` to non-critical hot postfixes (`FindCursorBoard`, `Thing.DisplayName` getter, `GameManager.Update`, `ImGuiManager.Draw`, `Recycler.GetSafeMixture`), switched `Thing.DisplayName` to type-safe `MethodType.Getter`, prioritized console ESC/hotkey guards with `[HarmonyPriority(Priority.High)]`, and added `[HarmonyPrepare]` guards for private-name vanilla targets (`InventoryManager.RunGameState`, `Recycler.GetSafeMixture`, `InventoryManager.UseItemOnSelf`).

### Fixed
- **Site VLAN Deletion `ArgumentOutOfRangeException` (`MsrVeVlansView`):**
  - Deferred `SendDeleteSiteVlan(...)` until after `DrawVlansTable` finishes iterating the live `siteCfg.Vlans` list (with an explicit bounds guard), fixing a crash when clicking **`Del`** on a Site VLAN in singleplayer/host sessions.

---

## [0.6.0] — 2026-12-17

### Added
- **Living R&D Labs, Dedicated Cluster Roles & 4-Track/17-Node Tech Tree (`MsrResearchEngine`, `MsrResearchLabFleet`, `MsrResearchWorkerScheduler`, `Tabs/Research/`):**
  - **Cluster Role Isolation (`MsrClusterRole.Production` vs. `ResearchLab`):** Replaced the old cluster R&D toggle with dedicated Cluster Roles enforced across offer eligibility, migrations, `MSR-VE`, and Contracts, with 1-click federated multi-site switching, active-contract lock guards, and seamless `V6 -> V7` save migration.
  - **4-Track, 17-Node Tech Tree & Permanent Firmware ROI:** Split progression into **Silicon** (`CPU T2`, `GPU T2`, `T3`, `T4`), **Chassis** (`4U Enclosures + Blades S1/G1`, `Heavy Blade H2` with dual cross-track prerequisites, plus a clickable `T4+ Chassis` endgame slot), **SAN & Carrier Fabric** (`Storage T2–T4`, `Network T2–T4`), and **MSR-VE Firmware** (`Auto-DRS`, `SAN Deduplication` `-12%` vDisk growth / `+25%` compaction, `Low-Jitter Kernel` `-20%` Host CPU/GPU Delay + 2nd concurrent HW/SW Lab slot, and `Optical Tunnel Compression` `+50%` WAN migration speed + `+5%` Standing Yield).
  - **Seed Grants, Clean Certification & Strict Zero-Rob WAN:** Added upfront Credit Grant Funding Tiers (`Standard 1.0x`, `Funded 1.6x`, `Accelerated 2.4x` with `50%` early-cancel refunds and mid-project upgrades), a `>= 75%` low-delay Clean Certification gauge awarding `+20%` Seed Grant Credit rebates and Standing XP, and a configurable `Lab WAN Cap` (`10%–75%`, default `25%`) that strictly consumes leftover WAN after Contracts and WAN migrations.
  - **Living Core + Coupled Pod Scale-Out Lab Fleets (`<= 96` VMs/Project):** Each project runs realistic multi-stage fleets (`rd-ctrl`, `rd-db`, `rd-sim`, `rd-gpu`, `rd-bench`, `rd-meta`, `rd-pkt`, `rd-lat`, `rd-therm`, `rd-mem`) and scales out round-robin across R&D Lab hosts in coupled pods (`+1` Coordinator every `6` extra workers & `+1` DB/Metadata shard every `8` extra workers, filling each host up to strict `1:1` physical headroom with no per-host worker cap, up to `96` VMs/project). `ThroughputBatch` Lab workers scale `RP/s` directly with installed host CPU/GPU GHz (`EvaluateBatchVmRunnable`), while silicon clock-cap baselines align to `ExpectedLabSiliconTier` (`T1` for `T2` research, `T2` for `T3`, `T3` for `T4`) across Simulation, Scale-Out Advisor, Monitoring Triage, All-VMs Explorer, and the Diagnostic Tablet.
  - **Horizontal Node-Graph Tech Tree, Lab Inspector Drawer & Endgame Specialization Preview (`MsrResearchTreeView`, `MsrResearchClustersView`):** Added a scrollable 4-track visual Tech Tree canvas with orthogonal/stepped prerequisite pipes paired with a detailed Inspector Drawer featuring Grant controls, collapsible `SWEEP`/`PODS` fleet summaries, Scale-Out diagnostics, cross-tab Lab navigation, and an interactive **Post-T4 Endgame Specialization Paths (`COMING SOON`)** preview track showcasing the 4 upcoming self-hosted platforms (`Frontier LLM`, `Crypto Coin`, `Petabyte Vault`, `Blade Frontends`) and their planned Stationeers hardware.
- **Per-Host Role Affinity & Contract Coupled Pod Scaling (`MsrHostAffinityRole`, `MsrVeNodesView`, `MsrVmPlacementScheduler`, `MsrContractGenerator`):**
  - Added per-host Role Affinity tags (`Any`, `Control & Latency`, `Data & DB`, `Compute & Batch`) in `MSR-VE -> Compute Nodes` (persisted in `HAFF` save/sync records and honored by Contract initial placement, Deployment Matrix Auto-Fill, Auto-DRS, and R&D Lab placement).
  - Updated Contract topology slot resolution (`MsrContractGenerator`) so large Contract offers and scale-up Change Orders automatically couple additional Control/Edge coordinators every `6` workers and DB/Data shards every `8` workers alongside scale workers.
- **Site-Wide VLANs, Real WAN QoS Traffic Shaping & Unified `MSR-VE -> Network & SDN` Hub (`MsrSiteNetworkConfig`, `MsrVeSiteSecurityView`, `MsrVeVlansView`):**
  - Moved 802.1Q VLANs from per-cluster to Site scope (`up to 16 VLANs/site`, `SVLAN|` persistence with automatic migration from legacy per-cluster `VLAN|` records) and enforced site-wide per-VLAN WAN QoS ceilings before WAN saturation so capping bulk/batch VLANs protects priority SLA VLANs.
  - Unified LAN switch ports, east-west backplane fabric, a color-coded **Stacked Site WAN Pipe by VLAN** visualizer, Site VLAN management, Firewall & Security policy, and full-width Multi-Site Tunnels into one **`MSR-VE -> Network & SDN`** hub with 3 full-width sub-tabs.
  - Added live **VLAN Isolation & Security Compliance Triage** (`VLAN ROUTE`, `VLAN ISO`, `SEC POLICY`) in `Monitoring -> Health & Triage` and **instant same-cluster Site VLAN re-tagging** (zero SAN copy) inside `Live Migrate...` to rescue mis-tagged contracts live.
- **Overview Redesign, Detachable Popout Modals & Offline UI Preview (`MsrClusterCard`, `MsrHardwareAssignPopup`, `MsrContractDeployPopup`, `MsrHostMigratePopup`, `tools/UiPreview`):**
  - Redesigned **Overview** around live `MSR-VE` cluster cards (`CPU / RAM / SAN` micro-bars, HA/Lab status, and live workloads) paired with a 60s rolling telemetry + prioritized Contracts & Living R&D pulse sidebar.
  - Extracted batch **Hardware-to-Pool Assignment** (`MsrHardwareAssignPopup`, preventing accidental whole-rack reassignment on mixed racks), **Contract Onboarding** (`MsrContractDeployPopup`), and **Host Live VM Migration (`MsrHostMigratePopup`)** into centered floating popout modals.
  - Added visible 1-click **`PIN x`** unpin chips, **`Pin`** / **`Move`** live host-migration controls across Active Contracts, `MSR-VE -> Workloads`, `Monitoring -> All VMs`, and `Hardware -> Hosted VMs`, plus **Migrate VMs Off Host** (`Auto-Migrate to Peers`, targeted peer migration, and `Unpin All on Host`) without forcing Maintenance Mode (backed by multiplayer RPCs `CmdMigrateHostVms` / `CmdUnpinHostVms` and offline pinned-VM recovery).
  - Added direct **`Unlink`** tunnel actions right on `MSR-VE -> Datacenter Overview` site rows and remote tunneled site `Network & SDN` headers (plus wider confirm buttons in `Multi-Site Tunnels`).
  - Added standalone offline Dear ImGui UI simulator (`tools/UiPreview`) for rapid UI iteration and automated multi-resolution screenshot verification without launching Stationeers.

### Changed
- **Neutral Client RFP Board & "Sign at Your Own Risk" Contract Onboarding (`MsrContractOffersView`, `MsrDeploymentMatrixView`, `MsrGroupAdmissionService`):**
  - Removed handholding readiness grading (`READY`/`LOCKED` badges, `Ready First` sort, `Ready Only` checkbox, `BEST FIT` auto-picker, and Batch ETA spoilers) so **Available Offers** reads like a clean Client RFP board.
  - Contract onboarding starts with **blank** Target Cluster, Site VLAN, and multi-host VM slots, embeds an inline **`+ New VLAN`** designer directly inside Step 1 (replacing `+ Auto-Create Isolated VLAN`), displays neutral side-by-side Client Spec vs Target telemetry with opt-in **`Auto-Fill (DRS)`**, and blocks only structural impossibilities (missing cluster, R&D Lab, Exclusive lease lock, or occupied Isolated VLAN) so operators can sign at their own risk and face live consequences.
- **Stationeers-Paced SLA Recovery Windows & Live Breach Countdowns (`MsrWorkloadSlaEvaluator`, `MsrActiveContractsView`, `MsrOverviewSidebarView`):**
  - Rebalanced SLA decay/recovery to give players realistic time to print parts, swap modules, or restore cooling while preserving urgency: instant `0 Cr/hr` suspension on severe faults, `0.10%/s` standard severe decay (~16m 40s to breach), `0.18%/s` strict severe decay (~9m 15s to breach), `0.08%/s` mild decay, and faster `+0.50%/s` (`+30%/min`) healthy recovery — surfaced with live **`Breach ~Xm Ys`** countdowns on Active Contracts, Overview pulse cards, and Monitoring triage.
- **Zero Floating Cursor Tooltips & High-Contrast Progress Bars (`MsrImGuiWidgets`, `MsrDatacenterConsole`):**
  - Replaced all floating cursor tooltips across `src/` with a calm, predictable **Console Bottom Hint Bar**, fixed chart scrub headers, and docked 2-line Host Heatmap / VM Telemetry inspector strips.
  - Upgraded `UsageBar` fill rendering to a controlled-alpha tint with a `2px` full-brightness bottom accent rail for crisp text legibility across Market XP, Research pipeline, Active Term, and SDN fabric bars.

### Fixed
- **Inline `+ New VLAN` Nested Card Blank-Out (`MsrDeploymentMatrixView`, `MsrImGuiWidgets`):**
  - Moved the inline `+ New VLAN` card outside Step 1's `FramedCard` into a shared scrollable workbench body and added a `_framedCardDepth` nesting guard in `MsrImGuiWidgets.FramedCard` so Dear ImGui's `ChannelsSplit(2)` can never corrupt nested cards.
- **WAN Module Display, Offline Research Guard & Label Consistency (`MsrVeSiteSecurityView`, `MsrVeVlansView`, `MsrResearchTreeView`, `MsrUnitInspectorView`):**
  - Fixed `Network & SDN` displaying summed `MaxUplinks` capacity instead of installed physical WAN module count (`snap.TotalWanModules`).
  - Guarded null `Motherboard` / preview references in `MsrResearchTreeView` and unified all remaining `Firewall & SDN` UI/tablet labels to `Network & SDN`.

---

## [0.5.0] — 2026-12-16

### Added
- **Server Diagnostic Tablet Cartridge (`ItemMsrDiagnosticCartridge`):**
  - Craftable in the Tier 1 Electronics Printer (`8 s`, `750 J`, `6 Silicon · 4 Copper · 2 Gold`) as a native `Cartridge` compatible with `ItemTablet`, dual-slot `ItemAdvancedTablet`, and `ApplianceTabletDock`.
  - First-person aim-to-inspect live diagnostics for `12U` Racks, `1U/2U` Compute Servers, individual seated `4U` Blades (`B1–B8` via per-bay targeting), `4U` Blade Enclosures, `2U` Storage Servers, `1U` Network Chassis, and Workbench/Portable servers, with a `4.5 s` sticky hold and `0.14 s` debounced scroll-wheel switching across 3 pages (**Vitals & Faults**, **Workloads & VMs**, **Hardware Bays**).
  - Standby mode displaying active **UID Locate Beacons** with live distance rangefinder (`m`) and nearby wireless Firewalls (`<= 35 m`), rendered onto a pooled `4 Hz` zero-GC `360 × 280` uGUI screen (`MsrDiagnosticCartridge`, `MsrTabletDiagScreenView`).
- **MSR-VE Unified Virtualization, VLANs, Cluster HA/Auto-DRS & Multi-Site WAN Tunnels (`Tabs/MsrVe/`, `MsrVeClusterModel`, `MsrSiteTunnelService`):**
  - Consolidated `Groups` and `Security` into a hierarchical **`MSR-VE`** management explorer (`Datacenter`, `Site Firewall & SDN`, `Cluster Summary`, `Compute Nodes`, `Storage SAN`, `VLANs`, `Workloads`, and `Unassigned`) paired with a cross-site **Deployment Matrix** (`MsrDeploymentMatrixView`) when accepting contracts.
  - **Per-Cluster VLANs (`MsrVlanConfig`):** Configurable VLAN segmentation with `PublicWan`, `FirewallPin`, `AirGapEnclave`, and `InternalSanOnly` routing modes, `SharedMultiTenant` / `SingleClientIsolated` tenancy isolation, and per-VLAN WAN QoS bandwidth caps.
  - **Cluster HA & Latency-Aware Auto-DRS:** Added 3-node quorum High Availability (`MsrClusterHaPolicy.AutoQuorum`) with automatic failover and split-quorum recovery, plus latency-aware automatic VM balancing (`MsrClusterDrsMode.AutoLatencyAware`).
  - **Graceful Host Maintenance Mode (`MsrHostMaintenanceState`):** Added `Active` / `Draining` / `InMaintenance` host lifecycle with live VM evacuation, amber chassis maintenance LED signaling, and live-pull hazard warnings (including `SAN-FULL` SSD hot-pull guards on `2U Storage Servers`).
  - **Encrypted Multi-Site WAN Tunnels (`MsrSiteTunnelService`):** Firewall-to-Firewall WAN peering across separate datacenter rooms with `L1↔L1` / `L2↔L2` security-tier enforcement, automatic `AuthEpoch` revocation invalidation, and cross-site live VM migration.
- **Fixed-Term SLA Contracts, Solar-System Calendar & Global Market (`MsrCalendarAndMarketMath`, `MsrGlobalMarketEngine`, `MsrContractMarketAndRepView`):**
  - **Solar-System Calendar & Demand Waves:** Deterministic `20`-minute Contract Days (`1200 s`), zero-mean weekly and `28`-day monthly SLA load waves, and a rolling `28`-day (`56` half-day sample) market history ring buffer.
  - **Global Market & Standing Yield:** Multi-harmonic per-path market rate waves plus a `12`-event Solar-System macro market event engine, continuous Reputation XP to **Standing Yield** (`1.00×–1.20×`), and a reworked **`Market & Reputation`** view replacing the old Reputation sub-tab.
  - **Fixed-Term Leases, Dividends & Renewals:** `3–50 Day` fixed-term SLA contracts (including `25–50 Day` Tier 2–4 Monthly Dedicated Leases) locking market rates at signing, `+5%` clean-statement dividends & Standing XP (`Daily` / `Weekly` / `Monthly` at `>= 95%` uptime), `+15%` term maturity bonus, zero-downtime renewal offers (`OfferPending` / `WillRenew` / `WillExpire`) with Overview `RENEWAL` action alerts, prorated early-break buyouts, and automatic `V5 -> V6` save migration (`>= 2.0 Days` remaining on migrated active SLA contracts).
- **Live NOC Monitoring, Host Heatmap & Root-Cause Health Triage (`Tabs/Monitoring/`):**
  - Replaced the legacy `Workloads` tab with **`Monitoring`**: a 5-card interactive Operational Triage KPI strip, **`Health & Triage`** combining a live root-cause **Bottleneck Detector** (`MsrBottleneckCollector`: noisy neighbor contention, clock-speed caps, SAN I/O contention, thermal throttling) with a color-coded **Host Heatmap** (`MsrHostHeatmapView`), a filterable **`All VMs`** fleet explorer (`MsrMonitoringAllVmsView`), and an inline **`Telemetry & Capacity`** view (`MsrMonitoringTelemetryView`).
- **Commissioning Onboarding & Shared 6-Chart Live Telemetry (`MsrOnboardingAdvisor`, `MsrProgressionTracker`, `MsrTelemetryChartsView`, `MsrOverviewCommissioningView`):**
  - Added lifecycle progression tracking (`ClosetSetup` -> `PressurizedServerRoom` -> `EnterpriseDatacenter` -> `FrontierMegaproject`), an interactive Overview **Commissioning Checklist**, and zero-ready offer diagnosis with 1-click jumps to missing hardware or configuration steps.
  - Added a shared 6-chart rolling telemetry suite with category filters (`All (6)`, `Compute & SAN`, `Network & SLA`, `Power & Thermal`, `Market & Yield`) rendered consistently across Overview, Monitoring, and the pop-out Telemetry Monitor window.

### Changed
- **Physical GPU/CPU Clock Physics, Workload Archetypes & Batch Campaigns (`MsrComputePhysics`, `MsrHardwareSpecs`):**
  - Migrated `MsrGpuSpec` from abstract TFLOPS to physical GPU cores and clock speed (`T1: 8 cores @ 1.5 GHz / 12 GB VRAM`, `T2: 16 cores @ 2.2 GHz / 24 GB VRAM`, `T3: 32 cores @ 3.0 GHz / 48 GB VRAM`, `T4: 64 cores @ 3.8 GHz / 96 GB VRAM`), unifying CPU and GPU scheduling around physical MHz pools, single-core clock-speed capping, and host CPU/GPU/SAN scheduling delay (`EffectiveDelayMs`, `HostCpuDelayMs`, `HostGpuDelayMs`, `GroupSanIoDelayMs`).
  - Added 4 workload archetypes (`LatencyCritical` `[LAT]`, `InteractiveBurst` `[INT]`, `ThroughputBatch` `[BAT]`, `StorageArchival` `[ARC]`) governing latency sensitivity and throughput progress.
  - Upgraded **Batch Campaigns** with live deadline breakdown diagnostics, `20%` SAN checkpoint recovery vs. `STRICT NO-INT` rules, and a `+20%` Express early-completion bonus.
- **Console Tab Streamlining & Tooling (`MsrRacksTab`, `tools/SimBench`, `docs/ROADMAP.md`):**
  - Renamed `Racks & Servers` to **`Hardware`** alongside the **`MSR-VE`** and **`Monitoring`** tab consolidation.
  - Wired `MsrComputePhysics` and `MsrCalendarAndMarketMath` into `tools/SimBench` and updated [docs/ROADMAP.md](docs/ROADMAP.md) to reflect completed systems.

### Fixed
- **VLAN Editor `ArgumentException` (`MsrRackControlMotherboard`):**
  - Replaced `Enum.IsDefined` calls on `byte`-backed `MsrVlanRoutingMode` and `MsrVlanTenancyMode` in `CmdUpsertClusterVlan` with zero-allocation range checks, fixing unhandled exceptions when saving VLAN configuration edits.
- **ImGui Native Stack Safety & Crash Prevention (`MsrImGuiWidgets`, `MsrDatacenterConsole`):**
  - Wrapped `InfoBox`, `FramedCard`, and `MsrDatacenterConsole.DrawFrame` in `try/finally` guards around `ChannelsSplit`/`ChannelsMerge`, `BeginGroup`/`EndGroup`, `PushTextWrapPos`/`PopTextWrapPos`, `PushID`/`PopID`, `BeginChild`/`EndChild`, and `Begin`/`End` (with exception containment around tab and popup draws) so managed UI exceptions cannot leave native `cimgui` stacks unbalanced and cause a crash to desktop.
- **Inspector, Maintenance & Storage Hot-Pull Guards (`MsrServerBaySchematics`, `MsrRackHost`, `MsrServerUnits`):**
  - Added a null-guard on snapshot lookups in `MsrServerBaySchematics`, ensured `MsrComputeHostSlot.Reset()` clears `IsDraining`, and scoped SSD hot-pull `SAN-FULL` warnings strictly to `MsrStorageServer.HandleSwitch`.

---

## [0.4.0] — 2026-12-15

### Added
- **4U Twin-Node Blade Ecosystem (`StructureMsrBladeChassis4U`, `StructureMsrBladeWorkbench`, & Hot-Swap Blades `S1` / `G1` / `H2`):**
  - **4U Twin-Node Blade Enclosure (`ItemMsrKitBladeChassis4U`, Tier 2 Compute R&D):** Permanent `4U` rack unit (`3×` per `12U` rack = up to `24` independent compute nodes/rack!) with `8` universal front horizontal hot-swap bays (`2×4`, `B1–B8`), triple rear blind-mate rack docks, `40 W` shared midplane idle (silent & `0 W` when `0` blades seated), and an integrated **`4`-port LAN fabric switch** (`4` LAN ports per populated 4U enclosure instead of `8`).
  - **Blade Assembly Workbench (`ItemMsrKitBladeWorkbench`, Tier 2 Compute R&D):** Precision `3×2` ESD blade station with a left quick-cam blade cradle and a right **19-slot typed ESD organizer tray** (`2× CPU`, `1× GPU`, `16× RAM` across two `8`-slot rows) for hands-on manual 1-at-a-time assembly.
  - **Three Interchangeable Hot-Swap Compute Blades (Stealth Grayscale Armored Bezels):**
    - **Blade S1 (`ItemMsrBladeStandard`, Tier 2 Compute R&D):** `1× CPU · 8× RAM` (full-width enterprise horizontal intake louvers + flush vertical cam-lock latch; balanced high-density Cloud/Sim/Trading node).
    - **Blade G1 (`ItemMsrBladeGpu`, Tier 2 Compute R&D):** `1× CPU · 4× RAM · 1× GPU` mounted flat on a **90° horizontal PCIe x16 riser cage** (asymmetric GPU turbo intake tunnel with recessed turbine core & blast splitters; dense single-GPU inference & CAD render node).
    - **Blade H2 (`ItemMsrBladeHeavy`, Tier 3 Enterprise Compute R&D):** Tandem dual-socket `2× CPU · 16× RAM` (armored split-core twin intake with bolted ballistic center spine; up to `128 pCPU · 2 TB RAM` per single host and `~8.1 kW` full T4 rack peak — hot-swaps straight into existing Tier 2 4U Enclosures!).
  - **Zero-Overhead Slot Architecture, Precision Bay Targeting & Unified Screwdriver Workflow:** Blades use a **Screwdriver** consistently everywhere — both to close & pack assembled blades off the Blade Assembly Workbench and to deliberately unlatch & eject seated blades (`0.65 s` hold) from any `B1–B8` bay of a 4U Blade Enclosure (with helpful hover & wrong-tool reminders pointing players to a Screwdriver). Blades snap freely into any empty bay (`B1–B8`) via hologram placement (`BladeEnclosureBoard`), and aiming a Screwdriver, Wrench, or Labeller at an occupied bay snaps the selection wireframe tightly onto that individual blade bezel rather than the whole 4U enclosure. Seated blades run directly as `IMsrComputeHost` nodes inside native Stationeers `Slot`s (zero nested structures), with per-blade live aisle LEDs & individual UID Locate beacons, Recycler component refunds, a `2×4` clickable Blade Elevation grid in `Racks & Servers` displaying live per-blade and aggregate enclosure VM counts + load bars (plus live hosted VM hover tooltips), bulk **"Assign All Blades to Group"** enclosure controls, and full `1C/8R`, `2C/16R`, and `1C/4R/1G` motherboard schematics + VM host tables.
- **1U Compute Server (`StructureMsrComputeServer1U` & `ItemMsrPortableComputeServer1U`):**
  - Compact single-socket `1U` compute host (`1× CPU`, `4× ECC RAM`, `0× GPU`, `10 W` chassis idle) unlocked at Tier 1 in the Electronics Printer (`Iron 6, Copper 4, Silicon 5, Gold 1`).
  - Assembles open-lid on the existing Server Assembly Workbench (5 internal clickable sockets clearing T1–T4 heatsinks, 5 compact high-RPM front cooling cartridges + 1 OS boot NVMe bay), packs into its portable carrier with installed parts/group/nameplate/paint/recycler refund intact, fills leftover odd `1U` rack slots beside `1U` Network Chassis, and renders compact live load bars, hoverable `1C | 4R` elevation pips, and a dedicated 1U motherboard schematic in the Datacenter Console.
- **Live Spatial Audio Debug Visualizer (`[Diagnostics] -> AudioDebugOverlay`, `MsrAudioDebugOverlay`):**
  - Optional click-through walk-around HUD + 3D screen-space projected overlay (live toggleable in Mod Config, off by default) showing cluster voice centroids, member rack tethers, unselected nearby clusters, Room Bed anchor, player-oriented top-down radar, one-shot cue ripples (`RACK POST`, `PWM STEP`, `CHASSIS`, `BMC WARN`), three-tier occlusion state (`OPEN` / `RACK` / `PIL` / `WALL`), compressor gain, Unity real-voice budget / `isVirtual` warnings, and the live 8-slot voice pool table.
- **Ambient Thermal & Cooling Detail One-Shots (`UpdateDetailOneShots` & `RackAudioSynth`):**
  - Sparse 3D front-bezel micro-cues on populated racks within `12 m`: slow multi-stage aerodynamic BMC `PWM STEP` cooling swells (`3.8–4.4 s` pure pink-noise ramp/plateau/coast-down with `14–22 s` cooldowns), warm sheet-metal thermal expansion `CHASSIS` micro-ticks (`> 32°C`), and `BMC WARN` status chirps on overheating/throttling racks (`>= 58°C`).

### Changed
- **Multi-U Rack Rails, R&D Blueprint Gating & Blade Audio Scaling:**
  - Generalized `RackRailBoard` top-slot clamping and LibConstruct cell bounds to support `1U`, `2U`, and `4U` rack units cleanly, and extended Electronics Printer R&D gating (`MsrResearchEngine.IsPrefabUnlocked`) to gate unlocked structure kits and compute blades alongside T2–T4 components.
  - Updated `MsrRackAudioSystem` to scale compute acoustic weight smoothly across seated blades inside populated `4U` enclosures (while keeping empty `0`-blade enclosures completely silent) and added per-blade LED multiplayer sync.
- **4-Pillar Spatial Server Room Soundstage (`MsrRackAudioSystem` & `RackAudioSynth`):**
  - **Stereo Coprime Room Acoustic Bed:** Upgraded the room foundation to decorrelated stereo `GenerateRoomAmbienceBedStereo` (`6.7 s`, HVAC plenum rush + subtle `60 Hz` mains/transformer hum) and `GenerateRoomLoadWashStereo` (`8.3 s` coprime loop, ~`55 s` combined cycle) at `spatialBlend = 0.72f`, mud-carved around `285–300 Hz` so ambient airflow stays tucked cleanly under footsteps and interactive cues.
  - **8 Uncorrelated 3D Rack Variants & Acoustic Shaping:** Assigned 8 coprime-length (`4.3–5.3 s`), frequency-detuned procedural loop pairs (`ClipsBaseHum` & `ClipsLoadAirflow`) permanently 1-to-1 across the 8-slot voice pool with close-up perforated-bezel air, `PeakingEq` mud/whistle carving, continuous distance high-frequency rolloff (`11.5 kHz -> 1.15 kHz`), custom distance reverb mix curve, and three-tier occlusion (`DifferentRoom`, `SameRoomPillar`, and `RackShadow` cabinet line-of-sight damping).
  - **Responsive Gaze-Weighted Proximity Pool:** Tuned the `2 m` grid cluster voice pool (`5` active cluster voices + `3` fast-releasing slots) with camera-forward gaze weighting (`-0.90 m` forward bias), `0.45 m` swap hysteresis, `0.35 s` minimum hold, and fast release + `-36 dB` quiet-slot reclaim so racks ahead of the player load promptly without voice overlap clutter.
  - **Pure Aerodynamic Rack Power-On Spin-Up & Mix Calibration:** Redesigned `GenerateRackPowerOn` (`2.75–2.95 s`, 2 variants) as a sine-free, click-free 5-band aerodynamic POST fan spin-up, calibration crest, and smooth coast-down into `RackBaseHum` with distance HF rolloff; calibrated baseline rack volume `-30%` (`MasterVolumeScale = 0.70f`) and high-load ceiling `-15%` (`LocalLoudnessCeiling = 0.255f`).
  - **Silent Empty Rack Frames:** Excluded empty `0`-unit rack cabinets from active audio tracking (no 3D voice slot, Room Bed count/weight/centroid pull, power-on spin-up, or detail cues, with instant same-frame activation when the first unit is mounted) while keeping completed empty frames active as physical `RackShadow` line-of-sight occluders.

### Fixed
- **1U & 2U Compute Server Front-Bezel Cooling Cartridge Latch Gap (`ComputeServerModel` & `ComputeServer1UModel`):**
  - Seated the front cooling cartridge bays proud of the faceplate and embedded the gray latch bars, orange ejector tabs, turbine shrouds, and cross-guards cleanly into each bay so no floating gap appears when inspected up close in the aisle.
- **Unity 32-Voice Starvation, Wall-Bleed Illusion & Multi-Room Isolation:**
  - Resolved rack audio cutting out under Unity's 32-real-voice budget by grouping racks into `FloorToInt` `2 m` room-aligned grid clusters, stopping silent loop layers with hysteresis, and assigning explicit source priorities (`80–150`).
  - Fixed in-room "sound coming out of the wall" localization by projecting `GetRackAcousticCenter` toward the front server aisle and tightening distance stereo spread.
  - Prevented distant second server rooms from bleeding across multiple walls or sliding the Room Bed anchor across outdoor gaps (`TryClassifyAdjacentRack` single-bulkhead raycast check + `8 m` `RawCentroid` room-switch fade-before-snap).
  - Eliminated doorway mute/ramp-up notches by omitting volatile `Room.RoomId` from `ClusterKeyFor`, syncing listener/rack `RoomId` immediately on door state changes with a `0.40 s` pressurized async-rebuild hold, and promoting open-doorway line-of-sight racks seamlessly.

---

## [0.3.0] — 2026-12-15

### Added
- **5 Living Virtual Devices per VM (`vCPU`, `vRAM`, `vGPU`, `vDisk`, `vNIC`):**
  - Dynamic `LiveRamGb` with Min. Guest OS floor (`1.5–2.0 GB`) under strict `1:1` RAM reservation (no Host OS deduction), role-driven `vGPU` load profiles (`Light`, `Medium`, `Heavy`), persisted growing/compacting `vDisk` (`LiveStorageTb`) + shared contract `LiveExtraStorageTb` (`95%` soft cap, `90–150 s` normal / `60–90 s` emergency compaction, steady `LiveStorageIoGbps`), clamped `vNIC` `LiveWanGbps` & east-west `LiveLanGbps`, and expanded VM table columns (`Compute & RAM/GPU`, `vDisk & vNIC`) with 5-device hover tooltips.
- **Time-of-Day Diurnal Workload Curves (`DAY`, `NIGHT`, `24/7`):**
  - Planetary day-clock load curves via `OrbitalSimulation.TimeOfDay` (20-minute fallback on static worlds) with `0.55×–1.15×` (`0.85×` exact daily mean) `DAY` and `NIGHT` profiles, compact `DAY` / `NIGHT` / `24/7` badges on Offers, Active Contracts, and Groups, `1.15×` peak-aware DRS placement & group peak CPU estimates, and orbital-synced Dedicated Group dynamic orchestration.
- **Per-Group SAN Thin Provisioning (`1:1 Thick` – `3:1 Thin`) & `SAN FULL` Greed Penalty:**
  - Per-group virtual SAN oversubscription (`1:1`, `1.5:1`, `2:1`, `3:1`) with multiplayer RPC & `V3` save persistence, oversubscribed-only `SAN HIGH` (`>= 85%`) warnings, `100%` physical `SAN FULL` enforcement (pauses incoming WAN downloads & incoming migrations while keeping outgoing evacuations open, blocks disk growth, accelerates compaction, marks VMs `Degraded`, and triggers Severe SLA drain), and R&D `Min(Unreserved, 85% Physical Cap - Live Customer)` safety rule.
- **Hybrid Metered SLA Cloud Billing (`20% Reserved + 80% Live Usage`):**
  - Dimensionless per-resource `Actual / Expected` `UsageIndex` (`[0.25×, 1.30×]`) across all 8 Hosting Paths (internal `70% Stored TB + 30% Live I/O` SAN blend, burst-inclusive diurnal-normalized baselines, Dedicated midpoint fleet baselines, and 60 s persisted `CycleUsageIntegral` time-weighted settlement while Batch Jobs stay fixed reward).
  - New 5-line **Live Metered Billing** breakdown table in Active Contracts, **`DualUsageBar`** (`Live Used` + `Reserved Max`) across Host, Group, and Network pools, and live RAM/GPU/SAN rolling telemetry charts (with live SLA `Cr/hr` sampled/badged).
- **Performance Profiling & Offline Stress Benchmark (`MsrPerfProfiler` & `tools/SimBench`):**
  - Added toggleable in-game **`MsrPerfProfiler`** (`Mod Config -> Diagnostics -> EnablePerfDiagnostics` & `PerfAutoLogSeconds`, default OFF for zero overhead) measuring all 0.5 s hypervisor sub-phases, 3D Rack Audio, worker-thread `OnAtmosphericTick`, Snapshot Capture, ImGui Console draw time, and managed GC allocations, paired with a detachable **`Perf`** Diagnostics popup window (`MsrPerfPopupWindow`) and 1-click `BepInEx/LogOutput.log` dumps.
  - Added standalone **`tools/SimBench`** CLI benchmark compiling the exact production Living VM, Diurnal, and Metered Billing math to stress-test 5-rack through 150-rack (`1,500+` VM) scales offline with exact per-tick latency and byte-allocation reporting.

### Changed
- **Per-Component `Power = Heat` & Watt-Derived `LoadFactor`:** Live wattage and heat computed directly per installed component (`CPU`, `RAM`, `GPU`, `SSD I/O`, `LAN`, `WAN`, and `Firewall 8 -> 18 W`) with unit/rack `LoadFactor` derived from active watts.
- **Three-Tier SLA Fault Severity & Bi-Directional `85%` Mild-Trouble Floor:** Standard SLA mild trouble (mild thermal throttle `65%–99%`, mild CPU contention `8%–25%`, or partial LAN oversubscription) converges `SlaHealth` bi-directionally toward an `85%` floor and pays partial metered `Cr/hr` when `SlaHealth >= 80%`; `SlaHealth < 80%` is strictly a payout gate, while Severe faults immediately pause pay and drain SLA toward `0%`.
- **Safe `V3` Starter Group Defaults & Collapsible Advanced Policies:** New groups default to `2:1` Overcommit + `Balanced` DRS + `1:1 Thick` SAN (preserving `4:1` on migrated `V1/V2` groups without an explicit saved cap), with `4:1–6:1`, `Consolidated`, and `SAN Thin Provisioning` tucked under a collapsible **"Advanced Hypervisor Policies"** section.
- **Modular Hypervisor Architecture (`Simulation/Hypervisor/`):** Extracted the 5,773-line `MsrHypervisorEngine.cs` into a thin facade, `MsrHypervisorContext`, `MsrHypervisorNetworkTopology`, `MsrHypervisorPatches`, `MsrHypervisorPersistence`, pure-math `MsrLivingVmSim` & `MsrMeteredBilling`, and focused `Scheduling/`, `Workloads/`, `Billing/`, and `Telemetry/` services mirroring `UI/Console/`.

### Fixed
- **Single-Application Thermal Throttling:** Removed duplicate `PerformanceScale` multiplication in `MsrRackThermalSim.RecalculatePower` and unified single-application thermal scaling across Contract VMs and R&D workers.
- **Zero-LAN-Switch Exploit:** Networks with `TotalLanMaxServers == 0` now trigger a **Severe Fault** (`0 Cr/hr`, drains SLA to `0%`) and red fabric alerts instead of mild degradation.
- **Bridged Network Policy Rebinding & Weakest-Link Firewall Air-Gap:** Bridging Data Cable Networks automatically rebinds group policies onto the merged `ScopeId` and enforces weakest-link Firewall air-gap checks across all online Firewalls (`HardenedBlackBox L2 -> L1` if any bridged Firewall has Wireless ON or lacks a PIN).
- **Zero-Allocation VM Role Extraction & Fallback Topologies:** Cached `MsrContractGenerator.ExtractRoleFromVmName` and converted fallback role arrays in `GetTopologyRoles` to `static readonly` fields, eliminating ~1.29 MB/tick of per-VM string/array GC garbage at 1,500 VMs (`0 B/tick` in `tools/SimBench`) and cutting extreme-scale simulation math latency by ~30%.
- **Batch Deadline Double-Drain & Scale-Up Expansion Cloning Pause:** Fixed placed Batch Jobs ticking `BatchDeadlineRemainingSec` twice per tick when degraded, and allowed already-running SLA clusters to continue metered billing while newly added Scale-Up expansion VMs clone.

---

## [0.2.0] — 2026-12-14

### Added
- **Contract Sizes (`Low`, `Medium`, `High`) & Dedicated Group Private Cloud Leases:**
  - **4 Contract Sizes** (orthogonal to Hardware Tiers `T1–T4`) with Size filter pills (`All | Low | Medium | High | Dedicated`) on a 20-offer board: **Low** (`3–8 VMs`), **Medium** (`8–16 VMs`), **High** (`16–28 VMs`) on shared Server Groups, plus **Dedicated Group** exclusive private-cloud leases.
  - **Exclusive Group Hardware Floors:** Dedicated Group leases claim an entire Server Group exclusively and enforce live minimum hardware floors (minimum Compute hosts, physical pCPU, ECC RAM, GPU TFLOPS/VRAM, SAN TB/I/O, and max vCPU overcommit cap) — rewarding N+1 redundancy for maintenance and surges.
  - **Autonomous Dynamic VM & SAN Orchestration:** Dedicated Group tenants self-orchestrate their own VMs (fast local SAN cloning & graceful worker draining) and dynamically scale SAN datasets inside your leased floor with no manual Change-Order prompts.
  - **Tenant R&D Policy:** Preemptible R&D may still run on idle Dedicated Group headroom, except on air-gapped **Black-Box Dedicated** leases where R&D is strictly locked out.
- **Per-Group VM Placement Policy (`Balanced` / `Consolidated`) & Rebalance (DRS):**
  - Switch each Server Group between **Balanced** (spread VMs evenly across matching hosts for balanced load & heat) and **Consolidated** (pack tightly onto active hosts up to ~80% baseline physical CPU MHz before spilling onto idle hosts), plus a one-click **Rebalance** button.
  - Full multiplayer RPC & world-save persistence for per-group placement policies.
- **Real SLA Breach Consequences & Account Debt:**
  - **Financial Breach Fines:** Breaching an SLA (0% health) deducts **2 hrs** of contract rate (**3 hrs** on Strict Zero-Throttle or Black-Box contracts); missing a Batch deadline deducts **50%** of Batch reward (**75%** on Strict/Black-Box).
  - **Account Debt & Credit Card Settlement:** Fines deduct directly from `Datacenter Credits` and can push the balance negative (`SLA DEBT`). Credit Card withdrawals stay blocked until incoming contract earnings clear the debt — or you can pay the debt off **in full** directly from carried Credit Card(s).
  - **Payout Suspension:** Hourly SLA payouts and cycle reputation pause (`0 Cr/hr`) whenever any VM is degraded/offline or `SlaHealth < 80%`.
  - **Heavy Reputation Loss & Rank Demotion:** Breaches deduct **1.5×–2.0×** contract Reputation XP (with Path XP capped at `1000` so Rank 4 has a realistic buffer) and immediately replace over-rank offers on the board if a Sector Rank drops.
  - **Anti-Exploit Two-Stage Offboarding:** Ending an active SLA contract now requires serving a mandatory **Notice Period** (`T1: 5m`, `T2: 7m`, `T3: 9m`, `T4: 12m`) where VMs stay live and SLA stays active before WAN export & VM drain begin. Finishing at `>= 80%` SLA stays penalty-free (`0 Cr`), finishing below `80%` applies a pro-rated settlement, Force-Cut / abandoning active Batch jobs incurs full breach fines, and initial-download cancels have a 20 s free grace window (`25%` fee after).
- **IC10 Hosted SLA Monitoring Pins on 12U Server Racks:**
  - Added read-only **`Setting`** (worst hosted contract SLA % `0–100`) and **`Mode`** (`0` OK, `1` Off/Unpowered, `2` No Room/Low Air, `3` Throttling, `4` Overheat, `5` SLA Fault) pins to `MsrRack12U`, and extended **`Error`** to also fire on hosted SLA faults — letting players wire vanilla Klaxons, Flashing Lights, LED Displays, or Logic Transmitters / Hardsuit IC alerts while out mining.
- **Visual Server Inspectors & Rack Elevation Hardware Schematics:**
  - **2U Compute Server Inspector:** Interactive visual motherboard schematic displaying both CPU sockets paired with their 8 ECC RAM DIMMs, 4 PCIe GPU bays, per-slot hover tooltips (specs & idle/load wattage), Workbench serviceability hints, and live per-host RAM / GPU / VRAM / VM allocation KPIs.
  - **2U Storage Server Inspector:** Visual hot-swap front drive bay grid showing per-bay SSD tier, capacity, and live SAN pool & power telemetry.
  - **1U Network Chassis Inspector:** Live LAN/WAN fabric usage bars, security posture KPIs, and a 4-bay universal hot-swap module schematic (LAN / WAN / Firewall) with direct Security tab navigation.
  - **Rack Elevation Faceplates & Mini-Preview Tooltips:** Added tier-colored inline hardware pips (`2 CPU | 8 RAM | 4 GPU`, `8 SSD`, and `4 Network` module pills), 3-LED `PWR/BUSY/WARN` status capsules matching physical UID Locate beacon blink, bottom CPU load strip, unified `U01–U12` rail labels, and hover tooltips scoped strictly to the hardware mini-preview strip with individual slot highlighting.
- **Datacenter Console Fullscreen Toggle:**
  - Added a **Fullscreen / Windowed** button in the top toolbar that expands the console to fill the viewport with 6% padding on all sides and remembers your previous normal window position/size.

### Changed
- **Strict Single-Host VM Bin-Packing:**
  - Removed legacy `Cluster-pooled` VM splitting so every VM strictly fits within a single physical Compute Server's RAM, GPU TFLOPS, VRAM, and vCPU limits (with automatic DRS defragmentation and admission control on offer accept, Live Migration, and scale-up approval).
  - Per-VM CPU contention now evaluates strictly against each VM's own physical host rather than bleeding across healthy hosts in the same group, with an ~8% brief burst cushion for non-strict SLAs.
- **Overcommit & VM CPU Duty Recalibration:**
  - Rebalanced all 7 VM role CPU duty profiles and smoothed tier clock scaling (`+16%/tier`) so every overcommit level (`1:1` CPU HPC / Strict HFT, `2:1` AI Training / CAD / DB, `4:1` Cloud Web / API / GPU Inference, `6:1` Control / Storage) operates naturally without premature degradation.
- **Stationeers-Paced SLA Decay:**
  - Slowed SLA % decay ~3.5–4.5× so incidents are survivable when alerted away from the server room (`Mild Degraded`: `0.10%/s` ≈ 16.5 min, `Severe / Offline`: `0.25%/s` ≈ 6.7 min, `Strict Zero-Throttle Severe`: `0.45%/s` ≈ 3.7 min).
- **Hybrid Client Scaling Orders:**
  - **Scale-Up Requests** no longer have an expiration timer — they stay open until you **Approve** (once hardware is ready) or **Decline**.
  - **Scale-Down Notices** use a 10-minute auto-apply window (with a single **Release Now** action).
  - Slowed scaling request cadence to 6–10 min initial delay and 8–15 min between subsequent orders.
- **Racks & Servers Layout & Host Inspector Polish:**
  - Set the Rack list view to **Grouped** by default (`Grouped` on left, `Flat` on right), added a **Search** box (5+ racks), a **Faults** quick filter, live power/fault micro-bars & alert/dedicated border tints on rack cards, and `[DED]` gold highlighting on Dedicated-leased group buckets and 12U elevation unit labels.
  - Wrapped Rack and Server inspector headers in framed context cards with wider unclipped Cluster/Group selectors (removing duplicate group badges), **2-step `Turn Rack OFF` confirmation** whenever a rack hosts live VMs or contributes to a Dedicated Lease floor, and live **`DEDICATED FLOOR`** / **`HOSTED MIN SLA %`** badges matching the rack's IC10 telemetry pins.
  - Reordered unit inspectors consistently to **KPIs → Hardware Schematic → Live Host Allocation Bars (`CPU MHz`, `RAM 1:1`, `GPU 1:1`) → Hosted VMs / Live Telemetry** at the bottom, with red contention highlighting in the 12U elevation diagram, a non-clipping **`HOSTED VMs ON THIS SERVER`** view (`Flat | By Contract` toggle, de-duplicated `Allocated` & `Live Activity` columns, and clickable **Contract / R&D Workload** links).
- **Overview NOC Dashboard & Detachable Live Telemetry Window:**
  - Replaced the flat rack list on **Overview** with a modular 2-column NOC command dashboard (`Tabs/Overview/`: `MsrOverviewTab`, `MsrOverviewIncidentsView`, `MsrOverviewFleetView`, `MsrOverviewSidebarView`) backed by shared `MsrTelemetrySampler`, `MsrTelemetryPopupWindow` (`IMsrPopupWindow`), and `MsrGroupSummaryCard` components.
  - **Executive 5-Card KPI Strip & Actionable Incident Feed:** Displays live Datacenter Status, Revenue/Debt, Compute & GPU utilization %, SAN & Fabric usage, and Active Power. Collapses to an `ALL SYSTEMS NOMINAL` bar when healthy and expands into a prioritized incident table (`SLA DEBT`, `FLOOR BREACH`, `SLA RISK`, `NO ROOM`, `LOW AIR`, `OVERHEAT`, `NO PWR`, `LAN OVER`, `CPU OVER`, `R&D SAN`, `SCALE-UP/DOWN`) with 1-click jumps straight to the affected Rack, Group, Contract, or Research view.
  - **Live Rolling Telemetry & Pop-Out Monitor:** Continuously samples CPU/RAM/GPU/SAN %, Power (kW), and Peak Rack Temperature (°C with 60°C throttle threshold line) across all tabs, displaying a 3-chart inline strip on Overview plus a **`Pop Out Telemetry`** button that opens a floating resizable Telemetry Monitor window that stays live across tabs and in Resume/Pinned mode.
  - **Upgraded Rack Fleet & NOC Sidebar:** Added `Locate` buttons, a `Faults` filter toggle, and **2-step confirmation on `All Power OFF`** on the Rack Fleet table, paired with clickable Server Group cards (`MsrGroupSummaryCard`), an Active Research Pipeline card, and a Network & Security Posture checklist.
- **Server Groups Tab Modular Rework:**
  - Split `MsrGroupsTab` into modular `Tabs/Groups/` sub-views (`MsrGroupsTab`, `MsrGroupDetailView`, `MsrGroupMembersView`, `MsrGroupWorkloadsView`, `MsrGroupPolicyView`) and extracted the shared `MsrDedicatedFloorTable` component used across both Contracts and Groups.
  - Upgraded the left Group sidebar cards with live peak pool utilization micro-bars and `HOT!` / `FLOOR!` / `CPU!` / `DEDICATED` / `N+1` status badges.
  - Pinned a framed Group context header (inline rename, 2-step delete, posture badges), Dedicated Lease jump banner, 4-card KPI strip with live power draw, and always-visible Pool Utilization bars above 4 focused sub-tabs:
    - **Members:** Split Compute & Storage server tables with `All / Compute / Storage` filtering, dedicated `Assign Rack` / `Add Unassigned` toolbar, and live per-host `VMs`, `CPU MHz`, `RAM`, and `GPU` load bars on every Compute host.
    - **Workloads:** Active Contracts running on this Group (with SLA/progress bars, `Evacuate All`, and 1-click jump straight to that Contract in the Contracts tab) plus live Group VMs grouped by Contract (`By Contract | Flat`, `Expand All / Collapse All`, and clickable contract/host jumps) via `MsrVmTableView` — also active on the whole-network **Workloads** tab.
    - **Policy & Ops:** Structured cards for Hypervisor Scheduling (`vCPU Cap`, `Balanced`/`Consolidated`, `Rebalance Now`), Preemptible R&D (with Black-Box air-gap lock status), live Dedicated Lease Floor compliance table, and Cluster Evacuation / 2-step `Unassign All Servers`.
    - **Path Readiness:** Shared Network Fabric summary strip + 8 Hosting Paths eligibility matrix.
- **Contracts Tab Master–Detail Rework:**
  - Split the Contracts tab into modular `Tabs/Contracts/` sub-views (`MsrContractsTab`, `MsrCreditCardBarView`, `MsrActiveContractsView`, `MsrContractOffersView`, `MsrContractReputationView`) matching the Racks & Groups split-pane architecture.
  - Replaced the tall Credit Card payout box with a compact single-row withdrawal strip that auto-expands into a prominent red banner only when in `SLA DEBT`.
  - **Active Contracts Split View:** Priority-sorted left list floating alerts (`SLA BREACH`, `FLOOR BREACH`, `!SCALE UP/DN`, `DEGRADED`, `NOTICE`) to the top with status dots, inline `All / Alerts` filter, search, and bottom micro SLA/progress bars; right Contract Inspector with a 4-card KPI strip, pending Change Order & diagnostic callouts, live Dedicated Group Floor `OK` / `SHORT` checklist, `Live Migrate` / `End Contract` actions, and an always-visible Hosted VMs table.
  - **Available Offers "Deal Sheet" Split View:** Single-row `Path / Tier / Size / Sort` dropdown toolbar with a `Ready Only` toggle, scannable left offer list with `READY` / `DEDICATED` / `LOCKED` tags, and a right Deal Sheet showing a 4-card payout/scale summary, Target Group selector + `Accept & Download`, a live row-by-row **Compatibility Checklist** mirroring admission & single-host bin-packing checks 1:1, and a grouped **Starting VM Fleet Blueprint** table.
- **Security Tab NOC Rework (`Tabs/Security/`):**
  - Split `MsrSecurityTab` into modular `Tabs/Security/` sub-views (`MsrSecurityTab`, `MsrSecurityPolicyView`, `MsrSecurityPostureView`) with a top 4-card Security KPI Strip (`SECURITY LEVEL`, `ACCESS PIN`, `WIRELESS MGMT`, `FIREWALL HARDWARE`) and responsive 2-column NOC layout.
  - Added dirty-state tracking (`UNSAVED CHANGES` / `SYNCED` + `Revert`), **live active-contract impact warnings** with 2-step `Confirm Risky Save?` whenever pending edits would break active Financial Trading (`PIN ON`) or Black-Box Defense (`PIN ON + Wireless OFF`) contracts, and 2-step confirmation guards on `Rotate PIN & Revoke`, `Revoke All Laptops`, `Clear PIN`, and Laptop `Forget Saved PINs`.
  - Added a live **Hosting Policy Compliance** checklist (`StatusChecklistTable`) with active contract counts and an **Installed Firewall Hardware** table listing Primary/Standby modules with 1-click `Inspect` and `Locate` actions (plus an open 1U Network Chassis shortcut when Air-Gapped).
- **Research Tab Master–Detail Tech Tree & Clusters Rework (`Tabs/Research/`):**
  - Split `MsrResearchTab` into modular `Tabs/Research/` sub-views (`MsrResearchTab`, `MsrResearchTreeView`, `MsrResearchClustersView`) backed by a new reusable **`MsrImGuiWidgets.PipelineStepper`** primitive and shared **`MsrResearchProgressView`** component (also wired into Overview's sidebar).
  - Replaced the fixed-height 3-column tree boxes with a responsive **Master–Detail Tech Tree** (`SelectableCard` branch nodes with live progress micro-bars on the left; framed Blueprint Deal Sheet, visual 4-phase `PipelineStepper`, live phase & SAN accumulation bars, live **Stage Readiness & Printer/Alloys Checklist**, and independent Orbital Lab verification cards on the right) plus a compact `PACING` badge tooltip.
  - Upgraded **R&D Clusters** into its own focused sub-tab with multi-room World R&D Pool summary, `Enable All Eligible` / `Disable All` controls, clickable Group links, `[DED]` lease tags, and proper **`AIR-GAP LOCK`** enforcement for Black-Box Dedicated groups.
- **Modular Datacenter Console & Shared UI Components:**
  - Refactored the monolithic ~6,900-line `MsrDatacenterConsole.cs` into `Console/` modules (`MsrConsoleContext`, `IMsrConsoleTab`, `IMsrPopupWindow`), Layer 1 reusable primitives & vector chart widgets (`MsrImGuiWidgets` — including `StatusChecklistTable`, `BeginAutoCombo`, `PipelineStepper`, and micro-bar `SelectableCard` — plus `MsrImGuiCharts`), Layer 2 domain components (`MsrVmTableView` with `DrawOfferVmBlueprintTable`, `DrawVmBlueprintTable`, `DrawGroupedOrFlatNetworkVms`, and `DrawHostServerVmView`, `MsrResourcePoolBars` with `DrawComputeHostAllocationBars`, `MsrResearchProgressView`, `MsrServerBaySchematics`, `MsrRackSummaryCard`, `MsrGroupSummaryCard`, `MsrDedicatedFloorTable`, `MsrHostingPathsTable`, `MsrHardwareVisuals`, `MsrGroupPicker` with `DrawAnnotatedGroupCombo`, `MsrLocateButton`, `MsrLaptopConnectionView`, `MsrTelemetrySampler`, `MsrTelemetryPopupWindow`), shared formatters (`MsrHostVmStats`, `IsRackFaulted`), and 7 self-contained tab modules.
- **Roadmap Documentation:**
  - Expanded [docs/ROADMAP.md](docs/ROADMAP.md) with the 6-stage Endgame AI Accelerator & Self-Hosted Foundation Model pipeline.

### Fixed
- **Compute Server Hosted VMs Table Clipping & Footprint Truncation:** Removed the fixed-height nested `ScrollY` table inside the scrollable inspector pane that vertically sliced the last VM row, separated `LIVE HOST ALLOCATION` from `HOSTED VMs ON THIS SERVER`, and removed duplicate live GHz values from the `Allocated` column so specs fit cleanly without ellipsis truncation.
- **Migrating Batch Job Cancellation:** Fixed an exploit where starting a Live Migration on an active Batch Job allowed cancelling it for `0 Cr` / `0 Rep` instead of applying the full Batch abandonment penalty.
- **Dedicated Group Floor Breach UI Status:** Dedicated Group leases that fall below their minimum hardware floor now immediately display `FLOOR BREACH` and `PAYOUT SUSPENDED (0 Cr/hr)` in the Contracts tab and top KPI strip (matching simulation payout suspension) instead of waiting for SLA % to drop below 80%.
- **Two-Step Destructive Action Confirmations:** Added inline timeout confirmations for `Force Cut` (preventing accidental double-clicks on `End Contract`), `Abandon` Batch jobs, post-grace paid download cancellations, and Server Group `Delete`.
- **Workloads Group Filter & Multiplayer Group Rename Selection:** Automatically clears `Workloads` group filters when a filtered group is deleted, preserves group filters and active group selection across multiplayer client `Create` / `Rename` RPC round-trips, and caches Offers tab VM bin-packing checks per snapshot/simulation revision.

---

## [0.1.4] — 2026-12-14

### Changed
- **Contract Economy Rebalance:**
  - Converted SLA contracts from `Cr/min` to `Cr/hr` (**90× lower** baseline income, smoothly accrued every 60 s with fractional credit carry) and aligned Batch job rewards (`÷ 15`) to better match Stationeers trader economics.
  - Expanded `ContractPayoutMultiplier` config range to `0.1` – `50.0` so solo or casual players can tune payouts freely in real time.
  - Added seamless `V1 -> V2` save migration so existing saves upgrade automatically.
- **Firewall Security Policy UI Clarity:**
  - Replaced confusing `"L2 Firewall / NEEDS HW"` labels on Black-Box Defense requirements with a clear **`SET POLICY`** badge and direct instructions (`Security tab: enable PIN + turn Wireless OFF`).
- **Documentation & Workshop Links:**
  - Added [docs/ROADMAP.md](docs/ROADMAP.md) and linked the public GitHub repository in `About.xml`.

---

## [0.1.3] — 2026-12-14

### Added
- **Procedural 3D Spatial Server Rack Audio:**
  - Synthesized warm low-frequency server airflow & fan acoustics in pure C# that smoothly scale from subtle idle to load-reactive airflow, with power-on spin-up, directional UID Locate pings, thin-air/vacuum attenuation, and sealed-room/wall muffling.
  - Added 8-voice crossfade spatial voice pool (`5` active + `3` fade-out slots with hysteresis) to eliminate audio skipping when walking through dense server aisles.
  - Added `RackAudioVolume` (`0.0` – `2.0`) and `LocateBeaconPing` toggles in Mod Config.
- **7 Enterprise VM Classes & Expanded AI Inference Contracts:**
  - Replaced uniform VM templates with role-specialized VM classes (`CTL`, `APP`, `MEM`, `STO`, `NET`, `HPC`, `GPU`) so control/identity nodes stay compact while DB, storage, edge, and GPU workers pull realistic resources.
  - Expanded the contract catalog to **116 contracts** across 48 off-world clients, adding dedicated AI Inference hosting workloads.
- **Public GitHub Release:**
  - Added `README.md`, MIT `LICENSE`, portable MSBuild configuration (`Directory.Build.props.user` support), and offline preview tooling documentation.

### Fixed
- **Stacked Item Splitting:** Fixed vanilla stack splitting on stackable hardware components.
- **Multi-Datacenter Group Isolation:** Scoped Server Group policies, contracts, and R&D settings per Data Cable network so identical Group names in separate rooms no longer collide.
- **Packed Compute Server Recycling:** Prevented silent component loss when recycling packed portable 2U Compute Servers.
- **Tier 3–4 Printer Requirement:** Marked Tier 3 and Tier 4 superalloy recipes with `<RecipeTier>TierTwo</RecipeTier>` for the upgraded Electronics Printer.
- **Audio One-Shot Volume:** Fixed power-on spin-up and Locate Beacon audio pings being muted by initial zeroed spatial source volume.

---

## [0.1.2] — 2026-12-13

### Fixed
- **Stationeers `0.2.6429` Compatibility (`XmlSaveLoad.Load`):** Resolved `HarmonyException: Ambiguous match for XmlSaveLoad.Load(ThingSaveData, bool)` by targeting the non-generic overload explicitly via `TargetMethod()` and isolating Harmony patching per patch class so a single game update cannot block the rest of the mod.

---

## [0.1.1] — 2026-12-13

### Added
- **Expanded Contract Catalog:** Grew the off-world contract pool to ~100 unique contracts across all 8 hosting paths and Tiers 1–4 for stronger long-term variety.

### Changed
- **Workshop Description & Hero Preview:** Rewrote the Steam Workshop description and refreshed the 16:9 hero preview render (`About/Preview.png`).

---

## [0.1.0] — 2026-12-13

### Added
- **Initial Early Alpha Release:**
  - **Modular Hardware:** 12U Server Racks, 14-slot Server Assembly Workbench (4 GPU, 8 RAM, 2 CPU staging slots; Angle Grinder disassembly), open-lid portable 2U Compute Servers, 2U All-Flash Storage Servers, 1U Modular LAN/WAN/Firewall Chassis, 1U Blanking Plates, and Tier 1–4 components.
  - **Live Status LEDs & Locate Beacon:** Live hardware status LEDs on every server plus blinking Enterprise UID Locate beacon for finding servers on the floor.
  - **Datacenter Console & Laptop Mode:** Full ImGui Datacenter Console for wired Desktop Computers and handheld Laptops (Direct Crash-Cart Tap + 35 m Wireless Firewall discovery & PIN auth), with Grouped / Flat Racks & Servers views.
  - **Atmospheric Cooling & IC10 Integration:** Sealed-room thermal & pressure physics (`>= 20 kPa` interlock, convective cooling curve, throttling & overheat halt) and IC10 pins (`Power`, `Temperature`, `Ratio`, `Error`).
  - **Server Groups, Live Hosting & 4-Phase R&D:** N+1 clusters, 8 hosting paths, live MHz VMs, staggered cloning, Live Migration, Credit Card payouts, cancellable 4-phase R&D Tech Tree, multiplayer sync, and world-level save persistence.
