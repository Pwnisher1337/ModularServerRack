using System.Collections.Generic;

namespace ModularServerRack
{
    public enum MsrComponentKind
    {
        None = 0,
        Cpu = 1,
        Ram = 2,
        Gpu = 3,
        Drive = 4,
        LanModule = 5,
        WanModule = 6,
        FirewallModule = 7
    }

    /// <summary>
    /// Canonical v2 PrefabNames and human-readable display strings (unique Msr* prefix prevents
    /// any collision with legacy v1 ModularServerRackMod prefabs).
    /// </summary>
    public static class MsrPrefabNames
    {
        // Structures
        public const string Rack12U = "StructureMsrRack12U";
        public const string Workbench = "StructureMsrWorkbench";
        public const string BladeWorkbench = "StructureMsrBladeWorkbench";
        public const string ComputeServer1U = "StructureMsrComputeServer1U";
        public const string ComputeServer2U = "StructureMsrComputeServer2U";
        public const string BladeChassis4U = "StructureMsrBladeChassis4U";
        public const string BladeAssemblyStandard = "StructureMsrBladeAssemblyS1";
        public const string BladeAssemblyHeavy = "StructureMsrBladeAssemblyH2";
        public const string BladeAssemblyGpu = "StructureMsrBladeAssemblyG1";
        public const string StorageServer2U = "StructureMsrStorageServer2U";
        public const string NetworkChassis1U = "StructureMsrNetworkChassis1U";
        public const string BlankingPlate1U = "StructureMsrBlankingPlate1U";
        public const string AccessSwitch1U = "StructureMsrAccessSwitch1U";
        public const string CoreSwitch2U = "StructureMsrCoreSwitch2U";
        public const string WanRouter1U = "StructureMsrWanRouter1U";
        public const string FirewallAppliance1U = "StructureMsrFirewallAppliance1U";

        // Construction Kits, Stackable Rack-Direct Hardware & Portable Assembled Servers / Blades
        public const string KitRack12U = "ItemMsrKitRack12U";
        public const string KitWorkbench = "ItemMsrKitWorkbench";
        public const string KitBladeWorkbench = "ItemMsrKitBladeWorkbench";
        public const string KitServers = "ItemMsrKitServers"; // Legacy sunset kit (hidden, kept for old-save safety)
        public const string KitBladeChassis4U = "ItemMsrKitBladeChassis4U";
        public const string ItemStorageServer2U = "ItemMsrStorageServer2U";
        public const string ItemBlankingPlate1U = "ItemMsrBlankingPlate1U";
        public const string ItemNetworkChassis1U = "ItemMsrNetworkChassis1U";
        public const string ItemAccessSwitch1U = "ItemMsrAccessSwitch1U";
        public const string ItemCoreSwitch2U = "ItemMsrCoreSwitch2U";
        public const string ItemWanRouter1U = "ItemMsrWanRouter1U";
        public const string ItemFirewallAppliance1U = "ItemMsrFirewallAppliance1U";
        public const string PortableComputeServer = "ItemMsrPortableComputeServer";
        public const string PortableComputeServer1U = "ItemMsrPortableComputeServer1U";
        public const string BladeStandard = "ItemMsrBladeStandard";
        public const string BladeHeavy = "ItemMsrBladeHeavy";
        public const string BladeGpu = "ItemMsrBladeGpu";
        public const string RackControlMotherboard = "ItemMsrRackControlMotherboard";
        public const string MonitoringMotherboard = "ItemMsrMonitoringMotherboard";
        public const string OperationsMotherboard = "ItemMsrOperationsMotherboard";
        public const string DiagnosticCartridge = "ItemMsrDiagnosticCartridge";
        public const string FirewallModule = "ItemMsrFirewallModule";

        // Handheld Component Items (T1..T4)
        public static string Cpu(int tier) => $"ItemMsrCpuT{tier}";
        public static string Ram(int tier) => $"ItemMsrRamT{tier}";
        public static string Gpu(int tier) => $"ItemMsrGpuT{tier}";
        public static string Drive(int tier) => $"ItemMsrDriveT{tier}";
        public static string LanModule(int tier) => $"ItemMsrLanModuleT{tier}";
        public static string WanModule(int tier) => $"ItemMsrWanModuleT{tier}";
        public static string FirewallModuleTier(int tier) => tier <= 1 ? FirewallModule : $"ItemMsrFirewallModuleT{tier}";

        public static readonly Dictionary<string, string> DisplayNames = new Dictionary<string, string>
        {
            [Rack12U] = "12U Server Rack",
            [Workbench] = "Server Assembly Workbench",
            [BladeWorkbench] = "Blade Assembly Workbench",
            [ComputeServer1U] = "1U Compute Server",
            [ComputeServer2U] = "2U Compute Server",
            [BladeChassis4U] = "4U Twin-Node Blade Enclosure",
            [BladeAssemblyStandard] = "Blade S1 (Workbench)",
            [BladeAssemblyHeavy] = "Blade H2 (Workbench)",
            [BladeAssemblyGpu] = "Blade G1 (Workbench)",
            [StorageServer2U] = "2U Storage Server",
            [NetworkChassis1U] = "1U Starter Network Chassis",
            [BlankingPlate1U] = "1U Blanking Plate",
            [AccessSwitch1U] = "1U Access Switch",
            [CoreSwitch2U] = "2U Core Switch",
            [WanRouter1U] = "1U WAN Edge Router",
            [FirewallAppliance1U] = "1U Firewall Appliance",

            [KitRack12U] = "Kit (12U Server Rack)",
            [KitWorkbench] = "Kit (Server Assembly Workbench)",
            [KitBladeWorkbench] = "Kit (Blade Assembly Workbench)",
            [KitServers] = "Kit (Rack Servers)",
            [KitBladeChassis4U] = "Kit (4U Blade Enclosure)",
            [ItemStorageServer2U] = "2U Storage Server",
            [ItemBlankingPlate1U] = "1U Blanking Plate",
            [ItemNetworkChassis1U] = "1U Starter Network Chassis",
            [ItemAccessSwitch1U] = "1U Access Switch",
            [ItemCoreSwitch2U] = "2U Core Switch",
            [ItemWanRouter1U] = "1U WAN Edge Router",
            [ItemFirewallAppliance1U] = "1U Firewall Appliance",
            [PortableComputeServer] = "Kit (2U Compute Server)",
            [PortableComputeServer1U] = "Kit (1U Compute Server)",
            [BladeStandard] = "Compute Blade S1 (1C / 8R)",
            [BladeHeavy] = "Compute Blade H2 (2C / 16R)",
            [BladeGpu] = "Compute Blade G1 (1C / 4R / 1G)",
            [RackControlMotherboard] = "Rack Control Motherboard",
            [MonitoringMotherboard] = "Datacenter Monitoring Motherboard",
            [OperationsMotherboard] = "Operations & R&D Motherboard",
            [DiagnosticCartridge] = "Server Diagnostic Cartridge",
            [FirewallModule] = "Hot-Swap Firewall & Crypto Module (Tier 1)",
            ["ItemMsrFirewallModuleT2"] = "Hot-Swap Firewall & Crypto Module (Tier 2)",
            ["ItemMsrFirewallModuleT3"] = "Hot-Swap Firewall & Crypto Module (Tier 3)",
            ["ItemMsrFirewallModuleT4"] = "Hot-Swap Firewall & Crypto Module (Tier 4)",

            ["ItemMsrCpuT1"] = "Server CPU (Tier 1)",
            ["ItemMsrCpuT2"] = "Server CPU (Tier 2)",
            ["ItemMsrCpuT3"] = "Server CPU (Tier 3)",
            ["ItemMsrCpuT4"] = "Server CPU (Tier 4)",

            ["ItemMsrRamT1"] = "Server RAM Module (Tier 1)",
            ["ItemMsrRamT2"] = "Server RAM Module (Tier 2)",
            ["ItemMsrRamT3"] = "Server RAM Module (Tier 3)",
            ["ItemMsrRamT4"] = "Server RAM Module (Tier 4)",

            ["ItemMsrGpuT1"] = "Compute GPU Accelerator (Tier 1)",
            ["ItemMsrGpuT2"] = "Compute GPU Accelerator (Tier 2)",
            ["ItemMsrGpuT3"] = "Compute GPU Accelerator (Tier 3)",
            ["ItemMsrGpuT4"] = "Compute GPU Accelerator (Tier 4)",

            ["ItemMsrDriveT1"] = "Hot-Swap Enterprise SSD (Tier 1)",
            ["ItemMsrDriveT2"] = "Hot-Swap Enterprise SSD (Tier 2)",
            ["ItemMsrDriveT3"] = "Hot-Swap Enterprise SSD (Tier 3)",
            ["ItemMsrDriveT4"] = "Hot-Swap Enterprise SSD (Tier 4)",

            ["ItemMsrLanModuleT1"] = "Hot-Swap LAN Switch Module (Tier 1)",
            ["ItemMsrLanModuleT2"] = "Hot-Swap LAN Switch Module (Tier 2)",
            ["ItemMsrLanModuleT3"] = "Hot-Swap LAN Switch Module (Tier 3)",
            ["ItemMsrLanModuleT4"] = "Hot-Swap LAN Switch Module (Tier 4)",

            ["ItemMsrWanModuleT1"] = "Hot-Swap WAN Uplink Module (Tier 1)",
            ["ItemMsrWanModuleT2"] = "Hot-Swap WAN Uplink Module (Tier 2)",
            ["ItemMsrWanModuleT3"] = "Hot-Swap WAN Uplink Module (Tier 3)",
            ["ItemMsrWanModuleT4"] = "Hot-Swap WAN Uplink Module (Tier 4)",
        };

        public static IEnumerable<string> AllPrefabNames() => DisplayNames.Keys;

        /// <summary>
        /// Returns true if <paramref name="prefabName"/> belongs to any Modular Server Rack structure or item.
        /// </summary>
        public static bool IsModPrefab(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName)) return false;
            if (DisplayNames.ContainsKey(prefabName)) return true;
            return prefabName.StartsWith("StructureMsr", System.StringComparison.Ordinal) ||
                   prefabName.StartsWith("ItemMsr", System.StringComparison.Ordinal);
        }

        /// <summary>
        /// Returns true for prefabs belonging to the Datacenter Servers module (Workbench, Compute/Storage/Network
        /// servers, T1-T4 components, server kits, and control motherboard). Core rack cabinet prefabs
        /// (Rack12U, KitRack12U, BlankingPlate1U) always remain enabled.
        /// </summary>
        public static bool IsServerModulePrefab(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName)) return false;
            if (prefabName == Rack12U || prefabName == KitRack12U ||
                prefabName == BlankingPlate1U || prefabName == ItemBlankingPlate1U)
                return false;
            return DisplayNames.ContainsKey(prefabName);
        }
    }
}
