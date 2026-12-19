using Assets.Scripts;
using Assets.Scripts.GridSystem;
using ImGuiNET;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Compact, click-through walk-around 3D Rendering / Lighting / Shadow HUD.
    /// Allows pure 3D baseline benchmarking with the main Datacenter Console closed (press F8 for 5s capture).
    /// Gated behind <see cref="MsrConfig.EnablePerfDiagnostics"/> and <see cref="MsrRenderPerfMonitor.ShowWalkAroundHud"/>.
    /// </summary>
    internal static class MsrRenderPerfHud
    {
        internal static void DrawIfEnabled()
        {
            if (MsrUiRuntime.IsPreviewMode) return;
            if (!MsrPerfProfiler.Enabled || !MsrRenderPerfMonitor.ShowWalkAroundHud) return;
            if (GameManager.GameState != GameState.Running) return;

            Vector2 disp = ImGui.GetIO().DisplaySize;
            if (disp.x < 100f || disp.y < 100f) return;

            float hudW = Mathf.Clamp(disp.x * 0.24f, 360f, 440f);
            ImGui.SetNextWindowPos(new Vector2(14f, 14f), ImGuiCond.Always);
            ImGui.SetNextWindowSize(new Vector2(hudW, 0f), ImGuiCond.Always);
            ImGui.SetNextWindowBgAlpha(0.84f);

            ImGuiWindowFlags flags =
                ImGuiWindowFlags.NoTitleBar |
                ImGuiWindowFlags.NoResize |
                ImGuiWindowFlags.NoMove |
                ImGuiWindowFlags.NoScrollbar |
                ImGuiWindowFlags.NoInputs |
                ImGuiWindowFlags.NoFocusOnAppearing |
                ImGuiWindowFlags.NoSavedSettings |
                ImGuiWindowFlags.AlwaysAutoResize;

            if (ImGui.Begin("##MsrRenderPerfWalkHud", flags))
            {
                MsrSceneRenderSnapshot s = MsrRenderPerfMonitor.SceneSnapshot;
                MsrEngineCountersSnapshot c = MsrRenderPerfMonitor.LatestCounters;

                // Header + live FPS
                float fps = MsrRenderPerfMonitor.AvgFps;
                float avgMs = MsrRenderPerfMonitor.AvgFrameMs;
                float p99Ms = MsrRenderPerfMonitor.P99FrameMs;
                Vector4 fpsCol = avgMs > 20f ? MsrImGuiStyle.StatusErr
                               : avgMs > 12f ? MsrImGuiStyle.StatusWarn
                               : MsrImGuiStyle.StatusOk;

                MsrImGuiWidgets.Badge("MSR 3D PERF HUD", MsrImGuiStyle.AccentCyan);
                ImGui.SameLine();
                MsrImGuiWidgets.TextColored(fpsCol, $"{fps:F1} FPS  ({avgMs:F2} ms · 1% {MsrRenderPerfMonitor.OnePercentLowFps:F0})");

                if (s.HasData && s.VSyncCount > 0)
                {
                    MsrImGuiWidgets.TextColored(
                        MsrImGuiStyle.StatusWarn,
                        "VSync ON — turn off VSync/FPS cap for accurate GPU ms!");
                }

                // Lights & Shadows
                if (s.HasData)
                {
                    Vector4 lightCol = s.ShadowPointLights >= 4 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextPrimary;
                    MsrImGuiWidgets.TextColored(
                        lightCol,
                        $"Lights: {s.TotalLights} active · {s.ShadowLights} shadow ({s.NearbyShadowLights} <20m · {s.ShadowPointLights} pt×6) ≈ {s.EstimatedShadowPasses} passes");
                    MsrImGuiWidgets.TextColored(
                        MsrImGuiStyle.TextSecondary,
                        $"MSR Shadows: {s.MsrShadowCasters} casters · {s.MsrShadowSubmeshes} sub · {s.MsrShadowTris:N0} tris");
                    MsrImGuiWidgets.TextColored(
                        MsrImGuiStyle.TextSecondary,
                        $"MSR Scene: {s.ActiveRacks} racks ({s.NearbyRacks} <25m) · {s.MsrVisibleTris:N0} vis tris · Labels {s.MsrVisibleNameplates}/{s.MsrTotalNameplates}");
                }

                // Unity ProfilerRecorder counters (only lines that Stationeers exposes)
                if (c.HasDrawCalls || c.HasShadowCasters || c.HasTriangles || c.HasGcAlloc)
                {
                    string line = string.Empty;
                    if (c.HasDrawCalls)     line += $"Draws {c.DrawCalls}  ";
                    if (c.HasSetPass)       line += $"SetPass {c.SetPassCalls}  ";
                    if (c.HasShadowCasters) line += $"ShCast {c.ShadowCasters}  ";
                    if (c.HasTriangles)     line += $"Tris {c.Triangles:N0}  ";
                    if (c.HasGcAlloc)       line += $"GC {c.GcAllocKb:F1}KB/f";
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan, line.TrimEnd());
                }

                if (c.HasMainThread || c.HasRenderThread)
                {
                    string th = string.Empty;
                    if (c.HasMainThread)   th += $"Main {c.MainThreadMs:F2}ms  ";
                    if (c.HasRenderThread) th += $"Render {c.RenderThreadMs:F2}ms";
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, th.TrimEnd());
                }

                ImGui.Separator();

                // 5s Benchmark status & A/B delta
                if (MsrRenderPerfMonitor.IsBenchmarkWarmup)
                {
                    MsrImGuiWidgets.TextColored(
                        MsrImGuiStyle.StatusWarn,
                        $"BENCHMARK STARTING IN {MsrRenderPerfMonitor.BenchmarkRemainingSec:F1}s — hold camera still! [F8 cancel]");
                }
                else if (MsrRenderPerfMonitor.IsBenchmarkRecording)
                {
                    MsrImGuiWidgets.TextColored(
                        MsrImGuiStyle.AccentOrange,
                        $"RECORDING 5s BENCHMARK... {MsrRenderPerfMonitor.BenchmarkRemainingSec:F1}s left [F8 cancel]");
                }
                else
                {
                    MsrImGuiWidgets.TextColored(
                        MsrImGuiStyle.TextMuted,
                        "Press [F8] for clean 5s capture (logs to BepInEx/LogOutput.log)");
                }

                MsrBenchmarkResult last = MsrRenderPerfMonitor.LastRun;
                MsrBenchmarkResult prev = MsrRenderPerfMonitor.PreviousRun;
                if (last.Valid)
                {
                    MsrImGuiWidgets.TextColored(
                        MsrImGuiStyle.TextPrimary,
                        $"Last #{last.RunIndex}: {last.AvgFrameMs:F2} ms ({last.AvgFps:F1} FPS, 1% {last.OnePercentLowFps:F0}) · {last.ShadowLights} sh-lights");
                    if (prev.Valid)
                    {
                        float dMs = last.AvgFrameMs - prev.AvgFrameMs;
                        float pct = prev.AvgFrameMs > 0.01f ? (dMs / prev.AvgFrameMs) * 100f : 0f;
                        Vector4 dCol = dMs < -0.25f ? MsrImGuiStyle.StatusOk
                                     : dMs > 0.25f  ? MsrImGuiStyle.StatusErr
                                     : MsrImGuiStyle.TextSecondary;
                        MsrImGuiWidgets.TextColored(
                            dCol,
                            $"Delta #{prev.RunIndex}→#{last.RunIndex}: {dMs:+0.00;-0.00;0.00} ms ({pct:+0.0;-0.0;0.0}%) · {last.ShadowLights - prev.ShadowLights:+0;-0;0} sh-lights");
                    }
                }
            }
            ImGui.End();
        }
    }
}
