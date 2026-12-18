# Modular Server Rack

![Modular Server Rack Hero Preview](docs/images/hero_preview.png)

**Early Alpha (`v0.6.1`)** — A datacenter engineering & cloud-hosting mod for **Stationeers**.

Design, assemble, cool, wire, and operate full-scale off-world datacenters inside Stationeers. Start with a single Server Assembly Workbench and a starter rack, then scale into glowing aisles of 12U cabinets serving off-world clients across 8 hosting specialties — from cold-storage archival vaults to power-hungry AI inference and training clusters.

- **Steam Workshop:** [Modular Server Rack (ID: 3855871126)](https://steamcommunity.com/sharedfiles/filedetails/?id=3855871126)
- **Changelog & Roadmap:** [CHANGELOG.md](CHANGELOG.md) · [docs/ROADMAP.md](docs/ROADMAP.md)
- **Author:** Pwnisher1337
- **Multiplayer:** Supported (authoritative host simulation + world-level save persistence)

---

## Hardware Showcase

### Workbenches & 12U Server Racks
![Workbenches and Twin 12U Server Racks](docs/images/banner_workbenches_racks.png)
*Left to right: Server Assembly Workbench (14-slot ESD tray + open-lid 2U Compute), Hybrid 12U Rack (Network/Firewall, 1U & 2U Compute, All-Flash SAN), 24-Node 4U Twin-Node Blade Supercomputer Rack, and 19-slot Blade Assembly Workbench.*

### Rack Servers & Stealth Compute Blades (`S1` · `G1` · `H2`)
![1U, 2U, and 4U Rack Servers with Closed and Open-Lid Compute Blades](docs/images/banner_servers_blades.png)
*1U & 2U Compute Servers, 2U All-Flash Storage Server, 1U Modular Network Chassis & Blanking Plate, 4U 8-Bay Blade Enclosure, and closed/open-lid stealth grayscale Compute Blades (`S1 1C/8R`, `G1 1C/4R/1G` flat 90° PCIe riser, `H2 2C/16R` tandem dual-socket).*

### Tier 1 → Tier 4 Modular Hardware Progression
![Tier 1 through Tier 4 Modular Server Hardware Lineup](docs/images/banner_tiered_parts.png)
*Unified non-emissive industrial tier coding (`T1 Black → T2 Gray → T3 Copper → T4 Gold`) across ECC RAM, Server CPUs, Compute GPUs, All-Flash Hot-Swap SSDs, LAN Switch & WAN Uplink line cards, plus the Hot-Swap Firewall & Mgmt Module.*

---

## Features

- **Modular Enterprise Hardware:**
  - **12U Server Racks** with flexible `1U` / `2U` / `4U` rail mounting, built-in power/data backplane with **`3.0 s` PSU Capacitor Hold-Up** (immune to Stationeers' cable-merge power blips while switched ON), live status LEDs, and IC10 logic pins (`Power`, `Temperature`, `Ratio`, `Error`, `Setting` worst hosted SLA %, and `Mode` 0–5).
  - **Server Assembly Workbench** (14-slot ESD tray: `4 GPU`, `8 RAM`, `2 CPU`) to assemble and upgrade open-lid **1U Compute Servers** (`1× CPU, 4× RAM`) and **2U Compute Servers** (`2× CPU, 8× RAM, 4× GPU`), then pack with a Wrench and rack them with all components, group, paint color, and custom Labeller names intact.
  - **4U Twin-Node Blade Ecosystem (Tier 2 & Tier 3 R&D):**
    - **4U Blade Enclosure** (`3×` per `12U` rack = up to **`24` compute nodes/rack**!) with 8 universal front hot-swap bays (`B1–B8`), `40 W` shared midplane idle (`0 W` & silent when empty), and an integrated **`4`-port LAN fabric switch**.
    - **Blade Assembly Workbench** with a 19-slot typed ESD organizer (`2× CPU`, `1× GPU`, `16× RAM`) for hands-on manual blade assembly.
    - **3 Stealth Grayscale Hot-Swap Compute Blades:** **Blade S1** (`1C / 8R`, horizontal louvers), **Blade G1** (`1C / 4R / 1G` on a flat 90° PCIe riser, asymmetric GPU turbo tunnel), and **Blade H2** (`2C / 16R` Tier 3 tandem dual-socket, split-core ballistic spine). Close & pack off the Blade Workbench with a **Screwdriver**, snap freely into any bay via hologram placement, and unlatch safely with a **Screwdriver (`0.65 s`)** hold (with per-blade wireframe targeting & in-place Labeller naming).
  - **2U Storage Servers** with 8 front hot-swap Enterprise SSDs (`SAN-FULL` SSD hot-pull guards), **1U Modular Network Chassis** (LAN Switches, WAN Uplinks, and Firewalls), **1U Blanking Plates**, the **3-Motherboard Multi-Screen NOC Wallboard Suite** (`Rack Control`, `Datacenter Monitoring`, and `Operations & R&D` Motherboards), and the **Server Diagnostic Tablet Cartridge (`ItemMsrDiagnosticCartridge`, Tier 1 Printer)** for first-person handheld telemetry.
- **Real Datacenter Engineering & Spatial Soundstage:**
  - Sealed-room atmosphere & pressure thermal physics (≥ 20 kPa interlock, low-pressure cooling curve, thermal throttling, and overheat protection) with **per-component `Power = Heat`** (CPUs, RAM, GPUs, SSD I/O, LAN/WAN, and Firewalls each draw real `Idle -> Load` wattage from live utilization).
  - 4-pillar procedural 3D server room soundstage: stereo coprime room ambience & load wash, 8 uncorrelated proximity-clustered rack voice variants, three-tier wall/pillar/rack-cabinet occlusion, pure aerodynamic POST fan spin-up, thermal detail one-shots (`PWM STEP`, `CHASSIS`, `BMC WARN`), directional UID Locate pings, and an optional live **Spatial Audio Debug Visualizer**.
- **Living VMs, Unified Compute Physics & Batch Campaigns:**
  - **Unified CPU & GPU Clock Physics:** Strict `1:1` **ECC RAM** & **GPU VRAM** ceilings paired with shareable **CPU & GPU Cores × Clock** (`GPU T1–T4: 8 @ 1.5 GHz / 12 GB` -> `64 @ 3.8 GHz / 96 GB`), single-core clock scaling/capping, closed-form **Host Scheduling Delay** (`HostCpuDelayMs`, `HostGpuDelayMs`) + `GroupSanIoDelayMs`, per-VM **Host Pinning**, and **4 workload archetypes** (`Latency-Critical`, `Interactive`, `Throughput Batch`, `Storage Archival`).
  - **5 Living Virtual Devices per VM:** `vCPU`, `vRAM` (with Min. Guest OS floor), `vGPU` (`Light / Medium / Heavy`), growing/compacting `vDisk` (+ contract shared SAN), and `vNIC` traffic modulated by Stationeers' **day/night clock** (`DAY` / `NIGHT` / `24/7` profiles) and weekly/monthly calendar waves.
  - **High-Stakes Batch Campaigns:** WAN-calibrated deadlines with full pre-accept ETA breakdown, sustained `95–100%` thermal heat soak, `20%` SAN checkpoints vs. `STRICT NO-INT` rules, and `+20%` Express early-completion bonuses.
- **`MSR-VE` Clusters, Site-Wide VLANs, 3-Node Quorum HA & Multi-Site WAN Tunnels:**
  - Configure **`MSR-VE` Clusters** (`Production` vs. `R&D Lab` roles) with starter policies (`2:1 Balanced`, `1:1 Thick`) and expandable Advanced Policies: CPU overcommit (`1:1`–`6:1`), **Balanced / Consolidated / Latency-Aware Auto-DRS**, per-host **Role Affinity** (`Any`, `Control & Latency`, `Data & DB`, `Compute & Batch`), strict single-host RAM/VRAM bin-packing, and **SAN Thin Provisioning (`1:1 Thick` – `3:1 Thin`)** with `SAN HIGH` alerts and `SAN FULL` exhaustion penalties.
  - **Site-Wide VLANs, Auto-Numbered Networks (`NET-01`…) & Non-Destructive Bridge Hold:** Every Data Cable network gets a persistent auto-ID (`NET-01`, `NET-02`, …) with safe cosmetic renaming and `WIRE #` IDs; touching two established networks enters a lossless **Bridged Network Hold** (snip wire to recover 100%, or commit via the explicit **`Merge Networks...`** modal). Configure up to `16` Site-wide 802.1Q VLANs shared across all clusters on a site with routing mode (`PublicWan`, `FirewallPin`, `AirGapEnclave`, `InternalSanOnly`), tenancy isolation (`SharedMultiTenant` vs. `SingleClientIsolated`), real site-wide **WAN QoS bandwidth shaping**, a live **Stacked Site WAN Pipe by VLAN** visualizer, and instant same-cluster **VLAN re-tagging** (zero SAN copy).
  - **3-Node Quorum HA & Maintenance Mode:** Automatic `AutoQuorum` failover on 3+ host clusters, Graceful **Host Maintenance Mode** (`Active` / `Draining` / `InMaintenance` with amber chassis LEDs), and live-pull warnings/penalties against reckless Wrench/Screwdriver pulls.
  - **Encrypted Multi-Site WAN Tunnels:** Link separate Data Cable datacenter wings via Firewall `Network ID + PIN` (`L1↔L1` and `L2↔L2` hardening with automatic `AuthEpoch` revocation) and live-migrate workloads across sites.
- **Neutral Client RFPs, "Sign at Your Own Risk" Onboarding & Global Market:**
  - **116 contracts across 48 off-world clients** spanning 8 specialties, **4 Contract Sizes** (`Low`, `Medium`, `High`, plus exclusive **Dedicated Group** private-cloud leases with live minimum hardware floors), a **Solar-System Calendar** (`20`-min Contract Days with coupled weekly & `28`-day monthly load waves), and a `12`-event **Global Market** with continuous Reputation **Standing Yield (`1.00×–1.20×`)**.
  - **Sign at Your Own Risk Onboarding:** Available Offers present clean, ungraded Client RFPs; clicking **`Onboard Client...`** opens a centered 3-step modal with blank Target Cluster/VLAN/Host pickers, an inline **`+ New VLAN`** designer, neutral side-by-side raw telemetry, and opt-in **`Auto-Fill (DRS)`** — blocking only structural impossibilities so engineering mistakes play out live.
  - **Fixed-Term Leases, Fairer SLA Recovery & Renewals:** `3–50 Day` fixed-term contracts (`25–50d` Dedicated Leases) locking market rates at signing, `+5%` clean-statement dividends (`Daily/Weekly/Monthly` at `>= 95%` uptime), `+15%` term maturity bonuses, zero-downtime renewal offers, prorated early-break buyouts, Hybrid Metered SLA billing (`20% Reserved + 80% Live Usage`), and Stationeers-paced severe SLA breach windows (`9–16 min` with instant `0 Cr/hr` pause, live `Breach ~Xm Ys` ETAs, and `+30%/min` recovery).
- **Living R&D Labs & 4-Track, 17-Node Tech Tree:**
  - Dedicate clusters to **`R&D Lab`** fleets (`<= 96` coupled pod VMs/project) that scale out across racks with a strict Zero-Rob **`Lab WAN Cap`** (`10%–75%`), optional upfront **Seed Grant Funding Tiers** (`1.0×` / `1.6×` / `2.4×`), and `>= 75%` low-delay **Clean Certification** rebates.
  - Progress horizontally across **4 tracks (17 nodes)** — **Silicon**, **Chassis & Blades**, **SAN & Carrier Fabric**, and **MSR-VE Firmware** (`Auto-DRS`, `SAN Deduplication`, `Low-Jitter Kernel + 2nd Lab Slot`, `Optical Tunnel Compression`) — plus an interactive preview of the **4 upcoming Post-T4 Endgame Specialization Paths** right inside the Research tab.
- **Deterministic Orbital Freight & Route Commissioning (`Trading` Tab):**
  - Replace RNG satellite-scan trading with a grounded, zero-RNG **Faction Supply Network** connected directly to Stationeers' native **Landing Pads (`3×3` / `5×5` / `6×6`)**, **Automated 3D Cargo Shuttles** (zero alien NPCs), **Pressurized Breathable Hangars**, **Vending Machines / Refrigerated Vending** (live chute/silo/furnace compatible), and **Pad Gas Pipes**.
  - **8 Lore-Driven Route Commissioning Qualification Trials (`T1`–`T4`) across 7 Stationeers Factions:** Pass server Qualification Trials (runnable **before building any Landing Pad**, penalty-free abort) to permanently unlock **Recurso Espaciais** (Raw Bulk Ores & Ice), **ExMin** (Deep-Core Raw Rare Ores & Nitrice — zero pre-smelted alloys so smelting stays core), **TK Systems & Xigo** (Chutes, Sorters, Silos, Vending & Rations), **Agrizero Stage 1 & 2** (All 15 Seed Packs, then Exotic Thermal Plants & Gene-Spliced Super-Cultivars), **Asura Biomedia** (Medical & Bio-Injectors), **Sinotai** (Bulk Gas & Cryo-Liquid Tankers), and **Norsec** (Hardened `L2` Infinite Gas Filters, Nuclear Cells & Heavy Rocket Engines).
  - **Single-Unit Ordering Popup & Realistic Orbital Transit:** Order exact single-unit quantities via the centered **`Orbital Freight Order`** modal (slider, numeric input, quick-step & `+1 Stack` buttons, multi-item manifests, live Vending slot packing & pad diagnostics); shuttles perform an **`IN TRANSIT`** orbital burn (`45 s` / `75 s` / `110 s`) before de-orbiting and unloading stack-by-stack with **`VENDING FULL` / `HANGAR ATMOS` / `PIPE FULL`** alerts and `85%` Recall refunds.
- **Control Room, 3-Card Multi-Screen Wallboards, Monitoring & Floor Diagnostics:**
  - Streamlined **7-tab modular ImGui Datacenter Console** with global always-on-top popout Z-order and **zero floating cursor tooltips** (replaced by a fixed Bottom Hint Bar, fixed chart scrub headers, and docked Host/VM inspector strips): MSR-VE-first **`Overview`**, **`Hardware`**, **`MSR-VE`**, **`Monitoring`**, **`Contracts`**, **`Trading`** (`Supply Catalog & Dispatch` + `Route Commissioning`), and **`Research`** (`4`-Track Tech Tree + Federated R&D Lab Clusters).
  - **3-Motherboard Multi-Screen Wallboard Suite:** Mount **Rack Control Motherboard** (Orange · NOC Command & Alerts), **Datacenter Monitoring Motherboard** (Cyan · Live Utilization Bars & Thermal Watchlist), and **Operations & R&D Motherboard** (Violet · Economy, Active R&D Labs & Contract Urgency) side-by-side in Desktop Computers or handheld **Laptops** (direct crash-cart tap or 35 m wireless Firewall access with PIN privacy overlays & tab-targeted Console launch), alongside blinking **UID Locate** beacons and the **Server Diagnostic Tablet Cartridge** (`4.5 s` aim-to-inspect hold across Racks, Servers, individual `4U` Blades `B1–B8`, Storage, and Network units).

---

## Required Mods

1. **BepInEx 5 + StationeersLaunchPad** — Required to load the mod DLL and register items/recipes in the Electronics Printer.
2. **LibConstructReloaded** — [Workshop ID `3751750326`](https://steamcommunity.com/sharedfiles/filedetails/?id=3751750326) (required for modular rack rail & workbench mounting).

---

## Mod Configuration

All gameplay & audio settings can be adjusted live in-game via **StationeersLaunchPad Mod Config** (or `BepInEx/config/com.modularserverrack.cfg`) without restarting:

| Section | Setting | Range / Default | Description |
| --- | --- | --- | --- |
| `Simulation` | `ResearchSpeedMultiplier` | `0.1` – `100.0` (`1.0`) | Scales R&D transfer, RP compute, and Orbital Lab verification rates |
| `Simulation` | `ContractPayoutMultiplier` | `0.1` – `50.0` (`1.0`) | Scales Contract Credit rewards live |
| `Audio` | `RackAudioVolume` | `0.0` – `2.0` (`0.75`) | Master volume for server rack audio (`0.0` mutes) |
| `Audio` | `LocateBeaconPing` | `true` / `false` (`true`) | Enables gentle directional audio pings when Locate is active |
| `Diagnostics` | `EnablePerfDiagnostics` | `true` / `false` (`false`) | Enables zero-overhead-when-off runtime profiler & floating **Perf** window in the Console |
| `Diagnostics` | `PerfAutoLogSeconds` | `0.0` – `300.0` (`0.0`) | Periodic 1-line perf summary interval in `BepInEx/LogOutput.log` when profiling is ON (`0` = manual only) |
| `Diagnostics` | `AudioDebugOverlay` | `true` / `false` (`false`) | Click-through walk-around HUD + 3D voice centroid/radar/occlusion visualizer for the spatial rack audio pool |

---

## Building from Source & Contributing

Pull requests, bug fixes (especially after Stationeers game updates!), and balance feedback are very welcome.

### Prerequisites
- [.NET SDK](https://dotnet.microsoft.com/download) (supporting `net48` for the mod DLL and `net10.0` for the offline mesh/audio preview and simulation benchmark tools)
- A local installation of **Stationeers** with **BepInEx 5**, **StationeersLaunchPad**, and **LibConstructReloaded** installed

### Configure Your Stationeers Path
By default, `src/UnityKit/ModularServerRack.csproj` looks in `C:\Program Files (x86)\Steam\steamapps\common\Stationeers`. If your Steam library is elsewhere, create a gitignored `Directory.Build.props.user` in the repo root:

```xml
<Project>
  <PropertyGroup>
    <StationeersDir>D:\SteamLibrary\steamapps\common\Stationeers</StationeersDir>
  </PropertyGroup>
</Project>
```

*(You can also override via environment variable `STATIONEERS_DIR` or MSBuild flags `-p:StationeersDir=... -p:LibConstructDll=...`.)*

### Build & Deploy Locally

```powershell
# Compile the mod DLL (Release)
dotnet build src/UnityKit/ModularServerRack.csproj -c Release

# Build and deploy to your Documents\My Games\Stationeers\mods\ModularServerRack folder
.\deploy.ps1
```

### Offline 3D Preview, Audio & Simulation Stress Benchmark Tools (No Game Launch Required)

All 3D models, rack audio, and core hypervisor math are pure C#. You can validate meshes, render previews, export `.wav` rack audio, or benchmark 5–150 rack (`1,500+` VM) simulation ticks offline:

```powershell
# Validate all meshes, check assembly fit / Z-fighting, and render PNGs + GLBs to preview_out/
dotnet run -c Release --project tools/MeshPreview/MeshPreview.csproj

# Render only the 16:9 Workshop hero preview
dotnet run -c Release --project tools/MeshPreview/MeshPreview.csproj -- --hero-only

# Render the 5-image 1600x900 Steam Workshop Store Gallery to preview_out/store_gallery/
dotnet run -c Release --project tools/MeshPreview/MeshPreview.csproj -- --store-gallery

# Render the 3 ultrawide Steam Description banners to preview_out/store_banners/
dotnet run -c Release --project tools/MeshPreview/MeshPreview.csproj -- --store-banners

# Export procedural rack audio previews (.wav) to preview_out/audio/
dotnet run -c Release --project tools/MeshPreview/MeshPreview.csproj -- --audio-only

# Run offline Compute Physics / Living VM / Market & Metered Billing stress benchmark (5 to 150 racks, ms/tick & alloc/tick)
dotnet run -c Release --project tools/SimBench/SimBench.csproj

# Launch the offline Dear ImGui Console UI simulator (or capture automated screenshots via --capture)
dotnet run -c Release --project tools/UiPreview/UiPreview.csproj
```

### Repository Structure

- `src/ProcMeshKit/` — Pure-C# procedural mesh builder, industrial primitives, and DSP rack audio synthesizer
- `src/Models/` — Procedural 3D models for 12U racks, server & blade workbenches, 1U/2U compute servers, 4U blade enclosures & S1/G1/H2 blades, storage/network chassis, diagnostic tablet cartridge (`DiagnosticCartridgeModel`), kits, and Tier 1–4 hardware components
- `src/UnityKit/` — BepInEx plugin, Harmony patches, prefab factory, modular `Simulation/Hypervisor/` & `Simulation/Trading/` engines (`MSR-VE` clusters, Site-wide VLANs/tunnels/HA, Non-Destructive Bridge Hold/Merge, Living R&D Labs, Deterministic Orbital Freight & Route Commissioning, compute physics, calendar & Global Market), 4-pillar spatial audio pool, `MsrPerfProfiler`, `MsrAudioDebugOverlay`, 3-Motherboard `MsrMonitorWallboardView`, `UI/Tablet/` diagnostic view, and 7-tab `UI/Console/` ImGui console
- `mod/` — Mod metadata (`About/About.xml`), Electronics Printer recipes (`GameData/electronics.xml`), and localization (`GameData/Language/english.xml`)
- `tools/MeshPreview/` — Standalone mesh validator (46 GLBs), assembly fit & coplanar overlap checker, software renderer, and WAV preview generator
- `tools/SimBench/` — Standalone offline simulation stress benchmark (latency & GC allocations from 5 to 150 racks)
- `tools/UiPreview/` — Standalone offline Dear ImGui Datacenter Console simulator & multi-resolution screenshot capture runner
- `docs/` — Architecture & hardware specifications ([HARDWARE_AND_HOSTING_SPEC.md](docs/HARDWARE_AND_HOSTING_SPEC.md)) and [planned feature roadmap](docs/ROADMAP.md)

---

## License

Licensed under the [MIT License](LICENSE).
