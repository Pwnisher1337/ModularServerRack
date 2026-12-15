using System;
using System.Collections.Generic;
using System.IO;
using ModularServerRack.Models;
using ProcMeshKit;

namespace ModularServerRack.MeshPreview
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            bool heroOnly = Array.Exists(args, a => string.Equals(a, "--hero-only", StringComparison.OrdinalIgnoreCase));
            bool audioOnly = Array.Exists(args, a => string.Equals(a, "--audio-only", StringComparison.OrdinalIgnoreCase));
            string customOut = Array.Find(args, a => !a.StartsWith("--", StringComparison.Ordinal));
            string outDir = customOut != null
                ? Path.GetFullPath(customOut)
                : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "preview_out"));

            if (audioOnly)
            {
                string audioDir = Path.Combine(outDir, "audio");
                Directory.CreateDirectory(audioDir);
                ExportAudioPreviews(audioDir);
                return 0;
            }

            string glbDir = Path.Combine(outDir, "glb");
            string pngDir = Path.Combine(outDir, "renders");
            Directory.CreateDirectory(glbDir);
            Directory.CreateDirectory(pngDir);

            if (heroOnly)
            {
                MeshData hero = ShowcaseModel.BuildWorkshopHeroScene();
                bool ok = hero.Validate(out string rep);
                Console.WriteLine((ok ? "[OK]   " : "[FAIL] ") + rep);
                if (!ok) return 1;
                GlbExporter.Export(hero, Path.Combine(glbDir, hero.Name + ".glb"));
                SoftwareRenderer.RenderHeroFrame(
                    hero,
                    Path.Combine(pngDir, hero.Name + ".png"),
                    outW: 1280, outH: 720,
                    yawDeg: 25f, pitchDeg: 17f, fovYDeg: 32f,
                    fillX: 0.88f, fillY: 0.84f, ssaa: 4);
                Console.WriteLine($"Rendered hero preview: {Path.Combine(pngDir, hero.Name + ".png")}");
                return 0;
            }

            Console.WriteLine($"ModularServerRack — Procedural Asset Exporter & Validator");
            Console.WriteLine($"Output: {outDir}");
            Console.WriteLine(new string('-', 72));

            MeshData rack = ServerRackModel.Build();
            MeshData rackSkeleton = ServerRackModel.BuildSkeleton();
            MeshData workbench = WorkbenchModel.Build();
            MeshData computeClosed = ComputeServerModel.Build(openLid: false);
            MeshData computeOpenEmpty = ComputeServerModel.Build(openLid: true, populated: false);
            MeshData computeOpenPopulated = ComputeServerModel.Build(openLid: true, populated: true);
            MeshData storagePopulated = StorageServerModel.Build(populatedDrives: true);
            MeshData storageEmpty = StorageServerModel.Build(populatedDrives: false);
            MeshData networkPopulated = NetworkChassisModel.Build(populatedModules: true);
            MeshData networkEmpty = NetworkChassisModel.Build(populatedModules: false);
            MeshData blankingPlate = BlankingPlateModel.Build();

            (MeshData mesh, bool renderPng, bool topDown)[] catalog =
            {
                // Composite Showcases (best to inspect first!)
                (ShowcaseModel.BuildFullDatacenterDiorama(), true,  false),
                (ShowcaseModel.BuildPopulatedRack(),         true,  false),
                (ShowcaseModel.BuildWorkbenchWithServer(),   true,  true),

                // Individual Structures & Rack Units
                (rack,                 true,  false),
                (rackSkeleton,         true,  false),
                (workbench,            true,  true),
                (computeClosed,        true,  false),
                (computeOpenEmpty,     true,  true),
                (computeOpenPopulated, true,  true),
                (storagePopulated,     true,  false),
                (storageEmpty,         true,  false),
                (networkPopulated,     true,  false),
                (networkEmpty,         true,  false),
                (blankingPlate,        true,  false),

                // Construction Kits & Tier Progression Lineup
                (ShowcaseModel.BuildKitsShowcase(),                                                                        true, false),
                (KitModels.BuildHardwareKit("ItemKitServerRack",  MaterialRole.AccentOrange, KitVariant.RackCrate),        true, false),
                (KitModels.BuildHardwareKit("ItemKitWorkbench",   MaterialRole.AccentRed,    KitVariant.WorkbenchChest),   true, false),
                (KitModels.BuildHardwareKit("ItemKitServerUnits", MaterialRole.AccentBlue,   KitVariant.ServerFlightCase), true, false),
                (ShowcaseModel.BuildComponentTiersShowcase(),                                       true, true),
                (ShowcaseModel.BuildRamTiersShowcase(),                                             true, false),
                (ShowcaseModel.BuildCpuTiersShowcase(),                                             true, false),
                (ShowcaseModel.BuildGpuTiersShowcase(),                                             true, false),
                (ShowcaseModel.BuildDriveTiersShowcase(),                                           true, false),
                (ShowcaseModel.BuildLanModuleTiersShowcase(),                                       true, false),
                (ShowcaseModel.BuildWanModuleTiersShowcase(),                                       true, false),

                // Handheld Components (T3 reference singles)
                (ComponentItemsModel.BuildCpu(true, 3),          true,  true),
                (ComponentItemsModel.BuildRamStick(3),           true,  false),
                (ComponentItemsModel.BuildGpuCard(3),            true,  false),
                (ComponentItemsModel.BuildStorageDrive(true, 3), true,  false),
                (ComponentItemsModel.BuildLanModule(true, 3),    true,  false),
                (ComponentItemsModel.BuildWanModule(true, 3),    true,  false),
                (ComponentItemsModel.BuildFirewallModule(true),  true,  false),
            };

            var expectedGlbs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var expectedPngs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            int failures = 0;
            foreach (var entry in catalog)
            {
                bool ok = entry.mesh.Validate(out string report);
                Console.WriteLine((ok ? "[OK]   " : "[FAIL] ") + report);
                if (!ok) failures++;

                string glbFile = entry.mesh.Name + ".glb";
                expectedGlbs.Add(glbFile);
                GlbExporter.Export(entry.mesh, Path.Combine(glbDir, glbFile));

                if (entry.renderPng)
                {
                    string pngFile = entry.mesh.Name + ".png";
                    expectedPngs.Add(pngFile);
                    SoftwareRenderer.RenderContactSheet(entry.mesh, Path.Combine(pngDir, pngFile), 1120, 880, entry.topDown);
                }
            }

            // Dedicated single-frame 16:9 Steam Workshop & Stationeers Mod Menu Hero render
            MeshData workshopHero = ShowcaseModel.BuildWorkshopHeroScene();
            bool heroOk = workshopHero.Validate(out string heroReport);
            Console.WriteLine((heroOk ? "[OK]   " : "[FAIL] ") + heroReport);
            if (!heroOk) failures++;
            string heroGlb = workshopHero.Name + ".glb";
            string heroPng = workshopHero.Name + ".png";
            expectedGlbs.Add(heroGlb);
            expectedPngs.Add(heroPng);
            GlbExporter.Export(workshopHero, Path.Combine(glbDir, heroGlb));
            SoftwareRenderer.RenderHeroFrame(
                workshopHero,
                Path.Combine(pngDir, heroPng),
                outW: 1280, outH: 720,
                yawDeg: 25f, pitchDeg: 17f, fovYDeg: 32f,
                fillX: 0.88f, fillY: 0.84f, ssaa: 4);

            // Auto-prune stale .glb / .png files left behind by retired models
            int pruned = PruneStaleFiles(glbDir, "*.glb", expectedGlbs)
                       + PruneStaleFiles(pngDir, "*.png", expectedPngs);

            // Automated cross-asset assembly fit & coplanar Z-fighting validator
            failures += AssemblyFitValidator.RunAllChecks(
                rack, rackSkeleton, workbench,
                computeClosed, computeOpenEmpty,
                storagePopulated, storageEmpty,
                networkPopulated, networkEmpty,
                blankingPlate);

            Console.WriteLine(new string('-', 72));
            Console.WriteLine($"Exported {catalog.Length} .glb files to: {glbDir}");
            Console.WriteLine($"Rendered PNG contact sheets to:      {pngDir}");
            if (pruned > 0)
                Console.WriteLine($"Pruned {pruned} stale output file(s).");
            if (failures > 0)
            {
                Console.Error.WriteLine($"ERROR: {failures} validation / fit failure(s)!");
                return 1;
            }
            Console.WriteLine("All meshes & assembly fit checks passed 100% validation (zero NaNs, zero inverted faces, zero coplanar overlaps).");
            return 0;
        }

        private static int PruneStaleFiles(string dir, string pattern, HashSet<string> expectedNames)
        {
            int count = 0;
            foreach (string path in Directory.GetFiles(dir, pattern))
            {
                if (!expectedNames.Contains(Path.GetFileName(path)))
                {
                    File.Delete(path);
                    count++;
                }
            }
            return count;
        }

        private static void ExportAudioPreviews(string audioDir)
        {
            int sr = RackAudioSynth.DefaultSampleRate;
            (string name, float[] pcm, bool isLoop)[] clips =
            {
                ("Rack_IdleHum.wav",     RackAudioSynth.GenerateRackBaseHum(sr, 5.0f, variant: 0), true),
                ("Rack_IdleHum_v1.wav",  RackAudioSynth.GenerateRackBaseHum(sr, 5.0f, variant: 1), true),
                ("Rack_LoadAirflow.wav", RackAudioSynth.GenerateRackLoadAirflow(sr, 5.0f, variant: 0), true),
                ("Rack_HeavyLoadMix.wav",RackAudioSynth.GenerateCombinedPreview(0.95f, sr, 5.0f), true),
                ("Room_AmbienceBed.wav", RackAudioSynth.GenerateRoomAmbienceBed(sr, 6.0f), true),
                ("Room_LoadBed.wav",     RackAudioSynth.GenerateRackLoadAirflow(sr, 6.0f, variant: 3), true),
                ("Rack_PowerOn.wav",     RackAudioSynth.GenerateRackPowerOn(sr), false),
                ("Rack_LocatePing.wav",  RackAudioSynth.GenerateLocatePing(sr), false)
            };

            Console.WriteLine($"Exporting procedural Rack audio previews ({sr} Hz 16-bit PCM) to: {audioDir}");
            foreach (var c in clips)
            {
                string path = Path.Combine(audioDir, c.name);
                RackAudioSynth.WriteWav16(path, c.pcm, sr);
                double sumSq = 0.0;
                float peak = 0f;
                for (int i = 0; i < c.pcm.Length; i++)
                {
                    float v = c.pcm[i];
                    sumSq += v * (double)v;
                    float a = Math.Abs(v);
                    if (a > peak) peak = a;
                }
                double rmsDb = 20.0 * Math.Log10(Math.Max(1e-6, Math.Sqrt(sumSq / c.pcm.Length)));
                int n = c.pcm.Length;
                // Linear-prediction discontinuity across loop wrap (0 -> completely smooth slope, no click)
                double slopeErr = c.isLoop && n >= 3
                    ? Math.Abs(c.pcm[0] - (2.0 * c.pcm[n - 1] - c.pcm[n - 2]))
                    : 0.0;
                string loopInfo = c.isLoop ? $"loopClick={slopeErr:F5}" : "one-shot";
                Console.WriteLine($"  [WAV] {c.name,-22} {n / (float)sr:F2}s | peak={peak:F2} | rms={rmsDb:F1} dBFS | {loopInfo}");
            }
        }
    }
}
