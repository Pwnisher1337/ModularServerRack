# Modular Server Rack (v2) — Design & Architecture Blueprint

> **Status:** Early Alpha (`v0.11.0`) — Live hardware, sealed-room thermal physics, per-component `Power = Heat`, modular `Simulation/Hypervisor/` & 7-tab `UI/Console/` architecture + 24-topic Internal Datacenter Handbook, **Multi-Planet Satellite Dish WAN Uplinks & Celestial Scanner AR Overlay** (vanilla `Small/Medium/Large` dishes, Mars GEO/IGSO, Moon/Vulcan/Venus Lagrange relays, keyhole-safe `Walker(8/2/1)` T4 LEO, Cold-Start 4 s TLE Almanac & 7-day cache, native `LogicStack` Internal Memory, pop-out Polar Sky Radar, and `SPUCelestialScanner` glasses AR), **5-Layer Enterprise Networking & Security Overhaul** (individual stackable `1U Access Switch`, `2U Core Switch`, `1U WAN Edge Router`, `1U Firewall Appliance`, `1U Starter Network Chassis`, `2U Storage Server`, `1U Blanking Plate` sunsetting `ItemMsrKitServers`; tiered `Firewall / Crypto T1–T4` & dual-role `LAN T1–T4`; Access pinning/Dual-Homed HA, Spine-Leaf Core HA w/ Starter Direct-Link Bypass, Per-Tier WAN/Dish waterfall, Shared HA vs. Dedicated 1:1 Black-Box L2 enclaves), **Living Datacenter & OpenZFS Simulation Overhaul** (`MsrWorkloadDirector` 9-phase semi-Markov engine, true Read/Write & byte-conserving TXG storage physics, right-sized ZVOL striping + organic free-space writes + calm 30 s EWMA DRS, SAN `iowait` backpressure, Demand-vs-Delivery billing, Contract Fit Scorecard, hardware-footprint anchored economy & Craftsmanship Loyalty Renewals vs. Churn), OpenZFS Storage Pools (`RAIDZ1`/`RAIDZ2`/`Mirrors`/`Stripe` VDEVs, Hot Spares, online resilvering, 3-bin silicon lottery SMART wear, ZVOL datasets, Stage 2 ZFS Snapshots/Async Replication & Stage 3 Multi-Host HA `RF=2`/`RF=3` with Rack/`PWR-A/B/C` fault domains), Deterministic Orbital Freight (`Trading` + Hangar Control), unified CPU/GPU clock & scheduling delay physics, 5 living VM devices, 12 official Factions / 200 XML Contracts / 36 Story Arcs, `MSR-VE` clusters/VLANs/3-node HA/Maintenance Mode/multi-site WAN tunnels, 3-Motherboard NOC Wallboards, `ItemMsrDiagnosticCartridge`, 19-node 4-track Living R&D Labs, `msr_uninstall` clean save-removal command, GPU-instanced shadows/materials, batched startup thumbnail/mesh caching, background async procedural spatial rack audio, and CPU/3D performance profilers.
> **Workflow:** 100% Pure-C# Procedural 3D Meshes (`ProcMeshKit`) + Runtime Vanilla Stationeers Kitbashing (Zero Blender, Zero Unity Editor AssetBundles)
> **Art & Implementation Reference:** See [ART_DIRECTION.md](ART_DIRECTION.md) for locked palette swatches, primitives, and runtime integration rules.
> **Hardware Specs & 8 Hosting Paths:** See [docs/HARDWARE_AND_HOSTING_SPEC.md](docs/HARDWARE_AND_HOSTING_SPEC.md) for locked T1–T4 hardware specifications, 20–75 rack power/cooling scaling, thermal curve, and all 8 hosting specializations.

---

## 1. Locked Core Design Decisions

Every design pillar below was locked during our `/grill-me` design review and refined across Phase 1 in-game testing:

| Pillar | Decision |
|---|---|
| **Core Gameplay Loop** | **Physical Datacenter & Semi-Real World Contracts** — players build real Server Racks & Servers in Stationeers, hosting specialized client Virtual Servers (VMs) and batch jobs that drive real electrical power draw (`kW`) and room atmosphere heat (`W = J/s`). |
| **Terminology** | **Rack Servers, Blades & Enterprise Networking:** `1U Compute Server`, `2U Compute Server`, `4U Twin-Node Blade Enclosure` (housing up to 8 hot-swap `Compute Blades`: `S1`, `G1`, `H2`), `2U Storage Server`, `1U Access Switch`, `2U Core Switch`, `1U WAN Edge Router`, `1U Firewall Appliance`, `1U Starter Network Chassis` (with hot-swap `LAN Switch T1–T4`, `WAN Uplink T1–T4`, & `Firewall / Crypto T1–T4` modules), and `1U Blanking Plate`. |
| **Rack Mounting** | **`LibConstruct` Flexible U-Rails** on a **12U Full Server Rack** (`1.852 m` tall, `2×2` SmallGrid footprint, built-in Power & Data backplane). Mix `1U`, `2U`, and `4U` rack units freely anywhere on the rails. |
| **Assembly Ergonomics** | **Server Assembly Workbench** (`3×2` SmallGrid, 14-slot ESD tray) opens `1U` & `2U` Compute Servers flat for top-down assembly before wrench-packing into portable carriers. **Blade Assembly Workbench** (`3×2` SmallGrid, 19-slot ESD tray: `2 CPU / 1 GPU / 16 RAM`) opens `S1` / `G1` / `H2` blades for 1-at-a-time assembly; blades use a **Screwdriver** consistently everywhere — both to close & pack off the Blade Workbench and to unlatch & eject (`0.65 s` hold) from any `4U` Enclosure bay (`B1–B8`, snapping in freely via hologram placement with per-blade wireframe targeting & in-place Labeller support). **Storage SSDs** and **Network Modules** hot-swap directly from the front of the Rack. |
| **Internal Rack Connectivity** | **Rack Backplane / Bus** — wire external Heavy Power & Data cables to the Rack cabinet; mounted Servers automatically draw power and link data through the rear blind-mate backplane spine so multi-rack rooms stay clean and scalable. |
| **Workloads & Contracts** | **8 Hosting Paths** across **4 Workload Archetypes** (`LatencyCritical`, `InteractiveBurst`, `ThroughputBatch`, `StorageArchival`) driven by the unified **9-phase `MsrWorkloadDirector`** (coherent WAN/CPU/GPU/RAM/SAN R&W envelopes, sticky Linux RAM, SAN `iowait` backpressure) and **hardware-footprint anchored contract valuation** — combining **Fixed-Term (`3–50 Day`) Hybrid Metered SLA VMs** (`20%` Reserved + `80%` Live Usage with **Demand-vs-Delivery** attribution), WAN-calibrated checkpointed **Deadline Batch Campaigns** (`+12%` Express bonus), and exclusive multi-rack **Dedicated Group Leases (`25–50 Days`)** on isolated VLANs — plus **Solar-System Calendar** (`20`-min Contract Days) & diurnal phase-bias, **Global Market (`0.80×–1.22×`)** lock-in, additive Standing Yield (`1.00×–1.12×`, `+3%` w/ T4 FW, capped at `1.50×`), clean-statement dividends (`+3%`), maturity bonuses (`+8%`), **Craftsmanship Loyalty Renewals (`+4%–+8%`, clamped `<= 1.32×`) vs. Client Churn**, and prorated buyouts. See [docs/HARDWARE_AND_HOSTING_SPEC.md](docs/HARDWARE_AND_HOSTING_SPEC.md). |
| **VM Allocation & Virtual Infrastructure (`MSR-VE`)** | **Real Hypervisor Model (`Simulation/Hypervisor/`)** — strict single-host `1:1` RAM & GPU VRAM bin-packing paired with shareable **CPU/GPU Cores × Clock**, single-core clock scaling, closed-form **Host Scheduling Delay (`HostCpuDelayMs`, `HostGpuDelayMs`, `GroupSanIoDelayMs`)** with SAN/HA-LAN `iowait` backpressure, per-VM **Host Pinning**, **Site-Wide VLANs** (`PublicWan`, `FirewallPin`, `AirGapEnclave`, `InternalSanOnly`, Tenancy, WAN QoS), **3-Node Quorum HA Failover**, **Graceful Host Maintenance Mode** vs. live-pull penalties, **Auto-DRS** (Tier 2 R&D), and **Multi-Site Firewall Tunnels** (`L1↔L1` / `L2↔L2`). |
| **Economy & Progression** | Craft Racks, Workbenches, **Server Diagnostic Tablet Cartridge**, and **Tier 1** hardware at the Electronics Printer; unlock **Tier 2–4** blueprints & Firmware ROI (`Auto-DRS`, `SAN Deduplication`, `ZFS Replication`, `Low-Jitter Kernel`, `Multi-Host HA RF=2/3`, `Optical Tunnel Compression`) live through the **19-node, 4-Track Living R&D Tech Tree** (with Tier 3–4 requiring the **Tier 2 Electronics Printer** upgrade). Fulfill XML Contracts across 12 official Factions to earn Credits (paid out to Credit Cards, with SLA breach fines, Account Debt, and buyout/notice rules), Reputation (`Rank 1–4` + Standing Yield), and zero-RNG Orbital Freight trade clearances. |
| **Thermal & Cooling** | **Pure Vanilla Room Cooling Only (`Per-Component Power = Heat`)** — 100% of live component electrical draw (`CPU`, `RAM`, `GPU`, `SSD I/O`, `LAN`, `WAN`, `Firewall`) dumps real heat into the sealed room's Stationeers atmosphere (enforces sealed Room + `>= 20 kPa` pressure interlock; full cooling at `>= 80 kPa`). Overheating applies single-application `PerformanceScale` throttling and protective shutdown (`> 75 °C`). |
| **Logic / IC10** | **Actionable Rack & WAN Router Telemetry Pins + `LogicStack` Ephemeris** — `MsrRack12U` exposes `On` (writable), `Power`, `PowerActual`, `RequiredPower`, `Temperature`, `Ratio` (watt-derived load), `Error` (thermal/env/power/SLA fault), `Setting` (worst hosted contract SLA % `0–100`), `Mode` (`0` OK, `1` Off/Unpowered, `2` No Room/Low Air, `3` Throttling, `4` Overheat, `5` SLA Fault), plus `SignalID` (R/W), `Horizontal`, `Vertical`, `SignalStrength`, `StackSize` (`16` = `128 B` Read-only `LogicStack` `OrbitalMemory.*` for `get` + `ext` satellite tracking, mirrored on `1U WAN Edge Router`). |
| **UI Entry Point & Diagnostics** | **7-Tab Modular Dear ImGui Console** (`Overview` with 5-Step Commissioning Checklist, `Hardware`, `MSR-VE` Explorer Tree w/ 5-Layer Network Pipeline, `WAN, Core & Access` & `Satellite Uplinks` + detachable `Polar Sky Radar`, `Monitoring` Bottleneck Detector/Heatmap/All VMs/Charts, `Contracts` with Offer Workload Signatures, Hardware Fit Scorecard, Demand-vs-Delivery Bill, Dedicated FW picker & Market Trends, `Trading` Orbital Freight & Route Commissioning, `Research`, 24-topic searchable Internal Datacenter Handbook, Fullscreen toggle, detachable **Telemetry Monitor** & **Perf Diagnostics**) via the 3-Motherboard NOC Wallboard Suite in wired `StructureComputer`s and handheld `ItemLaptop`s, native **`SPUCelestialScanner` (Celestial Scanner Sensor Lenses)** AR sky overlay, plus handheld **`ItemMsrDiagnosticCartridge`** (`ItemTablet` / `ItemAdvancedTablet` / `ApplianceTabletDock`) for aim-to-inspect vitals and UID Locate rangefinding. |
| **Reliability & Failures** | **No Random RNG Failures** — all incidents are real Stationeers engineering failures (power blackouts, room overheating, under-provisioned CPU/RAM/GPU/Storage/Bandwidth). |
| **Packaging & Modularity** | **Single unified mod (`ModularServerRack.dll`)** cleanly split internally into `Core/` and `Servers/` (plus a future `Logic/` module — visual PoC archived in `docs/poc_rack_logic/`), with BepInEx / StationeersLaunchPad Mod Menu toggles (`MsrConfig`). |

---

## 2. Physical Hardware Lineup & Exact Dimensions (`src/Models/Core/RackSpecs.cs`)

Stationeers room ceiling underside is **1.870 m** (`2.000 m` grid minus `0.130 m` Composite/Flat Wall ceiling; `SmallGrid = 0.5 m`). All rack dimensions are millimeter-calibrated for crisp first-person aiming and clean ceiling clearance:

- **12U Full Server Rack (`StructureMsrRack12U`)**
  - Outer envelope: **`0.98 m` W × `0.98 m` D × `1.852 m` H** (exact Station-Battery-matched monolithic `2×2` SmallGrid stance, clearing `1.870 m` ceilings by `18 mm`!).
  - Subfloor pedestal (`Y = 0..0.145 m`) tucks cleanly inside Composite Floor Grating; `2`-stage build (bare steel skeleton + `2× Iron Sheets` enclosure).
  - Internal U-rail bay: **12 U-slots**, **`1U = 0.130 m`** (`12U = 1.560 m`, `RailBottomY = 0.188 m` to `RailTopY = 1.748 m`), **`0.708 m`** clear opening between rails.
  - Top header fascia: live Labeller nameplate (`RACK 12U`), 3 smooth domed Pilot Lamps (`Cyan` Busy / `Amber` Thermal / `Red` Error), and a live-cloned horizontal vanilla `SwitchOnOff` power rocker.
  - Rear floor cable ports: live-cropped Station Battery Heavy Power Input (`0.0, 0, 0.750`) & Data/Logic Port (`0.5, 0, 0.750`), feeding a 12-socket vertical Copper/PCB backplane spine (`Z = +0.4160 m`).

- **Server Assembly Workbench (`StructureMsrWorkbench`)**
  - Outer envelope: **`1.46 m` W × `0.98 m` D × `0.44 m` worktop H** (`3×2` SmallGrid, depth flush with 12U Racks, low worktop keeps open `1U`/`2U` servers well below eye level with zero overhead gantry/lights).
  - Features: floor-aware legs + elevated lower shelf (`Y = 0.214 m`, clear of `0.145 m` grating), left/center ESD anti-static server clamp bay (automatically opens mounted `1U`/`2U` Compute Servers' lid), right-side **14-slot typed ESD Staging Organizer** (`4 GPU` top, `8 RAM` middle, `2 CPU` bottom), and a rear Labeller nameplate.

- **Blade Assembly Workbench (`StructureMsrBladeWorkbench`, Tier 2 Compute R&D)**
  - Same `1.46 × 0.98 × 0.44 m` (`3×2` SmallGrid) footprint with a left quick-cam ESD blade cradle (opens `S1` / `G1` / `H2` blade lids flat) and a right-side **19-slot typed ESD Organizer Tray** (`2× CPU` top-left, `1× GPU` top-right, `16× RAM` across two 8-slot rows).

- **1U Compute Server (`StructureMsrComputeServer1U`)**
  - Compact full-depth `1U` chassis (`0.772 m` ears / `0.696 m` body × `0.830 m` D × `0.124 m` H, `10 W` idle): `1× CPU`, `4× ECC RAM`, `0× GPU`, 5 compact high-RPM front cooling cartridges + 1 OS boot NVMe bay. Transports via `ItemMsrPortableComputeServer1U` and fills leftover odd `1U` slots beside `1U` Network Chassis.

- **2U Compute Server (`StructureMsrComputeServer2U`)**
  - Outer chassis: **`0.772 m` W (ears) / `0.696 m` W (body) × `0.830 m` full rack D × `0.254 m` H**.
  - **Closed (Rack-Mounted) View:** Station-Battery `StationSlate` bezel, restrained `PaintableHull` top rail, live Labeller nameplate (`COMPUTE 2U`), top-right status pill (3 smooth domed Pilot Lamps), 2× front 2.5" OS boot bays, 4× AA-friendly modular front cooling cartridges, and rear exhaust + blind-mate dock aligned to the U+1 backplane socket (`Y = +0.065 m`). Internal hardware renderers are disabled while closed.
  - **Open-Lid (Workbench) View:** Removable top cover exposes **14 physical sockets**:
    - **`2× CPU Sockets`** (front row, dual-socket bilateral layout)
    - **`8× RAM DIMM Slots`** (4 flanking each CPU at uniform `40 mm` pitch)
    - **`4× Dual-Slot PCIe GPU Bays`** (rear left & right pairs at `96 mm` pitch, flanking dual center hot-swap PSUs)
    - **`4× Internal Hot-Swap Fan Wall`** aligned 1-to-1 behind the 4 front cooling cartridges.

- **4U Twin-Node Blade Enclosure (`StructureMsrBladeChassis4U`) & Hot-Swap Blades (`S1` / `G1` / `H2`)**
  - Permanent `4U` full-depth enclosure (`0.772 m` ears / `0.696 m` body × `0.830 m` D × `0.514 m` H) with `8` universal horizontal hot-swap bays (`2×4`, `B1–B8`), triple rear blind-mate rack docks, lower shared PSU & 4-port fabric control bar (`40 W` base idle when populated, `0 W` & silent when empty; `4` LAN ports aggregate for all 8 blades).
  - **Hot-Swap Blade Cartridges (`326 mm` W × `106 mm` H × `770 mm` D):** Stealth grayscale armored bezels with full-height vertical machined cam-lock latches (no wire handles), Spray-Can paintable header strip, per-blade Labeller nameplate & 3-LED pill, and silhouette-differentiated intakes:
    - **`ItemMsrBladeStandard` (S1, Tier 2 R&D):** `1× CPU · 8× RAM` (full-width 3-vane enterprise louver bank).
    - **`ItemMsrBladeGpu` (G1, Tier 2 R&D):** `1× CPU · 4× RAM · 1× GPU` flat on a `+90°` horizontal PCIe x16 riser cage (asymmetric CPU louver + brushed-steel GPU turbo intake tunnel).
    - **`ItemMsrBladeHeavy` (H2, Tier 3 R&D):** Tandem dual-socket `2× CPU · 16× RAM` (dark split-core twin ram-air ducts + bolted ballistic center spine).
  - **Zero-Overhead Slot Architecture:** Virtual `BladeEnclosureBoard` provides hologram snap-placement across `B1–B8` while redirecting straight into native Stationeers `Slots[0..7]` (zero nested structures), paired with `0.65 s` Screwdriver eject & `MsrBladeChassis4U.GetSelection()` per-blade wireframe highlighting.

- **2U All-Flash Storage Server / OpenZFS 2U VDEV (`StructureMsrStorageServer2U`)**
  - Same full-depth `2U` envelope (`0.772 m` ears / `0.696 m` body × `0.830 m` D × `0.254 m` H).
  - Houses **`8× Front-Facing Vertical Hot-Swap Enterprise SSD Bays`** in a single row (`74 mm` pitch) with live Labeller nameplate (`STORAGE 2U`), top-right status pill, and per-bay activity / SMART Warn (Amber) / Failed (Red) / Resilvering (`2 Hz` Cyan) LEDs — enrolled as an independent 2U VDEV inside cluster **OpenZFS Storage Pools** (`RAIDZ1`, `RAIDZ2`, `Mirrors`, or `Stripe`) with standby Hot Spares, online live-block resilvering, 3-bin Silicon Lottery SMART TBW endurance, Stage 2 **ZFS Snapshots & Async Replication** (`~4 s` Failover / LAN Restore), and Stage 3 **Multi-Host HA Storage (`RF=2` / `RF=3`)** across Rack & Power-Feed (`PWR-A`/`PWR-B`/`PWR-C`) fault domains.

- **Enterprise Networking & Security Appliances (`1U Access Switch`, `2U Core Switch`, `1U WAN Edge Router`, `1U Firewall Appliance` & `1U Starter Network Chassis`)**
  - **4 Dedicated Enterprise Appliances (`EnterpriseNetworkingModels.cs`):** Stackable up to `4` in hand using real 3D chassis models: **`1U Access Switch`** (`2` dual-role LAN bays, cyan SFP+ matrix), **`2U Core Switch`** (`4` dual-role LAN Trunk bays in `2×2`, `NetworkT2` unlock, blue/silver Spine Supervisor), **`1U WAN Edge Router`** (`2` WAN bays, gold/amber SatCom bezel + mirrored `LogicStack` satellite ephemeris), and **`1U Firewall Appliance`** (`2` Firewall/Crypto bays, crimson/amber DMZ shield; chassis-owned Shared HA or Dedicated 1:1 Black-Box L2 security policy).
  - **`1U Starter Network Chassis` (`StructureMsrNetworkChassis1U`):** Stackable `1U` chassis (`4` universal front bays) for effortless Day-1 T1 Shared starter wings and lossless Legacy Grace for pre-`v0.11.0` saves.

- **1U Blanking Plate (`StructureMsrBlankingPlate1U`)**
  - Passive `1U` enterprise airflow filler (`0.772 m` ears × `0.124 m` H, stackable up to `10`, `2 Iron`) matching the top paintable rail and `StationSlate` surround grammar with twin sculpted baffle plates and tool-less pinch latches.

- **Handheld Stackable Component Items (`T1–T4` Unified Enterprise Tier Language)**
  - Unified non-emissive metal tier coding across all 7 families: **T1 Black → T2 Gray → T3 Bronze/Copper → T4 Gold** (paired with escalating physical hardware density, zero gamer RGB):
  - `ItemMsrCpuT1..T4`, `ItemMsrRamT1..T4`, `ItemMsrGpuT1..T4`, `ItemMsrDriveT1..T4`, `ItemMsrLanModuleT1..T4`, `ItemMsrWanModuleT1..T4`, `ItemMsrFirewallModule` (T1) & `ItemMsrFirewallModuleT2..T4`.

- **Construction Kits, Stackable Rack-Direct Chassis, Tablet Cartridge & Portable Servers**
  - Kits: `ItemMsrKitRack12U`, `ItemMsrKitWorkbench`, `ItemMsrKitBladeWorkbench`, `ItemMsrKitBladeChassis4U` (legacy `ItemMsrKitServers` sunset from Printer/Stationpedia, kept registered in memory for 100% old-save compatibility).
  - Stackable rack-direct 3D chassis: `ItemMsrStorageServer2U`, `ItemMsrBlankingPlate1U`, `ItemMsrNetworkChassis1U`, `ItemMsrAccessSwitch1U`, `ItemMsrCoreSwitch2U`, `ItemMsrWanRouter1U`, `ItemMsrFirewallAppliance1U`.
  - Portable servers, blades & tablet cartridge: `ItemMsrPortableComputeServer1U`, `ItemMsrPortableComputeServer`, `ItemMsrBladeStandard` / `ItemMsrBladeGpu` / `ItemMsrBladeHeavy`, and `ItemMsrDiagnosticCartridge`.

---

## 3. Vanilla Stationeers Runtime Kitbashing (Zero Bundled Ripped Assets)

Vanilla Stationeers assets are borrowed live at startup from `WorldManager.Instance.SourcePrefabs` (`src/UnityKit/Core/VanillaKitbash.cs`):

| Rack / Server Need | Vanilla Source Prefab | Borrowed Live At Runtime |
|---|---|---|
| **Matte Paintable Material** | `StructureAreaPowerControl` / `GameManager.GetTextureArrayColorMaterial()` | `PaintableMaterial` (`Texture2DArray`, matte powder-coat `smoothness = 0.06`, full Spray Can support) |
| **External Power & Data Ports** | `StructureBatteryLarge` | Cropped heavy Power Input (94 tris) & Data/Logic (150 tris) connectors seated flush on rear subfloor |
| **Power Rocker Switch** | `StructureBatteryLarge` / `StructureTransformerSmall` | Live animated glowing `Objects.SwitchOnOff` rocker mounted horizontally in Rack top fascia |
| **Audio Events** | `StructureStorageLocker`, `StructureCircuitHousing`, `ItemKitBatteryLarge` | Native `GameAudioEvent` click, clunk, and slot-insert sounds |
| **Motherboard Item Base** | `MotherboardComms` / `MotherboardLogic` | Base clone for `ItemMsrRackControlMotherboard` |
| **Tablet Cartridge Base** | `ItemCartridgeConfiguration` / `ItemCartridgeAtmos` / `ItemCartridgeElectronicReader` | Base clone for `ItemMsrDiagnosticCartridge` |

---

## 4. Project Layout & Phased Roadmap

```
ModularServerRack/
├── README.md                           # Public overview, configuration, build & benchmark commands
├── CHANGELOG.md                        # Versioned Keep a Changelog release history
├── DESIGN.md                           # This design & architecture blueprint
├── ART_DIRECTION.md                    # Locked visual cookbook, palette & Unity integration rules
├── deploy.ps1                          # Build & deploy script to Stationeers mods folder
├── docs/
│   ├── HARDWARE_AND_HOSTING_SPEC.md    # Locked T1–T4 hardware, thermal, hosting, billing & R&D specs
│   ├── CUSTOM_CONTRACTS.md             # SchemaVersion="1" custom XML contract & story pack guide
│   ├── ROADMAP.md                      # Public planned feature roadmap & endgame vision
│   └── poc_rack_logic/                 # Archived 1U Rack Logic Chips visual PoC (backlog)
├── mod/
│   ├── About/                          # About.xml & workshop preview icons
│   ├── Contracts/                      # Built-in XML packs (factions.xml, story_arcs.xml, contracts.xml)
│   └── GameData/                       # electronics.xml recipes & Language/english.xml (F1 Stationpedia)
├── src/
│   ├── ProcMeshKit/                    # Pure-C# procedural mesh toolkit, DSP rack audio & .glb exporter
│   ├── Models/
│   │   ├── Core/                       # RackSpecs, ServerRackModel, BlankingPlateModel, KitModels
│   │   ├── Servers/                    # Workbench, BladeWorkbench, Compute1U/2U, BladeChassis4U, ComputeBlade, Storage, NetworkChassis, EnterpriseNetworkingModels, DiagnosticCartridgeModel, ComponentItems
│   │   └── ShowcaseModel.cs            # Diorama & lineup showcases
│   └── UnityKit/
│       ├── ModularServerRackPlugin.cs  # BepInEx + LaunchPadBooster entry point + async rack audio prewarm
│       ├── Core/                       # MsrRackHost, MsrAtmosCompat, RailBoard, AudioSystem, Config, PerfProfiler, RenderPerfMonitor, MsrUninstallCommand, Kitbash (batched 256px thumb studio & mesh cache)
│       ├── Servers/                    # MsrWorkbench, MsrBladeWorkbench, MsrServerUnits, MsrEnterpriseNetworkUnits, MsrBladeUnits, PrefabFactory.Servers
│       ├── Simulation/
│       │   ├── MsrHardwareSpecs.cs     # T1–T4 specs, per-component watts & security evaluation
│       │   ├── MsrRackThermalSim.cs    # Sealed-room atmosphere pressure & thermal simulation
│       │   ├── MsrResearchEngine.cs    # 4-track 19-node Living R&D tech tree (incl. AutoDrs, ZFS Repl, HA Storage, NetworkT2 Core/FW) & Printer gating
│       │   ├── MsrContracts*.cs        # Contract models, catalog, generator & XML contract packs
│       │   ├── Contracts/              # 12 Factions, 36 Story Arcs, XML loader, Rolling Tender Board, Dual-Gate T1-T4, Difficulty
│       │   ├── Trading/                # Deterministic Orbital Freight, Landing Pad Scanner, Hangar Control & Automated Shuttles
│       │   └── Hypervisor/             # Engine, Context, Topology, Persistence, MsrTelemetryWireCodec, Bridge Merge, MsrVeClusterModel, SiteTunnels, Networking/ (Satellites + 5-Layer Enterprise Fabric), Scheduling/, Storage/ (16 OpenZFS VDEV/ZVOL/DRS/ZPool/Replication/HA classes), Workloads/ (MsrWorkloadDirector, MsrLivingVmSim, ComputePhysics, DiskWear), Billing/, Telemetry/
│       └── UI/
│           ├── MsrRackControlMotherboard.cs, MsrMonitorWallboardView.cs, MsrNetworkSnapshot.cs, MsrImGuiKit*.cs, MsrImGuiFonts.cs, MsrImGuiNav.cs, MsrImGuiWidgets.cs, MsrImGuiCharts.cs
│           ├── Tablet/                 # MsrDiagnosticCartridge & zero-GC MsrTabletDiagScreenView
│           └── Console/                # Shell, Context, reusable Components/ (Onboarding, 24-topic Handbook, MsrCelestialScannerOverlay, MsrSatelliteRadarPopupWindow, ZPool/Cluster/Auto-Name/Freight/Migration Popups, AudioDebugOverlay, Schematics, Tables) & 7 modular Tabs/ (Overview, Racks, MsrVe, Monitoring, Contracts, Trading, Research)
├── tools/
│   ├── MeshPreview/                    # Offline CLI: 57 .glb/.png renders, AssemblyFitValidator & WAV audio export
│   ├── UiPreview/                      # Offline 1:1 Stationeers-parity ImGui simulator & headless PNG capture
│   └── SimBench/                       # Offline CLI: real-XML 5–150 rack Living Sim / Compute Physics / Economy / OpenZFS / Satellite / 5-Layer Network benchmark (172 assertions, 0 B/tick GC)
└── preview_out/                        # Generated .glb models, contact sheets & audio WAVs (gitignored)
```

### Completed Milestones & Future Direction
- **Phase 0 (Done):** `ProcMeshKit` + 45 validated procedural models + offline `.glb` / SSAA PNG renderer + `AssemblyFitValidator`.
- **Phase 1 (Done):** Single-DLL `Core/` + `Servers/` + `UI/` runtime, vanilla kitbashing, matte Spray Can paint, Workbench ↔ Rack portable `1U` & `2U` Compute Server workflow, `4U` Twin-Node Blade Ecosystem (`4U Blade Enclosure`, 19-slot `Blade Assembly Workbench`, stealth grayscale `S1`/`G1`/`H2` blades with hologram bay snapping & Screwdriver eject), 8-bay SSD & 4-bay Network hot-swap, Labeller nameplates, `F1` Stationpedia + `english.xml`, `MsrConfig` menu toggles, Hot-Swap Firewall Module (`ItemMsrFirewallModule`), and Vanilla Laptop Direct-Tap / 35 m Wireless / PIN auth.
- **Phase 2 (Done):** T1–T4 Hardware Spec Engine, sealed-room thermal/pressure physics, Server Groups with N+1 failover, 116 contracts across 8 Hosting Paths & 4 Contract Sizes (incl. Dedicated Group leases), strict single-host DRS bin-packing, 7 VM classes, 5 living virtual devices, per-component `Power = Heat`, day/night diurnal load curves, SAN Thin Provisioning, Hybrid Metered SLA billing, SLA breach fines / Account Debt / notice-period offboarding, and 4-pillar procedural 3D spatial rack audio + live `MsrAudioDebugOverlay`.
- **Phase 3 (Done):** 4-Phase Server R&D Tech Tree with live Electronics Printer gating (T3–T4 requiring Tier 2 Electronics Printer; gates blades/enclosures/benches alongside components), full IC10 Rack SLA telemetry pins, modular `UI/Console/` & `Simulation/Hypervisor/` refactors, detachable Telemetry & Perf Diagnostics windows, offline `tools/SimBench`, and multiplayer sync / `V3` save migration.
- **Phase 4 / Milestones A–F Core (Done):** First-Boot Onboarding Checklist & 6-chart Telemetry suite, Unified CPU/GPU Cores × Clock & Host Scheduling Delay physics with Host Pinning and High-Stakes Batch Campaigns, `Monitoring` tab (`Health & Triage` Bottleneck Detector, Host Heatmap, virtualized `All VMs`), `MSR-VE` clusters/Site-wide VLANs/3-Node Quorum HA/Graceful Maintenance Mode/Multi-Site WAN Tunnels/Tier 2 `Auto-DRS` R&D, 4-Track 19-Node Living R&D Labs (`V7` saves), Deterministic Orbital Freight & Hangar Control (`Trading` tab + IC10 clearance), 12 Official Factions / 200 XML Contracts / 36 Story Arcs / Rolling Tender Board / World Difficulty, 3-Motherboard NOC Wallboards & `ItemMsrDiagnosticCartridge`, Enterprise SSD SMART TBW wear + OpenZFS Storage Pools / Stage 2 ZFS Replication / Stage 3 Multi-Host HA (`RF=2`/`RF=3`), **Living Datacenter & OpenZFS Simulation Overhaul (Stages A & B)** + hardware-footprint anchored economy rebalance, **Multi-Planet Satellite Dish WAN Uplinks & Celestial Scanner AR** (Mars GEO/IGSO, Moon/Vulcan/Venus Lagrange, Walker LEO, Cold-Start 4 s TLE & 7-day cache, native `LogicStack` Internal Memory, pop-out Polar Sky Radar & `SPUCelestialScanner` AR overlay), **5-Layer Enterprise Networking & Security Overhaul** (individual stackable appliances sunsetting `ItemMsrKitServers`, tiered `Firewall / Crypto T1–T4`, dual-role `LAN T1–T4`, Spine-Leaf Core HA, Access pinning/Dual-Homed HA, Per-Enclave Black-Box L2, interactive 5-Layer Pipeline UI & Dedicated FW onboarding picker), 24-topic Internal Datacenter Handbook, `msr_uninstall` clean save-removal F3 command, 3D shadow/instancing + batched startup thumbnail/mesh + background async rack audio optimizations (`57/57` meshes, `172` real-XML `SimBench` assertions, `0 B/tick` GC).
- **Next (See [docs/ROADMAP.md](docs/ROADMAP.md)):** Stage C Emergent Ops Events & `zpool scrub`, Compute & Network Hardware Wear, and Endgame Tab 8 `Platforms` (4 self-hosted ventures + 8 signature hardware devices).
