# Modular Server Rack (v2) — Design & Architecture Blueprint

> **Status:** Early Alpha (`v0.3.0`) — Live hardware, sealed-room thermal physics, per-component `Power = Heat`, modular `Simulation/Hypervisor/` & `UI/Console/` architecture, 5 living VM devices, day/night diurnal load curves, SAN Thin Provisioning, Hybrid Metered SLA billing, Server Groups, 116 contracts across 4 contract sizes & Dedicated Group leases, 4-phase R&D, IC10 SLA pins, status LEDs, procedural spatial rack audio, and built-in performance diagnostics.
> **Workflow:** 100% Pure-C# Procedural 3D Meshes (`ProcMeshKit`) + Runtime Vanilla Stationeers Kitbashing (Zero Blender, Zero Unity Editor AssetBundles)
> **Art & Implementation Reference:** See [ART_DIRECTION.md](ART_DIRECTION.md) for locked palette swatches, primitives, and runtime integration rules.
> **Hardware Specs & 8 Hosting Paths:** See [docs/HARDWARE_AND_HOSTING_SPEC.md](docs/HARDWARE_AND_HOSTING_SPEC.md) for locked T1–T4 hardware specifications, 20–75 rack power/cooling scaling, thermal curve, and all 8 hosting specializations.

---

## 1. Locked Core Design Decisions

Every design pillar below was locked during our `/grill-me` design review and refined across Phase 1 in-game testing:

| Pillar | Decision |
|---|---|
| **Core Gameplay Loop** | **Physical Datacenter & Semi-Real World Contracts** — players build real Server Racks & Servers in Stationeers, hosting specialized client Virtual Servers (VMs) and batch jobs that drive real electrical power draw (`kW`) and room atmosphere heat (`W = J/s`). |
| **Terminology** | **Servers** (not Blades): `2U Compute Server`, `2U Storage Server`, `1U Modular Network Chassis` (with hot-swap `LAN Switch Modules` & `WAN Uplink Modules`), and `1U Blanking Plate`. |
| **Rack Mounting** | **`LibConstruct` Flexible U-Rails** on a **12U Full Server Rack** (`1.852 m` tall, `2×2` SmallGrid footprint, built-in Power & Data backplane). Mix 1U and 2U rack units freely anywhere on the rails. |
| **Assembly Ergonomics** | **Server Assembly Workbench** (`3×2` SmallGrid, passive mechanical table) — assemble and upgrade internal Compute Server parts (`2 CPU / 8 RAM / 4 GPU`) comfortably looking down into an open top cover, then wrench-pack & carry the assembled `Kit (2U Compute Server)` (preserving all installed parts, color, and custom Labeller name) into any U-slot on a Rack. **Storage Server SSDs** and **Network Modules** hot-swap directly from the front of the Rack. |
| **Internal Rack Connectivity** | **Rack Backplane / Bus** — wire external Heavy Power & Data cables to the Rack cabinet; mounted Servers automatically draw power and link data through the rear blind-mate backplane spine so multi-rack rooms stay clean and scalable. |
| **Workloads & Contracts** | **8 Hosting Paths** (Cloud VMs, Scientific Sims, Cold Storage, AI Training/Hosting, Financial Nodes, Media/VR, CAD Rendering, and Air-Gapped Black Box Defense) combining **Hybrid Metered SLA VMs** (`20%` Reserved + `80%` Live Usage), fixed-reward **Deadline Batch Jobs**, and exclusive **Dedicated Group Leases** across **4 Contract Sizes** (`Low`, `Medium`, `High`, `Dedicated`) and independent per-sector Reputation tracks. See [docs/HARDWARE_AND_HOSTING_SPEC.md](docs/HARDWARE_AND_HOSTING_SPEC.md). |
| **VM Allocation & Living Devices** | **Real Hypervisor Model (`Simulation/Hypervisor/`)** — strict single-host physical RAM & GPU bin-packing with configurable **Balanced / Consolidated** DRS placement, **CPU Overcommit (`1:1–6:1`)**, **SAN Thin Provisioning (`1:1–3:1`)**, and **5 living virtual devices per VM** (`vCPU`, `vRAM`, optional `vGPU` Light/Medium/Heavy, growing/compacting `vDisk` + shared SAN, `vNIC`) driven by Stationeers' **day/night clock** (`DAY` / `NIGHT` / `24/7`). |
| **Economy & Progression** | Craft Racks, Workbench, and **Tier 1** hardware at the Electronics Printer; unlock **Tier 2–4** blueprints live in every Electronics Printer through the **4-Phase Server R&D Tech Tree** (with Tier 3–4 requiring the **Tier 2 Electronics Printer** upgrade). Fulfill Contracts to earn Credits (paid out to Credit Cards, with SLA breach fines, Account Debt, and notice-period offboarding) and Reputation (`Rank 1–4`). |
| **Thermal & Cooling** | **Pure Vanilla Room Cooling Only (`Per-Component Power = Heat`)** — 100% of live component electrical draw (`CPU`, `RAM`, `GPU`, `SSD I/O`, `LAN`, `WAN`, `Firewall`) dumps real heat into the sealed room's Stationeers atmosphere (enforces sealed Room + `>= 20 kPa` pressure interlock; full cooling at `>= 80 kPa`). Overheating applies single-application `PerformanceScale` throttling and protective shutdown (`> 75 °C`). |
| **Logic / IC10** | **Actionable Rack Telemetry Pins** — `MsrRack12U` exposes `On` (writable), `Power`, `PowerActual`, `RequiredPower`, `Temperature`, `Ratio` (watt-derived load), `Error` (thermal/env/power/SLA fault), `Setting` (worst hosted contract SLA % `0–100`), and `Mode` (`0` OK, `1` Off/Unpowered, `2` No Room/Low Air, `3` Throttling, `4` Overheat, `5` SLA Fault) for vanilla Klaxons, LED Displays, and Hardsuit alerts. |
| **UI Entry Point & Security** | **Hybrid 3D Monitor + Modular Dear ImGui Console** (`UI/Console/`, 7 tabs, Fullscreen toggle, visual hardware bay schematics, rolling charts, and detachable **Telemetry Monitor** & **Perf Diagnostics** windows) via `ItemMsrRackControlMotherboard` in wired `StructureComputer`s and handheld `ItemLaptop`s (Direct Crash-Cart Tap + 35 m Wireless Roaming), protected by `ItemMsrFirewallModule` with weakest-link bridged air-gap enforcement. |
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
  - Outer envelope: **`1.46 m` W × `0.98 m` D × `0.44 m` worktop H** (`3×2` SmallGrid, depth flush with 12U Racks, low worktop keeps an open 2U server well below eye level with zero overhead gantry/lights).
  - Features: floor-aware legs + elevated lower shelf (`Y = 0.214 m`, clear of `0.145 m` grating), left/center ESD anti-static server clamp bay (automatically opens mounted Compute Servers' lid), right-side 3-slot recessed Component Organizer Tray with per-kind seating for all 6 hardware families, and a rear Labeller nameplate.

- **2U Compute Server (`StructureMsrComputeServer2U`)**
  - Outer chassis: **`0.772 m` W (ears) / `0.696 m` W (body) × `0.830 m` full rack D × `0.254 m` H**.
  - **Closed (Rack-Mounted) View:** Station-Battery `StationSlate` bezel, restrained `PaintableHull` top rail, live Labeller nameplate (`COMPUTE 2U`), top-right status pill (3 smooth domed Pilot Lamps), 2× front 2.5" OS boot bays, 4× AA-friendly modular front cooling cartridges, and rear exhaust + blind-mate dock aligned to the U+1 backplane socket (`Y = +0.065 m`). Internal hardware renderers are disabled while closed.
  - **Open-Lid (Workbench) View:** Removable top cover exposes **14 physical sockets**:
    - **`2× CPU Sockets`** (front row, dual-socket bilateral layout)
    - **`8× RAM DIMM Slots`** (4 flanking each CPU at uniform `40 mm` pitch)
    - **`4× Dual-Slot PCIe GPU Bays`** (rear left & right pairs at `96 mm` pitch, flanking dual center hot-swap PSUs)
    - **`4× Internal Hot-Swap Fan Wall`** aligned 1-to-1 behind the 4 front cooling cartridges.

- **2U All-Flash Storage Server (`StructureMsrStorageServer2U`)**
  - Same full-depth `2U` envelope (`0.772 m` ears / `0.696 m` body × `0.830 m` D × `0.254 m` H).
  - Houses **`8× Front-Facing Vertical Hot-Swap SSD Bays`** in a single row (`74 mm` pitch) with live Labeller nameplate (`STORAGE 2U`), top-right status pill, and power-driven per-SSD activity LEDs.

- **1U Modular Network Chassis (`StructureMsrNetworkChassis1U`)**
  - Full-depth `1U` envelope (`0.772 m` ears / `0.696 m` body × `0.830 m` D × `0.124 m` H).
  - Houses **`4× Universal Front Hot-Swap Network Module Bays`** (`156 mm` pitch) accepting any mix of **Hot-Swap LAN Switch Modules** (fabric capacity), **Hot-Swap WAN Uplink Modules** (external uplink capacity & latency class), and **Hot-Swap Firewall & Mgmt Modules** (`ItemMsrFirewallModule`, PIN security, wireless management & Black Box hardening), with live Labeller nameplate (`NETWORK 1U`) and top-right status pill.

- **1U Blanking Plate (`StructureMsrBlankingPlate1U`)**
  - Passive `1U` enterprise airflow filler (`0.772 m` ears × `0.124 m` H) matching the top paintable rail and `StationSlate` surround grammar with twin sculpted baffle plates and tool-less pinch latches.

- **Handheld Stackable Component Items (`T1–T4` Unified Enterprise Tier Language)**
  - Unified non-emissive metal tier coding across all 6 families: **T1 Black → T2 Gray → T3 Bronze/Copper → T4 Gold** (paired with escalating physical hardware density, zero gamer RGB):
  - `ItemMsrCpuT1..T4`, `ItemMsrRamT1..T4`, `ItemMsrGpuT1..T4`, `ItemMsrDriveT1..T4`, `ItemMsrLanModuleT1..T4`, `ItemMsrWanModuleT1..T4`.

- **Construction Kits**
  - `ItemMsrKitRack12U` (`AccentOrange` freight crate), `ItemMsrKitWorkbench` (`AccentRed` workshop chest), `ItemMsrKitServers` (`AccentBlue` Pelican flight case), and `ItemMsrPortableComputeServer` (`Kit (2U Compute Server)` carrying assembled hardware & custom name between Workbench and Rack).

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
│   ├── ROADMAP.md                      # Public planned feature roadmap & endgame vision
│   └── poc_rack_logic/                 # Archived 1U Rack Logic Chips visual PoC (backlog)
├── mod/
│   ├── About/                          # About.xml & workshop preview icons
│   └── GameData/                       # electronics.xml recipes & Language/english.xml (F1 Stationpedia)
├── src/
│   ├── ProcMeshKit/                    # Pure-C# procedural mesh toolkit, DSP rack audio & .glb exporter
│   ├── Models/
│   │   ├── Core/                       # RackSpecs, ServerRackModel, BlankingPlateModel, KitModels
│   │   ├── Servers/                    # Workbench, Compute, Storage, NetworkChassis, ComponentItems
│   │   └── ShowcaseModel.cs            # Diorama & lineup showcases
│   └── UnityKit/
│       ├── ModularServerRackPlugin.cs  # BepInEx + LaunchPadBooster entry point
│       ├── Core/                       # MsrRackHost, RailBoard, AudioSystem, Config, PerfProfiler, Kitbash
│       ├── Servers/                    # MsrWorkbench, MsrServerUnits, PrefabFactory.Servers, SlotRules
│       ├── Simulation/
│       │   ├── MsrHardwareSpecs.cs     # T1–T4 specs, per-component watts & security evaluation
│       │   ├── MsrRackThermalSim.cs    # Sealed-room atmosphere pressure & thermal simulation
│       │   ├── MsrResearchEngine.cs    # 4-phase 9-node R&D tech tree & Printer gating
│       │   ├── MsrContracts*.cs        # 116-contract catalog, VM classes & offer generator
│       │   └── Hypervisor/             # Facade, Context, Topology, Persistence, Scheduling/, Workloads/, Billing/, Telemetry/
│       └── UI/
│           ├── MsrRackControlMotherboard.cs, MsrNetworkSnapshot.cs, MsrImGuiWidgets.cs, MsrImGuiCharts.cs
│           └── Console/                # Shell, Context, reusable Components/ (Popups, Schematics, Tables) & 7 modular Tabs/
├── tools/
│   ├── MeshPreview/                    # Offline CLI: .glb/.png renders, AssemblyFitValidator & WAV audio export
│   └── SimBench/                       # Offline CLI: 5–150 rack Living VM / Diurnal / Metered Billing stress benchmark
└── preview_out/                        # Generated .glb models, contact sheets & audio WAVs (gitignored)
```

### Completed Milestones & Future Direction
- **Phase 0 (Done):** `ProcMeshKit` + all 32 procedural models + offline `.glb` / SSAA PNG renderer + `AssemblyFitValidator`.
- **Phase 1 (Done):** Single-DLL `Core/` + `Servers/` + `UI/` runtime, vanilla kitbashing, matte Spray Can paint, Workbench ↔ Rack portable Compute Server workflow, 8-bay SSD & 4-bay Network hot-swap, Labeller nameplates, `F1` Stationpedia + `english.xml`, `MsrConfig` menu toggles, Hot-Swap Firewall Module (`ItemMsrFirewallModule`), and Vanilla Laptop Direct-Tap / 35 m Wireless / PIN auth.
- **Phase 2 (Done):** T1–T4 Hardware Spec Engine, sealed-room thermal/pressure physics, Server Groups with N+1 failover, 116 contracts across 8 Hosting Paths & 4 Contract Sizes (incl. Dedicated Group leases), strict single-host DRS bin-packing, 7 VM classes, 5 living virtual devices, per-component `Power = Heat`, day/night diurnal load curves, SAN Thin Provisioning, Hybrid Metered SLA billing, SLA breach fines / Account Debt / notice-period offboarding, and procedural 3D spatial rack audio.
- **Phase 3 (Done):** 4-Phase Server R&D Tech Tree with live Electronics Printer gating (T3–T4 requiring Tier 2 Electronics Printer), full IC10 Rack SLA telemetry pins, modular 7-tab `UI/Console/` & `Simulation/Hypervisor/` refactors, detachable Telemetry & Perf Diagnostics windows, offline `tools/SimBench`, and multiplayer sync / `V3` save migration.
- **Next (See [docs/ROADMAP.md](docs/ROADMAP.md)):** Additional telemetry charts, Physical Comms Dish & Antenna Uplink, Hardware Wear & HA Failover, 4U Blade Servers, and Post-T4 AI Accelerators & Self-Hosted Foundation Models.
