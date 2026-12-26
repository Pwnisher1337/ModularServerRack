using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using LibConstruct;

namespace ModularServerRack
{
    /// <summary>
    /// Unified management &amp; security endpoint implemented by both the dedicated
    /// <see cref="MsrFirewallAppliance"/> chassis and the legacy <see cref="MsrFirewallModuleItem"/> card,
    /// allowing Laptop wireless roaming, PIN authentication, and Multi-Site WAN Tunnels to work seamlessly across both.
    /// </summary>
    public interface IMsrFirewallEndpoint
    {
        long FirewallRefId { get; }
        string FirewallDisplayName { get; }
        string MgmtNetworkId { get; }
        string AccessPin { get; }
        bool HasPin { get; }
        bool WirelessEnabled { get; }
        bool HideNetworkId { get; }
        int AuthEpoch { get; }
        bool IsDedicatedEnclave { get; }
        int BoundContractId { get; }
        bool IsEndpointDestroyed { get; }
        MsrRack12U GetParentRack();
        bool IsFirewallOnline(out MsrRack12U rack);
        bool VerifyPin(string pin);
        bool VerifyCredential(string savedPin, int savedEpoch);
        int NextAuthEpoch(string networkId, string accessPin, bool forceRevoke);
        void ApplyConfig(string networkId, string accessPin, bool wirelessEnabled, bool hideNetworkId, int authEpoch);
    }

    public static class MsrFirewallEndpoints
    {
        public static IMsrFirewallEndpoint FindActive(long refId)
        {
            if (refId == 0L) return null;
            foreach (MsrFirewallAppliance app in MsrFirewallAppliance.ActiveAppliances)
            {
                if (app != null && !app.IsBeingDestroyed && app.ReferenceId == refId)
                    return app;
            }
            foreach (MsrFirewallModuleItem mod in MsrFirewallModuleItem.ActiveModules)
            {
                if (mod != null && !mod.IsBeingDestroyed && mod.ReferenceId == refId)
                    return mod;
            }
            return null;
        }
    }

    // =========================================================================
    // BASE DEDICATED ENTERPRISE NETWORKING / SECURITY APPLIANCE
    // =========================================================================
    public abstract class MsrNetworkApplianceBase : MsrServerUnitBase
    {
        protected bool _isPowerLit;

        public abstract int BayCount { get; }
        public abstract MsrComponentKind AcceptedComponentKind { get; }
        public abstract float ChassisIdleWatts { get; }
        protected abstract string EmptyBayDeconstructError { get; }

        public MsrRack12U GetParentRack()
        {
            if (Board is RackRailBoard rb && rb.Origin != null)
            {
                MsrRack12U rack = rb.Origin.GetComponentInParent<MsrRack12U>();
                if (rack != null && !rack.IsBeingDestroyed)
                    return rack;
            }
            return null;
        }

        public bool IsSeatedInOnlineRack(out MsrRack12U rack)
        {
            rack = GetParentRack();
            return rack != null && rack.IsEffectivelyOnline;
        }

        public bool IsSeatedInPoweredRack(out MsrRack12U rack)
        {
            rack = GetParentRack();
            return rack != null && rack.IsEffectivelyPowered;
        }

        public override void SetStatusVisuals(bool powerLit, bool busyLit, bool warnLit)
        {
            _isPowerLit = powerLit;
            base.SetStatusVisuals(powerLit, busyLit, warnLit);
            SyncInstalledModuleLeds(powerLit, locateOverride: false);
        }

        public override void SetLocateVisual(bool blinkOn)
        {
            base.SetLocateVisual(blinkOn);
            SyncInstalledModuleLeds(blinkOn, locateOverride: true);
        }

        public override void OnFinishedLoad()
        {
            base.OnFinishedLoad();
            if (!IsCursor)
                SyncInstalledModuleLeds(_isPowerLit, locateOverride: false);
        }

        public override void OnChildEnterInventory(DynamicThing newChild)
        {
            base.OnChildEnterInventory(newChild);
            if (newChild is MsrComponentItem mod)
                ApplyModuleLedState(mod, _isPowerLit, locateOverride: false);
            NotifyParentRackHardwareChanged();
        }

        public override void OnChildExitInventory(DynamicThing previousChild)
        {
            base.OnChildExitInventory(previousChild);
            if (previousChild is MsrComponentItem mod)
                mod.SetPowerVisual(false);
            NotifyParentRackHardwareChanged();
        }

        protected void NotifyParentRackHardwareChanged()
        {
            InvalidateCapacityCache();
            GetParentRack()?.NotifyHardwareChanged();
        }

        protected override bool IsComponentAllowedInSlot(MsrComponentItem comp, int slotIndex)
        {
            return comp != null && comp.Kind == AcceptedComponentKind;
        }

        protected override void OnSingleComponentInstalled(MsrComponentItem spawned)
        {
            if (spawned != null)
                ApplyModuleLedState(spawned, _isPowerLit, locateOverride: false);
            NotifyParentRackHardwareChanged();
        }

        public override DelayedActionInstance HandleSwitch(
            Interaction interaction, int slot, DelayedActionInstance result, bool doAction = true, bool force = false)
        {
            return HandleHardwareSlotSwitch(interaction, slot, result, doAction, force);
        }

        protected override CanConstructInfo CanDeconstruct()
        {
            if (Slots != null)
            {
                for (int i = 0; i < Slots.Count; i++)
                {
                    if (Slots[i] != null && Slots[i].Get() != null)
                        return CanConstructInfo.InvalidPlacement(EmptyBayDeconstructError);
                }
            }
            return base.CanDeconstruct();
        }

        protected void SyncInstalledModuleLeds(bool lit, bool locateOverride)
        {
            if (Slots == null) return;
            int count = Math.Min(Slots.Count, BayCount);
            for (int i = 0; i < count; i++)
            {
                if (Slots[i]?.Get() is MsrComponentItem mod)
                    ApplyModuleLedState(mod, lit, locateOverride);
            }
        }

        protected virtual void ApplyModuleLedState(MsrComponentItem mod, bool lit, bool locateOverride)
        {
            if (mod == null) return;
            mod.SetPowerVisual(lit);
        }
    }

    // =========================================================================
    // 1. 1U ACCESS SWITCH (2 LAN Switch Module Bays — Server Access Edge)
    // =========================================================================
    public class MsrAccessSwitch : MsrNetworkApplianceBase
    {
        public const int ModuleBayCount = Models.RackSpecs.Enterprise1UModuleBayCount; // 2

        public override int BayCount => ModuleBayCount;
        public override MsrComponentKind AcceptedComponentKind => MsrComponentKind.LanModule;
        public override float ChassisIdleWatts => Simulation.MsrHardwareSpecs.AccessSwitch1UIdleWatts;
        protected override string EmptyBayDeconstructError =>
            "Remove all installed LAN modules before removing this access switch.";
    }

    // =========================================================================
    // 2. 2U CORE SWITCH (4 LAN Trunk Module Bays — Spine-Leaf Backbone)
    // =========================================================================
    public class MsrCoreSwitch : MsrNetworkApplianceBase
    {
        public const int ModuleBayCount = Models.RackSpecs.CoreSwitchBayCount; // 4

        public override int BayCount => ModuleBayCount;
        public override MsrComponentKind AcceptedComponentKind => MsrComponentKind.LanModule;
        public override float ChassisIdleWatts => Simulation.MsrHardwareSpecs.CoreSwitch2UIdleWatts;
        protected override string EmptyBayDeconstructError =>
            "Remove all installed LAN trunk modules before removing this core switch.";
    }

    // =========================================================================
    // 3. 1U WAN EDGE ROUTER (2 WAN Uplink Module Bays — Carrier / SatCom Edge)
    // =========================================================================
    public class MsrWanRouter : MsrNetworkApplianceBase
    {
        public const int ModuleBayCount = Models.RackSpecs.Enterprise1UModuleBayCount; // 2

        public override int BayCount => ModuleBayCount;
        public override MsrComponentKind AcceptedComponentKind => MsrComponentKind.WanModule;
        public override float ChassisIdleWatts => Simulation.MsrHardwareSpecs.WanRouter1UIdleWatts;
        protected override string EmptyBayDeconstructError =>
            "Remove all installed WAN modules before removing this WAN router.";
    }

    // =========================================================================
    // 4. 1U FIREWALL APPLIANCE (2 Firewall/Crypto Module Bays + Chassis Security Policy)
    // =========================================================================
    public class MsrFirewallAppliance : MsrNetworkApplianceBase, IMsrFirewallEndpoint
    {
        public const int ModuleBayCount = Models.RackSpecs.Enterprise1UModuleBayCount; // 2
        private const ushort NetFlagFirewallConfig = 1024;

        public static readonly HashSet<MsrFirewallAppliance> ActiveAppliances = new HashSet<MsrFirewallAppliance>();

        public string MgmtNetworkId = MsrFirewallModuleItem.DefaultNetworkId;
        public string AccessPin = string.Empty;
        public bool WirelessEnabled = true;
        public bool HideNetworkId = false;
        public int AuthEpoch = 1;
        public bool IsDedicated = false;
        public int BoundContractId = 0;

        public long FirewallRefId => ReferenceId;
        public string FirewallDisplayName => DiegeticLabelKit.TryGetCustomLabel(this, out string custom) ? custom : "1U Firewall Appliance";
        string IMsrFirewallEndpoint.MgmtNetworkId => MgmtNetworkId;
        string IMsrFirewallEndpoint.AccessPin => AccessPin;
        public bool HasPin => !string.IsNullOrEmpty(AccessPin);
        bool IMsrFirewallEndpoint.WirelessEnabled => WirelessEnabled;
        bool IMsrFirewallEndpoint.HideNetworkId => HideNetworkId;
        int IMsrFirewallEndpoint.AuthEpoch => AuthEpoch;
        public bool IsDedicatedEnclave => IsDedicated;
        int IMsrFirewallEndpoint.BoundContractId => BoundContractId;
        public bool IsEndpointDestroyed => IsBeingDestroyed;

        public bool IsFirewallOnline(out MsrRack12U rack)
        {
            return IsSeatedInOnlineRack(out rack) && HasAnyInstalledFirewallModule;
        }

        public override int BayCount => ModuleBayCount;
        public override MsrComponentKind AcceptedComponentKind => MsrComponentKind.FirewallModule;
        public override float ChassisIdleWatts => Simulation.MsrHardwareSpecs.FirewallAppliance1UIdleWatts;
        protected override string EmptyBayDeconstructError =>
            "Remove all installed Firewall modules before removing this firewall appliance.";

        public bool HasAnyInstalledFirewallModule
        {
            get
            {
                if (Slots == null) return false;
                int count = Math.Min(Slots.Count, ModuleBayCount);
                for (int i = 0; i < count; i++)
                {
                    if (Slots[i]?.Get() is MsrComponentItem comp && comp.Kind == MsrComponentKind.FirewallModule)
                        return true;
                }
                return false;
            }
        }

        public override void Awake()
        {
            base.Awake();
            if (!IsCursor)
                ActiveAppliances.Add(this);
        }

        public override void OnFinishedLoad()
        {
            base.OnFinishedLoad();
            if (!IsCursor)
                ActiveAppliances.Add(this);
        }

        public override void OnDestroy()
        {
            ActiveAppliances.Remove(this);
            base.OnDestroy();
        }

        public override void OnMountedToBoard(PlacementBoard board)
        {
            base.OnMountedToBoard(board);
            TryAssignDefaultFirewallIdForSite();
        }

        private void TryAssignDefaultFirewallIdForSite()
        {
            if (IsCursor || IsBeingDestroyed) return;
            if (GameManager.GameState != Assets.Scripts.GridSystem.GameState.Running) return;
            if (Simulation.MsrHypervisorContext.WorldLoadGraceRemainingSec > 0f) return;
            if (AuthEpoch != 1 || HasPin) return;
            if (!string.Equals(MgmtNetworkId, MsrFirewallModuleItem.DefaultNetworkId, StringComparison.OrdinalIgnoreCase))
                return;

            MsrRack12U rack = GetParentRack();
            if (rack == null || rack.IsCursor || rack.IsBeingDestroyed) return;

            long scopeId = Simulation.MsrHypervisorContext.GetNetworkScopeId(rack.DataCableNetwork, rack);
            Simulation.MsrSiteNetworkConfig siteCfg = Simulation.MsrHypervisorContext.EnsureSiteIdentity(scopeId);
            if (siteCfg != null && siteCfg.SiteNumber > 0)
            {
                MgmtNetworkId = Simulation.MsrSiteNetworkConfig.FormatDefaultNetworkCode(siteCfg.SiteNumber);
                MarkFirewallConfigDirty();
            }
        }

        public bool VerifyPin(string pin)
        {
            if (!HasPin) return true;
            return string.Equals(AccessPin, pin ?? string.Empty, StringComparison.Ordinal);
        }

        public bool VerifyCredential(string savedPin, int savedEpoch)
        {
            if (!HasPin) return true;
            return savedEpoch == AuthEpoch && string.Equals(AccessPin, savedPin ?? string.Empty, StringComparison.Ordinal);
        }

        public int NextAuthEpoch(string networkId, string accessPin, bool forceRevoke)
        {
            bool credentialChanged =
                !string.Equals(AccessPin, MsrFirewallModuleItem.SanitizePin(accessPin), StringComparison.Ordinal) ||
                !string.Equals(MgmtNetworkId, MsrFirewallModuleItem.SanitizeNetworkId(networkId), StringComparison.Ordinal);
            return forceRevoke || credentialChanged ? AuthEpoch + 1 : AuthEpoch;
        }

        public void ApplyConfig(string networkId, string accessPin, bool wirelessEnabled, bool hideNetworkId, int authEpoch)
        {
            MgmtNetworkId = MsrFirewallModuleItem.SanitizeNetworkId(networkId);
            AccessPin = MsrFirewallModuleItem.SanitizePin(accessPin);
            WirelessEnabled = wirelessEnabled;
            HideNetworkId = hideNetworkId;
            AuthEpoch = Math.Max(AuthEpoch, authEpoch);
            MarkFirewallConfigDirty();
            SyncInstalledModuleLeds(_isPowerLit, locateOverride: false);
            MsrRack12U.BumpHardwareRevision();
        }

        public void SetDedicatedMode(bool isDedicated, int boundContractId = 0)
        {
            IsDedicated = isDedicated;
            BoundContractId = isDedicated ? Math.Max(0, boundContractId) : 0;
            MarkFirewallConfigDirty();
            MsrRack12U.BumpHardwareRevision();
        }

        private void MarkFirewallConfigDirty()
        {
            if (NetworkManager.IsServer)
                NetworkUpdateFlags |= NetFlagFirewallConfig;
        }

        protected override void ApplyModuleLedState(MsrComponentItem mod, bool lit, bool locateOverride)
        {
            if (mod == null) return;
            if (!locateOverride && mod.Kind == MsrComponentKind.FirewallModule)
            {
                if (mod.LedGroup == null)
                    mod.LedGroup = mod.GetComponentInChildren<MsrDynamicLedGroup>(includeInactive: true);
                if (mod.LedGroup != null)
                {
                    if (!lit) mod.LedGroup.SetLit(false);
                    else mod.LedGroup.SetChannels(green: true, cyan: IsDedicated, amber: HasPin, red: false);
                }
                return;
            }
            base.ApplyModuleLedState(mod, lit, locateOverride);
        }

        public override ThingSaveData SerializeSave()
        {
            ThingSaveData save = base.SerializeSave();
            if (save is MsrRackUnitSaveData data)
            {
                data.HasFirewallConfig = true;
                data.FwNetworkId = MgmtNetworkId;
                data.FwAccessPin = AccessPin;
                data.FwWirelessEnabled = WirelessEnabled;
                data.FwHideNetworkId = HideNetworkId;
                data.FwAuthEpoch = AuthEpoch;
                data.FwIsDedicated = IsDedicated;
                data.FwBoundContractId = BoundContractId;
            }
            return save;
        }

        public override void DeserializeSave(ThingSaveData savedData)
        {
            base.DeserializeSave(savedData);
            if (savedData is MsrRackUnitSaveData data && data.HasFirewallConfig)
            {
                MgmtNetworkId = MsrFirewallModuleItem.SanitizeNetworkId(data.FwNetworkId);
                AccessPin = MsrFirewallModuleItem.SanitizePin(data.FwAccessPin);
                WirelessEnabled = data.FwWirelessEnabled;
                HideNetworkId = data.FwHideNetworkId;
                AuthEpoch = Math.Max(1, data.FwAuthEpoch);
                IsDedicated = data.FwIsDedicated;
                BoundContractId = data.FwIsDedicated ? Math.Max(0, data.FwBoundContractId) : 0;
            }
        }

        private void WriteFirewallConfig(RocketBinaryWriter writer)
        {
            writer.WriteString(MgmtNetworkId ?? MsrFirewallModuleItem.DefaultNetworkId);
            writer.WriteString(AccessPin ?? string.Empty);
            writer.WriteBoolean(WirelessEnabled);
            writer.WriteBoolean(HideNetworkId);
            writer.WriteInt32(AuthEpoch);
            writer.WriteBoolean(IsDedicated);
            writer.WriteInt32(BoundContractId);
        }

        private void ReadFirewallConfig(RocketBinaryReader reader)
        {
            MgmtNetworkId = MsrFirewallModuleItem.SanitizeNetworkId(reader.ReadString());
            AccessPin = MsrFirewallModuleItem.SanitizePin(reader.ReadString());
            WirelessEnabled = reader.ReadBoolean();
            HideNetworkId = reader.ReadBoolean();
            AuthEpoch = Math.Max(1, reader.ReadInt32());
            IsDedicated = reader.ReadBoolean();
            BoundContractId = IsDedicated ? Math.Max(0, reader.ReadInt32()) : 0;
            SyncInstalledModuleLeds(_isPowerLit, locateOverride: false);
            MsrRack12U.BumpHardwareRevision();
        }

        public override void SerializeOnJoin(RocketBinaryWriter writer)
        {
            base.SerializeOnJoin(writer);
            WriteFirewallConfig(writer);
        }

        public override void DeserializeOnJoin(RocketBinaryReader reader)
        {
            base.DeserializeOnJoin(reader);
            ReadFirewallConfig(reader);
        }

        public override void BuildUpdate(RocketBinaryWriter writer, ushort networkUpdateType)
        {
            base.BuildUpdate(writer, networkUpdateType);
            if (IsNetworkUpdateRequired(NetFlagFirewallConfig, networkUpdateType))
                WriteFirewallConfig(writer);
        }

        public override void ProcessUpdate(RocketBinaryReader reader, ushort networkUpdateType)
        {
            base.ProcessUpdate(reader, networkUpdateType);
            if (IsNetworkUpdateRequired(NetFlagFirewallConfig, networkUpdateType))
                ReadFirewallConfig(reader);
        }
    }
}
