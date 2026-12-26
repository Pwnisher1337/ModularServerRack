using System.Xml.Serialization;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Pipes;
using LibConstruct;

namespace ModularServerRack
{
    [XmlInclude(typeof(MsrRackSaveData))]
    public class MsrRackSaveData : StructureSaveData
    {
        [XmlElement]
        public PlacementBoardHostSaveData RailBoard;

        [XmlElement]
        public bool HasThermalState;

        [XmlElement]
        public float ChassisTempC;

        [XmlElement]
        public bool ThermalShutdown;

        [XmlElement]
        public string SimulationStatePayload;
    }

    [XmlInclude(typeof(MsrWorkbenchSaveData))]
    public class MsrWorkbenchSaveData : StructureSaveData
    {
        [XmlElement]
        public PlacementBoardHostSaveData MountBoard;
    }

    [XmlInclude(typeof(MsrRackUnitSaveData))]
    public class MsrRackUnitSaveData : StructureSaveData
    {
        [XmlElement]
        public PlacementBoardStructureSaveData BoardPlacement;

        [XmlElement]
        public string GroupName;

        [XmlElement]
        public PlacementBoardHostSaveData HostedBoard;

        // Optional chassis-level Enterprise Firewall Appliance security & enclave fields
        [XmlElement]
        public bool HasFirewallConfig;

        [XmlElement]
        public string FwNetworkId;

        [XmlElement]
        public string FwAccessPin;

        [XmlElement]
        public bool FwWirelessEnabled;

        [XmlElement]
        public bool FwHideNetworkId;

        [XmlElement]
        public int FwAuthEpoch;

        [XmlElement]
        public bool FwIsDedicated;

        [XmlElement]
        public int FwBoundContractId;
    }

    [XmlInclude(typeof(MsrPortableServerSaveData))]
    public class MsrPortableServerSaveData : DynamicThingSaveData
    {
        [XmlElement]
        public int[] InstalledComponentHashes;

        [XmlElement]
        public string GroupName;
    }

    [XmlInclude(typeof(MsrComponentSaveData))]
    public class MsrComponentSaveData : StackableSaveData
    {
        [XmlElement]
        public float SmartHealth01 = 1.0f;
    }

    [XmlInclude(typeof(MsrFirewallModuleSaveData))]
    public class MsrFirewallModuleSaveData : StackableSaveData
    {
        [XmlElement]
        public string NetworkId;

        [XmlElement]
        public string AccessPin;

        [XmlElement]
        public bool WirelessEnabled;

        [XmlElement]
        public bool HideNetworkId;

        [XmlElement]
        public int AuthEpoch;
    }

    [XmlInclude(typeof(MsrMotherboardSaveData))]
    public class MsrMotherboardSaveData : MotherboardSaveData
    {
        [XmlArray]
        public string[] SavedCredentials;

        [XmlArray]
        public string[] DefinedGroups;
    }

    [XmlInclude(typeof(MsrWorldSimSaveData))]
    public class MsrWorldSimSaveData : ThingSaveData
    {
        public const string MarkerPrefabName = "__MsrWorldSimState__";

        [XmlElement]
        public string SimulationStatePayload;
    }
}
