# Modular Server Rack — Master Feature Roadmap & Vision

> **Note:** This is the consolidated, living roadmap for **Modular Server Rack** (`v0.10.0` Early Alpha). Items are grouped into logical milestones rather than fixed dates — order, balance, and details may evolve based on development and community feedback.

> **`v0.10.0` Headline Release — OpenZFS Storage Pools, Host-Level HA & ZFS Replication, Living Datacenter Simulation Overhaul, Internal Datacenter Handbook, Economy Rebalance & `msr_uninstall`:**
> - **OpenZFS Storage Pools (`zpools`), 2U VDEVs & Host-Level Redundancy:** Full cluster OpenZFS pools (`RAIDZ1`, `RAIDZ2`, `Mirrors`, `Stripe` VDEVs with `80%` CoW metaslab ceilings, timed VDEV init, standby Hot Spares with `0.5 s`/`8.0 s` promotion & `2 Hz` cyan online resilvering, 3-bin Silicon Lottery SMART TBW endurance, overhauled Storage Console & `Create`/`Topology`/`Replication` modals, and Severe Storage Data-Loss Breach enforcement), **Stage 2 ZFS Snapshots & Async Replication** (`zfs send -i | zfs recv`, `30/60/120 s` RPO, `~4 s` Failover & LAN Restore), and **Stage 3 Multi-Host HA Storage (`RF=2`/`RF=3`)** across Rack & `PWR-A/B/C` fault domains with `0.0 s` blackout survival (`19`-node Tech Tree).
> - **Living Datacenter & OpenZFS Simulation Overhaul (Stages A & B) + Economy Rebalance:** Unified 9-phase semi-Markov `MsrWorkloadDirector` replacing disconnected `Sin(t)` oscillators, true Read/Write + byte-conserving TXG storage physics, right-sized ZVOL stripes + organic free-space write allocation + calm 30 s EWMA DRS, SAN/HA-LAN `iowait` backpressure, Demand-vs-Delivery billing attribution, Offer Workload Signatures, 4-row Hardware Fit Scorecard, Craftsmanship Loyalty Renewals (`+4%–+8%`) vs. Client Churn, and hardware-footprint anchored contract pricing with an additive `1.50×` rate cap (`145` real-XML `SimBench` assertions at `0 B/tick` GC).
> - **23-Topic Internal Datacenter Handbook & Clean Save Removal (`msr_uninstall`):** Searchable in-console Handbook accessible via top-bar `?` and contextual `[?]` buttons across the UI, plus the `msr_uninstall` / `msr_uninstall confirm` F3 console command with automatic `MsrWorldSimSaveData` omission on clean saves.
>
> **Previous `v0.9.0` Milestone — Major 3D & CPU Performance Overhaul, Trading Hangar Control, Guided Cluster Setup, Physical Rack Ordering & Metallic Spray Paints:**
> - **3D Rendering, Shadows & CPU Performance Overhaul:** Occupancy-matched GPU-instanced `ShadowsOnly` rack/workbench proxies (`~99.3%` fewer MSR shadow triangles), 3 shared GPU-instanced scalar-PBR palette buckets, 1-submesh 16-state `DynamicLeds` atlas (`-65%` LED submeshes), centralized distance-culled `MsrNameplateManager`, dirty-tracked capacity & zero-scan atmospheric tick caching (`-45%` atmo CPU), cached lightweight 3D wallboards, and an in-game `F8` 5-second 3D benchmark HUD.
> - **Trading Hangar Control & IC10 Automation:** Per-pad Hangar Control with `HoldingOrbit` / `AwaitingDeparture` clearance gates, vacuum-dispatch breathable hangar waiting, and native `LandingPadCenter.Mode` / `Activate = 1` IC10 integration.
> - **Cluster Policies, Guided Create Wizard, Auto-Name, Rack Ordering & Paint Polish:** Streamlined `Policies` sub-tab, 3-step `Create New Cluster` wizard, GPU-aware `Auto-Name` modal, drag-and-drop physical Rack Ordering (`RORD|`), `By Rack` node grouping, subtle hardware paint accents + UI-only cluster color swatches, full Stationeers Metallic Spray Paint support + in-place blade painting, Creative SSD wear override (`AllowDiskWearInCreative`), and rock-solid bridge-merge persistence.
>
> **Previous `v0.8.0` Milestone — Enterprise SSD SMART Disk Wear, Unified Console UI Overhaul, VM Migration Workbench & Clock-Tier Auto-DRS:**
> - **Enterprise SSD Disk Wear (`MsrDiskWearService`):** Write-only SMART TBW endurance (`T1 20 TBW` → `T4 5,000 TBW`) with staggered per-drive variance, thermal wear stress (`45–75°C`), native `Stackable` healthy-merge / unstackable warn & failed recycling, dual Amber/Red 3D SSD bezel pilot lamps, 8-bay SMART schematic, Triage/Storage/Overview/Wallboard/Tablet integration, and live `DiskWearMode` Mod Config + World Difficulty scaling.
> - **Console UI Kit, Native Baked Fonts & Visual Progression Trees:** Solid-opaque console & popups, 5 native-pixel baked `RobotoMono` fonts, smooth pill tessellation, `28 px` Connected Folder Tabs, 3-track Trading Route Progression Tree, refreshed 4-column Research Tech Tree & Lab Inspector, and a unified 2-pane Host & Single-VM Live Migration Workbench.
> - **Clock-Tier-Aware Auto-DRS & Mixed-Tier Placement:** Hard clock-tier guard prevents Auto-DRS from downgrading VMs onto slower silicon while naturally evicting lower-tier noisy neighbors and right-sizing mixed-tier clusters.
>
> **Previous `v0.7.0` Milestone — Deterministic Orbital Freight (`Trading`), 12-Faction Story Contracts & World Difficulty:**
> - **Deterministic Orbital Freight & Route Commissioning (`Trading` Tab):** Zero-RNG faction logistics replacing alien satellite-scan trading — earn 8 Trade Clearances across 7 official Stationeers Factions via Production Qualification Trials (no pad needed upfront), then dispatch real automated 3D Cargo Shuttles with orbital transfer burns, single-unit manifests, Vending/Refrigerated Vending stack-packing, Breathable Hangar enforcement, and direct Pad Gas Pipe delivery.
> - **12 Official Factions, 200 XML Contracts, 36 Story Arcs, Rolling Tender Board & Strict Dual-Gate `T1–T4`:** Full XML-driven catalog (including 24 Stationeers-humor contracts and custom player/Workshop `SchemaVersion="1"` packs), organic timed tender flow (no refresh cheese), and native Stationeers **Creative / Easy / Normal / Stationeer** world difficulty scaling.
> - **3-Motherboard NOC Wallboard Suite, `NET-XX` Bridge Hold & `3.0 s` PSU Hold-Up:** Multi-screen control rooms, lossless bridged-network recovery/merge, and cable-edit power-blip immunity.

---

## 1. Onboarding, Monitoring & Console Flow Refactor *(Completed)*

Keep 100% of the mod's deep datacenter engineering while making minute-one setup clear and large multi-rack troubleshooting fast.

### First-Boot Onboarding & Progressive Disclosure
- [x] **Live 5-Step Commissioning Checklist (`Overview`):** Shown until the player finishes their first working datacenter (or clicks `Dismiss Guide`), auto-ticking live as physical hardware comes online:
  1. Place & wire a 12U Server Rack inside a sealed, pressurized room (`>= 20 kPa`)
  2. Assemble a 1U or 2U Compute Server on the Workbench (`CPU + RAM`) and rack it
  3. Mount a 2U Storage Server (`SSD`) and 1U Network Chassis (`LAN + WAN`)
  4. Create your first Hypervisor Cluster / Group & assign servers *(with a 1-click **"Auto-Create Starter Cluster"** shortcut)*
  5. Accept your first Tier 1 Contract (or enable R&D)
- [x] **Neutral Client RFP Board & "Sign at Your Own Risk" Onboarding:** **Available Offers** presents clean, ungraded Client RFPs while clicking **`Onboard Client...`** launches a centered 3-step modal (`MsrContractDeployPopup`) with blank Cluster/VLAN/Host pickers, an inline **`+ New VLAN`** designer, neutral side-by-side telemetry, opt-in **`Auto-Fill (DRS)`**, and structural-only admission — letting operators plan and own their engineering decisions without handholding spoilers.
- [x] **Zero Floating Tooltips & Popout Workflows:** Replaced floating cursor tooltips across the Console with a docked Bottom Hint Bar, fixed chart scrub headers, docked Host/VM inspector strips, and centered **Hardware & Pools** / **Contract Onboarding** popouts.
- [x] **Progressive Disclosure & 4-Stage Ladder:** Hide endgame tabs (`Platforms`) and advanced policy knobs until earned so progression flows naturally: **Closet Setup** (`1` rack) → **Pressurized Server Room** (cooling loop, Firewall + PIN, T2 R&D) → **Enterprise Datacenter** (multi-rack HA, VLANs, Global Market, T3–T4) → **Frontier Megaproject** (`4U` Blade halls & self-hosted Endgame Platforms).

### Streamlined Console Tab Flow (`7` Core Tabs + `1` Endgame Unlock)
Organized left-to-right across operational stages (`Overview → Physical → Virtual → Health → Business → Logistics → Tech`) plus `1` hidden endgame tab (`Platforms`):

| # | Tab | Replaces / Absorbs | Role |
|---|---|---|---|
| **1** | **`Overview`** | *(Redesigned)* | First-Boot Commissioning Checklist, global KPIs, live **`MSR-VE`** cluster cards, active alerts banner (incl. Bridged Net & Stalled Shuttles), Credit Card cashout, and 60s telemetry + contracts/R&D pulse. |
| **2** | **`Hardware`** | `Racks & Servers` | **Physical Steel:** 12U Rack Elevation (`1U`/`2U`/`4U` Blades), schematics, rack temp/pressure/power, **Locate** beacons, batch Hardware Assign popout, and Maintenance Mode. |
| **3** | **`MSR-VE`** | `Groups` + `Security` | **Virtual Infrastructure & SDN:** Left Explorer Tree (`Datacenter → Site → Network & SDN / Hardware & Pools / Clusters → Nodes / Storage / Workloads`) + unified Site **`Network & SDN`** hub (auto-numbered `NET-XX` naming, Non-Destructive Bridge Hold & Merge modal, LAN fabric, stacked WAN pipe, Site-wide VLANs, Firewall Security & Multi-Site Tunnels). |
| **4** | **`Monitoring`** | `Workloads` + Telemetry | **Live Health & Triage:** `Health & Triage` *(Active Bottlenecks Feed incl. VLAN/Security compliance + Host Heatmap Grid)* · `All VMs` *(virtualized table with Delay/Clock-Cap filters)* · `Telemetry` *(graphs & popouts)*. |
| **5** | **`Contracts`** | `Contracts` + Global Market | **External Business:** `Active` *(Fixed-Term SLAs with breach ETAs, Renewals, instant VLAN Re-Tag, High-Stakes Batch, Story Arcs, Qualification Trials, Change Orders)* · `Tender Board` *(Organic Rolling Tenders + Strict Dual-Gate `T1–T4` Access + Onboarding Popout)* · `Market & Factions` *(12 Official Factions, Global Market curves, Standing Yield, XML Pack Reload, History)*. |
| **6** | **`Trading`** | *(Deterministic Freight)* | **Orbital Logistics & Trade Clearances:** `Supply Catalog & Dispatch` *(zero-RNG single-unit Faction catalogs, centered Freight Order popup, wired Landing Pad/Hangar/Vending/Gas diagnostics & live automated 3D shuttle tracking)* · `Route Commissioning` *(8 lore-driven Qualification Trials runnable before building any pad)*. |
| **7** | **`Research`** | *(Living Labs)* | **`Tech Tree`** *(4-track, 19-node visual graph with Seed Grants, Clean Certification, Firmware ROI incl. ZFS Replication & Multi-Host HA Storage, and Post-T4 Endgame Specialization previews)* · **`R&D Lab Clusters`** *(dedicated `Production` vs `R&D Lab` role isolation & Zero-Rob Lab WAN Cap)*. |
| **8** | **`Platforms`** *(T4+ Unlock)* | *(Endgame Unlock)* | **Self-Hosted Endgame Ventures:** Operate your own late-game platforms across 4 specialized paths. |

### Live Telemetry & Health Triage *(Completed — Endgame AI Curves in Milestone G)*
- [x] **Power & Thermal Graphs:** Live per-component kW draw and peak rack chassis temperature (with 60°C throttle threshold) in Overview and the detachable Telemetry Monitor *(ambient room temp curve planned)*.
- [x] **Resource Utilization Graphs:** Live multi-series CPU MHz %, ECC RAM %, GPU %, and SAN usage % rolling plots *(plus live SAN I/O throughput curve; per-cluster filter planned)*.
- [x] **Multi-Window Workflow:** Detachable resizable **Telemetry Monitor** and **Perf Diagnostics** popouts alongside the Console.
- [x] **Network & Economy Graphs:** WAN/LAN transfer speed plot, plotted SLA `Cr/hr` revenue & Min SLA Health chart, and Global Market Index vs. Locked Portfolio curves *(endgame AI training loss / demand curves planned in Milestone G)*.
- [x] **Health Triage & Virtualized All-VMs View:** Severity-sorted **Active Bottlenecks Feed** (1-click jump to Host/VM + 3D Locate), color-coded **Host Heatmap Grid** (`Temp · Load · Delay ms`), and an `ImGuiListClipper` virtualized **All VMs** table staying silky smooth at `1,500+` VMs.

---

## 2. Unified Compute Physics, Workload Latency & High-Stakes Batch Jobs *(Completed)*

Make `GHz`, `Cores`, `RAM`, `GPU`, `SAN I/O`, and overcommit mean something concrete operationally — not just green admission checkmarks.

### Unified CPU & GPU Model (GPU Reworked to Cores + VRAM)
- [x] **Strict `1:1` Memory:** Both **ECC RAM** and **GPU VRAM** remain strict `1:1` physical ceilings (exceeding them prevents boot / causes OOM).
- [x] **Shareable Compute (`CPU Cores` & `GPU Cores`) with Real Contention:**
  - Rework GPUs from abstract `TFLOPS` into **GPU Cores × Clock + VRAM** matching the existing T1–T4 balance curve (clean automatic migration for existing saves):
    - **CPU T1–T4:** `8 @ 2.4 GHz` → `16 @ 3.0 GHz` → `32 @ 3.7 GHz` → `64 @ 4.4 GHz`
    - **GPU T1–T4:** `8 @ 1.5 GHz` (`12 GB VRAM`) → `16 @ 2.2 GHz` (`24 GB`) → `32 @ 3.0 GHz` (`48 GB`) → `64 @ 3.8 GHz` (`96 GB`)
  - Both CPU and GPU support time-slicing/overcommit and produce closed-form **Host Scheduling Delay (`HostCpuDelayMs` & `HostGpuDelayMs`)** once per host per `0.5 s` tick (plus **`GroupSanIoDelayMs`** for SAN contention), backed by persistent `O(1)` host bindings and per-VM **Host Pinning** so players can isolate noisy neighbors immediately.
- [x] **Per-VM Single-Core Clock Scaling & Ceiling (No Cheap T1 Spam on T4 Contracts):**
  - Anchor contract reference clocks to real tier silicon (`CPU: 2.4 / 3.0 / 3.7 / 4.4 GHz`; `GPU: 1.5 / 2.2 / 3.0 / 3.8 GHz`) and compute `coreSpeedRatio = (hostClock * PerformanceScale) / tierRefClock`:
    1. **Single-Thread Cycle Stretch (`1 / coreSpeedRatio`):** Running a T4 Financial Trading VM (`4.4 GHz` target) on a T1 host (`2.4 GHz`) stretches every task cycle by **`1.83×`**, adding immediate `ClockOverrunDelayMs` to response time even at `36%` duty.
    2. **Stretched Core Occupancy & Physical Ceiling Clip:** Effective core busyness stretches by `1 / coreSpeedRatio` and hard-caps at the VM's allocated cores (`VmMaxPhysicalCpuMhz = vm.CpuCores * host.AvgCpuClockGhz * 1000 * PerformanceScale`, and GPU equivalent), clipping heavier workloads (`60%+` duty) into immediate `Clock bottleneck` SLA degradation or missed Batch deadlines — making T1 → T4 silicon upgrades genuinely essential.

### Workload-Specific Sensitivity to Host Scheduling Delay (`ms`)
Replace one-size-fits-all contention with 4 distinct operational personalities so **which workloads share a host genuinely matters**:
1. **Latency-Critical *(Financial Trading, Defense C2, Telemetry/SCADA, Live Real-Time Inference)*:** Strict response-time budget (`< 12–15 ms` host delay + low WAN RTT). Sharing a host with a noisy neighbor or `100%`-soak Batch job spikes `p95` response time and erodes SLA immediately — rewarding dedicated/pinned hosts and high-GHz T3/T4 CPUs.
2. **Interactive / Burst *(Web, ERP, Colony Portals, Media)*:** Tolerates smart sharing (`2:1–3:1`, especially pairing `DAY` + `NIGHT` clients on one server) while peak response times stay healthy; high delay slows customer traffic and cuts metered revenue before SLA breaks.
3. **Throughput / Batch *(CAD Renders, Scientific Sims, AI Training)*:** Ignores `ms` scheduling jitter completely — cares only about sustained raw compute throughput before the deadline and thermal stability. Great capacity filler, dangerous noisy neighbor next to latency-critical apps.
4. **Storage / Archival *(Cold Storage, Media Vaults, Mirrors)*:** Tolerant of CPU delay, but sensitive to **SAN I/O Wait (`ms`)**, thin-provisioning `SAN FULL`, and dirty pulls.

### High-Stakes Batch / Compute Job Rework
Turn Batch Jobs from forgiving short timers into intense, genuinely failable engineering runs:
- [x] **Tight WAN-Calibrated Deadlines (`1.25×–1.40×` margin) + Transparent ETA:** Replace the huge `2.6× + 130 s` padding with `Deadline = (MinWanIngestSec + IdealComputeSec + MinWanUploadSec) * Margin`, displaying the full breakdown (`Ingest · Compute · Upload vs. Deadline`) on the Offer card before accepting, plus an **Express Delivery Bonus** (`+12%` Cr) for finishing with `>= 20%` time to spare.
- [x] **Sustained `95–100%` Thermal Heat Soak:** Batch workers hammer CPUs/GPUs continuously until complete — acting as true power & cooling stress tests where overheating slows runs past their deadlines.
- [x] **SAN Checkpoints & Crash Rollbacks:** Save progress checkpoints to SAN every `20–25%` (brief SAN I/O bursts). Power loss, thermal halt (`>= 85°C`), live pull, or SAN/LAN loss *(guarded by a `~2 s` save-load / power-blip debounce so world loads never false-trigger)* rolls progress back to the last checkpoint (burning deadline time). Strict/high-value runs can forbid interruptions completely (instant **Corrupted Run → Job Failed** on unguarded host drop).
- [x] **Chunkier Campaign Scale:** Expand Batch runs from quick 2–4 minute jobs into meaningful **10–20 min** (T1) through **40–120 min** (T3–T4) compute campaigns with larger WAN datasets and payouts.

---

## 3. `MSR-VE` — Hypervisor Clusters, VLANs, 3-Node HA & Maintenance Mode *(Completed)*

Evolve abstract "Server Groups" into **`MSR-VE`** *(Modular Server Rack Virtual Environment — default hostnames `msr-01`, `msr-02`, `msr-03`)* so configuring infrastructure and hosting clients feels authentically like running an enterprise hypervisor (while migrating existing saves cleanly onto a default `VLAN 1`).

### Explicit Hypervisor & VLAN Setup
- [x] **Configure `MSR-VE` Clusters:** Explicitly bind **Compute Hosts** (`1U`/`2U`/`4U` Blades), **Storage Pools (SAN)**, **Network Interfaces** (LAN, WAN, Firewall), and **VLANs / SDN Networks**.
- [x] **Site-Wide VLANs & Real WAN QoS Shaping (`Network & SDN`):** Every Site auto-creates **`VLAN 1 — Default`** (zero minute-one friction) and supports up to `16` Site-wide 802.1Q VLANs shared across all clusters on the site, exposing **3 tactical levers** + a live stacked WAN pipe visualizer:
  1. **Security / Routing Mode:** `Public WAN`, `Firewall PIN`, `Air-Gap Enclave`, or `Internal / SAN-Only`.
  2. **Tenancy Policy:** `Shared Multi-Tenant` vs. **`Single-Client Isolated`** (required by strict Enterprise/Defense clients; live violations trigger compliance faults & Monitoring triage, rescuable via instant same-cluster VLAN re-tagging).
  3. **Site-Wide WAN QoS Cap (`%`):** Enforced before site WAN saturation so capping bulk/batch VLANs (e.g., max `40%` WAN) actively protects priority SLA VLANs sharing the same WAN Uplinks.
- [x] **Bridged / Crossed Data Cable Diagnostics:** Surface explicit SDN routing & Firewall conflict diagnostics whenever separate Data Cable networks are bridged together (extending weakest-link air-gap enforcement).
- [x] **Firewall-to-Firewall Multi-Site Tunnels & Cross-Network Migration:**
  - Pair independent Stationeers Data Cable networks (e.g., separate Contracts, Black-Box, AI, Crypto, Archival, and Blade wings) into **one `MSR-VE` Console** via authorized Firewall `Network ID + PIN` tokens (reusing the existing token/epoch auth system — zero cable-bridge port trees or loops, while keeping each wing's IC10 logic bus, LAN, SAN, and Firewalls strictly isolated).
  - **Cross-Network Contract Migration:** Live-migrate contracts between linked networks over the encrypted WAN tunnel, throttled by `min(SourceFreeWAN, DestFreeWAN)` (pausing cleanly if either Firewall/WAN drops and updating the contract's target site cleanly on completion).
  - **Weakest-Link Black-Box Security (`L2 ↔ L2`):** Standard/PIN wings (`L1 ↔ L1`) tunnel and migrate freely; two **Hardened Black-Box L2** networks (`PIN ON + Wireless OFF` on both sides) can form a **Hardened L2 Tunnel** so players can effortlessly live-migrate Black-Box contracts to a bigger new vault, while pairing a Wireless-ON network with a Black-Box L2 vault stays blocked until Wireless is disabled.

### 3-Node Quorum HA & Live-Pull / Maintenance Mode Penalties
- [x] **3-Node Quorum & Built-In HA Failover:**
  - **`1` Host (Standalone `MSR-VE` Node):** Runs starter workloads with zero early-game friction; no automatic failover.
  - **`2` Hosts:** Unlocks zero-downtime manual **Live Migration** and evacuation.
  - **`3+` Hosts (HA Quorum Cluster):** Unlocks true **automatic HA Failover** — if a host overheats, loses power, gets pulled unexpectedly, or suffers hardware wear, the surviving quorum automatically restarts/migrates affected VMs onto healthy peers (and losing a host naturally pushes `1:1` clusters into `1.5:1` contention on the survivors!). Putting 3 Blades in one 12U rack survives a single-blade loss (`2/3` quorum holds) while losing the rack breaker drops all `3/3` — naturally rewarding multi-rack power/cooling separation.
- [x] **Graceful Maintenance Mode vs. Reckless Live-Pull Penalty:**
  - **Graceful Maintenance Mode:** On a `1`-host starter setup, cleanly shuts down VMs (**zero crash fine, zero data corruption**, just normal offline downtime while swapping CPU/RAM). On `2+` hosts, live-migrates all VMs off with **zero downtime**.
  - **Reckless Live-Pull / Unplanned Loss:** Ripping a live Compute Server or Blade out of a rack (or killing its breaker) without draining via Maintenance Mode triggers an **immediate heavy dirty-crash fine + Reputation hit + dirty-disk recovery** (or an unplanned failover blip on a `3+` node HA cluster with real N+1 headroom).
  - **Fair In-World Warnings & Zero False Positives:** Aiming a Wrench or Screwdriver at a host with active VMs shows a clear warning (`⚠ X LIVE VMs — Drain in Maintenance Mode first!`). Powered by authoritative hardware-removal hooks + the `~2 s` power/thermal debounce so save loads never false-trigger.

### Deliberate Provisioning, Manual → R&D Auto-DRS & Explorer UI
- [x] **Single Onboarding Matrix, Manual Placement & Direct Live VM Migration:** On contract accept, pick Target Cluster, Site VLAN (with inline `+ New VLAN`), and Compute Host assignments in one clean blank-start modal (`Auto-Fill (DRS)` optional once unlocked). Early T1–T2 play uses **Manual Host Placement** so players learn noisy-neighbor latency and `DAY`+`NIGHT` pairing hands-on, backed by visible 1-click **`PIN x`** unpin chips, per-VM **`Move`** controls, and a non-Maintenance **`Migrate VMs Off Host`** modal (`Auto-Migrate to Peers`, targeted peer migration, and `Unpin All on Host`).
- [x] **Early Tier 2 R&D `Auto-DRS` Unlock:** Research automated latency-aware `MSR-VE` DRS right around 3–4 hosts so 20+ rack datacenters stay fun to manage, while keeping optional per-VM **Host Pinning** permanently.
- [x] **`MSR-VE` Hierarchical Explorer Tree UI:** Left sidebar (`Datacenter → Site (Network) → Cluster → Nodes → VMs / Storage / VLANs`) with crisp single-line rows, `[Issues Only]` filter, and focused right-hand inspectors.

---

## 4. 12 Official Factions, 200 XML Contracts, Rolling Tender Board & World Difficulty *(Completed)*

Keep datacenter operations dynamic, lore-grounded, and engaging over long saves — no refresh-button cheese or "set and forget" infinite money loops.

- [x] **12 Official Stationeers Factions, 200 XML Contracts & 36 Story Arc Chapters:** Replace generic clients with all 12 official Stationeers Factions (`ODA`, `Xigo`, `Hiiragi`, `Sinotai`, `ExMin`, `Recurso Espaciais`, `Agrizero`, `Asura Biomedia`, `TK Systems`, `CHAC`, `GeFabrik`, `Norsec`) across `164` commercial contracts (including `24` Stationeers-humor satire tenders) and `36` sequential 3-stage Faction Story Arc chapters (`STORY|` persistence & MP sync). Powered by a forward-compatible `SchemaVersion="1"` XML pack loader supporting player packs in `BepInEx/config/ModularServerRack/Contracts/*.xml`, sibling Workshop packs (`<Mod>/ModularServerRackContracts/*.xml`), partial `Id` overrides, and live **`Reload XML Packs`**.
- [x] **Organic Rolling Tender Board & Strict Dual-Gate `T1–T4` Progression:** Replace manual Refresh-button rerolling with `14–18` live tenders on staggered `20–55 min` bidding windows (`NEW` / `EXPIRING` / `OPEN` countdowns, `TBRD|` persistence; manual reroll is Creative-only). Enforce Dual-Gate tier unlocks (`T2–T4` require **both** `>= 1` unlocked Hardware R&D node of that tier **and** Commercial Standing via Path Rank or completed contracts + total XP) surfaced via an **`ACCESS T1..T4`** pill and live checklist.
- [x] **Native Stationeers World Difficulty Scaling:** Automatically adapt R&D speed, payouts, Batch/Trial duration, SLA decay/recovery, Reputation XP, and Orbital Freight unit prices to the active save difficulty (`Creative` / `Easy` / `Normal` / `Stationeer`), stacking cleanly with Mod Config sliders.

- [x] **Multi-Scale Billing Cycles & Coupled Load:** Add an in-game **Day / Week / Month calendar** layering light weekly and monthly demand waves onto the existing diurnal `DAY` / `NIGHT` cycle, with corresponding Daily / Weekly / Monthly billing rhythms.
- [x] **Fixed-Term Only Contracts (No Unlimited — Capped at `50` Days):**
  - Remove open-ended Unlimited SLA contracts so players actively manage capacity, upgrades, and renewals.
  - Anchored to Stationeers' standard **20-minute Contract Day** (`1,200 s`), terms scale across tiers up to a **50-day cap** (`~16 hr 40 min` playtime):
    - **T1–T2 (Starter / Short):** `3–10 Days` (`1 – 3.3 hrs`)
    - **T2–T3 (Mid-Term):** `10–25 Days` (`3.3 – 8.3 hrs`)
    - **T3–T4 / Dedicated Leases (Flagship):** `25–50 Days` (`8.3 – 16.7 hrs`)
  - **Maturity & Renewal Loop:** Completing a term awards a **Term Completion Bonus + Reputation**. In the final `1–2 Days`, clients send a **Renewal Offer** re-priced to current market rates — 1-click **Renew** or **Let Expire** cleanly with zero penalty. **Dedicated Leases** (`25–50 Days`, Tier 2–4) bring their own embedded VM orchestrator inside the leased `MSR-VE` Cluster + dedicated Isolated VLAN (no manual per-VM clicking needed before Auto-DRS) and release the entire cluster cleanly on expiry.
  - **Early-Termination Penalty:** Breaking a fixed-term contract early incurs both a **financial penalty** and a **Reputation hit** scaled by remaining term.
- [x] **Global Market System & Strategic Rate Lock-In:**
  - **Reputation → Payout Yield:** Maintaining a stable, high-reputation provider standing boosts compute payout yield.
  - **Dynamic Solar-System Demand:** Per-path compute rates move along slow, deterministic daily market waves & persisted events (feeding into the existing `MarketRateMultiplier` billing pipeline).
  - **Term Rate Lock-In & Additive Cap:** Fixed-term contracts (priced from committed hardware footprint) lock in the Global Market rate (`0.80×–1.22×`) at signing — sign long `30–50 Day` deals during a **Market Boom (`~1.22×`)** to lock in high yield, or take short `3–7 Day` bridges during a **Slump (`~0.80×`)** and renew once demand recovers; Standing Yield (`1.00×–1.12×`, `+3%` w/ T4 FW) combines additively with a strict `1.50×` ceiling.

---

## 5. Physical Stationeers Engineering, Orbital Freight & Diagnostics *(In Progress)*

Ground every virtual feature in hands-on Stationeers tools, control-room screens, orbital shuttle logistics, and physical maintenance.

- [x] **Server Diagnostic Tablet Cartridge:** Walk up to any 12U Rack, Server, or individual 4U Blade and inspect its assigned Cluster, active VMs/Contracts/R&D, live CPU/RAM/GPU/SAN/Net utilization, wattage, temperature, host delay `ms`, and active faults right on your handheld Tablet without returning to a Console.
- [x] **3-Motherboard Multi-Screen NOC Wallboard Suite:** Mount **Rack Control Motherboard** (Orange · NOC Command & Alerts), **Datacenter Monitoring Motherboard** (Cyan · Utilization Bars & Thermal Watchlist), and **Operations & R&D Motherboard** (Violet · Economy, R&D Labs & Contract Urgency) side-by-side in Desktop Computers or handheld Laptops with staggered `0.75 s` refreshes and tab-targeted Console launch.
- [x] **Deterministic Orbital Freight & Route Commissioning (`Trading` Tab):** Connect your Datacenter directly to Stationeers' native Landing Pads (`3×3` / `5×5` / `6×6`), Automated 3D Cargo Shuttles (zero alien NPCs, realistic `45 s` / `75 s` / `110 s` orbital transit burn), Pressurized Breathable Hangars, Vending Machines / Refrigerated Vending, and Pad Gas Pipes — unlocked via 8 lore-driven Faction Qualification Trials (`Recurso Espaciais`, `ExMin`, `TK Systems & Xigo`, `Agrizero`, `Asura Biomedia`, `Sinotai`, `Norsec`) with single-unit pricing, auto stack-packing, and zero pre-smelted alloys.
- [x] **Cable-Merge Power Ride-Through & Lossless Bridged Network Hold:** Built-in `3.0 s` Rack PSU capacitor hold-up prevents false crashes on Stationeers grid-rebuild ticks, while touching two established Data Cable networks enters a non-destructive hold with an explicit `Merge Networks...` wizard.
- [x] **Physical Comms Dish & Multi-Planet Satellite Tracking *(Phase 1 Completed)*:** Connect WAN Uplink Modules to exterior/rooftop vanilla Stationeers **Satellite Dishes** (`Small / Medium / Large`) tracking real planet-adapted orbits (**Mars** fixed `GEO` + 20m `IGSO` figure-8; **Moon / Europa / Mimas** fixed `L1/L4/L5` Lagrange anchors; **Vulcan & Venus** moving day/night `L1/L2/L4/L5` Lagrange relays; plus keyhole-safe 2-plane `Walker(8/2/1)` T4 LEO on every world), with Option A transponder lock, Cold-Start 4 s TLE Almanac sync & 7-day cache (`SATL|`), sunlit night-sky glints, freely-resizable pop-out Polar Sky Radar, native 16-word packed `LogicStack` Internal Memory (`get` + `ext`, F1 Stationpedia), and a live `SatelliteDishMode` (`Off / MonitorOnly / Enforced`) Mod Config toggle with Legacy Grace for pre-dish saves.
- [x] **OpenZFS Storage Pools, VDEV Redundancy, Host-Level HA, ZFS Replication & Enterprise SSD Wear:** Full cluster **OpenZFS `zpools`** (`RAIDZ1`, `RAIDZ2`, `Mirrors`, `Stripe` VDEVs with `80%` CoW metaslab ceilings, timed VDEV init, standby Hot Spares, `2 Hz` cyan live-block resilvering, ZVOL datasets striped across up to `64` VDEVs, Storage DRS, `Migrate ZVOLs...` zpool migrations, VDEV `Evacuate & Attach`, and severe storage data-loss breach penalties), **Stage 2 ZFS Automated Snapshots & Async Replication** (point-in-time `zfs send -i | zfs recv` to a designated Replica `zpool` with `30/60/120 s` RPO, `~4 s` Failover to Replica, opt-in Auto-Failover & LAN Restore), **Stage 3 Multi-Host HA Storage (`RF=2` Mirror & `RF=3` Quorum)** with automatic Rack & Stationeers Power-Feed (`PWR-A`/`PWR-B`/`PWR-C`) fault domains, `0.0 s` host/rack blackout survival, East-West sync LAN bandwidth & auto self-healing, paired with write-only 3-bin Silicon Lottery **SMART TBW wear** (`T1 36 TBW` → `T4 5,000 TBW`, thermal scaling, red/amber 3D bay LEDs, live `DiskWearMode` / `AllowDiskWearInCreative` Mod Config controls, `msr_uninstall` clean save-removal F3 command, and the 23-topic Internal Datacenter Handbook).
- [x] **Living Simulation & OpenZFS Physics Overhaul (Stages A & B Completed):** Replaced independent `Sin(t)` oscillators across CPU/GPU/RAM/Disk/WAN with the unified pure-C# **9-phase `MsrWorkloadDirector`** (exact Markov stationary normalization, 24h diurnal & calendar phase-bias, tier propagation lag, sticky asymmetric Linux RAM, `iostat` micro-jitter, per-VM micro-beats), true Read vs. Write storage physics (uniting bandwidth, byte-conserving knee-safe dirty TXG flushes, write-driven ZVOL growth ↔ `Housekeeping` equilibrium, real SSD TBW wear, and replication deltas), right-sized ZVOL striping + organic free-space-weighted writes + calm 30 s EWMA DRS, Stage B **SAN/HA-LAN `iowait` compute backpressure**, **Demand-vs-Delivery** metered billing attribution, Offer Workload Signatures, 4-row **Hardware Fit Scorecard**, **Hardware-Footprint Anchored Contract Economy & Anti-Inflation Rebalance** (additive `1.50×` rate cap, scaled `High` 16–36 VMs & multi-rack Dedicated floors), and **Craftsmanship Loyalty Renewals (`+4%–+8%`, clamped `<= 1.32×`) vs. Client Churn (`< 60%`)** — verified across `145` real-XML `SimBench` assertions at `~0.28 ms/tick` & `0 B/tick` GC.
- [ ] **Living Simulation Stage C — `zpool scrub` & Emergent Ops Events *(Planned)*:** Scavenger-priority manual/scheduled `zpool scrub` (early Silicon Lottery reveal & latent read-error repair), rare positive risk-reward Client Flash Events (`+35%` bonus Cr/hr if SLA holds `>= 95%`), and Runaway Write/Log Storm incidents.
- [ ] **Compute & Network Hardware Wear:**
  - Extend wear beyond Enterprise SSDs to sustained-heat Compute/Network parts (hot-swap for Network/Blades, Workbench swap for internal Compute parts, always gated by the optional Mod Config wear toggle).

---

## 6. Endgame `Platforms` — 4 Self-Hosted Ventures & 8 Signature Devices

An ambitious post-Tier 4 endgame unlocked under Tab 8 **`Platforms`**, shifting from renting racks to clients into operating **your own solar-system services**. Each of the 4 paths demands a physically distinct datacenter wing and unlocks **2 signature Stationeers hardware devices**:

### 1. Frontier LLM Provider *(Specialized AI Accelerators + Full-Stack)*
- **Signature Devices:**
  - **`4U AI Tensor Server` + `AI Tensor Accelerator Cards`:** Extreme-density `8`-card compute node (`~2.5–3.5 kW` each) testing heavy-cable power delivery and cooling loops.
  - **`1U Optical Fabric Switch`:** Ultra-high-bandwidth east-west interconnect required for multi-rack LLM gradient synchronization.
- **6-Stage Pipeline:**
  1. **Data Collection *(WAN + SAN + CPU)*:** Run web scrapers & crawlers against off-world feeds (fast noisy feeds vs. slow high-quality scientific/technical archives).
  2. **Curation & Tokenization *(CPU + RAM + SAN I/O)*:** Deduplicate, filter, mix, and tokenize raw scrapes into clean training shards.
  3. **Pre-Training *(AI Accelerators + Optical LAN + Cooling + SAN Checkpoints)*:** Sustained near-100% power/heat runs with periodic SAN checkpoints and live Training Loss graphs.
  4. **Post-Training *(AI Accelerators + CPU Sandboxes)*:** Optional SFT & RL verification loops (mature models can generate synthetic data for future runs).
  5. **Evaluation & Publishing:** Benchmark into a Model Card, name your model, and publish it to the solar system.
  6. **Self-Hosted Production Stack *(Web/API + SAN Weights + Inference Accelerators)*:** Meet surging off-world user demand while competing rivals gradually erode older models' usage — driving you to train progressively bigger next-generation LLMs.

### 2. Crypto Coin Network *(Specialized Accelerator Power-to-Credits Furnace)*
- **Signature Devices:**
  - **`2U ASIC Hash-Miner` + Hot-Swap `ASIC Hash-Boards`:** Industrial bare-bones mining sleds (no CPU/RAM/SAN needed) with roaring blowers and near-100% continuous heat soak.
  - **`1U Smart IC10 PDU` *(Power Distribution Unit)*:** Mounts inside a `12U` Rack and exposes a live IC10 rack power-throttle pin (`0–100%`) so players can automate power-shedding across mining racks (or any wing) during solar eclipses or battery dips.
- **Core Loop:** Convert surplus base power and cooling efficiency directly into volatile market coin as network difficulty climbs — hold vs. sell on market spikes.

### 3. Petabyte Archival Vault *(Storage Driven — Extreme Density + Zero Data Loss)*
- **Signature Devices:**
  - **`4U 24-Bay JBOD Storage Array`:** Front-loading cold-storage chassis holding `24` hot-swap bays (`3×` a `2U Storage Server`) at minimal wattage per TB.
  - **`Optical Holo-Crystal Archival Cartridges`:** Huge capacity (`250–500 TB` each) and whisper-quiet ultra-low wattage, with slow random I/O (useless for live apps, unbeatable for petabyte archival vaults).
- **Core Loop:** Operate massive, ultra-reliable long-term preservation vaults with periodic scrub cycles, backup-pool redundancy overhead, and strict power/live-pull safety guarantees *(remains fully engaging even if optional Hardware Wear is disabled in Mod Config)*.

### 4. Hyperscale Blade Frontends *(CPU / RAM Driven — 4U Blade H2 Halls)*
- **Signature Devices:**
  - **`1U Hardware Load Balancer`:** Dedicated rack appliance distributing massive concurrent user traffic across `4U Blade` halls to keep `p95` response latency low under diurnal surges.
  - **`Blade M1` *(Enclosure Shared Cache Blade)*:** Slides directly into existing `4U Blade Enclosures` (`0 CPU`, pure high-speed ECC/cache appliance) — operates enclosure-wide to cut response latency and boost frontend concurrency across all sibling `Blade H2` nodes without breaking strict single-host VM bin-packing.
- **Core Loop:** Scale massive off-world web/commerce/colony platforms on dense `4U Blade H2` (`2C / 16R`) halls — grow active users through low `p95` latency and ride `DAY`/`NIGHT` surges without churn.

---

## 7. Phased Rollout & Performance Target

Core platform updates are designed to layer cleanly onto the existing `Simulation/Hypervisor/` and `UI/Console/` architectures without breaking existing saves — targeting **`~0.50–0.55 ms` per `0.5 s` tick with `0 B/tick` GC** at **150 racks / 1,500+ VMs** (verified via `tools/SimBench`, using closed-form `O(H)` host delay, `O(1)` pinned placement, event-driven HA failover, and `ImGuiListClipper` UI virtualization):

1. **Milestone A — Onboarding, Initial Plots & VM Table Virtualization *(Completed)*:** First-Boot Commissioning Checklist in `Overview`, plain-language *"What's Missing?"* Offer guidance, progressive disclosure foundations, WAN/LAN + SLA `Cr/hr` telemetry plots, and `ImGuiListClipper` virtualization on the existing VM table.
2. **Milestone B — Unified Compute Physics, `O(1)` Host Pinning & High-Stakes Batch *(Completed)*:** GPU `TFLOPS` → Cores × Clock + VRAM migration (`V4` save/net-sync), persistent `O(1)` host bindings + per-VM **Host Pinning** (for noisy-neighbor isolation), Per-VM Single-Core Clock Scaling & Ceiling, closed-form `O(H)` Host Scheduling Delay (`ms`), 4 Workload Archetypes, `~2 s` save-load/power debounce, and tight-deadline/checkpointed Batch Jobs.
3. **Milestone C — `Monitoring` Tab & Live Health Triage *(Completed)*:** Evolve `Workloads` → **`Monitoring`** built directly on live `Delay ms`, `Clock-Cap`, GPU Cores × Clock, and the 4 archetypes (Active Bottlenecks Feed with 1-click Locate, Host Heatmap Grid `Temp · Load · Delay ms`, and `Delay / Clock-Cap` filters on virtualized `All VMs`).
4. **Milestone D — `MSR-VE` Clusters, VLANs, Multi-Site Tunnels, 3-Node HA & Final `6`-Tab Layout *(Completed)*:** `ServerGroup` → `MsrVeCluster` migration (`VLAN 1`), Security/Tenancy/QoS VLANs, Bridged-Network diagnostics, Firewall-to-Firewall Multi-Site Tunnels & Cross-Network Migration (including Hardened `L2 ↔ L2` Black-Box migration), Graceful Maintenance Mode vs. Wrench/Screwdriver Live-Pull hooks, 3-Node Quorum HA failover, merging `Groups` + `Security` → **`MSR-VE`** (plus `Racks & Servers` → **`Hardware`**), Explorer Tree UI, Single Deployment Matrix, and Manual Early → Tier 2 R&D `Auto-DRS` (appended cleanly to research node IDs).
5. **Milestone E — Fixed-Term Contracts, Calendar Cycles & Global Market *(Completed)*:** Bind `3–50 Day` capped contracts and Dedicated Leases directly onto `MsrVeCluster` + `Single-Client Isolated` VLANs (activating the `ContractTermSeconds` seam, removing Unlimited terms), Renewals/Early-Break Penalties, Day/Week/Month calendar waves, Reputation yield, Global Market rate lock-in, **`Market & Rep`** sub-tab inside `Contracts`, and Global Market telemetry curves.
6. **Milestone E+ (`v0.6.0`) — Living R&D Labs, Site-Wide SDN & Sign-at-Your-Own-Risk Onboarding *(Completed)*:** Dedicated `Production` vs `R&D Lab` Cluster Roles (`V7` saves), 4-Track/17-Node Tech Tree with Permanent Firmware ROI (`Auto-DRS`, `SAN Deduplication`, `Low-Jitter Kernel + 2nd Lab`, `Optical Tunnel Compression`), Seed Grants & Clean Certification rebates, Zero-Rob Lab WAN Cap, Host Role Affinity & coupled pod scaling, Site-wide VLANs (`SVLAN|`) + unified **`MSR-VE -> Network & SDN`** hub with stacked WAN pipe, neutral Client RFPs + blank **Contract Onboarding Popout** with inline `+ New VLAN`, instant VLAN re-tagging, Stationeers-paced SLA recovery (`9–16 min` + breach ETAs), Overview & zero-tooltip Console polish, offline `tools/UiPreview`, and interactive Post-T4 Endgame Specialization previews in `Research`.
7. **Milestone F — Deterministic Orbital Freight, 12-Faction Story Contracts, OpenZFS + Host-Level HA Storage, Living Simulation Overhaul (Stages A & B), Multi-Planet Satellite Dish Uplinks, Internal Handbook, Control Room & Performance Overhaul *(In Progress — `v0.7.0`–`v0.10.0` Shipped)*:** Deterministic Orbital Freight & 7-Faction Route Commissioning (`Trading` tab + per-pad Hangar Control & IC10 clearance gates), 200 XML Contracts / 12 Official Factions / 36 Story Arcs / Rolling Tender Board / Strict Dual-Gate `T1–T4` / World Difficulty Scaling / Custom XML Packs, Server Diagnostic Tablet Cartridge, 3-Motherboard Multi-Screen Wallboard Suite, `3.0 s` Rack PSU Hold-Up, `NET-XX` identity + Non-Destructive Bridge Hold/Merge, **OpenZFS Storage Pools, Host-Level Storage Redundancy & Enterprise SSD SMART TBW Wear** (`RAIDZ1`/`RAIDZ2`/`Mirrors`/`Stripe` VDEVs, 3-bin Silicon Lottery endurance, standby Hot Spares, online live-block resilvering, right-sized ZVOL datasets up to `64` VDEVs, calm 30 s EWMA Storage DRS, `Migrate ZVOLs...`, VDEV `Evacuate & Attach`, Severe Storage Breach rules, Stage 2 **ZFS Snapshots & Async Replication** with point-in-time `zfs send -i`, `~4 s` Failover & LAN Restore, Stage 3 **Multi-Host HA `RF=2`/`RF=3`** with Rack & `PWR-A/B/C` fault domains + `0.0 s` blackout survival, `19`-node Tech Tree, `Create/Topology/Replication` modals, `msr_uninstall` clean save-removal F3 command & 24-topic searchable Internal Datacenter Handbook), **Living Datacenter & OpenZFS Simulation Overhaul (Stages A & B) & Hardware-Footprint Economy Rebalance** (`MsrWorkloadDirector` 9-phase semi-Markov engine, true Read/Write & TXG storage physics, organic free-space write allocation, SAN/HA-LAN `iowait` backpressure, Demand-vs-Delivery billing, Offer Workload Signatures, Hardware Fit Scorecard, hardware-footprint anchored pricing with additive `1.50×` cap & Craftsmanship Loyalty Renewals `+4%–+8%` vs. Client Churn), **Multi-Planet Satellite Dish WAN Uplinks** (vanilla `Small/Medium/Large` dishes, Mars GEO/IGSO, Moon/Vulcan/Venus Lagrange relays, keyhole-safe `Walker(8/2/1)` T4 LEO, Option A transponder lock, Cold-Start 4 s TLE sync & 7-day rolling cache, native 16-word `LogicStack` Internal Memory + F1 Stationpedia, resizable pop-out Polar Sky Radar, night-sky glints, verified across `153` real-XML `SimBench` assertions at `~0.30 ms/tick` & `0 B/tick` GC), unified solid-opaque UI Kit / native baked fonts / VM Migration Workbench / clock-tier Auto-DRS, Guided Cluster Setup / GPU-aware Auto-Name / Physical Rack Ordering / Metallic Spray Paints, and major 3D shadow/instancing + CPU simulation optimizations — plus upcoming Networking & Security Overhaul Phase 2, Stage C `zpool scrub` & Emergent Ops Events, RAM-over-LAN Live vMotion, and Compute/Network wear.
8. **Milestone G — Endgame `Platforms` *(Planned — Preview Live in Research Tab)*:** Unlock Tab 8 **`Platforms`** + the 4 self-hosted endgame ventures, their 8 signature Stationeers hardware devices, and AI Training Loss / inference demand telemetry curves.
