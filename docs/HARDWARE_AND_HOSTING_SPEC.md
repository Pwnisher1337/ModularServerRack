# Modular Server Rack (v2) — Hardware Specifications & Hosting Paths

> **Status:** Locked Blueprint for Phase 2 (Simulation) & Phase 3 (Contracts & Progression)
> **Power & Cooling Design Target:** Scaled explicitly for **20–50 Rack Stationeers datacenters** (and dedicated megabases up to **75 Racks**) so multi-row Heavy Cable (`100 kW`) power distribution and vanilla AC cooling loops are genuinely rewarding and achievable in survival Stationeers.

---

## 1. Electrical & Thermal Scaling Philosophy (20–75 Rack Target)

In Stationeers, a Standard Cable carries `5 kW`, a Heavy Cable carries `100 kW`, and a serious survival base typically generates `50–150 kW` total. Real-world server wattages (18–30 kW per rack) would make a 30-rack room impossible to power or cool. Instead, hardware power draw scales cleanly at Stationeers industrial scale (**100% of active electrical draw dumps real heat `W = J/s` into room atmosphere**):

| Datacenter Scale | Typical Composition | Idle Draw | Peak Load Draw | Stationeers Infrastructure |
|---|---|---|---|---|
| **Starter Room (1–6 Racks, T1)** | Cloud VMs + light Storage | `0.2–1.0 kW` | `0.5–3.5 kW` | Runs on a single **5 kW Standard Cable** + 1 Wall Cooler |
| **Mid-Game Facility (20 Racks, T2)** | Mixed Cloud, Sim, Render, Storage | `6–10 kW` | `25–38 kW` | **100 kW Heavy Cable** + dedicated AC cooling loop + battery UPS |
| **Major Datacenter (50 Racks, T2–T4)** | Mixed all 8 Hosting Paths | `18–30 kW` | `65–98 kW` | Multi-row Heavy Cable feeders + Transformers + multi-AC cooling |
| **Dedicated Megacenter (75 Racks, T3–T4)** | Full multi-zone (AI + Cloud + Cold Storage + Air-Gapped Enclave) | `28–45 kW` | `100–155 kW` | Multi-trunk Heavy Cable distribution + dedicated power plant + chilled radiator rooms |

---

## 2. Chassis Base Overhead (When Host Rack is Online)

| Chassis Prefab | Display Name | Size | Idle Power | Physical Bays / Role |
|---|---|---|---|---|
| `StructureMsrRack12U` | 12U Server Rack | 12U | `15 W` | PDU + 12-slot backplane spine + cabinet fans |
| `StructureMsrComputeServer2U` | 2U Compute Server | 2U | `15 W` | `2× CPU`, `8× RAM`, `4× GPU` (hypervisor host) |
| `StructureMsrStorageServer2U` | 2U Storage Server | 2U | `12 W` | `8× Hot-Swap SSDs` (network SAN pool) |
| `StructureMsrNetworkChassis1U` | 1U Modular Network Chassis | 1U | `10 W` | `4× Universal Bays` (LAN / WAN / Firewall) |
| `StructureMsrBlankingPlate1U` | 1U Blanking Plate | 1U | `0 W` | Passive airflow baffle sealing unused U-slots |

---

## 3. Component Tier Specifications (T1 → T4)

All tiered hardware follows one unified non-emissive industrial color code paired with physical visual density and progressive Stationeers smelting alloys:
- **Tier 1 (Black):** Unlocked from start in Electronics Printer (`Iron, Copper, Silicon, Gold`)
- **Tier 2 (Gray):** Unlocked via **Tier 2 Server R&D** (`Steel, Electrum, Silicon, Copper, Gold`)
- **Tier 3 (Bronze / Copper):** Unlocked via **Tier 3 Server R&D** (`Invar, Constantan, Solder, Electrum, Silicon, Gold`)
- **Tier 4 (Gold):** Unlocked via **Tier 4 Server R&D** (`Astroloy, Stellite, Waspaloy, Silicon, Gold`)

*(Reputation `Rank 1 → Rank 4` unlocks harder, higher-paying **Contracts** across the 8 Hosting Paths — hardware Tiers are unlocked strictly through **Server R&D**!)*

### 3.1 Server CPU (`ItemMsrCpuT1..T4` — 2 Sockets per 2U Compute Server)
| Tier | Trim | Cores (vCPU) | Batch Speed Multiplier | Idle Power | Full Load Power | Max per 2U Server (2×) |
|---|---|---|---|---|---|---|
| **T1** | Black | **8 vCPU** | `1.00×` | `8 W` | `25 W` | `16 vCPU` · `16–50 W` |
| **T2** | Gray | **16 vCPU** | `1.20×` | `12 W` | `40 W` | `32 vCPU` · `24–80 W` |
| **T3** | Copper | **32 vCPU** | `1.45×` | `18 W` | `60 W` | `64 vCPU` · `36–120 W` |
| **T4** | Gold | **64 vCPU** | `1.75×` | `25 W` | `85 W` | `128 vCPU` · `50–170 W` |

*Batch Speed Multiplier accelerates deadline-based Scientific Sims, Rendering, and AI Training jobs on that host.*

### 3.2 ECC RAM Module (`ItemMsrRamT1..T4` — 8 DIMM Slots per 2U Compute Server)
| Tier | Trim | Visual Chips | Capacity / Stick | Idle Power | Full Load Power | Max per 2U Server (8×) |
|---|---|---|---|---|---|---|
| **T1** | Black | 4 chips | **16 GB** | `1 W` | `3 W` | `128 GB` · `8–24 W` |
| **T2** | Gray | 6 chips | **32 GB** | `2 W` | `5 W` | `256 GB` · `16–40 W` |
| **T3** | Copper | 8 chips | **64 GB** | `3 W` | `7 W` | `512 GB` · `24–56 W` |
| **T4** | Gold | 12 chips | **128 GB** | `4 W` | `10 W` | `1,024 GB (1 TB)` · `32–80 W` |

### 3.3 Compute GPU Accelerator (`ItemMsrGpuT1..T4` — 4 PCIe Bays per 2U Compute Server)
| Tier | Trim | Compute (TFLOPS) | VRAM | Idle Power | Full Load Power | Max per 2U Server (4×) |
|---|---|---|---|---|---|---|
| **T1** | Black | **15 TF** | **12 GB** | `10 W` | `45 W` | `60 TF · 48 GB` · `40–180 W` |
| **T2** | Gray | **40 TF** | **24 GB** | `15 W` | `70 W` | `160 TF · 96 GB` · `60–280 W` |
| **T3** | Copper | **100 TF** | **48 GB** | `22 W` | `105 W` | `400 TF · 192 GB` · `88–420 W` |
| **T4** | Gold | **240 TF** | **96 GB** | `30 W` | `150 W` | `960 TF · 384 GB` · `120–600 W` |

*A fully maxed T4 Quad-GPU AI Blade draws `15 (chassis) + 170 (2× CPU) + 80 (8× RAM) + 600 (4× GPU) = 865 W` under 100% load (`~217 W` idle). Five maxed T4 AI Blades + 1U Network Chassis in a 12U Rack pull **`~4.45 kW`** — ~6× hotter per rack than an Archival Storage Rack.*

### 3.4 Hot-Swap Enterprise SSD (`ItemMsrDriveT1..T4` — 8 Front Bays per 2U Storage Server)
| Tier | Trim | Capacity / SSD | Throughput (I/O) | Idle Power | Full Load Power | Max per 2U Server (8×) |
|---|---|---|---|---|---|---|
| **T1** | Black | **4 TB** | **1.0 GB/s** | `2 W` | `5 W` | `32 TB · 8 GB/s` · `28–52 W` |
| **T2** | Gray | **12 TB** | **2.5 GB/s** | `3 W` | `7 W` | `96 TB · 20 GB/s` · `36–68 W` |
| **T3** | Copper | **32 TB** | **6.0 GB/s** | `4 W` | `10 W` | `256 TB · 48 GB/s` · `44–92 W` |
| **T4** | Gold | **80 TB** | **14.0 GB/s** | `5 W` | `14 W` | `640 TB · 112 GB/s` · `52–124 W` |

*Pooled across the Data Cable network as shared SAN capacity (`TB`) and SAN I/O throughput (`GB/s`). Five 8-bay T4 Storage Servers + 1U Network Chassis in a 12U Rack draw only **`~0.75 kW`** at peak load.*

### 3.5 Hot-Swap LAN Switch Module (`ItemMsrLanModuleT1..T4` — Universal 1U Network Bay)
| Tier | Trim | Visual Ports | Max Servers Supported | Internal Fabric | Idle Power | Full Load Power |
|---|---|---|---|---|---|---|
| **T1** | Black | 4× RJ45 | **6 Servers** | **20 Gbps** | `5 W` | `12 W` |
| **T2** | Gray | 8× RJ45 | **14 Servers** | **80 Gbps** | `8 W` | `20 W` |
| **T3** | Copper | 6× RJ45 + 2× SFP+ | **30 Servers** | **250 Gbps** | `12 W` | `32 W` |
| **T4** | Gold | 4× QSFP28 | **64 Servers** | **800 Gbps** | `18 W` | `50 W` |

*Determines how many Compute & Storage Servers on a Data Cable network can operate at full speed plus internal Compute ↔ SAN fabric bandwidth. One T1 LAN module covers a single full 12U Rack (`6 × 2U` servers); one T4 spine card supports over 10 full racks.*

### 3.6 Hot-Swap WAN Uplink Module (`ItemMsrWanModuleT1..T4` — Universal 1U Network Bay)
| Tier | Trim | Visual Channels | External Bandwidth | Concurrent Uplinks | Latency Class | Idle / Load Power |
|---|---|---|---|---|---|---|
| **T1** | Black | 1× Optical | **1 Gbps** | **2 Uplinks** | Standard (`40 ms`) | `5 W / 14 W` |
| **T2** | Gray | 2× Optical | **5 Gbps** | **6 Uplinks** | Low (`20 ms`) | `8 W / 24 W` |
| **T3** | Copper | 4× Optical | **20 Gbps** | **16 Uplinks** | Ultra-Low (`8 ms`) | `14 W / 40 W` |
| **T4** | Gold | 8-ch OSFP | **80 Gbps** | **40 Uplinks** | Quantum-Sync (`2 ms`) | `22 W / 65 W` |

*External client bandwidth and uplink slot count sum across all powered WAN modules on the network; Network Latency Class equals the best (lowest-latency) active WAN tier installed.*

### 3.7 Hot-Swap Firewall & Mgmt Module (`ItemMsrFirewallModule` — Universal 1U Network Bay)
- **Power Draw:** `8 W` idle / `18 W` load.
- **Management & Multiplayer Security (Implemented):** Network ID, Access PIN (up to 8 chars), Stealth Mode (`Hide Network ID`), 35 m Wireless Laptop Roaming, instant `AuthEpoch` token revocation.
- **Hosting Security Tiers (Computed Live per Data Cable Network):**
  - **Level 0 — Air-Gapped / Unprotected:** No Firewall Module installed. Qualifies for standard Cloud, Sim, Archival, Media, Render, and AI contracts.
  - **Level 1 — Encrypted Perimeter:** At least `1×` online Firewall Module installed (`PIN` optional, or `PIN` required for Financial contracts).
  - **Level 2 — Hardened "Black Box" Enclave:** Online Firewall Module with **Access PIN enabled** AND **Wireless Management = OFF (Air-Gapped)** *(no RF broadcast; physically wired Desktop + PIN-gated Direct Crash-Cart Tap only)* — OR redundant `2×` Firewall HA pair with PIN enabled & Wireless OFF. Required for **Encrypted / "Black Box" Defense Hosting**.

---

## 4. Thermal Simulation & Rack Pilot Lamps

100% of each Rack's live electrical power (`IdleWatts + LoadWatts`) is injected as real thermal energy (`Joules/sec`) into the Stationeers `Atmosphere` at the Rack's cell. Convective heat rejection scales with room gas pressure:
- **Pressurized Room (`≥ 50 kPa`):** Full convective heat transfer — racks stay near room temperature (`+5 °C to +18 °C` rise under heavy load depending on cooling).
- **Thin Atmosphere (`15–50 kPa`):** Reduced airflow efficiency — internal chassis temperature climbs much faster.
- **Vacuum / Near-Vacuum (`< 15 kPa`):** Near-zero convective cooling — racks rapidly overheat under load.

### Rack Thermal States & Front Header Pilot Lamps
| Chassis Temp | Status | Compute Effect | Rack Header Pilot Lamps |
|---|---|---|---|
| **`< 45 °C`** | **Nominal** | `100%` performance | **Cyan (Busy)** lit when workloads active · Amber OFF · Red OFF |
| **`45–60 °C`** | **Warm Warning** | `100%` performance (early warning to add cooling) | **Amber (Thermal)** lit · Cyan reflects workload |
| **`60–75 °C`** | **Thermal Throttling** | Performance scales linearly down (`100% → 40%`); strict SLA contracts risk degradation | **Amber (Thermal)** lit · Console thermal alert |
| **`> 75 °C`** | **Thermal Shutdown** | Workloads paused/faulted to prevent meltdown until cooled below `60 °C` | **Red (Error)** lit + Amber lit |

*No random RNG hardware failures: every alert traces back to real Stationeers power, atmosphere pressure, cooling, or hardware capacity engineering.*

---

## 5. The 8 Hosting Paths (Mix Any or Build All)

Players are **never locked** into a single specialization. Each of the **8 Hosting Paths** has an independent **Sector Reputation Track (`Rank 1 → Rank 4`)** where higher ranks unlock higher-paying contracts and T3/T4 enterprise hardware access. Players can run mixed workloads in one room early on, then expand into **20–75 racks** split across dedicated Data Cable networks (separate rooms & Computers) for specialized workloads.

| # | Hosting Path | Workload Mode | Primary Bottleneck | Secondary Requirements | Distinct Gameplay Identity |
|---|---|---|---|---|---|
| **1** | **Cloud Provider (VMs)** | Continuous SLA | **Balanced CPU + ECC RAM** | Moderate SAN Storage, LAN, WAN | Bread-and-butter starter path. Many small/medium VMs packed efficiently across Compute Servers; rewards clean bin-packing and steady uptime. |
| **2** | **Scientific & Terraforming Simulations** | **Batch Jobs** (Deadlines) | **Heavy CPU + High RAM** | Fast SAN scratch I/O (`GB/s`) | Burst power & heat spikes while jobs compute, dropping to idle between runs. Rewards high CPU tier batch speed multipliers for early-completion bonuses. |
| **3** | **Off-World Archival / Cold Storage** | Continuous SLA | **Massive SSD Capacity (`TB`)** | Minimal CPU/RAM (1 small index node), steady WAN | **Cool & ultra-dense.** Full racks of 8-bay Storage Servers draw only `~0.75 kW/rack`, making massive storage halls easy to cool while demanding rock-solid power uptime. |
| **4** | **AI Training & Hosting** | **Batch (Training) + SLA (Inference)** | **Extreme GPU (`TFLOPS` + `VRAM`)** | High RAM + Fast SSD I/O (`GB/s`) + High LAN Fabric | **The Thermal Boss.** Quad-GPU blades push `~4.45 kW/rack` and test your AC & radiator engineering. Highest credit payouts in the mod. |
| **5** | **Interplanetary Trading / Financial Nodes** | Continuous SLA (`99.9%` strict) | **Low-Latency WAN (`T2+/T3+`) + CPU** | **Firewall (PIN ON)** + Fast SSD I/O (`GB/s`) | Low power/heat, zero tolerance for thermal throttling or brownouts. Rewards UPS battery banks, chilled rooms, and low-latency optical WAN upgrades. |
| **6** | **Media / VR / Colony Entertainment Hosting** | Continuous SLA | **Massive WAN Bandwidth (`Gbps`)** | Large + Fast Storage (`TB` + `GB/s`), strong LAN | Network-edge path. Dedicated 1U Network Chassis stacked with WAN Uplink Modules streaming huge volumes out of All-Flash Storage arrays. |
| **7** | **CAD & Blueprint Rendering Farms** | **Batch Jobs** (Short Deadlines) | **GPU `TFLOPS` + CPU** *(modest VRAM)* | Medium Storage + Medium WAN | Mid-game GPU stepping stone where T1/T2 GPUs earn strong returns on punchy render deadlines before building T3/T4 VRAM AI clusters. |
| **8** | **Encrypted / "Black Box" Defense Hosting** | Continuous SLA + Classified Batch | **Balanced High-Tier Compute + Storage** | **Hardened Security L2:** Firewall + **PIN ON** + **Wireless OFF (Air-Gapped)** | High-security specialty tying directly into the Firewall Module. Rewards building a physically isolated, air-gapped datacenter vault (separate Computer + Data Cable network + no wireless radio) for top reputation & T3/T4 unlocks. |

---

## 6. Server Groups (Pooled Clusters & N+1 Redundancy)

To scale cleanly from a starter rack to **20–75 racks** without micromanaging individual VMs per server, players organize **2U Compute Servers** and **2U Storage Servers** into named **Server Groups (Clusters)** inside the Datacenter Console's **`Groups`** tab (or inline on any Rack / Server in **`Racks & Servers`**):

- **What belongs in a Group:** **2U Compute Servers** and **2U Storage Servers**.
  - Group membership persists directly on each server (`MsrRackUnitSaveData.GroupName`) AND survives wrenching a Compute Server into a Portable Compute Server Kit (`MsrPortableServerSaveData.GroupName`) for upgrades on the Server Workbench!
  - Players can assign individual servers OR assign an **entire 12U Rack** to a Group in 1 click.
- **What stays Network-Wide (Shared Fabric):** **1U Modular Network Chassis (`LAN`, `WAN`, `Firewall`)** serve the entire Data Cable network automatically.
  - Want a physically isolated air-gapped **Black Box Defense** vault? Put those racks on a separate Data Cable network with their own Computer and a PIN-locked, Wireless-OFF Firewall.
- **Pooled Cluster Allocation & Real N+1 Redundancy:**
  - **Multiple Contracts** allocate against a Server Group's **combined online CPU, RAM, GPU, and SAN Storage pool** (paired with the Data Cable network's shared LAN / WAN / Firewall security).
  - Adding spare Compute or Storage servers above your committed Contract draw gives real **N+1 Failover**: if you wrench a Compute Server out to upgrade CPUs/RAM on the Workbench, or one rack hits thermal shutdown, the remaining online servers in the Group absorb the workload automatically without breaching SLA as long as the Group's remaining online pool covers its allocated Contracts!

---

## 7. Contracts, Spawned VMs, Downloads, Live Migration & Hybrid Scaling

1. **Contract-Spawned VMs & Physical Placement:**
   - Every accepted Contract spawns real **VM Instances** (`cloud-vm-01`, `sim-node-01`, `ai-infer-01`, `enclave-vm-01`, etc.) into its assigned **Server Group**.
   - The Group's hypervisor places each VM onto an online physical **2U Compute Server** inside the Group (with automatic **N+1 Failover** onto spare member servers if a host goes offline or is wrenched out for Workbench maintenance) and drives real live `LoadFactor` (`IdleWatts → PeakLoadWatts`) & room heat on every host Rack!
2. **WAN Downloads & Batch Result Uploads (`10–90 s` Pacing):**
   - Accepting a Contract (or approving a `+VM` / `+Storage` Change Order) enters **`DOWNLOADING`**, transferring payload at `min(Shared WAN Bandwidth in GB/s, Target Group SAN Throughput GB/s)` (`8 Gbps = 1 GB/s`).
   - Batch Jobs (**Scientific Sims**, **CAD Rendering**, **AI Training**) complete the full pipeline: **`Download (WAN → SAN)` → `Compute on VMs` → `Upload Results (SAN → WAN)` → `Credit & Reputation Payout`**.
3. **Contract-Level Live Migration (`Group A → Group B`):**
   - All VMs of a Contract live in one Group and **Live Migrate together** to another Group on the same Data Cable network (or via 1-click **Evacuate Group**).
   - Transfer rate = `min(Source SAN Read GB/s, Destination SAN Write GB/s, Shared LAN Fabric GB/s)`. Destination capacity is reserved immediately; cutover is **zero-downtime** while source stays powered.
4. **Hybrid Min–Max Scaling & Change Orders:**
   - Every SLA Contract declares upfront **`Min–Max VMs`** and **`Min–Max Storage (TB)`** bounds before acceptance.
   - Live customer **Scale-Up / Scale-Down Change Orders** arrive within those bounds for review (`Approve` / `Decline`), plus an optional per-Contract **`Auto-Approve Scaling`** toggle that automates scaling whenever the Group has headroom.

---

## 8. Server R&D Tech Tree (4-Phase Pipeline & Exponential T1 → T4 Unlocks)

Players start with **Tier 1 blueprints only** in the Electronics Printer (`T2–T4` recipes are dynamically hidden until researched, and unlock **live** in every Electronics Printer upon Lab Verification).

- **4-Phase Research Pipeline (every Tech Tree node):**
  1. **Phase 1 — `Downloading` (`WAN → R&D SAN`):** Downloads reference schematics & seed datasets (`6–9 GB` T2 · `28–42 GB` T3 · `120–180 GB` T4) at `min(Available R&D WAN GB/s, R&D SAN Write GB/s)`.
  2. **Phase 2 — `Computing + Accumulating SAN`:** Crunches exponential `RP` at **100% Peak Watts & Heat** while continuously writing raw simulation telemetry onto your R&D Groups' free SAN Storage — requiring **at least ~2 full Storage Racks** of the current hardware tier (`280–360 TB` T2 · `900–1,100 TB` T3 · `2.40–3.00 PB` T4). If SAN fills up mid-research, Compute pauses safely (`SAN STORAGE FULL`) until you add Storage Servers / SSDs and resumes automatically.
  3. **Phase 3 — `Uploading to Lab` (`R&D SAN → WAN`):** Transmits only the compact distilled verification proof & final schematics (`6–8 GB` T2 · `24–32 GB` T3 · `80–110 GB` T4 — ~30–65 s on matching WAN) off-world to the Orbital Verification Lab; on completion, purges the temporary raw SAN dataset automatically.
  4. **Phase 4 — `Orbital Lab Verification`:** Off-world peer review & blueprint signing (`45s` T2 · `90s` T3 · `180s` T4) runs independently in the background — freeing your local R&D clusters immediately to begin the next branch — and unlocks the certified blueprints live in all Electronics Printers!
- **3 Independent Branches × 3 Tiers (9 Nodes):**
  - **Compute Architecture (`CPU`, `RAM`, `GPU`):** `T2 = 300k RP / 320 TB SAN` · `T3 = 3.6M RP / 960 TB SAN` · `T4 = 48M RP / 2.60 PB SAN`
  - **All-Flash Storage (`SSD`):** `T2 = 150k RP / 360 TB SAN` · `T3 = 1.8M RP / 1.10 PB SAN` · `T4 = 24M RP / 3.00 PB SAN`
  - **Spine Networking (`LAN`, `WAN`):** `T2 = 150k RP / 280 TB SAN` · `T3 = 1.8M RP / 900 TB SAN` · `T4 = 24M RP / 2.40 PB SAN`
- **Free-Headroom Absorption (Multi-Datacenter):** Toggle **`R&D ON`** on any Server Group (even across multiple separate rooms/Data Cable networks). Commercial Contracts keep first priority; all uncommitted online `vCPU × BatchMult + GPU TFLOPS × 0.5` (with RAM ≥ `2 GB/vCPU` & online Group SAN efficiency, plus Storage/Network branch bonuses) crunches Research.
- **Exponential Scaling Curve (`1× → 12× → 160×`):**
  - `T2 (600k RP total)`: ~43 min on `5×` full T1 servers (~3.6 hrs on 1 T1 server).
  - `T3 (7.2M RP total)`: ~8.7 hrs on T1 → ~68 min on `15×` full T2 servers.
  - `T4 (96M RP total)`: ~116 hrs (~348 Stationeers days ≈ 1 full in-game year) on T1 → ~15 hrs on T2 → ~1.5–3 hrs on a dedicated `30–60` server T3 R&D Datacenter!

---

## 9. Implementation Roadmap (Phase 2 → Phase 3)

1. **Phase 2A — Hardware Spec Engine, Live Power/Heat & Thermal Simulation (Complete)**
2. **Phase 2A.5 — Server Groups / Pooled Clusters (Complete)**
3. **Phase 2B — Contracts, Spawned VMs, WAN Downloads, LAN Live Migration, Hybrid Scaling & Credit Card Payouts (Complete)**
4. **Phase 3A — Server R&D Tech Tree & Live Electronics Printer Blueprint Gating (Complete):**
   - `MsrResearchEngine` (9-node 3-branch exponential tree, Free-Headroom multi-room absorption, progressive furnace alloy recipes in `electronics.xml`, live `SimpleFabricatorBase.GetValidDynamicThings` gate, Creative dev unlock toggle, `ResearchSpeedMultiplier` config).
5. **Phase 3B — Release Polish (Next):**
   - Stationpedia (`english.xml`) & `About.xml` full v2 updates, Rack IC10 `Error`/`Ratio` signals, 3D wall monitor alert badges, and MP live-tick broadcast sync.
