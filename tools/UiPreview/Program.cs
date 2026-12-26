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

            /// <summary>Optional: undo snapshot edits made by Configure, so later shots see the untouched scenario.</summary>
            public Action Restore;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int RunApp(string[] args)
        {
            bool captureMode = false;
            string captureOutDir = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "preview_out", "ui"));
            PreviewScenarioKind scenarioKind = PreviewScenarioKind.MidGame_Blades_And_Labs;
            int width = 1920;
            int height = 1080;
            float fontSizePx = NativeGlWindow.StationeersBaseFontSizePx;
            bool creative = false;
            bool simulateLaptop = false;
            bool simulateViewOnly = false;
            bool? windowedArg = null;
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
                        Console.Error.WriteLine($"[UiPreview] Unknown scenario '{args[i]}'. Valid: MidGame_Blades_And_Labs, Starter_Onboarding, Faults_And_Contention, Stress_50_Racks, Storage_HA_And_Replication");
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
                else if (string.Equals(a, "--font-size", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    if (float.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedPx))
                        fontSizePx = parsedPx;
                }
                else if (string.Equals(a, "--windowed", StringComparison.OrdinalIgnoreCase))
                {
                    windowedArg = true;
                }
                else if (string.Equals(a, "--full", StringComparison.OrdinalIgnoreCase))
                {
                    windowedArg = false;
                }
                else if (string.Equals(a, "--laptop", StringComparison.OrdinalIgnoreCase))
                {
                    simulateLaptop = true;
                }
                else if (string.Equals(a, "--view-only", StringComparison.OrdinalIgnoreCase))
                {
                    simulateViewOnly = true;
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

            // Default interactive mode to Stationeers' exact floating console rect; capture mode defaults to
            // full-viewport unless --windowed is explicitly requested.
            bool useInGameWindowedRect = windowedArg ?? !captureMode;

            var sw = Stopwatch.StartNew();
            int frameCount = 0;
            int exceptionCount = 0;
            string toastText = string.Empty;
            float toastExpireSec = 0f;
            bool liveTick = !captureMode;
            PreviewScenarioState scenario = null;

            using (var window = new NativeGlWindow(
                "MSR Datacenter Console — Offline UI Simulator (Stationeers Parity)",
                width, height,
                visible: !captureMode,
                fontSizePx: fontSizePx))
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
                    return RunCaptureMode(
                        window, ctx, scenario, captureOutDir, tabFilter,
                        useInGameWindowedRect, simulateLaptop, simulateViewOnly,
                        ref frameCount, ref exceptionCount);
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
                    float topBarH = DrawPreviewTopBar(
                        window, ctx, ref scenario, ref scenarioKind,
                        ref creative, ref liveTick, ref useInGameWindowedRect,
                        ref simulateLaptop, ref simulateViewOnly,
                        smoothMs, toastText, toastExpireSec, (float)nowSec, ref takeManualShot);

                    MsrDatacenterConsole.DrawPreviewFrame(
                        scenario.PrimarySnapshot,
                        scenario.LinkedSites,
                        topOffsetPx: topBarH,
                        padPx: 6f,
                        useInGameWindowedRect: useInGameWindowedRect,
                        simulateLaptop: simulateLaptop,
                        simulateViewOnly: simulateViewOnly);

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
                        float topBarH2 = DrawPreviewTopBar(
                            window, ctx, ref scenario, ref scenarioKind,
                            ref creative, ref liveTick, ref useInGameWindowedRect,
                            ref simulateLaptop, ref simulateViewOnly,
                            smoothMs, toastText, toastExpireSec, (float)sw.Elapsed.TotalSeconds, ref dummy);
                        MsrDatacenterConsole.DrawPreviewFrame(
                            scenario.PrimarySnapshot,
                            scenario.LinkedSites,
                            topOffsetPx: topBarH2,
                            padPx: 6f,
                            useInGameWindowedRect: useInGameWindowedRect,
                            simulateLaptop: simulateLaptop,
                            simulateViewOnly: simulateViewOnly);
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
            bool useInGameWindowedRect,
            bool simulateLaptop,
            bool simulateViewOnly,
            ref int frameCount,
            ref int exceptionCount)
        {
            Directory.CreateDirectory(outDir);
            string firstCluster = scenario.PrimarySnapshot.Groups.Count > 0
                ? scenario.PrimarySnapshot.Groups[0].GroupName
                : string.Empty;

            var shots = new List<CaptureShot>
            {
                GalleryShot("00a_Gallery_Tokens.png", MsrComponentGalleryPopup.Page.Tokens),
                GalleryShot("00b_Gallery_Typography.png", MsrComponentGalleryPopup.Page.Typography),
                GalleryShot("00c_Gallery_Components.png", MsrComponentGalleryPopup.Page.Components),
                GalleryShot("00d_Gallery_Display.png", MsrComponentGalleryPopup.Page.Display),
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
                    FileName = "02d_Hardware_StorageServer.png",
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
                                if (un.Kind == MsrUnitKind.Storage2U)
                                {
                                    int score = un.FailedDriveCount * 10 + un.WarnDriveCount;
                                    if (score > bestScore) { bestScore = score; bestRack = rk.ReferenceId; bestUnit = un.ReferenceId; }
                                }
                            }
                        }
                        if (bestRack != 0L)
                            c.InspectRack(bestRack, bestUnit);
                    }
                },
                new CaptureShot
                {
                    FileName = "02e_Hardware_RackOrder.png",
                    Configure = (c, s) =>
                    {
                        c.HardwareAssignPopup.Close();
                        c.SwitchTab(MsrConsoleTabId.Hardware);
                        MsrDatacenterConsole.SetPreviewRackOrderMode(true);
                    }
                },
                new CaptureShot
                {
                    FileName = "02f_Hardware_AutoNameRacks.png",
                    Configure = (c, s) =>
                    {
                        c.HardwareAssignPopup.Close();
                        c.SwitchTab(MsrConsoleTabId.Hardware);
                        MsrDatacenterConsole.SetPreviewRackOrderMode(true);
                        c.AutoNamePopup.OpenForSiteRacks(s.PrimarySnapshot);
                        c.AutoNamePopup.PreviewSelectRange(s.PrimarySnapshot, startIdx: 1, count: 2);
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
                    FileName = "04a_MsrVe_ClusterSummary.png",
                    Configure = (c, s) =>
                    {
                        c.HostMigratePopup.Close();
                        c.ClusterCreatePopup.Close();
                        if (!string.IsNullOrEmpty(firstCluster))
                            c.OpenCluster(firstCluster, MsrVeNodeKind.ClusterRoot, s.PrimarySnapshot.ScopeId);
                    }
                },
                new CaptureShot
                {
                    FileName = "04f_MsrVe_ClusterPolicies.png",
                    Configure = (c, s) =>
                    {
                        c.HostMigratePopup.Close();
                        c.ClusterCreatePopup.Close();
                        if (!string.IsNullOrEmpty(firstCluster))
                            c.OpenCluster(firstCluster, MsrVeNodeKind.ClusterPolicies, s.PrimarySnapshot.ScopeId);
                    }
                },
                new CaptureShot
                {
                    FileName = "04g_MsrVe_CreateStep1.png",
                    Configure = (c, s) =>
                    {
                        c.HostMigratePopup.Close();
                        if (!string.IsNullOrEmpty(firstCluster))
                            c.OpenCluster(firstCluster, MsrVeNodeKind.ClusterRoot, s.PrimarySnapshot.ScopeId);
                        c.ClusterCreatePopup.Open(s.PrimarySnapshot, initialStep: 0);
                    }
                },
                new CaptureShot
                {
                    FileName = "04h_MsrVe_CreateStep2.png",
                    Configure = (c, s) =>
                    {
                        c.ClusterCreatePopup.Open(s.PrimarySnapshot, initialStep: 1);
                    }
                },
                new CaptureShot
                {
                    FileName = "04i_MsrVe_CreateStep3.png",
                    Configure = (c, s) =>
                    {
                        c.ClusterCreatePopup.Open(s.PrimarySnapshot, initialStep: 2);
                        c.ClusterCreatePopup.PreviewSelectAllWithAutoName(s.PrimarySnapshot, useClusterPrefix: true);
                    }
                },
                new CaptureShot
                {
                    FileName = "04_MsrVe_Cluster.png",
                    Configure = (c, s) =>
                    {
                        c.HostMigratePopup.Close();
                        c.ClusterCreatePopup.Close();
                        MsrDatacenterConsole.SetPreviewNodesGroupByRack(false);
                        if (!string.IsNullOrEmpty(firstCluster))
                            c.OpenCluster(firstCluster, MsrVeNodeKind.ClusterNodes, s.PrimarySnapshot.ScopeId);
                        else
                            c.OpenCluster(string.Empty, MsrVeNodeKind.SiteUnassigned, s.PrimarySnapshot.ScopeId);
                    }
                },
                new CaptureShot
                {
                    FileName = "04j_MsrVe_NodesByRack.png",
                    Configure = (c, s) =>
                    {
                        c.HostMigratePopup.Close();
                        c.ClusterCreatePopup.Close();
                        MsrDatacenterConsole.SetPreviewNodesGroupByRack(true);
                        if (!string.IsNullOrEmpty(firstCluster))
                            c.OpenCluster(firstCluster, MsrVeNodeKind.ClusterNodes, s.PrimarySnapshot.ScopeId);
                        else
                            c.OpenCluster(string.Empty, MsrVeNodeKind.SiteUnassigned, s.PrimarySnapshot.ScopeId);
                    }
                },
                new CaptureShot
                {
                    FileName = "04k_MsrVe_AutoNamePopover.png",
                    Configure = (c, s) =>
                    {
                        c.HostMigratePopup.Close();
                        c.ClusterCreatePopup.Close();
                        MsrDatacenterConsole.SetPreviewNodesGroupByRack(false);
                        if (!string.IsNullOrEmpty(firstCluster))
                        {
                            c.OpenCluster(firstCluster, MsrVeNodeKind.ClusterPolicies, s.PrimarySnapshot.ScopeId);
                            c.AutoNamePopup.OpenForCluster(s.PrimarySnapshot, firstCluster);
                        }
                    }
                },
                new CaptureShot
                {
                    FileName = "04e_MsrVe_ClusterStorage.png",
                    Configure = (c, s) =>
                    {
                        c.HostMigratePopup.Close();
                        c.ZpoolCreatePopup.Close();
                        c.ZpoolTopologyPopup.Close();
                        string targetCluster = PickStorageShowcase(s, firstCluster, out long pickStorId);
                        MsrDatacenterConsole.SetPreviewStorageLayout(0, null);
                        if (!string.IsNullOrEmpty(targetCluster))
                        {
                            c.OpenCluster(targetCluster, MsrVeNodeKind.ClusterStorage, s.PrimarySnapshot.ScopeId);
                            MsrDatacenterConsole.SetPreviewSelectedStorageServer(pickStorId, targetCluster);
                        }
                        else
                        {
                            c.OpenCluster(string.Empty, MsrVeNodeKind.SiteUnassigned, s.PrimarySnapshot.ScopeId);
                        }
                    }
                },
                StoragePoolsShot("04e3_MsrVe_Storage_MultiPool.png", firstCluster, groupMode: 0, checkFirst: true),
                StoragePoolsShot("04e4_MsrVe_Storage_Flat.png", firstCluster, groupMode: 1, checkFirst: false),
                StoragePoolsShot("04e5_MsrVe_Storage_ByRack.png", firstCluster, groupMode: 2, checkFirst: false),
                StoragePoolsShot("04e6_MsrVe_Storage_Problems.png", firstCluster, groupMode: 0, checkFirst: false, problems: true),
                new CaptureShot
                {
                    FileName = "04e2_MsrVe_ZpoolCreatePopup.png",
                    Configure = (c, s) =>
                    {
                        c.HostMigratePopup.Close();
                        c.ClusterCreatePopup.Close();
                        c.AutoNamePopup.Close();
                        if (!string.IsNullOrEmpty(firstCluster))
                        {
                            c.OpenCluster(firstCluster, MsrVeNodeKind.ClusterStorage, s.PrimarySnapshot.ScopeId);
                            c.ZpoolCreatePopup.Open(s.PrimarySnapshot, firstCluster, MsrRaidMode.Raid5);
                        }
                    }
                },
                // Popup shots come last: a popup closes only once another view is drawn
                StoragePoolsShot("04e7_MsrVe_Storage_MoreMenu.png", firstCluster, groupMode: 0, checkFirst: false, openPopup: "more"),
                StoragePoolsShot("04e8_MsrVe_Storage_MoveData.png", firstCluster, groupMode: 0, checkFirst: false, openPopup: "move"),
                StoragePoolsShot("04e9_MsrVe_Storage_Layout.png", firstCluster, groupMode: 0, checkFirst: false, openPopup: "layout"),
                new CaptureShot
                {
                    FileName = "04e10_MsrVe_Storage_ReplicationPopup.png",
                    Configure = (c, s) =>
                    {
                        string cl = MsrConsoleContext.FindGroup(s.PrimarySnapshot, "HA-FINANCE") != null ? "HA-FINANCE" : firstCluster;
                        string pk = MsrConsoleContext.FindGroup(s.PrimarySnapshot, "HA-FINANCE") != null ? "FAST-PRIMARY" : string.Empty;
                        if (!string.IsNullOrEmpty(cl))
                        {
                            c.OpenCluster(cl, MsrVeNodeKind.ClusterStorage, s.PrimarySnapshot.ScopeId);
                            c.ZpoolReplicationPopup.Open(s.PrimarySnapshot, cl, pk);
                        }
                    }
                },
                new CaptureShot
                {
                    FileName = "04e11_MsrVe_Storage_DrFailover.png",
                    Configure = (c, s) =>
                    {
                        string cl = MsrConsoleContext.FindGroup(s.PrimarySnapshot, "DR-FAILOVER-LAB") != null ? "DR-FAILOVER-LAB" : firstCluster;
                        if (!string.IsNullOrEmpty(cl))
                        {
                            c.OpenCluster(cl, MsrVeNodeKind.ClusterStorage, s.PrimarySnapshot.ScopeId);
                            MsrDatacenterConsole.SetPreviewSelectedStorageServer(0L, cl);
                            MsrDatacenterConsole.SetPreviewStorageLayout(0, null);
                        }
                    }
                },
                new CaptureShot
                {
                    FileName = "04e12_MsrVe_Storage_HaFinance.png",
                    Configure = (c, s) =>
                    {
                        string cl = MsrConsoleContext.FindGroup(s.PrimarySnapshot, "HA-FINANCE") != null ? "HA-FINANCE" : firstCluster;
                        if (!string.IsNullOrEmpty(cl))
                        {
                            c.OpenCluster(cl, MsrVeNodeKind.ClusterStorage, s.PrimarySnapshot.ScopeId);
                            MsrDatacenterConsole.SetPreviewSelectedStorageServer(0L, cl);
                            MsrDatacenterConsole.SetPreviewStorageLayout(0, null);
                        }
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
                    FileName = "04d_MsrVe_VmMovePopup.png",
                    Configure = (c, s) =>
                    {
                        c.HostMigratePopup.Close();
                        c.OpenMonitoringVms(MsrVmTriageFilter.All, string.Empty);
                        List<MsrActiveContract> contracts = MsrHypervisorEngine.GetContractsForSnapshot(s.PrimarySnapshot);
                        MsrActiveContract pickOwner = null;
                        MsrVmInstance pickVm = null;
                        int pickScore = -1;
                        if (contracts != null)
                        {
                            for (int i = 0; i < contracts.Count; i++)
                            {
                                MsrActiveContract con = contracts[i];
                                if (con == null || con.Vms == null) continue;
                                MsrGroupSnapshot grp = MsrConsoleContext.FindGroup(s.PrimarySnapshot, con.GroupName);
                                int computeCount = 0;
                                if (grp != null)
                                {
                                    for (int m = 0; m < grp.Members.Count; m++)
                                        if (grp.Members[m].Unit != null && grp.Members[m].Unit.IsCompute) computeCount++;
                                }
                                for (int v = 0; v < con.Vms.Count; v++)
                                {
                                    MsrVmInstance vm = con.Vms[v];
                                    if (vm == null || vm.VmId <= 0) continue;
                                    int score = (computeCount >= 3 ? 100 : computeCount * 10)
                                              + con.Tier * 15
                                              + (vm.HostComputeRefId != 0L ? 20 : 0)
                                              + (vm.IsHostPinned ? 5 : 0);
                                    if (score > pickScore)
                                    {
                                        pickScore = score;
                                        pickOwner = con;
                                        pickVm = vm;
                                    }
                                }
                            }
                        }
                        if (pickVm != null)
                            c.HostMigratePopup.OpenForVm(c, pickVm, pickOwner);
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
                    FileName = "05d_MsrVe_CoreAndAccess.png",
                    Configure = (c, s) => c.OpenSiteNetwork(s.PrimarySnapshot.ScopeId, MsrSiteNetworkSubTab.CoreAndAccess)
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
                                MsrGroupSnapshot gCand = s.PrimarySnapshot.Groups[g];
                                if (gCand.Role != MsrClusterRole.ResearchLab && gCand.HasUnprotectedJbodOnly)
                                {
                                    pickCluster = gCand.GroupName;
                                    break;
                                }
                            }
                            if (pickCluster == firstCluster)
                            {
                                for (int g = 0; g < s.PrimarySnapshot.Groups.Count; g++)
                                {
                                    if (s.PrimarySnapshot.Groups[g].Role != MsrClusterRole.ResearchLab)
                                    {
                                        pickCluster = s.PrimarySnapshot.Groups[g].GroupName;
                                        break;
                                    }
                                }
                            }
                            c.ContractDeployPopup.OpenSeeded(pick, s.PrimarySnapshot.ScopeId, pickCluster, 1);
                        }
                    }
                },
                new CaptureShot
                {
                    FileName = "10e_Contracts_DeployDedicatedFw.png",
                    Configure = (c, s) =>
                    {
                        c.OpenContracts(MsrContractsSubTab.Offers);
                        MsrHypervisorEngine.EnsureOffersPopulated();
                        var offers = MsrHypervisorEngine.AvailableOffers;
                        MsrContractOffer vip = null;
                        for (int i = 0; i < offers.Count; i++)
                        {
                            if (offers[i] != null && offers[i].RequiresDedicatedFirewall) { vip = offers[i]; break; }
                        }
                        if (vip == null && offers.Count > 0)
                        {
                            vip = offers[0];
                            vip.RequiresBlackBoxL2 = true;
                            vip.RequiresPinFirewall = true;
                        }
                        if (vip != null)
                            c.ContractDeployPopup.OpenSeeded(vip, s.PrimarySnapshot.ScopeId, firstCluster, 100);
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
                    FileName = "16_Popup_HandbookGuide.png",
                    Configure = (c, s) =>
                    {
                        if (!string.IsNullOrEmpty(firstCluster))
                            c.OpenCluster(firstCluster, MsrVeNodeKind.ClusterStorage, s.PrimarySnapshot.ScopeId);
                        c.GuidePopup.Open(MsrGuideTopicId.ZfsTopologies);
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

            string rectTag = useInGameWindowedRect ? "in-game windowed" : "full-viewport";
            Console.WriteLine(
                $"[UiPreview] Capturing scenario '{scenario.Label}' at {window.Width}x{window.Height} " +
                $"({window.BaseFontSizePx:F0}px {window.LoadedRegularFontName}, Point, {rectTag}) -> {outDir}");
            int saved = 0;

            // Truncation audit: every string TruncateToWidth cut on the settled frame, per shot -> truncations.txt
            var auditLines = new List<string>();
            var shotCuts = new SortedDictionary<string, string>(StringComparer.Ordinal);
            bool auditing = false;
            MsrUiRuntime.OnTextTruncated = (orig, fitted) =>
            {
                if (auditing && !shotCuts.ContainsKey(orig))
                    shotCuts[orig] = fitted;
            };

            for (int i = 0; i < shots.Count; i++)
            {
                CaptureShot shot = shots[i];
                if (filterTokens != null && !MatchesFilter(shot.FileName, filterTokens))
                    continue;

                ctx.Snapshot = scenario.PrimarySnapshot;
                ctx.HardwareAssignPopup.Close();
                ctx.ClusterCreatePopup.Close();
                ctx.ZpoolCreatePopup.Close();
                ctx.ZpoolTopologyPopup.Close();
                ctx.ZpoolReplicationPopup.Close();
                ctx.GuidePopup.Close();
                ctx.AutoNamePopup.Close();
                ctx.ContractDeployPopup.Close();
                ctx.HostMigratePopup.Close();
                ctx.ComponentGallery.Close();
                ctx.ComponentGallery.PinFullscreen = false;
                MsrDatacenterConsole.SetPreviewRackOrderMode(false);
                shot.Configure(ctx, scenario);

                // Warm up 4 frames so ImGui auto-sized tables, clippers, and child heights settle cleanly
                shotCuts.Clear();
                for (int f = 0; f < 4; f++)
                {
                    auditing = f == 3;
                    frameCount++;
                    window.PumpEvents();
                    window.BeginFrame(1f / 60f);
                    MsrDatacenterConsole.DrawPreviewFrame(
                        scenario.PrimarySnapshot,
                        scenario.LinkedSites,
                        topOffsetPx: 0f,
                        padPx: 4f,
                        useInGameWindowedRect: useInGameWindowedRect,
                        simulateLaptop: simulateLaptop,
                        simulateViewOnly: simulateViewOnly);
                    window.EndFrameAndRender(swapBuffers: false);
                }

                auditing = false;
                shot.Restore?.Invoke();
                auditLines.Add($"== {shot.FileName} ({shotCuts.Count} truncated)");
                foreach (KeyValuePair<string, string> kv in shotCuts)
                    auditLines.Add($"   {kv.Value}   <=   {kv.Key}");

                string path = Path.Combine(outDir, shot.FileName);
                window.CaptureFramebufferPng(path);
                saved++;
                Console.WriteLine($"  [OK] {shot.FileName}");
            }

            MsrUiRuntime.OnTextTruncated = null;
            File.WriteAllLines(Path.Combine(outDir, "truncations.txt"), auditLines);
            Console.WriteLine($"[UiPreview] Done: {saved} PNG(s) written, {exceptionCount} exception(s).");
            return exceptionCount > 0 ? 1 : 0;
        }

        private static CaptureShot GalleryShot(string fileName, MsrComponentGalleryPopup.Page page)
        {
            return new CaptureShot
            {
                FileName = fileName,
                Configure = (c, s) =>
                {
                    c.SwitchTab(MsrConsoleTabId.Overview);
                    c.ComponentGallery.PinFullscreen = true;
                    c.ComponentGallery.CurrentPage = page;
                    c.ComponentGallery.Open();
                }
            };
        }

        /// <summary>Storage shelf with the most going on (resilver, full, dead or worn SSDs) and its cluster.</summary>
        private static string PickStorageShowcase(PreviewScenarioState s, string fallbackCluster, out long storageRefId)
        {
            string cluster = fallbackCluster;
            storageRefId = 0L;
            int bestScore = -1;
            for (int r = 0; r < s.PrimarySnapshot.Racks.Count; r++)
            {
                MsrRackSnapshot rk = s.PrimarySnapshot.Racks[r];
                for (int u = 0; u < rk.Units.Count; u++)
                {
                    MsrUnitSnapshot un = rk.Units[u];
                    if (un.Kind != MsrUnitKind.Storage2U || string.IsNullOrEmpty(un.GroupName)) continue;
                    int score = (un.ArrayHealth == MsrArrayHealth.Rebuilding ? 50 : 0)
                              + (un.ArrayIsSanFull ? 40 : 0)
                              + un.FailedDriveCount * 10 + un.WarnDriveCount;
                    if (score > bestScore) { bestScore = score; cluster = un.GroupName; storageRefId = un.ReferenceId; }
                }
            }
            return cluster;
        }

        /// <summary>
        /// No scenario defines custom zpools, so this shot spreads the showcase cluster's shelves over the default pool
        /// and two named ones, then puts everything back. groupMode: 0 = by zpool, 1 = flat, 2 = by rack.
        /// problems: the first shelf is full, the second lost redundancy, the third is 86% full.
        /// </summary>
        private static CaptureShot StoragePoolsShot(
            string fileName, string fallbackCluster, int groupMode, bool checkFirst, bool problems = false, string openPopup = null)
        {
            var shelves = new List<MsrUnitSnapshot>();
            var undo = new List<Action>();
            return new CaptureShot
            {
                FileName = fileName,
                Configure = (c, s) =>
                {
                    string cluster = PickStorageShowcase(s, fallbackCluster, out _);
                    if (string.IsNullOrEmpty(cluster)) return;
                    shelves.Clear();
                    undo.Clear();
                    foreach (MsrRackSnapshot rk in s.PrimarySnapshot.Racks)
                    {
                        foreach (MsrUnitSnapshot un in rk.Units)
                        {
                            if (un.Kind != MsrUnitKind.Storage2U ||
                                !string.Equals(un.GroupName, cluster, StringComparison.OrdinalIgnoreCase)) continue;
                            int n = shelves.Count;
                            shelves.Add(un);
                            MsrUnitSnapshot unit = un;
                            string oldPool = un.ArrayPoolName;
                            MsrArrayHealth oldHealth = un.ArrayHealth;
                            float oldLive = un.ArrayLiveUsedTb;
                            bool oldFull = un.ArrayIsSanFull;
                            byte oldFailed = un.FailedDriveCount;
                            undo.Add(() =>
                            {
                                unit.ArrayPoolName = oldPool;
                                unit.ArrayHealth = oldHealth;
                                unit.ArrayLiveUsedTb = oldLive;
                                unit.ArrayIsSanFull = oldFull;
                                unit.FailedDriveCount = oldFailed;
                            });
                            if (problems)
                            {
                                float usable = un.ArrayUsableTb > 0.01f ? un.ArrayUsableTb : un.Specs.StorageTb;
                                if (n == 0) { un.ArrayLiveUsedTb = usable; un.ArrayIsSanFull = true; }
                                else if (n == 1) { un.ArrayHealth = MsrArrayHealth.Degraded; un.FailedDriveCount = 1; }
                                else if (n == 2) un.ArrayLiveUsedTb = usable * 0.86f;
                            }
                            un.ArrayPoolName = n == 0 ? string.Empty : (n % 2 == 1 ? "FAST-NVME" : "ARCHIVE-01");
                        }
                    }

                    var checkedIds = new List<long>();
                    if (checkFirst && shelves.Count > 0) checkedIds.Add(shelves[0].ReferenceId);
                    c.OpenCluster(cluster, MsrVeNodeKind.ClusterStorage, s.PrimarySnapshot.ScopeId);
                    MsrDatacenterConsole.SetPreviewSelectedStorageServer(0L, cluster);
                    MsrDatacenterConsole.SetPreviewStorageLayout(groupMode, checkedIds, openPopup);
                },
                Restore = () =>
                {
                    for (int i = 0; i < undo.Count; i++)
                        undo[i]();
                    MsrDatacenterConsole.SetPreviewStorageLayout(0, null);
                }
            };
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

        private static readonly (string Label, int W, int H)[] ResolutionPresets =
        {
            ("720p  (1280x720)",  1280,  720),
            ("920p  (1600x920)",  1600,  920),
            ("1080p (1920x1080)", 1920, 1080),
            ("1440p (2560x1440)", 2560, 1440),
            ("4K    (3840x2160)", 3840, 2160)
        };

        private static string FormatResolutionTag(int w, int h)
        {
            if (w == 1280 && h == 720)  return "720p";
            if (w == 1600 && h == 920)  return "920p";
            if (w == 1920 && h == 1080) return "1080p";
            if (w == 2560 && h == 1440) return "1440p";
            if (w == 3840 && h == 2160) return "4K";
            return $"{w}x{h}";
        }

        private static float DrawPreviewTopBar(
            NativeGlWindow window,
            MsrConsoleContext ctx,
            ref PreviewScenarioState scenario,
            ref PreviewScenarioKind scenarioKind,
            ref bool creative,
            ref bool liveTick,
            ref bool useInGameWindowedRect,
            ref bool simulateLaptop,
            ref bool simulateViewOnly,
            float smoothMs,
            string toastText,
            float toastExpireSec,
            float nowSec,
            ref bool takeManualShot)
        {
            using (MsrImGuiStyle.PushConsoleStyle())
            {
                // Compute dynamically from active font size so 24 px Stationeers fonts never clip toolbar buttons
                float topBarH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 12f);

                ImGui.SetNextWindowPos(new Vector2(0f, 0f), ImGuiCond.Always);
                ImGui.SetNextWindowSize(new Vector2(window.Width, topBarH), ImGuiCond.Always);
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

                        // Viewport resolution preset combo (keeps toolbar single-row at 24px font!)
                        ImGui.SameLine(0f, 8f);
                        ImGui.SetNextItemWidth(116f);
                        if (ImGui.BeginCombo("##PreviewRes", FormatResolutionTag(window.Width, window.Height)))
                        {
                            for (int r = 0; r < ResolutionPresets.Length; r++)
                            {
                                var preset = ResolutionPresets[r];
                                bool sel = window.Width == preset.W && window.Height == preset.H;
                                if (ImGui.Selectable(preset.Label, sel))
                                    window.SetClientSize(preset.W, preset.H);
                            }
                            ImGui.EndCombo();
                        }

                        // In-Game Windowed (88%x86% clamped 1380..1680 x 820..1040) vs Full Viewport toggle
                        ImGui.SameLine(0f, 8f);
                        string rectBtnLabel = useInGameWindowedRect ? "In-Game##PrevRect" : "Full##PrevRect";
                        if (MsrImGuiWidgets.Button(rectBtnLabel, useInGameWindowedRect ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark))
                            useInGameWindowedRect = !useInGameWindowedRect;

                        ImGui.SameLine(0f, 6f);
                        if (MsrImGuiWidgets.Button(liveTick ? "Live##PrevLive" : "Paused##PrevLive",
                            liveTick ? MsrImGuiStyle.ToneOk : MsrImGuiStyle.ToneDark))
                        {
                            liveTick = !liveTick;
                        }

                        // Simulation flags & popups popover (Creative, View-Only, Laptop, Telemetry, Perf)
                        int activeFlagCount = (creative ? 1 : 0) + (simulateViewOnly ? 1 : 0) + (simulateLaptop ? 1 : 0);
                        string simBtnLabel = activeFlagCount > 0 ? $"Sim ({activeFlagCount})##PrevSim" : "Sim##PrevSim";
                        ImGui.SameLine(0f, 6f);
                        if (MsrImGuiWidgets.Button(simBtnLabel, activeFlagCount > 0 ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                            ImGui.OpenPopup("##MsrPreviewSimPopup");

                        if (ImGui.BeginPopup("##MsrPreviewSimPopup"))
                        {
                            ImGui.Checkbox("Creative Mode (free ops)##PrevCre", ref creative);
                            ImGui.Checkbox("Simulate View-Only Banner##PrevVO", ref simulateViewOnly);
                            ImGui.Checkbox("Simulate Laptop Banner##PrevLap", ref simulateLaptop);
                            ImGui.Separator();
                            if (MsrImGuiWidgets.Button("Toggle Telemetry Popup##PrevTel", MsrImGuiStyle.TonePrimary))
                            {
                                ctx.TelemetryPopup.Toggle();
                                ImGui.CloseCurrentPopup();
                            }
                            ImGui.SameLine(0f, 6f);
                            if (MsrImGuiWidgets.Button("Toggle Perf Popup##PrevPerf", MsrImGuiStyle.ToneDark))
                            {
                                MsrDatacenterConsole.TogglePreviewPerfPopup();
                                ImGui.CloseCurrentPopup();
                            }
                            ImGui.EndPopup();
                        }

                        ImGui.SameLine(0f, 6f);
                        if (MsrImGuiWidgets.Button("UI Kit##PrevUiKit", ctx.ComponentGallery.IsOpen ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark))
                            ctx.ComponentGallery.Toggle();

                        ImGui.SameLine(0f, 6f);
                        if (MsrImGuiWidgets.Button("PNG##PrevShot", MsrImGuiStyle.ToneOrange))
                            takeManualShot = true;

                        if (!string.IsNullOrEmpty(toastText) && nowSec < toastExpireSec)
                        {
                            ImGui.SameLine(0f, 12f);
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan, toastText);
                        }

                        float fps = smoothMs > 0.05f ? 1000f / smoothMs : 60f;
                        string perfStr = $"{window.Width}x{window.Height} · {window.BaseFontSizePx:F0}px Point · {fps:F0} FPS";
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

                return topBarH;
            }
        }

        private static void PrintUsage()
        {
            Console.WriteLine("MSR Offline UI Simulator (tools/UiPreview)");
            Console.WriteLine("  Defaults match live Stationeers: 24px RobotoMono-Regular + 24/28/31/40px Bold, Point atlas, DefaultStyle.asset.");
            Console.WriteLine("  Interactive mode (default, 1920x1080 in-game windowed console):");
            Console.WriteLine("    dotnet run -c Release --project tools/UiPreview/UiPreview.csproj [-- --font-size 24] [--full | --windowed] [--laptop] [--view-only]");
            Console.WriteLine("  Headless PNG capture mode:");
            Console.WriteLine("    dotnet run -c Release --project tools/UiPreview/UiPreview.csproj -- --capture [--out <dir>] [--scenario <name>] [--width 1920] [--height 1080] [--font-size 24] [--windowed] [--laptop] [--view-only] [--tabs <csv>]");
            Console.WriteLine("  Scenarios:");
            Console.WriteLine("    MidGame_Blades_And_Labs (default), Starter_Onboarding, Faults_And_Contention, Stress_50_Racks, Storage_HA_And_Replication");
        }
    }
}
