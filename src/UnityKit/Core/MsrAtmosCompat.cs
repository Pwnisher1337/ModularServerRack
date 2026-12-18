using System;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;

namespace ModularServerRack
{
    /// <summary>
    /// Binary-ABI-safe bridge for <see cref="AtmosphericsController.SampleGlobalAtmosphere"/>.
    /// Stationeers hotfix v0.2.6437.27829 added an optional <c>bool allowCrewModules = true</c>
    /// parameter, which breaks direct IL calls compiled against older (or rolled-back) game builds.
    /// Binding an open-instance delegate once in the static constructor keeps hot-path overhead
    /// zero-allocation and thread-safe across both Unity main-thread audio and atmospheric worker ticks.
    /// </summary>
    internal static class MsrAtmosCompat
    {
        private static readonly Func<AtmosphericsController, WorldGrid, bool, Atmosphere> _sampleWithCrewFlag;
        private static readonly Func<AtmosphericsController, WorldGrid, Atmosphere> _sampleLegacy;
        private static readonly MethodInfo _sampleFallbackMethod;
        private static readonly object[] _fallbackDefaults;

        static MsrAtmosCompat()
        {
            try
            {
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                Type ctrlType = typeof(AtmosphericsController);

                // 1. Hotfix v0.2.6437.27829+ signature: SampleGlobalAtmosphere(WorldGrid, bool allowCrewModules = true)
                MethodInfo m2 = ctrlType.GetMethod(
                    "SampleGlobalAtmosphere",
                    flags,
                    null,
                    new[] { typeof(WorldGrid), typeof(bool) },
                    null);
                if (m2 != null && m2.ReturnType == typeof(Atmosphere))
                {
                    _sampleWithCrewFlag = (Func<AtmosphericsController, WorldGrid, bool, Atmosphere>)
                        Delegate.CreateDelegate(
                            typeof(Func<AtmosphericsController, WorldGrid, bool, Atmosphere>),
                            null,
                            m2);
                    return;
                }

                // 2. Pre-hotfix / rolled-back signature: SampleGlobalAtmosphere(WorldGrid)
                MethodInfo m1 = ctrlType.GetMethod(
                    "SampleGlobalAtmosphere",
                    flags,
                    null,
                    new[] { typeof(WorldGrid) },
                    null);
                if (m1 != null && m1.ReturnType == typeof(Atmosphere))
                {
                    _sampleLegacy = (Func<AtmosphericsController, WorldGrid, Atmosphere>)
                        Delegate.CreateDelegate(
                            typeof(Func<AtmosphericsController, WorldGrid, Atmosphere>),
                            null,
                            m1);
                    return;
                }

                // 3. Future-proof fallback: any SampleGlobalAtmosphere(WorldGrid, <optional...>) overload
                foreach (MethodInfo m in ctrlType.GetMethods(flags))
                {
                    if (!string.Equals(m.Name, "SampleGlobalAtmosphere", StringComparison.Ordinal))
                        continue;
                    if (m.ReturnType != typeof(Atmosphere))
                        continue;

                    ParameterInfo[] parms = m.GetParameters();
                    if (parms.Length < 1 || parms[0].ParameterType != typeof(WorldGrid))
                        continue;

                    bool allExtraOptional = true;
                    object[] defaults = new object[parms.Length];
                    for (int i = 1; i < parms.Length; i++)
                    {
                        if (!parms[i].IsOptional)
                        {
                            allExtraOptional = false;
                            break;
                        }
                        defaults[i] = parms[i].HasDefaultValue
                            ? parms[i].DefaultValue
                            : (parms[i].ParameterType.IsValueType ? Activator.CreateInstance(parms[i].ParameterType) : null);
                    }

                    if (allExtraOptional)
                    {
                        _sampleFallbackMethod = m;
                        _fallbackDefaults = defaults;
                        return;
                    }
                }
            }
            catch
            {
                // Keep all delegates null; SampleGlobalAtmosphere safely returns null rather than crashing the tick/frame.
            }
        }

        public static Atmosphere SampleGlobalAtmosphere(
            AtmosphericsController controller,
            WorldGrid grid,
            bool allowCrewModules = true)
        {
            if (controller == null)
                return null;

            if (_sampleWithCrewFlag != null)
                return _sampleWithCrewFlag(controller, grid, allowCrewModules);

            if (_sampleLegacy != null)
                return _sampleLegacy(controller, grid);

            if (_sampleFallbackMethod != null)
            {
                object[] args = (object[])_fallbackDefaults.Clone();
                args[0] = grid;
                if (args.Length > 1 && args[1] is bool)
                    args[1] = allowCrewModules;
                return _sampleFallbackMethod.Invoke(controller, args) as Atmosphere;
            }

            return null;
        }
    }
}
