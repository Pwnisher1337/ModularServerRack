using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Inventory;
using Assets.Scripts.Networking;
using Assets.Scripts.Networks;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Pipes;
using ModularServerRack.Simulation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ModularServerRack.UI
{
    internal enum MsrLaptopLinkMode
    {
        None = 0,
        DirectTap = 1,
        Wireless = 2
    }

    internal struct MsrSavedFirewallToken
    {
        public long FirewallRefId;
        public int AuthEpoch;
        public string NetworkId;
        public string Pin;
    }

    /// <summary>
    /// Custom Stationeers Motherboard for ItemMsrRackControlMotherboard.
    /// Works identically in both:
    ///   - Wired Desktop Computers (admin console strictly scoped to that Computer's Data Cable network), AND
    ///   - Vanilla Handheld Laptops (Direct Crash-Cart Tap + 35m Wireless Management + remembered Firewall PIN tokens).
    /// </summary>
    public class MsrRackControlMotherboard : Motherboard
    {
        private const float RefreshIntervalSeconds = 0.75f;
        private const int MaxPreviewRows = 4;
        private const float OperatorRangeMeters = 12f; // covers the vanilla 10 m Computer viewing zone
        private const float DirectTapRangeMeters = 5f;

        // Custom MotherboardCommand IDs (routed via Stationeers' native Motherboard.UseComputer multiplayer RPC!)
        private const int CmdApplyFirewallConfig    = 1001;
        private const int CmdRevokeFirewall         = 1002;
        private const int CmdSaveLaptopCredential   = 1003;
        private const int CmdClearLaptopCredentials = 1004;
        private const int CmdToggleRackPower        = 1005;
        private const int CmdSetUnitGroup           = 1006;
        private const int CmdSetRackGroup           = 1007;
        private const int CmdDefineGroup            = 1008;
        private const int CmdRenameGroup            = 1009;
        private const int CmdDeleteGroup            = 1010;
        private const int CmdAcceptContract         = 1011;
        private const int CmdCancelContract         = 1012;
        private const int CmdMigrateContract        = 1013;
        private const int CmdEvacuateGroup          = 1014;
        private const int CmdResolveChangeOrder     = 1015;
        private const int CmdSetAutoApprove         = 1016;
        private const int CmdRefreshOffers          = 1017;
        private const int CmdWithdrawToCards        = 1018;
        private const int CmdSelectResearch         = 1019;
        private const int CmdSetGroupRd             = 1020;
        private const int CmdCreativeSetResearch    = 1021;
        private const int CmdSetGroupOvercommit     = 1022;
        private const int CmdCancelResearch         = 1023;
        private const int CmdSetGroupPlacementPolicy = 1024;
        private const int CmdRebalanceGroup         = 1025;
        private const int CmdPayDebtFromCards       = 1026;
        private const int CmdSetGroupSanThin        = 1027;
        private const int CmdAutoCreateStarterGroup = 1028;
        private const int CmdSetOnboardingDismissed = 1029;
        private const int CmdSetVmHostPin           = 1030;
        private const int CmdPairSiteTunnel         = 1031;
        private const int CmdUnlinkSiteTunnel       = 1032;
        private const int CmdUpsertClusterVlan      = 1033;
        private const int CmdSetHostMaintenance     = 1034;
        private const int CmdSetClusterHaAndDrs     = 1035;
        private const int CmdCancelContractMigration = 1036;
        private const int CmdForceRecoverSplitQuorum = 1037;
        private const int CmdResolveContractRenewal  = 1038;
        private const int CmdUpgradeResearchFunding  = 1039;
        private const int CmdSetLabWanCap            = 1040;
        private const int CmdSetHostAffinity         = 1041;
        private const int CmdMigrateHostVms          = 1042;
        private const int CmdUnpinHostVms            = 1043;
        private const int CmdRenameSiteNetwork       = 1044;
        private const int CmdMergeBridgedNetworks    = 1045;
        private const ushort NetFlagMoboSimState    = 4096;

        internal static readonly HashSet<MsrRackControlMotherboard> ActiveMotherboards = new HashSet<MsrRackControlMotherboard>();

        private float _nextRefreshTime;
        private int _connectedRackCount;
        private int _lastMonitorFingerprint;
        private bool _hasRenderedMonitor;
        private bool _screenBuilt;

        // Persisted per-Laptop remembered Firewall credentials (keyed by Firewall ReferenceId)
        private readonly Dictionary<long, MsrSavedFirewallToken> _savedTokens = new Dictionary<long, MsrSavedFirewallToken>();

        // Persisted named empty Server Groups defined on this Console (populated groups also persist directly on each server!)
        private readonly List<string> _definedGroups = new List<string>();

        // Live Laptop connection state (transient; re-bound on Tap or Wireless Connect)
        internal MsrLaptopLinkMode ActiveLaptopMode { get; private set; }
        internal MsrRack12U DirectTapRack { get; private set; }
        internal MsrFirewallModuleItem WirelessFirewall { get; private set; }
        internal float LastWirelessDistance { get; private set; }
        internal bool IsWirelessOutOfRange { get; private set; }
        internal string LaptopLinkWarning { get; private set; } = string.Empty;

        public bool IsLaptopHost => ParentComputer is Laptop;
        public int SavedCredentialCount => _savedTokens.Count;

        // Live 3D monitor UI references
        private GameObject _monitorRoot;
        private TextMeshProUGUI _titleText;
        private TextMeshProUGUI _statusBadgeText;
        private Image _statusBadgeBg;

        private TextMeshProUGUI _kpiRacksVal;
        private TextMeshProUGUI _kpiRacksSub;
        private TextMeshProUGUI _kpiComputeVal;
        private TextMeshProUGUI _kpiComputeSub;
        private TextMeshProUGUI _kpiStorageVal;
        private TextMeshProUGUI _kpiStorageSub;
        private TextMeshProUGUI _kpiNetworkVal;
        private TextMeshProUGUI _kpiNetworkSub;

        private TextMeshProUGUI _listHeaderText;
        private RectTransform _rackListContainer;
        private TextMeshProUGUI _footerHintText;

        public override bool IsOperable => IsLaptopHost || _connectedRackCount > 0;

        public override string GetStationpediaCategoryKey() => MsrRack12U.StationpediaCategoryKey;
        public override string GetStationpediaCategory() => MsrRack12U.ResolveStationpediaCategory();

        public override void Awake()
        {
            base.Awake();
            if (!IsCursor)
                ActiveMotherboards.Add(this);
            EnsureMonitorScreenBuilt();
        }

        public override void OnFinishedLoad()
        {
            base.OnFinishedLoad();
            if (!IsCursor)
                ActiveMotherboards.Add(this);
        }

        internal void QueueNetworkSimSync()
        {
            if (NetworkManager.IsServer)
                NetworkUpdateFlags |= NetFlagMoboSimState;
        }

        // =====================================================================
        // LAPTOP BINDING, CREDENTIAL VERIFICATION & MULTIPLAYER RPCs
        // =====================================================================
        internal void BindDirectTap(MsrRack12U rack)
        {
            if (rack == null || rack.IsBeingDestroyed)
            {
                DisconnectLaptop();
                return;
            }
            ActiveLaptopMode = MsrLaptopLinkMode.DirectTap;
            DirectTapRack = rack;
            WirelessFirewall = null;
            IsWirelessOutOfRange = false;
            LaptopLinkWarning = string.Empty;
            RefreshMonitorNow(force: true);
        }

        internal void BindWireless(MsrFirewallModuleItem firewall)
        {
            if (firewall == null || firewall.IsBeingDestroyed)
            {
                DisconnectLaptop();
                return;
            }
            ActiveLaptopMode = MsrLaptopLinkMode.Wireless;
            WirelessFirewall = firewall;
            DirectTapRack = null;
            IsWirelessOutOfRange = false;
            LaptopLinkWarning = string.Empty;
            RefreshMonitorNow(force: true);
        }

        internal void DisconnectLaptop()
        {
            ActiveLaptopMode = MsrLaptopLinkMode.None;
            DirectTapRack = null;
            WirelessFirewall = null;
            LastWirelessDistance = 0f;
            IsWirelessOutOfRange = false;
            LaptopLinkWarning = string.Empty;
            RefreshMonitorNow(force: true);
        }

        internal Vector3 GetHostWorldPosition()
        {
            Thing host = ParentComputer?.AsThing();
            return host != null ? host.Position : Position;
        }

        /// <summary>
        /// Whether the local player may change anything through this console. A console left open in Resume mode keeps
        /// showing telemetry, but becomes view-only once the host is off, the player walks away from it, or a tapped
        /// rack is out of cable reach.
        /// </summary>
        internal bool CanControl(out string reason)
        {
            reason = string.Empty;
            string hostName = IsLaptopHost ? "Laptop" : "Computer";
            Thing host = ParentComputer?.AsThing();
            if (host == null || !host.OnOff || !host.Powered)
            {
                reason = $"{hostName} is off or unpowered";
                return false;
            }

            // A desktop's ShowComputerScreen already requires the player in its viewing zone; a Laptop's does not.
            if (IsLaptopHost || !ParentComputer.ShowComputerScreen)
            {
                Human player = InventoryManager.ParentHuman;
                if (player == null || Vector3.Distance(player.Position, host.Position) > OperatorRangeMeters)
                {
                    reason = $"Too far from the {hostName}";
                    return false;
                }
            }

            if (IsLaptopHost && ActiveLaptopMode == MsrLaptopLinkMode.DirectTap &&
                (DirectTapRack == null || Vector3.Distance(host.Position, DirectTapRack.Position) > DirectTapRangeMeters))
            {
                reason = $"Tapped rack is more than {DirectTapRangeMeters:F0} m away";
                return false;
            }
            return true;
        }

        /// <summary>
        /// Wired Desktop Computers are physically cabled admin consoles and always have full access.
        /// Laptops require PIN authentication whenever a Firewall Module with an Access PIN is present on the network.
        /// </summary>
        internal bool IsAuthorizedFor(MsrFirewallModuleItem firewall)
        {
            if (!IsLaptopHost) return true;
            if (firewall == null || firewall.IsBeingDestroyed || !firewall.HasPin) return true;

            if (_savedTokens.TryGetValue(firewall.ReferenceId, out MsrSavedFirewallToken tok))
                return firewall.VerifyCredential(tok.Pin, tok.AuthEpoch);

            return false;
        }

        internal bool IsAuthorizedTargetRack(MsrRack12U targetRack)
        {
            if (targetRack == null || targetRack.IsBeingDestroyed)
                return false;

            if (IsRackOnLocalComputerNetwork(targetRack))
                return true;

            long targetScope = MsrHypervisorEngine.GetNetworkScopeId(targetRack);
            if (targetScope == 0L)
                return false;

            MsrNetworkSnapshot localSnap = CaptureSnapshot();
            if (localSnap?.PrimaryFirewall == null || !localSnap.PrimaryFirewallRackOnline)
                return false;

            return MsrSiteTunnelService.IsScopeReachableViaUpTunnel(localSnap.PrimaryFirewall.ReferenceId, targetScope);
        }

        private bool IsRackOnLocalComputerNetwork(MsrRack12U targetRack)
        {
            if (targetRack == null || targetRack.IsBeingDestroyed)
                return false;

            if (!IsLaptopHost)
            {
                if (ParentComputer == null) return false;
                CableNetwork compNet = ParentComputer.DataCableNetwork;
                if (compNet != null && targetRack.DataCableNetwork != null)
                    return compNet == targetRack.DataCableNetwork;
                var list = ParentComputer.DeviceList();
                return list != null && list.Contains(targetRack);
            }

            if (ActiveLaptopMode == MsrLaptopLinkMode.DirectTap && DirectTapRack != null && !DirectTapRack.IsBeingDestroyed)
            {
                if (DirectTapRack == targetRack) return true;
                return DirectTapRack.DataCableNetwork != null && DirectTapRack.DataCableNetwork == targetRack.DataCableNetwork;
            }

            if (ActiveLaptopMode == MsrLaptopLinkMode.Wireless && WirelessFirewall != null &&
                WirelessFirewall.IsSeatedInOnlineRack(out MsrRack12U fwRack))
            {
                if (fwRack == targetRack) return true;
                return fwRack.DataCableNetwork != null && fwRack.DataCableNetwork == targetRack.DataCableNetwork;
            }

            return false;
        }

        private static MsrRack12U ResolveTargetRack(Thing target)
        {
            if (target == null || target.IsBeingDestroyed) return null;
            if (target is MsrRack12U r) return r;
            if (target is MsrRackUnit u && u.TryGetMountedRack(out MsrRack12U ur)) return ur;
            if (target is MsrComputeBladeItem blade && blade.ParentSlot?.Parent is MsrBladeChassis4U enc &&
                enc.TryGetMountedRack(out MsrRack12U br))
            {
                return br;
            }
            return null;
        }

        private static void FindUnitOrBladeRackByRefId(long hostRefId, out Thing unitOrBlade, out MsrRack12U ownerRack)
        {
            unitOrBlade = null;
            ownerRack = null;
            if (hostRefId == 0L) return;

            foreach (MsrRack12U r in MsrRack12U.ActiveRacks)
            {
                if (r == null || r.IsBeingDestroyed) continue;
                var structs = r.RailBoard?.Structures;
                if (structs == null) continue;
                for (int i = 0; i < structs.Count; i++)
                {
                    if (!(structs[i] is MsrRackUnit unit) || unit.IsBeingDestroyed) continue;
                    if (unit.ReferenceId == hostRefId)
                    {
                        unitOrBlade = unit;
                        ownerRack = r;
                        return;
                    }
                    if (unit is MsrBladeChassis4U enc)
                    {
                        for (int b = 0; b < MsrBladeChassis4U.BayCount; b++)
                        {
                            MsrComputeBladeItem blade = enc.GetBladeInBay(b);
                            if (blade != null && !blade.IsBeingDestroyed && blade.ReferenceId == hostRefId)
                            {
                                unitOrBlade = blade;
                                ownerRack = r;
                                return;
                            }
                        }
                    }
                }
            }
        }

        private static long ResolveContractScopeId(MsrActiveContract c)
        {
            if (c == null || c.AnchorRackRefId == 0L) return 0L;
            foreach (MsrRack12U r in MsrRack12U.ActiveRacks)
            {
                if (r != null && !r.IsBeingDestroyed && r.ReferenceId == c.AnchorRackRefId)
                    return MsrHypervisorEngine.GetNetworkScopeId(r);
            }
            return 0L;
        }

        private static int CountContractsOnSiteVlan(long scopeId, int vlanId)
        {
            int cleanVlan = vlanId <= 1 ? 1 : vlanId;
            int count = 0;
            var contracts = MsrHypervisorEngine.ActiveContracts;
            for (int i = 0; i < contracts.Count; i++)
            {
                MsrActiveContract c = contracts[i];
                if (c == null || c.Phase == MsrContractPhase.Completed || c.Phase == MsrContractPhase.Failed) continue;
                long cScope = ResolveContractScopeId(c);
                bool onSrc = (cScope == scopeId || (cScope == 0L && scopeId == 0L)) &&
                             (c.VlanId <= 1 ? 1 : c.VlanId) == cleanVlan;
                long dstScope = c.MigratingToScopeId != 0L ? c.MigratingToScopeId : cScope;
                bool onDst = c.Phase == MsrContractPhase.Migrating &&
                             dstScope == scopeId &&
                             (c.MigratingToVlanId <= 1 ? 1 : c.MigratingToVlanId) == cleanVlan;
                if (onSrc || onDst) count++;
            }
            return count;
        }

        internal bool TryAuthenticateLaptop(MsrFirewallModuleItem firewall, string enteredPin)
        {
            if (firewall == null || firewall.IsBeingDestroyed) return true;
            if (!firewall.HasPin) return true;
            if (!firewall.VerifyPin(enteredPin)) return false;

            string payload = $"{MsrFirewallModuleItem.SanitizeNetworkId(firewall.MgmtNetworkId)}|{enteredPin}";
            UseComputer(CmdSaveLaptopCredential, ReferenceId, firewall.ReferenceId, firewall.AuthEpoch, sendToAll: true, text: payload);
            return true;
        }

        internal void ClearSavedCredentials()
        {
            UseComputer(CmdClearLaptopCredentials, ReferenceId, 0L, 0, sendToAll: true, text: string.Empty);
        }

        internal void SendApplyFirewallConfig(
            MsrFirewallModuleItem firewall,
            string networkId,
            string accessPin,
            bool wirelessEnabled,
            bool hideNetworkId,
            bool bumpEpoch = false)
        {
            if (firewall == null || firewall.IsBeingDestroyed || !CanControl(out _)) return;
            string cleanId = MsrFirewallModuleItem.SanitizeNetworkId(networkId);
            string cleanPin = MsrFirewallModuleItem.SanitizePin(accessPin);
            int flags = (wirelessEnabled ? 1 : 0) | (hideNetworkId ? 2 : 0);
            int epoch = firewall.NextAuthEpoch(cleanId, cleanPin, bumpEpoch);
            UseComputer(CmdApplyFirewallConfig, ReferenceId, firewall.ReferenceId, flags, sendToAll: true, text: $"{epoch}|{cleanId}|{cleanPin}");
        }

        internal void SendRevokeAllLaptops(MsrFirewallModuleItem firewall, string optionalNewPin = null)
        {
            if (firewall == null || firewall.IsBeingDestroyed || !CanControl(out _)) return;
            bool replacePin = optionalNewPin != null;
            string newPin = replacePin ? MsrFirewallModuleItem.SanitizePin(optionalNewPin) : string.Empty;
            int epoch = firewall.NextAuthEpoch(firewall.MgmtNetworkId, replacePin ? newPin : firewall.AccessPin, forceRevoke: true);
            UseComputer(CmdRevokeFirewall, ReferenceId, firewall.ReferenceId, replacePin ? 1 : 0, sendToAll: true, text: $"{epoch}|{newPin}");
        }

        internal void SendToggleRackPower(MsrRack12U rack, int targetState)
        {
            if (rack == null || rack.IsBeingDestroyed || !CanControl(out _)) return;
            UseComputer(CmdToggleRackPower, ReferenceId, rack.ReferenceId, targetState != 0 ? 1 : 0, sendToAll: true, text: string.Empty);
        }

        internal void SendSetUnitGroup(Thing unitOrBlade, string groupName)
        {
            if (unitOrBlade == null || unitOrBlade.IsBeingDestroyed || !CanControl(out _)) return;
            bool allowed = unitOrBlade is IMsrGroupAssignable || unitOrBlade is MsrBladeChassis4U;
            if (!allowed) return;
            string clean = MsrServerGroups.SanitizeGroupName(groupName);
            UseComputer(CmdSetUnitGroup, ReferenceId, unitOrBlade.ReferenceId, 0, sendToAll: true, text: clean);
        }

        internal void SendSetRackGroup(MsrRack12U rack, string groupName)
        {
            if (rack == null || rack.IsBeingDestroyed || !CanControl(out _)) return;
            string clean = MsrServerGroups.SanitizeGroupName(groupName);
            UseComputer(CmdSetRackGroup, ReferenceId, rack.ReferenceId, 0, sendToAll: true, text: clean);
        }

        internal void SendDefineGroup(string groupName)
        {
            if (!CanControl(out _)) return;
            string clean = MsrServerGroups.SanitizeGroupName(groupName);
            if (string.IsNullOrEmpty(clean)) return;
            UseComputer(CmdDefineGroup, ReferenceId, 0L, 0, sendToAll: true, text: clean);
        }

        internal void SendRenameGroup(MsrRack12U anchorRack, string oldName, string newName)
        {
            if (!CanControl(out _)) return;
            string cleanOld = MsrServerGroups.SanitizeGroupName(oldName);
            string cleanNew = MsrServerGroups.SanitizeGroupName(newName);
            if (string.IsNullOrEmpty(cleanOld) || string.IsNullOrEmpty(cleanNew)) return;
            long anchorId = anchorRack != null && !anchorRack.IsBeingDestroyed ? anchorRack.ReferenceId : 0L;
            UseComputer(CmdRenameGroup, ReferenceId, anchorId, 0, sendToAll: true, text: $"{cleanOld}|{cleanNew}");
        }

        internal void SendDeleteGroup(MsrRack12U anchorRack, string groupName)
        {
            if (!CanControl(out _)) return;
            string clean = MsrServerGroups.SanitizeGroupName(groupName);
            if (string.IsNullOrEmpty(clean)) return;
            long anchorId = anchorRack != null && !anchorRack.IsBeingDestroyed ? anchorRack.ReferenceId : 0L;
            UseComputer(CmdDeleteGroup, ReferenceId, anchorId, 0, sendToAll: true, text: clean);
        }

        internal void SendAcceptContract(MsrRack12U anchorRack, int offerId, string groupName)
        {
            if (!CanControl(out _)) return;
            string clean = MsrServerGroups.SanitizeGroupName(groupName);
            if (offerId <= 0 || string.IsNullOrEmpty(clean)) return;
            long anchorId = anchorRack != null && !anchorRack.IsBeingDestroyed ? anchorRack.ReferenceId : 0L;
            UseComputer(CmdAcceptContract, ReferenceId, anchorId, offerId, sendToAll: true, text: clean);
        }

        internal void SendAcceptContract(
            MsrRack12U anchorRack,
            int offerId,
            string groupName,
            int vlanId,
            bool autoCreateIsolatedVlan,
            Dictionary<int, long> initialVmHosts,
            Dictionary<int, bool> initialVmPins)
        {
            if (!CanControl(out _)) return;
            string clean = MsrServerGroups.SanitizeGroupName(groupName);
            if (offerId <= 0 || string.IsNullOrEmpty(clean)) return;

            var sb = new System.Text.StringBuilder(96);
            sb.Append(clean);
            sb.Append('|');
            sb.Append((vlanId <= 1 ? 1 : vlanId).ToString(System.Globalization.CultureInfo.InvariantCulture));
            sb.Append('|');
            sb.Append(autoCreateIsolatedVlan ? '1' : '0');
            sb.Append('|');
            if (initialVmHosts != null && initialVmHosts.Count > 0)
            {
                bool first = true;
                foreach (var kv in initialVmHosts)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    bool pin = initialVmPins != null && initialVmPins.TryGetValue(kv.Key, out bool p) && p;
                    sb.Append(kv.Key.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    sb.Append(':');
                    sb.Append(kv.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    sb.Append(':');
                    sb.Append(pin ? '1' : '0');
                }
            }

            long anchorId = anchorRack != null && !anchorRack.IsBeingDestroyed ? anchorRack.ReferenceId : 0L;
            UseComputer(CmdAcceptContract, ReferenceId, anchorId, offerId, sendToAll: true, text: sb.ToString());
        }

        internal void SendCancelContract(int contractId, bool forceImmediate = false)
        {
            if (!CanControl(out _) || contractId <= 0) return;
            UseComputer(CmdCancelContract, ReferenceId, 0L, contractId, sendToAll: true, text: forceImmediate ? "FORCE" : string.Empty);
        }

        internal void SendMigrateContract(MsrRack12U anchorRack, int contractId, string destGroup)
        {
            if (!CanControl(out _) || contractId <= 0) return;
            string clean = MsrServerGroups.SanitizeGroupName(destGroup);
            if (string.IsNullOrEmpty(clean)) return;
            long anchorId = anchorRack != null && !anchorRack.IsBeingDestroyed ? anchorRack.ReferenceId : 0L;
            UseComputer(CmdMigrateContract, ReferenceId, anchorId, contractId, sendToAll: true, text: clean);
        }

        internal void SendMigrateContract(
            MsrRack12U srcAnchorRack,
            int contractId,
            long destScopeId,
            string destCluster,
            int destVlanId,
            bool autoCreateIsolatedVlan)
        {
            if (!CanControl(out _) || contractId <= 0) return;
            string clean = MsrServerGroups.SanitizeGroupName(destCluster);
            if (string.IsNullOrEmpty(clean)) return;
            long anchorId = srcAnchorRack != null && !srcAnchorRack.IsBeingDestroyed ? srcAnchorRack.ReferenceId : 0L;
            int cleanVlan = destVlanId <= 1 ? 1 : destVlanId;
            string payload = $"{destScopeId}|{clean}|{cleanVlan}|{(autoCreateIsolatedVlan ? 1 : 0)}";
            UseComputer(CmdMigrateContract, ReferenceId, anchorId, contractId, sendToAll: true, text: payload);
        }

        internal void SendCancelContractMigration(int contractId)
        {
            if (!CanControl(out _) || contractId <= 0) return;
            UseComputer(CmdCancelContractMigration, ReferenceId, 0L, contractId, sendToAll: true, text: string.Empty);
        }

        internal void SendPairSiteTunnel(
            MsrRack12U localAnchorRack, long remoteFwRefId, string enteredNetworkId, string enteredPin)
        {
            if (!CanControl(out _) || remoteFwRefId == 0L) return;
            long anchorId = localAnchorRack != null && !localAnchorRack.IsBeingDestroyed ? localAnchorRack.ReferenceId : 0L;
            string cleanNet = MsrFirewallModuleItem.SanitizeNetworkId(enteredNetworkId);
            string payload = $"{remoteFwRefId}|{cleanNet}|{enteredPin ?? string.Empty}";
            UseComputer(CmdPairSiteTunnel, ReferenceId, anchorId, 0, sendToAll: true, text: payload);
        }

        internal void SendUnlinkSiteTunnel(MsrRack12U localAnchorRack, long fwARefId, long fwBRefId)
        {
            if (!CanControl(out _) || fwARefId == 0L || fwBRefId == 0L) return;
            long anchorId = localAnchorRack != null && !localAnchorRack.IsBeingDestroyed ? localAnchorRack.ReferenceId : 0L;
            UseComputer(CmdUnlinkSiteTunnel, ReferenceId, anchorId, 0, sendToAll: true, text: $"{fwARefId}|{fwBRefId}");
        }

        internal void SendUpsertSiteVlan(
            MsrRack12U anchorRack,
            int vlanId,
            string vlanName,
            MsrVlanRoutingMode routing,
            MsrVlanTenancyMode tenancy,
            int wanQosPct)
        {
            if (!CanControl(out _)) return;
            int cleanVlan = MsrVlanConfig.ClampVlanId(vlanId);
            string cleanName = MsrVlanConfig.SanitizeVlanName(vlanName, cleanVlan == 1);
            int cleanQos = MsrVlanConfig.ClampWanQosPct(wanQosPct);
            long anchorId = anchorRack != null && !anchorRack.IsBeingDestroyed ? anchorRack.ReferenceId : 0L;
            string payload = $"SITE|{cleanName}|{(int)routing}|{(int)tenancy}|{cleanQos}";
            UseComputer(CmdUpsertClusterVlan, ReferenceId, anchorId, cleanVlan, sendToAll: true, text: payload);
        }

        internal void SendDeleteSiteVlan(MsrRack12U anchorRack, int vlanId)
        {
            if (!CanControl(out _) || vlanId <= 1) return;
            long anchorId = anchorRack != null && !anchorRack.IsBeingDestroyed ? anchorRack.ReferenceId : 0L;
            UseComputer(CmdUpsertClusterVlan, ReferenceId, anchorId, -vlanId, sendToAll: true, text: "SITE");
        }

        internal void SendRenameSiteNetwork(MsrRack12U anchorRack, string customName)
        {
            if (!CanControl(out _)) return;
            long anchorId = anchorRack != null && !anchorRack.IsBeingDestroyed ? anchorRack.ReferenceId : 0L;
            string clean = MsrSiteNetworkConfig.SanitizeSiteName(customName);
            UseComputer(CmdRenameSiteNetwork, ReferenceId, anchorId, 0, sendToAll: true, text: clean);
        }

        internal void SendMergeBridgedNetworks(MsrRack12U anchorRack, string chosenName, bool autoRenameCollidingClusters)
        {
            if (!CanControl(out _)) return;
            long anchorId = anchorRack != null && !anchorRack.IsBeingDestroyed ? anchorRack.ReferenceId : 0L;
            string clean = MsrSiteNetworkConfig.SanitizeSiteName(chosenName);
            UseComputer(CmdMergeBridgedNetworks, ReferenceId, anchorId, autoRenameCollidingClusters ? 1 : 0, sendToAll: true, text: clean);
        }

        internal void SendSetHostMaintenance(MsrRack12U anchorRack, long hostUnitRefId, bool enter)
        {
            if (!CanControl(out _) || hostUnitRefId == 0L) return;
            long anchorId = anchorRack != null && !anchorRack.IsBeingDestroyed ? anchorRack.ReferenceId : 0L;
            UseComputer(CmdSetHostMaintenance, ReferenceId, anchorId, enter ? 1 : 0, sendToAll: true,
                text: hostUnitRefId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        internal void SendSetHostAffinity(MsrRack12U anchorRack, long hostUnitRefId, MsrHostAffinityRole role)
        {
            if (!CanControl(out _) || hostUnitRefId == 0L) return;
            long anchorId = anchorRack != null && !anchorRack.IsBeingDestroyed ? anchorRack.ReferenceId : 0L;
            UseComputer(CmdSetHostAffinity, ReferenceId, anchorId, (int)role, sendToAll: true,
                text: hostUnitRefId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        internal void SendMigrateHostVms(
            MsrRack12U anchorRack,
            long sourceHostRefId,
            long targetHostRefId,
            bool includePinned,
            bool pinOnTarget)
        {
            if (!CanControl(out _) || sourceHostRefId == 0L) return;
            long anchorId = anchorRack != null && !anchorRack.IsBeingDestroyed ? anchorRack.ReferenceId : 0L;
            int flags = (includePinned ? 1 : 0) | (pinOnTarget ? 2 : 0);
            string payload = $"{sourceHostRefId.ToString(System.Globalization.CultureInfo.InvariantCulture)}|{targetHostRefId.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
            UseComputer(CmdMigrateHostVms, ReferenceId, anchorId, flags, sendToAll: true, text: payload);
        }

        internal void SendUnpinHostVms(MsrRack12U anchorRack, long hostUnitRefId)
        {
            if (!CanControl(out _) || hostUnitRefId == 0L) return;
            long anchorId = anchorRack != null && !anchorRack.IsBeingDestroyed ? anchorRack.ReferenceId : 0L;
            UseComputer(CmdUnpinHostVms, ReferenceId, anchorId, 0, sendToAll: true,
                text: hostUnitRefId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        internal void SendSetClusterHaAndDrs(
            MsrRack12U anchorRack, string clusterName, MsrClusterHaPolicy haPolicy, MsrClusterDrsMode drsMode)
        {
            if (!CanControl(out _)) return;
            string cleanCluster = MsrServerGroups.SanitizeGroupName(clusterName);
            if (string.IsNullOrEmpty(cleanCluster)) return;
            long anchorId = anchorRack != null && !anchorRack.IsBeingDestroyed ? anchorRack.ReferenceId : 0L;
            int packed = ((int)haPolicy & 0xF) | (((int)drsMode & 0xF) << 4);
            UseComputer(CmdSetClusterHaAndDrs, ReferenceId, anchorId, packed, sendToAll: true, text: cleanCluster);
        }

        internal void SendForceRecoverSplitQuorum(MsrRack12U anchorRack, string clusterName)
        {
            if (!CanControl(out _)) return;
            string cleanCluster = MsrServerGroups.SanitizeGroupName(clusterName);
            if (string.IsNullOrEmpty(cleanCluster)) return;
            long anchorId = anchorRack != null && !anchorRack.IsBeingDestroyed ? anchorRack.ReferenceId : 0L;
            UseComputer(CmdForceRecoverSplitQuorum, ReferenceId, anchorId, 0, sendToAll: true, text: cleanCluster);
        }

        internal void SendResolveContractRenewal(int contractId, bool renew)
        {
            if (!CanControl(out _) || contractId <= 0) return;
            UseComputer(CmdResolveContractRenewal, ReferenceId, 0L, contractId, sendToAll: true, text: renew ? "1" : "0");
        }

        internal void SendEvacuateGroup(MsrRack12U anchorRack, string srcGroup, string destGroup)
        {
            if (!CanControl(out _)) return;
            string cleanSrc = MsrServerGroups.SanitizeGroupName(srcGroup);
            string cleanDst = MsrServerGroups.SanitizeGroupName(destGroup);
            if (string.IsNullOrEmpty(cleanSrc) || string.IsNullOrEmpty(cleanDst)) return;
            long anchorId = anchorRack != null && !anchorRack.IsBeingDestroyed ? anchorRack.ReferenceId : 0L;
            UseComputer(CmdEvacuateGroup, ReferenceId, anchorId, 0, sendToAll: true, text: $"{cleanSrc}|{cleanDst}");
        }

        internal void SendResolveChangeOrder(MsrRack12U anchorRack, int contractId, int orderId, bool approve)
        {
            if (!CanControl(out _) || contractId <= 0) return;
            long anchorId = anchorRack != null && !anchorRack.IsBeingDestroyed ? anchorRack.ReferenceId : 0L;
            UseComputer(CmdResolveChangeOrder, ReferenceId, anchorId, contractId, sendToAll: true, text: $"{orderId}|{(approve ? "1" : "0")}");
        }

        internal void SendSetAutoApprove(int contractId, bool enabled)
        {
            if (!CanControl(out _) || contractId <= 0) return;
            UseComputer(CmdSetAutoApprove, ReferenceId, 0L, contractId, sendToAll: true, text: enabled ? "1" : "0");
        }

        internal void SendRefreshOffers()
        {
            if (!CanControl(out _)) return;
            int seed = UnityEngine.Random.Range(1, int.MaxValue);
            UseComputer(CmdRefreshOffers, ReferenceId, 0L, seed, sendToAll: true, text: string.Empty);
        }

        internal void SendWithdrawToCards(long amount, long[] cardRefIds)
        {
            if (!CanControl(out _) || amount <= 0L || cardRefIds == null || cardRefIds.Length == 0) return;
            int txId = UnityEngine.Random.Range(1, int.MaxValue);
            var sb = new System.Text.StringBuilder(cardRefIds.Length * 12 + 16);
            sb.Append(amount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            sb.Append('|');
            for (int i = 0; i < cardRefIds.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(cardRefIds[i].ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            UseComputer(CmdWithdrawToCards, ReferenceId, 0L, txId, sendToAll: true, text: sb.ToString());
        }

        internal void SendPayDebtFromCards(long[] cardRefIds)
        {
            if (!CanControl(out _) || cardRefIds == null || cardRefIds.Length == 0) return;
            int txId = UnityEngine.Random.Range(1, int.MaxValue);
            var sb = new System.Text.StringBuilder(cardRefIds.Length * 12);
            for (int i = 0; i < cardRefIds.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(cardRefIds[i].ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            UseComputer(CmdPayDebtFromCards, ReferenceId, 0L, txId, sendToAll: true, text: sb.ToString());
        }

        internal void SendSelectResearch(
            MsrResearchNodeId nodeId,
            MsrResearchFundingTier fundingTier = MsrResearchFundingTier.Standard,
            bool pauseOnly = false)
        {
            if (!CanControl(out _)) return;
            string payload = pauseOnly
                ? "pause"
                : ((int)fundingTier).ToString(System.Globalization.CultureInfo.InvariantCulture);
            UseComputer(CmdSelectResearch, ReferenceId, 0L, (int)nodeId, sendToAll: true, text: payload);
        }

        internal void SendUpgradeResearchFunding(MsrResearchNodeId nodeId, MsrResearchFundingTier newTier)
        {
            if (!CanControl(out _)) return;
            UseComputer(CmdUpgradeResearchFunding, ReferenceId, 0L, (int)nodeId, sendToAll: true,
                text: ((int)newTier).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        internal void SendSetLabWanCap(int pct)
        {
            if (!CanControl(out _)) return;
            UseComputer(CmdSetLabWanCap, ReferenceId, 0L, pct, sendToAll: true, text: string.Empty);
        }

        internal void SendCancelResearch(MsrResearchNodeId nodeId)
        {
            if (!CanControl(out _)) return;
            UseComputer(CmdCancelResearch, ReferenceId, 0L, (int)nodeId, sendToAll: true, text: string.Empty);
        }

        internal void SendSetGroupRd(MsrRack12U anchorRack, string groupName, bool enabled)
        {
            if (!CanControl(out _)) return;
            string clean = MsrServerGroups.SanitizeGroupName(groupName);
            if (string.IsNullOrEmpty(clean)) return;
            long anchorId = anchorRack != null && !anchorRack.IsBeingDestroyed ? anchorRack.ReferenceId : 0L;
            UseComputer(CmdSetGroupRd, ReferenceId, anchorId, enabled ? 1 : 0, sendToAll: true, text: clean);
        }

        internal void SendSetGroupOvercommit(MsrRack12U anchorRack, string groupName, int ratio)
        {
            if (!CanControl(out _)) return;
            string clean = MsrServerGroups.SanitizeGroupName(groupName);
            if (string.IsNullOrEmpty(clean)) return;
            long anchorId = anchorRack != null && !anchorRack.IsBeingDestroyed ? anchorRack.ReferenceId : 0L;
            UseComputer(CmdSetGroupOvercommit, ReferenceId, anchorId, ratio, sendToAll: true, text: clean);
        }

        internal void SendSetGroupPlacementPolicy(MsrRack12U anchorRack, string groupName, MsrPlacementPolicy policy)
        {
            if (!CanControl(out _)) return;
            string clean = MsrServerGroups.SanitizeGroupName(groupName);
            if (string.IsNullOrEmpty(clean)) return;
            long anchorId = anchorRack != null && !anchorRack.IsBeingDestroyed ? anchorRack.ReferenceId : 0L;
            UseComputer(CmdSetGroupPlacementPolicy, ReferenceId, anchorId, (int)policy, sendToAll: true, text: clean);
        }

        internal void SendRebalanceGroup(MsrRack12U anchorRack, string groupName)
        {
            if (!CanControl(out _)) return;
            string clean = MsrServerGroups.SanitizeGroupName(groupName);
            if (string.IsNullOrEmpty(clean)) return;
            long anchorId = anchorRack != null && !anchorRack.IsBeingDestroyed ? anchorRack.ReferenceId : 0L;
            UseComputer(CmdRebalanceGroup, ReferenceId, anchorId, 0, sendToAll: true, text: clean);
        }

        internal void SendSetGroupSanThin(MsrRack12U anchorRack, string groupName, float thinRatio)
        {
            if (!CanControl(out _)) return;
            string clean = MsrServerGroups.SanitizeGroupName(groupName);
            if (string.IsNullOrEmpty(clean)) return;
            long anchorId = anchorRack != null && !anchorRack.IsBeingDestroyed ? anchorRack.ReferenceId : 0L;
            int ratioX10 = Mathf.RoundToInt(MsrHypervisorEngine.NormalizeSanThinRatio(thinRatio) * 10f);
            UseComputer(CmdSetGroupSanThin, ReferenceId, anchorId, ratioX10, sendToAll: true, text: clean);
        }

        internal void SendCreativeSetResearch(bool unlockAll)
        {
            if (!CanControl(out _) || !WorldManager.IsCreative()) return;
            UseComputer(CmdCreativeSetResearch, ReferenceId, 0L, unlockAll ? 1 : 0, sendToAll: true, text: string.Empty);
        }

        internal void SendAutoCreateStarterGroup(MsrRack12U anchorRack, string preferredGroupName = "msr-01")
        {
            if (!CanControl(out _)) return;
            string clean = MsrServerGroups.SanitizeGroupName(preferredGroupName);
            if (string.IsNullOrEmpty(clean)) clean = "msr-01";
            long anchorId = anchorRack != null && !anchorRack.IsBeingDestroyed ? anchorRack.ReferenceId : 0L;
            UseComputer(CmdAutoCreateStarterGroup, ReferenceId, anchorId, 0, sendToAll: true, text: clean);
        }

        internal void SendSetOnboardingDismissed(bool dismissed)
        {
            if (!CanControl(out _)) return;
            UseComputer(CmdSetOnboardingDismissed, ReferenceId, 0L, dismissed ? 1 : 0, sendToAll: true, text: string.Empty);
        }

        internal void SendSetVmHostPin(int contractId, int vmId, long targetHostRefId, bool pinned)
        {
            if (contractId <= 0 || vmId <= 0 || !CanControl(out _)) return;
            string payload = $"{vmId}|{targetHostRefId}|{(pinned ? 1 : 0)}";
            UseComputer(CmdSetVmHostPin, ReferenceId, 0L, contractId, sendToAll: true, text: payload);
        }

        /// <summary>
        /// Renames any Rack or mounted Server directly from the Datacenter Console (matches vanilla Labeller:
        /// empty string resets to default display name; syncs in both Singleplayer and Multiplayer AND updates
        /// the physical 3D MsrLabellerNameplate on the rack/server in-world!).
        /// </summary>
        internal void SendRenameThing(Thing target, string rawName)
        {
            if (target == null || target.IsBeingDestroyed || !CanControl(out _)) return;

            string cleaned = (rawName ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (cleaned.Length > 32)
                cleaned = cleaned.Substring(0, 32).Trim();

            if (string.IsNullOrEmpty(cleaned))
            {
                if (target.SourcePrefab != null && !string.IsNullOrEmpty(target.SourcePrefab.DisplayName))
                    cleaned = target.SourcePrefab.DisplayName;
                else if (MsrPrefabNames.DisplayNames.TryGetValue(target.PrefabName ?? "", out string defName))
                    cleaned = defName;
                else
                    cleaned = target.PrefabName ?? string.Empty;
            }

            if (string.IsNullOrEmpty(cleaned)) return;

            if (GameManager.RunSimulation)
                Thing.RenameThing(target.ReferenceId, cleaned);
            else
                NetworkClient.RenameThing(target.ReferenceId, cleaned);

            RefreshMonitorNow(force: true);
        }

        public override void MotherboardCommand(int command, Thing reference, int referenceInt, string text)
        {
            switch (command)
            {
                case CmdApplyFirewallConfig:
                    if (reference is MsrFirewallModuleItem fwCfg)
                    {
                        MsrRack12U fwRack = fwCfg.GetParentRack();
                        if (fwRack != null && !IsAuthorizedTargetRack(fwRack)) return;
                        SplitTwo(text, out string epochText, out string config);
                        SplitTwo(config, out string netId, out string pin);
                        if (!int.TryParse(epochText, out int epoch)) return;
                        bool wireless = (referenceInt & 1) != 0;
                        bool hidden = (referenceInt & 2) != 0;
                        fwCfg.ApplyConfig(netId, pin, wireless, hidden, epoch);
                        RefreshMonitorNow(force: true);
                    }
                    return;

                case CmdRevokeFirewall:
                    if (reference is MsrFirewallModuleItem fwRev)
                    {
                        MsrRack12U fwRack = fwRev.GetParentRack();
                        if (fwRack != null && !IsAuthorizedTargetRack(fwRack)) return;
                        SplitTwo(text, out string epochText, out string newPin);
                        if (!int.TryParse(epochText, out int epoch)) return;
                        string pinToUse = referenceInt == 1 ? newPin : fwRev.AccessPin;
                        fwRev.ApplyConfig(fwRev.MgmtNetworkId, pinToUse, fwRev.WirelessEnabled, fwRev.HideNetworkId, epoch);
                        RefreshMonitorNow(force: true);
                    }
                    return;

                case CmdSaveLaptopCredential:
                    if (reference != null)
                    {
                        SplitTwo(text, out string netId, out string pin);
                        _savedTokens[reference.ReferenceId] = new MsrSavedFirewallToken
                        {
                            FirewallRefId = reference.ReferenceId,
                            AuthEpoch = Math.Max(1, referenceInt),
                            NetworkId = netId,
                            Pin = pin
                        };
                        RefreshMonitorNow(force: true);
                    }
                    return;

                case CmdClearLaptopCredentials:
                    _savedTokens.Clear();
                    RefreshMonitorNow(force: true);
                    return;

                case CmdToggleRackPower:
                    if (reference is MsrRack12U rack && !rack.IsBeingDestroyed && rack.InteractOnOff != null)
                    {
                        if (!IsAuthorizedTargetRack(rack)) return;
                        if (GameManager.RunSimulation)
                            OnServer.Interact(rack.InteractOnOff, referenceInt != 0 ? 1 : 0, false);
                    }
                    return;

                case CmdSetUnitGroup:
                    if (reference != null && !reference.IsBeingDestroyed)
                    {
                        MsrRack12U unitRack = ResolveTargetRack(reference);
                        if (unitRack != null && !IsAuthorizedTargetRack(unitRack)) return;
                        string clean = MsrServerGroups.SanitizeGroupName(text);
                        if (reference is IMsrGroupAssignable assignable)
                        {
                            assignable.SetHostGroupName(clean);
                            if (!string.IsNullOrEmpty(clean)) AddDefinedGroupLocal(clean);
                            RefreshMonitorNow(force: true);
                        }
                        else if (reference is MsrBladeChassis4U enc)
                        {
                            enc.SetAllBladesGroupName(clean);
                            if (!string.IsNullOrEmpty(clean)) AddDefinedGroupLocal(clean);
                            RefreshMonitorNow(force: true);
                        }
                    }
                    return;

                case CmdSetRackGroup:
                    if (reference is MsrRack12U grpRack && !grpRack.IsBeingDestroyed && grpRack.RailBoard?.Structures != null)
                    {
                        if (!IsAuthorizedTargetRack(grpRack)) return;
                        string clean = MsrServerGroups.SanitizeGroupName(text);
                        var list = grpRack.RailBoard.Structures;
                        for (int i = 0; i < list.Count; i++)
                        {
                            if (!(list[i] is MsrRackUnit u) || u.IsBeingDestroyed) continue;
                            if (u is IMsrGroupAssignable ga)
                                ga.SetHostGroupName(clean);
                            else if (u is MsrBladeChassis4U enc)
                                enc.SetAllBladesGroupName(clean);
                        }
                        if (!string.IsNullOrEmpty(clean)) AddDefinedGroupLocal(clean);
                        RefreshMonitorNow(force: true);
                    }
                    return;

                case CmdDefineGroup:
                    AddDefinedGroupLocal(MsrServerGroups.SanitizeGroupName(text));
                    RefreshMonitorNow(force: true);
                    return;

                case CmdRenameGroup:
                {
                    if (reference is MsrRack12U renAnchor && !IsAuthorizedTargetRack(renAnchor)) return;
                    SplitTwo(text, out string oldRaw, out string newRaw);
                    string oldClean = MsrServerGroups.SanitizeGroupName(oldRaw);
                    string newClean = MsrServerGroups.SanitizeGroupName(newRaw);
                    if (!string.IsNullOrEmpty(oldClean) && !string.IsNullOrEmpty(newClean))
                    {
                        RemoveDefinedGroupLocal(oldClean);
                        AddDefinedGroupLocal(newClean);
                        ResolveScopeAndRackIds(reference as MsrRack12U, out long scopeId, out HashSet<long> netRackIds);
                        ApplyGroupRenameOnNetwork(reference as MsrRack12U, oldClean, newClean);
                        if (GameManager.RunSimulation)
                        {
                            MsrHypervisorEngine.OnGroupRenamed(scopeId, netRackIds, oldClean, newClean);
                            MsrHypervisorEngine.RequestImmediateNetworkSync();
                        }
                        RefreshMonitorNow(force: true);
                    }
                    return;
                }

                case CmdDeleteGroup:
                {
                    if (reference is MsrRack12U delAnchor && !IsAuthorizedTargetRack(delAnchor)) return;
                    string delClean = MsrServerGroups.SanitizeGroupName(text);
                    if (!string.IsNullOrEmpty(delClean))
                    {
                        RemoveDefinedGroupLocal(delClean);
                        ResolveScopeAndRackIds(reference as MsrRack12U, out long scopeId, out _);
                        ApplyGroupRenameOnNetwork(reference as MsrRack12U, delClean, string.Empty);
                        if (GameManager.RunSimulation)
                        {
                            MsrResearchEngine.OnGroupDeleted(scopeId, delClean);
                            MsrHypervisorEngine.OnGroupDeleted(scopeId, delClean);
                            MsrHypervisorEngine.RequestImmediateNetworkSync();
                        }
                        RefreshMonitorNow(force: true);
                    }
                    return;
                }

                case CmdAcceptContract:
                {
                    if (GameManager.RunSimulation)
                    {
                        if (reference is MsrRack12U anchor && !IsAuthorizedTargetRack(anchor)) return;
                        MsrNetworkSnapshot snap = CaptureSnapshotForCommand(reference as MsrRack12U);
                        if (!string.IsNullOrEmpty(text) && text.IndexOf('|') >= 0)
                        {
                            string[] parts = text.Split('|');
                            string cluster = parts.Length > 0 ? MsrServerGroups.SanitizeGroupName(parts[0]) : string.Empty;
                            int vlanId = parts.Length > 1 && int.TryParse(parts[1], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int pv) ? pv : 1;
                            bool autoIso = parts.Length > 2 && parts[2] == "1";
                            Dictionary<int, long> initHosts = null;
                            Dictionary<int, bool> initPins = null;
                            if (parts.Length > 3 && !string.IsNullOrEmpty(parts[3]))
                            {
                                string[] assigns = parts[3].Split(',');
                                for (int i = 0; i < assigns.Length; i++)
                                {
                                    string[] sub = assigns[i].Split(':');
                                    if (sub.Length >= 2 &&
                                        int.TryParse(sub[0], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int vmIdx) &&
                                        long.TryParse(sub[1], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long hId))
                                    {
                                        if (initHosts == null) initHosts = new Dictionary<int, long>();
                                        if (initPins == null) initPins = new Dictionary<int, bool>();
                                        initHosts[vmIdx] = hId;
                                        initPins[vmIdx] = sub.Length >= 3 && sub[2] == "1";
                                    }
                                }
                            }
                            MsrHypervisorEngine.AcceptOffer(snap, referenceInt, cluster, vlanId, autoIso, initHosts, initPins, out _);
                        }
                        else
                        {
                            MsrHypervisorEngine.AcceptOffer(snap, referenceInt, text, out _);
                        }
                        MsrHypervisorEngine.RequestImmediateNetworkSync();
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdCancelContract:
                {
                    if (GameManager.RunSimulation)
                    {
                        bool force = string.Equals(text, "FORCE", StringComparison.OrdinalIgnoreCase);
                        MsrHypervisorEngine.CancelContract(referenceInt, out _, forceImmediate: force);
                        MsrHypervisorEngine.RequestImmediateNetworkSync();
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdMigrateContract:
                {
                    if (GameManager.RunSimulation)
                    {
                        if (reference is MsrRack12U anchor && !IsAuthorizedTargetRack(anchor)) return;
                        MsrNetworkSnapshot srcSnap = CaptureSnapshotForCommand(reference as MsrRack12U);
                        if (!string.IsNullOrEmpty(text) && text.IndexOf('|') >= 0)
                        {
                            string[] parts = text.Split('|');
                            long dstScopeId = parts.Length > 0 && long.TryParse(parts[0], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long ps) ? ps : 0L;
                            string dstCluster = parts.Length > 1 ? MsrServerGroups.SanitizeGroupName(parts[1]) : string.Empty;
                            int dstVlan = parts.Length > 2 && int.TryParse(parts[2], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int pv) ? pv : 1;
                            bool autoIso = parts.Length > 3 && parts[3] == "1";
                            MsrNetworkSnapshot dstSnap = (dstScopeId == 0L || dstScopeId == srcSnap.ScopeId)
                                ? srcSnap
                                : MsrSiteTunnelService.CaptureSnapshotForScope(dstScopeId);
                            MsrHypervisorEngine.StartContractMigration(srcSnap, dstSnap, referenceInt, dstCluster, dstVlan, autoIso, out _);
                        }
                        else
                        {
                            MsrHypervisorEngine.StartContractMigration(srcSnap, referenceInt, text, out _);
                        }
                        MsrHypervisorEngine.RequestImmediateNetworkSync();
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdEvacuateGroup:
                {
                    if (GameManager.RunSimulation)
                    {
                        if (reference is MsrRack12U anchor && !IsAuthorizedTargetRack(anchor)) return;
                        SplitTwo(text, out string srcGrp, out string dstGrp);
                        MsrNetworkSnapshot snap = CaptureSnapshotForCommand(reference as MsrRack12U);
                        MsrHypervisorEngine.EvacuateGroup(snap, srcGrp, dstGrp, out _);
                        MsrHypervisorEngine.RequestImmediateNetworkSync();
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdResolveChangeOrder:
                {
                    if (GameManager.RunSimulation)
                    {
                        SplitTwo(text, out string ordStr, out string flagStr);
                        int.TryParse(ordStr, out int ordId);
                        bool approve = flagStr == "1";
                        MsrNetworkSnapshot snap = CaptureSnapshotForCommand(reference as MsrRack12U);
                        MsrHypervisorEngine.ResolveChangeOrder(snap, referenceInt, ordId, approve, out _);
                        MsrHypervisorEngine.RequestImmediateNetworkSync();
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdSetAutoApprove:
                {
                    if (GameManager.RunSimulation)
                    {
                        MsrHypervisorEngine.SetAutoApprove(referenceInt, text == "1");
                        MsrHypervisorEngine.RequestImmediateNetworkSync();
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdRefreshOffers:
                {
                    if (GameManager.RunSimulation)
                    {
                        MsrHypervisorEngine.RefreshOffersWithSeed(referenceInt);
                        MsrHypervisorEngine.RequestImmediateNetworkSync();
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdWithdrawToCards:
                {
                    if (GameManager.RunSimulation)
                    {
                        SplitTwo(text, out string amtStr, out string idsStr);
                        if (long.TryParse(amtStr, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long amount) &&
                            amount > 0L && !string.IsNullOrEmpty(idsStr))
                        {
                            string[] parts = idsStr.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                            var ids = new List<long>(parts.Length);
                            for (int i = 0; i < parts.Length; i++)
                            {
                                if (long.TryParse(parts[i], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long cid))
                                    ids.Add(cid);
                            }
                            if (ids.Count > 0)
                            {
                                MsrHypervisorEngine.ExecuteCardPayout(referenceInt, amount, ids.ToArray(), out _, out _, out _);
                                MsrHypervisorEngine.RequestImmediateNetworkSync();
                            }
                        }
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdPayDebtFromCards:
                {
                    if (GameManager.RunSimulation && !string.IsNullOrEmpty(text))
                    {
                        string[] parts = text.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                        var ids = new List<long>(parts.Length);
                        for (int i = 0; i < parts.Length; i++)
                        {
                            if (long.TryParse(parts[i], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long cid))
                                ids.Add(cid);
                        }
                        if (ids.Count > 0)
                        {
                            MsrHypervisorEngine.ExecuteCardDebtPayment(referenceInt, ids.ToArray(), out _, out _, out _);
                            MsrHypervisorEngine.RequestImmediateNetworkSync();
                        }
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdSelectResearch:
                {
                    if (GameManager.RunSimulation)
                    {
                        var nodeId = (MsrResearchNodeId)referenceInt;
                        if (string.Equals(text, "pause", StringComparison.OrdinalIgnoreCase))
                        {
                            MsrResearchEngine.PauseActiveNode(nodeId, out _);
                        }
                        else
                        {
                            int tInt = int.TryParse(text, System.Globalization.NumberStyles.Integer,
                                System.Globalization.CultureInfo.InvariantCulture, out int parsedTier)
                                ? parsedTier
                                : (int)MsrResearchFundingTier.Standard;
                            var tier = (MsrResearchFundingTier)Mathf.Clamp(tInt, 0, 2);
                            MsrResearchEngine.SelectActiveNode(nodeId, tier, out _);
                        }
                        MsrHypervisorEngine.RequestImmediateNetworkSync();
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdUpgradeResearchFunding:
                {
                    if (GameManager.RunSimulation)
                    {
                        var nodeId = (MsrResearchNodeId)referenceInt;
                        int tInt = int.TryParse(text, System.Globalization.NumberStyles.Integer,
                            System.Globalization.CultureInfo.InvariantCulture, out int parsedTier)
                            ? parsedTier
                            : (int)MsrResearchFundingTier.Funded;
                        var newTier = (MsrResearchFundingTier)Mathf.Clamp(tInt, 0, 2);
                        MsrResearchEngine.UpgradeNodeFunding(nodeId, newTier, out _);
                        MsrHypervisorEngine.RequestImmediateNetworkSync();
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdSetLabWanCap:
                {
                    if (GameManager.RunSimulation)
                    {
                        MsrResearchEngine.SetLabWanCapPercent(referenceInt);
                        MsrHypervisorEngine.RequestImmediateNetworkSync();
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdCancelResearch:
                {
                    if (GameManager.RunSimulation)
                    {
                        var nodeId = (MsrResearchNodeId)referenceInt;
                        MsrResearchEngine.CancelResearchNode(nodeId, out _);
                        MsrHypervisorEngine.RequestImmediateNetworkSync();
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdSetGroupRd:
                {
                    if (GameManager.RunSimulation)
                    {
                        if (reference is MsrRack12U anchor && !IsAuthorizedTargetRack(anchor)) return;
                        ResolveScopeAndRackIds(reference as MsrRack12U, out long scopeId, out _);
                        MsrClusterRole role = referenceInt != 0 ? MsrClusterRole.ResearchLab : MsrClusterRole.Production;
                        MsrHypervisorEngine.SetClusterRole(scopeId, text, role, out _);
                        MsrHypervisorEngine.RequestImmediateNetworkSync();
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdSetGroupOvercommit:
                {
                    if (GameManager.RunSimulation)
                    {
                        if (reference is MsrRack12U anchor && !IsAuthorizedTargetRack(anchor)) return;
                        ResolveScopeAndRackIds(reference as MsrRack12U, out long scopeId, out _);
                        MsrHypervisorEngine.SetGroupOvercommitRatio(scopeId, text, referenceInt);
                        MsrHypervisorEngine.RequestImmediateNetworkSync();
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdSetGroupPlacementPolicy:
                {
                    if (GameManager.RunSimulation)
                    {
                        if (reference is MsrRack12U anchor && !IsAuthorizedTargetRack(anchor)) return;
                        ResolveScopeAndRackIds(reference as MsrRack12U, out long scopeId, out _);
                        MsrHypervisorEngine.SetGroupPlacementPolicy(scopeId, text, MsrHypervisorEngine.NormalizePlacementPolicy(referenceInt));
                        MsrHypervisorEngine.RequestImmediateNetworkSync();
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdRebalanceGroup:
                {
                    if (GameManager.RunSimulation)
                    {
                        if (reference is MsrRack12U anchor && !IsAuthorizedTargetRack(anchor)) return;
                        ResolveScopeAndRackIds(reference as MsrRack12U, out long scopeId, out HashSet<long> rackIds);
                        MsrHypervisorEngine.RebalanceGroup(scopeId, rackIds, text);
                        MsrHypervisorEngine.RequestImmediateNetworkSync();
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdSetGroupSanThin:
                {
                    if (GameManager.RunSimulation)
                    {
                        if (reference is MsrRack12U anchor && !IsAuthorizedTargetRack(anchor)) return;
                        ResolveScopeAndRackIds(reference as MsrRack12U, out long scopeId, out _);
                        MsrHypervisorEngine.SetGroupSanThinRatio(scopeId, text, referenceInt * 0.1f);
                        MsrHypervisorEngine.RequestImmediateNetworkSync();
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdCreativeSetResearch:
                {
                    if (GameManager.RunSimulation)
                    {
                        MsrResearchEngine.SetCreativeUnlockAll(referenceInt != 0);
                        MsrHypervisorEngine.RequestImmediateNetworkSync();
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdAutoCreateStarterGroup:
                {
                    if (reference is MsrRack12U starterAnchor && !IsAuthorizedTargetRack(starterAnchor)) return;
                    MsrNetworkSnapshot snap = CaptureSnapshotForCommand(reference as MsrRack12U);
                    string targetGroup = snap.Groups.Count == 1
                        ? snap.Groups[0].GroupName
                        : MsrServerGroups.SanitizeGroupName(text);
                    if (string.IsNullOrEmpty(targetGroup))
                        targetGroup = MsrServerGroups.SuggestNextClusterName(snap);

                    var blades = new List<IMsrComputeHost>(8);
                    for (int r = 0; r < snap.Racks.Count; r++)
                    {
                        MsrRack12U rackRef = snap.Racks[r].RackRef;
                        if (rackRef == null || rackRef.IsBeingDestroyed) continue;
                        var structs = rackRef.RailBoard?.Structures;
                        if (structs == null) continue;
                        for (int u = 0; u < structs.Count; u++)
                        {
                            if (!(structs[u] is MsrRackUnit unit) || unit.IsBeingDestroyed) continue;
                            if (unit is IMsrGroupAssignable ga && string.IsNullOrWhiteSpace(ga.HostGroupName))
                            {
                                ga.SetHostGroupName(targetGroup);
                            }
                            else if (unit is MsrBladeChassis4U enc)
                            {
                                blades.Clear();
                                enc.CollectComputeHosts(blades);
                                for (int b = 0; b < blades.Count; b++)
                                {
                                    if (string.IsNullOrWhiteSpace(blades[b].HostGroupName))
                                        blades[b].SetHostGroupName(targetGroup);
                                }
                            }
                        }
                    }

                    AddDefinedGroupLocal(targetGroup);
                    RefreshMonitorNow(force: true);
                    if (GameManager.RunSimulation)
                        MsrHypervisorEngine.RequestImmediateNetworkSync();
                    return;
                }

                case CmdSetOnboardingDismissed:
                {
                    MsrHypervisorContext.OnboardingDismissed = referenceInt != 0;
                    MsrHypervisorContext.StateRevision++;
                    if (GameManager.RunSimulation)
                        MsrHypervisorEngine.RequestImmediateNetworkSync();
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdSetVmHostPin:
                {
                    if (GameManager.RunSimulation && !string.IsNullOrEmpty(text))
                    {
                        string[] parts = text.Split('|');
                        if (parts.Length >= 3 &&
                            int.TryParse(parts[0], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int vmId) &&
                            long.TryParse(parts[1], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long targetHostId) &&
                            int.TryParse(parts[2], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int pinFlag))
                        {
                            MsrHypervisorEngine.SetVmHostPin(referenceInt, vmId, targetHostId, pinFlag != 0, out _);
                            RefreshMonitorNow(force: true);
                        }
                    }
                    return;
                }

                case CmdPairSiteTunnel:
                {
                    if (GameManager.RunSimulation && !string.IsNullOrEmpty(text))
                    {
                        MsrRack12U localAnchor = reference as MsrRack12U;
                        if (localAnchor != null && !IsRackOnLocalComputerNetwork(localAnchor)) return;
                        string[] parts = text.Split(new[] { '|' }, 3);
                        if (parts.Length >= 3 &&
                            long.TryParse(parts[0], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long remoteFwRefId))
                        {
                            MsrNetworkSnapshot localSnap = CaptureSnapshotForCommand(localAnchor);
                            MsrFirewallModuleItem remoteFw = MsrSiteTunnelService.FindActiveFirewall(remoteFwRefId);
                            MsrRack12U remoteRack = remoteFw != null ? remoteFw.GetParentRack() : null;
                            bool remoteOnline = remoteFw != null && remoteFw.IsSeatedInOnlineRack(out _);
                            float remoteWan = 0f;
                            if (remoteRack != null)
                            {
                                MsrNetworkSnapshot remoteSnap = remoteRack.DataCableNetwork != null
                                    ? MsrNetworkSnapshot.CaptureFromCableNetwork(remoteRack.DataCableNetwork, remoteFw.MgmtNetworkId)
                                    : MsrNetworkSnapshot.CaptureSingleRack(remoteRack);
                                remoteWan = remoteSnap.TotalWanBandwidthGbps;
                            }
                            if (MsrSiteTunnelService.TryPairTunnel(
                                localSnap.PrimaryFirewall, localSnap.PrimaryFirewallRackOnline, localSnap.TotalWanBandwidthGbps,
                                remoteFw, remoteOnline, remoteWan, parts[1], parts[2], out _))
                            {
                                MsrHypervisorEngine.RequestImmediateNetworkSync();
                            }
                        }
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdUnlinkSiteTunnel:
                {
                    if (GameManager.RunSimulation && !string.IsNullOrEmpty(text))
                    {
                        if (reference is MsrRack12U anchor && !IsAuthorizedTargetRack(anchor)) return;
                        SplitTwo(text, out string fwAStr, out string fwBStr);
                        if (long.TryParse(fwAStr, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long fwA) &&
                            long.TryParse(fwBStr, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long fwB))
                        {
                            if (MsrSiteTunnelService.UnlinkTunnel(fwA, fwB, out _))
                                MsrHypervisorEngine.RequestImmediateNetworkSync();
                        }
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdUpsertClusterVlan:
                {
                    if (GameManager.RunSimulation && !string.IsNullOrEmpty(text))
                    {
                        if (reference is MsrRack12U anchor && !IsAuthorizedTargetRack(anchor)) return;
                        ResolveScopeAndRackIds(reference as MsrRack12U, out long scopeId, out _);
                        if (referenceInt < 0)
                        {
                            int delVlanId = -referenceInt;
                            MsrSiteNetworkConfig siteCfg = MsrHypervisorEngine.FindSiteNetworkConfig(scopeId);
                            if (siteCfg != null && delVlanId > 1 && CountContractsOnSiteVlan(scopeId, delVlanId) == 0)
                            {
                                if (siteCfg.RemoveVlan(delVlanId))
                                {
                                    MsrHypervisorContext.StateRevision++;
                                    MsrHypervisorEngine.RequestImmediateNetworkSync();
                                }
                            }
                        }
                        else
                        {
                            string[] parts = text.Split('|');
                            if (parts.Length >= 5)
                            {
                                int.TryParse(parts[2], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int rawRoute);
                                int.TryParse(parts[3], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int rawTenancy);
                                int.TryParse(parts[4], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int qosPct);
                                MsrVlanRoutingMode routing = (rawRoute >= (int)MsrVlanRoutingMode.PublicWan && rawRoute <= (int)MsrVlanRoutingMode.InternalSanOnly)
                                    ? (MsrVlanRoutingMode)rawRoute
                                    : MsrVlanRoutingMode.PublicWan;
                                MsrVlanTenancyMode tenancy = (rawTenancy >= (int)MsrVlanTenancyMode.SharedMultiTenant && rawTenancy <= (int)MsrVlanTenancyMode.SingleClientIsolated)
                                    ? (MsrVlanTenancyMode)rawTenancy
                                    : MsrVlanTenancyMode.SharedMultiTenant;
                                int cleanVlan = MsrVlanConfig.ClampVlanId(referenceInt);
                                if (tenancy == MsrVlanTenancyMode.SingleClientIsolated &&
                                    CountContractsOnSiteVlan(scopeId, cleanVlan) > 1)
                                {
                                    return;
                                }
                                MsrSiteNetworkConfig siteCfg = MsrHypervisorEngine.GetOrCreateSiteNetworkConfig(scopeId);
                                if (siteCfg != null && siteCfg.UpsertVlan(cleanVlan, parts[1], routing, tenancy, qosPct) != null)
                                {
                                    MsrHypervisorContext.StateRevision++;
                                    MsrHypervisorEngine.RequestImmediateNetworkSync();
                                }
                            }
                        }
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdSetHostMaintenance:
                {
                    if (GameManager.RunSimulation && !string.IsNullOrEmpty(text) &&
                        long.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long hostRefId))
                    {
                        FindUnitOrBladeRackByRefId(hostRefId, out Thing unitOrBlade, out MsrRack12U ownerRack);
                        if (ownerRack == null || !IsAuthorizedTargetRack(ownerRack)) return;
                        string clusterHint = unitOrBlade is IMsrGroupAssignable ga
                            ? ga.HostGroupName
                            : (unitOrBlade is MsrComputeBladeItem b ? b.GroupName : string.Empty);
                        MsrHypervisorEngine.SetHostMaintenance(hostRefId, referenceInt != 0, clusterHint, out _);
                        MsrHypervisorEngine.RequestImmediateNetworkSync();
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdSetHostAffinity:
                {
                    if (GameManager.RunSimulation && !string.IsNullOrEmpty(text) &&
                        long.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long affHostRefId))
                    {
                        FindUnitOrBladeRackByRefId(affHostRefId, out _, out MsrRack12U ownerRack);
                        if (ownerRack == null || !IsAuthorizedTargetRack(ownerRack)) return;
                        var affRole = (MsrHostAffinityRole)Mathf.Clamp(referenceInt, 0, 3);
                        MsrHypervisorEngine.SetHostAffinityRole(affHostRefId, affRole);
                        MsrHypervisorEngine.RequestImmediateNetworkSync();
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdMigrateHostVms:
                {
                    if (GameManager.RunSimulation && !string.IsNullOrEmpty(text))
                    {
                        SplitTwo(text, out string srcStr, out string dstStr);
                        if (long.TryParse(srcStr, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long srcHostId))
                        {
                            long dstHostId = 0L;
                            if (!string.IsNullOrEmpty(dstStr))
                                long.TryParse(dstStr, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out dstHostId);

                            FindUnitOrBladeRackByRefId(srcHostId, out _, out MsrRack12U ownerRack);
                            if (ownerRack == null || !IsAuthorizedTargetRack(ownerRack)) return;

                            MsrNetworkSnapshot snap = CaptureSnapshotForCommand(ownerRack);
                            bool includePinned = (referenceInt & 1) != 0;
                            bool pinOnTarget = (referenceInt & 2) != 0;
                            MsrHypervisorEngine.MigrateHostVms(snap, srcHostId, dstHostId, includePinned, pinOnTarget, out _, out _);
                            MsrHypervisorEngine.RequestImmediateNetworkSync();
                        }
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdUnpinHostVms:
                {
                    if (GameManager.RunSimulation && !string.IsNullOrEmpty(text) &&
                        long.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long unpinHostId))
                    {
                        FindUnitOrBladeRackByRefId(unpinHostId, out _, out MsrRack12U ownerRack);
                        if (ownerRack == null || !IsAuthorizedTargetRack(ownerRack)) return;
                        MsrHypervisorEngine.UnpinHostVms(unpinHostId, out _);
                        MsrHypervisorEngine.RequestImmediateNetworkSync();
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdRenameSiteNetwork:
                {
                    if (GameManager.RunSimulation)
                    {
                        if (reference is MsrRack12U anchor && !IsAuthorizedTargetRack(anchor)) return;
                        ResolveScopeAndRackIds(reference as MsrRack12U, out long scopeId, out _);
                        if (scopeId > 0L)
                            MsrHypervisorEngine.RenameSiteNetwork(scopeId, text);
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdMergeBridgedNetworks:
                {
                    if (GameManager.RunSimulation)
                    {
                        MsrRack12U anchor = reference as MsrRack12U;
                        if (anchor != null && !IsAuthorizedTargetRack(anchor)) return;

                        CableNetwork net = anchor != null ? anchor.DataCableNetwork : ParentComputer?.DataCableNetwork;
                        var wireRacks = new List<MsrRack12U>(8);
                        if (net != null)
                        {
                            foreach (MsrRack12U r in MsrRack12U.ActiveRacks)
                            {
                                if (r != null && !r.IsBeingDestroyed && !r.IsCursor && r.DataCableNetwork == net)
                                    wireRacks.Add(r);
                            }
                        }
                        else if (anchor != null && !anchor.IsBeingDestroyed)
                        {
                            wireRacks.Add(anchor);
                        }

                        MsrNetworkBridgeMergeService.ExecuteBridgedNetworkMerge(
                            wireRacks,
                            chosenNetworkName: text ?? string.Empty,
                            autoRenameCollidingClusters: referenceInt != 0,
                            out _);
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdSetClusterHaAndDrs:
                {
                    if (GameManager.RunSimulation && !string.IsNullOrEmpty(text))
                    {
                        if (reference is MsrRack12U anchor && !IsAuthorizedTargetRack(anchor)) return;
                        ResolveScopeAndRackIds(reference as MsrRack12U, out long scopeId, out _);
                        string cluster = MsrServerGroups.SanitizeGroupName(text);
                        if (!string.IsNullOrEmpty(cluster))
                        {
                            int rawHa = referenceInt & 0xF;
                            int rawDrs = (referenceInt >> 4) & 0xF;
                            MsrClusterHaPolicy ha = rawHa == (int)MsrClusterHaPolicy.Disabled
                                ? MsrClusterHaPolicy.Disabled
                                : MsrClusterHaPolicy.AutoQuorum;
                            MsrClusterDrsMode drs = rawDrs == (int)MsrClusterDrsMode.AutoLatencyAware &&
                                                    MsrResearchEngine.IsUnlocked(MsrResearchNodeId.AutoDrs)
                                ? MsrClusterDrsMode.AutoLatencyAware
                                : MsrClusterDrsMode.Manual;
                            MsrHypervisorEngine.SetClusterHaPolicy(scopeId, cluster, ha);
                            MsrHypervisorEngine.SetClusterDrsMode(scopeId, cluster, drs);
                            MsrHypervisorEngine.RequestImmediateNetworkSync();
                        }
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdCancelContractMigration:
                {
                    if (GameManager.RunSimulation)
                    {
                        if (MsrHypervisorEngine.CancelContractMigration(referenceInt, out _))
                            MsrHypervisorEngine.RequestImmediateNetworkSync();
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdForceRecoverSplitQuorum:
                {
                    if (GameManager.RunSimulation && !string.IsNullOrEmpty(text))
                    {
                        if (reference is MsrRack12U anchor && !IsAuthorizedTargetRack(anchor)) return;
                        MsrNetworkSnapshot snap = CaptureSnapshotForCommand(reference as MsrRack12U);
                        if (MsrHypervisorEngine.ForceRecoverSplitQuorum(snap, text, out _) > 0)
                            MsrHypervisorEngine.RequestImmediateNetworkSync();
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }

                case CmdResolveContractRenewal:
                {
                    if (GameManager.RunSimulation)
                    {
                        if (MsrHypervisorEngine.ResolveContractRenewal(referenceInt, text == "1", out _))
                            MsrHypervisorEngine.RequestImmediateNetworkSync();
                    }
                    RefreshMonitorNow(force: true);
                    return;
                }
            }

            base.MotherboardCommand(command, reference, referenceInt, text);
        }

        private void ResolveScopeAndRackIds(MsrRack12U anchorRack, out long scopeId, out HashSet<long> rackIds)
        {
            rackIds = new HashSet<long>();
            scopeId = 0L;
            if (anchorRack != null && !anchorRack.IsBeingDestroyed)
            {
                scopeId = MsrHypervisorEngine.GetNetworkScopeId(anchorRack);
                if (anchorRack.DataCableNetwork != null && anchorRack.DataCableNetwork.DataDeviceList != null)
                {
                    var devices = anchorRack.DataCableNetwork.DataDeviceList;
                    for (int i = 0; i < devices.Count; i++)
                        if (devices[i] is MsrRack12U r && r != null && !r.IsBeingDestroyed) rackIds.Add(r.ReferenceId);
                }
                else
                {
                    rackIds.Add(anchorRack.ReferenceId);
                }
                return;
            }

            MsrNetworkSnapshot snap = CaptureSnapshot();
            scopeId = MsrHypervisorEngine.GetNetworkScopeId(snap);
            for (int i = 0; i < snap.Racks.Count; i++)
                rackIds.Add(snap.Racks[i].ReferenceId);
        }

        private MsrNetworkSnapshot CaptureSnapshotForCommand(MsrRack12U anchorRack)
        {
            if (anchorRack != null && !anchorRack.IsBeingDestroyed)
            {
                if (anchorRack.DataCableNetwork != null)
                    return MsrNetworkSnapshot.CaptureFromCableNetwork(anchorRack.DataCableNetwork, anchorRack.DisplayName, _definedGroups);
                return MsrNetworkSnapshot.CaptureSingleRack(anchorRack, _definedGroups);
            }
            return CaptureSnapshot();
        }

        private void AddDefinedGroupLocal(string groupName)
        {
            if (string.IsNullOrEmpty(groupName)) return;
            for (int i = 0; i < _definedGroups.Count; i++)
            {
                if (string.Equals(_definedGroups[i], groupName, StringComparison.OrdinalIgnoreCase))
                    return;
            }
            _definedGroups.Add(groupName);
        }

        private void RemoveDefinedGroupLocal(string groupName)
        {
            for (int i = _definedGroups.Count - 1; i >= 0; i--)
            {
                if (string.Equals(_definedGroups[i], groupName, StringComparison.OrdinalIgnoreCase))
                    _definedGroups.RemoveAt(i);
            }
        }

        private void ApplyGroupRenameOnNetwork(MsrRack12U anchorRack, string oldName, string newName)
        {
            var racks = new List<MsrRack12U>();
            if (anchorRack != null && !anchorRack.IsBeingDestroyed)
            {
                if (anchorRack.DataCableNetwork != null && anchorRack.DataCableNetwork.DataDeviceList != null)
                {
                    var devices = anchorRack.DataCableNetwork.DataDeviceList;
                    for (int i = 0; i < devices.Count; i++)
                        if (devices[i] is MsrRack12U r && r != null && !r.IsBeingDestroyed) racks.Add(r);
                }
                else
                {
                    racks.Add(anchorRack);
                }
            }
            else if (ParentComputer != null)
            {
                var devices = ParentComputer.DeviceList();
                if (devices != null)
                {
                    for (int i = 0; i < devices.Count; i++)
                        if (devices[i] is MsrRack12U r && r != null && !r.IsBeingDestroyed) racks.Add(r);
                }
            }

            for (int r = 0; r < racks.Count; r++)
            {
                var structs = racks[r].RailBoard?.Structures;
                if (structs == null) continue;
                for (int u = 0; u < structs.Count; u++)
                {
                    if (!(structs[u] is MsrRackUnit unit) || unit.IsBeingDestroyed) continue;
                    if (unit is IMsrGroupAssignable ga &&
                        string.Equals(MsrServerGroups.SanitizeGroupName(ga.HostGroupName), oldName, StringComparison.OrdinalIgnoreCase))
                    {
                        ga.SetHostGroupName(newName);
                    }
                    else if (unit is IMsrComputeHostContainer container)
                    {
                        var blades = new List<IMsrComputeHost>(8);
                        container.CollectComputeHosts(blades);
                        for (int b = 0; b < blades.Count; b++)
                        {
                            if (string.Equals(MsrServerGroups.SanitizeGroupName(blades[b].HostGroupName), oldName, StringComparison.OrdinalIgnoreCase))
                                blades[b].SetHostGroupName(newName);
                        }
                    }
                }
            }
        }

        public override void FlashCircuit()
        {
            base.FlashCircuit();
            _savedTokens.Clear();
            _definedGroups.Clear();
            DisconnectLaptop();
        }

        // =====================================================================
        // SAVE / LOAD & MULTIPLAYER JOIN SERIALIZATION
        // =====================================================================
        public override ThingSaveData SerializeSave()
        {
            ThingSaveData savedData = new MsrMotherboardSaveData();
            InitialiseSaveData(ref savedData);
            return savedData;
        }

        protected override void InitialiseSaveData(ref ThingSaveData savedData)
        {
            base.InitialiseSaveData(ref savedData);
            if (savedData is MsrMotherboardSaveData msrData)
            {
                msrData.SavedCredentials = ExportCredentialLines();
                msrData.DefinedGroups = _definedGroups.Count > 0 ? _definedGroups.ToArray() : Array.Empty<string>();
            }
        }

        public override void DeserializeSave(ThingSaveData savedData)
        {
            base.DeserializeSave(savedData);
            if (savedData is MsrMotherboardSaveData msrData)
            {
                ImportCredentialLines(msrData.SavedCredentials);
                ImportDefinedGroups(msrData.DefinedGroups);
            }
        }

        public override void SerializeOnJoin(RocketBinaryWriter writer)
        {
            base.SerializeOnJoin(writer);
            string[] lines = ExportCredentialLines();
            writer.WriteInt32(lines.Length);
            for (int i = 0; i < lines.Length; i++)
                writer.WriteString(lines[i]);

            writer.WriteInt32(_definedGroups.Count);
            for (int i = 0; i < _definedGroups.Count; i++)
                writer.WriteString(_definedGroups[i]);

            bool writeSim = MsrHypervisorEngine.IsPrimaryFallbackSyncMotherboard(this);
            writer.WriteBoolean(writeSim);
            if (writeSim)
                writer.WriteString(MsrHypervisorEngine.ExportNetworkSyncState());
        }

        public override void DeserializeOnJoin(RocketBinaryReader reader)
        {
            base.DeserializeOnJoin(reader);
            int count = reader.ReadInt32();
            if (count > 0 && count <= 256)
            {
                var lines = new string[count];
                for (int i = 0; i < count; i++)
                    lines[i] = reader.ReadString();
                ImportCredentialLines(lines);
            }

            int grpCount = reader.ReadInt32();
            if (grpCount > 0 && grpCount <= 128)
            {
                var grps = new string[grpCount];
                for (int i = 0; i < grpCount; i++)
                    grps[i] = reader.ReadString();
                ImportDefinedGroups(grps);
            }

            if (reader.ReadBoolean())
            {
                string simPayload = reader.ReadString();
                if (!string.IsNullOrEmpty(simPayload))
                    MsrHypervisorEngine.ImportNetworkSyncState(simPayload);
            }
        }

        public override void BuildUpdate(RocketBinaryWriter writer, ushort networkUpdateType)
        {
            base.BuildUpdate(writer, networkUpdateType);
            if (IsNetworkUpdateRequired(NetFlagMoboSimState, networkUpdateType))
            {
                bool writeSim = MsrHypervisorEngine.IsPrimaryFallbackSyncMotherboard(this);
                writer.WriteBoolean(writeSim);
                if (writeSim)
                    writer.WriteString(MsrHypervisorEngine.ExportNetworkSyncState());
            }
        }

        public override void ProcessUpdate(RocketBinaryReader reader, ushort networkUpdateType)
        {
            base.ProcessUpdate(reader, networkUpdateType);
            if (IsNetworkUpdateRequired(NetFlagMoboSimState, networkUpdateType))
            {
                if (reader.ReadBoolean())
                {
                    string simPayload = reader.ReadString();
                    if (!string.IsNullOrEmpty(simPayload))
                        MsrHypervisorEngine.ImportNetworkSyncState(simPayload);
                }
            }
        }

        private void ImportDefinedGroups(string[] groups)
        {
            _definedGroups.Clear();
            if (groups == null) return;
            for (int i = 0; i < groups.Length; i++)
                AddDefinedGroupLocal(MsrServerGroups.SanitizeGroupName(groups[i]));
        }

        private string[] ExportCredentialLines()
        {
            if (_savedTokens.Count == 0) return Array.Empty<string>();
            var list = new List<string>(_savedTokens.Count);
            foreach (var kv in _savedTokens)
            {
                MsrSavedFirewallToken t = kv.Value;
                list.Add($"{t.FirewallRefId}|{t.AuthEpoch}|{t.NetworkId ?? ""}|{t.Pin ?? ""}");
            }
            return list.ToArray();
        }

        private void ImportCredentialLines(string[] lines)
        {
            _savedTokens.Clear();
            if (lines == null) return;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (string.IsNullOrEmpty(line)) continue;
                string[] parts = line.Split(new[] { '|' }, 4);
                if (parts.Length < 4) continue;
                if (!long.TryParse(parts[0], out long fwId)) continue;
                if (!int.TryParse(parts[1], out int epoch)) continue;
                _savedTokens[fwId] = new MsrSavedFirewallToken
                {
                    FirewallRefId = fwId,
                    AuthEpoch = Math.Max(1, epoch),
                    NetworkId = parts[2],
                    Pin = parts[3]
                };
            }
        }

        private static void SplitTwo(string s, out string first, out string second)
        {
            if (string.IsNullOrEmpty(s))
            {
                first = string.Empty;
                second = string.Empty;
                return;
            }
            int idx = s.IndexOf('|');
            if (idx < 0)
            {
                first = s;
                second = string.Empty;
            }
            else
            {
                first = s.Substring(0, idx);
                second = s.Substring(idx + 1);
            }
        }

        // =====================================================================
        // 3D MONITOR UI CONSTRUCTION
        // =====================================================================
        private void EnsureMonitorScreenBuilt()
        {
            if (_screenBuilt && _monitorRoot != null) return;
            _screenBuilt = true;

            if (Screens == null)
                Screens = new List<GameObject>();
            Screens.Clear();

            var rootRt = MsrUiBuilder.CreateRect(transform, "MsrNocMonitorScreen");
            rootRt.anchorMin = Vector2.zero;
            rootRt.anchorMax = Vector2.one;
            rootRt.offsetMin = Vector2.zero;
            rootRt.offsetMax = Vector2.zero;
            rootRt.sizeDelta = new Vector2(862f, 584f);

            MsrUiBuilder.AddImage(rootRt, MsrUiTheme.BgMonitor, raycastTarget: true);
            MsrUiBuilder.AddBorder(rootRt, MsrUiTheme.BorderStrong);

            MsrUiBuilder.AddVLayout(rootRt, spacing: 10f, padLeft: 16, padTop: 12, padRight: 16, padBottom: 14,
                childAlignment: TextAnchor.UpperLeft, controlW: true, controlH: true, forceExpandW: true, forceExpandH: false);

            MsrUiBuilder.AddAccentStripe(rootRt, MsrUiTheme.AccentOrange, height: 4f);

            // 1. Header Bar
            var header = MsrUiBuilder.AddPanel(rootRt, "Header", MsrUiTheme.BgHeader, MsrUiTheme.BorderSubtle);
            MsrUiBuilder.AddLayoutElement(header, minHeight: 54f, prefHeight: 54f, flexWidth: 1f);
            MsrUiBuilder.AddHLayout(header, spacing: 10f, padLeft: 14, padTop: 6, padRight: 14, padBottom: 6,
                childAlignment: TextAnchor.MiddleLeft, forceExpandW: false, forceExpandH: true);

            _titleText = MsrUiBuilder.AddLabel(header, "DATACENTER NOC", 26f, MsrUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft, bold: true);
            MsrUiBuilder.AddLayoutElement(_titleText.rectTransform, flexWidth: 1f);

            var (_, badgeLbl, badgeBg) = MsrUiBuilder.AddBadge(header, "SCANNING", MsrUiTheme.StatusOffBg,
                MsrUiTheme.StatusOff, fontSize: 16f, prefWidth: 158f, prefHeight: 34f, borderColor: MsrUiTheme.BorderStrong);
            _statusBadgeText = badgeLbl;
            _statusBadgeBg = badgeBg;

            // 2. Four Big Legible KPI Cards
            var kpiRow = MsrUiBuilder.CreateRect(rootRt, "KpiRow");
            MsrUiBuilder.AddLayoutElement(kpiRow, minHeight: 112f, prefHeight: 112f, flexWidth: 1f);
            MsrUiBuilder.AddHLayout(kpiRow, spacing: 10f, forceExpandW: true, forceExpandH: true);

            (_kpiRacksVal, _kpiRacksSub) = BuildMonitorKpiCard(kpiRow, "RACKS ONLINE", MsrUiTheme.AccentOrange);
            (_kpiComputeVal, _kpiComputeSub) = BuildMonitorKpiCard(kpiRow, "COMPUTE", MsrUiTheme.UnitComputeAccent);
            (_kpiStorageVal, _kpiStorageSub) = BuildMonitorKpiCard(kpiRow, "STORAGE", MsrUiTheme.UnitStorageAccent);
            (_kpiNetworkVal, _kpiNetworkSub) = BuildMonitorKpiCard(kpiRow, "NETWORK", MsrUiTheme.UnitNetworkAccent);

            // 3. Connected Racks Summary List
            var listPanel = MsrUiBuilder.AddPanel(rootRt, "RackListPanel", MsrUiTheme.BgPanel, MsrUiTheme.BorderSubtle);
            MsrUiBuilder.AddLayoutElement(listPanel, minHeight: 248f, prefHeight: 248f, flexHeight: 1f, flexWidth: 1f);
            MsrUiBuilder.AddVLayout(listPanel, spacing: 6f, padLeft: 12, padTop: 10, padRight: 12, padBottom: 10,
                forceExpandW: true, forceExpandH: false);

            _listHeaderText = MsrUiBuilder.AddLabel(listPanel, "CONNECTED RACKS ON THIS DATA NETWORK", 16f,
                MsrUiTheme.TextSecondary, TextAlignmentOptions.MidlineLeft, bold: true, mono: true);
            MsrUiBuilder.AddLayoutElement(_listHeaderText.rectTransform, minHeight: 22f, prefHeight: 22f);

            _rackListContainer = MsrUiBuilder.CreateRect(listPanel, "Rows");
            MsrUiBuilder.AddLayoutElement(_rackListContainer, flexWidth: 1f, flexHeight: 1f);
            MsrUiBuilder.AddVLayout(_rackListContainer, spacing: 6f, forceExpandW: true, forceExpandH: false);

            _footerHintText = MsrUiBuilder.AddLabel(listPanel, "", 15f, MsrUiTheme.TextMuted,
                TextAlignmentOptions.MidlineLeft, mono: true);
            MsrUiBuilder.AddLayoutElement(_footerHintText.rectTransform, minHeight: 20f, prefHeight: 20f);

            // 4. Bottom Action Bar
            var actionRow = MsrUiBuilder.CreateRect(rootRt, "ActionRow");
            MsrUiBuilder.AddLayoutElement(actionRow, minHeight: 74f, prefHeight: 74f, flexWidth: 1f);
            MsrUiBuilder.AddHLayout(actionRow, spacing: 12f, forceExpandW: false, forceExpandH: true);

            var openBtn = MsrUiBuilder.AddButton(actionRow, "OPEN DATACENTER CONSOLE",
                MsrUiTheme.AccentOrange, MsrUiTheme.AccentOrangeHover, MsrUiTheme.TextDark,
                fontSize: 25f, onClick: OnOpenConsoleClicked, borderColor: MsrUiTheme.TextPrimary, bold: true);
            MsrUiBuilder.AddLayoutElement(openBtn.GetComponent<RectTransform>(), flexWidth: 1f);

            var refreshBtn = MsrUiBuilder.AddButton(actionRow, "REFRESH",
                MsrUiTheme.BgCard, MsrUiTheme.BgCardActive, MsrUiTheme.TextPrimary,
                fontSize: 20f, onClick: OnRefreshClicked, borderColor: MsrUiTheme.BorderStrong, bold: true);
            MsrUiBuilder.AddLayoutElement(refreshBtn.GetComponent<RectTransform>(), minWidth: 170f, prefWidth: 170f);

            _monitorRoot = rootRt.gameObject;
            _monitorRoot.SetActive(false);
            Screens.Add(_monitorRoot);
        }

        private static (TextMeshProUGUI valueLbl, TextMeshProUGUI subLbl) BuildMonitorKpiCard(
            RectTransform parent, string title, Color accent)
        {
            var card = MsrUiBuilder.AddPanel(parent, "Kpi_" + title, MsrUiTheme.BgCard, MsrUiTheme.BorderSubtle);
            MsrUiBuilder.AddVLayout(card, spacing: 4f, padLeft: 10, padTop: 8, padRight: 10, padBottom: 8,
                forceExpandW: true, forceExpandH: false);

            MsrUiBuilder.AddAccentStripe(card, accent, height: 3f);

            var titleLbl = MsrUiBuilder.AddLabel(card, title, 14f, MsrUiTheme.TextSecondary,
                TextAlignmentOptions.MidlineLeft, bold: true, mono: true);
            MsrUiBuilder.AddLayoutElement(titleLbl.rectTransform, minHeight: 20f, prefHeight: 20f);

            var valLbl = MsrUiBuilder.AddLabel(card, "0", 30f, MsrUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft, bold: true, mono: true);
            MsrUiBuilder.AddLayoutElement(valLbl.rectTransform, minHeight: 38f, prefHeight: 38f);

            var subLbl = MsrUiBuilder.AddLabel(card, "—", 14f, MsrUiTheme.TextMuted,
                TextAlignmentOptions.MidlineLeft, mono: true);
            MsrUiBuilder.AddLayoutElement(subLbl.rectTransform, minHeight: 20f, prefHeight: 20f);

            return (valLbl, subLbl);
        }

        public override void OnInsertedToComputer(IComputer computer)
        {
            base.OnInsertedToComputer(computer);
            EnsureMonitorScreenBuilt();
            if (_monitorRoot != null && computer?.Screen != null)
                SetLayerRecursive(_monitorRoot, computer.Screen.layer);
            RefreshMonitorNow(force: true);
        }

        public override void OnRemovedFromComputer(IComputer computer)
        {
            MsrDatacenterConsole.CloseIfBoundTo(this);
            DisconnectLaptop();
            _connectedRackCount = 0;
            base.OnRemovedFromComputer(computer);
        }

        public override void OnDeviceListChanged()
        {
            base.OnDeviceListChanged();
            RefreshMonitorNow();
        }

        public override void OnRenamed()
        {
            base.OnRenamed();
            RefreshMonitorNow();
        }

        public override void RefreshScreen()
        {
            RefreshMonitorNow();
            base.RefreshScreen();
        }

        public override void RefreshDevice(Device device)
        {
            base.RefreshDevice(device);
            if (device is MsrRack12U)
                RefreshMonitorNow();
        }

        public override void OnDestroy()
        {
            ActiveMotherboards.Remove(this);
            MsrDatacenterConsole.CloseIfBoundTo(this);
            base.OnDestroy();
        }

        private void Update()
        {
            if (GameManager.GameState != GameState.Running) return;
            if (ParentComputer == null || !ParentComputer.ShowComputerScreen) return;
            if (Time.unscaledTime < _nextRefreshTime) return;

            _nextRefreshTime = Time.unscaledTime + RefreshIntervalSeconds;
            RefreshMonitorNow();
        }

        private void OnOpenConsoleClicked()
        {
            if (ParentComputer == null || !ParentComputer.ShowComputerScreen) return;
            if (IsLaptopHost)
                MsrDatacenterConsole.OpenFromLaptop(this);
            else
                MsrDatacenterConsole.Open(this);
        }

        private void OnRefreshClicked()
        {
            RefreshMonitorNow(force: true);
        }

        // =====================================================================
        // SNAPSHOT CAPTURE (Desktop Wired vs Laptop Direct Tap vs Laptop Wireless)
        // =====================================================================
        internal MsrNetworkSnapshot CaptureSnapshot()
        {
            if (!IsLaptopHost)
            {
                IsWirelessOutOfRange = false;
                LaptopLinkWarning = string.Empty;
                return MsrNetworkSnapshot.Capture(ParentComputer, _definedGroups);
            }

            if (ActiveLaptopMode == MsrLaptopLinkMode.DirectTap)
            {
                IsWirelessOutOfRange = false;
                if (DirectTapRack == null || DirectTapRack.IsBeingDestroyed)
                {
                    LaptopLinkWarning = "Direct-tapped rack was removed.";
                    return MsrNetworkSnapshot.CaptureEmpty("LAPTOP // UNLINKED");
                }

                LaptopLinkWarning = string.Empty;
                if (DirectTapRack.DataCableNetwork != null)
                    return MsrNetworkSnapshot.CaptureFromCableNetwork(DirectTapRack.DataCableNetwork, DirectTapRack.DisplayName, _definedGroups);

                return MsrNetworkSnapshot.CaptureSingleRack(DirectTapRack, _definedGroups);
            }

            if (ActiveLaptopMode == MsrLaptopLinkMode.Wireless)
            {
                if (WirelessFirewall == null || WirelessFirewall.IsBeingDestroyed)
                {
                    IsWirelessOutOfRange = true;
                    LaptopLinkWarning = "Firewall module was removed or destroyed.";
                    return MsrNetworkSnapshot.CaptureEmpty("WIRELESS // LOST");
                }

                Vector3 pos = GetHostWorldPosition();
                bool ok = MsrLaptopBridge.CheckWirelessLink(
                    pos, WirelessFirewall, MsrLaptopBridge.WirelessRangeMeters,
                    out MsrRack12U hostRack, out float dist);
                LastWirelessDistance = dist;

                if (!ok)
                {
                    IsWirelessOutOfRange = true;
                    if (!WirelessFirewall.WirelessEnabled)
                        LaptopLinkWarning = "Wireless management was disabled on this Firewall.";
                    else if (hostRack == null || !hostRack.IsEffectivelyPowered)
                        LaptopLinkWarning = "Firewall host rack is offline or unpowered.";
                    else
                        LaptopLinkWarning = $"Out of wireless range ({dist:F0}m / {MsrLaptopBridge.WirelessRangeMeters:F0}m max). Move closer to the datacenter.";
                    return MsrNetworkSnapshot.CaptureEmpty(WirelessFirewall.MgmtNetworkId);
                }

                IsWirelessOutOfRange = false;
                LaptopLinkWarning = string.Empty;
                if (hostRack.DataCableNetwork != null)
                    return MsrNetworkSnapshot.CaptureFromCableNetwork(hostRack.DataCableNetwork, WirelessFirewall.MgmtNetworkId, _definedGroups);

                return MsrNetworkSnapshot.CaptureSingleRack(hostRack, _definedGroups);
            }

            IsWirelessOutOfRange = false;
            LaptopLinkWarning = string.Empty;
            return MsrNetworkSnapshot.CaptureEmpty("LAPTOP NOC");
        }

        // =====================================================================
        // LIVE 3D MONITOR REFRESH (Desktop & Laptop)
        // =====================================================================
        public void RefreshMonitorNow(bool force = false)
        {
            if (!_screenBuilt || _monitorRoot == null) return;

            MsrNetworkSnapshot snap = CaptureSnapshot();
            bool authorized = IsAuthorizedFor(snap.PrimaryFirewall);
            int nearbyCount = IsLaptopHost && ActiveLaptopMode == MsrLaptopLinkMode.None
                ? MsrLaptopBridge.DiscoverWirelessNetworks(GetHostWorldPosition()).Count
                : 0;

            int fp = snap.StateFingerprint ^ (authorized ? 0x55AA : 0) ^ ((int)ActiveLaptopMode << 24) ^ (nearbyCount << 16) ^ (IsWirelessOutOfRange ? 0x77 : 0);
            if (!force && _hasRenderedMonitor && fp == _lastMonitorFingerprint)
                return;

            _hasRenderedMonitor = true;
            _lastMonitorFingerprint = fp;
            int prevCount = _connectedRackCount;
            _connectedRackCount = snap.TotalRacks;
            if (prevCount != _connectedRackCount)
                ParentComputer?.CheckStatus();

            if (_titleText != null)
            {
                if (IsLaptopHost)
                {
                    string modeTag = ActiveLaptopMode == MsrLaptopLinkMode.DirectTap ? "TAP"
                                   : ActiveLaptopMode == MsrLaptopLinkMode.Wireless ? "WIFI"
                                   : "MOBILE";
                    _titleText.text = $"LAPTOP [{modeTag}] // {snap.NetworkName.ToUpperInvariant()}";
                }
                else
                {
                    string fwTag = snap.HasFirewall ? $" [{snap.SecurityNetworkId}]" : string.Empty;
                    _titleText.text = $"NOC // {snap.NetworkName.ToUpperInvariant()}{fwTag}";
                }
            }

            // Locked Laptop View: don't reveal rack contents on 3D screen before PIN entry!
            if (IsLaptopHost && !authorized)
            {
                SetBadge("PIN LOCKED", MsrUiTheme.StatusWarn, MsrUiTheme.StatusWarnBg);
                SetKpiCards("LOCKED", "PIN required", "—", "Locked", "—", "Locked", "FW", snap.SecurityNetworkId);
                if (_listHeaderText != null) _listHeaderText.text = "FIREWALL AUTHENTICATION REQUIRED";
                if (_rackListContainer != null)
                {
                    MsrUiBuilder.ClearChildren(_rackListContainer);
                    var msg = MsrUiBuilder.AddLabel(_rackListContainer,
                        $"Network '{snap.SecurityNetworkId}' is protected by a Hot-Swap Firewall Module PIN.\nOpen the Datacenter Console (Left-Click Laptop or click below) to authenticate.",
                        18f, MsrUiTheme.StatusWarn, TextAlignmentOptions.MidlineLeft, wrap: true);
                    MsrUiBuilder.AddLayoutElement(msg.rectTransform, minHeight: 90f, prefHeight: 90f, flexWidth: 1f);
                }
                if (_footerHintText != null) _footerHintText.text = "Remembered Laptop credentials are invalidated immediately when the Firewall PIN is rotated.";
                return;
            }

            // Unconnected Laptop View
            if (IsLaptopHost && ActiveLaptopMode == MsrLaptopLinkMode.None)
            {
                if (nearbyCount > 0)
                    SetBadge($"{nearbyCount} WIRELESS", MsrUiTheme.StatusOk, MsrUiTheme.StatusOkBg);
                else
                    SetBadge("MOBILE READY", MsrUiTheme.AccentCyan, MsrUiTheme.BgCard);

                SetKpiCards("0", "Not linked", "—", "Tap or Scan", "—", "35m Wireless", nearbyCount.ToString(), "Nearby Net(s)");
                if (_listHeaderText != null) _listHeaderText.text = "HANDHELD DATACENTER TROUBLESHOOTING";
                if (_rackListContainer != null)
                {
                    MsrUiBuilder.ClearChildren(_rackListContainer);
                    var msg = MsrUiBuilder.AddLabel(_rackListContainer,
                        "• DIRECT TAP: Left-Click any 12U Server Rack or mounted Server while holding this powered Laptop.\n" +
                        "• WIRELESS ROAMING: Left-Click in open air (or click OPEN DATACENTER CONSOLE below) to scan Firewall-enabled networks within 35 m.",
                        18f, MsrUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, wrap: true);
                    MsrUiBuilder.AddLayoutElement(msg.rectTransform, minHeight: 110f, prefHeight: 110f, flexWidth: 1f);
                }
                if (_footerHintText != null) _footerHintText.text = $"Saved network tokens on this Laptop: {_savedTokens.Count}";
                return;
            }

            // Status Badge (Wired Desktop or Authorized Laptop)
            if (IsLaptopHost && IsWirelessOutOfRange)
                SetBadge("NO SIGNAL", MsrUiTheme.StatusErr, MsrUiTheme.StatusErrBg);
            else if (!snap.HasDataNetwork && !snap.IsLocalSingleRack)
                SetBadge("NO DATA CABLE", MsrUiTheme.StatusErr, MsrUiTheme.StatusErrBg);
            else if (snap.TotalRacks == 0)
                SetBadge("NO RACKS", MsrUiTheme.StatusWarn, MsrUiTheme.StatusWarnBg);
            else if (snap.ThermalShutdownRacks > 0)
                SetBadge("OVERHEAT", MsrUiTheme.StatusErr, MsrUiTheme.StatusErrBg);
            else if (snap.UnpoweredRacks > 0)
                SetBadge("PWR FAULT", MsrUiTheme.StatusErr, MsrUiTheme.StatusErrBg);
            else if (snap.ThrottlingRacks > 0 || snap.WarmRacks > 0)
                SetBadge("THERMAL WARN", MsrUiTheme.StatusWarn, MsrUiTheme.StatusWarnBg);
            else if (snap.OnlineRacks == snap.TotalRacks)
                SetBadge(snap.HasPin ? "LOCKED · OK" : "ONLINE", MsrUiTheme.StatusOk, MsrUiTheme.StatusOkBg);
            else
                SetBadge("STANDBY", MsrUiTheme.StatusWarn, MsrUiTheme.StatusWarnBg);

            string compVal = snap.TotalCpuCores > 0
                ? $"{snap.TotalCpuCores} pCPU · {MsrHardwareSpecs.FormatCpuFreqMhz(snap.TotalCpuMhz)}"
                : $"{snap.ComputeServers} Srv";
            string compSub = snap.TotalGpuCores > 0
                ? $"{MsrHardwareSpecs.FormatCapacityGb(snap.TotalRamGb)} · {snap.TotalGpuCores} pGPU"
                : MsrHardwareSpecs.FormatCapacityGb(snap.TotalRamGb);
            string storVal = snap.TotalStorageTb > 0f ? MsrHardwareSpecs.FormatStorageTb(snap.TotalStorageTb) : $"{snap.StorageServers} Srv";
            string storSub = $"{snap.TotalStorageThroughputGbps:F0} GB/s · {snap.TotalSsds} SSD";
            string netVal  = snap.TotalWanBandwidthGbps > 0f ? MsrHardwareSpecs.FormatBandwidthGbps(snap.TotalWanBandwidthGbps) : $"{snap.TotalLanMaxServers} Srv";
            string netSub  = $"{snap.ManagedServers}/{snap.TotalLanMaxServers} LAN · {MsrHardwareSpecs.FormatSecurityLevelShort(snap.SecurityLevel)}";

            SetKpiCards(
                $"{snap.OnlineRacks} / {snap.TotalRacks}", $"{MsrHardwareSpecs.FormatPower(snap.TotalWatts)} · {snap.MaxRackTempC:F0}°C",
                compVal, compSub,
                storVal, storSub,
                netVal, netSub);

            if (_listHeaderText != null)
            {
                _listHeaderText.text = snap.IsLocalSingleRack
                    ? "LOCAL CRASH-CART DIAGNOSTIC (UNWIRED RACK)"
                    : "CONNECTED RACKS ON THIS DATA NETWORK";
            }

            if (_rackListContainer != null)
            {
                MsrUiBuilder.ClearChildren(_rackListContainer);

                if (snap.TotalRacks == 0)
                {
                    string notice = !string.IsNullOrEmpty(LaptopLinkWarning)
                        ? LaptopLinkWarning
                        : snap.HasDataNetwork
                            ? "No 12U Server Racks detected on this Data Cable network.\nConnect rear DATA port of any 12U Rack to this Computer's cable."
                            : "Computer Data port is not connected to a Cable Network.";
                    var empty = MsrUiBuilder.AddLabel(_rackListContainer, notice,
                        18f, MsrUiTheme.TextSecondary, TextAlignmentOptions.MidlineLeft, wrap: true);
                    MsrUiBuilder.AddLayoutElement(empty.rectTransform, minHeight: 80f, prefHeight: 90f, flexWidth: 1f);
                    if (_footerHintText != null) _footerHintText.text = "Isolated per-network NOC: each Computer controls only its own Data Cable network.";
                }
                else
                {
                    int show = Mathf.Min(snap.Racks.Count, MaxPreviewRows);
                    for (int i = 0; i < show; i++)
                        AddMonitorRackRow(_rackListContainer, snap.Racks[i]);

                    if (_footerHintText != null)
                    {
                        _footerHintText.text = snap.Racks.Count > MaxPreviewRows
                            ? $"+ {snap.Racks.Count - MaxPreviewRows} more rack(s) — open console for full rack, hardware & security control."
                            : snap.HasFirewall
                                ? $"Firewall active: ID '{snap.SecurityNetworkId}' · PIN {(snap.HasPin ? "ON" : "OFF")} · Wireless {(snap.WirelessEnabled ? "ON" : "OFF")}"
                                : $"Showing all {snap.Racks.Count} rack(s). Install a Hot-Swap Firewall Module in any 1U Network Chassis for PIN & Wireless.";
                    }
                }
            }
        }

        private void SetBadge(string text, Color fg, Color bg)
        {
            if (_statusBadgeText != null)
            {
                _statusBadgeText.text = text;
                _statusBadgeText.color = fg;
            }
            if (_statusBadgeBg != null)
                _statusBadgeBg.color = bg;
        }

        private void SetKpiCards(
            string rVal, string rSub,
            string cVal, string cSub,
            string sVal, string sSub,
            string nVal, string nSub)
        {
            if (_kpiRacksVal != null) { _kpiRacksVal.text = rVal; _kpiRacksSub.text = rSub; }
            if (_kpiComputeVal != null) { _kpiComputeVal.text = cVal; _kpiComputeSub.text = cSub; }
            if (_kpiStorageVal != null) { _kpiStorageVal.text = sVal; _kpiStorageSub.text = sSub; }
            if (_kpiNetworkVal != null) { _kpiNetworkVal.text = nVal; _kpiNetworkSub.text = nSub; }
        }

        private static void AddMonitorRackRow(RectTransform parent, MsrRackSnapshot rack)
        {
            var row = MsrUiBuilder.AddPanel(parent, "RackRow_" + rack.ReferenceId, MsrUiTheme.BgCard, MsrUiTheme.BorderSubtle);
            MsrUiBuilder.AddLayoutElement(row, minHeight: 38f, prefHeight: 38f, flexWidth: 1f);
            MsrUiBuilder.AddHLayout(row, spacing: 10f, padLeft: 10, padTop: 4, padRight: 10, padBottom: 4,
                childAlignment: TextAnchor.MiddleLeft, forceExpandW: false, forceExpandH: true);

            Color dotColor = rack.IsOnline ? MsrUiTheme.StatusOk
                : !rack.IsCompleted ? MsrUiTheme.StatusWarn
                : rack.HasPowerFault ? MsrUiTheme.StatusErr
                : MsrUiTheme.StatusOff;

            var dot = MsrUiBuilder.CreateRect(row, "StatusDot");
            MsrUiBuilder.AddImage(dot, dotColor);
            MsrUiBuilder.AddLayoutElement(dot, minWidth: 10f, prefWidth: 10f, minHeight: 22f, prefHeight: 22f);

            var nameLbl = MsrUiBuilder.AddLabel(row, rack.DisplayName, 18f, MsrUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft, bold: true);
            MsrUiBuilder.AddLayoutElement(nameLbl.rectTransform, flexWidth: 1f);

            var slotLbl = MsrUiBuilder.AddLabel(row, $"{rack.UsedU,2}/12 U", 17f, MsrUiTheme.AccentCyan,
                TextAlignmentOptions.MidlineRight, mono: true);
            MsrUiBuilder.AddLayoutElement(slotLbl.rectTransform, minWidth: 96f, prefWidth: 96f);

            var pwrLbl = MsrUiBuilder.AddLabel(row, MsrHardwareSpecs.FormatPower(rack.Watts), 17f, MsrUiTheme.TextSecondary,
                TextAlignmentOptions.MidlineRight, mono: true);
            MsrUiBuilder.AddLayoutElement(pwrLbl.rectTransform, minWidth: 88f, prefWidth: 88f);

            string stText = (rack.IsOnline && !rack.IsInSealedRoom) ? "NO ROOM"
                : (rack.IsOnline && rack.IsLowPressureShutdown) ? "LOW AIR"
                : rack.IsThermalShutdown ? "OVERHEAT"
                : rack.ThermalStatus == MsrThermalStatus.Throttling ? "THROTTLE"
                : rack.IsOnline ? "ONLINE"
                : (!rack.IsCompleted ? "FRAME" : (rack.HasPowerFault ? "NO PWR" : "STANDBY"));
            Color stBg = (rack.IsOnline && rack.IsHalted) || rack.HasPowerFault ? MsrUiTheme.StatusErrBg
                : rack.ThermalStatus == MsrThermalStatus.Throttling ? MsrUiTheme.StatusWarnBg
                : rack.IsOnline ? MsrUiTheme.StatusOkBg
                : MsrUiTheme.StatusOffBg;
            if (rack.IsOnline && rack.IsHalted) dotColor = MsrUiTheme.StatusErr;
            else if (rack.ThermalStatus == MsrThermalStatus.Throttling || rack.ThermalStatus == MsrThermalStatus.Warm) dotColor = MsrUiTheme.StatusWarn;
            MsrUiBuilder.AddBadge(row, stText, stBg, dotColor, fontSize: 14f, prefWidth: 98f, prefHeight: 26f);
        }

        private static void SetLayerRecursive(GameObject go, int layer)
        {
            if (go == null) return;
            go.layer = layer;
            Transform t = go.transform;
            for (int i = 0; i < t.childCount; i++)
                SetLayerRecursive(t.GetChild(i).gameObject, layer);
        }
    }
}
