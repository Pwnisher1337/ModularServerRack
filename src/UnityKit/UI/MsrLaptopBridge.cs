using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Inventory;
using Assets.Scripts.Localization2;
using Assets.Scripts.Networks;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Pipes;
using HarmonyLib;
using UnityEngine;

namespace ModularServerRack.UI
{
    internal sealed class MsrWirelessEndpoint
    {
        public IMsrFirewallEndpoint Firewall;
        public MsrRack12U HostRack;
        public CableNetwork DataNetwork;
        public string NetworkId;
        public bool HasPin;
        public bool IsHidden;
        public float DistanceMeters;
        public int RackCount;
    }

    /// <summary>
    /// Connects vanilla Stationeers Laptops (holding ItemMsrRackControlMotherboard) to Modular Server Racks via:
    ///   1. Direct Crash-Cart Tap: Left-Click any 12U Rack or mounted Server with a powered Laptop.
    ///   2. Wireless Roaming: Right-Click a held powered Laptop in open air to scan Firewall Modules within 35 m.
    /// </summary>
    internal static class MsrLaptopBridge
    {
        public const float WirelessRangeMeters = 35f;

        /// <summary>
        /// Handles Left-Clicking a 12U Rack or mounted Rack Unit while holding a powered Laptop
        /// equipped with ItemMsrRackControlMotherboard.
        /// </summary>
        public static bool TryHandleLaptopRackTap(
            Thing target, Attack attack, bool doAction, out Thing.DelayedActionInstance action)
        {
            action = null;
            if (target == null || !(attack.SourceItem is Laptop laptop))
                return false;

            if (!(laptop.CurrentMotherboard is MsrRackControlMotherboard mobo))
                return false;

            MsrRack12U tappedRack = null;
            MsrRackUnit tappedUnit = null;

            if (target is MsrRack12U rack)
            {
                tappedRack = rack;
            }
            else if (target is MsrRackUnit unit &&
                     unit.Board is RackRailBoard railBoard &&
                     railBoard.Origin != null)
            {
                tappedUnit = unit;
                tappedRack = railBoard.Origin.GetComponentInParent<MsrRack12U>();
            }

            if (tappedRack == null)
                return false;

            string label = tappedUnit != null ? tappedUnit.DisplayName : tappedRack.DisplayName;
            action = new Thing.DelayedActionInstance
            {
                Duration = 0f,
                ActionMessage = $"Tap Console ({label})"
            };

            if (!laptop.OnOff)
            {
                action = action.Fail(GameStrings.DeviceNotOn);
                return true;
            }
            if (!laptop.IsOperable || !laptop.Powered)
            {
                action = action.Fail(GameStrings.DeviceNoPower);
                return true;
            }
            if (!tappedRack.IsStructureCompleted)
            {
                action = action.Fail("Rack construction is incomplete");
                return true;
            }
            if (!doAction)
                return true;

            // Multiplayer safety: only open the console on the player who actually performed the tap!
            bool isLocalActor =
                (laptop.RootParent != null && laptop.RootParent.HasAuthority) ||
                (InventoryManager.ActiveHandSlot != null && InventoryManager.ActiveHandSlot.Get() == laptop);

            if (isLocalActor)
            {
                mobo.BindDirectTap(tappedRack);
                MsrDatacenterConsole.OpenFromLaptop(
                    mobo,
                    focusRackId: tappedRack.ReferenceId,
                    focusUnitId: tappedUnit != null ? tappedUnit.ReferenceId : 0L);
            }

            return true;
        }

        private static readonly Dictionary<long, MsrWirelessEndpoint> _bestByKeyScratch = new Dictionary<long, MsrWirelessEndpoint>(8);
        private static readonly Comparison<MsrWirelessEndpoint> DistanceComparison = (a, b) => a.DistanceMeters.CompareTo(b.DistanceMeters);

        /// <summary>
        /// Scans all active Hot-Swap Firewall Modules seated inside online 12U Racks within maxRange meters.
        /// Hidden (Stealth) networks are omitted unless includeHidden is true (used for manual Network ID lookup).
        /// </summary>
        public static List<MsrWirelessEndpoint> DiscoverWirelessNetworks(
            Vector3 origin, float maxRange = WirelessRangeMeters, bool includeHidden = false)
        {
            var results = new List<MsrWirelessEndpoint>();
            DiscoverWirelessNetworks(origin, maxRange, includeHidden, results);
            return results;
        }

        /// <summary>
        /// Caller-buffered zero-collection-allocation variant of <see cref="DiscoverWirelessNetworks(Vector3, float, bool)"/>
        /// for periodic handheld Tablet/HUD scans.
        /// </summary>
        public static void DiscoverWirelessNetworks(
            Vector3 origin, float maxRange, bool includeHidden, List<MsrWirelessEndpoint> results)
        {
            if (results == null) return;
            results.Clear();
            _bestByKeyScratch.Clear();

            foreach (MsrFirewallAppliance app in MsrFirewallAppliance.ActiveAppliances)
                ConsiderWirelessEndpoint(app, origin, maxRange, includeHidden);

            foreach (MsrFirewallModuleItem fw in MsrFirewallModuleItem.ActiveModules)
                ConsiderWirelessEndpoint(fw, origin, maxRange, includeHidden);

            foreach (var kv in _bestByKeyScratch)
                results.Add(kv.Value);
            _bestByKeyScratch.Clear();

            if (results.Count > 1)
                results.Sort(DistanceComparison);
        }

        private static void ConsiderWirelessEndpoint(
            IMsrFirewallEndpoint fw, Vector3 origin, float maxRange, bool includeHidden)
        {
            if (fw == null || fw.IsEndpointDestroyed) return;
            if (fw.IsDedicatedEnclave) return;
            if (!fw.WirelessEnabled) return;
            if (!includeHidden && fw.HideNetworkId) return;
            if (!fw.IsFirewallOnline(out MsrRack12U hostRack)) return;

            float dist = Vector3.Distance(origin, hostRack.Position);
            if (dist > maxRange) return;

            CableNetwork dataNet = hostRack.DataCableNetwork;
            // Deduplicate multiple Firewalls on the same Data Cable Network (or key by rack if standalone)
            long groupKey = dataNet != null ? dataNet.ReferenceId : -hostRack.ReferenceId;

            var ep = new MsrWirelessEndpoint
            {
                Firewall = fw,
                HostRack = hostRack,
                DataNetwork = dataNet,
                NetworkId = MsrFirewallModuleItem.SanitizeNetworkId(fw.MgmtNetworkId),
                HasPin = fw.HasPin,
                IsHidden = fw.HideNetworkId,
                DistanceMeters = dist,
                RackCount = CountRacksOnNetwork(dataNet, hostRack)
            };

            if (_bestByKeyScratch.TryGetValue(groupKey, out MsrWirelessEndpoint existing))
            {
                // Prefer dedicated 1U Firewall Appliance over legacy card, tie-breaking by lowest RefId
                bool candIsApp = fw is MsrFirewallAppliance;
                bool curIsApp = existing.Firewall is MsrFirewallAppliance;
                bool prefer = (candIsApp && !curIsApp) ||
                              (candIsApp == curIsApp && fw.FirewallRefId < existing.Firewall.FirewallRefId);
                if (prefer)
                {
                    ep.DistanceMeters = Mathf.Min(ep.DistanceMeters, existing.DistanceMeters);
                    _bestByKeyScratch[groupKey] = ep;
                }
                else
                {
                    existing.DistanceMeters = Mathf.Min(existing.DistanceMeters, dist);
                }
            }
            else
            {
                _bestByKeyScratch[groupKey] = ep;
            }
        }

        public static bool TryFindWirelessByNetworkId(
            Vector3 origin, string networkId, float maxRange, out MsrWirelessEndpoint match)
        {
            match = null;
            if (string.IsNullOrWhiteSpace(networkId)) return false;

            string query = networkId.Trim();
            List<MsrWirelessEndpoint> all = DiscoverWirelessNetworks(origin, maxRange, includeHidden: true);
            for (int i = 0; i < all.Count; i++)
            {
                if (string.Equals(all[i].NetworkId, query, StringComparison.OrdinalIgnoreCase))
                {
                    match = all[i];
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Checks whether a previously linked Wireless Firewall Module (or any online peer Firewall on the same
        /// Data Cable network) is still powered, wireless-enabled, and within range.
        /// </summary>
        public static bool CheckWirelessLink(
            Vector3 origin, IMsrFirewallEndpoint firewall, float maxRange, out MsrRack12U hostRack, out float distanceMeters)
        {
            hostRack = null;
            distanceMeters = float.PositiveInfinity;
            if (firewall == null || firewall.IsEndpointDestroyed) return false;
            if (firewall.IsDedicatedEnclave) return false;
            if (!firewall.WirelessEnabled) return false;
            if (!firewall.IsFirewallOnline(out hostRack)) return false;

            distanceMeters = Vector3.Distance(origin, hostRack.Position);
            return distanceMeters <= maxRange;
        }

        private static int CountRacksOnNetwork(CableNetwork dataNet, MsrRack12U fallbackRack)
        {
            if (dataNet == null) return fallbackRack != null ? 1 : 0;
            List<Device> devices = dataNet.DataDeviceList;
            if (devices == null) return fallbackRack != null ? 1 : 0;

            int count = 0;
            for (int i = 0; i < devices.Count; i++)
            {
                if (devices[i] is MsrRack12U r && r != null && !r.IsBeingDestroyed)
                    count++;
            }
            return Math.Max(count, fallbackRack != null ? 1 : 0);
        }
    }

    /// <summary>
    /// Allows vanilla ItemLaptop to recognize ItemMsrRackControlMotherboard as a valid operable motherboard
    /// (vanilla Laptop.IsOperable hardcodes ProgrammableChipMotherboard || MapMotherboard).
    /// </summary>
    [HarmonyPatch(typeof(Laptop), nameof(Laptop.IsOperable), MethodType.Getter)]
    internal static class LaptopIsOperablePatch
    {
        [HarmonyPostfix]
        private static void Postfix(Laptop __instance, ref bool __result)
        {
            if (__result || __instance == null) return;
            if (__instance.CurrentMotherboard is MsrRackControlMotherboard &&
                __instance.Battery != null &&
                !__instance.Battery.IsEmpty)
            {
                __result = true;
            }
        }
    }

    /// <summary>
    /// Left-Clicking in open air (or any non-rack surface) while holding an open/powered vanilla Laptop
    /// equipped with Rack Control Motherboard opens the floating Datacenter Console for wireless roaming.
    /// Leaves Right-Click 100% untouched for vanilla Laptop open/close (power toggle)!
    /// </summary>
    [HarmonyPatch(typeof(InventoryManager), "UseItemOnSelf")]
    internal static class LaptopPrimaryUseOpenConsolePatch
    {
        [HarmonyPrepare]
        private static bool Prepare()
        {
            if (AccessTools.Method(typeof(InventoryManager), "UseItemOnSelf") != null)
                return true;
            Debug.LogWarning("[ModularServerRack] InventoryManager.UseItemOnSelf not found in this Stationeers build — skipping wireless laptop open-in-air patch.");
            return false;
        }

        [HarmonyPrefix]
        private static bool Prefix(Item item)
        {
            if (!(item is Laptop laptop)) return true;
            if (!(laptop.CurrentMotherboard is MsrRackControlMotherboard mobo)) return true;
            if (!KeyManager.GetMouseDown("Primary")) return true;
            if (MsrDatacenterConsole.IsOpen || MsrDatacenterConsole.ClosedRecently) return true;

            if (InventoryManager.ActiveHandSlot == null || InventoryManager.ActiveHandSlot.Get() != laptop)
                return true;

            if (laptop.OnOff && laptop.Powered)
            {
                MsrDatacenterConsole.OpenFromLaptop(mobo, initialTab: mobo.DefaultConsoleTab);
                return false;
            }
            return true;
        }
    }
}
