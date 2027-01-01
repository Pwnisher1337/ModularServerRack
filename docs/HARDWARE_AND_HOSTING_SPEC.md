# Modular Server Rack (v2) — Hardware Specifications & Hosting Paths

> **Status:** Live Specification (`v0.11.2`) — Matches `MsrHardwareSpecs.cs`, `MsrRackThermalSim.cs`, `MsrResearchEngine.cs`, `MsrComputePhysics.cs`, `MsrWorkloadDirector.cs`, `MsrLivingVmSim.cs`, `MsrVeClusterModel.cs`, `MsrSiteTunnelService.cs`, `MsrGlobalMarketEngine.cs`, `MsrDiskWearService.cs`, `MsrTelemetryWireCodec.cs`, `Simulation/Hypervisor/Networking/`, `Simulation/Trading/`, `Simulation/Contracts/`, and `Simulation/Hypervisor/`
> **Latest Highlights (`v0.11.0`):** **Multi-Planet Satellite Dish WAN Uplinks & Celestial Scanner AR (Phase 1)** (vanilla `Small/Medium/Large` dishes, Mars GEO/IGSO, Moon/Vulcan/Venus Lagrange relays, keyhole-safe `Walker(8/2/1)` T4 LEO, Cold-Start 4 s TLE Almanac & 7-day cache, native `LogicStack` Internal Memory, pop-out Polar Sky Radar, and `SPUCelestialScanner` Sensor Lenses AR sky overlay) and **5-Layer Enterprise Networking & Security Overhaul (Phase 2)** (individual stackable `1U Access Switch`, `2U Core Switch`, `1U WAN Edge Router`, `1U Firewall Appliance`, `1U Starter Network Chassis`, `2U Storage Server`, `1U Blanking Plate` sunsetting `ItemMsrKitServers`; tiered `Firewall / Crypto T1–T4` & dual-role `LAN T1–T4`; Access pinning/Dual-Homed HA, Spine-Leaf Core HA w/ Starter Direct-Link Bypass, Per-Tier WAN/Dish waterfall, Shared HA vs. Dedicated 1:1 Enclave Black-Box L2, and interactive 5-Layer Console Pipeline + Dedicated FW onboarding picker), plus batched startup thumbnail/mesh caching & background async procedural rack audio synthesis.
> **Included from `v0.10.0`:** **OpenZFS Storage Pools (`zpools`), 2U VDEVs & Host-Level Storage Redundancy** (`RAIDZ1`/`RAIDZ2`/`Mirrors`/`Stripe`, 3-bin Silicon Lottery SMART TBW endurance, Hot Spares, Stage 2 ZFS Replication, Stage 3 Multi-Host HA `RF=2`/`RF=3`), **Living Datacenter & OpenZFS Simulation Overhaul (Stages A & B)**, **Hardware-Footprint Anchored Economy**, **24-Topic Internal Datacenter Handbook**, and **`msr_uninstall`**.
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
| `StructureMsrComputeServer1U` | 1U Compute Server | 1U | `10 W` | `1× CPU`, `4× RAM`, `0× GPU` (compact starter/edge/index hypervisor host) |
| `StructureMsrComputeServer2U` | 2U Compute Server | 2U | `15 W` | `2× CPU`, `8× RAM`, `4× GPU` (versatile & quad-GPU AI hypervisor host) |
| `StructureMsrBladeChassis4U` | 4U Twin-Node Blade Enclosure | 4U | `40 W` *(0 W empty)* | `8× Universal Hot-Swap Blade Bays (B1–B8)` + integrated midplane switch (trunks directly to `2U Core Switch`, `0` Access ports; `4`-port fallback on Starter-only sites) |
| `StructureMsrStorageServer2U` | 2U Storage Server *(Stack 4)* | 2U | `12 W` | `8× Hot-Swap SSDs` (OpenZFS 2U VDEV Shelf) |
| `StructureMsrNetworkChassis1U` | 1U Starter Network Chassis *(Stack 4)* | 1U | `10 W` | `4× Universal Bays` (Day-1 T1 Shared starter & lossless pre-overhaul Legacy Grace) |
| `StructureMsrAccessSwitch1U` | 1U Access Switch *(Stack 4)* | 1U | `12 W` | `2× LAN Switch Bays (T1–T4)` — Layer 5 ToR/EoR server ports, same-rack priority, pinning & Dual-Homed HA |
| `StructureMsrCoreSwitch2U` | 2U Core Switch *(Stack 4)* | 2U | `28 W` | `4× LAN Trunk Bays (2×2, T1–T4)` — Layer 4 Spine-Leaf trunks & backplane Gbps (Active/Active HA across racks) |
| `StructureMsrWanRouter1U` | 1U WAN Edge Router *(Stack 4)* | 1U | `14 W` | `2× WAN Uplink Bays (T1–T4)` — Layer 2 per-tier WAN/Dish waterfall + mirrored `LogicStack` satellite ephemeris |
| `StructureMsrFirewallAppliance1U` | 1U Firewall Appliance *(Stack 4)* | 1U | `14 W` | `2× Firewall / Crypto Bays (T1–T4)` — Layer 3 chassis-owned Shared HA or Dedicated 1:1 Enclave inspection & L2 air-gap |
| `StructureMsrBlankingPlate1U` | 1U Blanking Plate *(Stack 10)* | 1U | `0 W` | Passive airflow baffle sealing unused U-slots (`2 Iron`) |

*(Note: The legacy multi-part `ItemMsrKitServers` kit is sunset — removed from `electronics.xml` and hidden from Stationpedia, while remaining registered in memory for 100% old-save safety. Wrenching any pre-existing Storage Server, Starter Network Chassis, or Blanking Plate drops its new individual stackable item.)*

### 2.1 Hot-Swap Twin-Node Compute Blades (Seated in `StructureMsrBladeChassis4U`)

Up to `3×` 4U Blade Enclosures fit in one `12U` rack (**24 independent compute nodes per rack**). Each blade draws `0 W` extra chassis overhead (covered by the 4U enclosure's `40 W` shared midplane when populated), mounts open-lid on the **Blade Assembly Workbench** (`StructureMsrBladeWorkbench`, 19-slot ESD tray), closes/packs off the bench with a **Screwdriver**, snaps into any empty bay (`B1–B8`) via hologram placement, and unlatches safely with a **Screwdriver (`0.65 s`)** hold.

| Blade Prefab | Class & Silhouette | Unlock | Sockets | Max T4 Host Specs | Density / U |
|---|---|---|---|---|---|
| `ItemMsrBladeStandard` | **Blade S1** *(full-width horizontal intake louvers)* | Tier 2 Compute R&D | `1× CPU · 8× RAM` | `64 pCPU (281.6 GHz) · 1 TB RAM` | `2.0 CPU/U · 16 RAM/U` |
| `ItemMsrBladeGpu` | **Blade G1** *(asymmetric GPU turbo intake tunnel)* | Tier 2 Compute R&D | `1× CPU · 4× RAM · 1× GPU` *(90° flat riser)* | `64 pCPU · 512 GB RAM · 64 pGPU (243.2 GHz) / 96 GB VRAM` | `2.0 CPU/U · 2.0 GPU/U` |
| `ItemMsrBladeHeavy` | **Blade H2** *(split-core twin intake & ballistic spine)* | Tier 3 Enterprise Compute R&D | `2× CPU · 16× RAM` *(tandem dual-socket)* | `128 pCPU (563.2 GHz) · 2 TB RAM` | `4.0 CPU/U · 32 RAM/U` |

*A fully maxed `24×` T4 Blade H2 rack packs `3,072 pCPU · 48 TB ECC RAM` and pulls **`~8.1 kW`** at full load — demanding Heavy Cable power distribution and serious chilled-air cooling loops, while consuming only `12` LAN switch ports across all 24 compute hosts (`4` per populated 4U enclosure).*

---

## 3. Component Tier Specifications (T1 → T4)

All tiered hardware follows one unified non-emissive industrial color code paired with physical visual density and progressive Stationeers smelting alloys:
- **Tier 1 (Black):** Unlocked from start in Electronics Printer (`Iron, Copper, Silicon, Gold`)
- **Tier 2 (Gray):** Unlocked via **Tier 2 Server R&D** (`Steel, Electrum, Silicon, Copper, Gold`)
- **Tier 3 (Bronze / Copper):** Unlocked via **Tier 3 Server R&D** (`Invar, Constantan, Solder, Electrum, Silicon, Gold`)
- **Tier 4 (Gold):** Unlocked via **Tier 4 Server R&D** (`Astroloy, Stellite, Waspaloy, Silicon, Gold`)

*(Hardware Tiers `T2–T4` are unlocked strictly through **Server R&D**, while **T2–T4 Contracts** use **Strict Dual-Gate Progression** requiring both `>= 1` unlocked Hardware R&D node of that tier AND Commercial Standing via Path Rank or completed contracts + total XP!)*

### 3.1 Server CPU (`ItemMsrCpuT1..T4` — 2 Sockets per 2U Compute Server)
| Tier | Trim | Physical Cores (`pCPU`) | Base Clock | Total Clock / CPU | Idle Power | Full Load Power | Max per 2U Server (2×) |
|---|---|---|---|---|---|---|---|
| **T1** | Black | **8 pCPU** | `2.4 GHz` | `19.2 GHz` | `8 W` | `25 W` | `16 pCPU · 38.4 GHz` · `16–50 W` |
| **T2** | Gray | **16 pCPU** | `3.0 GHz` | `48.0 GHz` | `12 W` | `40 W` | `32 pCPU · 96.0 GHz` · `24–80 W` |
| **T3** | Copper | **32 pCPU** | `3.7 GHz` | `118.4 GHz` | `18 W` | `60 W` | `64 pCPU · 236.8 GHz` · `36–120 W` |
| **T4** | Gold | **64 pCPU** | `4.4 GHz` | `281.6 GHz` | `25 W` | `85 W` | `128 pCPU · 563.2 GHz` · `50–170 W` |

*Higher CPU tiers scale both physical core count and base clock speed (MHz), delivering more simultaneous VM MHz headroom under overcommit and faster Batch Job completion.*

### 3.2 ECC RAM Module (`ItemMsrRamT1..T4` — 8 DIMM Slots per 2U Compute Server)
| Tier | Trim | Visual Chips | Capacity / Stick | Idle Power | Full Load Power | Max per 2U Server (8×) |
|---|---|---|---|---|---|---|
| **T1** | Black | 4 chips | **16 GB** | `1 W` | `3 W` | `128 GB` · `8–24 W` |
| **T2** | Gray | 6 chips | **32 GB** | `2 W` | `5 W` | `256 GB` · `16–40 W` |
| **T3** | Copper | 8 chips | **64 GB** | `3 W` | `7 W` | `512 GB` · `24–56 W` |
| **T4** | Gold | 12 chips | **128 GB** | `4 W` | `10 W` | `1,024 GB (1 TB)` · `32–80 W` |

### 3.3 Compute GPU Accelerator (`ItemMsrGpuT1..T4` — 4 PCIe Bays per 2U Compute Server)
| Tier | Trim | Physical Cores (`pGPU`) | Base Clock | Total Clock / GPU | VRAM | Idle Power | Full Load Power | Max per 2U Server (4×) |
|---|---|---|---|---|---|---|---|---|
| **T1** | Black | **8 pGPU** | `1.5 GHz` | `12.0 GHz` | **12 GB** | `10 W` | `45 W` | `32 pGPU (48.0 GHz) · 48 GB` · `40–180 W` |
| **T2** | Gray | **16 pGPU** | `2.2 GHz` | `35.2 GHz` | **24 GB** | `15 W` | `70 W` | `64 pGPU (140.8 GHz) · 96 GB` · `60–280 W` |
| **T3** | Copper | **32 pGPU** | `3.0 GHz` | `96.0 GHz` | **48 GB** | `22 W` | `105 W` | `128 pGPU (384.0 GHz) · 192 GB` · `88–420 W` |
| **T4** | Gold | **64 pGPU** | `3.8 GHz` | `243.2 GHz` | **96 GB** | `30 W` | `150 W` | `256 pGPU (972.8 GHz) · 384 GB` · `120–600 W` |

*GPU scheduling mirrors CPU physics: VRAM is reserved strictly `1:1`, while `pGPU` cores and base clock MHz are shareable across VMs and feed host GPU scheduling delay (`HostGpuDelayMs`) and single-core clock scaling.*

*A fully maxed T4 Quad-GPU AI Blade draws `15 (chassis) + 170 (2× CPU) + 80 (8× RAM) + 600 (4× GPU) = 865 W` under 100% load (`~217 W` idle). Five maxed T4 AI Blades + 1U Network Chassis in a 12U Rack pull **`~4.45 kW`** — ~6× hotter per rack than an Archival Storage Rack.*

### 3.4 Hot-Swap Enterprise SSD (`ItemMsrDriveT1..T4` — 8 Front Bays per 2U Storage Server)
| Tier | Trim | Capacity / SSD | Throughput (I/O) | Rated Endurance (`TBW`) | Idle Power | Full Load Power | Max per 2U Server (8×) |
|---|---|---|---|---|---|---|---|
| **T1** | Black | **4 TB** | **1.0 GB/s** | **36 TBW** (`36,000 GB`) | `2 W` | `5 W` | `32 TB · 8 GB/s` · `28–52 W` |
| **T2** | Gray | **12 TB** | **2.5 GB/s** | **140 TBW** (`140,000 GB`) | `3 W` | `7 W` | `96 TB · 20 GB/s` · `36–68 W` |
| **T3** | Copper | **32 TB** | **6.0 GB/s** | **950 TBW** (`950,000 GB`) | `4 W` | `10 W` | `256 TB · 48 GB/s` · `44–92 W` |
| **T4** | Gold | **80 TB** | **14.0 GB/s** | **5,000 TBW** (`5,000,000 GB`) | `5 W` | `14 W` | `640 TB · 112 GB/s` · `52–124 W` |

*Each 2U Storage Server operates as an independent **8-bay OpenZFS 2U VDEV** enrolled in a cluster **ZFS Pool (`zpool`)** (`Default zpool` or custom pools), pooling usable capacity (`TB`) and effective throughput (`GB/s`) while enforcing strict per-VDEV `80%` Copy-on-Write (`CoW`) metaslab ceilings, `75%` NVMe I/O queue knees, wattage, and LED isolation. Five 8-bay T4 Storage Servers + 1U Network Chassis in a 12U Rack draw only **`~0.75 kW`** at peak load.*

* **SMART TBW Write-Endurance & 3-Bin Silicon Lottery (`MsrDiskWearService` / `MsrStorageArrayMath` / `MsrStorageTopologyMath`):** Drives wear strictly from actual **live write traffic** (`LiveStorageWriteGBps * dt`, routed by headroom-bounded free-space write weights — `0` wear during `ReadScan`, idle, or standby `HotSpare`), flushed every `5.0 s`, staggered per drive via deterministic SplitMix64 3-bin `ReferenceId` silicon variance (**20% `LOW`: `0.50×–0.75×`**, **70% `NOMINAL`: `0.78×–1.38×`**, **10% `FAST`: `1.75×–2.60×`**, tagged in UI once `SMART <= 95%`), scaled by ZFS CoW write amplification, degraded resilver stress, rack thermal stress (`<= 45°C: 1.0×`, `45–60°C: 1.0×–2.5×`, `60–75°C: 2.5×–6.0×`), and `MsrConfig.DiskWearMode × World Difficulty`. Healthy drives (`>= 15%`) stack to `16` (weighted-average SMART merge); `SMART WARN (< 15%`, amber LED) and `FAILED (0%`, red LED, `0 TB / 0 GB/s / 0 W`) drives refuse stacking for clean 1-click multi-item hot-swap and Recycler alloy recovery.
* **OpenZFS Storage Pools (`zpools`), True Read/Write Split, Dirty TXG Commits & Per-Pool VDEV Topologies (`Simulation/Hypervisor/Storage/`, `SARR|`):** Every I/O producer (VMs, WAN transfers, R&D labs, Storage vMotion, HA heal, ZFS replication, RAID rebuilds) tracks exact `LiveReadIoGbps + LiveWriteIoGbps == LiveIoGbps`. Steady writes accumulate a dirty TXG buffer per VDEV that flushes in crisp, **byte-conserving, knee-safe** `ActiveTxgFlushGBps` commits (never pushing a healthy `<75%` VDEV into false latency), while live write intensity drives quota-normalized ZVOL & shared-SAN TB growth balanced organically by `Housekeeping` compaction (`~52%–60%` equilibrium fill, `0` TB growth during read-only `ReadScan`). Topology is set at the **zpool level** (on empty pools, triggering realistic timed **VDEV Initialization (`INIT`)** that fences initializing VDEVs until `100%`) and inherited by all enrolled 2U VDEVs:
  - **`Stripe` (`Jbod`)** (`min 1`, `1.00×` CoW WA, `0` fault tolerance): Full raw TB/IO, per-bay volume placement (`BayMask`), single failed SSD loses hosted ZVOLs (`NeedsResync`, `35%` WAN recovery). Supports `0`-LAN intra-server **`Evacuate Bay`**.
  - **`RAIDZ1` (`Raid5`)** (`min 3`, `sum - max1` TB & IO, `1.30×` CoW WA, `1` fault tolerated, degraded `0.75×` IO / `1.25×` wear).
  - **`RAIDZ2` (`Raid6`)** (`min 4`, `sum - max1 - max2` TB & IO, `1.50×` CoW WA, `2` faults tolerated, degraded `0.85×`/`0.65×` IO & `1.15×`/`1.35×` wear).
  - **`Mirrors` (`Raid10`)** (`min 2`, even `K=2P` pairs `sum(min(2p, 2p+1))`, `1.25×` striped IO, `2.00×` CoW WA, `1` fault per pair, degraded `0.85×` IO / `1.15×` wear).
* **Two-Tier Hot Spare Promotion, `EvictedFailed` Drives & Online Live-Block Resilvering (`MsrStorageRebuildService`):** Standby `HotSpare` bays draw idle watts only (`0` wear, unlit 3D LED). When a seated VDEV member hits `0% FAILED`, a standby spare promotes **immediately (`0.5 s`)**, marking the dead bay **`EvictedFailed`** (stays red until pulled and **never** counts against active fault tolerance). Manual empty-bay pulls use an **`8.0 s` grace delay** (supporting proactive 2-step swaps at `1.5×` resilver speed). Active resilvering blinks **`2 Hz` Cyan** on the rebuilding bay and pauses cleanly on power loss. Faulted (`FAULTED`) VDEVs recover cleanly once failed drives are pulled and healthy replacements are seated (auto-reinitializing at full width or via **`Reinitialize`**).
* **Right-Sized ZVOL Striping (`SVOL|`), Organic Free-Space Write Allocation & Calm Storage DRS (`MsrStoragePlacementMath` / `MsrStorageMigrationService` / `MsrStorageDrsEngine` / `MsrStoragePoolService` / `MsrStoragePoolMigrationService`):** Every contract and R&D Lab binds right-sized natural stripe widths (`2–12` VDEVs based on footprint/I/O, overflowing seamlessly when capacity requires, up to `64` VDEVs max) so individual VDEVs show distinct real activity instead of lockstep bars. Reads route by `ShareWeight` while new writes route by **headroom-bounded free space (`<= 65%` cap per VDEV)**, organically filling newly added empty VDEVs with `0` cold-block loss and full `Stripe` (JBOD) / Stage 3 HA safety. **Calm Storage DRS** uses a `30 s` EWMA (`DrsSlowIoUtil01`) with `25 s` sustained I/O / `15 s` capacity triggers and a shared `90 s` post-move cooldown (`1` serialized move per zpool, `0` unprompted steady-state churn), leaving stripe equalization as an explicit manual **`Rebalance stripes`** action. From **`MSR-VE -> Storage`**, operators can create zpools (`MsrZpoolCreatePopup`), configure topologies (`MsrZpoolTopologyPopup`), inspect live R/W & TXG tooltips and ZVOL phase badges (`INGEST`, `CHECKPOINT`, `SCANNING`, `COMPACTING`), **Migrate ZVOLs...** across zpools (`zfs send | zfs recv`), evacuate & attach populated VDEVs across zpools, **Offline** / **Evacuate** VDEVs cleanly to `0.0 TB` for maintenance, or trigger **`35%` WAN Resync**.
* **Severe Storage Data-Loss Breach Rules (`MsrStorageArrayMath` / `MsrStorageArrayService` / `MsrContractBillingService`):** Dismantling an unprotected populated 2U Storage Server holding live undrained ZVOL data (`StorageHostDismantled`) triggers **instant Contract Failure** across all hosted contracts (`1.50×` full breach fine & Rep loss). Exceeding VDEV fault tolerance via reckless SSD pull (`RecklessDrivePull`) or neglected SMART wear (`VdevFaultInPlace`) immediately fails Strict/Black-Box/Batch/Archival contracts (`1.35×` / `1.15×`), while salvageable SLA contracts suffer heavy immediate fines (`0.65×` / `0.50×`), steep Rep loss, and `-35%` / `-30%` SLA crashes before `35%` WAN Resync recovery.
* **Host-Level Storage Redundancy — Stage 2 ZFS Replication & Stage 3 Multi-Host HA (`MsrStorageHaMirrorMath` / `MsrStorageReplicationService` / `MsrStorageHaHealService` / `MsrZpoolReplicationPopup` / `ZREP|`):**
  - **Stage 2 — ZFS Snapshots & Async Replication (Tier 2 Firmware R&D `ZfsReplicationT2`):** Pair a Primary `zpool` with a same-cluster Replica `zpool` (`RPO` `30/60/120 s`, `1.08×` Replica capacity reservation, spare-I/O initial seeding & point-in-time coalesced `zfs send -i` incremental delta streaming with live `Sending` / `LAGGING` status and real Replica SSD wear; Primary reads weighted strictly by `LiveUsedTb > 0`). Fresh snapshots (`<= 15 min`) intercept Primary catastrophic failures on tick 0 (`AwaitingReplicaFailover`) for 1-click **`Failover to Replica`** (`~4.0 s` RTO, mild `-4%` SLA cutover dip), opt-in **`Auto-Failover`** (`12 s` debounce), and local LAN/SAN **`Restore Primary from Replica`**.
  - **Stage 3 — Multi-Host HA Storage `RF=2` Mirror & `RF=3` Quorum (Tier 3 Firmware R&D `HaDistributedSanT3`):** Synchronous cross-host mirroring across distinct 2U Storage Hosts (`50%` usable TB for `RF=2`, `33.3%` for `RF=3`, freely stackable over any VDEV topology) using auto-detected **Rack & Stationeers Power-Feed (`PWR-A` / `PWR-B` / `PWR-C`)** fault domains. Delivers **`0.0 s` same-tick `SyncHealthy` promotion** on host or full-rack blackout (even `STRICT NO-INT` survives), synchronous `2×`/`3×` write wear + East-West LAN bandwidth (`LiveSanReplicationLanGBps`, `90%` saturation latency knee), `30 s` fast-rejoin dirty-delta catch-up vs. cross-peer automatic self-healing, and replica-aware Maintenance Drain.

### 3.5 Dual-Role Hot-Swap LAN Switch Module (`ItemMsrLanModuleT1..T4` — `1U Access`, `2U Core` & `1U Starter`)
| Tier | Trim | Visual Ports | In `1U Access Switch` *(per card / 2-bay)* | In `2U Core Switch` *(per card / 4-bay)* | Idle / Load Power |
|---|---|---|---|---|---|
| **T1** | Black | 4× RJ45 | **6 Ports · 10 Gbps Uplink** (`12` / `20G`) | **4 Trunks · 40 Gbps Backplane** (`16` / `160G`) | `5 W / 12 W` |
| **T2** | Gray | 8× RJ45 | **10 Ports · 25 Gbps Uplink** (`20` / `50G`) | **6 Trunks · 120 Gbps Backplane** (`24` / `480G`) | `8 W / 20 W` |
| **T3** | Copper | 6× RJ45 + 2× SFP+ | **16 Ports · 60 Gbps Uplink** (`32` / `120G`) | **8 Trunks · 320 Gbps Backplane** (`32` / `1.28 Tbps`) | `12 W / 32 W` |
| **T4** | Gold | 4× QSFP28 | **24 Ports · 150 Gbps Uplink** (`48` / `300G`) | **12 Trunks · 800 Gbps Backplane** (`48` / `3.2 Tbps`) | `18 W / 50 W` |

*Reuses the exact same T1–T4 LAN line cards across both Layers 4 and 5: inside `1U Access Switches` (or `1U Starter Network Chassis`) they provide server ports and switch uplinks; inside `2U Core Switches` they provide Spine-Leaf trunk ports and cross-rack backplane capacity (`> 75%` utilization adds smooth fabric congestion latency up to `120 ms`). Each `1U`/`2U` Compute or `2U` Storage server auto-attaches to its same-rack Access Switch first (`0` Core load for same-switch SAN traffic!), falling back to EoR Access Switches, with optional **Switch Pinning (`APIN|`)** and **Dual-Homed 2-Port HA (`ADHA|`)**. Populated `4U Blade Enclosures` trunk directly to Core Switches (`0` Access ports consumed on enterprise wings; `4`-port Starter fallback on pure Starter-only wings).*

### 3.6 Hot-Swap WAN Uplink Module (`ItemMsrWanModuleT1..T4` — `1U WAN Edge Router` & `1U Starter`)
| Tier | Trim | Visual Channels | External Bandwidth | Concurrent Uplinks | Latency Class | Idle / Load Power |
|---|---|---|---|---|---|---|
| **T1** | Black | 1× Optical | **1 Gbps** | **2 Uplinks** | Standard (`40 ms`) | `5 W / 14 W` |
| **T2** | Gray | 2× Optical | **5 Gbps** | **6 Uplinks** | Low (`20 ms`) | `8 W / 24 W` |
| **T3** | Copper | 4× Optical | **20 Gbps** | **16 Uplinks** | Ultra-Low (`8 ms`) | `14 W / 40 W` |
| **T4** | Gold | 8-ch OSFP | **80 Gbps** | **40 Uplinks** | Quantum-Sync (`2 ms`) | `22 W / 65 W` |

*When `SatelliteDishMode = Enforced` (default), effective per-tier WAN capacity is computed via the cumulative waterfall $\text{Cap}(\ge T) = \min(\sum_{k \ge T} \text{Cards}_k, \sum_{k \ge T} \text{Dishes}_k)$ (`MsrNetworkFabricMath.ComputeTieredWanCapacity`) — stopping cheap T1 WAN cards from padding T4 latency while still allowing T4 WAN cards to gracefully fall back to T2 GEO or T3 IGSO dishes. Mounting `1U WAN Edge Routers` also mirrors the `12U Server Rack`'s `SignalID / Horizontal / Vertical / SignalStrength` pins and 16-word `LogicStack` orbital memory directly on the router.*

### 3.6a Exterior Satellite Dish RF Uplinks, Multi-Planet Orbits & TLE Almanac (`MsrSatelliteOrbitalMath` / `MsrSatelliteDishService`)
- **Native Vanilla Dish Roles (Continuous Datacenter TX Ceilings):** Wire outdoor Stationeers `Small`, `Medium`, or `Large` Satellite Dishes onto your datacenter Data Cable (mark trading dishes **`Ignore`** via `SATG|` to coexist cleanly with vanilla NPC trading). Any dish can lock any visible orbit — physical aperture (`±14°` / `±8°` / `±4°`) and motor slew speed (`1.80°/s` agile vs. heavy slow) define their roles:
  - **Small Dish:** `5 Gbps` Deep / `10 Gbps` LEO (`2×` close-range bonus), `50–200 W` continuous TX draw, wide `±14°` forgiving beam (ideal GEO/Lagrange bootstrap anchor).
  - **Medium Dish:** `25 Gbps` Deep / `50 Gbps` LEO, `500–1,500 W` continuous TX draw, `±8°` beam, agile Walker LEO workhorse.
  - **Large Dish:** `100 Gbps` Deep / `200 Gbps` LEO, `2,000–4,000 W` continuous TX draw, narrow `±4°` beam, heavy slow-slewing deep-space bulk trunk.
- **Multi-Planet Astrodynamics & Option A Transponder Lock:**
  - **Mars (`GeoPlanet`, 10 relays):** Fixed `GEO-ALPHA` (T2, `20 ms`) + 20-minute figure-8 `IGSO-OPTIC` (T3, `8 ms`) + `42°` 2-plane `Walker(8/2/1)` `LEO-A1..B4` (T4, `2 ms`, `2×` BW).
  - **Moon / Europa / Mimas (`TidallyLockedMoon`, 11 relays):** Fixed near-side `L1` (auto far-side `L2`) + `L4`/`L5` (`±60°`) around parent planet + keyhole-safe `Walker(8/2/1)` low-orbit constellation.
  - **Vulcan & Venus (`MovingLagrangePlanet`, 12 relays):** No fixed GEO — 4 moving day/night star-planet Lagrange relays (`L1/L2/L4/L5`) above Vulcan's `8°` volcanic mask or Venus's `18°` sulfuric cloud cutoff + keyhole-safe `Walker(8/2/1)` constellation.
  - **Option A Lock Hysteresis & Storm Fade:** Locked dishes remain on their transponder until signal falls below `25%` or below mask (passing satellites never hijack lock). Storms attenuate RF propagation; higher `Setting` watts provide up to `+14%` storm fade margin.
- **Cold-Start TLE Almanac Sync & 7-Day Rolling Cache (`SATL|`):** Public celestial anchors (`GEO-ALPHA` on Mars; `Lagrange L1–L5` on Moons/Vulcan/Venus) are always known. Locking any claimed dish onto any relay for `4.0 s` downloads the **7-day (`8,400 s`) Orbital Almanac**, unlocking live `IGSO` and `Walker LEO` telemetry across the resizable **Polar Sky Radar**, Almanac table, and IC10 racks (continuously refreshed by any active lock so storms and outages never deadlock tracking).

### 3.7 Tiered Firewall / Crypto Modules (`ItemMsrFirewallModule`, `T2–T4`) & `1U Firewall Appliance`
| Tier | Trim | Prefab | Inspected Throughput | Max VLANs | Max Tunnels | Crypto/L2 Overhead | Idle / Load Power |
|---|---|---|---|---|---|---|---|
| **T1** | Black | `ItemMsrFirewallModule` *(Start, stack 1)* | **4 Gbps** | `4` | `1` | `1.40×` | `8 W / 18 W` |
| **T2** | Gray | `ItemMsrFirewallModuleT2` *(`NetworkT2`, stack 4)* | **15 Gbps** | `8` | `2` | `1.30×` | `12 W / 28 W` |
| **T3** | Copper | `ItemMsrFirewallModuleT3` *(`NetworkT3`, stack 4)* | **50 Gbps** | `12` | `4` | `1.20×` | `18 W / 44 W` |
| **T4** | Gold | `ItemMsrFirewallModuleT4` *(`NetworkT4`, stack 4)* | **160 Gbps** | `16` | `8` | `1.10×` | `26 W / 68 W` |

- **Inspection Throughput & Crypto Physics (`MsrNetworkFabricMath.EvaluateFirewallInspection`):** North-South WAN traffic passes through deep-packet inspection (`0 ms` up to `75%` load, smooth quadratic ramp to `22 ms` at `100%`, WAN throttling & up to `85 ms` latency above `100%`). Encrypted L2 & Multi-Site Tunnel traffic multiplies effective inspection load by the module's crypto overhead (`1.40×` at T1 down to `1.10×` at T4).
- **Shared Perimeter vs. Dedicated 1:1 Enclave (`StructureMsrFirewallAppliance1U`):** Each `1U Firewall Appliance` (`2` Firewall bays, chassis-owned `IMsrFirewallEndpoint` policy) runs in either:
  - **`Shared` Mode:** Pools inspected Gbps, VLANs, and tunnel slots across standard contracts, hosts **35 m Wireless Laptop Roaming & PIN**, and terminates **Multi-Site WAN Tunnels**. Mounting `2+` Shared Firewalls across distinct Racks forms an **Active/Active HA Pair** (`0 s` failover).
  - **`Dedicated 1:1 Enclave` Mode:** Exclusively bound (`1:1`) to a VIP/strict contract (**Black-Box Defense**, **T3–T4 Financial Trading**, or **Dedicated Group** private-cloud lease) via the Contract Onboarding modal's **`Dedicated FW`** picker; auto-releases on contract completion/termination.
- **Per-Enclave Black-Box L2 Air-Gap:** Setting **PIN ON + Wireless OFF** on a **Dedicated `1U Firewall Appliance`** satisfies **Level 2 Hardened Black-Box** for its bound contract **without** forcing Wireless Laptop access off on the site's Shared Firewalls!
- **Hosting Security Tiers & Weakest-Link Bridged Rule:**
  - **Level 0 (`AirGappedUnprotected`):** No online Firewall installed. Qualifies for standard Cloud, Sim, Archival, Media, Render, and AI contracts.
  - **Level 1 (`EncryptedPerimeter`):** Online Firewall with `PIN ON` (required for **Financial Trading** contracts).
  - **Level 2 (`HardenedBlackBox`):** Online Firewall with **PIN ON + Wireless OFF** (either per-enclave on a Dedicated Firewall or across all Shared Firewalls on the wing). On Shared pools, weakest-link enforcement still flags any wireless-enabled Shared Firewall bridged onto a hardened Shared wing.

### 3.8 Server Diagnostic Tablet Cartridge (`ItemMsrDiagnosticCartridge` — Tablet / Advanced Tablet / Tablet Dock)
- **Recipe & Slot:** Craftable at the Tier 1 Electronics Printer (`8 s`, `750 J`, `6 Silicon · 4 Copper · 2 Gold`), native `Slot.Class.Cartridge` compatible with `ItemTablet`, dual-slot `ItemAdvancedTablet`, and `ApplianceTabletDock` (`MsrDiagnosticCartridge`, `MsrTabletDiagScreenView`).
- **Aim-to-Inspect Live Telemetry:** Point at any `12U` Rack, `1U/2U` Compute Server, individual `4U` Compute Blade (`B1–B8` via per-bay targeting), `4U` Blade Enclosure, `2U` Storage Server, `1U` Network Chassis, or Workbench/Portable unit (`4.5 s` sticky hold; scroll wheel debounced at `0.14 s` switches pages across **Vitals & Faults**, **Workloads & VMs**, and **Hardware Bays**).
- **Standby Locate & Wireless Rangefinder:** When not locked onto a unit, lists active **UID Locate Beacons** with live distance in meters (`m`) and nearby wireless Firewalls within `<= 35 m`, rendered on a pooled `4 Hz` zero-GC `360 × 280` canvas.

### 3.9 Multi-Screen NOC Wallboard Motherboards (`Computer` & `Laptop` — 3 Cards)
All 3 motherboards are Tier-1 Electronics Printer blueprints (`Slot.Class.Motherboard`), share `MsrMotherboardSaveData` + full Multiplayer RPC & Wireless Laptop Bridge support, and run staggered `0.75 s` zero-GC wallboard refreshes (`MsrMonitorWallboardView`):
- **`ItemMsrRackControlMotherboard` *(Orange — NOC Command & Alerts)*:** Deduplicated network header, `L0/L1/L2` security pill, 20-tier operational verdict badge, 4 strictly equal-width KPI cards (`REVENUE`, `WORKLOADS`, `ACTIVE R&D`, `SITE INFRA`), prioritized Active Incidents & `MSR-VE` Clusters board, and live site-load footer.
- **`ItemMsrMonitoringMotherboard` *(Cyan — Live Telemetry & Thermal)*:** 5 full-width color-coded site utilization bars (`CPU`, `RAM`, `GPU`, `SAN`, `WAN`), auto-sorted Rack Thermal & Power Watchlist (faulted → hottest → highest load), and direct **`OPEN MONITORING TAB`** + **`TELEMETRY CHARTS`** launch buttons.
- **`ItemMsrOperationsMotherboard` *(Violet — Economy, Contracts & R&D)*:** 3 economy/market ticker cards (`REVENUE RATE`, `TREASURY`, `SOLAR MARKET`), dual-slot active R&D Lab progress cards (`RP/s`, ETA, Clean Cert %, Scale-Out Advisor), urgency-sorted active client contracts, and direct **`OPEN RESEARCH LAB`** + **`OPEN CONTRACTS`** launch buttons.

---

## 4. Per-Component Power, Thermal Simulation, Pilot Lamps & IC10 Pins

100% of each Rack's live electrical power is computed directly **per installed component** (`CPU`, `RAM`, `GPU`, `SSD I/O`, `LAN`, `WAN`, `Firewall`) from its live utilization (`IdleWatts -> LoadWatts`) and injected as real thermal energy (`Joules/sec`) into the Stationeers `Atmosphere` at the Rack's cell. Rack `LoadFactor` (driving fan audio, status LEDs, and the IC10 `Ratio` pin) derives directly from `(CurrentWatts - IdleWatts) / (PeakLoadWatts - IdleWatts)`.

### Sealed-Room & Pressure Interlock Curve (`MsrRackThermalSim.cs`)
- **Enclosed Sealed Room Required (`NoRoom`):** Racks must be inside an enclosed Stationeers Room (outdoors / breached rooms halt servers immediately to prevent vacuum/outdoor cooling exploits).
- **Built-In Rack PSU Hold-Up (`3.0 s` Ride-Through):** Every `12U Server Rack` retains `3.0 s` of capacitor hold-up while switched ON (recharging at `0.5×` speed over `6.0 s` of steady power) to immunize running VMs, Strict Batch runs, HA quorum, and audio against Stationeers' 1–3 tick `CableNetwork.Merge` power dips — while flipping `OnOff` OFF or hitting thermal/pressure halts still drops immediately (`0 s`).
- **Full Convection (`>= 80 kPa`):** `100%` forced-air cooling efficiency.
- **Degraded Convection (`50–80 kPa`):** Drops linearly down to `40%` efficiency.
- **Thin Air Warning (`20–50 kPa`):** Collapses quadratically down to `7%` efficiency — loaded racks heat rapidly.
- **Low-Pressure Safety Interlock (`< 20 kPa`, recovers `>= 22 kPa`):** Hard interlock halts servers (`LowPressure`) until the room is repressurized.

### Rack Thermal States & Front Header Pilot Lamps
| Chassis Temp | Status | Compute Effect | Rack Header Pilot Lamps |
|---|---|---|---|
| **`< 45 °C`** | **Nominal** | `100%` performance | **Cyan (Busy)** lit when workloads active · Amber OFF · Red OFF |
| **`45–60 °C`** | **Warm Warning** | `100%` performance (early warning to add cooling) | **Amber (Thermal)** lit · Cyan reflects workload |
| **`60–75 °C`** | **Thermal Throttling** | Single-application `PerformanceScale` (`100% -> 40%`) scales delivered CPU/GPU clocks and component heat | **Amber (Thermal)** lit · Console thermal alert |
| **`> 75 °C`** | **Thermal Shutdown** | Workloads halted to prevent meltdown until cooled below `60 °C` | **Red (Error)** lit + Amber lit |

### Rack & WAN Router IC10 Logic Pins & `LogicStack` Internal Memory (`StructureMsrRack12U`, `StructureMsrWanRouter1U`)
- **Writable:** `On` (rack cabinet power), `SignalID` (`1..ActiveRelayCount`, defaults to `#1` public anchor).
- **Read-Only:** `Power`, `PowerActual`, `RequiredPower`, `Temperature` (chassis K), `Ratio` (watt-derived `0–1` load), `Error` (`1` on thermal/env/power/hosted-SLA fault), `Setting` (worst hosted contract SLA % `0–100`), `Mode` (`0` OK, `1` Off/Unpowered, `2` No Room/Low Air, `3` Throttling, `4` Overheat, `5` SLA Fault), `Horizontal` (`0–360°` world azimuth for selected `SignalID`), `Vertical` (`0–180°` world zenith; `<90°` above horizon; returns `180°` for unsynced IGSO/LEO before TLE sync), `SignalStrength` (`0–100%` site Dish RF signal), and `StackSize` (`16` = `128 B` Read-only).
- **Internal Memory (`16` packed `LogicStack` words via `get` + `ext`, documented natively in F1 Stationpedia via `LogicStack.FormatInstruction`):**
  - **Addresses `0..11`** (`OrbitalMemory.DeepRelay OP 1`, `LeoPlaneA OP 2`, `LeoPlaneB OP 3`; empty or unsynced IGSO/LEO slots = `0`): `0-7 OP_CODE (BYTE_8)` · `8-15 LOCKABLE (BOOL_8)` · `16-31 HORIZONTAL_X10 (USHORT_16)` · `32-47 VERTICAL_X10 (USHORT_16)`.
  - **Address `12`** (`OrbitalMemory.SiteUplink OP 4`): `0-7 OP_CODE` · `8-15 SIGNAL_PCT (BYTE_8)` · `16-23 SKY_RF_PCT (BYTE_8)` · `24-31 STORM_ACTIVE (BOOL_8)` · `32-47 DISH_GBPS_X10 (USHORT_16)`.
  - **Address `13`** (`OrbitalMemory.PlanetProfile OP 5`): `0-7 OP_CODE` · `8-15 RELAY_COUNT (BYTE_8)` · `16-23 HORIZON_MASK (BYTE_8)` · `24-31 MAX_VERTICAL (BYTE_8 = 90 - Mask)`.

*No random RNG hardware failures yet: every alert traces back to real Stationeers power, atmosphere pressure, cooling, SAN space, security, or hardware capacity engineering.*

---

## 5. The 8 Hosting Paths (Mix Any or Build All)

Players are **never locked** into a single specialization. Each of the **8 Hosting Paths** has an independent **Sector Reputation Track (`Rank 1 → Rank 4`)** where higher ranks unlock higher-paying contracts and feed continuous additive Reputation **Standing Yield (`1.00×–1.12×`, `+3%` w/ T4 FW, capped at `1.50×` combined with Market Rate)**, and each contract maps to one of **4 Workload Archetypes** (`LatencyCritical` `[LAT]`, `InteractiveBurst` `[INT]`, `ThroughputBatch` `[BAT]`, `StorageArchival` `[ARC]`). Players can run mixed workloads in one room early on, then expand into **20–75 racks** split across dedicated Data Cable networks linked together into one `MSR-VE` Console via multi-site WAN tunnels.

| # | Hosting Path | Workload Mode | Primary Bottleneck | Secondary Requirements | Distinct Gameplay Identity |
|---|---|---|---|---|---|
| **1** | **Cloud Provider (VMs)** | Continuous SLA (`[INT]`) | **Balanced CPU + ECC RAM** | Moderate SAN Storage, LAN, WAN | Bread-and-butter starter path. Many small/medium VMs packed efficiently across Compute Servers; rewards clean bin-packing and steady uptime. |
| **2** | **Scientific & Terraforming Simulations** | **Batch Jobs** (`[BAT]`) | **Heavy CPU + High RAM** | Fast SAN scratch I/O (`GB/s`) | Burst power & heat spikes while jobs compute, dropping to idle between runs. Rewards high CPU clock rates and thermal headroom for `+12%` Express bonuses. |
| **3** | **Off-World Archival / Cold Storage** | Continuous SLA (`[ARC]`) | **Massive SSD Capacity (`TB`)** | Minimal CPU/RAM (1 small index node), steady WAN | **Cool & ultra-dense.** Full racks of 8-bay Storage Servers draw only `~0.75 kW/rack`, tolerating CPU overcommit while staying sensitive to SAN I/O wait & `SAN FULL`. |
| **4** | **AI Training & Hosting** | **Batch (`[BAT]`) + SLA (`[INT]`)** | **Extreme GPU (`Cores × GHz` + `VRAM`)** | High RAM + Fast SSD I/O (`GB/s`) + High LAN Fabric | **The Thermal Boss.** Quad-GPU systems push `~4.45 kW/rack` and test your AC & radiator engineering. Highest credit payouts in the mod. |
| **5** | **Interplanetary Trading / Financial Nodes** | Continuous SLA (`99.9%` `[LAT]`) | **Low-Latency WAN (`T2+/T3+`) + Fast CPU GHz** | **Firewall (PIN ON)** + Fast SSD I/O (`GB/s`) | Zero tolerance for thermal throttling, clock overrun, or scheduling delay (`ms`). Rewards Host Pinning, chilled rooms, and low-latency optical WAN upgrades. |
| **6** | **Media / VR / Colony Entertainment Hosting** | Continuous SLA (`[INT]`) | **Massive WAN Bandwidth (`Gbps`)** | Large + Fast Storage (`TB` + `GB/s`), strong LAN | Network-edge path. Dedicated 1U Network Chassis stacked with WAN Uplink Modules streaming huge volumes out of All-Flash Storage arrays. |
| **7** | **CAD & Blueprint Rendering Farms** | **Batch Jobs** (`[BAT]`) | **GPU `Cores × GHz` + CPU** *(modest VRAM)* | Medium Storage + Medium WAN | Mid-game GPU stepping stone where T1/T2 GPUs earn strong returns on punchy render deadlines before building T3/T4 VRAM AI clusters. |
| **8** | **Encrypted / "Black Box" Defense Hosting** | Continuous SLA + Classified Batch (`[LAT]`/`[BAT]`) | **Balanced High-Tier Compute + Storage** | **Hardened Security L2:** Firewall + **PIN ON** + **Wireless OFF (Air-Gapped)** | High-security specialty tying directly into the Firewall Module & `AirGapEnclave` VLANs. Supports hardened `L2 ↔ L2` multi-site WAN migration between isolated vaults. |

---

## 6. `MSR-VE` Clusters, VLANs, 3-Node HA, Maintenance Mode & Multi-Site Tunnels

To scale cleanly from a starter rack to **20–75 racks**, players organize **1U / 2U Compute Servers**, **seated Compute Blades (`S1` / `G1` / `H2`)**, and **2U Storage Servers** into named **`MSR-VE` Clusters** inside the Console's **`MSR-VE`** Explorer Tree (or inline on any unit — including bulk **"Assign All Blades to Group"** — in **`Hardware`**):

- **What belongs in an `MSR-VE` Cluster:** **1U/2U Compute Servers**, individual seated **Compute Blades**, and **2U Storage Servers** (`GroupName` persists across Workbench packing/unpacking and blade hot-swapping), alongside **Cluster Role** (`Production` vs. `R&D Lab`), per-host **Role Affinity** (`Any`, `Control & Latency`, `Data & DB`, `Compute & Batch`), placement policies, HA rules, and SAN thin-provisioning ratios. **Enterprise Networking Appliances (`1U Access Switch`, `2U Core Switch`, `1U WAN Edge Router`, `1U Firewall Appliance`, `1U Starter Network Chassis`)** and **Site-Wide VLANs (`MsrSiteNetworkConfig`)** operate at the Data Cable site level inside **`MSR-VE -> Network & SDN`** via the interactive **5-Layer Pipeline Strip** (`Satellite Dishes -> WAN Routers -> Firewalls -> Core Spine -> Access Leaf`).
- **5-Layer Spine-Leaf Switching & Starter Direct-Link Bypass (`MsrNetworkFabricMath` / `MsrSiteEnterpriseFabric`):**
  - **Starter Direct-Link Bypass & Legacy Grace:** Small wings (`<= 1` Access Switch + `<= 1` Firewall) and pure `1U Starter Network Chassis` sites need **`0` Core Switches**. Starter Chassis supports T1 Shared contracts forever and keeps pre-overhaul active T2–T4 contracts alive under `IsLegacyNetworkGrace`; accepting *new* T2–T4 or VIP Dedicated-Firewall contracts requires enterprise appliances.
  - **Spine-Leaf Core Scale-Out:** Required when a site runs `2+` Access Switches, `2+` Firewalls, a `4U` Blade Enclosure alongside Access Switches, or `2+` Blade Enclosures. Every enterprise Access Switch, populated `4U` Blade Enclosure, and enterprise Firewall consumes `1` primary Core Trunk (or `2` across Dual-Spine Cores for `0 s` Active/Active HA). Same-switch Compute ↔ SAN traffic stays local (`0` Core backplane load); cross-switch SAN, HA mirroring, ZFS Replication, vMotion, and North-South WAN traverse Core backplanes.
- **Strict Single-Host RAM/VRAM Bin-Packing, DRS, Visible Pin/Unpin & Non-Maintenance Live Migration:** Every VM must fit within a single physical Compute host's **1:1 ECC RAM** and **1:1 GPU VRAM** limits, while CPU/GPU cores and MHz time-slice across co-resident workloads (`HostCpuDelayMs` & `HostGpuDelayMs`). New clusters default to **`2:1` vCPU Overcommit**, **`Manual`** placement until Tier 2 R&D **`Auto-DRS`** unlocks (plus **`Balanced`** / **`Consolidated`** / **`AutoLatencyAware`** modes and manual **`Rebalance Now`**), and **`1:1 Thick`** SAN, with **`4:1–6:1` Overcommit** and **`SAN Thin Provisioning (1.5:1 / 2:1 / 3:1)`** under Advanced Hypervisor Policies. Every Customer VM row exposes 1-click **`PIN x`** unpinning and **`Move`** host migration, and every Compute Host exposes **`Migrate VMs Off Host`** (`MsrHostMigratePopup`: auto-distribute to peers, migrate to a specific peer, or `Unpin All on Host`) without entering Maintenance Mode.
- **Site-Wide VLANs (`MsrSiteNetworkConfig` / `MsrVlanConfig`):** Every Site starts with **`VLAN 1 — Default`** and supports up to `16` Site-wide 802.1Q VLANs shared across all clusters (`SVLAN|` saves, auto-migrating legacy per-cluster `VLAN|` records). Custom VLANs expose 3 tactical levers: **Routing Mode** (`PublicWan`, `FirewallPin`, `AirGapEnclave`, `InternalSanOnly`), **Tenancy Policy** (`SharedMultiTenant` vs. `SingleClientIsolated`), and **Site-Wide WAN QoS Cap (`%`)** enforced before WAN saturation so bulk transfers never starve priority SLA VLANs. Contracts can be **re-tagged live** to another Site VLAN on the same cluster with zero SAN copy.
- **3-Node Quorum HA Failover (`MsrClusterHaPolicy.AutoQuorum`):** A `1`-host cluster runs standalone without automatic failover; `2` hosts enable zero-downtime manual migration and evacuation; **`3+` hosts** maintain automatic quorum HA failover (and split-quorum recovery) if a host overheats, loses power, or drops unexpectedly.
- **Graceful Host Maintenance Mode vs. Reckless Live-Pull (`MsrHostMaintenanceState`):** Put any host into `Draining -> InMaintenance` (amber chassis maintenance LED) to cleanly shut down VMs on `1`-host clusters or live-migrate VMs zero-downtime on `2+` hosts before Wrench/Screwdriver hardware removal. Pulling a live host ungracefully shows a live warning tooltip and incurs crash penalties + dirty recovery; `2U Storage Servers` also guard SSD hot-pulls that would push pooled capacity into `SAN FULL`.
- **Encrypted Multi-Site WAN Tunnels (`MsrSiteTunnelService`):** Pair separate Data Cable site networks into one unified `MSR-VE` Console via Firewall `Network ID + PIN` (`L1↔L1` and `L2↔L2` hardening with `AuthEpoch` revocation), live-migrate contracts across sites via the **Onboarding / Migration** workbench and `MSR-VE`, and unlink tunnels directly from `Datacenter Overview`, the remote site's `Network & SDN` bar, or `Multi-Site Tunnels`.
- **SAN Thin Provisioning & `SAN FULL` Greed Penalty:** Overselling virtual SAN quotas beyond physical SSD space fires **`SAN HIGH`** alerts at `>= 85%` physical usage when oversubscribed and triggers Severe **`SAN FULL`** exhaustion at `100%` physical usage (blocking growth/downloads while keeping accelerated compaction and outgoing evacuations open).

---

## 7. Living VMs, Compute Physics, Fixed-Term Contracts & Global Market

1. **Unified Living Workload Director (`MsrWorkloadDirector`), 5 Virtual Devices & 7 VM Classes (`CTL`, `APP`, `MEM`, `STO`, `NET`, `HPC`, `GPU`):**
   - Replaces disconnected sine oscillators with a deterministic pure-C# **9-phase semi-Markov Workload Director** (`Baseline`, `QuietLull`, `TrafficSurge`, `WriteIngest`, `ReadScan`, `ComputeEpoch`, `Checkpoint`, `OltpBurst`, `Housekeeping`) driving coherent `(WAN, CPU, GPU, RAM, SAN Read, SAN Write)` envelopes together with tier propagation lag (`Edge -> App -> DB -> SAN`), Ornstein-Uhlenbeck `iostat` micro-jitter, per-VM micro-life beats (`CronHeartbeat`, `CacheWarm`, `HotShard`), and exact 64-step stationary normalization preserving revenue neutrality (`[0.97, 1.03]`).
   - Each VM simulates **`vCPU`**, sticky asymmetric Linux **`vRAM`** (fast `4 s` allocation climb, slow `60 s` page-cache retention, crisp `6 s` `Housekeeping` reclaim above a `1.5–2 GB` Guest OS floor under strict `1:1` reservation), optional **`vGPU`** (`Light` / `Medium` / `Heavy` duty tiers on `pGPU` cores + `VRAM`), write-driven **`vDisk`** (`LiveStorageReadGBps` / `LiveStorageWriteGBps` + contract-level `LiveExtraStorageTb`, soft-capped at `95%` quota and organically balanced near `~55%` by `Housekeeping`), and **`vNIC`** (`DemandWanGbps` / `LiveWanGbps` & east-west `LiveLanGbps`).
   - **Coupled Solar-System Calendar & Diurnal Phase-Bias:** Built on `OrbitalSimulation.TimeOfDay` (`DAY` / `NIGHT` / `24/7`, `0.55×–1.15×` daily swing) plus mean-preserving diurnal & calendar phase-bias (e.g., `DayPeak` `CloudVms` surges midday and runs 2 AM `Housekeeping` vacuums; `OffPeak` `ColdStorage` runs nighttime `WriteIngest`/`ReadScan` windows; month-end & weekend surges) anchored to a **`20`-minute Contract Day** (`1,200 s`).
2. **Unified CPU/GPU Clock Scaling, Scheduling Delay, SAN `iowait` Backpressure & Batch Campaigns (`MsrComputePhysics` / `MsrWorkloadDirector` / `MsrWorkloadSlaEvaluator`):**
   - Evaluates per-VM `coreSpeedRatio` against tier reference clocks (`CPU: 2.4 / 3.0 / 3.7 / 4.4 GHz`; `GPU: 1.5 / 2.2 / 3.0 / 3.8 GHz`), applying single-core cycle stretch (`ClockOverrunDelayMs`), physical core ceilings (`Clock bottleneck`), closed-form host scheduling delay (`HostCpuDelayMs`, `HostGpuDelayMs`), and `GroupSanIoDelayMs` across the 4 workload archetypes (`LatencyCritical`, `InteractiveBurst`, `ThroughputBatch`, `StorageArchival`).
   - **SAN & HA-LAN `iowait` Backpressure (`LiveIoWaitFrac`):** Strictly `0%` stall on healthy pools (`<= 5 ms` delay); above `5 ms`, EWMA-smoothed (`tau = 2 s`) `iowait` scales down delivered VM CPU/GPU MHz, watts, and Batch speed (weighted by VM class sensitivity, coordinated via `Math.Min` so `InteractiveBurst` is never double-penalized), with Monitoring triage distinguishing VDEV queue/CoW lag from Stage 3 HA Sync LAN lag.
   - **High-Stakes Batch Campaigns:** Tight WAN-calibrated deadlines (`1.25×–1.40×` margin) with pre-accept `Ingest · Compute · Upload vs. Deadline` breakdown, `20%` SAN checkpoint recovery vs. `STRICT NO-INT` instant failure (guarded by save-load/power-blip debounce), sustained `95–100%` heat soak, and `+12%` Express early-completion credit bonuses.
3. **4 Contract Sizes, Hardware-Footprint Pricing, Fixed-Term Leases (`3–50 Days`), Craftsmanship Loyalty Renewals vs. Churn (`V7` Saves):**
   - **Low (`3–8 VMs`)**, **Medium (`8–16 VMs`)**, and **High (`16–36 VMs`)** run on shared clusters across `3–50 Day` fixed terms; **Dedicated Group** leases (`25–50 Days`, `Monthly` cadence, Tier 2–4, scaling from `6 hosts / 160 pCPU` at T2 to `12 hosts / 1,152 pCPU` and up to `54` VMs / `8,000 TB` SAN at T4) claim an entire `MSR-VE` Cluster + `SingleClientIsolated` VLAN exclusively with live **Minimum Hardware Floors** and autonomous VM/SAN scaling. All offers are priced directly from their committed physical hardware footprint (`ComputeAnchoredHourlyRateCrHr`) with strictly monotonic silicon tier multipliers (`1.00× / 1.04× / 1.08× / 1.12×`), bounded risk premiums (`<= +32%`), and scale margins (`+6% / +14% / +22%`).
   - **Locked Market Rates, Additive Rate Cap, Clean Dividends, Maturity & Craftsmanship Renewals (`TermCleanDeliverySec`):** Fixed-term contracts lock the **Global Market** multiplier (`0.80×–1.22×`, `12`-event Solar-System catalog + multi-harmonic per-path waves, tracked in a `28`-day / `56` half-day history ring buffer) at signing, combined **additively** (`CombineRateMultipliers`, capped at **`1.50×`**) with Reputation **Standing Yield (`1.00×–1.12×` at `1,000 XP`, `+3%` w/ T4 FW)** — plus **`+3%`** Clean-Statement SLA Dividends & Standing XP (`Daily` / `Weekly` / `Monthly` at `>= 95%` uptime) and **`+8%`** Term Completion Bonuses. Tracking clean delivery ticks (`TermCleanRatio` persisted in `CON|` `p[95]`, `V7` backward-compatible) directly drives renewal standing: **`>= 95%` Clean** earns a **Loyalty Renewal Premium (`+4%–+8%` above spot, clamped `<= 1.32×`)** and `20%` faster Scale-Up Change Orders; **`75–95%`** renews at standard spot; **`60–75%`** triggers a **`-10%` Discounted Renewal** with upsells paused; **`< 60%`** causes the client to **decline renewal (`WillExpire`)** cleanly at maturity. Breaking fixed terms early incurs a prorated buyout & Reputation loss.
4. **Hybrid Metered SLA Cloud Billing (`20% Reserved + 80% Live Usage`), Demand-vs-Delivery & Contract Fit UI:**
   - Continuous SLA & Dedicated contracts settle using a time-weighted dimensionless `UsageIndex` (`[0.25×, 1.30×]`) across per-Hosting-Path resource weights (burst-inclusive, diurnal-mean-normalized baselines; midpoint fleet baselines on Dedicated leases), displayed as an exact 5-line **Live Metered Bill** (`Reserved`, `Compute`, `GPU`, `SAN`, `Network`) paired with **Client Demand vs. Your Delivery** (`DemandUsageIndex`, `DeliveryEfficiency01`, and `LostCrHrToBottlenecks`) so operators can tell normal client lulls apart from revenue lost to hardware bottlenecks.
   - **Pre-Accept & Live Visibility:** Offer RFPs display factual **Workload Behavior** signatures (R/W wear character, Day/Night rhythm) without spoilers, while active contracts surface a 4-row **Hardware Fit Scorecard** (Live Activity domain label, Compute Fit, Storage & Wear Fit, and Term Standing with 1-click jumps to offending hosts/zpools). Fixed-work **Batch Campaigns** pay fixed rewards (+ optional `+12%` Express bonus).
5. **Three-Tier SLA Fault Severity, Stationeers-Paced Breach Windows, Debt & Offboarding:**
   - **Nominal** recovers at **`+0.50%/s` (`+30%/min`)** toward `100%`; **Mild Trouble** on Standard SLAs converges `SlaHealth` (`0.08%/s`) toward an **`85%` floor** (paying partial metered `Cr/hr` whenever `SlaHealth >= 80%`); **Severe Faults** (`Offline` VMs, Dedicated Floor breaches, `SAN FULL`, zero LAN switches, WAN shortfall, Security/VLAN isolation violation, severe throttling/contention, or any throttling/contention on Strict/Black-Box) immediately pause pay (`0 Cr/hr`) and drain SLA at **`0.10%/s`** (~16m 40s Standard) or **`0.18%/s`** (~9m 15s Strict) with live `Breach ~Xm Ys` ETAs, giving players realistic time to print/swap parts or fix cooling before incurring breach fines (`SLA DEBT` payable from Credit Cards) and Reputation loss.
   - Ending an SLA contract before maturity serves a **Notice Period** (`T1: 5m`, `T2: 7m`, `T3: 9m`, `T4: 12m`) plus prorated early-break buyout (or zero penalty when letting maturity/renewal expire). Initial/expansion downloads transfer at `min(WAN GB/s, SAN Write GB/s)`.
6. **12 Official Stationeers Factions, 200 XML Contracts & 36 Story Arc Chapters (`Simulation/Contracts/`):**
   - All commercial contracts and 3-stage Story Arcs are authored in forward-compatible `SchemaVersion="1"` XML packs (`mod/Contracts/factions.xml`, `story_arcs.xml`, `contracts.xml` with embedded DLL fallback): **`164` commercial contracts** (including **`24` Stationeers-humor satire tenders**) + **`36` sequential 3-stage Faction Story Arc chapters** across all **12 official Stationeers Factions** (`ODA`, `Xigo`, `Hiiragi`, `Sinotai`, `ExMin`, `Recurso Espaciais`, `Agrizero`, `Asura Biomedia`, `TK Systems`, `CHAC`, `GeFabrik`, `Norsec`), persisted via `STORY|` records.
   - Players and modders can extend or override contracts via `BepInEx/config/ModularServerRack/Contracts/*.xml` or sibling Workshop packs (`<Mod>/ModularServerRackContracts/*.xml`) and hot-reload live via **`Reload XML Packs`** (see [CUSTOM_CONTRACTS.md](CUSTOM_CONTRACTS.md)).
7. **Organic Rolling Tender Board & Strict Dual-Gate `T1–T4` Progression (`MsrTenderBoardService`, `MsrContractTierGate`):**
   - Replaces manual Refresh-button rerolling with `14–18` live tenders on staggered `20–55 min` bidding windows (`1` fresh tender arriving every `3–4 min`, or `60–95 s` catch-up when below `10`, persisted via `TBRD|`; manual reroll is Creative-only).
   - Enforces **Strict Dual-Gate Tier Access** (`T1` always open; `T2`/`T3`/`T4` each require `>= 1` unlocked Hardware R&D node of that tier AND `Path Rank N` OR `3/8/15` completed contracts + `200/700/1,600` total XP; `Creative` unlocks `T1–T4`). Crossing into a new tier triggers an instant `<= 10 s` tender arrival nudge, and `T1` boards remain free of `High` / `DedicatedGroup` / `T2+` leaks.
8. **Native Stationeers World Difficulty Scaling (`MsrDifficultyProfile`):**
   - Reads `DifficultySetting.Current` (`Creative`, `Easy`, `Normal`, `Stationeer`) and composes multiplicatively with `MsrConfig` sliders across R&D speed (`10× / 1.75× / 1.0× / 0.67×`), payouts (`5× / 1.60× / 1.0× / 0.75×`), Batch & Qualification Trial duration (`0.20× / 0.75× / 1.0× / 1.45×`), SLA decay (`0.25× / 0.65× / 1.0× / 1.35×`), Reputation XP (`5× / 1.50× / 1.0× / 0.75×`), and Orbital Freight unit prices (`0.25× / 0.75× / 1.0× / 1.25×`).

---

## 8. Living R&D Labs & 4-Track, 19-Node Tech Tree (`V7` Saves)

Players start with **Tier 1 blueprints only** in the Electronics Printer (`T2–T4` recipes unlock **live** in every Electronics Printer upon Lab Verification; **Tier 3–4** parts also require the **Electronics Printer Tier Two Mod**).

- **Dedicated `R&D Lab` Cluster Role & Zero-Rob WAN:** Convert idle clusters from `Production` to **`R&D Lab`** in `Research -> R&D Lab Clusters` (mutual exclusion keeps commercial contracts and research strictly separated). Lab transfers draw strictly from unused WAN headroom up to the player's **`Lab WAN Cap`** (`10%–75%`, default `25%`), never robbing active Contracts or migrations.
- **4-Phase Research Pipeline, Seed Grants & Clean Certification:**
  1. **Phase 1 — `Downloading` (`WAN → R&D SAN`):** Pulls seed datasets over unused WAN headroom.
  2. **Phase 2 — `Computing + Living Lab Fleets` (`<= 96` VMs/Project):** Spawns realistic multi-stage Core + Coupled Pod Sweep VMs (`rd-ctrl`, `rd-db`, `rd-sim`, `rd-gpu`, `rd-bench`, etc.) filling R&D Lab hosts up to strict `1:1` physical headroom while accumulating telemetry datasets on R&D SAN. `Standard (1.0×)` runs free (`0 Cr`), while players may optionally fund **Grant Boosters** (`Funded 1.0× Base` for `1.30× RP / -20% SAN`, `Accelerated 2.0× Base` for `1.65× RP / -35% SAN`) and maintain `>= 75%` low-delay **Clean Certification** for Standing XP (`+20%` Credit rebates on paid grants).
  3. **Phase 3 — `Uploading to Lab` (`R&D SAN → WAN`):** Transmits distilled telemetry to the Orbital Verification Lab and frees temporary SAN scratch space automatically.
  4. **Phase 4 — `Orbital Lab Verification`:** Independent off-world verification frees local R&D Lab racks immediately and unlocks blueprints / Firmware ROI live.
- **4 Tracks, 19 Nodes (`MsrResearchEngine.cs`):**
  - **Track 1 — Silicon:** `CPU + RAM T2` · `GPU T2` · `CPU/RAM/GPU T3` · `CPU/RAM/GPU T4`
  - **Track 2 — Chassis & Blades:** `4U Blades + S1 (T2)` · `Blade G1 GPU (T2)` · `Heavy Blade H2 (T3)` *(+ reserved Endgame Chassis slot)*
  - **Track 3 — SAN & Carrier Fabric:** `SSD T2–T4` · `LAN + WAN + Firewall T2–T4` *(empty `2U Core Switch` chassis is available at Day 1 / Tier 1)*
  - **Track 4 — MSR-VE Firmware (Permanent ROI & Host-Level Storage HA):** `Auto-DRS (T2)` · `SAN Deduplication (T2)` (`-12%` vDisk growth / `+25%` compaction) · `ZFS Snapshots & Async Replication (T2)` (`Primary -> Replica` RPO `30/60/120 s`, `~4 s` Failover & LAN Restore) · `Low-Jitter Kernel (T3)` (`-20%` Host Delay + 2nd concurrent HW/SW Lab slot) · `Multi-Host HA Storage RF=2/3 (T3)` (`0.0 s` cross-host/rack blackout survival & `PWR-A/B/C` fault domains) · `Optical Tunnel Compression (T4)` (`+50%` WAN migration speed + `+3%` Standing Yield)
  - *Includes an interactive preview of the **4 upcoming Post-T4 Endgame Specialization Paths** right below the Tech Tree graph.*

---

## 9. Deterministic Orbital Freight & Route Commissioning (`Trading` Tab)

Connects the Datacenter directly into Stationeers' native **Landing Pads (`LandingPadCenter` / `LandingPadNetwork`)**, **Automated 3D Cargo Shuttles (`TraderShuttlePool`)**, **Pressurized Breathable Hangars**, **Vending Machines (`VendingMachine` / `VendingMachineRefrigerated`)**, and **Pad Gas Pipes (`LandingPadGas` / `LandingPadTankConnector`)** — eliminating RNG satellite-scan trading while keeping physical Stationeers smelting, crafting, piping, and hangar engineering front and center.

- **7 Official Stationeers Factions & 8 Route Commissioning Stages (`T1`–`T4`, `MsrTradingCatalog`):**
  1. **T1 · Recurso Espaciais** (*Manaus Manifest Backfill*) — Raw Bulk Ores & Common Ice (`3×3` Small Pad + `VendingMachine`).
  2. **T2 · ExMin** (*Sisyphus Belt Core Survey*) — Deep-Core Raw Rare Ores & Nitrice ONLY (zero pre-smelted alloys; `5×5` Medium Pad).
  3. **T2 · TK Systems & Xigo** (*Conveyor Routing & Index Sync*) — Chutes, Sorters, Stackers, Silos, Vending Kits, Bulk Building & Rations (`5×5` Medium Pad).
  4. **T3 · Agrizero Stage 1 & 2** (*Belt Bio-Dome Seed Qualification* → *Extremophile Genome Folding*) — All 15 Seed Packs, then Exotic Thermal Plants (`Endothermic`, `Thermogenic`, `Filter Fern`, `Alien Mushroom`, `Fertilized Egg`) & gene-spliced Super-Cultivars (`5×5` **Breathable Hangar** + **`VendingMachineRefrigerated`**).
  5. **T3 · Asura Biomedia** (*ReadyMed Clinical Archive Audit*) — Medical Supplies & Bio-Injectors (`5×5` **Breathable Hangar**, `L1` PIN trial).
  6. **T4 · Sinotai** (*Gigawatt Refinery Load-Balance*) — Bulk Gases & Cryo-Liquids (`100 mol` lots pumped directly into `LandingPadNetwork.Atmosphere` below a `45 MPa` safety cap; `6×6` Large Pad + Gas Pump/Tank Connector).
  7. **T4 · Norsec** (*Black-Box Fabricator Security Audit*) — Classified Rare Gear: Infinite Gas Filters, Full-Charge Nuclear Battery Cells & Heavy Rocket Engines (`6×6` Large Pad + **Hardened `L2`** enclave).
- **No Pad Required to Run Qualification Trials:** Trials deploy natively onto Production clusters via `MsrContractDeployPopup` (`CLEARANCE` badge, penalty-free abort, `0 Cr` cash payout / permanent Trade Clearance unlock). Physical Pad Size, Breathable Atmosphere, Refrigerated Vending, Gas Pump, and WAN Uplink gates are enforced live at Shuttle Dispatch.
- **Single-Unit Ordering, Orbital Transit & Auto Stack-Packing (`MsrFreightOrderPopup`, `MsrTradingEngine`):** Solid items are priced and ordered per single unit, packed automatically into Vending slots up to vanilla stack caps (`Small <= 10`, `Medium <= 30`, `Large <= 80` stacks), and fly an **`IN TRANSIT`** orbital burn (`45 s` / `75 s` / `110 s`) before de-orbiting and unloading stack-by-stack (compatible with live Vending → Chute → Silo → Furnace drainage) with **`VENDING FULL` / `HANGAR ATMOS` / `PIPE FULL`** pause alerts and `85%` Recall/timeout refunds (`TRUN|`, `TRDL|`, `TRLN|`, `TRHS|` persistence).

---

## 10. Implementation Status

All core Phase 2–3 systems plus Milestone A–E+, Living R&D Labs (`V7` saves), Site-Wide VLANs & `NET-XX` Non-Destructive Bridge Hold/Merge, Deterministic Orbital Freight & Route Commissioning (`Trading` tab + Hangar Control), 200 XML Contracts / 12 Official Factions / 36 Story Arcs / Organic Rolling Tender Board / Strict Dual-Gate `T1–T4` / Native World Difficulty Scaling, OpenZFS Storage Pools + Stage 2 ZFS Replication + Stage 3 Multi-Host HA (`RF=2`/`RF=3`), **Living Datacenter & OpenZFS Simulation Overhaul (Stages A & B)**, **Multi-Planet Satellite Dish WAN Uplinks & Celestial Scanner AR (Phase 1)**, **5-Layer Enterprise Networking & Security Overhaul (Phase 2: individual stackable appliances, dual-role LAN T1–T4, tiered Firewall T1–T4, Spine-Leaf Core HA, Access pinning & Dual-Homed HA, Per-Enclave Black-Box L2, interactive 5-Layer Pipeline UI & Dedicated FW onboarding picker)**, Neutral RFP / Sign-at-Your-Own-Risk onboarding, Monitoring Triage, `3.0 s` Rack PSU Hold-Up, the 3-Motherboard Multi-Screen Wallboard Suite, `ItemMsrDiagnosticCartridge`, `msr_uninstall` clean save-removal F3 command, `MsrPerfProfiler`, `tools/MeshPreview` (`57/57` validated meshes), real-XML `tools/SimBench` (`172` assertions, `0 B/tick` GC), and `tools/UiPreview` are **complete and live**. For remaining Milestone F–G features (Stage C `zpool scrub` & emergent ops events, Compute/Network wear, and Endgame `Platforms`), see [docs/ROADMAP.md](ROADMAP.md), [docs/CUSTOM_CONTRACTS.md](CUSTOM_CONTRACTS.md), and [CHANGELOG.md](../CHANGELOG.md).
