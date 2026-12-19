using Assets.Scripts.Atmospherics;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    public enum MsrThermalStatus
    {
        Offline     = 0,
        Nominal     = 1, // < 45 C  (100% perf)
        Warm        = 2, // 45-60 C (100% perf, Amber LED warning)
        Throttling  = 3, // 60-75 C (100% -> 40% perf, Amber LED warning)
        Shutdown    = 4, // > 75 C  (0% perf until cooled < 60 C, Red + Amber LEDs)
        NoRoom      = 5, // Not inside an enclosed sealed Room (outdoors / breached -> 0% perf)
        LowPressure = 6  // Below 20 kPa safety interlock (recovers >= 22 kPa -> 0% perf)
    }

    /// <summary>
    /// Live per-Rack electrical power and Stationeers room-atmosphere thermal &amp; environmental simulation.
    ///   - Enforces placement inside an enclosed sealed Stationeers Room (prevents outdoor cooling exploits).
    ///   - Enforces a minimum 20 kPa atmospheric pressure interlock (recovers at 22 kPa) so racks cannot run in
    ///     vacuum or ultra-thin atmospheres (e.g. Mars 2 kPa).
    ///   - Models punishing low-pressure convective cooling: 80+ kPa = 100% cooling; 50–80 kPa drops linearly to 40%;
    ///     20–50 kPa collapses quadratically down to 7%, rapidly throttling &amp; shutting down loaded racks.
    /// </summary>
    public sealed class MsrRackThermalState
    {
        public const float WarmTempC              = 45f;
        public const float ThrottleTempC          = 60f;
        public const float ShutdownTempC          = 75f;
        public const float RecoveryTempC          = 60f;

        public const float FullConvectionKpa      = 80f;
        public const float LowPressureWarnKpa     = 50f;
        public const float MinOperatingPressureKpa = 20f;
        public const float PressureRecoveryKpa    = 22f;
        public const float VacuumThresholdKpa     = MinOperatingPressureKpa;
        public const float VacuumMinConvEff       = 0.008f;

        // Thermal rise per Watt at full >=80 kPa forced-air convection (~+24.8 C on a maxed 4.5 kW AI rack)
        private const float FullAirRisePerWatt    = 0.0055f;
        // First-order thermal response time constants (seconds)
        private const float HeatingTauAirSec      = 22f;
        private const float HeatingTauThinSec     = 12f;
        private const float CoolingTauAirSec      = 20f;
        private const float CoolingTauVacSec      = 150f;

        public float ChassisTempC { get; private set; } = 20f;
        public float AmbientTempC { get; private set; } = 20f;
        public float AmbientPressureKpa { get; private set; } = 101.3f;
        public float ConvectionEfficiency { get; private set; } = 1f;
        public bool IsInSealedRoom { get; private set; } = true;
        public bool IsLowPressureShutdown { get; private set; }

        /// <summary>
        /// Current workload utilization factor (0 = idle, 1 = 100% busy). Driven by Phase 2B Hypervisor.
        /// </summary>
        public float LoadFactor { get; set; } = 0f;

        public float IdleWatts { get; private set; } = MsrHardwareSpecs.RackBaseIdleWatts;
        public float PeakLoadWatts { get; private set; } = MsrHardwareSpecs.RackBaseIdleWatts;
        public float CurrentWatts { get; private set; } = MsrHardwareSpecs.RackBaseIdleWatts;

        public float PerformanceScale { get; private set; } = 1f;
        public MsrThermalStatus Status { get; private set; } = MsrThermalStatus.Offline;
        public bool IsThermalShutdown { get; private set; }
        public bool IsEnvironmentFault => !IsInSealedRoom || IsLowPressureShutdown;
        /// <summary>True whenever overheat, outdoor/breached room, or &lt;20 kPa low-pressure interlock halts mounted servers.</summary>
        public bool IsHalted => IsThermalShutdown || !IsInSealedRoom || IsLowPressureShutdown;
        public int MountedServerCount { get; private set; }
        public bool HasInitializedTemp { get; private set; }

        public void RestoreSavedState(float savedTempC, bool thermalShutdown)
        {
            ChassisTempC = Mathf.Clamp(savedTempC, -200f, 300f);
            IsThermalShutdown = thermalShutdown;
            HasInitializedTemp = true;
        }

        public void ApplyNetworkState(
            bool hasInit, float chassisTempC, float ambientTempC, float ambientPressureKpa,
            float convEff, bool sealedRoom, bool lowPressShutdown, bool thermalShutdown,
            float loadFactor, float currentWatts, float perfScale, MsrThermalStatus status)
        {
            HasInitializedTemp = hasInit;
            ChassisTempC = chassisTempC;
            AmbientTempC = ambientTempC;
            AmbientPressureKpa = ambientPressureKpa;
            ConvectionEfficiency = convEff;
            IsInSealedRoom = sealedRoom;
            IsLowPressureShutdown = lowPressShutdown;
            IsThermalShutdown = thermalShutdown;
            LoadFactor = loadFactor;
            CurrentWatts = currentWatts;
            PerformanceScale = perfScale;
            Status = status;
        }

        /// <summary>
        /// Recalculates IdleWatts, PeakLoadWatts, and CurrentWatts from the Rack's mounted hardware.
        /// Safe to call anytime servers/parts are added or removed.
        /// </summary>
        public void RecalculatePower(MsrRack12U rack)
        {
            MsrRackCapacity cap = MsrHardwareSpecs.ComputeRackCapacity(rack);
            ApplyPowerFromCapacity(rack, in cap);
        }

        internal void ApplyPowerFromCapacity(MsrRack12U rack, in MsrRackCapacity cap)
        {
            IdleWatts = cap.IdleWatts;
            PeakLoadWatts = cap.PeakLoadWatts;
            MountedServerCount = cap.ManagedServerCount + cap.NetworkChassisCount;
            UpdateCurrentWatts(rack);
        }

        internal void SyncCachedHardwareWatts(MsrRack12U rack, float idleWatts, float peakLoadWatts, int mountedServerCount)
        {
            IdleWatts = idleWatts;
            PeakLoadWatts = peakLoadWatts;
            MountedServerCount = mountedServerCount;
            UpdateCurrentWatts(rack);
        }

        /// <summary>
        /// Zero-scan, thread-safe live Watt update using cached IdleWatts &amp; PeakLoadWatts.
        /// Used on the 0.5 s atmospheric worker thread so OnAtmosphericTick never rescans rack slots.
        /// </summary>
        public void UpdateCurrentWatts(MsrRack12U rack)
        {
            if (ReferenceEquals(rack, null) || !rack.IsStructureCompleted || !rack.OnOff)
            {
                CurrentWatts = 0f;
                return;
            }

            // In protective Thermal Shutdown or Environmental Fault (No Room / Low Pressure), drop servers to cabinet standby
            if (IsHalted)
            {
                CurrentWatts = MsrHardwareSpecs.RackBaseIdleWatts;
                return;
            }

            float load = Mathf.Clamp01(LoadFactor);
            CurrentWatts = Mathf.Lerp(IdleWatts, PeakLoadWatts, load);
        }

        /// <summary>
        /// Steps the Rack's thermal &amp; environmental interlock model on Stationeers' 0.5-second atmospheric tick.
        /// Note: Device.OnAtmosphericTick() handles injecting CurrentWatts * EnergyToHeatRatio
        /// Joules into WorldAtmosphere automatically!
        /// </summary>
        public void StepAtmosphereTick(MsrRack12U rack, float dtSeconds)
        {
            if (ReferenceEquals(rack, null) || rack.IsCursor) return;

            SampleRoomAtmosphere(rack);
            if (!HasInitializedTemp)
            {
                ChassisTempC = AmbientTempC;
                HasInitializedTemp = true;
            }

            // Hard low-pressure interlock below 20 kPa (with 22 kPa hysteresis to prevent flickering)
            if (IsLowPressureShutdown)
            {
                if (AmbientPressureKpa >= PressureRecoveryKpa)
                    IsLowPressureShutdown = false;
            }
            else if (AmbientPressureKpa < MinOperatingPressureKpa)
            {
                IsLowPressureShutdown = true;
            }

            bool isOnline = rack.IsEffectivelyPowered;
            float activeHeatWatts = isOnline ? CurrentWatts : 0f;

            // Punishing convective airflow curve:
            //   >= 80 kPa : 100% nominal cooling
            //   50..80 kPa: linear drop 100% -> 40%
            //   20..50 kPa: steep quadratic collapse 40% -> 7% (severe heating under load!)
            //   <  20 kPa : near-vacuum starvation 7% -> 0.8% (plus hard interlock halts servers)
            if (AmbientPressureKpa >= FullConvectionKpa)
            {
                ConvectionEfficiency = 1.0f;
            }
            else if (AmbientPressureKpa >= LowPressureWarnKpa)
            {
                float t = (AmbientPressureKpa - LowPressureWarnKpa) / (FullConvectionKpa - LowPressureWarnKpa);
                ConvectionEfficiency = Mathf.Lerp(0.40f, 1.0f, t);
            }
            else if (AmbientPressureKpa >= MinOperatingPressureKpa)
            {
                float t = (AmbientPressureKpa - MinOperatingPressureKpa) / (LowPressureWarnKpa - MinOperatingPressureKpa);
                ConvectionEfficiency = Mathf.Lerp(0.07f, 0.40f, t * t);
            }
            else
            {
                float t = Mathf.Clamp01(AmbientPressureKpa / MinOperatingPressureKpa);
                ConvectionEfficiency = Mathf.Lerp(VacuumMinConvEff, 0.07f, t * t);
            }

            // Below 20 kPa, thin gas can barely conduct heat to freezing ambient air — radiative sink shifts toward +20 C
            float effectiveSinkC = AmbientPressureKpa >= MinOperatingPressureKpa
                ? AmbientTempC
                : Mathf.Lerp(20f, AmbientTempC, Mathf.Clamp01(AmbientPressureKpa / MinOperatingPressureKpa));

            // Equilibrium chassis temperature: effective ambient sink + internal heat rise inversely scaled by airflow
            float targetTempC = effectiveSinkC;
            if (activeHeatWatts > 0.1f)
            {
                float riseC = (activeHeatWatts * FullAirRisePerWatt) / Mathf.Max(VacuumMinConvEff, ConvectionEfficiency);
                targetTempC = Mathf.Min(effectiveSinkC + riseC, 180f);
            }

            float heatTau = Mathf.Lerp(HeatingTauThinSec, HeatingTauAirSec, ConvectionEfficiency);
            float tau = targetTempC > ChassisTempC
                ? heatTau
                : Mathf.Lerp(CoolingTauVacSec, CoolingTauAirSec, ConvectionEfficiency);
            float alpha = 1f - Mathf.Exp(-Mathf.Max(0.05f, dtSeconds) / Mathf.Max(1f, tau));
            ChassisTempC = Mathf.Clamp(Mathf.Lerp(ChassisTempC, targetTempC, alpha), -270f, 300f);

            EvaluateStatus(isOnline);
            UpdateCurrentWatts(rack);
        }

        public void EvaluateStatus(bool isOnline)
        {
            if (!isOnline)
            {
                // Keep IsThermalShutdown latched only if still hot above recovery threshold
                if (ChassisTempC < RecoveryTempC)
                    IsThermalShutdown = false;
                Status = MsrThermalStatus.Offline;
                PerformanceScale = 0f;
                return;
            }

            if (IsThermalShutdown)
            {
                if (ChassisTempC < RecoveryTempC)
                    IsThermalShutdown = false;
            }
            else if (ChassisTempC >= ShutdownTempC)
            {
                IsThermalShutdown = true;
            }

            if (!IsInSealedRoom)
            {
                Status = MsrThermalStatus.NoRoom;
                PerformanceScale = 0f;
            }
            else if (IsLowPressureShutdown)
            {
                Status = MsrThermalStatus.LowPressure;
                PerformanceScale = 0f;
            }
            else if (IsThermalShutdown)
            {
                Status = MsrThermalStatus.Shutdown;
                PerformanceScale = 0f;
            }
            else if (ChassisTempC >= ThrottleTempC)
            {
                Status = MsrThermalStatus.Throttling;
                float t = Mathf.Clamp01((ChassisTempC - ThrottleTempC) / (ShutdownTempC - ThrottleTempC));
                PerformanceScale = Mathf.Lerp(1.0f, 0.40f, t);
            }
            else if (ChassisTempC >= WarmTempC)
            {
                Status = MsrThermalStatus.Warm;
                PerformanceScale = 1.0f;
            }
            else
            {
                Status = MsrThermalStatus.Nominal;
                PerformanceScale = 1.0f;
            }
        }

        private void SampleRoomAtmosphere(MsrRack12U rack)
        {
            Atmosphere atm = rack.SampleRackAtmosphere();
            IsInSealedRoom = rack.IsInsideSealedRoom(atm);

            if (atm == null)
            {
                AmbientPressureKpa = 0f;
                AmbientTempC = HasInitializedTemp ? AmbientTempC : 20f;
                return;
            }

            float pressure = (float)atm.PressureGassesAndLiquids.ToDouble();
            AmbientPressureKpa = float.IsNaN(pressure) || float.IsInfinity(pressure) ? 0f : Mathf.Max(0f, pressure);

            if (AmbientPressureKpa > 0.05f)
            {
                float kelvin = (float)atm.Temperature.ToDouble();
                if (!float.IsNaN(kelvin) && !float.IsInfinity(kelvin) && kelvin > 1f)
                    AmbientTempC = Mathf.Clamp(kelvin - 273.15f, -270f, 1000f);
            }
            else
            {
                // Hard vacuum: radiative ambient sink ~20 C fallback
                AmbientTempC = 20f;
            }
        }
    }
}
