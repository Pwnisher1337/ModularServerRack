# Modular Server Rack

![Modular Server Rack Hero Preview](docs/images/hero_preview.png)

**Early Alpha (`v0.4.0`)** — A datacenter engineering & cloud-hosting mod for **Stationeers**.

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
  - **12U Server Racks** with flexible `1U` / `2U` / `4U` rail mounting, built-in power/data backplane, live status LEDs, and IC10 logic pins (`Power`, `Temperature`, `Ratio`, `Error`, `Setting` worst hosted SLA %, and `Mode` 0–5).
  - **Server Assembly Workbench** (14-slot ESD tray: `4 GPU`, `8 RAM`, `2 CPU`) to assemble and upgrade open-lid **1U Compute Servers** (`1× CPU, 4× RAM`) and **2U Compute Servers** (`2× CPU, 8× RAM, 4× GPU`), then pack with a Wrench and rack them with all components, group, paint color, and custom Labeller names intact.
  - **4U Twin-Node Blade Ecosystem (Tier 2 & Tier 3 R&D):**
    - **4U Blade Enclosure** (`3×` per `12U` rack = up to **`24` compute nodes/rack**!) with 8 universal front hot-swap bays (`B1–B8`), `40 W` shared midplane idle (`0 W` & silent when empty), and an integrated **`4`-port LAN fabric switch**.
    - **Blade Assembly Workbench** with a 19-slot typed ESD organizer (`2× CPU`, `1× GPU`, `16× RAM`) for hands-on manual blade assembly.
    - **3 Stealth Grayscale Hot-Swap Compute Blades:** **Blade S1** (`1C / 8R`, horizontal louvers), **Blade G1** (`1C / 4R / 1G` on a flat 90° PCIe riser, asymmetric GPU turbo tunnel), and **Blade H2** (`2C / 16R` Tier 3 tandem dual-socket, split-core ballistic spine). Close & pack off the Blade Workbench with a **Screwdriver**, snap freely into any bay via hologram placement, and unlatch safely with a **Screwdriver (`0.65 s`)** hold (with per-blade wireframe targeting & in-place Labeller naming).
  - **2U Storage Servers** with 8 front hot-swap Enterprise SSDs, **1U Modular Network Chassis** (LAN Switches, WAN Uplinks, and Firewalls), and **1U Blanking Plates**.
- **Real Datacenter Engineering & Spatial Soundstage:**
  - Sealed-room atmosphere & pressure thermal physics (≥ 20 kPa interlock, low-pressure cooling curve, thermal throttling, and overheat protection) with **per-component `Power = Heat`** (CPUs, RAM, GPUs, SSD I/O, LAN/WAN, and Firewalls each draw real `Idle -> Load` wattage from live utilization).
  - 4-pillar procedural 3D server room soundstage: stereo coprime room ambience & load wash, 8 uncorrelated proximity-clustered rack voice variants, three-tier wall/pillar/rack-cabinet occlusion, pure aerodynamic POST fan spin-up, thermal detail one-shots (`PWM STEP`, `CHASSIS`, `BMC WARN`), directional UID Locate pings, and an optional live **Spatial Audio Debug Visualizer**.
- **Living VMs, Diurnal Cycles & Hybrid Metered Hosting:**
  - Every VM simulates **5 living virtual devices**: `vCPU`, `vRAM` (with Min. Guest OS floor), optional `vGPU` (`Light / Medium / Heavy` load tiers), growing/compacting `vDisk` (+ contract shared SAN), and `vNIC` (live LAN/WAN throughput), modulated by Stationeers' **day/night clock** (`DAY` / `NIGHT` / `24/7` profiles).
  - Group racks into clusters with safe starter defaults (`2:1 Balanced`, `1:1 Thick`) and expandable Advanced Policies: CPU overcommit (`1:1`–`6:1`), **Balanced / Consolidated** DRS & Rebalance, strict single-host RAM/GPU bin-packing, and **SAN Thin Provisioning (`1:1 Thick` – `3:1 Thin`)** with `SAN HIGH` alerts and `SAN FULL` exhaustion penalties.
  - **116 contracts across 48 off-world clients** spanning 8 specialties and **4 Contract Sizes** (`Low`, `Medium`, `High`, plus exclusive **Dedicated Group** private-cloud leases with live minimum hardware floors).
  - **Hybrid Metered SLA Billing (`20% Reserved + 80% Live Usage`)** with a 5-line live bill breakdown, three-tier SLA fault severity (bi-directional `85%` mild-trouble floor vs. hard faults), breach fines, Account Debt (payable directly from Credit Cards), and notice-period offboarding.
- **4-Phase R&D Tech Tree:**
  - Start at Tier 1 and put your own compute, SAN storage, and WAN uplink capacity to work unlocking Tier 2–4 hardware in the Electronics Printer (with Tier 3–4 requiring the Tier 2 Electronics Printer upgrade).
- **Control Room, Floor Troubleshooting & Diagnostics:**
  - Full modular ImGui Datacenter Console (Fullscreen toggle, live NOC dashboard, visual motherboard/drive/network bay schematics, dual-layer `Live + Reserved` pool bars, rolling performance charts, and detachable **Telemetry Monitor** & **Perf Diagnostics** windows) via wired Desktop Computers or handheld **Laptops** (direct crash-cart tap or 35 m wireless Firewall access with PIN security & weakest-link bridged air-gap enforcement), plus blinking Enterprise UID Locate beacons.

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

# Run offline Living VM / Diurnal / Metered Billing stress benchmark (5 to 150 racks, ms/tick & alloc/tick)
dotnet run -c Release --project tools/SimBench/SimBench.csproj
```

### Repository Structure

- `src/ProcMeshKit/` — Pure-C# procedural mesh builder, industrial primitives, and DSP rack audio synthesizer
- `src/Models/` — Procedural 3D models for 12U racks, server & blade workbenches, 1U/2U compute servers, 4U blade enclosures & S1/G1/H2 blades, storage/network chassis, kits, and Tier 1–4 hardware components
- `src/UnityKit/` — BepInEx plugin, Harmony patches, prefab factory, modular `Simulation/Hypervisor/` engine, 4-pillar spatial audio pool, `MsrPerfProfiler`, `MsrAudioDebugOverlay`, and modular `UI/Console/` ImGui console
- `mod/` — Mod metadata (`About/About.xml`), Electronics Printer recipes (`GameData/electronics.xml`), and localization (`GameData/Language/english.xml`)
- `tools/MeshPreview/` — Standalone mesh validator (45 GLBs), assembly fit & coplanar overlap checker, software renderer, and WAV preview generator
- `tools/SimBench/` — Standalone offline simulation stress benchmark (latency & GC allocations from 5 to 150 racks)
- `docs/` — Architecture & hardware specifications ([HARDWARE_AND_HOSTING_SPEC.md](docs/HARDWARE_AND_HOSTING_SPEC.md)) and [planned feature roadmap](docs/ROADMAP.md)

---

## License

Licensed under the [MIT License](LICENSE).
