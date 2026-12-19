using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.Networks;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Pipes;
using ModularServerRack.UI;
using Networks;
using Objects.Electrical;
using Objects.LandingPads;
using Trading;
using UnityEngine;
using Weather;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Discovers wired Stationeers <see cref="LandingPadCenter"/> structures on a Data Cable network,
    /// checks exact vanilla pad footprints (3x3 / 5x5 / 6x6), evaluates breathable hangar atmospheres
    /// using Stationeers' own <see cref="Chemistry.Limits"/> formula, and inspects connected
    /// <see cref="VendingMachine"/> / <see cref="VendingMachineRefrigerated"/> slots and gas connectors.
    /// </summary>
    internal static class MsrLandingPadScanner
    {
        private static readonly Vector2 SizeSmall  = new Vector2(3f, 3f);
        private static readonly Vector2 SizeMedium = new Vector2(5f, 5f);
        private static readonly Vector2 SizeLarge  = new Vector2(6f, 6f);

        public static void CapturePadsForCableNetwork(
            CableNetwork dataCableNetwork,
            List<MsrLandingPadSnapshot> outPads)
        {
            if (outPads == null) return;
            outPads.Clear();
            if (MsrUiRuntime.IsPreviewMode || dataCableNetwork == null) return;

            var allPadNets = LandingPadNetwork.AllLandingPadNetworks;
            if (allPadNets == null || allPadNets.Count == 0) return;

            for (int i = 0; i < allPadNets.Count; i++)
            {
                LandingPadNetwork padNet = allPadNets[i];
                if (padNet == null || padNet.StructureList == null) continue;

                LandingPadCenter center = padNet.LandingPadCenter;
                if (center == null || center.IsBeingDestroyed) continue;

                bool onSameDataNet = false;
                bool hasGasConn = false;
                for (int s = 0; s < padNet.StructureList.Count; s++)
                {
                    INetworkedStructure st = padNet.StructureList[s];
                    if (st == null) continue;
                    if (st is LandingPadDataPowerConnection conn && conn.DataCableNetwork == dataCableNetwork)
                        onSameDataNet = true;
                    if (st is LandingPadGas || st is LandingPadTankConnector)
                        hasGasConn = true;
                }

                if (!onSameDataNet) continue;

                outPads.Add(CaptureSinglePad(center, padNet, hasGasConn));
            }

            outPads.Sort((a, b) =>
            {
                int cmp = string.Compare(a.PadName, b.PadName, StringComparison.OrdinalIgnoreCase);
                return cmp != 0 ? cmp : a.PadCenterRefId.CompareTo(b.PadCenterRefId);
            });
        }

        public static LandingPadCenter FindPadCenterByRefId(long padCenterRefId)
        {
            if (MsrUiRuntime.IsPreviewMode || padCenterRefId == 0L) return null;
            var allPadNets = LandingPadNetwork.AllLandingPadNetworks;
            if (allPadNets == null) return null;
            for (int i = 0; i < allPadNets.Count; i++)
            {
                LandingPadCenter c = allPadNets[i]?.LandingPadCenter;
                if (c != null && !c.IsBeingDestroyed && c.ReferenceId == padCenterRefId)
                    return c;
            }
            return null;
        }

        public static MsrLandingPadSnapshot CaptureSinglePad(LandingPadCenter center)
        {
            if (center == null || center.IsBeingDestroyed) return null;
            LandingPadNetwork padNet = center.LandingPadNetwork;
            bool hasGasConn = false;
            if (padNet?.StructureList != null)
            {
                for (int s = 0; s < padNet.StructureList.Count; s++)
                {
                    INetworkedStructure st = padNet.StructureList[s];
                    if (st is LandingPadGas || st is LandingPadTankConnector)
                    {
                        hasGasConn = true;
                        break;
                    }
                }
            }
            return CaptureSinglePad(center, padNet, hasGasConn);
        }

        private static MsrLandingPadSnapshot CaptureSinglePad(
            LandingPadCenter center,
            LandingPadNetwork padNet,
            bool hasGasConn)
        {
            var snap = new MsrLandingPadSnapshot
            {
                PadCenterRefId = center.ReferenceId,
                PadName = string.IsNullOrWhiteSpace(center.DisplayName) ? $"Landing Pad #{center.ReferenceId}" : center.DisplayName,
                IsPowered = center.OnOff,
                HasPadError = center.Error != 0,
                IsCompleted = center.IsStructureCompleted && (padNet == null || padNet.IsCompleted()),
                HasGasConnector = hasGasConn
            };

            // Determine max supported pad size using vanilla LandingPadCenter.CheckPadSize
            if (center.CheckPadSize(SizeLarge))
                snap.MaxPadSize = MsrPadSizeTier.Large;
            else if (center.CheckPadSize(SizeMedium))
                snap.MaxPadSize = MsrPadSizeTier.Medium;
            else if (center.CheckPadSize(SizeSmall))
                snap.MaxPadSize = MsrPadSizeTier.Small;
            else
                snap.MaxPadSize = MsrPadSizeTier.None;

            snap.HasTaxiThreshold = center.GetTaxiThresholdPiece(out _);
            snap.IsStormBlocked = WeatherManager.IsWeatherEventRunning && !snap.HasTaxiThreshold;

            // Evaluate exact vanilla breathable human atmosphere requirement at pad center
            EvaluateAtmosphere(
                center,
                out snap.IsBreathableHangar,
                out snap.PressureKpa,
                out snap.TemperatureC,
                out snap.OxygenKpa,
                out snap.ToxinsKpa,
                out snap.AtmosphereNote);

            snap.HangarControlEnabled = MsrTradingEngine.GetPadHangarControl(
                center.ReferenceId,
                defaultIfUnset: snap.HasTaxiThreshold || snap.IsBreathableHangar);

            // Count connected powered VendingMachine / VendingMachineRefrigerated free tradable slots
            if (padNet != null)
            {
                List<ITradableInventory> vendors = padNet.GetVendorsOnNetwork();
                if (vendors != null)
                {
                    for (int v = 0; v < vendors.Count; v++)
                    {
                        ITradableInventory inv = vendors[v];
                        if (inv == null) continue;
                        bool isRefrig = inv is VendingMachineRefrigerated;
                        int free = 0;
                        int total = 0;
                        List<Slot> slots = inv.GetSlots();
                        if (slots != null)
                        {
                            for (int si = 0; si < slots.Count; si++)
                            {
                                Slot sl = slots[si];
                                if (sl == null || !inv.IsSlotTradable(sl)) continue;
                                total++;
                                if (sl.IsEmpty()) free++;
                            }
                        }
                        if (isRefrig)
                        {
                            snap.RefrigeratedVendingCount++;
                            snap.RefrigeratedFreeSlots += free;
                            snap.RefrigeratedTotalSlots += total;
                        }
                        else
                        {
                            snap.StandardVendingCount++;
                            snap.StandardFreeSlots += free;
                            snap.StandardTotalSlots += total;
                        }
                    }
                }

                if (padNet.Atmosphere != null)
                    snap.PadPipePressureKpa = padNet.Atmosphere.PressureGassesAndLiquids.ToFloat();
            }

            // Check live occupancy (vanilla trader vs active MSR freight shuttle)
            MsrFreightDelivery activeDel = MsrTradingEngine.FindActiveDeliveryForPad(center.ReferenceId);
            if (activeDel != null)
            {
                snap.ActiveMsrDeliveryId = activeDel.DeliveryId;
                snap.BusyReason = $"MSR Freight #{activeDel.DeliveryId} ({activeDel.FactionName})";
            }
            else if (center.CurrentTradingContact != null || (center.Shuttle != null && !MsrTradingEngine.OwnsShuttle(center.Shuttle)))
            {
                snap.HasVanillaTrader = true;
                snap.BusyReason = center.CurrentTradingContact != null
                    ? $"Vanilla Trader ({center.CurrentTradingContact.DisplayName})"
                    : "Vanilla Shuttle On Pad";
            }

            return snap;
        }

        public static void EvaluateAtmosphere(
            LandingPadCenter center,
            out bool isBreathable,
            out float pressureKpa,
            out float tempC,
            out float o2Kpa,
            out float toxinsKpa,
            out string note)
        {
            isBreathable = false;
            pressureKpa = 0f;
            tempC = -273.15f;
            o2Kpa = 0f;
            toxinsKpa = 0f;
            note = "Vacuum";

            if (MsrUiRuntime.IsPreviewMode || center == null) return;
            Atmosphere atmos = MsrAtmosCompat.SampleGlobalAtmosphere(AtmosphericsController.World, center.WorldGrid);
            if (atmos == null)
            {
                note = "Vacuum (0 kPa)";
                return;
            }

            pressureKpa = atmos.PressureGasses.ToFloat();
            tempC = atmos.Temperature.ToFloat() - 273.15f;
            o2Kpa = atmos.PartialPressureO2.ToFloat();
            toxinsKpa = atmos.PartialPressureHumanToxins.ToFloat();

            bool pressOk = atmos.PressureGasses > Chemistry.Limits.PressureMinimumSafe &&
                           atmos.PressureGasses < Chemistry.Limits.PressureMaximumSafe;
            bool tempOk = atmos.Temperature > Chemistry.Temperature.ZeroDegrees &&
                          atmos.Temperature < Chemistry.Temperature.FiftyDegrees;
            bool o2Ok = atmos.PartialPressureO2 > Chemistry.MinimumOxygenPartialPressure;
            bool toxOk = atmos.PartialPressureHumanToxins < Entity.ToxicPartialPressureForWarning;

            isBreathable = pressOk && tempOk && o2Ok && toxOk;
            if (isBreathable)
            {
                note = $"Breathable OK ({pressureKpa:F0} kPa · {tempC:F0}°C · {o2Kpa:F0} kPa O2)";
            }
            else if (pressureKpa < 1f)
            {
                note = "Vacuum (unpressurized pad)";
            }
            else if (!pressOk)
            {
                note = $"Unsafe pressure ({pressureKpa:F0} kPa — need 20–200 kPa)";
            }
            else if (!tempOk)
            {
                note = $"Temp out of range ({tempC:F0}°C — need 0–50°C)";
            }
            else if (!o2Ok)
            {
                note = $"Insufficient O2 ({o2Kpa:F1} kPa — need breathable O2)";
            }
            else
            {
                note = $"Toxic gas present ({toxinsKpa:F1} kPa toxins)";
            }
        }

        /// <summary>
        /// Finds the next empty tradable slot on the pad's Data Cable network.
        /// When <paramref name="requireRefrigerated"/> is true, ONLY <see cref="VendingMachineRefrigerated"/>
        /// slots are accepted (enforcing cold-chain storage for Agrizero bio-cargo).
        /// Otherwise prefers standard Vending Machines first so refrigerated slots stay reserved!
        /// </summary>
        public static Slot FindNextFreeVendorSlot(LandingPadCenter center, bool requireRefrigerated)
        {
            if (center?.LandingPadNetwork == null) return null;
            List<ITradableInventory> vendors = center.LandingPadNetwork.GetVendorsOnNetwork();
            if (vendors == null || vendors.Count == 0) return null;

            // Pass 1: exact preferred class (Refrigerated if required; Standard otherwise)
            for (int v = 0; v < vendors.Count; v++)
            {
                ITradableInventory inv = vendors[v];
                if (inv == null) continue;
                bool isRefrig = inv is VendingMachineRefrigerated;
                if (requireRefrigerated != isRefrig) continue;

                Slot found = FindFirstEmptyTradableSlot(inv);
                if (found != null) return found;
            }

            if (requireRefrigerated)
                return null;

            // Pass 2: standard cargo may spill into Refrigerated Vending Machines if all standard ones are full
            for (int v = 0; v < vendors.Count; v++)
            {
                ITradableInventory inv = vendors[v];
                if (inv == null || !(inv is VendingMachineRefrigerated)) continue;
                Slot found = FindFirstEmptyTradableSlot(inv);
                if (found != null) return found;
            }

            return null;
        }

        private static Slot FindFirstEmptyTradableSlot(ITradableInventory inv)
        {
            List<Slot> slots = inv.GetSlots();
            if (slots == null) return null;
            for (int i = 0; i < slots.Count; i++)
            {
                Slot sl = slots[i];
                if (sl != null && inv.IsSlotTradable(sl) && sl.IsEmpty())
                    return sl;
            }
            return null;
        }
    }
}
