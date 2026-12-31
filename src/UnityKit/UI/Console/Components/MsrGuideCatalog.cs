using System;

namespace ModularServerRack.UI
{
    internal enum MsrGuideCategory
    {
        HardwareAndCooling = 0,
        ComputeAndHa       = 1,
        OpenZfsStorage     = 2,
        NetworkingAndSdn   = 3,
        ContractsAndMarket = 4,
        FreightAndResearch = 5
    }

    internal enum MsrGuideTopicId
    {
        None = 0,

        // Hardware & Cooling
        HardwareOverview,
        CoolingThermal,
        WallboardsAndIc10,

        // Compute, Virtualization & HA (MSR-VE)
        ClustersAndRoles,
        CpuOvercommitClocks,
        HaQuorumMaintenance,
        AutoDrsAndPinning,

        // OpenZFS Storage & SSD Endurance
        ZfsHierarchy,
        ZfsTopologies,
        ZfsCowAndThin,
        ZfsSparesAndResilver,
        ZfsDrainAndDrs,
        ZfsReplicationAndFailover,
        HaDistributedStorage,
        SsdSmartAndLottery,

        // Networking, VLANs & Security (SDN)
        NetLanWanBridge,
        NetSatelliteDishes,
        NetVlansAndQos,
        NetFirewallsTunnels,

        // Contracts, SLAs & Market Economy
        ContractsArchetypes,
        ContractsTermsMarket,
        ContractsBatchJobs,

        // Orbital Freight & Living R&D Labs
        TradingOrbitalFreight,
        ResearchLivingLabs
    }

    internal readonly struct MsrGuideSpecRow
    {
        public readonly string Label;
        public readonly string Value;

        public MsrGuideSpecRow(string label, string value)
        {
            Label = label;
            Value = value;
        }
    }

    internal sealed class MsrGuideTopic
    {
        public readonly MsrGuideTopicId Id;
        public readonly MsrGuideCategory Category;
        public readonly string Title;
        public readonly string ShortNavTitle;
        public readonly string Subtitle;
        public readonly string SearchKeywords;
        public readonly string WhatItIs;
        public readonly string WhyRealItDoesThis;
        public readonly MsrGuideSpecRow[] InGameSpecs;
        public readonly string FieldTip;
        public readonly MsrGuideTopicId[] RelatedTopics;

        public MsrGuideTopic(
            MsrGuideTopicId id,
            MsrGuideCategory category,
            string title,
            string shortNavTitle,
            string subtitle,
            string searchKeywords,
            string whatItIs,
            string whyRealItDoesThis,
            MsrGuideSpecRow[] inGameSpecs,
            string fieldTip,
            MsrGuideTopicId[] relatedTopics)
        {
            Id = id;
            Category = category;
            Title = title;
            ShortNavTitle = shortNavTitle;
            Subtitle = subtitle;
            SearchKeywords = searchKeywords;
            WhatItIs = whatItIs;
            WhyRealItDoesThis = whyRealItDoesThis;
            InGameSpecs = inGameSpecs ?? Array.Empty<MsrGuideSpecRow>();
            FieldTip = fieldTip;
            RelatedTopics = relatedTopics ?? Array.Empty<MsrGuideTopicId>();
        }
    }

    /// <summary>
    /// Built-in Datacenter Operations Handbook catalog explaining every real-world IT &amp; datacenter concept
    /// simulated in Modular Server Rack — what it is, why real engineers design it that way, and the exact in-game rules.
    /// </summary>
    internal static class MsrGuideCatalog
    {
        public static readonly MsrGuideCategory[] Categories =
        {
            MsrGuideCategory.HardwareAndCooling,
            MsrGuideCategory.ComputeAndHa,
            MsrGuideCategory.OpenZfsStorage,
            MsrGuideCategory.NetworkingAndSdn,
            MsrGuideCategory.ContractsAndMarket,
            MsrGuideCategory.FreightAndResearch
        };

        public static string GetCategoryTitle(MsrGuideCategory cat)
        {
            switch (cat)
            {
                case MsrGuideCategory.HardwareAndCooling: return "HARDWARE & COOLING";
                case MsrGuideCategory.ComputeAndHa:       return "COMPUTE, HA & DRS";
                case MsrGuideCategory.OpenZfsStorage:     return "OPENZFS STORAGE & SSDs";
                case MsrGuideCategory.NetworkingAndSdn:   return "NETWORKING, VLANS & SDN";
                case MsrGuideCategory.ContractsAndMarket: return "CONTRACTS & ECONOMY";
                case MsrGuideCategory.FreightAndResearch: return "FREIGHT & R&D LABS";
                default:                                  return "HANDBOOK";
            }
        }

        public static readonly MsrGuideTopic[] AllTopics =
        {
            // =================================================================
            // 1. HARDWARE & COOLING
            // =================================================================
            new MsrGuideTopic(
                MsrGuideTopicId.HardwareOverview,
                MsrGuideCategory.HardwareAndCooling,
                "12U Racks, Workbenches & 4U Blades",
                "Racks & 4U Blades",
                "Blind-mate rack backplanes, 1U/2U servers vs high-density hot-swap Compute Blades",
                "rack 12u 1u 2u 4u blade workbench enclosure psu holdup backplane s1 g1 h2",
                "A 12U Server Rack mounts any mix of 1U Compute, 2U Compute, 2U Storage (VDEV), 4U Blade Enclosures, 1U Starter Network Chassis, and Enterprise Network Appliances (1U Access Switch, 2U Core Switch, 1U WAN Edge Router, 1U Firewall Appliance) on standardized U-rails. Power and Data wire only to the rack cabinet itself and feed every server automatically through the rear blind-mate backplane.",
                "Real datacenters avoid rat's nests of individual power cords by routing redundant rack PDUs and blade midplanes directly into slide-in rails. Blade enclosures pack 8 independent server nodes into 4U by sharing cooling fans, PSUs, and an integrated switch — trading GPU expansion for extreme CPU/RAM rack density.",
                new[]
                {
                    new MsrGuideSpecRow("Rack Footprint", "12U rails (0.98 x 0.98 x 1.852 m) — clears 1.87 m ceilings"),
                    new MsrGuideSpecRow("PSU Hold-Up", "3.0 s capacitor ride-through prevents crashes on cable-edit blips"),
                    new MsrGuideSpecRow("1U / 2U Compute", "1U: 1 CPU, 4 RAM · 2U: 2 CPU, 8 RAM, 4 GPU (built on Workbench)"),
                    new MsrGuideSpecRow("4U Blade Density", "8 hot-swap bays/enclosure (up to 24 nodes/rack), trunks directly to Core Switch"),
                    new MsrGuideSpecRow("Blade Classes", "S1 (1C/8R) · G1 (1C/4R/1G riser) · H2 (2C/16R tandem dual-socket)")
                },
                "Keep 4U Blades for dense CPU/RAM or single-GPU workloads, and reserve 2U Compute Servers for quad-GPU AI/rendering rigs. Use a Screwdriver (0.65 s hold) to unlatch blades cleanly after draining them.",
                new[] { MsrGuideTopicId.CoolingThermal, MsrGuideTopicId.HaQuorumMaintenance, MsrGuideTopicId.WallboardsAndIc10 }),

            new MsrGuideTopic(
                MsrGuideTopicId.CoolingThermal,
                MsrGuideCategory.HardwareAndCooling,
                "Room Cooling, Pressure & Power = Heat",
                "Cooling & Power = Heat",
                "Why server rooms must be sealed, pressurized, and actively cooled",
                "cooling thermal heat temperature pressure kpa throttle overheat shutdown watts power",
                "100% of the electrical power drawn by your CPUs, RAM, GPUs, SSDs, Switches, and Firewalls turns directly into heat rejected into the sealed room's Stationeers atmosphere. Thin air cannot carry heat away from heatsinks effectively.",
                "By conservation of energy, every watt a datacenter pulls from the grid leaves as thermal watts. Real air-cooled server halls require dense airflow mass — at low atmospheric pressure, fans spin against thin gas with almost zero heat capacity, forcing modern CPUs to aggressively downclock (thermal throttle) and trip emergency shutdowns before silicon melts.",
                new[]
                {
                    new MsrGuideSpecRow("Pressure Interlock", "< 20 kPa (or unsealed room) halts cooling immediately"),
                    new MsrGuideSpecRow("Full Cooling Curve", "Ramps smoothly from 20 kPa up to 100% efficiency at >= 80 kPa"),
                    new MsrGuideSpecRow("Thermal Throttling", "Starts above 60 C (slows CPU/GPU clocks and adds host delay)"),
                    new MsrGuideSpecRow("Protective Halt", "Emergency shutdown above 75 C to prevent permanent meltdown"),
                    new MsrGuideSpecRow("SSD Thermal Wear", "45-60 C: up to 2.5x write wear · 60-75 C: up to 6.0x wear")
                },
                "Target 20-35 C at 80-100 kPa in your server wing. Keeping racks under 45 C avoids both CPU throttling and accelerated Enterprise SSD SMART wear.",
                new[] { MsrGuideTopicId.HardwareOverview, MsrGuideTopicId.SsdSmartAndLottery, MsrGuideTopicId.ContractsBatchJobs }),

            new MsrGuideTopic(
                MsrGuideTopicId.WallboardsAndIc10,
                MsrGuideCategory.HardwareAndCooling,
                "NOC Wallboards, Tablet Cartridge & IC10",
                "Wallboards & IC10 Pins",
                "Multi-screen control rooms, floor diagnostics, and hardware logic automation",
                "ic10 logic pin mode setting ratio error wallboard motherboard tablet cartridge laptop locate",
                "Three specialized Motherboards (Rack Control, Datacenter Monitoring, and Operations & R&D) turn vanilla Computers into live NOC wallboards and launch the Datacenter Console. Each 12U Rack also exposes live IC10 logic pins for automated alarms and cooling loops.",
                "Real Network Operations Centers (NOCs) separate executive alerts, live utilization telemetry, and business/capacity status across wall screens, while technicians carry crash-cart laptops and diagnostic tools into the aisles. Hardware BMC/IPMI telemetry feeds building automation (chillers, klaxons, backup generators) independently of the OS.",
                new[]
                {
                    new MsrGuideSpecRow("Rack IC10 Mode", "0=OK · 1=Off/NoPwr · 2=NoAir · 3=Throttling · 4=Overheat · 5=SLA Fault"),
                    new MsrGuideSpecRow("Rack IC10 Pins", "On (R/W) · Power · Temperature · Ratio (load) · Error · Setting (min SLA %)"),
                    new MsrGuideSpecRow("Tablet Cartridge", "Aim at any Rack, Server, Blade bay B1-B8, or Enterprise Network Appliance"),
                    new MsrGuideSpecRow("Wireless Laptop", "Direct tap or 35 m wireless via any Shared Firewall (requires PIN if enabled)")
                },
                "Wire an IC10 script reading Rack Mode >= 3 or Temperature > 50 C to kick on extra Wall Coolers and Klaxons before a Batch heat soak trips thermal throttling.",
                new[] { MsrGuideTopicId.CoolingThermal, MsrGuideTopicId.TradingOrbitalFreight, MsrGuideTopicId.NetFirewallsTunnels }),

            // =================================================================
            // 2. COMPUTE, VIRTUALIZATION & HA (MSR-VE)
            // =================================================================
            new MsrGuideTopic(
                MsrGuideTopicId.ClustersAndRoles,
                MsrGuideCategory.ComputeAndHa,
                "MSR-VE Clusters: Production vs R&D Lab",
                "Clusters & Roles",
                "Grouping physical steel into isolated virtualization clusters with clear roles",
                "cluster msr-ve production rd lab role isolation affinity group policies",
                "An MSR-VE Cluster pools your Compute Hosts, OpenZFS Storage Pools, and VLAN access into one managed virtualization zone. Each cluster is assigned a dedicated role: either Production (commercial client contracts) or R&D Lab (internal research pods).",
                "In enterprise IT (VMware vSphere / Proxmox VE), you never run experimental lab workloads on the same hosts as paying SLA clients. Separating Production and R&D clusters lets you tune strict 1:1 dedicated policies for latency-sensitive clients while packing cheap lab pods densely without risking customer outages.",
                new[]
                {
                    new MsrGuideSpecRow("Production Role", "Hosts client SLA contracts, Batch jobs, Story Arcs & Trade Trials"),
                    new MsrGuideSpecRow("R&D Lab Role", "Runs coupled research VM pods (up to 96/project) with Zero-Rob WAN cap"),
                    new MsrGuideSpecRow("Host Role Affinity", "Tag nodes as Any, Control & Latency, Data & DB, or Compute & Batch"),
                    new MsrGuideSpecRow("Dedicated Lease", "Exclusive client contracts lock an entire Production cluster for 25-50 days")
                },
                "Build a small separate R&D Lab cluster early so research spikes never add CPU scheduling jitter to your paying Production contracts.",
                new[] { MsrGuideTopicId.CpuOvercommitClocks, MsrGuideTopicId.HaQuorumMaintenance, MsrGuideTopicId.ResearchLivingLabs }),

            new MsrGuideTopic(
                MsrGuideTopicId.CpuOvercommitClocks,
                MsrGuideCategory.ComputeAndHa,
                "CPU/GPU Overcommit, Clocks & Delay (ms)",
                "Overcommit & Clocks",
                "Why RAM/VRAM are strict 1:1 while cores share, and why clock speed matters",
                "cpu gpu ram vram overcommit clock ghz scaling delay ms scheduling noisy neighbor tier",
                "Every VM reserves strict 1:1 ECC RAM and GPU VRAM on its host (never overcommitted), while CPU and GPU cores can be time-sliced across VMs up to your cluster's Overcommit ratio. Sharing cores creates measurable Host Scheduling Delay (ms), and running a high-tier VM on slower GHz silicon stretches its execution cycles.",
                "Hypervisors can safely time-slice CPU cores because most VMs burst briefly then idle — but oversubscribing RAM causes catastrophic disk swapping (OOM crashes), so production virtualization keeps memory 1:1. Meanwhile, single-threaded workloads (trading engines, game ticks, databases) cannot be sped up by adding slow cores; running a 4.4 GHz task on a 2.4 GHz chip nearly doubles every response cycle.",
                new[]
                {
                    new MsrGuideSpecRow("RAM & GPU VRAM", "Strict 1:1 physical allocation (cannot boot if host lacks free GB)"),
                    new MsrGuideSpecRow("CPU Overcommit", "1:1 (dedicated) up to 6:1 dense time-slicing per cluster policy"),
                    new MsrGuideSpecRow("Tier Ref Clocks", "CPU: 2.4 / 3.0 / 3.7 / 4.4 GHz · GPU: 1.5 / 2.2 / 3.0 / 3.8 GHz"),
                    new MsrGuideSpecRow("Clock Stretch", "Running T4 (4.4 GHz) on T1 (2.4 GHz) stretches cycles by 1.83x")
                },
                "Pair DAY and NIGHT Interactive contracts at 2:1-3:1 overcommit for high profit, but keep Latency-Critical and T3/T4 contracts on matching-tier silicon with low host delay (< 12 ms).",
                new[] { MsrGuideTopicId.AutoDrsAndPinning, MsrGuideTopicId.ContractsArchetypes, MsrGuideTopicId.CoolingThermal }),

            new MsrGuideTopic(
                MsrGuideTopicId.HaQuorumMaintenance,
                MsrGuideCategory.ComputeAndHa,
                "3-Node HA Quorum & Maintenance Mode",
                "3-Node HA & Maint",
                "Why high availability starts at 3 hosts and why you always drain before pulling",
                "ha quorum 3 node failover maintenance mode drain live pull crash penalty wrench screwdriver",
                "A 1-host cluster has no failover, 2 hosts unlock zero-downtime manual Live Migration, and 3+ hosts form an automatic High Availability (HA) Quorum that restarts/evacuates VMs automatically if a host drops. Putting a host into Maintenance Mode drains its VMs cleanly before hardware work.",
                "Distributed cluster managers require at least 3 voting nodes so that if 1 node fails, the remaining 2 form a clear majority (quorum) and avoid 'split-brain' corruption where two isolated halves both think the other died. Pulling a running server out of a rack without draining causes immediate dirty crashes, corrupting in-flight memory and databases.",
                new[]
                {
                    new MsrGuideSpecRow("1 Host", "Standalone node — Maint pauses VMs cleanly (0 crash fine)"),
                    new MsrGuideSpecRow("2 Hosts", "Zero-downtime manual Live Migration & Maintenance evacuation"),
                    new MsrGuideSpecRow("3+ Hosts (HA)", "Automatic Quorum failover onto surviving peers with N+1 headroom"),
                    new MsrGuideSpecRow("Reckless Live-Pull", "Wrench/Screwdriver pull without Maint causes crash fine + Rep hit")
                },
                "Spread your 3 HA nodes across separate 12U Racks or breakers when possible — putting 3 Blades in one rack survives a blade failure, but losing that rack's breaker drops all 3.",
                new[] { MsrGuideTopicId.AutoDrsAndPinning, MsrGuideTopicId.ClustersAndRoles, MsrGuideTopicId.ZfsDrainAndDrs }),

            new MsrGuideTopic(
                MsrGuideTopicId.AutoDrsAndPinning,
                MsrGuideCategory.ComputeAndHa,
                "Auto-DRS, Live Migration & Host Pinning",
                "Auto-DRS & Pinning",
                "Automated workload balancing, clock-tier guards, and noisy-neighbor isolation",
                "drs auto-drs live migration pin host pinning noisy neighbor balanced consolidated latency",
                "Auto-DRS (unlocked via Tier 2 Firmware R&D) continuously monitors host CPU/GPU scheduling delay and automatically live-migrates VMs across cluster peers. Individual VMs can be manually migrated or Pinned to a specific host when you want strict isolation.",
                "VMware Distributed Resource Scheduler (DRS) prevents 'hot spots' where two bursty VMs happen to land on the same physical blade while neighboring blades sit idle. Real DRS engines also enforce affinity/pinning and CPU-compatibility guards so a high-frequency workload is never accidentally pushed onto older, slower hardware.",
                new[]
                {
                    new MsrGuideSpecRow("Balanced Policy", "Spreads VMs evenly to minimize host delay across all online nodes"),
                    new MsrGuideSpecRow("Consolidated Policy", "Packs VMs tightly onto fewer hosts to save idle rack power"),
                    new MsrGuideSpecRow("Clock-Tier Guard", "Auto-DRS never downgrades a VM onto slower silicon that clock-caps it"),
                    new MsrGuideSpecRow("Host Pinning", "Locks a VM to one host — ideal for isolating Latency-Critical VIPs")
                },
                "If a T4 Financial VM starts spiking delay, open the Host Migration Workbench and either Pin it to a dedicated T4 node or evict its noisy batch neighbor.",
                new[] { MsrGuideTopicId.CpuOvercommitClocks, MsrGuideTopicId.HaQuorumMaintenance, MsrGuideTopicId.ContractsArchetypes }),

            // =================================================================
            // 3. OPENZFS STORAGE & SSD ENDURANCE
            // =================================================================
            new MsrGuideTopic(
                MsrGuideTopicId.ZfsHierarchy,
                MsrGuideCategory.OpenZfsStorage,
                "OpenZFS: zpools, 2U VDEVs & ZVOLs",
                "zpools, VDEVs & ZVOLs",
                "How OpenZFS combines 8-disk 2U VDEVs into unified zpools",
                "zfs openzfs zpool vdev zvol dataset storage pool stripe extent",
                "In MSR-VE Storage, every 2U Storage Server is an 8-bay NVMe VDEV. One or more VDEVs combine into a ZFS Pool (zpool) such as 'Default zpool' or custom pools. Client contracts and R&D Labs carve virtual block volumes (ZVOL Datasets) striped across the VDEVs inside their assigned zpool.",
                "Real OpenZFS separates physical redundancy from logical storage allocation. Each VDEV handles its own SSD fault tolerance locally (e.g., RAIDZ1 across 8 disks in one 2U host), while the zpool dynamically stripes ZVOL datasets across all member VDEVs for aggregate capacity and bandwidth. That's why you can expand a zpool simply by adding another 2U VDEV.",
                new[]
                {
                    new MsrGuideSpecRow("2U VDEV", "8 front hot-swap NVMe bays forming 1 local parity/mirror VDEV"),
                    new MsrGuideSpecRow("ZFS Pool (zpool)", "Combines 1+ VDEVs; enforces one shared VDEV topology across all members"),
                    new MsrGuideSpecRow("ZVOL Dataset", "Per-contract or R&D virtual volume striped across VDEVs in 1 zpool"),
                    new MsrGuideSpecRow("Custom zpools", "Isolate fast T4 Mirrors for VIPs from big T2/T3 RAIDZ2 archival pools")
                },
                "Start simple with Default zpool (RAIDZ1). Once you mix SSD tiers or host high-IOPS contracts alongside archival vaults, create a 2nd zpool tailored to each tier.",
                new[] { MsrGuideTopicId.ZfsTopologies, MsrGuideTopicId.ZfsCowAndThin, MsrGuideTopicId.ZfsDrainAndDrs }),

            new MsrGuideTopic(
                MsrGuideTopicId.ZfsTopologies,
                MsrGuideCategory.OpenZfsStorage,
                "VDEV Layouts: RAIDZ1, RAIDZ2, Mirrors & Stripe",
                "VDEV Layouts (RAIDZ)",
                "Fault tolerance vs usable TB vs write amplification — and why live pools lock",
                "raidz1 raidz2 raid5 raid6 raid10 mirrors stripe jbod parity topology layout locked format init",
                "Every zpool enforces one VDEV topology across its enrolled VDEVs: RAIDZ1 (1-SSD parity), RAIDZ2 (2-SSD parity), Mirrors (striped pairs), or Stripe (0-parity scratch). Changing a pool's topology is only possible when it holds 0 ZVOL datasets and triggers an offline VDEV initialization.",
                "In real OpenZFS, parity stripe width and mirror geometry are baked into every block pointer written on disk — you cannot magically convert a live RAIDZ1 VDEV into RAIDZ2 or Mirrors in-place without rewriting every block. Real sysadmins build a second zpool with the new topology, live-migrate ZVOLs over with zfs send/recv, and then reinitialize the old pool.",
                new[]
                {
                    new MsrGuideSpecRow("RAIDZ1 (Default)", "Min 3 SSDs · 1-SSD fault tol · sum-max1 TB · 1.30x CoW write amp"),
                    new MsrGuideSpecRow("RAIDZ2 (Safe)", "Min 4 SSDs · 2-SSD fault tol · sum-max1-max2 TB · 1.50x CoW amp"),
                    new MsrGuideSpecRow("Mirrors (Fast)", "Min 2 even SSDs · 1/pair tol · 50% TB · 1.25x IOPS · 2.00x amp"),
                    new MsrGuideSpecRow("Stripe (Scratch)", "Min 1 SSD · 0 fault tol · 100% raw TB · 1.00x amp (R&D/temp only)"),
                    new MsrGuideSpecRow("VDEV Format Init", "Empty pools reformat offline (~12-29 s) before accepting ZVOLs")
                },
                "RAIDZ1 + 1 Standby Hot Spare is the sweet spot for balanced clusters; use RAIDZ2 for high-capacity archival VDEVs where losing a 2nd disk mid-resilver would be painful, and Mirrors for max IOPS.",
                new[] { MsrGuideTopicId.ZfsHierarchy, MsrGuideTopicId.ZfsSparesAndResilver, MsrGuideTopicId.ZfsDrainAndDrs }),

            new MsrGuideTopic(
                MsrGuideTopicId.ZfsCowAndThin,
                MsrGuideCategory.OpenZfsStorage,
                "The 80% Copy-on-Write Rule & Thin Quota",
                "80% CoW & Thin Quota",
                "Why OpenZFS slows down above 80% full and what Reserved Quota means",
                "80% cow copy on write metaslab thin provisioning quota over-reserved san full io wait knee",
                "Each VDEV bar shows two layers: solid Written data (real physical TB on disk) and a subtle outline for Reserved ZVOL Quota (logical contract size under Thin Provisioning). Crossing the 80% tick mark on Written fill or 75% on VDEV I/O adds Copy-on-Write / queue latency (ms) to hosted VMs.",
                "OpenZFS is a Copy-on-Write (CoW) filesystem: it never overwrites live blocks in place — it writes new blocks into free space first, then atomically flips metadata pointers. Above ~80% full, free space fragments into tiny gaps so ZFS switches from fast 'first-fit' to slow 'best-fit' metaslab scanning, spiking I/O latency dramatically.",
                new[]
                {
                    new MsrGuideSpecRow("< 80% Written", "0 ms CoW allocation delay — optimal first-fit free space"),
                    new MsrGuideSpecRow("80% - 92% Written", "Amber CoW warning — rising metaslab allocation delay (ms)"),
                    new MsrGuideSpecRow("> 92% / SAN FULL", "Critical CoW cliff & ENOSPC stalls — add a 2U VDEV ASAP"),
                    new MsrGuideSpecRow("75% VDEV I/O Knee", "NVMe queue stays 0 ms below 75% throughput, then queues rapidly"),
                    new MsrGuideSpecRow("Thin Provisioning", "1:1 Thick to 3:1 Thin lets contracts reserve more quota than raw TB")
                },
                "Treat the 80% tick mark on your zpool capacity gauge as your true 'time to rack another 2U Storage Server' trigger — never wait for 100%.",
                new[] { MsrGuideTopicId.ZfsHierarchy, MsrGuideTopicId.ZfsDrainAndDrs, MsrGuideTopicId.SsdSmartAndLottery }),

            new MsrGuideTopic(
                MsrGuideTopicId.ZfsSparesAndResilver,
                MsrGuideCategory.OpenZfsStorage,
                "Hot Spares, Evicted Drives & Resilvering",
                "Hot Spares & Resilver",
                "Automatic SSD failover, 0-wear standby spares, and live-block resilvering",
                "hot spare resilver rebuild evicted failed 0.5s 8s proactive swap cyan led faulted reinitialize",
                "Assigning 1 healthy SSD bay as a Standby Hot Spare keeps it at 0% wear and idle watts until an active member fails. When a drive fails or is pulled, ZFS rebuilds only the live written blocks (resilvering) onto the spare or replacement SSD while blinking 2 Hz Cyan on that bay.",
                "Traditional hardware RAID rebuilds every empty terabyte on a raw disk, hammering surviving drives for hours. OpenZFS knows which blocks actually hold live data, so 'resilvering' only copies live written blocks — vastly faster on partially full pools. Keeping an evicted 0% dead SSD marked separately lets operators safely spot and pull the dead bay without mistaking it for an active member.",
                new[]
                {
                    new MsrGuideSpecRow("Seated 0% Failure", "Hot Spare auto-promotes in 0.5 s; dead bay marked Evicted (red LED)"),
                    new MsrGuideSpecRow("Empty-Bay Pull", "8.0 s grace delay before spare promotes (lets you hot-swap directly)"),
                    new MsrGuideSpecRow("Proactive Swap", "Pulling a < 15% SMART WARN drive & slotting fresh SSD runs 1.5x faster"),
                    new MsrGuideSpecRow("Exceeding Tolerance", "Severe Breach: heavy fine/Rep/SLA crash (Strict/Batch/Archival fail; else 35% WAN Resync)"),
                    new MsrGuideSpecRow("Dismantling Live SAN", "Instant Contract Failure (1.5x breach fine & Rep loss) — always Drain to 0.0 TB first!"),
                    new MsrGuideSpecRow("Faulted Recovery", "Pull all 0% dead SSDs, seat healthy drives -> auto-reinit or click Reinitialize")
                },
                "Don't wait for red 0% failures — swap amber < 15% SMART WARN drives proactively for 1.5x resilver speed and zero degraded-wear penalty.",
                new[] { MsrGuideTopicId.SsdSmartAndLottery, MsrGuideTopicId.ZfsTopologies, MsrGuideTopicId.ZfsDrainAndDrs }),

            new MsrGuideTopic(
                MsrGuideTopicId.ZfsDrainAndDrs,
                MsrGuideCategory.OpenZfsStorage,
                "Storage DRS, Pool Drain & Drain & Move",
                "Storage DRS & Draining",
                "Zero-downtime zfs send/recv migrations, safe VDEV evacuation, and automatic balancing",
                "storage drs drain migrate zvols drain and move rebalance evacuate offline maintenance quiesced send recv",
                "Always-on Storage DRS automatically widens ZVOLs onto newly added VDEVs and spreads hot-VDEV load using spare scavenger I/O (0 ms foreground lag). You can also live-migrate all ZVOLs out of a zpool ('Migrate ZVOLs...'), offline VDEVs for maintenance, or evacuate & attach populated VDEVs straight into another zpool.",
                "In real OpenZFS, you never rip a populated VDEV out of one zpool and drop it into another — its stripes hold live chunks of the original pool's ZVOLs. Safe evacuation copies all blocks onto healthy sibling VDEVs inside the owning zpool first (bringing the VDEV cleanly to 0.0 TB) before attaching the empty VDEV to its new zpool or taking it offline for maintenance.",
                new[]
                {
                    new MsrGuideSpecRow("Migrate ZVOLs", "Live zfs send/recv of all ZVOLs from one zpool to another (0 downtime)"),
                    new MsrGuideSpecRow("Offline (Maint)", "Drains VDEV to 0.0 TB onto same-pool siblings before entering MAINT"),
                    new MsrGuideSpecRow("Evacuate & Attach", "Evacuates VDEV inside current zpool first, then auto-attaches to target zpool"),
                    new MsrGuideSpecRow("Storage DRS", "1 serialized background move per zpool; uses spare headroom (0 ms VM lag)"),
                    new MsrGuideSpecRow("Batch Menu", "Select multiple VDEVs -> top toolbar 'Selected (N)...' runs safe two-pass drains")
                },
                "Want to change Default zpool from RAIDZ1 to RAIDZ2 without downtime? Create a 2nd zpool, evacuate & attach enough VDEVs into it, click 'Migrate ZVOLs...' on Default zpool, reinitialize Default zpool, and send ZVOLs back.",
                new[] { MsrGuideTopicId.ZfsHierarchy, MsrGuideTopicId.ZfsTopologies, MsrGuideTopicId.ZfsReplicationAndFailover }),

            new MsrGuideTopic(
                MsrGuideTopicId.ZfsReplicationAndFailover,
                MsrGuideCategory.OpenZfsStorage,
                "ZFS Snapshots, RPO/RTO & Replica Failover",
                "ZFS Replication & DR",
                "Asynchronous zpool-to-zpool snapshots, ~4s failover, and LAN primary restores",
                "zfs replication snapshot async rpo rto replica failover restore backup target auto-failover 1.08x",
                "Unlocked via Firmware T2 (Track 4B), ZFS Replication pairs a Primary zpool with a separate Backup/Replica zpool inside the same cluster. After an initial background seed, incremental snapshots stream every 120s, 60s, or 30s (your RPO) using spare LAN headroom.",
                "Real OpenZFS 'zfs send | zfs recv' replication protects against whole-host, whole-rack, or multi-drive pool loss without doubling synchronous write latency. Multiple Primary zpools can safely replicate into a single large archival BACKUP-POOL (many-to-1) while reserving 1.08x snapshot space so backups never silently fill up.",
                new[]
                {
                    new MsrGuideSpecRow("RPO Schedule", "120s, 60s, or 30s incremental deltas · 0 ms VM lag (scavenger I/O)"),
                    new MsrGuideSpecRow("Replica Reserve", "1.08x of Primary live TB reserved on Target (many-to-1 supported)"),
                    new MsrGuideSpecRow("1-Click Failover", "Intercepts data-loss breach -> ~4s RTO cutover (Batch rolls back <= RPO)"),
                    new MsrGuideSpecRow("Auto-Failover", "Opt-in 12s debounce; pauses automatically if Replica is also offline"),
                    new MsrGuideSpecRow("LAN Restore", "Rebuilds repaired Primary from local Replica at LAN/SAN speed (0 WAN)")
                },
                "Keep your BACKUP-POOL in a different 12U Rack on a separate power feed so a single-rack fire or breaker trip never takes down both Primary and Replica at once.",
                new[] { MsrGuideTopicId.HaDistributedStorage, MsrGuideTopicId.ZfsSparesAndResilver, MsrGuideTopicId.ZfsDrainAndDrs }),

            new MsrGuideTopic(
                MsrGuideTopicId.HaDistributedStorage,
                MsrGuideCategory.OpenZfsStorage,
                "Multi-Host HA Storage (RF=2 / RF=3) & Fault Domains",
                "Multi-Host HA (RF=2/3)",
                "Zero-downtime synchronous mirroring across 2U VDEVs, racks, and independent power feeds",
                "ha distributed san rf=2 rf=3 mirror quorum synchronous fault domain rack power feed pwr-a pwr-b unwired east-west lan",
                "Unlocked via Firmware T3 (Track 4B), Multi-Host HA elevates a zpool from single-host VDEVs to synchronous cross-host replication: HA Mirror (RF=2, survives 1 VDEV host/rack) or HA Quorum (RF=3, survives 2 hosts/racks). If a 2U Storage Host loses power, overheats, or is dismantled, a synchronized peer promotes in 0.0 s with zero downtime and zero breach.",
                "Enterprise distributed storage (Ceph, vSAN, Longhorn) writes every block synchronously to disjoint failure domains — separate hosts, separate racks, and separate PDU power feeds (A/B). Capacity uses exact disjoint-host water-filling so asymmetric VDEV capacities never over-promise redundancy, and stale returning VDEVs are strictly fenced until delta resync finishes.",
                new[]
                {
                    new MsrGuideSpecRow("HA Mirror (RF=2)", "50% disjoint-host usable TB · 2+ VDEVs · 2x writes · survives 1 fault"),
                    new MsrGuideSpecRow("HA Quorum (RF=3)", "33.3% disjoint-host usable TB · 3+ VDEVs · 3x writes · survives 2 faults"),
                    new MsrGuideSpecRow("0.0s Cutover", "Only SyncHealthy peers promote; stale returning VDEVs delta-heal first"),
                    new MsrGuideSpecRow("Fault Domains", "Auto-detects Rack + Wire Power Feed (PWR-A / PWR-B); UNWIRED = no diversity"),
                    new MsrGuideSpecRow("East-West LAN", "Cross-rack sync writes share LAN fabric (0 ms <= 90%, delay spikes > 90%)")
                },
                "Match VDEV capacities inside an HA zpool (e.g. 2x 112 TB instead of 224 + 28 TB) to avoid stranded capacity, and wire your racks to separate Battery/APC feeds (PWR-A & PWR-B).",
                new[] { MsrGuideTopicId.ZfsReplicationAndFailover, MsrGuideTopicId.ZfsTopologies, MsrGuideTopicId.HaQuorumMaintenance }),

            new MsrGuideTopic(
                MsrGuideTopicId.SsdSmartAndLottery,
                MsrGuideCategory.OpenZfsStorage,
                "Enterprise SSD SMART TBW & Silicon Lottery",
                "SSD SMART & Lottery",
                "Write-only flash endurance, write amplification, thermal stress & drive recycling",
                "ssd smart tbw endurance wear silicon lottery low nominal fast warn failed stack recycle",
                "Enterprise SSDs wear strictly from actual written GB (idle drives and Standby Hot Spares suffer 0 wear), scaled by ZFS write amplification, rack temperature above 45 C, and each drive's unique deterministic Silicon Lottery variance.",
                "Real NAND flash cells only degrade on program/erase (write) cycles — reads are virtually free. Manufacturing tolerances mean drives bought on the same day never fail at the exact same hour (preventing catastrophic simultaneous multi-drive pool loss!), and high heat accelerates NAND electron leakage exponentially.",
                new[]
                {
                    new MsrGuideSpecRow("Rated Endurance", "T1: 36 TBW · T2: 140 TBW · T3: 950 TBW · T4: 5,000 TBW"),
                    new MsrGuideSpecRow("Silicon Lottery", "20% LOW (0.50-0.75x) · 70% NOMINAL · 10% FAST (1.75-2.60x); shown <= 95%"),
                    new MsrGuideSpecRow("Thermal Stress", "<= 45 C: 1.0x · 45-60 C: up to 2.5x · 60-75 C: up to 6.0x wear"),
                    new MsrGuideSpecRow("Stacking & Swap", ">= 15% healthy drives stack (avg SMART); < 15% WARN / 0% FAILED unstack"),
                    new MsrGuideSpecRow("Mod Config", "DiskWearMode (Off/Realistic/Harsh) + AllowDiskWearInCreative")
                },
                "Drop 0% FAILED drives straight into a vanilla Recycler to reclaim their alloys — they intentionally refuse stacking and re-insertion so worn parts never pollute fresh spares.",
                new[] { MsrGuideTopicId.ZfsSparesAndResilver, MsrGuideTopicId.CoolingThermal, MsrGuideTopicId.ZfsTopologies }),

            // =================================================================
            // 4. NETWORKING, VLANS & SECURITY (SDN)
            // =================================================================
            new MsrGuideTopic(
                MsrGuideTopicId.NetLanWanBridge,
                MsrGuideCategory.NetworkingAndSdn,
                "5-Layer Enterprise Fabric: Access, Core & WAN",
                "Access, Core & WAN Fabric",
                "End-of-Row Access Switching, Spine-Leaf Core HA, Per-Tier WAN Routers & Bridge Hold",
                "lan wan access switch core spine leaf router dual homed pinning starter chassis bypass bridge hold merge net-01",
                "Enterprise datacenter networking forms a 5-layer pipeline: Satellite Dishes -> 1U WAN Edge Routers -> 1U Firewall Appliances -> 2U Core Switches -> 1U Access Switches. Every appliance is a dedicated stackable chassis that reuses your T1–T4 Hot-Swap LAN, WAN, and Firewall modules. Small wings stay effortless with Starter Direct-Link Bypass (0 Core Switches needed), while multi-switch and 4U Blade wings scale cleanly through Active/Active Spine-Leaf Cores.",
                "Real datacenters separate top-of-rack/end-of-row Access switches from high-backplane Spine-Leaf Core switches so local rack-to-rack SAN traffic stays off the core while cross-rack migrations, HA mirroring, and north-south WAN traffic scale horizontally without single points of failure. Matching WAN Router cards per tier against locked satellite dishes prevents cheap T1 cards from faking 2 ms T4 capacity.",
                new[]
                {
                    new MsrGuideSpecRow("1U Access Switch", "2 LAN bays (12–48 ports, 20–300G uplink) · auto-plugs same-rack first + Pin & Dual-Homed HA"),
                    new MsrGuideSpecRow("2U Core Switch", "4 LAN Trunk bays (16–48 trunks, 160G–3.2 Tbps) · required at 2+ Access, 2+ FW, or Blade+Access"),
                    new MsrGuideSpecRow("Starter Bypass", "1U Starter Chassis or <=1 Access + <=1 FW needs 0 Core Switches (T1 Shared forever; old saves kept in Grace)"),
                    new MsrGuideSpecRow("1U WAN Router", "2 WAN bays (T1–T4) matched per-tier against locked Satellite Dishes (no T1 padding for T2+ contracts)"),
                    new MsrGuideSpecRow("WAN Latency Tiers", "T1: 40ms · T2: 20ms · T3: 8ms · T4: 2ms (Financial Trading requires T2+ WAN even at Tier 1)"),
                    new MsrGuideSpecRow("Bridge Hold", "Touching 2 established Data Cable nets pauses cleanly — cut rogue wire or Merge Networks...")
                },
                "Put Compute and Storage servers of the same cluster on the same 1U Access Switch to keep SAN traffic local (0 Core backplane load), and place two 2U Core Switches in separate racks on separate power feeds for 0 s Active/Active HA.",
                new[] { MsrGuideTopicId.NetSatelliteDishes, MsrGuideTopicId.NetFirewallsTunnels, MsrGuideTopicId.NetVlansAndQos }),

            new MsrGuideTopic(
                MsrGuideTopicId.NetVlansAndQos,
                MsrGuideCategory.NetworkingAndSdn,
                "802.1Q Site VLANs, Tenancy & WAN QoS",
                "VLANs, Tenancy & QoS",
                "Logical network isolation, single-client compliance, and bandwidth shaping",
                "vlan 802.1q qos tenancy isolated shared routing public pin airgap san-only retag",
                "Each Site supports up to 16 Site-wide 802.1Q VLANs shared across its clusters (active VLAN count scales with online Shared Firewall capacity: 4/8/12/16 per T1–T4 Firewall card). Every VLAN defines a Routing Mode (Public WAN, Firewall PIN, Air-Gap, or SAN-Only), a Tenancy policy (Shared Multi-Tenant vs Single-Client Isolated), and an optional WAN QoS bandwidth cap (%).",
                "VLANs let one physical datacenter safely host rival banks, public web portals, and classified defense systems over the same copper/fiber without rewiring racks. QoS traffic shaping prevents a single massive batch download from starving latency-critical financial or medical packets sharing the same WAN pipe.",
                new[]
                {
                    new MsrGuideSpecRow("Firewall VLAN Cap", "T1: 4 · T2: 8 · T3: 12 · T4: 16 VLANs per online Shared Firewall card (up to 16/site)"),
                    new MsrGuideSpecRow("Routing Modes", "Public WAN · Firewall PIN · Air-Gap Enclave · Internal SAN-Only"),
                    new MsrGuideSpecRow("Isolated Tenancy", "Strict Defense/Enterprise clients require Single-Client Isolated VLANs"),
                    new MsrGuideSpecRow("WAN QoS Cap (%)", "Caps bulk/batch VLANs (e.g. 40% WAN) to protect priority SLA traffic"),
                    new MsrGuideSpecRow("Instant Re-Tag", "Move a live contract to another VLAN on the same cluster with 0 SAN copy")
                },
                "Put heavy Batch and Archival contracts on a dedicated 'Bulk' VLAN capped at 40-50% WAN QoS so their huge transfers never choke your Financial or Real-Time SLA contracts.",
                new[] { MsrGuideTopicId.NetFirewallsTunnels, MsrGuideTopicId.NetLanWanBridge, MsrGuideTopicId.ContractsArchetypes }),

            new MsrGuideTopic(
                MsrGuideTopicId.NetSatelliteDishes,
                MsrGuideCategory.NetworkingAndSdn,
                "Satellite Dishes, Multi-Planet Orbits & IC10 Tracking",
                "Satellite Dishes & RF",
                "Vanilla Dishes (Aperture vs. Agility), Planet-Specific GEO/Lagrange Relays, Inclined Walker(8/2/1) LEO & Raw IC10 Ephemeris",
                "satellite dish small medium large geo alpha igso optic figure 8 lagrange l1 l2 l4 l5 mars vulcan moon europa mimas venus walker leo handoff transponder signal storm watt ic10 signalid stack get horizontal vertical radar sky celestial scanner lenses glasses",
                "Wire native Stationeers Satellite Dishes outdoors onto your datacenter Data Cable. Any dish size can lock any visible orbit — real dish motor speed & aperture separate their roles: Small/Medium slew 5x faster than Large for agile T4 Walker LEO handoffs (earning a 2x close-range LEO bandwidth bonus), while Large Dishes act as heavy 100 Gbps deep-space bulk trunks. Transponder lock hysteresis keeps locked dishes from being hijacked when passing satellites cross their line of sight.",
                "Orbital mechanics adapt physically to each world! Mars supports fixed GEO-ALPHA + 20m IGSO figure-8. Tidally locked moons (Moon, Europa, Mimas) cannot hold a GEO inside their parent's Hill sphere, so they use fixed L1/L4/L5 Lagrange anchors around Earth/Jupiter/Saturn. Vulcan (cramped Janus Hill sphere) and Venus (retrograde spin + 18° sulfuric cloud cutoff) have no fixed GEO at all — using 4 moving day/night Lagrange relays (L1/L2/L4/L5). Every world pairs its deep network with an inclined 2-plane Walker(8/2/1) T4 LEO constellation tuned below high-latitude zenith keyholes for zero-gap 2-dish handoffs.",
                new[]
                {
                    new MsrGuideSpecRow("Dish Roles (RF Physics)", "Small: 5G deep / 10G LEO (±14°, fast) · Medium: 25G deep / 50G LEO (±8°, agile LEO king) · Large: 100G deep trunk (±4°, slow)"),
                    new MsrGuideSpecRow("Mars (Beginner)", "#1 GEO-ALPHA (T2 fixed) · #2 IGSO-OPTIC (T3 20m fig-8) · #3..#10 LEO-A1..B4 (T4 2ms, 2x BW, 42° tilt)"),
                    new MsrGuideSpecRow("Moons (Moon/Europa/Mimas)", "Fixed L1(or L2) (T2) + L4/L5 ±60° (T3) around parent planet · #4..#11 Walker(8/2/1) LLO/LEO/LMO (T4)"),
                    new MsrGuideSpecRow("Vulcan & Venus (Hard/HC)", "No GEO! Moving L1/L2/L4/L5 day/night relays (T1–T3, 8° Vulcan / 18° Venus mask) · #5..#12 Walker(8/2/1) (T4)"),
                    new MsrGuideSpecRow("RF Signal & TX Power", ">=85% LOCKED · 55-85% DEGRADED · 25-55% WEAK · Ceilings: Small 200 W · Medium 1.5 kW · Large 4 kW (+14% storm margin)"),
                    new MsrGuideSpecRow("Cold-Start TLE Sync", "Public anchors (GEO / Lagrange L1–L5) are always known; lock any dish for 4 s to cache the 7-day TLE Almanac (IGSO & LEO)"),
                    new MsrGuideSpecRow("Celestial Scanner AR", "Wear powered Sensor Lenses with a Celestial Scanner chip to spot live orbital relays, H/V degrees & pass arcs in the sky"),
                    new MsrGuideSpecRow("IC10 Raw Ephemeris", "12U Rack / WAN Router: write SignalID (1..N) -> H/V/SignalStrength; or 16-slot LogicStack (`get` 0..13 + `ext`, see F1 Stationpedia)")
                },
                "Wear powered Celestial Scanner glasses outside to spot every orbital relay and its live H/V coordinates directly in the sky! Start by locking any Small Dish onto a public anchor (GEO-ALPHA on Mars or Lagrange L1–L5 on Moons/Vulcan/Venus) for 4 s to cache the 7-day TLE Almanac, then subtract each dish's 'IC10 Yaw' (0°/90°/180°/270°) from World H in IC10.",
                new[] { MsrGuideTopicId.NetLanWanBridge, MsrGuideTopicId.NetVlansAndQos, MsrGuideTopicId.WallboardsAndIc10 }),

            new MsrGuideTopic(
                MsrGuideTopicId.NetFirewallsTunnels,
                MsrGuideCategory.NetworkingAndSdn,
                "Firewalls (T1–T4), Dedicated L2 & Tunnels",
                "Firewalls & WAN Tunnels",
                "Inspection throughput, Shared HA Pairs, Dedicated 1:1 Black-Box Enclaves & Multi-Site Tunnels",
                "firewall appliance dedicated shared enclave pin wireless blackbox l1 l2 inspection crypto tunnel multi-site ha",
                "Mount 1U Firewall Appliances (2 Firewall/Crypto Module bays, T1–T4) to inspect North-South WAN traffic, enforce PIN & Black-Box L2 policies, and terminate Multi-Site Tunnels. Each appliance runs in either Shared Perimeter mode (serving general contracts, Wireless Laptops, and Tunnels) or Dedicated 1:1 Enclave mode (exclusively bound to one VIP Black-Box Defense, T3–T4 Financial Trading, or Dedicated Group contract).",
                "Deep-packet inspection and L2/IPsec encryption consume real ASIC throughput — overloading a firewall past 75% adds inspection latency, and exceeding 100% throttles WAN bandwidth. Isolating classified clients onto their own physical Dedicated Firewall lets you lock Wireless OFF (Hardened L2 Air-Gap) for that enclave without turning off Wireless Laptop management for the rest of your datacenter!",
                new[]
                {
                    new MsrGuideSpecRow("Modules (T1–T4)", "T1: 4G (1.40x) · T2: 15G (1.30x) · T3: 50G (1.20x) · T4: 160G (1.10x crypto overhead)"),
                    new MsrGuideSpecRow("VLAN / Tunnel Caps", "Per card: T1 4V/1T · T2 8V/2T · T3 12V/4T · T4 16V/8T (sums across Shared HA pairs)"),
                    new MsrGuideSpecRow("Shared HA Pair", "2+ Shared Firewalls across separate Racks form an Active/Active HA Pair (0s failover incl. Tunnels)"),
                    new MsrGuideSpecRow("Dedicated Enclave", "1:1 physical binding for Black-Box / T3–T4 HFT / Dedicated Group; per-enclave L2 air-gap"),
                    new MsrGuideSpecRow("Inspection Curve", "0 ms <= 75% · smooth ramp to 22 ms at 100% · throttles WAN above 100%"),
                    new MsrGuideSpecRow("Multi-Site Tunnels", "Pair Shared Firewalls across separate wings via Network ID + PIN (L1<->L1 or L2<->L2)")
                },
                "Keep 2 Shared 1U Firewall Appliances with Wireless ON for easy Laptop roaming across your wing, and mount dedicated 1U Firewall Appliances (switched to Dedicated mode with PIN ON + Wireless OFF) for Black-Box Defense contracts!",
                new[] { MsrGuideTopicId.NetLanWanBridge, MsrGuideTopicId.NetVlansAndQos, MsrGuideTopicId.WallboardsAndIc10 }),

            // =================================================================
            // 5. CONTRACTS, SLAS & MARKET ECONOMY
            // =================================================================
            new MsrGuideTopic(
                MsrGuideTopicId.ContractsArchetypes,
                MsrGuideCategory.ContractsAndMarket,
                "Workload Archetypes & Hybrid Metered Billing",
                "Archetypes & Billing",
                "How the 4 workload personalities react to delay, diurnal waves, and metered revenue",
                "archetype latency interactive batch archival sla billing metered diurnal day night revenue",
                "Every contract belongs to one of 4 operational archetypes with distinct sensitivity to CPU/GPU delay (ms) and SAN I/O wait, billed via Hybrid Metered SLA (20% guaranteed base reservation + 80% live traffic/usage) modulated by Stationeers' DAY / NIGHT / 24-7 clock.",
                "Real cloud providers price reserved baseline capacity plus metered usage, and different industries care about completely different metrics: stock exchanges pay for sub-15 ms jitter, web portals ride diurnal customer waves, scientific batch runs only care about raw FLOPS before deadline, and archival vaults care about storage durability and I/O queues.",
                new[]
                {
                    new MsrGuideSpecRow("Latency-Critical", "Financial/Defense/Telemetry — strict < 12-15 ms host delay budget"),
                    new MsrGuideSpecRow("Interactive / Burst", "Web/ERP/Media — pairs DAY + NIGHT workloads cleanly at 2:1-3:1"),
                    new MsrGuideSpecRow("Throughput Batch", "CAD/Sims/AI — ignores ms jitter, cares only about deadline & cooling"),
                    new MsrGuideSpecRow("Storage / Archival", "Vaults/Mirrors — sensitive to SAN I/O wait (ms) & 80% CoW saturation"),
                    new MsrGuideSpecRow("SLA Recovery", "0 Cr/hr instant pause on fault, 9-16 min breach window, +30%/min recovery")
                },
                "Check the client's DAY vs NIGHT profile before onboarding: pairing a DAY office ERP with a NIGHT media renderer on one host doubles revenue with almost zero contention.",
                new[] { MsrGuideTopicId.CpuOvercommitClocks, MsrGuideTopicId.ContractsTermsMarket, MsrGuideTopicId.ContractsBatchJobs }),

            new MsrGuideTopic(
                MsrGuideTopicId.ContractsTermsMarket,
                MsrGuideCategory.ContractsAndMarket,
                "Fixed-Term Leases, Tenders & Global Market",
                "Leases, Tenders & Market",
                "Strategic market rate lock-in, rolling tender windows, and Dual-Gate T1-T4 access",
                "fixed term lease tender board rolling market boom slump renewal standing yield dual gate tier",
                "Commercial offers arrive organically on a Rolling Tender Board (14-18 live tenders with 20-55 min bidding windows) as 3-50 Day fixed-term contracts priced from committed hardware footprint. Signing locks the current Global Market rate for the entire contract term, paying +3% clean-statement dividends and +8% maturity bonuses.",
                "Enterprise colocation and cloud providers hedge volatile compute markets with multi-year fixed-rate leases: locking long terms during demand booms secures higher margins, while taking short bridge contracts during slumps lets you re-price once rates rebound. Tiered accreditation ensures providers prove both hardware capability and commercial reliability before handling mission-critical tiers.",
                new[]
                {
                    new MsrGuideSpecRow("Contract Day", "1 Contract Day = 20 real minutes (terms span 3-50 Days)"),
                    new MsrGuideSpecRow("Rate Lock-In", "Sign long 25-50d deals in Market Booms (~1.22x); short 3-7d in Slumps"),
                    new MsrGuideSpecRow("Standing Yield", "High Reputation adds up to +12% (+15% w/ T4 FW), capped at 1.50x combined"),
                    new MsrGuideSpecRow("Dual-Gate T2-T4", "Unlocking higher tiers needs BOTH Hardware R&D AND Commercial Standing"),
                    new MsrGuideSpecRow("Renewals & Buyout", "Clean ops earn +4-8% Loyalty Renewals; early cancellation incurs fine + Rep hit")
                },
                "Watch the Global Market curves in Contracts -> Market & Factions before signing 30-50 Day Dedicated Leases — locking a Boom rate pays off for hours.",
                new[] { MsrGuideTopicId.ContractsArchetypes, MsrGuideTopicId.ContractsBatchJobs, MsrGuideTopicId.TradingOrbitalFreight }),

            new MsrGuideTopic(
                MsrGuideTopicId.ContractsBatchJobs,
                MsrGuideCategory.ContractsAndMarket,
                "High-Stakes Batch Jobs & SAN Checkpoints",
                "Batch Jobs & Checkpoints",
                "Tight WAN-calibrated deadlines, sustained heat soak, and checkpoint rollbacks",
                "batch job deadline checkpoint strict no-int express bonus ingest upload heat soak",
                "Compute Batch Campaigns run three sequential stages — WAN Ingest, sustained 95-100% Compute Soak, and WAN Upload — against a tight deadline (1.25x-1.40x ideal time). Standard runs checkpoint to SAN every 20%, while STRICT NO-INT runs fail immediately on any unguarded interruption.",
                "HPC supercomputing and AI training clusters push silicon to continuous 100% thermal TDP for hours. Periodic storage checkpoints protect expensive compute hours against power or cooling faults by rolling back only to the last saved epoch instead of starting over — while strict real-time simulations cannot tolerate any mid-run interruption.",
                new[]
                {
                    new MsrGuideSpecRow("Express Bonus", "Finish with >= 20% deadline time remaining for +12% bonus Credits"),
                    new MsrGuideSpecRow("SAN Checkpoints", "Saves progress every 20-25% (brief SAN I/O burst; rollback on crash)"),
                    new MsrGuideSpecRow("STRICT NO-INT", "Any power drop, >75 C halt, or live pull instantly corrupts the job"),
                    new MsrGuideSpecRow("Clock Ceiling", "Running a T3/T4 batch on slower T1/T2 silicon stretches time past deadline")
                },
                "Always read the Ingest / Compute / Upload ETA breakdown before accepting a Batch contract — a slow WAN Uplink can eat half your deadline before compute even starts.",
                new[] { MsrGuideTopicId.CoolingThermal, MsrGuideTopicId.CpuOvercommitClocks, MsrGuideTopicId.NetVlansAndQos }),

            // =================================================================
            // 6. ORBITAL FREIGHT & LIVING R&D LABS
            // =================================================================
            new MsrGuideTopic(
                MsrGuideTopicId.TradingOrbitalFreight,
                MsrGuideCategory.FreightAndResearch,
                "Orbital Freight, Routes & Hangar Control",
                "Orbital Freight & Hangars",
                "Zero-RNG faction supply shuttles, qualification trials, and IC10 pad clearance",
                "trading orbital freight shuttle landing pad hangar control vending gas pipe clearance ic10 activate",
                "Complete 8 lore-driven Qualification Trials on your Production servers (no Landing Pad needed upfront) to permanently unlock zero-RNG supply catalogs across 7 Stationeers Factions. Order exact single-unit quantities delivered by automated 3D Cargo Shuttles straight into your pad's Vending Machines or Pad Gas Pipes.",
                "Automated orbital logistics mirror real lights-out warehouse & airlock docks: shuttles burn in on deterministic orbital transfer windows, verify dock readiness (pad class, breathable cargo bay atmosphere, available vending/pipe capacity), and wait at explicit clearance gates so pressurized hangars can cycle safely before doors open.",
                new[]
                {
                    new MsrGuideSpecRow("Orbital Transit", "45 s (Small 3x3) · 75 s (Medium 5x5) · 110 s (Large 6x6) transfer burn"),
                    new MsrGuideSpecRow("Hangar Control", "Optional per-pad gates: HoldingOrbit (land) & AwaitingDeparture (liftoff)"),
                    new MsrGuideSpecRow("Breathable Hangar", "With Hangar Control ON, shuttles land in vacuum & wait sealed until pressurized"),
                    new MsrGuideSpecRow("IC10 Pad Signals", "LandingPadCenter.Mode: 1=Idle, 2=Moving, 3=Holding, 4=Landed; Activate=1 clears")
                },
                "Enable Hangar Control on enclosed pressurized pads so shuttles hold safely for door/atmosphere cycling instead of aborting or flying through closed hangar doors.",
                new[] { MsrGuideTopicId.WallboardsAndIc10, MsrGuideTopicId.ContractsTermsMarket, MsrGuideTopicId.ResearchLivingLabs }),

            new MsrGuideTopic(
                MsrGuideTopicId.ResearchLivingLabs,
                MsrGuideCategory.FreightAndResearch,
                "Living R&D Labs & Firmware ROI",
                "Living R&D Labs",
                "Dedicated R&D clusters, Zero-Rob Lab WAN caps, Seed Grants & permanent Firmware",
                "research rd lab tech tree firmware seed grant clean certification zero rob wan cap scratch rvol",
                "Unlock Tier 2-4 hardware and permanent MSR-VE Firmware upgrades (Auto-DRS, SAN Deduplication, Low-Jitter Kernel + 2nd Lab Slot, Optical Tunnel Compression) by running live coupled VM fleets on dedicated R&D Lab clusters through 4 phases: Ingest, Lab Compute, Upload, and Verification.",
                "Real R&D compute grids scale elastically across idle racks while strict QoS caps guarantee lab datasets never steal bandwidth from customer production traffic. Ephemeral scratch storage (RVOL) trades durability for speed — losing a scratch VDEV simply rolls back up to 10% of the active phase instead of corrupting permanent client contracts.",
                new[]
                {
                    new MsrGuideSpecRow("4-Phase Pipeline", "1. WAN Ingest -> 2. Coupled Pod Compute -> 3. Upload -> 4. Verify"),
                    new MsrGuideSpecRow("Zero-Rob WAN Cap", "Configurable 10%-75% Lab WAN cap protects Production contracts"),
                    new MsrGuideSpecRow("Grant Boosts", "Free Standard (1.0x) · Optional Funded (1.30x) / Accelerated (1.65x) boosters"),
                    new MsrGuideSpecRow("Clean Certification", ">= 75% low-delay compute earns a generous completion credit rebate"),
                    new MsrGuideSpecRow("R&D Scratch (RVOL)", "Ephemeral scratch on R&D zpool; VDEV loss rolls back <= 10% phase")
                },
                "Research Auto-DRS and SAN Deduplication early in the Firmware track — their permanent datacenter-wide ROI pays back far faster than rushing raw T4 parts alone.",
                new[] { MsrGuideTopicId.ClustersAndRoles, MsrGuideTopicId.ZfsHierarchy, MsrGuideTopicId.ContractsTermsMarket })
        };

        public static MsrGuideTopic FindTopic(MsrGuideTopicId id)
        {
            for (int i = 0; i < AllTopics.Length; i++)
            {
                if (AllTopics[i].Id == id)
                    return AllTopics[i];
            }
            return AllTopics[0];
        }

        public static MsrGuideTopicId GetDefaultTopicForTab(MsrConsoleTabId tab, MsrVeNodeKind veKind)
        {
            switch (tab)
            {
                case MsrConsoleTabId.Hardware:   return MsrGuideTopicId.HardwareOverview;
                case MsrConsoleTabId.Monitoring: return MsrGuideTopicId.CpuOvercommitClocks;
                case MsrConsoleTabId.Contracts:  return MsrGuideTopicId.ContractsArchetypes;
                case MsrConsoleTabId.Trading:    return MsrGuideTopicId.TradingOrbitalFreight;
                case MsrConsoleTabId.Research:   return MsrGuideTopicId.ResearchLivingLabs;
                case MsrConsoleTabId.MsrVe:
                    switch (veKind)
                    {
                        case MsrVeNodeKind.ClusterStorage:         return MsrGuideTopicId.ZfsHierarchy;
                        case MsrVeNodeKind.ClusterNodes:           return MsrGuideTopicId.HaQuorumMaintenance;
                        case MsrVeNodeKind.ClusterPolicies:        return MsrGuideTopicId.CpuOvercommitClocks;
                        case MsrVeNodeKind.SiteRoot:
                        case MsrVeNodeKind.SiteFirewallAndTunnels: return MsrGuideTopicId.NetFirewallsTunnels;
                        case MsrVeNodeKind.ClusterVlans:           return MsrGuideTopicId.NetVlansAndQos;
                        default:                                   return MsrGuideTopicId.ClustersAndRoles;
                    }
                default:
                    return MsrGuideTopicId.HardwareOverview;
            }
        }
    }
}
