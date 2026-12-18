using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using ImGuiNET;
using ModularServerRack.Simulation;
using ModularServerRack.UI;
using UnityEngine;

namespace ModularServerRack.UiPreview
{
    internal static class Program
    {
        private static readonly List<string> _searchDirs = new List<string>();
        private static string _libConstructPath = string.Empty;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetDllDirectory(string lpPathName);

        [STAThread]
        public static int Main(string[] args)
        {
            // Match Stationeers/Unity invariant/en-US numeric formatting (commas for thousands, dot for decimals)
            CultureInfo enUs = CultureInfo.GetCultureInfo("en-US");
            CultureInfo.DefaultThreadCurrentCulture = enUs;
            CultureInfo.DefaultThreadCurrentUICulture = enUs;
            Thread.CurrentThread.CurrentCulture = enUs;
            Thread.CurrentThread.CurrentUICulture = enUs;

            try
            {
                string stationeersDir = ResolveStationeersDir(args);
                string managedDir = Path.Combine(stationeersDir, "rocketstation_Data", "Managed");
                string pluginsDir = Path.Combine(stationeersDir, "rocketstation_Data", "Plugins", "x86_64");
                string bepCoreDir = Path.Combine(stationeersDir, "BepInEx", "core");
                string slpDir = Path.Combine(stationeersDir, "BepInEx", "plugins", "StationeersLaunchPad");

                if (!Directory.Exists(managedDir))
                {
                    Console.Error.WriteLine($"[UiPreview] Stationeers Managed folder not found: {managedDir}");
                    Console.Error.WriteLine("  Pass --stationeers-dir <path> or set STATIONEERS_DIR.");
                    return 2;
                }

                if (!File.Exists(Path.Combine(pluginsDir, "cimgui.dll")))
                {
                    Console.Error.WriteLine($"[UiPreview] Native cimgui.dll not found under: {pluginsDir}");
                    return 2;
                }

                // Wire native DLL directory (for cimgui.dll) & managed assembly resolution BEFORE any ImGui/Mod types JIT
                SetDllDirectory(pluginsDir);
                _searchDirs.Add(managedDir);
                if (Directory.Exists(bepCoreDir)) _searchDirs.Add(bepCoreDir);
                if (Directory.Exists(slpDir)) _searchDirs.Add(slpDir);
                _libConstructPath = ReadAssemblyMetadata("LibConstructDll") ?? string.Empty;

                AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;

                return RunApp(args);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[UiPreview] Fatal error: {ex}");
                return 1;
            }
        }

        private static string ResolveStationeersDir(string[] args)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], "--stationeers-dir", StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            }

            string env = Environment.GetEnvironmentVariable("STATIONEERS_DIR");
            if (!string.IsNullOrWhiteSpace(env) && Directory.Exists(env))
                return env;

            string meta = ReadAssemblyMetadata("StationeersDir");
            if (!string.IsNullOrWhiteSpace(meta) && Directory.Exists(meta))
                return meta;

            return @"G:\SteamLibrary\steamapps\common\Stationeers";
        }

        private static string ReadAssemblyMetadata(string key)
        {
            object[] attrs = Assembly.GetExecutingAssembly().GetCustomAttributes(typeof(AssemblyMetadataAttribute), false);
            for (int i = 0; i < attrs.Length; i++)
            {
                if (attrs[i] is AssemblyMetadataAttribute a && string.Equals(a.Key, key, StringComparison.Ordinal))
                    return a.Value;
            }
            return null;
        }

        private static Assembly OnAssemblyResolve(object sender, ResolveEventArgs e)
        {
            string simpleName = new AssemblyName(e.Name).Name;
            if (string.IsNullOrEmpty(simpleName)) return null;

            if (string.Equals(simpleName, "LibConstruct", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrEmpty(_libConstructPath) && File.Exists(_libConstructPath))
            {
                return Assembly.LoadFrom(_libConstructPath);
            }

            for (int i = 0; i < _searchDirs.Count; i++)
            {
                string cand = Path.Combine(_searchDirs[i], simpleName + ".dll");
                if (File.Exists(cand))
                    return Assembly.LoadFrom(cand);
            }
            return null;
        }

        private sealed class CaptureShot
        {
            public string FileName;
            public Action<MsrConsoleContext, PreviewScenarioState> Configure;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int RunApp(string[] args)
        {
            bool captureMode = false;
            string captureOutDir = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "preview_out", "ui"));
            PreviewScenarioKind scenarioKind = PreviewScenarioKind.MidGame_Blades_And_Labs;
            int width = 1600;
            int height = 920;
            bool creative = false;
            bool explicitSize = false;
            string tabFilter = null;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (string.Equals(a, "--capture", StringComparison.OrdinalIgnoreCase))
                {
                    captureMode = true;
                }
                else if (string.Equals(a, "--out", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    captureOutDir = Path.GetFullPath(args[++i]);
                }
                else if (string.Equals(a, "--scenario", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    if (!MockDatacenterScenarios.TryParseScenario(args[++i], out scenarioKind))
                    {
                        Console.Error.WriteLine($"[UiPreview] Unknown scenario '{args[i]}'. Valid: MidGame_Blades_And_Labs, Starter_Onboarding, Faults_And_Contention, Stress_50_Racks");
                        return 2;
                    }
                }
                else if (string.Equals(a, "--width", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    int.TryParse(args[++i], out width);
                    explicitSize = true;
                }
                else if (string.Equals(a, "--height", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    int.TryParse(args[++i], out height);
                    explicitSize = true;
                }
                else if (string.Equals(a, "--creative", StringComparison.OrdinalIgnoreCase))
                {
                    creative = true;
                }
                else if (string.Equals(a, "--tabs", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    tabFilter = args[++i];
                }
                else if (string.Equals(a, "--help", StringComparison.OrdinalIgnoreCase) || string.Equals(a, "-h", StringComparison.OrdinalIgnoreCase))
                {
                    PrintUsage();
                    return 0;
                }
            }

            if (captureMode && !explicitSize)
            {
                width = 1920;
                height = 1080;
            }

            var sw = Stopwatch.StartNew();
            int frameCount = 0;
            int exceptionCount = 0;
            string toastText = string.Empty;
            float toastExpireSec = 0f;
            bool liveTick = !captureMode;
            PreviewScenarioState scenario = null;

            using (var window = new NativeGlWindow(
                "MSR Datacenter Console — Offline UI Simulator",
                width, height,
                visible: !captureMode))
            {
                // Wire zero-Unity runtime seams
                MsrUiRuntime.IsPreviewMode = true;
                MsrUiRuntime.UnscaledTimeProvider = () => (float)sw.Elapsed.TotalSeconds;
                MsrUiRuntime.FrameCountProvider = () => frameCount;
                MsrUiRuntime.CursorVisibleProvider = () => true;
                MsrUiRuntime.ScreenWidthProvider = () => window.Width;
                MsrUiRuntime.ScreenHeightProvider = () => window.Height;
                MsrUiRuntime.IsCreativeProvider = () => creative;
                MsrUiRuntime.CarriedCreditCardsProvider = () => scenario != null ? scenario.CarriedCards : new List<MsrCarriedCreditCard>();
                MsrUiRuntime.ExceptionLogger = ex =>
                {
                    exceptionCount++;
                    Console.Error.WriteLine($"[UiPreview][EXCEPTION #{exceptionCount}] {ex}");
                };
                MsrUiRuntime.OnPreviewControlAction = label =>
                {
                    int hash = label != null ? label.IndexOf("##", StringComparison.Ordinal) : -1;
                    string clean = hash >= 0 ? label.Substring(0, hash) : (label ?? "Action");
                    toastText = $"Preview action intercepted: '{clean}' (no live Stationeers world attached)";
                    toastExpireSec = (float)sw.Elapsed.TotalSeconds + 3.5f;
                };

                MsrConsoleContext ctx = MsrDatacenterConsole.PreviewContext;
                scenario = MockDatacenterScenarios.LoadScenario(scenarioKind, ctx.Telemetry);
                MsrDatacenterConsole.ResetPreviewTabs();

                if (captureMode)
                {
                    return RunCaptureMode(window, ctx, scenario, captureOutDir, tabFilter, ref frameCount, ref exceptionCount);
                }

                // Interactive desktop simulator loop
                double lastSec = sw.Elapsed.TotalSeconds;
                float smoothMs = 16.6f;

                while (window.PumpEvents())
                {
                    double nowSec = sw.Elapsed.TotalSeconds;
                    float dt = (float)Math.Max(0.001, Math.Min(0.1, nowSec - lastSec));
                    lastSec = nowSec;
                    smoothMs = smoothMs * 0.90f + (dt * 1000f) * 0.10f;
                    frameCount++;

                    if (liveTick)
                        MockDatacenterScenarios.TickLivePreview(scenario, ctx.Telemetry, dt);

                    window.BeginFrame(dt);

                    bool takeManualShot = false;
                    DrawPreviewTopBar(
                        window, ctx, ref scenario, ref scenarioKind, ref creative, ref liveTick,
                        smoothMs, toastText, toastExpireSec, (float)nowSec, ref takeManualShot);

                    MsrDatacenterConsole.DrawPreviewFrame(
                        scenario.PrimarySnapshot,
                        scenario.LinkedSites,
                        topOffsetPx: 36f,
                        padPx: 6f);

                    if (takeManualShot)
                    {
                        window.EndFrameAndRender(swapBuffers: false);
                        string shotName = $"manual_{MockDatacenterScenarios.GetScenarioName(scenarioKind)}_{ctx.ActiveTab}_{DateTime.Now:HHmmss}.png";
                        string outPath = Path.Combine(captureOutDir, shotName);
                        window.CaptureFramebufferPng(outPath);
                        toastText = $"Saved PNG: {outPath}";
                        toastExpireSec = (float)sw.Elapsed.TotalSeconds + 4.5f;
                        // Still present frame cleanly
                        window.BeginFrame(1f / 60f);
                        bool dummy = false;
                        DrawPreviewTopBar(window, ctx, ref scenario, ref scenarioKind, ref creative, ref liveTick,
                            smoothMs, toastText, toastExpireSec, (float)sw.Elapsed.TotalSeconds, ref dummy);
                        MsrDatacenterConsole.DrawPreviewFrame(scenario.PrimarySnapshot, scenario.LinkedSites, topOffsetPx: 36f, padPx: 6f);
                        window.EndFrameAndRender(swapBuffers: true);
                    }
                    else
                    {
                        window.EndFrameAndRender(swapBuffers: true);
                    }

                    // Gentle 60 FPS cap to keep CPU/GPU cool while iterating
                    double frameMs = (sw.Elapsed.TotalSeconds - nowSec) * 1000.0;
                    if (frameMs < 14.0)
                        Thread.Sleep((int)(15.0 - frameMs));
                }

                return exceptionCount > 0 ? 1 : 0;
            }
        }

        private static int RunCaptureMode(
            NativeGlWindow window,
            MsrConsoleContext ctx,
            PreviewScenarioState scenario,
            string outDir,
            string tabFilter,
            ref int frameCount,
            ref int exceptionCount)
        {
            Directory.CreateDirectory(outDir);
            string firstCluster = scenario.PrimarySnapshot.Groups.Count > 0
                ? scenario.PrimarySnapshot.Groups[0].GroupName
                : string.Empty;

            var shots = new List<CaptureShot>
            {
                new CaptureShot
                {
                    FileName = "01_Overview.png",
                    Configure = (c, s) => c.SwitchTab(MsrConsoleTabId.Overview)
                },
                new CaptureShot
                {
                    FileName = "02_Hardware.png",
                    Configure = (c, s) =>
                    {
                        c.SwitchTab(MsrConsoleTabId.Hardware);
                        if (s.PrimarySnapshot.Racks.Count > 0)
                        {
                            // Prefer a rack containing a 4U Blade Enclosure if present
                            MsrRackSnapshot pick = s.PrimarySnapshot.Racks[0];
                            long pickUnit = 0L;
                            for (int r = 0; r < s.PrimarySnapshot.Racks.Count; r++)
                            {
                                MsrRackSnapshot rk = s.PrimarySnapshot.Racks[r];
                                for (int u = 0; u < rk.Units.Count; u++)
                                {
                                    if (rk.Units[u].Kind == MsrUnitKind.BladeChassis4U && rk.Units[u].Blades != null)
                                    {
                                        pick = rk;
                                        for (int b = 0; b < rk.Units[u].Blades.Length; b++)
                                        {
                                            if (rk.Units[u].Blades[b] != null)
                                            {
                                                pickUnit = rk.Units[u].Blades[b].ReferenceId;
                                                break;
                                            }
                                        }
                                        break;
                                    }
                                }
                                if (pickUnit != 0L) break;
                            }
                            c.InspectRack(pick.ReferenceId, pickUnit);
                        }
                    }
                },
                new CaptureShot
                {
                    FileName = "02b_Hardware_RackAssignPopup.png",
                    Configure = (c, s) =>
                    {
                        c.SwitchTab(MsrConsoleTabId.Hardware);
                        if (s.PrimarySnapshot.Racks.Count > 1)
                        {
                            MsrRackSnapshot mixedRack = s.PrimarySnapshot.Racks[1]; // RACK-A2 (Mixed: COM-NOGPU + Research-Lab)
                            c.InspectRack(mixedRack.ReferenceId);
                            c.HardwareAssignPopup.OpenForRack(s.PrimarySnapshot, mixedRack);
                        }
                        else if (s.PrimarySnapshot.Racks.Count > 0)
                        {
                            c.InspectRack(s.PrimarySnapshot.Racks[0].ReferenceId);
                            c.HardwareAssignPopup.OpenForRack(s.PrimarySnapshot, s.PrimarySnapshot.Racks[0]);
                        }
                    }
                },
                new CaptureShot
                {
                    FileName = "02c_Hardware_ComputeHost.png",
                    Configure = (c, s) =>
                    {
                        c.SwitchTab(MsrConsoleTabId.Hardware);
                        long bestRack = 0L, bestUnit = 0L;
                        int bestScore = -1;
                        for (int r = 0; r < s.PrimarySnapshot.Racks.Count; r++)
                        {
                            MsrRackSnapshot rk = s.PrimarySnapshot.Racks[r];
                            for (int u = 0; u < rk.Units.Count; u++)
                            {
                                MsrUnitSnapshot un = rk.Units[u];
                                if (un.IsCompute)
                                {
                                    int cv = Math.Max(un.HostedLiveCustVms, MsrHypervisorEngine.GetHostedLiveCustVms(un.ReferenceId));
                                    if (cv > bestScore) { bestScore = cv; bestRack = rk.ReferenceId; bestUnit = un.ReferenceId; }
                                }
                            }
                        }
                        if (bestRack != 0L)
                            c.InspectRack(bestRack, bestUnit);
                    }
                },
                new CaptureShot
                {
                    FileName = "03_MsrVe_Datacenter.png",
                    Configure = (c, s) =>
                    {
                        c.HardwareAssignPopup.Close();
                        c.SwitchTab(MsrConsoleTabId.MsrVe);
                        c.MsrVeSelection = new MsrVeTreeSelection
                        {
                            Kind = MsrVeNodeKind.DatacenterRoot,
                            SiteScopeId = s.PrimarySnapshot.ScopeId,
                            ClusterName = string.Empty
                        };
                    }
                },
                new CaptureShot
                {
                    FileName = "04_MsrVe_Cluster.png",
                    Configure = (c, s) =>
                    {
                        c.HostMigratePopup.Close();
                        if (!string.IsNullOrEmpty(firstCluster))
                            c.OpenCluster(firstCluster, MsrVeNodeKind.ClusterNodes, s.PrimarySnapshot.ScopeId);
                        else
                            c.OpenCluster(string.Empty, MsrVeNodeKind.SiteUnassigned, s.PrimarySnapshot.ScopeId);
                    }
                },
                new CaptureShot
                {
                    FileName = "04c_MsrVe_HostMigratePopup.png",
                    Configure = (c, s) =>
                    {
                        if (!string.IsNullOrEmpty(firstCluster))
                        {
                            c.OpenCluster(firstCluster, MsrVeNodeKind.ClusterNodes, s.PrimarySnapshot.ScopeId);
                            MsrGroupSnapshot grp = MsrConsoleContext.FindGroup(s.PrimarySnapshot, firstCluster);
                            if (grp != null)
                            {
                                MsrGroupMemberSnapshot best = default;
                                int bestCust = -1;
                                for (int i = 0; i < grp.Members.Count; i++)
                                {
                                    MsrGroupMemberSnapshot m = grp.Members[i];
                                    if (m.Unit == null || !m.Unit.IsCompute) continue;
                                    int cv = Math.Max(m.Unit.HostedLiveCustVms, MsrHypervisorEngine.GetHostedLiveCustVms(m.Unit.ReferenceId));
                                    if (cv > bestCust) { bestCust = cv; best = m; }
                                }
                                if (best.Unit != null)
                                    c.HostMigratePopup.Open(s.PrimarySnapshot, best.Rack, best.Unit);
                            }
                        }
                    }
                },
                new CaptureShot
                {
                    FileName = "04b_MsrVe_HardwareAssign.png",
                    Configure = (c, s) =>
                    {
                        c.HostMigratePopup.Close();
                        c.OpenCluster(string.Empty, MsrVeNodeKind.SiteUnassigned, s.PrimarySnapshot.ScopeId);
                    }
                },
                new CaptureShot
                {
                    FileName = "05_MsrVe_NetworkVlans.png",
                    Configure = (c, s) => c.OpenSiteNetwork(s.PrimarySnapshot.ScopeId, MsrSiteNetworkSubTab.VlansAndTraffic)
                },
                new CaptureShot
                {
                    FileName = "05b_MsrVe_Firewall.png",
                    Configure = (c, s) => c.OpenSiteNetwork(s.PrimarySnapshot.ScopeId, MsrSiteNetworkSubTab.FirewallAndSecurity)
                },
                new CaptureShot
                {
                    FileName = "05c_MsrVe_Tunnels.png",
                    Configure = (c, s) => c.OpenSiteNetwork(s.PrimarySnapshot.ScopeId, MsrSiteNetworkSubTab.MultiSiteTunnels)
                },
                new CaptureShot
                {
                    FileName = "06_Monitoring_Triage.png",
                    Configure = (c, s) => c.OpenMonitoring(MsrMonitoringSubTab.HealthAndTriage, string.Empty)
                },
                new CaptureShot
                {
                    FileName = "07_Monitoring_AllVms.png",
                    Configure = (c, s) => c.OpenMonitoringVms(MsrVmTriageFilter.All, string.Empty)
                },
                new CaptureShot
                {
                    FileName = "08_Monitoring_Telemetry.png",
                    Configure = (c, s) => c.OpenMonitoring(MsrMonitoringSubTab.TelemetryAndCapacity, string.Empty)
                },
                new CaptureShot
                {
                    FileName = "09_Contracts_Active.png",
                    Configure = (c, s) => c.OpenContracts(MsrContractsSubTab.Active)
                },
                new CaptureShot
                {
                    FileName = "10_Contracts_Offers.png",
                    Configure = (c, s) => c.OpenContracts(MsrContractsSubTab.Offers)
                },
                new CaptureShot
                {
                    FileName = "10b_Contracts_DeployBlank.png",
                    Configure = (c, s) =>
                    {
                        c.OpenContracts(MsrContractsSubTab.Offers);
                        MsrHypervisorEngine.EnsureOffersPopulated();
                        var offers = MsrHypervisorEngine.AvailableOffers;
                        if (offers.Count > 0)
                            c.ContractDeployPopup.Open(offers[0]);
                    }
                },
                new CaptureShot
                {
                    FileName = "10c_Contracts_DeploySelected.png",
                    Configure = (c, s) =>
                    {
                        c.OpenContracts(MsrContractsSubTab.Offers);
                        MsrHypervisorEngine.EnsureOffersPopulated();
                        var offers = MsrHypervisorEngine.AvailableOffers;
                        if (offers.Count > 0)
                        {
                            MsrContractOffer pick = offers[0];
                            string pickCluster = firstCluster;
                            for (int g = 0; g < s.PrimarySnapshot.Groups.Count; g++)
                            {
                                if (s.PrimarySnapshot.Groups[g].Role != MsrClusterRole.ResearchLab)
                                {
                                    pickCluster = s.PrimarySnapshot.Groups[g].GroupName;
                                    break;
                                }
                            }
                            c.ContractDeployPopup.OpenSeeded(pick, s.PrimarySnapshot.ScopeId, pickCluster, 1);
                        }
                    }
                },
                new CaptureShot
                {
                    FileName = "10d_Contracts_DeployNewVlan.png",
                    Configure = (c, s) =>
                    {
                        c.OpenContracts(MsrContractsSubTab.Offers);
                        MsrHypervisorEngine.EnsureOffersPopulated();
                        var offers = MsrHypervisorEngine.AvailableOffers;
                        if (offers.Count > 0)
                            c.ContractDeployPopup.OpenSeeded(offers[0], s.PrimarySnapshot.ScopeId, string.Empty, 0, openNewVlan: true);
                    }
                },
                new CaptureShot
                {
                    FileName = "11_Contracts_Market.png",
                    Configure = (c, s) => c.OpenContracts(MsrContractsSubTab.Reputation)
                },
                new CaptureShot
                {
                    FileName = "12_Research_TechTree.png",
                    Configure = (c, s) => c.OpenResearch(MsrResearchSubTab.TechTree)
                },
                new CaptureShot
                {
                    FileName = "13_Research_Labs.png",
                    Configure = (c, s) => c.OpenResearch(MsrResearchSubTab.Clusters)
                },
                new CaptureShot
                {
                    FileName = "14_MsrVe_BridgeHold.png",
                    Configure = (c, s) =>
                    {
                        if (s.PrimarySnapshot.Racks.Count >= 2)
                        {
                            long scA = s.PrimarySnapshot.ScopeId;
                            long scB = s.PrimarySnapshot.Racks[s.PrimarySnapshot.Racks.Count - 1].ReferenceId;
                            MsrSiteNetworkConfig cfgB = MsrHypervisorContext.GetOrCreateSiteNetworkConfig(scB);
                            cfgB.SiteNumber = 2;
                            cfgB.CustomSiteName = "Vault B";
                            cfgB.UpsertVlan(10, "Vault-Enclave", MsrVlanRoutingMode.AirGapEnclave, MsrVlanTenancyMode.SingleClientIsolated, 100);
                            MsrVeClusterConfig clB = MsrHypervisorContext.GetOrCreateClusterConfig(scB, "msr-01");
                            clB.Role = MsrClusterRole.ResearchLab;
                            clB.OvercommitRatio = 1;
                            MsrHypervisorContext.LastKnownScopeByRackId[scB] = scB;
                            for (int ri = 0; ri < s.PrimarySnapshot.Racks.Count - 1; ri++)
                                MsrHypervisorContext.LastKnownScopeByRackId[s.PrimarySnapshot.Racks[ri].ReferenceId] = scA;
                            s.PrimarySnapshot.SdnDiagnostics.OnlineFirewallCount = 2;
                            s.PrimarySnapshot.SdnDiagnostics.BridgedEstablishedScopes.Clear();
                            s.PrimarySnapshot.SdnDiagnostics.BridgedEstablishedScopes.Add(scA);
                            s.PrimarySnapshot.SdnDiagnostics.BridgedEstablishedScopes.Add(scB);
                            s.PrimarySnapshot.SdnDiagnostics.BridgedNetworksSummary =
                                MsrNetworkBridgeMergeService.BuildBridgedSummaryString(s.PrimarySnapshot.SdnDiagnostics.BridgedEstablishedScopes, s.PrimarySnapshot);
                        }
                        c.OpenSiteNetwork(s.PrimarySnapshot.ScopeId, MsrSiteNetworkSubTab.VlansAndTraffic);
                    }
                },
                new CaptureShot
                {
                    FileName = "15_Popup_NetworkMerge.png",
                    Configure = (c, s) =>
                    {
                        if (!s.PrimarySnapshot.SdnDiagnostics.HasPendingBridgeMerge && s.PrimarySnapshot.Racks.Count >= 2)
                        {
                            long scA = s.PrimarySnapshot.ScopeId;
                            long scB = s.PrimarySnapshot.Racks[s.PrimarySnapshot.Racks.Count - 1].ReferenceId;
                            MsrSiteNetworkConfig cfgB = MsrHypervisorContext.GetOrCreateSiteNetworkConfig(scB);
                            cfgB.SiteNumber = 2;
                            cfgB.CustomSiteName = "Vault B";
                            cfgB.UpsertVlan(10, "Vault-Enclave", MsrVlanRoutingMode.AirGapEnclave, MsrVlanTenancyMode.SingleClientIsolated, 100);
                            MsrVeClusterConfig clB = MsrHypervisorContext.GetOrCreateClusterConfig(scB, "msr-01");
                            clB.Role = MsrClusterRole.ResearchLab;
                            clB.OvercommitRatio = 1;
                            MsrHypervisorContext.LastKnownScopeByRackId[scB] = scB;
                            for (int ri = 0; ri < s.PrimarySnapshot.Racks.Count - 1; ri++)
                                MsrHypervisorContext.LastKnownScopeByRackId[s.PrimarySnapshot.Racks[ri].ReferenceId] = scA;
                            s.PrimarySnapshot.SdnDiagnostics.OnlineFirewallCount = 2;
                            s.PrimarySnapshot.SdnDiagnostics.BridgedEstablishedScopes.Clear();
                            s.PrimarySnapshot.SdnDiagnostics.BridgedEstablishedScopes.Add(scA);
                            s.PrimarySnapshot.SdnDiagnostics.BridgedEstablishedScopes.Add(scB);
                            s.PrimarySnapshot.SdnDiagnostics.BridgedNetworksSummary =
                                MsrNetworkBridgeMergeService.BuildBridgedSummaryString(s.PrimarySnapshot.SdnDiagnostics.BridgedEstablishedScopes, s.PrimarySnapshot);
                        }
                        c.OpenSiteNetwork(s.PrimarySnapshot.ScopeId, MsrSiteNetworkSubTab.VlansAndTraffic);
                        c.NetworkMergePopup.Open(s.PrimarySnapshot);
                    }
                },
                new CaptureShot
                {
                    FileName = "16_Trading_Catalog.png",
                    Configure = (c, s) =>
                    {
                        c.NetworkMergePopup.Close();
                        c.FreightOrderPopup.Close();
                        c.OpenTrading(MsrTradingSubTab.SupplyCatalog, "exmin_rare");
                        c.SelectedTradingPadRefId = 8802L;
                    }
                },
                new CaptureShot
                {
                    FileName = "16b_Trading_OrderPopup.png",
                    Configure = (c, s) =>
                    {
                        c.NetworkMergePopup.Close();
                        c.OpenTrading(MsrTradingSubTab.SupplyCatalog, "exmin_rare");
                        c.SelectedTradingPadRefId = 8801L;
                        c.FreightOrderPopup.OpenForItem("exmin_rare", "exm_cobalt");
                    }
                },
                new CaptureShot
                {
                    FileName = "17_Trading_Commissioning.png",
                    Configure = (c, s) =>
                    {
                        c.NetworkMergePopup.Close();
                        c.FreightOrderPopup.Close();
                        c.OpenTrading(MsrTradingSubTab.RouteCommissioning, "agrizero_seeds");
                    }
                }
            };

            string[] filterTokens = null;
            if (!string.IsNullOrWhiteSpace(tabFilter))
                filterTokens = tabFilter.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);

            Console.WriteLine($"[UiPreview] Capturing scenario '{scenario.Label}' at {window.Width}x{window.Height} -> {outDir}");
            int saved = 0;

            for (int i = 0; i < shots.Count; i++)
            {
                CaptureShot shot = shots[i];
                if (filterTokens != null && !MatchesFilter(shot.FileName, filterTokens))
                    continue;

                ctx.Snapshot = scenario.PrimarySnapshot;
                ctx.HardwareAssignPopup.Close();
                ctx.ContractDeployPopup.Close();
                ctx.HostMigratePopup.Close();
                shot.Configure(ctx, scenario);

                // Warm up 4 frames so ImGui auto-sized tables, clippers, and child heights settle cleanly
                for (int f = 0; f < 4; f++)
                {
                    frameCount++;
                    window.PumpEvents();
                    window.BeginFrame(1f / 60f);
                    MsrDatacenterConsole.DrawPreviewFrame(
                        scenario.PrimarySnapshot,
                        scenario.LinkedSites,
                        topOffsetPx: 0f,
                        padPx: 4f);
                    window.EndFrameAndRender(swapBuffers: false);
                }

                string path = Path.Combine(outDir, shot.FileName);
                window.CaptureFramebufferPng(path);
                saved++;
                Console.WriteLine($"  [OK] {shot.FileName}");
            }

            Console.WriteLine($"[UiPreview] Done: {saved} PNG(s) written, {exceptionCount} exception(s).");
            return exceptionCount > 0 ? 1 : 0;
        }

        private static bool MatchesFilter(string fileName, string[] tokens)
        {
            for (int i = 0; i < tokens.Length; i++)
            {
                string tok = tokens[i].Trim();
                if (tok.Length > 0 && fileName.IndexOf(tok, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private static void DrawPreviewTopBar(
            NativeGlWindow window,
            MsrConsoleContext ctx,
            ref PreviewScenarioState scenario,
            ref PreviewScenarioKind scenarioKind,
            ref bool creative,
            ref bool liveTick,
            float smoothMs,
            string toastText,
            float toastExpireSec,
            float nowSec,
            ref bool takeManualShot)
        {
            using (MsrImGuiStyle.PushConsoleStyle())
            {
                ImGui.SetNextWindowPos(new Vector2(0f, 0f), ImGuiCond.Always);
                ImGui.SetNextWindowSize(new Vector2(window.Width, 36f), ImGuiCond.Always);
                ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10f, 5f));
                ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0f);
                ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0.05f, 0.065f, 0.085f, 1f));
                ImGuiWindowFlags flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize |
                                         ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollbar |
                                         ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoSavedSettings;
                try
                {
                    if (ImGui.Begin("##MsrPreviewToolbar", flags))
                    {
                        MsrImGuiWidgets.Badge("UI SIM", MsrImGuiStyle.AccentOrange);
                        ImGui.SameLine(0f, 8f);

                        // Scenario combo
                        ImGui.SetNextItemWidth(220f);
                        if (ImGui.BeginCombo("##PreviewScenario", scenario.Label))
                        {
                            foreach (PreviewScenarioKind k in Enum.GetValues(typeof(PreviewScenarioKind)))
                            {
                                string nm = MockDatacenterScenarios.GetScenarioName(k);
                                bool sel = k == scenarioKind;
                                if (ImGui.Selectable(nm, sel))
                                {
                                    scenarioKind = k;
                                    scenario = MockDatacenterScenarios.LoadScenario(k, ctx.Telemetry);
                                    MsrDatacenterConsole.ResetPreviewTabs();
                                }
                            }
                            ImGui.EndCombo();
                        }

                        ImGui.SameLine(0f, 8f);
                        if (MsrImGuiWidgets.Button("720p##Res720", MsrImGuiStyle.ToneDark)) window.SetClientSize(1280, 720);
                        ImGui.SameLine(0f, 4f);
                        if (MsrImGuiWidgets.Button("920p##Res920", MsrImGuiStyle.ToneDark)) window.SetClientSize(1600, 920);
                        ImGui.SameLine(0f, 4f);
                        if (MsrImGuiWidgets.Button("1080p##Res1080", MsrImGuiStyle.ToneDark)) window.SetClientSize(1920, 1080);

                        ImGui.SameLine(0f, 10f);
                        ImGui.Checkbox("Creative##PrevCre", ref creative);
                        ImGui.SameLine(0f, 8f);
                        ImGui.Checkbox("Live##PrevLive", ref liveTick);

                        ImGui.SameLine(0f, 10f);
                        if (MsrImGuiWidgets.Button("Telemetry##PrevTel", MsrImGuiStyle.TonePrimary))
                            ctx.TelemetryPopup.Toggle();
                        ImGui.SameLine(0f, 4f);
                        if (MsrImGuiWidgets.Button("Perf##PrevPerf", MsrImGuiStyle.ToneDark))
                            MsrDatacenterConsole.TogglePreviewPerfPopup();
                        ImGui.SameLine(0f, 4f);
                        if (MsrImGuiWidgets.Button("PNG Shot##PrevShot", MsrImGuiStyle.ToneOrange))
                            takeManualShot = true;

                        if (!string.IsNullOrEmpty(toastText) && nowSec < toastExpireSec)
                        {
                            ImGui.SameLine(0f, 12f);
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan, toastText);
                        }

                        float fps = smoothMs > 0.05f ? 1000f / smoothMs : 60f;
                        string perfStr = $"{window.Width}x{window.Height} · {fps:F0} FPS ({smoothMs:F1} ms)";
                        float textW = ImGui.CalcTextSize(perfStr).x;
                        float rightX = window.Width - textW - 14f;
                        if (rightX > ImGui.GetCursorPosX() + 12f)
                        {
                            ImGui.SameLine();
                            ImGui.SetCursorPosX(rightX);
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, perfStr);
                        }
                    }
                }
                finally
                {
                    ImGui.End();
                    ImGui.PopStyleColor(1);
                    ImGui.PopStyleVar(2);
                }
            }
        }

        private static void PrintUsage()
        {
            Console.WriteLine("MSR Offline UI Simulator (tools/UiPreview)");
            Console.WriteLine("  Interactive mode (default):");
            Console.WriteLine("    dotnet run -c Release --project tools/UiPreview/UiPreview.csproj");
            Console.WriteLine("  Headless PNG capture mode:");
            Console.WriteLine("    dotnet run -c Release --project tools/UiPreview/UiPreview.csproj -- --capture [--out <dir>] [--scenario <name>] [--width 1920] [--height 1080] [--tabs <csv>]");
            Console.WriteLine("  Scenarios:");
            Console.WriteLine("    MidGame_Blades_And_Labs (default), Starter_Onboarding, Faults_And_Contention, Stress_50_Racks");
        }
    }
}
