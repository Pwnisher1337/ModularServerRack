using System;
using Assets.Scripts;
using Assets.Scripts.Objects;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    public readonly struct MsrCpuSpec
    {
        public readonly int Tier;
        public readonly int Cores;       // Physical cores (pCPU)
        public readonly float ClockGhz;  // Base clock speed in GHz
        public readonly float IdleWatts;
        public readonly float LoadWatts;

        /// <summary>Total physical clock pool in MHz (Cores * ClockGhz * 1000).</summary>
        public float TotalMhz => Cores * ClockGhz * 1000f;

        public MsrCpuSpec(int tier, int cores, float clockGhz, float idleWatts, float loadWatts)
        {
            Tier = tier;
            Cores = cores;
            ClockGhz = clockGhz;
            IdleWatts = idleWatts;
            LoadWatts = loadWatts;
        }
    }

    public readonly struct MsrRamSpec
    {
        public readonly int Tier;
        public readonly int CapacityGb;
        public readonly float IdleWatts;
        public readonly float LoadWatts;

        public MsrRamSpec(int tier, int capacityGb, float idleWatts, float loadWatts)
        {
            Tier = tier;
            CapacityGb = capacityGb;
            IdleWatts = idleWatts;
            LoadWatts = loadWatts;
        }
    }

    public readonly struct MsrGpuSpec
    {
        public readonly int Tier;
        public readonly int Cores;
        public readonly float ClockGhz;
        public readonly int VramGb;
        public readonly float IdleWatts;
        public readonly float LoadWatts;

        public float TotalMhz => Cores * ClockGhz * 1000f;

        public MsrGpuSpec(int tier, int cores, float clockGhz, int vramGb, float idleWatts, float loadWatts)
        {
            Tier = tier;
            Cores = cores;
            ClockGhz = clockGhz;
            VramGb = vramGb;
            IdleWatts = idleWatts;
            LoadWatts = loadWatts;
        }
    }

    public readonly struct MsrDriveSpec
    {
        public readonly int Tier;
        public readonly float CapacityTb;
        public readonly float ThroughputGbps; // GB/s
        public readonly float EnduranceGb;    // Rated SMART TBW endurance budget (GB)
        public readonly float IdleWatts;
        public readonly float LoadWatts;

        public MsrDriveSpec(int tier, float capacityTb, float throughputGbps, float enduranceGb, float idleWatts, float loadWatts)
        {
            Tier = tier;
            CapacityTb = capacityTb;
            ThroughputGbps = throughputGbps;
            EnduranceGb = enduranceGb;
            IdleWatts = idleWatts;
            LoadWatts = loadWatts;
        }
    }

    public readonly struct MsrLanSpec
    {
        public readonly int Tier;
        public readonly int MaxServers;        // Legacy Starter Chassis / generic server port count
        public readonly float FabricGbps;      // Legacy Starter Chassis / generic fabric Gbps
        public readonly int AccessServerPorts; // Dual-role: server ports when seated in 1U Access Switch
        public readonly float AccessUplinkGbps;// Dual-role: uplink Gbps when seated in 1U Access Switch
        public readonly int CoreTrunkPorts;    // Dual-role: trunk ports when seated in 2U Core Switch
        public readonly float CoreBackplaneGbps;// Dual-role: spine backplane Gbps when seated in 2U Core Switch
        public readonly float IdleWatts;
        public readonly float LoadWatts;

        public MsrLanSpec(
            int tier,
            int maxServers,
            float fabricGbps,
            int accessServerPorts,
            float accessUplinkGbps,
            int coreTrunkPorts,
            float coreBackplaneGbps,
            float idleWatts,
            float loadWatts)
        {
            Tier = tier;
            MaxServers = maxServers;
            FabricGbps = fabricGbps;
            AccessServerPorts = accessServerPorts;
            AccessUplinkGbps = accessUplinkGbps;
            CoreTrunkPorts = coreTrunkPorts;
            CoreBackplaneGbps = coreBackplaneGbps;
            IdleWatts = idleWatts;
            LoadWatts = loadWatts;
        }
    }

    public readonly struct MsrFirewallSpec
    {
        public readonly int Tier;
        public readonly float InspectedGbps;
        public readonly int MaxVlans;
        public readonly int MaxTunnels;
        public readonly float CryptoOverheadMult;
        public readonly float IdleWatts;
        public readonly float LoadWatts;

        public MsrFirewallSpec(
            int tier,
            float inspectedGbps,
            int maxVlans,
            int maxTunnels,
            float cryptoOverheadMult,
            float idleWatts,
            float loadWatts)
        {
            Tier = tier;
            InspectedGbps = inspectedGbps;
            MaxVlans = maxVlans;
            MaxTunnels = maxTunnels;
            CryptoOverheadMult = cryptoOverheadMult;
            IdleWatts = idleWatts;
            LoadWatts = loadWatts;
        }
    }

    public readonly struct MsrWanSpec
    {
        public readonly int Tier;
        public readonly float BandwidthGbps;
        public readonly int MaxUplinks;
        public readonly int LatencyMs;
        public readonly string LatencyLabel;
        public readonly float IdleWatts;
        public readonly float LoadWatts;

        public MsrWanSpec(int tier, float bandwidthGbps, int maxUplinks, int latencyMs, string latencyLabel, float idleWatts, float loadWatts)
        {
            Tier = tier;
            BandwidthGbps = bandwidthGbps;
            MaxUplinks = maxUplinks;
            LatencyMs = latencyMs;
            LatencyLabel = latencyLabel;
            IdleWatts = idleWatts;
            LoadWatts = loadWatts;
        }
    }

    /// <summary>
    /// Computed live hardware specifications for a single mounted rack unit (Compute / Storage / Network).
    /// </summary>
    public struct MsrUnitCapacity
    {
        public int CpuCores;        // Physical cores (pCPU)
        public float CpuMhz;        // Total physical CPU clock pool (MHz)
        public float MaxCpuClockGhz;
        public int RamGb;
        public int GpuCores;        // Physical GPU cores (pGPU)
        public float GpuMhz;        // Total physical GPU clock pool (MHz)
        public float MaxGpuClockGhz;
        public int GpuVramGb;

        public float AvgCpuClockGhz => CpuCores > 0 ? (CpuMhz / (CpuCores * 1000f)) : 0f;
        public float AvgGpuClockGhz => GpuCores > 0 ? (GpuMhz / (GpuCores * 1000f)) : 0f;

        public float StorageTb;
        public float StorageThroughputGbps; // GB/s
        public byte WarnDriveCount;
        public byte FailedDriveCount;

        public int LanMaxServers;
        public float LanFabricGbps;
        public int CoreTrunkPorts;
        public float CoreBackplaneGbps;

        public float WanBandwidthGbps;
        public int WanMaxUplinks;
        public int BestWanLatencyMs;
        public int BestWanTier;

        public int FirewallCount;
        public float FirewallInspectedGbps;
        public int FirewallMaxVlans;
        public int FirewallMaxTunnels;
        public int BestFirewallTier;

        public float IdleWatts;
        public float PeakLoadWatts;
        public float CpuDeltaWatts;
        public float RamDeltaWatts;
        public float GpuDeltaWatts;
        public float SsdDeltaWatts;
        public float LanDeltaWatts;
        public float WanDeltaWatts;
        public float FirewallDeltaWatts;
    }

    /// <summary>
    /// Computed live hardware specifications summed across all units mounted in a single 12U Server Rack.
    /// </summary>
    public struct MsrRackCapacity
    {
        public int ComputeServerCount;
        public int StorageServerCount;
        public int NetworkChassisCount;
        public int ManagedServerCount => ComputeServerCount + StorageServerCount;

        public int CpuCores;        // Physical cores (pCPU)
        public float CpuMhz;        // Total physical CPU clock pool (MHz)
        public float MaxCpuClockGhz;
        public int RamGb;
        public int GpuCores;        // Physical GPU cores (pGPU)
        public float GpuMhz;        // Total physical GPU clock pool (MHz)
        public float MaxGpuClockGhz;
        public int GpuVramGb;

        public float AvgCpuClockGhz => CpuCores > 0 ? (CpuMhz / (CpuCores * 1000f)) : 0f;
        public float AvgGpuClockGhz => GpuCores > 0 ? (GpuMhz / (GpuCores * 1000f)) : 0f;

        public float StorageTb;
        public float StorageThroughputGbps; // GB/s
        public int WarnDriveCount;
        public int FailedDriveCount;

        public int LanMaxServers;
        public float LanFabricGbps;
        public int CoreTrunkPorts;
        public float CoreBackplaneGbps;

        public float WanBandwidthGbps;
        public int WanMaxUplinks;
        public int BestWanLatencyMs;
        public int BestWanTier;

        public int FirewallCount;
        public float FirewallInspectedGbps;

        public float IdleWatts;
        public float PeakLoadWatts;
        public float CpuDeltaWatts;
        public float RamDeltaWatts;
        public float GpuDeltaWatts;
        public float SsdDeltaWatts;
        public float LanDeltaWatts;
        public float WanDeltaWatts;
        public float FirewallDeltaWatts;
    }

    /// <summary>
    /// Authoritative T1..T4 hardware specification registry calibrated for 20-75 Rack Stationeers datacenters
    /// (see docs/HARDWARE_AND_HOSTING_SPEC.md). Pure C# data &amp; calculations with zero UI dependencies.
    /// </summary>
    public static class MsrHardwareSpecs
    {
        // Chassis base electrical overhead (Watts, when host rack is online)
        public const float RackBaseIdleWatts         = 15f;
        public const float Compute1UChassisIdleWatts = 10f;
        public const float ComputeChassisIdleWatts   = 15f;
        public const float BladeChassis4UIdleWatts   = 40f;
        public const float StorageChassisIdleWatts      = 12f;
        public const float NetworkChassisIdleWatts      = 10f;
        public const float AccessSwitch1UIdleWatts      = 12f;
        public const float CoreSwitch2UIdleWatts        = 28f;
        public const float WanRouter1UIdleWatts         = 14f;
        public const float FirewallAppliance1UIdleWatts = 14f;
        public const float BlankingPlateIdleWatts       = 0f;

        // Tier 1 Hot-Swap Firewall & Mgmt Module baseline draw (also accessible via GetFirewall(1..4))
        public const float FirewallIdleWatts = 8f;
        public const float FirewallLoadWatts = 18f;

        // Reference clock speed (1 reference vCPU core = 2.4 GHz = 2,400 MHz)
        public const float ReferenceCoreClockGhz = 2.4f;
        public const float ReferenceCoreClockMhz = 2400f;

        // Server CPUs (2 sockets per 2U Compute Server: physical cores @ base GHz)
        private static readonly MsrCpuSpec[] CpuTiers =
        {
            new MsrCpuSpec(1,  8, 2.4f,  8f, 25f), // 19.2 GHz per CPU  (38.4 GHz dual-socket)
            new MsrCpuSpec(2, 16, 3.0f, 12f, 40f), // 48.0 GHz per CPU  (96.0 GHz dual-socket)
            new MsrCpuSpec(3, 32, 3.7f, 18f, 60f), // 118.4 GHz per CPU (236.8 GHz dual-socket)
            new MsrCpuSpec(4, 64, 4.4f, 25f, 85f), // 281.6 GHz per CPU (563.2 GHz dual-socket)
        };

        // ECC RAM Modules (8 DIMMs per 2U Compute Server; matches 4/6/8/12 chips visually)
        private static readonly MsrRamSpec[] RamTiers =
        {
            new MsrRamSpec(1,  16, 1f,  3f),
            new MsrRamSpec(2,  32, 2f,  5f),
            new MsrRamSpec(3,  64, 3f,  7f),
            new MsrRamSpec(4, 128, 4f, 10f),
        };

        // Compute GPU Accelerators (4 PCIe bays per 2U Compute Server: physical cores @ base GHz + 1:1 VRAM)
        private static readonly MsrGpuSpec[] GpuTiers =
        {
            new MsrGpuSpec(1,  8, 1.5f, 12, 10f,  45f), // 12.0 GHz per GPU
            new MsrGpuSpec(2, 16, 2.2f, 24, 15f,  70f), // 35.2 GHz per GPU
            new MsrGpuSpec(3, 32, 3.0f, 48, 22f, 105f), // 96.0 GHz per GPU
            new MsrGpuSpec(4, 64, 3.8f, 96, 30f, 150f), // 243.2 GHz per GPU
        };

        // Hot-Swap Enterprise SSDs (8 bays per 2U Storage Server)
        private static readonly MsrDriveSpec[] DriveTiers =
        {
            new MsrDriveSpec(1,  4f,  1.0f,    36_000f, 2f,  5f),
            new MsrDriveSpec(2, 12f,  2.5f,   140_000f, 3f,  7f),
            new MsrDriveSpec(3, 32f,  6.0f,   950_000f, 4f, 10f),
            new MsrDriveSpec(4, 80f, 14.0f, 5_000_000f, 5f, 14f),
        };

        // Hot-Swap LAN Switch Modules (dual-role across 1U Access Switch, 2U Core Switch, and 1U Starter Chassis)
        private static readonly MsrLanSpec[] LanTiers =
        {
            new MsrLanSpec(1,  6,  20f,  6,  10f,  4,  40f,  5f, 12f),
            new MsrLanSpec(2, 14,  80f, 10,  25f,  6, 120f,  8f, 20f),
            new MsrLanSpec(3, 30, 250f, 16,  60f,  8, 320f, 12f, 32f),
            new MsrLanSpec(4, 64, 800f, 24, 150f, 12, 800f, 18f, 50f),
        };

        // Hot-Swap WAN Uplink Modules (2 bays per 1U WAN Edge Router; also accepted by 1U Starter Chassis)
        private static readonly MsrWanSpec[] WanTiers =
        {
            new MsrWanSpec(1,  1f,  2, 40, "Standard",     5f, 14f),
            new MsrWanSpec(2,  5f,  6, 20, "Low",          8f, 24f),
            new MsrWanSpec(3, 20f, 16,  8, "Ultra-Low",   14f, 40f),
            new MsrWanSpec(4, 80f, 40,  2, "Quantum-Sync",22f, 65f),
        };

        // Hot-Swap Firewall & Crypto Modules (2 bays per 1U Firewall Appliance; T1 also fits 1U Starter Chassis)
        private static readonly MsrFirewallSpec[] FirewallTiers =
        {
            new MsrFirewallSpec(1,   4f,  4, 1, 1.40f,  8f, 18f),
            new MsrFirewallSpec(2,  15f,  8, 2, 1.30f, 12f, 28f),
            new MsrFirewallSpec(3,  50f, 12, 4, 1.20f, 18f, 44f),
            new MsrFirewallSpec(4, 160f, 16, 8, 1.10f, 26f, 68f),
        };

        private static int ClampTierIndex(int tier) => Mathf.Clamp(tier, 1, 4) - 1;

        public static MsrCpuSpec      GetCpu(int tier)      => CpuTiers[ClampTierIndex(tier)];
        public static MsrRamSpec      GetRam(int tier)      => RamTiers[ClampTierIndex(tier)];
        public static MsrGpuSpec      GetGpu(int tier)      => GpuTiers[ClampTierIndex(tier)];
        public static MsrDriveSpec    GetDrive(int tier)    => DriveTiers[ClampTierIndex(tier)];
        public static MsrLanSpec      GetLan(int tier)      => LanTiers[ClampTierIndex(tier)];
        public static MsrWanSpec      GetWan(int tier)      => WanTiers[ClampTierIndex(tier)];
        public static MsrFirewallSpec GetFirewall(int tier) => FirewallTiers[ClampTierIndex(tier)];

        public static MsrUnitCapacity ComputeBladeCapacity(MsrComputeBladeItem blade)
        {
            if (ReferenceEquals(blade, null) || blade.IsBeingDestroyed)
                return default;
            if (!GameManager.IsThread)
                return blade.GetCachedCapacity();
            return ComputeBladeCapacityUncached(blade);
        }

        internal static MsrUnitCapacity ComputeBladeCapacityUncached(MsrComputeBladeItem blade)
        {
            var cap = new MsrUnitCapacity();
            if (ReferenceEquals(blade, null) || blade.IsBeingDestroyed || blade.InstalledComponentHashes == null)
                return cap;

            int count = Math.Min(blade.InstalledComponentHashes.Length, blade.ComponentSlotCount);
            for (int i = 0; i < count; i++)
            {
                int hash = blade.InstalledComponentHashes[i];
                if (hash == 0) continue;
                if (!(Prefab.Find(hash) is MsrComponentItem comp)) continue;

                if (comp.Kind == MsrComponentKind.Cpu)
                {
                    var s = GetCpu(comp.Tier);
                    cap.CpuCores += s.Cores;
                    cap.CpuMhz += s.TotalMhz;
                    if (s.ClockGhz > cap.MaxCpuClockGhz) cap.MaxCpuClockGhz = s.ClockGhz;
                    cap.IdleWatts += s.IdleWatts;
                    cap.PeakLoadWatts += s.LoadWatts;
                    cap.CpuDeltaWatts += s.LoadWatts - s.IdleWatts;
                }
                else if (comp.Kind == MsrComponentKind.Ram)
                {
                    var s = GetRam(comp.Tier);
                    cap.RamGb += s.CapacityGb;
                    cap.IdleWatts += s.IdleWatts;
                    cap.PeakLoadWatts += s.LoadWatts;
                    cap.RamDeltaWatts += s.LoadWatts - s.IdleWatts;
                }
                else if (comp.Kind == MsrComponentKind.Gpu)
                {
                    var s = GetGpu(comp.Tier);
                    cap.GpuCores += s.Cores;
                    cap.GpuMhz += s.TotalMhz;
                    if (s.ClockGhz > cap.MaxGpuClockGhz) cap.MaxGpuClockGhz = s.ClockGhz;
                    cap.GpuVramGb += s.VramGb;
                    cap.IdleWatts += s.IdleWatts;
                    cap.PeakLoadWatts += s.LoadWatts;
                    cap.GpuDeltaWatts += s.LoadWatts - s.IdleWatts;
                }
            }
            return cap;
        }

        public static MsrUnitCapacity ComputeUnitCapacity(MsrRackUnit unit)
        {
            if (ReferenceEquals(unit, null) || unit.IsBeingDestroyed)
                return default;
            if (!GameManager.IsThread)
                return unit.GetCachedCapacity();
            return ComputeUnitCapacityUncached(unit);
        }

        internal static MsrUnitCapacity ComputeUnitCapacityUncached(MsrRackUnit unit)
        {
            var cap = new MsrUnitCapacity();
            if (ReferenceEquals(unit, null) || unit.IsBeingDestroyed) return cap;

            if (unit is MsrComputeServer compute)
            {
                float idleW = compute.ChassisIdleWatts;
                cap.IdleWatts = idleW;
                cap.PeakLoadWatts = idleW;

                if (compute.Slots != null)
                {
                    int count = Math.Min(compute.Slots.Count, compute.ComponentSlotCount);
                    for (int i = 0; i < count; i++)
                    {
                        if (!(compute.Slots[i]?.Get() is MsrComponentItem comp)) continue;
                        if (comp.Kind == MsrComponentKind.Cpu)
                        {
                            var s = GetCpu(comp.Tier);
                            cap.CpuCores += s.Cores;
                            cap.CpuMhz += s.TotalMhz;
                            if (s.ClockGhz > cap.MaxCpuClockGhz) cap.MaxCpuClockGhz = s.ClockGhz;
                            cap.IdleWatts += s.IdleWatts;
                            cap.PeakLoadWatts += s.LoadWatts;
                            cap.CpuDeltaWatts += s.LoadWatts - s.IdleWatts;
                        }
                        else if (comp.Kind == MsrComponentKind.Ram)
                        {
                            var s = GetRam(comp.Tier);
                            cap.RamGb += s.CapacityGb;
                            cap.IdleWatts += s.IdleWatts;
                            cap.PeakLoadWatts += s.LoadWatts;
                            cap.RamDeltaWatts += s.LoadWatts - s.IdleWatts;
                        }
                        else if (comp.Kind == MsrComponentKind.Gpu)
                        {
                            var s = GetGpu(comp.Tier);
                            cap.GpuCores += s.Cores;
                            cap.GpuMhz += s.TotalMhz;
                            if (s.ClockGhz > cap.MaxGpuClockGhz) cap.MaxGpuClockGhz = s.ClockGhz;
                            cap.GpuVramGb += s.VramGb;
                            cap.IdleWatts += s.IdleWatts;
                            cap.PeakLoadWatts += s.LoadWatts;
                            cap.GpuDeltaWatts += s.LoadWatts - s.IdleWatts;
                        }
                    }
                }
            }
            else if (unit is MsrBladeChassis4U enclosure)
            {
                int seated = enclosure.SeatedHostCount;
                if (seated > 0)
                {
                    cap.IdleWatts = BladeChassis4UIdleWatts;
                    cap.PeakLoadWatts = BladeChassis4UIdleWatts;
                    for (int b = 0; b < MsrBladeChassis4U.BayCount; b++)
                    {
                        MsrComputeBladeItem blade = enclosure.GetBladeInBay(b);
                        if (ReferenceEquals(blade, null) || blade.IsBeingDestroyed) continue;
                        MsrUnitCapacity bc = ComputeBladeCapacity(blade);
                        cap.CpuCores += bc.CpuCores;
                        cap.CpuMhz += bc.CpuMhz;
                        if (bc.MaxCpuClockGhz > cap.MaxCpuClockGhz) cap.MaxCpuClockGhz = bc.MaxCpuClockGhz;
                        cap.RamGb += bc.RamGb;
                        cap.GpuCores += bc.GpuCores;
                        cap.GpuMhz += bc.GpuMhz;
                        if (bc.MaxGpuClockGhz > cap.MaxGpuClockGhz) cap.MaxGpuClockGhz = bc.MaxGpuClockGhz;
                        cap.GpuVramGb += bc.GpuVramGb;
                        cap.IdleWatts += bc.IdleWatts;
                        cap.PeakLoadWatts += bc.PeakLoadWatts;
                        cap.CpuDeltaWatts += bc.CpuDeltaWatts;
                        cap.RamDeltaWatts += bc.RamDeltaWatts;
                        cap.GpuDeltaWatts += bc.GpuDeltaWatts;
                    }
                }
            }
            else if (unit is MsrStorageServer storage)
            {
                cap.IdleWatts = StorageChassisIdleWatts;
                cap.PeakLoadWatts = StorageChassisIdleWatts;

                // Thread-safe local copy of mirror: NEVER touch MsrHypervisorContext dictionaries on OnAtmosphericTick!
                MsrStorageUnitArrayMirror mirror = storage.ArrayMirror;
                byte t0 = 0, t1 = 0, t2 = 0, t3 = 0, t4 = 0, t5 = 0, t6 = 0, t7 = 0;
                bool h0 = false, h1 = false, h2 = false, h3 = false, h4 = false, h5 = false, h6 = false, h7 = false;
                bool isVdevFormat = mirror.HasInitializedState &&
                                    mirror.RebuildingBayIndex == MsrStorageArrayState.VdevFormatInitIndex;
                bool useRaidMath = mirror.HasInitializedState && (mirror.Mode != MsrRaidMode.Jbod || isVdevFormat);

                if (storage.Slots != null)
                {
                    int count = Math.Min(storage.Slots.Count, MsrStorageServer.DriveBayCount);
                    for (int i = 0; i < count; i++)
                    {
                        if (!(storage.Slots[i]?.Get() is MsrComponentItem comp)) continue;
                        if (comp.Kind != MsrComponentKind.Drive) continue;

                        if (comp.IsDriveFailed)
                        {
                            cap.FailedDriveCount++;
                            continue; // Dead SSD contributes 0 TB, 0 GB/s, and 0 W!
                        }
                        if (comp.IsDriveSmartWarn)
                            cap.WarnDriveCount++;

                        byte tier = (byte)Mathf.Clamp(comp.Tier, 1, 4);
                        var s = GetDrive(tier);
                        bool isUnassignedRaidBay = false;
                        if (useRaidMath && mirror.Mode != MsrRaidMode.Jbod && i != mirror.SpareBayIndex)
                        {
                            bool inMembers = false;
                            int mCnt = Math.Min((int)mirror.MemberCount, MsrStorageServer.DriveBayCount);
                            for (int m = 0; m < mCnt; m++)
                            {
                                if (MsrStorageArrayMath.UnpackSignedNibble(mirror.PackedLogicalBays, m) == i)
                                {
                                    inMembers = true;
                                    break;
                                }
                            }
                            isUnassignedRaidBay = !inMembers;
                        }
                        bool isStandbySpare = useRaidMath && (i == mirror.SpareBayIndex || isUnassignedRaidBay);
                        if (isStandbySpare)
                        {
                            cap.IdleWatts += s.IdleWatts;
                            cap.PeakLoadWatts += s.IdleWatts;
                            // Standby Hot Spare or unassigned RAIDZ/Mirror bay draws idle watts only (0 SsdDeltaWatts).
                        }
                        else
                        {
                            cap.IdleWatts += s.IdleWatts;
                            cap.PeakLoadWatts += s.LoadWatts;
                            cap.SsdDeltaWatts += s.LoadWatts - s.IdleWatts;
                        }

                        if (!useRaidMath)
                        {
                            cap.StorageTb += s.CapacityTb;
                            cap.StorageThroughputGbps += s.ThroughputGbps;
                        }

                        switch (i)
                        {
                            case 0: t0 = tier; h0 = true; break;
                            case 1: t1 = tier; h1 = true; break;
                            case 2: t2 = tier; h2 = true; break;
                            case 3: t3 = tier; h3 = true; break;
                            case 4: t4 = tier; h4 = true; break;
                            case 5: t5 = tier; h5 = true; break;
                            case 6: t6 = tier; h6 = true; break;
                            case 7: t7 = tier; h7 = true; break;
                        }
                    }
                }

                if (useRaidMath)
                {
                    MsrStorageArrayMath.ComputeCapacityFromMirror(
                        in mirror,
                        t0, t1, t2, t3, t4, t5, t6, t7,
                        h0, h1, h2, h3, h4, h5, h6, h7,
                        out float usableTb,
                        out float effIoGbps,
                        out _,
                        out _,
                        out _);
                    cap.StorageTb = usableTb;
                    cap.StorageThroughputGbps = effIoGbps;
                }
            }
            else if (unit is MsrNetworkChassis net)
            {
                cap.IdleWatts = NetworkChassisIdleWatts;
                cap.PeakLoadWatts = NetworkChassisIdleWatts;

                if (net.Slots != null)
                {
                    int count = Math.Min(net.Slots.Count, MsrNetworkChassis.ModuleBayCount);
                    for (int i = 0; i < count; i++)
                    {
                        if (!(net.Slots[i]?.Get() is MsrComponentItem comp)) continue;
                        if (comp.Kind == MsrComponentKind.LanModule)
                        {
                            var s = GetLan(comp.Tier);
                            cap.LanMaxServers += s.MaxServers;
                            cap.LanFabricGbps += s.FabricGbps;
                            cap.IdleWatts += s.IdleWatts;
                            cap.PeakLoadWatts += s.LoadWatts;
                            cap.LanDeltaWatts += s.LoadWatts - s.IdleWatts;
                        }
                        else if (comp.Kind == MsrComponentKind.WanModule)
                        {
                            var s = GetWan(comp.Tier);
                            cap.WanBandwidthGbps += s.BandwidthGbps;
                            cap.WanMaxUplinks += s.MaxUplinks;
                            if (cap.BestWanTier == 0 || s.Tier > cap.BestWanTier)
                            {
                                cap.BestWanTier = s.Tier;
                                cap.BestWanLatencyMs = s.LatencyMs;
                            }
                            cap.IdleWatts += s.IdleWatts;
                            cap.PeakLoadWatts += s.LoadWatts;
                            cap.WanDeltaWatts += s.LoadWatts - s.IdleWatts;
                        }
                        else if (comp.Kind == MsrComponentKind.FirewallModule)
                        {
                            var s = GetFirewall(comp.Tier);
                            cap.FirewallCount++;
                            cap.FirewallInspectedGbps += s.InspectedGbps;
                            cap.FirewallMaxVlans += s.MaxVlans;
                            cap.FirewallMaxTunnels += s.MaxTunnels;
                            if (s.Tier > cap.BestFirewallTier) cap.BestFirewallTier = s.Tier;
                            cap.IdleWatts += s.IdleWatts;
                            cap.PeakLoadWatts += s.LoadWatts;
                            cap.FirewallDeltaWatts += s.LoadWatts - s.IdleWatts;
                        }
                    }
                }
            }
            else if (unit is MsrAccessSwitch accSw)
            {
                cap.IdleWatts = AccessSwitch1UIdleWatts;
                cap.PeakLoadWatts = AccessSwitch1UIdleWatts;
                if (accSw.Slots != null)
                {
                    int count = Math.Min(accSw.Slots.Count, MsrAccessSwitch.ModuleBayCount);
                    for (int i = 0; i < count; i++)
                    {
                        if (!(accSw.Slots[i]?.Get() is MsrComponentItem comp) || comp.Kind != MsrComponentKind.LanModule)
                            continue;
                        var s = GetLan(comp.Tier);
                        cap.LanMaxServers += s.AccessServerPorts;
                        cap.LanFabricGbps += s.AccessUplinkGbps;
                        cap.IdleWatts += s.IdleWatts;
                        cap.PeakLoadWatts += s.LoadWatts;
                        cap.LanDeltaWatts += s.LoadWatts - s.IdleWatts;
                    }
                }
            }
            else if (unit is MsrCoreSwitch coreSw)
            {
                cap.IdleWatts = CoreSwitch2UIdleWatts;
                cap.PeakLoadWatts = CoreSwitch2UIdleWatts;
                if (coreSw.Slots != null)
                {
                    int count = Math.Min(coreSw.Slots.Count, MsrCoreSwitch.ModuleBayCount);
                    for (int i = 0; i < count; i++)
                    {
                        if (!(coreSw.Slots[i]?.Get() is MsrComponentItem comp) || comp.Kind != MsrComponentKind.LanModule)
                            continue;
                        var s = GetLan(comp.Tier);
                        cap.CoreTrunkPorts += s.CoreTrunkPorts;
                        cap.CoreBackplaneGbps += s.CoreBackplaneGbps;
                        cap.IdleWatts += s.IdleWatts;
                        cap.PeakLoadWatts += s.LoadWatts;
                        cap.LanDeltaWatts += s.LoadWatts - s.IdleWatts;
                    }
                }
            }
            else if (unit is MsrWanRouter wanRtr)
            {
                cap.IdleWatts = WanRouter1UIdleWatts;
                cap.PeakLoadWatts = WanRouter1UIdleWatts;
                if (wanRtr.Slots != null)
                {
                    int count = Math.Min(wanRtr.Slots.Count, MsrWanRouter.ModuleBayCount);
                    for (int i = 0; i < count; i++)
                    {
                        if (!(wanRtr.Slots[i]?.Get() is MsrComponentItem comp) || comp.Kind != MsrComponentKind.WanModule)
                            continue;
                        var s = GetWan(comp.Tier);
                        cap.WanBandwidthGbps += s.BandwidthGbps;
                        cap.WanMaxUplinks += s.MaxUplinks;
                        if (cap.BestWanTier == 0 || s.Tier > cap.BestWanTier)
                        {
                            cap.BestWanTier = s.Tier;
                            cap.BestWanLatencyMs = s.LatencyMs;
                        }
                        cap.IdleWatts += s.IdleWatts;
                        cap.PeakLoadWatts += s.LoadWatts;
                        cap.WanDeltaWatts += s.LoadWatts - s.IdleWatts;
                    }
                }
            }
            else if (unit is MsrFirewallAppliance fwApp)
            {
                cap.IdleWatts = FirewallAppliance1UIdleWatts;
                cap.PeakLoadWatts = FirewallAppliance1UIdleWatts;
                if (fwApp.Slots != null)
                {
                    int count = Math.Min(fwApp.Slots.Count, MsrFirewallAppliance.ModuleBayCount);
                    for (int i = 0; i < count; i++)
                    {
                        if (!(fwApp.Slots[i]?.Get() is MsrComponentItem comp) || comp.Kind != MsrComponentKind.FirewallModule)
                            continue;
                        var s = GetFirewall(comp.Tier);
                        cap.FirewallCount++;
                        cap.FirewallInspectedGbps += s.InspectedGbps;
                        cap.FirewallMaxVlans += s.MaxVlans;
                        cap.FirewallMaxTunnels += s.MaxTunnels;
                        if (s.Tier > cap.BestFirewallTier) cap.BestFirewallTier = s.Tier;
                        cap.IdleWatts += s.IdleWatts;
                        cap.PeakLoadWatts += s.LoadWatts;
                        cap.FirewallDeltaWatts += s.LoadWatts - s.IdleWatts;
                    }
                }
            }

            return cap;
        }

        public static MsrRackCapacity ComputeRackCapacity(MsrRack12U rack)
        {
            var total = new MsrRackCapacity
            {
                IdleWatts = RackBaseIdleWatts,
                PeakLoadWatts = RackBaseIdleWatts
            };

            if (ReferenceEquals(rack, null) || rack.IsBeingDestroyed || rack.RailBoard?.Structures == null)
                return total;

            var list = rack.RailBoard.Structures;
            for (int i = 0; i < list.Count; i++)
            {
                if (!(list[i] is MsrRackUnit unit) || ReferenceEquals(unit, null) || unit.IsBeingDestroyed)
                    continue;

                if (unit is MsrComputeServer) total.ComputeServerCount++;
                else if (unit is IMsrComputeHostContainer container) total.ComputeServerCount += container.LanPortDemand;
                else if (unit is MsrStorageServer) total.StorageServerCount++;
                else if (unit is MsrNetworkChassis || unit is MsrNetworkApplianceBase) total.NetworkChassisCount++;

                MsrUnitCapacity u = ComputeUnitCapacity(unit);
                total.CpuCores += u.CpuCores;
                total.CpuMhz += u.CpuMhz;
                if (u.MaxCpuClockGhz > total.MaxCpuClockGhz) total.MaxCpuClockGhz = u.MaxCpuClockGhz;
                total.RamGb += u.RamGb;
                total.GpuCores += u.GpuCores;
                total.GpuMhz += u.GpuMhz;
                if (u.MaxGpuClockGhz > total.MaxGpuClockGhz) total.MaxGpuClockGhz = u.MaxGpuClockGhz;
                total.GpuVramGb += u.GpuVramGb;
                total.StorageTb += u.StorageTb;
                total.StorageThroughputGbps += u.StorageThroughputGbps;
                total.WarnDriveCount += u.WarnDriveCount;
                total.FailedDriveCount += u.FailedDriveCount;
                total.LanMaxServers += u.LanMaxServers;
                total.LanFabricGbps += u.LanFabricGbps;
                total.CoreTrunkPorts += u.CoreTrunkPorts;
                total.CoreBackplaneGbps += u.CoreBackplaneGbps;
                total.WanBandwidthGbps += u.WanBandwidthGbps;
                total.WanMaxUplinks += u.WanMaxUplinks;
                if (u.BestWanTier > total.BestWanTier)
                {
                    total.BestWanTier = u.BestWanTier;
                    total.BestWanLatencyMs = u.BestWanLatencyMs;
                }
                total.FirewallCount += u.FirewallCount;
                total.FirewallInspectedGbps += u.FirewallInspectedGbps;
                total.IdleWatts += u.IdleWatts;
                total.PeakLoadWatts += u.PeakLoadWatts;
            }

            return total;
        }

        public static MsrSecurityLevel EvaluateSecurityLevel(MsrFirewallModuleItem primaryFw, bool hostRackOnline)
        {
            if (primaryFw == null || primaryFw.IsBeingDestroyed || !hostRackOnline)
                return MsrSecurityLevel.AirGappedUnprotected;

            // Level 2 Hardened Black Box: Online Firewall + PIN Lock ON + Wireless OFF (Air-Gapped)
            if (primaryFw.HasPin && !primaryFw.WirelessEnabled)
                return MsrSecurityLevel.HardenedBlackBox;

            return MsrSecurityLevel.EncryptedPerimeter;
        }

        public static MsrSecurityLevel EvaluateNetworkSecurityLevel(
            IMsrFirewallEndpoint primaryFw,
            bool primaryOnline,
            int onlineFirewallCount,
            int hardenedOnlineFirewallCount,
            out bool isBridgedAirGapBroken)
        {
            isBridgedAirGapBroken = false;
            if (primaryFw == null || primaryFw.IsEndpointDestroyed || !primaryOnline || onlineFirewallCount <= 0)
                return MsrSecurityLevel.AirGappedUnprotected;

            int unhardenedOnlineCount = onlineFirewallCount - hardenedOnlineFirewallCount;
            if (hardenedOnlineFirewallCount > 0 && unhardenedOnlineCount == 0)
                return MsrSecurityLevel.HardenedBlackBox;

            isBridgedAirGapBroken = hardenedOnlineFirewallCount > 0 && unhardenedOnlineCount > 0;
            return MsrSecurityLevel.EncryptedPerimeter;
        }

        public static string FormatSecurityLevelShort(MsrSecurityLevel level)
        {
            switch (level)
            {
                case MsrSecurityLevel.HardenedBlackBox:   return "Hardened Air-Gap";
                case MsrSecurityLevel.EncryptedPerimeter: return "Firewall Active";
                default:                                  return "No Firewall";
            }
        }

        public static string FormatPower(float watts)
        {
            if (watts >= 1000f)
                return $"{watts / 1000f:F2} kW";
            return $"{watts:F0} W";
        }

        public static string FormatCapacityGb(int gb)
        {
            if (gb >= 1024)
                return $"{gb / 1024f:F2} TB";
            return $"{gb} GB";
        }

        public static string FormatStorageTb(float tb)
        {
            if (tb >= 1000f)
                return $"{tb / 1000f:F2} PB";
            if (tb < 100f && Math.Abs(tb - Mathf.Round(tb)) >= 0.05f)
                return $"{tb:F1} TB";
            return $"{tb:F0} TB";
        }

        public static string FormatBandwidthGbps(float gbps)
        {
            if (gbps >= 1000f)
                return $"{gbps / 1000f:F2} Tbps";
            return $"{gbps:F0} Gbps";
        }

        public static string FormatCpuFreqMhz(float mhz)
        {
            if (mhz >= 1_000_000f)
                return $"{mhz / 1_000_000f:F2} THz";
            if (mhz >= 10_000f)
                return $"{mhz / 1000f:F1} GHz";
            if (mhz >= 1000f)
                return $"{mhz / 1000f:F2} GHz";
            return $"{mhz:F0} MHz";
        }

        public static string FormatGpuCoresAndClock(int cores, float mhz, int vramGb)
        {
            if (cores <= 0) return "0 pGPU";
            string freqStr = FormatCpuFreqMhz(mhz);
            return vramGb > 0
                ? $"{cores} pGPU ({freqStr} \u00b7 {vramGb} GB)"
                : $"{cores} pGPU ({freqStr})";
        }

        public static int MigrateLegacyTflopsToGpuCores(float legacyTflops, int tier)
        {
            if (legacyTflops <= 0.01f) return 0;
            int t = Mathf.Clamp(tier, 1, 4);
            float oldCardTf = t == 1 ? 15f : (t == 2 ? 40f : (t == 3 ? 100f : 240f));
            int newCardCores = GetGpu(t).Cores; // 8, 16, 32, 64
            int raw = Mathf.RoundToInt((legacyTflops / oldCardTf) * newCardCores * 0.5f) * 2;
            return Math.Max(2, raw);
        }

        public static string FormatComponentSpecBadge(MsrComponentKind kind, int tier)
        {
            switch (kind)
            {
                case MsrComponentKind.Cpu:
                {
                    var s = GetCpu(tier);
                    return $"{s.Cores} pCPU @ {s.ClockGhz:F1} GHz ({s.TotalMhz / 1000f:F1} GHz)";
                }
                case MsrComponentKind.Ram:
                {
                    var s = GetRam(tier);
                    return $"{s.CapacityGb} GB ECC";
                }
                case MsrComponentKind.Gpu:
                {
                    var s = GetGpu(tier);
                    return $"{s.Cores} pGPU @ {s.ClockGhz:F1} GHz ({s.VramGb} GB VRAM)";
                }
                case MsrComponentKind.Drive:
                {
                    var s = GetDrive(tier);
                    return $"{s.CapacityTb:F0} TB · {s.ThroughputGbps:F1} GB/s";
                }
                case MsrComponentKind.LanModule:
                {
                    var s = GetLan(tier);
                    return $"{s.MaxServers} Srv · {s.FabricGbps:F0} Gbps";
                }
                case MsrComponentKind.WanModule:
                {
                    var s = GetWan(tier);
                    return $"{s.BandwidthGbps:F0} Gbps · {s.MaxUplinks} Up · {s.LatencyMs}ms";
                }
                case MsrComponentKind.FirewallModule:
                {
                    var s = GetFirewall(tier);
                    return $"{s.InspectedGbps:F0} Gbps · {s.MaxVlans} VLAN · {s.MaxTunnels} Tun";
                }
                default:
                    return string.Empty;
            }
        }
    }
}
