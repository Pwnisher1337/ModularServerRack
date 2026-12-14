# Modular Server Rack

![Modular Server Rack Hero Preview](docs/images/hero_preview.png)

**Early Alpha (`v0.2.0`)** — A datacenter engineering & cloud-hosting mod for **Stationeers**.

Design, assemble, cool, wire, and operate full-scale off-world datacenters inside Stationeers. Start with a single Server Assembly Workbench and a starter rack, then scale into glowing aisles of 12U cabinets serving off-world clients across 8 hosting specialties — from cold-storage archival vaults to power-hungry AI inference and training clusters.

- **Steam Workshop:** [Modular Server Rack (ID: 3855871126)](https://steamcommunity.com/sharedfiles/filedetails/?id=3855871126)
- **Changelog & Roadmap:** [CHANGELOG.md](CHANGELOG.md) · [docs/ROADMAP.md](docs/ROADMAP.md)
- **Author:** Pwnisher1337
- **Multiplayer:** Supported (authoritative host simulation + world-level save persistence)

---

## Features

- **Modular Enterprise Hardware:**
  - **12U Server Racks** with flexible rail mounting, built-in power/data backplane, live status LEDs, and IC10 logic pins (`Power`, `Temperature`, `Ratio`, `Error`, `Setting` worst hosted SLA %, and `Mode` 0–5).
  - **Server Assembly Workbench** with 14 staging slots (4 GPU, 8 RAM, 2 CPU) to assemble and upgrade open-lid **2U Compute Servers**, then pack and rack them while preserving installed components, paint color, and custom Labeller names.
  - **2U Storage Servers** with front hot-swap Enterprise SSDs, **1U Modular Network Chassis** (LAN Switches, WAN Uplinks, and Firewalls), and **1U Blanking Plates**.
- **Real Datacenter Engineering & Acoustics:**
  - Sealed-room atmosphere & pressure thermal physics (≥ 20 kPa interlock, low-pressure cooling curve, thermal throttling, and overheat protection).
  - Subtle 3D spatial server rack audio that scales from quiet idle to load-reactive cooling airflow, with power-on spin-up, directional UID Locate pings, vacuum/thin-air attenuation, and sealed-room/wall muffling.
- **Live Hosting, Server Groups & VM Classes:**
  - Group racks into clusters with configurable CPU overcommit (`1:1` to `6:1`), **Balanced / Consolidated** DRS placement & Rebalance, strict single-host RAM/GPU bin-packing, **7 specialized VM classes** (`CTL`, `APP`, `MEM`, `STO`, `NET`, `HPC`, `GPU`), staggered template cloning, Live Migration, scaling requests, and Credit Card payouts (with SLA breach fines, Account Debt settlement, and notice-period offboarding).
  - **116 contracts across 48 off-world clients** spanning 8 specialties and **4 Contract Sizes** (`Low`, `Medium`, `High`, plus exclusive **Dedicated Group** private-cloud leases with live minimum hardware floors).
- **4-Phase R&D Tech Tree:**
  - Start at Tier 1 and put your own compute, SAN storage, and WAN uplink capacity to work unlocking Tier 2–4 hardware in the Electronics Printer (with Tier 3–4 requiring the Tier 2 Electronics Printer upgrade).
- **Control Room & Floor Troubleshooting:**
  - Full modular ImGui Datacenter Console (with Fullscreen toggle, live NOC dashboard, visual motherboard/drive/network bay schematics, rolling performance charts, and a detachable **Telemetry Monitor** window) via wired Desktop Computers or handheld **Laptops** (direct crash-cart tap or 35 m wireless Firewall access with PIN security), plus blinking Enterprise UID Locate beacons.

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

---

## Building from Source & Contributing

Pull requests, bug fixes (especially after Stationeers game updates!), and balance feedback are very welcome.

### Prerequisites
- [.NET SDK](https://dotnet.microsoft.com/download) (supporting `net48` and `net8.0` for the offline mesh/audio preview tool)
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

### Offline 3D Mesh & Audio Preview Tool (No Game Launch Required)

All 3D models and rack audio are generated procedurally in pure C# (`src/ProcMeshKit/` & `src/Models/`). You can validate mesh geometry, render SSAA preview sheets, or export `.wav` audio samples offline:

```powershell
# Validate all meshes, check assembly fit / Z-fighting, and render PNGs + GLBs to preview_out/
dotnet run -c Release --project tools/MeshPreview/MeshPreview.csproj

# Render only the 16:9 Workshop hero preview
dotnet run -c Release --project tools/MeshPreview/MeshPreview.csproj -- --hero-only

# Export procedural rack audio previews (.wav) to preview_out/audio/
dotnet run -c Release --project tools/MeshPreview/MeshPreview.csproj -- --audio-only
```

### Repository Structure

- `src/ProcMeshKit/` — Pure-C# procedural mesh builder, industrial primitives, and DSP rack audio synthesizer
- `src/Models/` — Procedural 3D models for racks, workbench, servers, kits, and Tier 1–4 hardware components
- `src/UnityKit/` — BepInEx plugin, Harmony patches, prefab factory, thermal/hypervisor/contract/R&D simulation, spatial audio pool, and ImGui Datacenter Console
- `mod/` — Mod metadata (`About/About.xml`), Electronics Printer recipes (`GameData/electronics.xml`), and localization (`GameData/Language/english.xml`)
- `tools/MeshPreview/` — Standalone mesh validator, GLB exporter, software renderer, and WAV preview generator
- `docs/` — Design notes, hardware/hosting specifications, and [planned feature roadmap](docs/ROADMAP.md)

---

## License

Licensed under the [MIT License](LICENSE).
