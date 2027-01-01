# Modular Server Rack

![Modular Server Rack Hero Preview](docs/images/hero_preview.png)

**Early Alpha (`v0.11.2`)** — A datacenter engineering, cloud-hosting & zero-RNG orbital freight mod for **Stationeers**.

Design, assemble, cool, wire, and operate full-scale off-world datacenters inside Stationeers — then turn your compute uptime into **deterministic, zero-RNG Orbital Freight supply lines** landing directly on your real 3D Landing Pads. Start with a single Server Assembly Workbench and a starter rack, then scale into glowing aisles of 12U cabinets serving all **12 official Stationeers Factions** across 8 hosting specialties, 200 XML-driven contracts, and 36 Story Arc chapters.

- **Steam Workshop:** [Modular Server Rack (ID: 3855871126)](https://steamcommunity.com/sharedfiles/filedetails/?id=3855871126)
- **Docs & Guides:** [CHANGELOG.md](CHANGELOG.md) · [docs/ROADMAP.md](docs/ROADMAP.md) · [Custom XML Contracts Guide](docs/CUSTOM_CONTRACTS.md)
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

- **Deterministic Orbital Freight & Route Commissioning (`Trading` Tab):**
  - Replace RNG satellite-scan trading and alien pilots with a grounded, zero-RNG **Faction Supply Network** connected directly to Stationeers' native **Landing Pads (`3×3` / `5×5` / `6×6`)**, **Automated 3D Cargo Shuttles** (zero alien NPCs), **Pressurized Breathable Hangars**, **Vending Machines / Refrigerated Vending** (live chute/silo/furnace compatible), and **Pad Gas Pipes**.
  - **8 Lore-Driven Route Commissioning Qualification Trials (`T1`–`T4`) across 7 Stationeers Factions:** Pass server Qualification Trials on your Production clusters (**no Landing Pad required upfront**, penalty-free abort) to permanently unlock **Recurso Espaciais** (Raw Bulk Ores & Ice), **ExMin** (Deep-Core Raw Rare Ores & Nitrice — zero pre-smelted alloys so on-base smelting stays core), **TK Systems & Xigo** (Chutes, Sorters, Silos, Vending & Rations), **Agrizero Stage 1 & 2** (All 15 Seed Packs, then Exotic Thermal Plants & Gene-Spliced Super-Cultivars), **Asura Biomedia** (Medical & Bio-Injectors), **Sinotai** (Bulk Gas & Cryo-Liquid Tankers pumped straight into your Pad Gas Pipe), and **Norsec** (Hardened `L2` Infinite Gas Filters, Nuclear Cells & Heavy Rocket Engines).
  - **Single-Unit Ordering Popup & Realistic Orbital Transit:** Order exact single-unit quantities via the centered **`Orbital Freight Order`** modal (slider, numeric input, quick-step & `+1 Stack` buttons, multi-item manifests, live Vending slot packing & pad diagnostics); shuttles execute an **`IN TRANSIT`** orbital burn (`45 s` / `75 s` / `110 s`) before de-orbiting and unloading stack-by-stack with **`VENDING FULL` / `HANGAR ATMOS` / `PIPE FULL`** alerts and `85%` Recall refunds.
- **Modular Enterprise Hardware:**
  - **12U Server Racks** with flexible `1U` / `2U` / `4U` rail mounting, built-in power/data backplane with **`3.0 s` PSU Capacitor Hold-Up** (immune to Stationeers' cable-merge power blips while switched ON), live status LEDs, IC10 logic pins (`Power`, `Temperature`, `Ratio`, `Error`, `Setting` worst hosted SLA %, `Mode` 0–5, `SignalID`, `Horizontal`, `Vertical`, `SignalStrength`, `StackSize`), and **16-word (`128 B`) native Stationeers `LogicStack` Internal Memory** (`OrbitalMemory.*`, documented in F1 Stationpedia for `get` + `ext` satellite tracking).
  - **Server Assembly Workbench** (14-slot ESD tray: `4 GPU`, `8 RAM`, `2 CPU`) to assemble and upgrade open-lid **1U Compute Servers** (`1× CPU, 4× RAM`) and **2U Compute Servers** (`2× CPU, 8× RAM, 4× GPU`), then pack with a Wrench and rack them with all components, group, paint color, and custom Labeller names intact.
  - **4U Twin-Node Blade Ecosystem (Tier 2 & Tier 3 R&D):**
    - **4U Blade Enclosure** (`3×` per `12U` rack = up to **`24` compute nodes/rack**!) with 8 universal front hot-swap bays (`B1–B8`), `40 W` shared midplane idle (`0 W` & silent when empty), and an integrated midplane switch that trunks directly to **`2U Core Switches`** (`0` Access Switch ports consumed on enterprise wings; `4`-port fallback on pure Starter Chassis wings).
    - **Blade Assembly Workbench** with a 19-slot typed ESD organizer (`2× CPU`, `1× GPU`, `16× RAM`) for hands-on manual blade assembly.
    - **3 Stealth Grayscale Hot-Swap Compute Blades:** **Blade S1** (`1C / 8R`, horizontal louvers), **Blade G1** (`1C / 4R / 1G` on a flat 90° PCIe riser, asymmetric GPU turbo tunnel), and **Blade H2** (`2C / 16R` Tier 3 tandem dual-socket, split-core ballistic spine). Close & pack off the Blade Workbench with a **Screwdriver**, snap freely into any bay via hologram placement, and unlatch safely with a **Screwdriver (`0.65 s`)** hold (with per-blade wireframe targeting & in-place Labeller naming).
  - **2U Storage Servers (OpenZFS VDEVs & Host-Level Storage Redundancy)** with 8 front hot-swap Enterprise SSDs organized into cluster **OpenZFS Storage Pools (`zpools`)** supporting **`RAIDZ1`**, **`RAIDZ2`**, **`Mirrors`**, and **`Stripe`** VDEV topologies (`80%` CoW metaslab ceiling, true Read/Write bandwidth split with byte-conserving knee-safe dirty TXG flush bursts, timed VDEV initialization, standby Hot Spares with `0.5 s` / `8.0 s` auto-promotion & `2 Hz` cyan online live-block resilvering, right-sized per-contract **ZVOL** stripes with headroom-bounded free-space write allocation & calm `30 s` EWMA **Storage DRS** across up to `64` VDEVs, **Migrate ZVOLs...** zpool migrations, VDEV **Evacuate & Attach**, and severe storage data-loss breach enforcement), **Stage 2 ZFS Automated Snapshots & Async Replication** (point-in-time `zfs send -i | zfs recv` to a Replica `zpool` with `30/60/120 s` RPO, `~4 s` Failover to Replica, opt-in Auto-Failover & LAN Restore), and **Stage 3 Multi-Host HA Storage (`RF=2` Mirror & `RF=3` Quorum)** with automatic Rack & Stationeers Power-Feed (`PWR-A`/`PWR-B`/`PWR-C`) fault domains, synchronous cross-host LAN replication, `0.0 s` blackout survival, and auto self-healing — plus write-driven **3-bin Silicon Lottery SMART TBW Write-Endurance wear** (`T1 36 TBW` → `T4 5,000 TBW`, `0` wear on read-only scans, thermal wear scaling, amber/red 3D bay LEDs, 8-bay interactive schematic, healthy-drive stacking / warn+failed unstackable recycling, and live `DiskWearMode` Mod Config control), **Individual Stackable Enterprise Networking & Security Appliances** (**`1U Access Switch`**, **`2U Core Switch`**, **`1U WAN Edge Router`**, **`1U Firewall Appliance`**, **`1U Starter Network Chassis`**, and **`1U Blanking Plate`** — each using its real 3D chassis model in hand and reusing dual-role `LAN T1–T4`, `WAN T1–T4`, and `Firewall / Crypto T1–T4` modules), the **3-Motherboard Multi-Screen NOC Wallboard Suite** (`Rack Control`, `Datacenter Monitoring`, and `Operations & R&D` Motherboards), and the **Server Diagnostic Tablet Cartridge (`ItemMsrDiagnosticCartridge`, Tier 1 Printer)** for first-person handheld telemetry.
- **Real Datacenter Engineering & Spatial Soundstage:**
  - Sealed-room atmosphere & pressure thermal physics (≥ 20 kPa interlock, low-pressure cooling curve, thermal throttling, and overheat protection) with **per-component `Power = Heat`** (CPUs, RAM, GPUs, SSD I/O, LAN/WAN, and Firewalls each draw real `Idle -> Load` wattage from live utilization).
  - 4-pillar procedural 3D server room soundstage: stereo coprime room ambience & load wash, 8 uncorrelated proximity-clustered rack voice variants, three-tier wall/pillar/rack-cabinet occlusion, pure aerodynamic POST fan spin-up, thermal detail one-shots (`PWM STEP`, `CHASSIS`, `BMC WARN`), directional UID Locate pings, and an optional live **Spatial Audio Debug Visualizer**.
- **Living VMs, Unified Workload Director, Compute Physics & Batch Campaigns:**
  - **Unified Compute, Clock & SAN `iowait` Physics:** Strict `1:1` **ECC RAM** & **GPU VRAM** ceilings paired with shareable **CPU & GPU Cores × Clock** (`GPU T1–T4: 8 @ 1.5 GHz / 12 GB` -> `64 @ 3.8 GHz / 96 GB`), single-core clock scaling/capping, closed-form **Host Scheduling Delay** (`HostCpuDelayMs`, `HostGpuDelayMs`), `GroupSanIoDelayMs` + EWMA-smoothed **SAN/HA-LAN `iowait` compute backpressure**, per-VM **Host Pinning**, and **4 workload archetypes** (`Latency-Critical`, `Interactive`, `Throughput Batch`, `Storage Archival`).
  - **Coherent 9-Phase Living Workload Director & 5 Virtual Devices per VM:** Driven by a deterministic semi-Markov director (`TrafficSurge`, `WriteIngest`, `ReadScan`, `ComputeEpoch`, `Checkpoint`, `OltpBurst`, `Housekeeping`, etc.) with Stationeers **day/night diurnal & calendar phase-bias**, tier propagation lag, per-VM micro-beats, sticky asymmetric Linux **`vRAM`**, **`vCPU`**, **`vGPU`**, write-driven **`vDisk`** (true Read/Write split + organic `Housekeeping` compaction), and **`vNIC`** traffic — surfaced live via Offer **Workload Behavior** signatures, a 4-row **Hardware Fit Scorecard**, **Client Demand vs. Your Delivery** metered billing attribution, and **Craftsmanship Renewals (`+4%–+8%` Loyalty Premiums vs. `-10%` discounts & `< 60%` Client Churn)**.
  - **High-Stakes Batch Campaigns:** WAN-calibrated deadlines with full pre-accept ETA breakdown, sustained `95–100%` thermal heat soak, `20%` SAN checkpoints vs. `STRICT NO-INT` rules, and `+12%` Express early-completion bonuses.
- **`MSR-VE` Clusters, Site-Wide VLANs, 3-Node Quorum HA & Multi-Site WAN Tunnels:**
  - Configure **`MSR-VE` Clusters** (`Production` vs. `R&D Lab` roles) with starter policies (`2:1 Balanced`, `1:1 Thick`) and expandable Advanced Policies: CPU overcommit (`1:1`–`6:1`), **Balanced / Consolidated / Latency-Aware Auto-DRS**, per-host **Role Affinity** (`Any`, `Control & Latency`, `Data & DB`, `Compute & Batch`), strict single-host RAM/VRAM bin-packing, and **SAN Thin Provisioning (`1:1 Thick` – `3:1 Thin`)** with `SAN HIGH` alerts and `SAN FULL` exhaustion penalties.
  - **Site-Wide VLANs, Auto-Numbered Networks (`NET-01`…) & Non-Destructive Bridge Hold:** Every Data Cable network gets a persistent auto-ID (`NET-01`, `NET-02`, …) with safe cosmetic renaming and `WIRE #` IDs; touching two established networks enters a lossless **Bridged Network Hold** (snip wire to recover 100%, or commit via the explicit **`Merge Networks...`** modal). Configure up to `16` Site-wide 802.1Q VLANs shared across all clusters on a site with routing mode (`PublicWan`, `FirewallPin`, `AirGapEnclave`, `InternalSanOnly`), tenancy isolation (`SharedMultiTenant` vs. `SingleClientIsolated`), real site-wide **WAN QoS bandwidth shaping**, a live **Stacked Site WAN Pipe by VLAN** visualizer, and instant same-cluster **VLAN re-tagging** (zero SAN copy).
  - **3-Node Quorum HA & Maintenance Mode:** Automatic `AutoQuorum` failover on 3+ host clusters, Graceful **Host Maintenance Mode** (`Active` / `Draining` / `InMaintenance` with amber chassis LEDs), and live-pull warnings/penalties against reckless Wrench/Screwdriver pulls.
  - **5-Layer Enterprise Networking & Security Fabric (`MSR-VE -> Network & SDN`):** Full interactive 5-stage pipeline (**`Satellite Dishes -> WAN Edge Routers -> Firewalls -> Core Switches -> Access Switches`**) with zero manual 3D patch-cabling:
    - **Layer 5 (`1U Access Switches`):** Auto-plugs `1U`/`2U` Compute & Storage servers with same-rack priority (`0` Core load for local SAN traffic), EoR fallback, optional **Switch Pinning (`APIN|`)**, and **Dual-Homed 2-Port HA (`ADHA|`)** across distinct racks/power feeds.
    - **Layer 4 (`2U Core Switches`):** Small wings (`<= 1` Access + `<= 1` FW) and `1U Starter Network Chassis` sites run in **Starter Direct-Link Bypass** (`0` Core Switches needed); multi-switch & Blade halls scale horizontally through Active/Active Dual-Spine Cores (`160 Gbps – 3.2 Tbps` backplane) with smooth `> 75%` congestion latency.
    - **Layer 3 (`1U Firewall Appliances` & `Firewall / Crypto T1–T4`):** Deep-packet inspection throughput (`4G / 15G / 50G / 160G`) with `1.40×–1.10×` crypto overhead, **Shared HA Pairs** (hosting Wireless Laptops & Multi-Site Tunnels), and **`Dedicated 1:1 Enclave`** mode (bound to Black-Box Defense, T3–T4 Financial Trading, and Dedicated Group contracts — letting you enforce **Per-Enclave Black-Box L2 Air-Gap** with `PIN ON + Wireless OFF` without disabling Shared Wireless Laptop roaming!).
    - **Layer 2 (`1U WAN Edge Routers`):** Per-tier cumulative WAN card vs. Satellite Dish waterfall matching (stopping low-tier cards from padding T4 latency while allowing graceful down-tier fallback) plus mirrored `LogicStack` satellite ephemeris.
  - **Encrypted Multi-Site WAN Tunnels:** Link separate Data Cable datacenter wings via Shared Firewall `Network ID + PIN` (`L1↔L1` and `L2↔L2` hardening with automatic `AuthEpoch` revocation) and live-migrate workloads across sites.
  - **Multi-Planet Vanilla Satellite Dish WAN Uplinks, Celestial Scanner AR & IC10 Tracking (`Satellite Uplinks`):** Wire native Stationeers **Small / Medium / Large Satellite Dishes** outdoors onto your Data Cable (`Small 5G/10G LEO @ 200 W`, `Medium 25G/50G LEO @ 1.5 kW`, `Large 100G deep trunk @ 4 kW`) with realistic storm fade, Option A transponder lock hysteresis, and subtle sunlit night-sky glints. Orbits adapt physically to each world (**Mars** fixed `GEO-ALPHA` + 20m `IGSO` figure-8; **Moon / Europa / Mimas** fixed parent-planet `L1/L4/L5` Lagrange anchors; **Vulcan & Venus** moving day/night `L1/L2/L4/L5` Lagrange relays above `8°`/`18°` masks), paired with a keyhole-safe 2-plane `Walker(8/2/1)` T4 LEO constellation (`2 ms`, `2×` close-range LEO BW). Features a **Cold-Start 4 s TLE Almanac handshake** (public GEO / Lagrange anchors are always known; locking any relay caches IGSO & Walker LEO telemetry for **7 full in-game days**), a freely-resizable pop-out **Polar Sky Radar**, native **Celestial Scanner (`SPUCelestialScanner`) Sensor Lenses** AR sky reticles & live pass-arc overlays, per-dish `IC10 Yaw` offsets, and native F1 Stationpedia **`LogicStack`** (`get` + `ext`) rack memory.
- **12 Official Factions, 200 XML Contracts, Rolling Tender Board & World Difficulty:**
  - **200 XML-Driven Contracts across all 12 Official Stationeers Factions:** Serve **ODA**, **Xigo**, **Hiiragi**, **Sinotai**, **ExMin**, **Recurso Espaciais**, **Agrizero**, **Asura Biomedia**, **TK Systems**, **CHAC**, **GeFabrik**, and **Norsec** across **`164` commercial contracts** (including **24 Stationeers-humor satire tenders**) and **`36` sequential 3-stage Faction Story Arc chapters** spanning 8 specialties, **4 Contract Sizes** (`Low`, `Medium`, `High`, plus exclusive multi-rack **Dedicated Group** private-cloud leases) with **hardware-footprint anchored pricing**, a **Solar-System Calendar** (`20`-min Contract Days with weekly & `28`-day monthly load waves), and a `12`-event **Global Market (`0.80×–1.22×`)** with additive Reputation **Standing Yield (`1.00×–1.12×`, `+3%` w/ T4 FW, capped at `1.50×`)**.
  - **Organic Rolling Tender Board & Strict Dual-Gate `T1–T4` Progression:** Replaces refresh-button cheese with `14–18` live tenders on staggered `20–55 min` bidding windows (`NEW` / `EXPIRING` / `OPEN` countdowns; manual reroll is Creative-only). Unlocking `T2`, `T3`, and `T4` contracts requires **both** Hardware R&D (`>= 1` unlocked HW node of that tier) **and** Commercial Standing (`Path Rank N` or completed contracts + total XP), tracked live via an **`ACCESS T1..T4`** badge & checklist.
  - **Custom Player & Workshop XML Contract Packs:** Drop `SchemaVersion="1"` XML packs into `BepInEx/config/ModularServerRack/Contracts/` (auto-scaffolded with a template on first launch) or sibling Workshop mods (`<Mod>/ModularServerRackContracts/*.xml`) and hot-reload live via **`Reload XML Packs`** — see [docs/CUSTOM_CONTRACTS.md](docs/CUSTOM_CONTRACTS.md).
  - **Sign at Your Own Risk Onboarding & Fixed-Term Leases:** Clicking **`Onboard Client...`** opens a centered 3-step modal with blank Target Cluster/VLAN/Host pickers, an inline **`+ New VLAN`** designer, neutral side-by-side raw telemetry, and opt-in **`Auto-Fill (DRS)`**. Fixed-term `3–50 Day` leases lock market rates at signing with `+3%` clean-statement dividends, `+8%` maturity bonuses, zero-downtime renewals, Hybrid Metered SLA billing (`20% Reserved + 80% Live Usage`), and Stationeers-paced SLA breach windows (`9–16 min` with instant `0 Cr/hr` pause, live `Breach ~Xm Ys` ETAs, and `+30%/min` recovery).
- **Living R&D Labs & 4-Track, 19-Node Tech Tree:**
  - Dedicate clusters to **`R&D Lab`** fleets (`<= 96` coupled pod VMs/project) that scale out across racks with a strict Zero-Rob **`Lab WAN Cap`** (`10%–75%`), **free `Standard (1.0×)`** research with optional **Grant Boosters** (`Funded 1.30×` / `Accelerated 1.65×`), and `>= 75%` low-delay **Clean Certification** bonuses.
  - Progress horizontally across **4 tracks (19 nodes)** — **Silicon**, **Chassis & Blades**, **SAN & Carrier Fabric**, and **MSR-VE Firmware** (`Auto-DRS`, `SAN Deduplication`, `ZFS Snapshots & Async Replication`, `Low-Jitter Kernel + 2nd Lab Slot`, `Multi-Host HA Storage RF=2/3`, `Optical Tunnel Compression`) — plus an interactive preview of the **4 upcoming Post-T4 Endgame Specialization Paths** right inside the Research tab.
- **Control Room, Internal Datacenter Handbook, 3-Card Multi-Screen Wallboards, Monitoring & Floor Diagnostics:**
  - Streamlined **7-tab modular ImGui Datacenter Console** built on a unified solid-opaque **UI Kit (`MsrImGuiKit`)** with **native baked multi-size fonts (`RobotoMono-Regular/Bold`)**, smooth rounded pills, **Connected Folder Main Tabs**, a searchable 2-pane **Internal Datacenter Handbook** (24 IT & gameplay concept guides opened from the top-bar `?` button or contextual `[?]` help buttons across the Console), visual **Trading Route Commissioning** & **4-Track Research** progression trees, centered Storage modals (`Create OpenZFS Pool`, `VDEV Topology`, `ZFS Replication`), a unified **2-pane Host & Single-VM Live Migration Workbench**, clock-tier-aware **Auto-DRS**, global always-on-top popout Z-order, and **zero floating cursor tooltips** (replaced by a fixed Bottom Hint Bar, fixed chart scrub headers, and docked Host/VM inspector strips): MSR-VE-first **`Overview`**, **`Hardware`**, **`MSR-VE`**, **`Monitoring`**, **`Contracts`**, **`Trading`** (`Supply Catalog & Dispatch` + `Route Commissioning`), and **`Research`** (`4`-Track Tech Tree + Federated R&D Lab Clusters).
  - **3-Motherboard Multi-Screen Wallboard Suite:** Mount **Rack Control Motherboard** (Orange · NOC Command & Alerts), **Datacenter Monitoring Motherboard** (Cyan · Live Utilization Bars & Thermal Watchlist), and **Operations & R&D Motherboard** (Violet · Economy, Active R&D Labs & Contract Urgency) side-by-side in Desktop Computers or handheld **Laptops** (direct crash-cart tap or 35 m wireless Firewall access with PIN privacy overlays & tab-targeted Console launch), alongside blinking **UID Locate** beacons and the **Server Diagnostic Tablet Cartridge** (`4.5 s` aim-to-inspect hold across Racks, Servers, individual `4U` Blades `B1–B8`, Storage, and Network units).

---

## Required Mods

1. **BepInEx 5 + StationeersLaunchPad** — Required to load the mod DLL and register items/recipes in the Electronics Printer.
2. **LibConstructReloaded** — [Workshop ID `3751750326`](https://steamcommunity.com/sharedfiles/filedetails/?id=3751750326) (required for modular rack rail & workbench mounting).

---

## Removing From a Save

To cleanly remove **Modular Server Rack** from an existing save without XML deserialization errors:

1. Load your save with the mod enabled, press **F3**, and run **`msr_uninstall`** to scan for any remaining mod hardware, hidden slotted items, or active simulation state.
2. Run **`msr_uninstall confirm`** to delete all mod objects cleanly, release active MSR freight shuttles, and wipe simulation state.
3. **Save** your game (`MsrWorldSimSaveData` is omitted automatically once `0` mod objects exist), exit to the main menu, and disable the mod.

---

## World Difficulty Scaling & Mod Configuration

Modular Server Rack automatically detects your save's native **Stationeers World Difficulty** (`Creative` / `Easy` / `Normal` / `Stationeer`, displayed in the Console footer pill) and scales progression smoothly — stacking cleanly with any custom multipliers you set in **StationeersLaunchPad Mod Config** (or `BepInEx/config/com.modularserverrack.cfg`) without restarting:

| Stationeers Difficulty | R&D Speed | Payouts | Batch / Trial Time | SLA Decay | Rep XP | Orbital Freight | SSD Wear |
| --- | --- | --- | --- | --- | --- | --- | --- |
| **Creative** | `10.0×` | `5.0×` | `0.20×` | `0.25×` | `5.0×` | `0.25×` *(+ all T1–T4 & manual reroll)* | `0.0×` *(Off; optional `1.0×` override)* |
| **Easy** | `1.75×` | `1.60×` | `0.75×` | `0.65×` | `1.50×` | `0.75×` | `0.5×` |
| **Normal** | `1.00×` | `1.00×` | `1.00×` | `1.00×` | `1.00×` | `1.00×` *(baseline)* | `1.0×` |
| **Stationeer** | `0.67×` (`1.5×` time) | `0.75×` | `1.45×` | `1.35×` | `0.75×` | `1.25×` | `1.5×` |

### Live Mod Config Sliders (`BepInEx/config/com.modularserverrack.cfg`)

| Section | Setting | Range / Default | Description |
| --- | --- | --- | --- |
| `Simulation` | `ResearchSpeedMultiplier` | `0.1` – `100.0` (`1.0`) | Scales R&D transfer, RP compute, and Orbital Lab verification rates |
| `Simulation` | `ContractPayoutMultiplier` | `0.1` – `50.0` (`1.0`) | Scales Contract Credit rewards live |
| `Simulation` | `DiskWearMode` | `Off` / `Realistic` / `Harsh` (`Realistic`) | Controls Enterprise SSD SMART write-endurance wear (`Harsh` = `2.5×`, live adjustable) |
| `Simulation` | `AllowDiskWearInCreative` | `true` / `false` (`false`) | Opt-in toggle allowing SSD SMART write wear in Creative worlds using `1.0×` Normal base scaling for playtesting (live adjustable) |
| `Simulation` | `SatelliteDishMode` | `Off` / `MonitorOnly` / `Enforced` (`Enforced`) | Controls vanilla Stationeers Satellite Dish WAN uplink enforcement (`MonitorOnly` previews dishes/radar/sky beacons without capping WAN; pre-dish saves preserve active contracts via Legacy Grace; live adjustable) |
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
- `src/UnityKit/` — BepInEx plugin, Harmony patches, prefab factory, `Core/MsrAtmosCompat.cs`, modular `Simulation/Hypervisor/`, `Simulation/Trading/` & `Simulation/Contracts/` engines (`MSR-VE` clusters, Site-wide VLANs/tunnels/HA, Non-Destructive Bridge Hold/Merge, Living R&D Labs, Deterministic Orbital Freight & Route Commissioning, 200 XML Contracts / 12 Factions / 36 Story Arcs / Rolling Tender Board / Dual-Gate Tier Access / World Difficulty, compute physics, calendar & Global Market), 4-pillar spatial audio pool, `MsrPerfProfiler`, `MsrAudioDebugOverlay`, 3-Motherboard `MsrMonitorWallboardView`, `UI/Tablet/` diagnostic view, and 7-tab `UI/Console/` ImGui console
- `mod/` — Mod metadata (`About/About.xml`), built-in XML contract packs (`Contracts/factions.xml`, `story_arcs.xml`, `contracts.xml`), Electronics Printer recipes (`GameData/electronics.xml`), and localization (`GameData/Language/english.xml`)
- `tools/MeshPreview/` — Standalone mesh validator (57 meshes/GLBs), assembly fit & coplanar overlap checker, software renderer, and WAV preview generator
- `tools/SimBench/` — Standalone offline simulation stress benchmark & verification suite loading the real production XML catalogs (`169` Storage, Living Sim, Satellite/Orbital/LogicStack/TLE, 5-Layer Enterprise Fabric, Economy Audit & Wire Codec assertions, `~0.30 ms/tick` & `0 B/tick` GC at 150 racks / 1,505 VMs)
- `tools/UiPreview/` — Standalone offline Dear ImGui Datacenter Console simulator & multi-resolution screenshot capture runner
- `docs/` — Architecture & hardware specifications ([HARDWARE_AND_HOSTING_SPEC.md](docs/HARDWARE_AND_HOSTING_SPEC.md)), [Custom XML Contracts Guide](docs/CUSTOM_CONTRACTS.md), and [planned feature roadmap](docs/ROADMAP.md)

---

## License

Licensed under the [MIT License](LICENSE).
