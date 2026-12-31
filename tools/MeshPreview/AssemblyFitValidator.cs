using System;
using System.Collections.Generic;
using ModularServerRack.Models;
using ProcMeshKit;

namespace ModularServerRack.MeshPreview
{
    /// <summary>
    /// Automated cross-asset mechanical fit, floating-shell, and coplanar Z-fighting validator.
    /// Catches ear-width collisions, rail-notch bleed through faceplates, rear blind-mate dock offsets,
    /// workbench tray seating regressions, detached/floating sub-parts, and different-material coplanar
    /// face flicker on every MeshPreview run.
    /// </summary>
    internal static class AssemblyFitValidator
    {
        public static int RunAllChecks(
            MeshData rack,
            MeshData rackSkeleton,
            MeshData workbench,
            MeshData compute1UClosed,
            MeshData compute1UOpenEmpty,
            MeshData computeClosed,
            MeshData computeOpenEmpty,
            MeshData storagePopulated,
            MeshData storageEmpty,
            MeshData networkPopulated,
            MeshData networkEmpty,
            MeshData blankingPlate,
            MeshData bladeChassisPopulated,
            MeshData bladeChassisEmpty,
            MeshData bladeWorkbench,
            MeshData bladeS1Closed,
            MeshData bladeS1OpenEmpty,
            MeshData bladeH2Closed,
            MeshData bladeH2OpenEmpty,
            MeshData bladeG1Closed,
            MeshData bladeG1OpenEmpty,
            MeshData accessSwitchPop,
            MeshData accessSwitchEmpty,
            MeshData coreSwitchPop,
            MeshData coreSwitchEmpty,
            MeshData wanRouterPop,
            MeshData wanRouterEmpty,
            MeshData fwAppliancePop,
            MeshData fwApplianceEmpty)
        {
            int failures = 0;

            Console.WriteLine(new string('-', 72));
            Console.WriteLine("Assembly Fit & Coplanar Overlap Checks:");

            // 1. Server ear width == RackSpecs.ServerEarWidth (772mm) & strictly clear of +-0.388m rack tie-plates
            const float tiePlateInnerX = 0.388f;
            failures += CheckEarWidth(compute1UClosed, tiePlateInnerX);
            failures += CheckEarWidth(computeClosed, tiePlateInnerX);
            failures += CheckEarWidth(bladeChassisPopulated, tiePlateInnerX);
            failures += CheckEarWidth(storagePopulated, tiePlateInnerX);
            failures += CheckEarWidth(networkPopulated, tiePlateInnerX);
            failures += CheckEarWidth(accessSwitchPop, tiePlateInnerX);
            failures += CheckEarWidth(coreSwitchPop, tiePlateInnerX);
            failures += CheckEarWidth(wanRouterPop, tiePlateInnerX);
            failures += CheckEarWidth(fwAppliancePop, tiePlateInnerX);
            failures += CheckEarWidth(blankingPlate, tiePlateInnerX);

            // 2. Rack front U-rails sit flush behind mounted server ears (0.0mm interpenetration/gap) and notches stay behind ear fronts
            MeshData[] rackMountedUnits =
            {
                compute1UClosed, computeClosed, bladeChassisPopulated, storagePopulated, networkPopulated,
                accessSwitchPop, coreSwitchPop, wanRouterPop, fwAppliancePop, blankingPlate
            };
            failures += CheckRackRailAndEarAlignment(rack, rackMountedUnits);

            // 3. Rear blind-mate dock vertical + horizontal Z mating with Rack backplane sockets
            failures += CheckRearDockAlignment(rack, compute1UClosed, bottomU: 9, spanU: 1);
            failures += CheckRearDockAlignment(rack, computeClosed, bottomU: 4, spanU: 2);
            failures += CheckRearDockAlignment(rack, bladeChassisPopulated, bottomU: 0, spanU: 4);
            failures += CheckRearDockAlignment(rack, storagePopulated, bottomU: 0, spanU: 2);
            failures += CheckRearDockAlignment(rack, networkPopulated, bottomU: 10, spanU: 1);
            failures += CheckRearDockAlignment(rack, accessSwitchPop, bottomU: 11, spanU: 1);
            failures += CheckRearDockAlignment(rack, coreSwitchPop, bottomU: 6, spanU: 2);
            failures += CheckRearDockAlignment(rack, wanRouterPop, bottomU: 10, spanU: 1);
            failures += CheckRearDockAlignment(rack, fwAppliancePop, bottomU: 9, spanU: 1);

            // 4. All 6 component item families fit cleanly inside the Workbench 376x214mm Parts Tray pockets
            failures += CheckWorkbenchTrayFit();
            failures += CheckBladeWorkbenchTrayFit();

            // 5. Coplanar different-material Z-fighting scanner across all primary meshes
            MeshData[] zScanTargets =
            {
                rack,
                rackSkeleton,
                workbench,
                bladeWorkbench,
                compute1UClosed,
                compute1UOpenEmpty,
                computeClosed,
                computeOpenEmpty,
                bladeChassisEmpty,
                bladeS1Closed,
                bladeS1OpenEmpty,
                bladeH2Closed,
                bladeH2OpenEmpty,
                bladeG1Closed,
                bladeG1OpenEmpty,
                storageEmpty,
                networkEmpty,
                accessSwitchEmpty,
                coreSwitchEmpty,
                wanRouterEmpty,
                fwApplianceEmpty,
                blankingPlate,
                DiagnosticCartridgeModel.Build(),

                // Populated units (item meshes seated inside their chassis)
                ComputeServer1UModel.Build(openLid: true, populated: true),
                ComputeServerModel.Build(openLid: true, populated: true),
                ComputeBladeModel.Build(BladeModelKind.Standard, openLid: true, populatedHardware: true, previewTier: 4),
                ComputeBladeModel.Build(BladeModelKind.Heavy, openLid: true, populatedHardware: true, previewTier: 4),
                ComputeBladeModel.Build(BladeModelKind.Gpu, openLid: true, populatedHardware: true, previewTier: 4),
                BladeWorkbenchModel.Build(populatedPreview: true, previewBlade: BladeModelKind.Heavy),
                bladeChassisPopulated,
                storagePopulated,
                networkPopulated,
                accessSwitchPop,
                coreSwitchPop,
                wanRouterPop,
                fwAppliancePop,

                // Construction kits (one per silhouette)
                KitModels.BuildHardwareKit("ItemKitServerRack", MaterialRole.AccentOrange, KitVariant.RackCrate),
                KitModels.BuildHardwareKit("ItemKitWorkbench", MaterialRole.AccentRed, KitVariant.WorkbenchChest),
                KitModels.BuildHardwareKit("ItemKitServerUnits", MaterialRole.AccentBlue, KitVariant.ServerFlightCase)
            };
            int floatingChecked = 0;
            int floatingFailures = 0;
            foreach (MeshData m in zScanTargets)
            {
                failures += CheckCoplanarDifferentMaterialOverlaps(m);
                floatingChecked++;
                int ff = CheckFloatingShells(m);
                floatingFailures += ff;
                failures += ff;
            }

            // 6. Every handheld item tier: coplanar scan + floating-shell check + triangle budget
            for (int tier = 1; tier <= 4; tier++)
            {
                MeshData[] items =
                {
                    ComponentItemsModel.BuildCpu(true, tier),
                    ComponentItemsModel.BuildRamStick(tier),
                    ComponentItemsModel.BuildGpuCard(tier),
                    ComponentItemsModel.BuildStorageDrive(true, tier, includeDynamicFaultLeds: true),
                    ComponentItemsModel.BuildLanModule(true, tier),
                    ComponentItemsModel.BuildWanModule(true, tier),
                    ComponentItemsModel.BuildFirewallModule(true, tier)
                };
                foreach (MeshData item in items)
                {
                    failures += CheckCoplanarDifferentMaterialOverlaps(item);
                    floatingChecked++;
                    int ff = CheckFloatingShells(item);
                    floatingFailures += ff;
                    failures += ff;
                    failures += CheckItemTriangleBudget(item);
                }
            }

            if (floatingFailures == 0)
                Console.WriteLine($"[FIT]  FloatingShells: {floatingChecked}/{floatingChecked} meshes verified (0 detached shells)");

            return failures;
        }

        private static int CheckEarWidth(MeshData unit, float tiePlateInnerX)
        {
            Bounds3 b = unit.ComputeBounds();
            float width = b.Max.X - b.Min.X;
            float maxAbsX = Math.Max(Math.Abs(b.Min.X), Math.Abs(b.Max.X));
            float expected = RackSpecs.ServerEarWidth;

            if (Math.Abs(width - expected) > 0.001f || maxAbsX >= tiePlateInnerX - 0.001f)
            {
                Console.WriteLine($"[FAIL] EarFit {unit.Name}: width={width * 1000f:F1}mm (expected {expected * 1000f:F1}mm), max|X|={maxAbsX * 1000f:F1}mm vs tie-plate {tiePlateInnerX * 1000f:F1}mm");
                return 1;
            }
            Console.WriteLine($"[FIT]  EarFit {unit.Name}: width={width * 1000f:F1}mm, clearance={(tiePlateInnerX - maxAbsX) * 1000f:F1}mm to corner tie-plates");
            return 0;
        }

        private static int CheckRackRailAndEarAlignment(MeshData rack, MeshData[] units)
        {
            float railFrontZ = float.PositiveInfinity;
            float notchFrontZ = float.PositiveInfinity;
            for (int r = 0; r < rack.MaterialRoles.Count; r++)
            {
                MaterialRole role = rack.MaterialRoles[r];
                var tris = rack.GetTriangles(role);
                for (int i = 0; i < tris.Count; i += 3)
                {
                    Vec3 a = rack.Vertices[tris[i]];
                    Vec3 b = rack.Vertices[tris[i + 1]];
                    Vec3 c = rack.Vertices[tris[i + 2]];
                    float cy = (a.Y + b.Y + c.Y) / 3f;
                    float cx = (a.X + b.X + c.X) / 3f;
                    if (cy < RackSpecs.RailBottomY + 0.005f || cy > RackSpecs.RailTopY - 0.005f) continue;
                    if (Math.Abs(cx) < 0.352f || Math.Abs(cx) > 0.386f) continue;
                    float triMinZ = Math.Min(a.Z, Math.Min(b.Z, c.Z));
                    if (triMinZ < notchFrontZ) notchFrontZ = triMinZ;
                    if (role == MaterialRole.BrushedMetal && triMinZ < railFrontZ) railFrontZ = triMinZ;
                }
            }

            float earFrontZ = RackSpecs.ServerFrontFaceZ + RackSpecs.ServerEarFrontOffsetZ; // -0.4310
            float notchMargin = notchFrontZ - earFrontZ;
            int failures = 0;
            if (notchMargin < 0.001f)
            {
                Console.WriteLine($"[FAIL] RackRailClearance: rail geometry at Z={notchFrontZ:F4} protrudes past earFrontZ={earFrontZ:F4} (margin={notchMargin * 1000f:F1}mm)");
                failures++;
            }
            else
            {
                Console.WriteLine($"[FIT]  RackRailClearance: front-most rail notch at Z={notchFrontZ:F4} ({notchMargin * 1000f:F1}mm behind server ear front)");
            }

            // Verify every rack-mountable unit's mounting ear back face kisses the front U-rail face flush (zero interpenetration!)
            foreach (MeshData unit in units)
            {
                float earMaxLocalZ = float.NegativeInfinity;
                var earTris = unit.GetTriangles(MaterialRole.BrushedMetal);
                for (int i = 0; i < earTris.Count; i++)
                {
                    Vec3 v = unit.Vertices[earTris[i]];
                    if (Math.Abs(v.X) >= RackSpecs.RailOpeningWidth * 0.5f + 0.001f && v.Z > -0.005f && v.Z < 0.040f)
                    {
                        if (v.Z > earMaxLocalZ) earMaxLocalZ = v.Z;
                    }
                }
                float earBackRackZ = RackSpecs.ServerFrontFaceZ + earMaxLocalZ;
                float dz = earBackRackZ - railFrontZ; // positive = ear clips into rail, negative = air gap
                if (Math.Abs(dz) > 0.0005f)
                {
                    Console.WriteLine($"[FAIL] RailEarMate {unit.Name}: earBackZ={earBackRackZ:F4} vs railFrontZ={railFrontZ:F4} (dz={dz * 1000f:F2}mm)");
                    failures++;
                }
            }
            if (failures == 0)
                Console.WriteLine($"[FIT]  RailEarMate: {units.Length}/{units.Length} units bolt flush onto front U-rails at Z={railFrontZ:F4} (0.0mm clip/gap)");

            return failures;
        }

        private static int CheckRearDockAlignment(MeshData rack, MeshData unit, int bottomU, int spanU)
        {
            // Find the server's rear GoldContact connector pins (local Z > 0.80m)
            float uMinY = float.PositiveInfinity, uMaxY = float.NegativeInfinity, uMaxZ = float.NegativeInfinity;
            var goldTris = unit.GetTriangles(MaterialRole.GoldContact);
            for (int i = 0; i < goldTris.Count; i++)
            {
                Vec3 v = unit.Vertices[goldTris[i]];
                if (v.Z < 0.80f) continue;
                if (v.Y < uMinY) uMinY = v.Y;
                if (v.Y > uMaxY) uMaxY = v.Y;
                if (v.Z > uMaxZ) uMaxZ = v.Z;
            }

            // Find the rack backplane GoldContact socket face (Z > 0.40m)
            float rMinZ = float.PositiveInfinity;
            var rackGold = rack.GetTriangles(MaterialRole.GoldContact);
            for (int i = 0; i < rackGold.Count; i++)
            {
                Vec3 v = rack.Vertices[rackGold[i]];
                if (v.Z < 0.38f) continue;
                if (v.Z < rMinZ) rMinZ = v.Z;
            }

            Vec3 mountOrigin = RackSpecs.GetRackMountOrigin(bottomU, spanU);
            float dockCenterY = mountOrigin.Y + (uMinY + uMaxY) * 0.5f;
            float dockTipZ = mountOrigin.Z + uMaxZ;

            // Nearest 1U socket center Y in the Rack
            float bestDy = float.PositiveInfinity;
            for (int u = 0; u < RackSpecs.TotalUnits; u++)
            {
                float dy = Math.Abs(dockCenterY - RackSpecs.GetUnitCenterY(u, 1));
                if (dy < bestDy) bestDy = dy;
            }

            float dz = dockTipZ - rMinZ; // positive = penetration into socket, 0 = flush kiss
            if (bestDy > 0.002f || Math.Abs(dz) > 0.002f)
            {
                Console.WriteLine($"[FAIL] RearDock {unit.Name}: dy={bestDy * 1000f:F1}mm, dz={dz * 1000f:F1}mm (dockTipZ={dockTipZ:F4} vs rackSocketZ={rMinZ:F4})");
                return 1;
            }
            Console.WriteLine($"[FIT]  RearDock {unit.Name}: dy={bestDy * 1000f:F1}mm, dz={dz * 1000f:F1}mm (flush kiss at Z={dockTipZ:F4})");
            return 0;
        }

        private static int CheckWorkbenchTrayFit()
        {
            // Validate all 14 typed staging slots (Top 4 GPU, Middle 8 RAM, Bottom 2 CPU) using heaviest T4 parts!
            float trayX = RackSpecs.WorkbenchTrayCenterX;
            float innerHalfW = (RackSpecs.WorkbenchTrayWidth - 0.032f) * 0.5f; // 0.204m
            float innerMinX = trayX - innerHalfW;
            float innerMaxX = trayX + innerHalfW;

            int failures = 0;

            // Helper to measure world-space AABB of a part placed at a staging slot origin
            (float minX, float maxX, float minY, float maxY, float minZ, float maxZ) Measure(MeshData m, Vec3 pos)
            {
                float x0 = float.PositiveInfinity, x1 = float.NegativeInfinity;
                float y0 = float.PositiveInfinity, y1 = float.NegativeInfinity;
                float z0 = float.PositiveInfinity, z1 = float.NegativeInfinity;
                foreach (Vec3 v in m.Vertices)
                {
                    Vec3 p = v + pos + new Vec3(0f, 0.0005f, 0f);
                    if (p.X < x0) x0 = p.X; if (p.X > x1) x1 = p.X;
                    if (p.Y < y0) y0 = p.Y; if (p.Y > y1) y1 = p.Y;
                    if (p.Z < z0) z0 = p.Z; if (p.Z > z1) z1 = p.Z;
                }
                return (x0, x1, y0, y1, z0, z1);
            }

            // 1. Top Zone: 4x GPU T4 (Z in [+0.024 .. +0.394])
            MeshData gpuT4 = ComponentItemsModel.BuildGpuCard(4);
            float prevMaxX = float.NegativeInfinity;
            float minGpuGap = float.PositiveInfinity;
            for (int g = 0; g < RackSpecs.WorkbenchGpuStagingCount; g++)
            {
                var b = Measure(gpuT4, RackSpecs.GetWorkbenchGpuSlotPos(g));
                if (g > 0) minGpuGap = Math.Min(minGpuGap, b.minX - prevMaxX);
                prevMaxX = b.maxX;
                if (b.minX < innerMinX || b.maxX > innerMaxX || b.minZ < 0.024f || b.maxZ > 0.394f || b.minY < RackSpecs.WorkbenchTrayMatTopY)
                {
                    Console.WriteLine($"[FAIL] TrayFit GPU#{g + 1} T4 out of zone: X=[{b.minX:F3}..{b.maxX:F3}], Z=[{b.minZ:F3}..{b.maxZ:F3}], minY={b.minY:F4}");
                    failures++;
                }
            }
            if (minGpuGap < 0.005f) { Console.WriteLine($"[FAIL] TrayFit GPU T4 inter-card gap={minGpuGap * 1000f:F1}mm"); failures++; }
            else Console.WriteLine($"[FIT]  TrayFit 4x GPU T4 (Top): gap={minGpuGap * 1000f:F1}mm between cards, inside [+0.024..+0.394]");

            // 2. Middle Zone: 8x RAM T4 (Z in [-0.202 .. +0.008])
            MeshData ramT4 = ComponentItemsModel.BuildRamStick(4);
            prevMaxX = float.NegativeInfinity;
            float minRamGap = float.PositiveInfinity;
            for (int r = 0; r < RackSpecs.WorkbenchRamStagingCount; r++)
            {
                var b = Measure(ramT4, RackSpecs.GetWorkbenchRamSlotPos(r));
                if (r > 0) minRamGap = Math.Min(minRamGap, b.minX - prevMaxX);
                prevMaxX = b.maxX;
                if (b.minX < innerMinX || b.maxX > innerMaxX || b.minZ < -0.202f || b.maxZ > 0.008f || b.minY < RackSpecs.WorkbenchTrayMatTopY)
                {
                    Console.WriteLine($"[FAIL] TrayFit RAM#{r + 1} T4 out of zone: X=[{b.minX:F3}..{b.maxX:F3}], Z=[{b.minZ:F3}..{b.maxZ:F3}], minY={b.minY:F4}");
                    failures++;
                }
            }
            if (minRamGap < 0.005f) { Console.WriteLine($"[FAIL] TrayFit RAM T4 inter-stick gap={minRamGap * 1000f:F1}mm"); failures++; }
            else Console.WriteLine($"[FIT]  TrayFit 8x RAM T4 (Mid): gap={minRamGap * 1000f:F1}mm between sticks, inside [-0.202..+0.008]");

            // 3. Bottom Zone: 2x CPU T4 (Z in [-0.414 .. -0.218])
            MeshData cpuT4 = ComponentItemsModel.BuildCpu(true, 4);
            prevMaxX = float.NegativeInfinity;
            float minCpuGap = float.PositiveInfinity;
            for (int c = 0; c < RackSpecs.WorkbenchCpuStagingCount; c++)
            {
                var b = Measure(cpuT4, RackSpecs.GetWorkbenchCpuSlotPos(c));
                if (c > 0) minCpuGap = Math.Min(minCpuGap, b.minX - prevMaxX);
                prevMaxX = b.maxX;
                if (b.minX < innerMinX || b.maxX > innerMaxX || b.minZ < -0.414f || b.maxZ > -0.218f || b.minY < RackSpecs.WorkbenchTrayMatTopY)
                {
                    Console.WriteLine($"[FAIL] TrayFit CPU#{c + 1} T4 out of zone: X=[{b.minX:F3}..{b.maxX:F3}], Z=[{b.minZ:F3}..{b.maxZ:F3}], minY={b.minY:F4}");
                    failures++;
                }
            }
            if (minCpuGap < 0.010f) { Console.WriteLine($"[FAIL] TrayFit CPU T4 inter-socket gap={minCpuGap * 1000f:F1}mm"); failures++; }
            else Console.WriteLine($"[FIT]  TrayFit 2x CPU T4 (Bot): gap={minCpuGap * 1000f:F1}mm between sockets, inside [-0.414..-0.218]");

            return failures;
        }

        private static int CheckBladeWorkbenchTrayFit()
        {
            const float rim = 0.016f;
            float halfW = RackSpecs.BladeWorkbenchTrayWidth * 0.5f - rim;
            float halfD = RackSpecs.BladeWorkbenchTrayDepth * 0.5f - rim;
            float minX = RackSpecs.BladeWorkbenchTrayCenterX - halfW, maxX = RackSpecs.BladeWorkbenchTrayCenterX + halfW;
            float minZ = RackSpecs.BladeWorkbenchTrayCenterZ - halfD, maxZ = RackSpecs.BladeWorkbenchTrayCenterZ + halfD;

            int failures = 0;
            for (int tier = 1; tier <= 4; tier++)
            {
                var parts = new List<(string name, Vec3 min, Vec3 max)>();
                void Place(string name, MeshData m, Vec3 pos)
                {
                    Bounds3 b = m.ComputeBounds();
                    parts.Add((name, b.Min + pos, b.Max + pos));
                }

                for (int c = 0; c < RackSpecs.BladeWorkbenchCpuCount; c++)
                    Place($"CPU#{c + 1}", ComponentItemsModel.BuildCpu(true, tier), RackSpecs.GetBladeWorkbenchCpuSlotPos(c));
                Place("GPU", ComponentItemsModel.BuildGpuCard(tier), RackSpecs.GetBladeWorkbenchGpuSlotPos());
                for (int r = 0; r < RackSpecs.BladeWorkbenchRamCount; r++)
                    Place($"RAM#{r + 1}", ComponentItemsModel.BuildRamStick(tier), RackSpecs.GetBladeWorkbenchRamSlotPos(r));

                for (int i = 0; i < parts.Count; i++)
                {
                    var p = parts[i];
                    if (p.min.X < minX || p.max.X > maxX || p.min.Z < minZ || p.max.Z > maxZ || p.min.Y < RackSpecs.WorkbenchTrayMatTopY)
                    {
                        Console.WriteLine($"[FAIL] BladeTrayFit {p.name} T{tier} outside tray: {p.min} .. {p.max}");
                        failures++;
                    }
                    for (int j = i + 1; j < parts.Count; j++)
                    {
                        var q = parts[j];
                        if (p.min.X < q.max.X && q.min.X < p.max.X && p.min.Z < q.max.Z && q.min.Z < p.max.Z)
                        {
                            Console.WriteLine($"[FAIL] BladeTrayFit T{tier}: {p.name} overlaps {q.name}");
                            failures++;
                        }
                    }
                }
            }
            if (failures == 0)
                Console.WriteLine("[FIT]  BladeTrayFit 2x CPU, 1x GPU, 16x RAM: all tiers inside tray, no overlaps");
            return failures;
        }

        private const int ItemTriangleBudget = 850; // ART_DIRECTION.md section 3.4

        private static int CheckItemTriangleBudget(MeshData item)
        {
            if (item.TotalTriangleCount <= ItemTriangleBudget) return 0;
            Console.WriteLine($"[FAIL] TriBudget {item.Name}: {item.TotalTriangleCount} tris (limit {ItemTriangleBudget})");
            return 1;
        }

        private struct Tri2D
        {
            public MaterialRole Role;
            public float PlaneCoord;
            public float U0, V0, U1, V1, U2, V2;
            public float MinU, MaxU, MinV, MaxV;
        }

        private static int CheckCoplanarDifferentMaterialOverlaps(MeshData mesh)
        {
            // Bucket axis-aligned triangles by (axis 0..2, sign +-1, plane quantized to 0.5mm)
            var buckets = new Dictionary<(int axis, int sign, int qPlane), List<Tri2D>>();

            for (int r = 0; r < mesh.MaterialRoles.Count; r++)
            {
                MaterialRole role = mesh.MaterialRoles[r];
                var tris = mesh.GetTriangles(role);
                for (int i = 0; i < tris.Count; i += 3)
                {
                    Vec3 a = mesh.Vertices[tris[i]];
                    Vec3 b = mesh.Vertices[tris[i + 1]];
                    Vec3 c = mesh.Vertices[tris[i + 2]];
                    Vec3 n = Vec3.Cross(b - a, c - a);
                    float len = n.Length;
                    if (len < 1e-9f) continue;
                    n = n * (1f / len);

                    int axis = -1, sign = 0;
                    if (Math.Abs(n.X) > 0.999f) { axis = 0; sign = n.X > 0 ? 1 : -1; }
                    else if (Math.Abs(n.Y) > 0.999f) { axis = 1; sign = n.Y > 0 ? 1 : -1; }
                    else if (Math.Abs(n.Z) > 0.999f) { axis = 2; sign = n.Z > 0 ? 1 : -1; }
                    if (axis < 0) continue;

                    float plane = axis == 0 ? a.X : (axis == 1 ? a.Y : a.Z);
                    int q = (int)Math.Round(plane / 0.0005f);

                    Tri2D t = Project2D(role, plane, axis, a, b, c);
                    var key = (axis, sign, q);
                    if (!buckets.TryGetValue(key, out List<Tri2D> list))
                    {
                        list = new List<Tri2D>();
                        buckets[key] = list;
                    }
                    list.Add(t);
                }
            }

            int overlapCount = 0;
            var reportedPairs = new HashSet<(MaterialRole, MaterialRole, int, int)>();
            foreach (var kv in buckets)
            {
                int ownCount = kv.Value.Count;
                var list = new List<Tri2D>(kv.Value);
                // Near-equal planes can round into neighboring buckets, so also compare against the next one up
                if (buckets.TryGetValue((kv.Key.axis, kv.Key.sign, kv.Key.qPlane + 1), out List<Tri2D> nextBucket))
                    list.AddRange(nextBucket);
                if (list.Count < 2) continue;

                for (int i = 0; i < ownCount; i++)
                {
                    Tri2D t1 = list[i];
                    for (int j = i + 1; j < list.Count; j++)
                    {
                        Tri2D t2 = list[j];
                        if (t1.Role == t2.Role) continue;
                        if (Math.Abs(t1.PlaneCoord - t2.PlaneCoord) > 0.00015f) continue;
                        if (t1.MaxU <= t2.MinU || t2.MaxU <= t1.MinU) continue;
                        if (t1.MaxV <= t2.MinV || t2.MaxV <= t1.MinV) continue;

                        if (HasExposedOverlap(mesh, kv.Key.axis, kv.Key.sign, t1, t2))
                        {
                            var rA = t1.Role < t2.Role ? t1.Role : t2.Role;
                            var rB = t1.Role < t2.Role ? t2.Role : t1.Role;
                            if (reportedPairs.Add((rA, rB, kv.Key.axis, kv.Key.qPlane)))
                            {
                                string axisName = kv.Key.axis == 0 ? "X" : (kv.Key.axis == 1 ? "Y" : "Z");
                                string signStr = kv.Key.sign > 0 ? "+" : "-";
                                Console.WriteLine($"[FAIL] Coplanar {mesh.Name}: {rA} vs {rB} on {signStr}{axisName} = {t1.PlaneCoord:F4}m");
                                overlapCount++;
                            }
                        }
                    }
                }
            }

            if (overlapCount == 0)
                Console.WriteLine($"[FIT]  Coplanar {mesh.Name}: 0 different-material coplanar overlaps");
            return overlapCount;
        }

        private static Tri2D Project2D(MaterialRole role, float plane, int axis, Vec3 a, Vec3 b, Vec3 c)
        {
            float u0, v0, u1, v1, u2, v2;
            if (axis == 0)      { u0 = a.Y; v0 = a.Z; u1 = b.Y; v1 = b.Z; u2 = c.Y; v2 = c.Z; }
            else if (axis == 1) { u0 = a.X; v0 = a.Z; u1 = b.X; v1 = b.Z; u2 = c.X; v2 = c.Z; }
            else                { u0 = a.X; v0 = a.Y; u1 = b.X; v1 = b.Y; u2 = c.X; v2 = c.Y; }

            return new Tri2D
            {
                Role = role,
                PlaneCoord = plane,
                U0 = u0, V0 = v0, U1 = u1, V1 = v1, U2 = u2, V2 = v2,
                MinU = Math.Min(u0, Math.Min(u1, u2)),
                MaxU = Math.Max(u0, Math.Max(u1, u2)),
                MinV = Math.Min(v0, Math.Min(v1, v2)),
                MaxV = Math.Max(v0, Math.Max(v1, v2))
            };
        }

        private const float MinOverlapArea = 1e-7f; // 0.1 mm^2: ignores edge-touching neighbors

        /// <summary>
        /// True when two coplanar triangles overlap somewhere a player could see it. Overlaps enclosed by another
        /// solid (e.g. fin bottoms resting on a coldplate) can never flicker, so they are not reported.
        /// </summary>
        private static bool HasExposedOverlap(MeshData mesh, int axis, int sign, Tri2D a, Tri2D b)
        {
            List<(float u, float v)> poly = IntersectTriangles(a, b);
            if (poly.Count < 3 || Math.Abs(SignedArea(poly)) < MinOverlapArea) return false;

            float cu = 0f, cv = 0f;
            foreach (var p in poly) { cu += p.u / poly.Count; cv += p.v / poly.Count; }

            // Sample just in front of the outermost of the two faces: overlap center + points near each corner
            float plane = (sign > 0 ? Math.Max(a.PlaneCoord, b.PlaneCoord) : Math.Min(a.PlaneCoord, b.PlaneCoord)) + sign * 0.00002f;
            if (!IsInsideSolid(mesh, Unproject(axis, plane, cu, cv))) return true;
            foreach (var p in poly)
            {
                if (!IsInsideSolid(mesh, Unproject(axis, plane, cu + (p.u - cu) * 0.9f, cv + (p.v - cv) * 0.9f)))
                    return true;
            }
            return false;
        }

        private static Vec3 Unproject(int axis, float plane, float u, float v) =>
            axis == 0 ? new Vec3(plane, u, v) : (axis == 1 ? new Vec3(u, plane, v) : new Vec3(u, v, plane));

        // Skewed so rays do not run along axis-aligned faces and edges
        private static readonly Vec3[] ProbeDirections =
        {
            new Vec3(0.8111f, 0.4637f, 0.3563f),
            new Vec3(-0.3719f, 0.8423f, -0.3901f),
            new Vec3(0.2913f, -0.5171f, -0.8049f)
        };

        /// <summary>
        /// Counts surface exits minus entries along a ray; positive means the point sits inside at least one closed part.
        /// All probes must agree, because open-backed parts (pilot lamps) can skew a single ray.
        /// </summary>
        private static bool IsInsideSolid(MeshData mesh, Vec3 point)
        {
            foreach (Vec3 dir in ProbeDirections)
            {
                int depth = 0;
                for (int r = 0; r < mesh.MaterialRoles.Count; r++)
                {
                    var tris = mesh.GetTriangles(mesh.MaterialRoles[r]);
                    for (int i = 0; i < tris.Count; i += 3)
                    {
                        Vec3 a = mesh.Vertices[tris[i]];
                        Vec3 e1 = mesh.Vertices[tris[i + 1]] - a;
                        Vec3 e2 = mesh.Vertices[tris[i + 2]] - a;
                        Vec3 h = Vec3.Cross(dir, e2);
                        float det = Vec3.Dot(e1, h);
                        if (Math.Abs(det) < 1e-14f) continue;
                        Vec3 s = point - a;
                        float u = Vec3.Dot(s, h) / det;
                        if (u < 0f || u > 1f) continue;
                        Vec3 q = Vec3.Cross(s, e1);
                        float v = Vec3.Dot(dir, q) / det;
                        if (v < 0f || u + v > 1f) continue;
                        if (Vec3.Dot(e2, q) / det <= 0f) continue;
                        depth += Vec3.Dot(Vec3.Cross(e1, e2), dir) > 0f ? 1 : -1;
                    }
                }
                if (depth <= 0) return false;
            }
            return true;
        }

        // Sutherland-Hodgman clip of triangle a against triangle b
        private static List<(float u, float v)> IntersectTriangles(Tri2D a, Tri2D b)
        {
            var poly = new List<(float u, float v)> { (a.U0, a.V0), (a.U1, a.V1), (a.U2, a.V2) };
            var clip = new List<(float u, float v)> { (b.U0, b.V0), (b.U1, b.V1), (b.U2, b.V2) };
            if (SignedArea(clip) < 0f) clip.Reverse();

            for (int i = 0; i < 3 && poly.Count > 0; i++)
            {
                var c0 = clip[i];
                var c1 = clip[(i + 1) % 3];
                float Side((float u, float v) p) => (c1.u - c0.u) * (p.v - c0.v) - (c1.v - c0.v) * (p.u - c0.u);

                var next = new List<(float u, float v)>();
                for (int k = 0; k < poly.Count; k++)
                {
                    var p = poly[k];
                    var q = poly[(k + 1) % poly.Count];
                    float dp = Side(p), dq = Side(q);
                    if (dp >= 0f) next.Add(p);
                    if ((dp >= 0f) != (dq >= 0f))
                    {
                        float t = dp / (dp - dq);
                        next.Add((p.u + (q.u - p.u) * t, p.v + (q.v - p.v) * t));
                    }
                }
                poly = next;
            }
            return poly;
        }

        private static float SignedArea(List<(float u, float v)> poly)
        {
            float area = 0f;
            var o = poly[0]; // relative to one corner to keep float precision on tiny polygons
            for (int i = 1; i + 1 < poly.Count; i++)
                area += (poly[i].u - o.u) * (poly[i + 1].v - o.v) - (poly[i + 1].u - o.u) * (poly[i].v - o.v);
            return area * 0.5f;
        }

        private struct ShellInfo
        {
            public int TriCount;
            public float MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
            public HashSet<MaterialRole> Roles;
        }

        /// <summary>
        /// Groups triangles into topologically connected shells (welded at 0.05mm) and verifies every shell
        /// is physically attached (within 0.35mm AABB contact) to the main mesh body. Catches detached panels,
        /// floating LEDs/bolts/handles, and ungrounded sub-assemblies automatically on every MeshPreview build.
        /// </summary>
        private static int CheckFloatingShells(MeshData mesh)
        {
            const float weldScale = 20000f;          // 0.05mm vertex welding tolerance
            const float contactTolerance = 0.00035f; // 0.35mm physical touch/overlap threshold
            const float contactTolSq = contactTolerance * contactTolerance;

            // Flatten triangles across all material roles
            var triA = new List<int>();
            var triB = new List<int>();
            var triC = new List<int>();
            var triRole = new List<MaterialRole>();
            for (int r = 0; r < mesh.MaterialRoles.Count; r++)
            {
                MaterialRole role = mesh.MaterialRoles[r];
                var tris = mesh.GetTriangles(role);
                for (int i = 0; i < tris.Count; i += 3)
                {
                    triA.Add(tris[i]);
                    triB.Add(tris[i + 1]);
                    triC.Add(tris[i + 2]);
                    triRole.Add(role);
                }
            }

            int triCount = triA.Count;
            if (triCount == 0) return 0;

            // Quantize vertices to weld shared positions across split flat-shaded faces
            int vertCount = mesh.Vertices.Count;
            var vertKey = new (int x, int y, int z)[vertCount];
            for (int i = 0; i < vertCount; i++)
            {
                Vec3 v = mesh.Vertices[i];
                vertKey[i] = ((int)Math.Round(v.X * weldScale), (int)Math.Round(v.Y * weldScale), (int)Math.Round(v.Z * weldScale));
            }

            var keyToTris = new Dictionary<(int, int, int), List<int>>(vertCount);
            void IndexVert(int vi, int ti)
            {
                var k = vertKey[vi];
                if (!keyToTris.TryGetValue(k, out List<int> list))
                {
                    list = new List<int>(6);
                    keyToTris[k] = list;
                }
                list.Add(ti);
            }

            for (int ti = 0; ti < triCount; ti++)
            {
                IndexVert(triA[ti], ti);
                IndexVert(triB[ti], ti);
                IndexVert(triC[ti], ti);
            }

            // BFS connected components by welded vertex -> geometric shells
            var visited = new bool[triCount];
            var stack = new Stack<int>();
            var shells = new List<ShellInfo>();

            for (int ti = 0; ti < triCount; ti++)
            {
                if (visited[ti]) continue;
                visited[ti] = true;
                stack.Push(ti);

                float x0 = float.PositiveInfinity, y0 = float.PositiveInfinity, z0 = float.PositiveInfinity;
                float x1 = float.NegativeInfinity, y1 = float.NegativeInfinity, z1 = float.NegativeInfinity;
                int count = 0;
                var roles = new HashSet<MaterialRole>();

                while (stack.Count > 0)
                {
                    int cur = stack.Pop();
                    count++;
                    roles.Add(triRole[cur]);

                    int a = triA[cur], b = triB[cur], c = triC[cur];
                    ExpandAabb(mesh.Vertices[a], ref x0, ref y0, ref z0, ref x1, ref y1, ref z1);
                    ExpandAabb(mesh.Vertices[b], ref x0, ref y0, ref z0, ref x1, ref y1, ref z1);
                    ExpandAabb(mesh.Vertices[c], ref x0, ref y0, ref z0, ref x1, ref y1, ref z1);

                    PushNeighbors(vertKey[a], keyToTris, visited, stack);
                    PushNeighbors(vertKey[b], keyToTris, visited, stack);
                    PushNeighbors(vertKey[c], keyToTris, visited, stack);
                }

                shells.Add(new ShellInfo
                {
                    TriCount = count,
                    MinX = x0, MinY = y0, MinZ = z0,
                    MaxX = x1, MaxY = y1, MaxZ = z1,
                    Roles = roles
                });
            }

            int n = shells.Count;
            if (n <= 1) return 0;

            // Sweep-and-prune along X to build physical AABB proximity graph
            shells.Sort((s1, s2) => s1.MinX.CompareTo(s2.MinX));
            var adj = new List<int>[n];
            for (int i = 0; i < n; i++) adj[i] = new List<int>(4);

            for (int i = 0; i < n; i++)
            {
                ShellInfo a = shells[i];
                for (int j = i + 1; j < n; j++)
                {
                    ShellInfo b = shells[j];
                    float dx = b.MinX - a.MaxX;
                    if (dx > contactTolerance) break;
                    if (dx < 0f) dx = 0f;

                    float dy = AabbAxisGap(a.MinY, a.MaxY, b.MinY, b.MaxY);
                    if (dy > contactTolerance) continue;
                    float dz = AabbAxisGap(a.MinZ, a.MaxZ, b.MinZ, b.MaxZ);
                    if (dz > contactTolerance) continue;

                    if (dx * dx + dy * dy + dz * dz <= contactTolSq)
                    {
                        adj[i].Add(j);
                        adj[j].Add(i);
                    }
                }
            }

            // Cluster physically touching shells
            var cVis = new bool[n];
            var clusters = new List<(List<int> indices, int totalTris)>();
            var cStack = new Stack<int>();

            for (int i = 0; i < n; i++)
            {
                if (cVis[i]) continue;
                cVis[i] = true;
                cStack.Push(i);
                var members = new List<int>();
                int tris = 0;
                while (cStack.Count > 0)
                {
                    int u = cStack.Pop();
                    members.Add(u);
                    tris += shells[u].TriCount;
                    var neighbors = adj[u];
                    for (int k = 0; k < neighbors.Count; k++)
                    {
                        int w = neighbors[k];
                        if (!cVis[w])
                        {
                            cVis[w] = true;
                            cStack.Push(w);
                        }
                    }
                }
                clusters.Add((members, tris));
            }

            if (clusters.Count <= 1) return 0;

            clusters.Sort((c1, c2) => c2.totalTris.CompareTo(c1.totalTris));
            List<int> mainCluster = clusters[0].indices;

            int failures = 0;
            for (int c = 1; c < clusters.Count; c++)
            {
                List<int> detached = clusters[c].indices;
                float bestDist = float.PositiveInfinity;
                float bestDx = 0f, bestDy = 0f, bestDz = 0f;
                float fx0 = float.PositiveInfinity, fy0 = float.PositiveInfinity, fz0 = float.PositiveInfinity;
                float fx1 = float.NegativeInfinity, fy1 = float.NegativeInfinity, fz1 = float.NegativeInfinity;
                var mats = new SortedSet<string>();

                for (int i = 0; i < detached.Count; i++)
                {
                    ShellInfo s = shells[detached[i]];
                    if (s.MinX < fx0) fx0 = s.MinX; if (s.MaxX > fx1) fx1 = s.MaxX;
                    if (s.MinY < fy0) fy0 = s.MinY; if (s.MaxY > fy1) fy1 = s.MaxY;
                    if (s.MinZ < fz0) fz0 = s.MinZ; if (s.MaxZ > fz1) fz1 = s.MaxZ;
                    foreach (MaterialRole r in s.Roles) mats.Add(r.ToString());

                    for (int j = 0; j < mainCluster.Count; j++)
                    {
                        ShellInfo m = shells[mainCluster[j]];
                        float dx = AabbAxisGap(s.MinX, s.MaxX, m.MinX, m.MaxX);
                        float dy = AabbAxisGap(s.MinY, s.MaxY, m.MinY, m.MaxY);
                        float dz = AabbAxisGap(s.MinZ, s.MaxZ, m.MinZ, m.MaxZ);
                        float d = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
                        if (d < bestDist)
                        {
                            bestDist = d;
                            bestDx = dx; bestDy = dy; bestDz = dz;
                        }
                    }
                }

                float cx = (fx0 + fx1) * 0.5f, cy = (fy0 + fy1) * 0.5f, cz = (fz0 + fz1) * 0.5f;
                float sx = (fx1 - fx0) * 1000f, sy = (fy1 - fy0) * 1000f, sz = (fz1 - fz0) * 1000f;
                Console.WriteLine(
                    $"[FAIL] Floating {mesh.Name}: gap={bestDist * 1000f:F2}mm (dx={bestDx * 1000f:F1},dy={bestDy * 1000f:F1},dz={bestDz * 1000f:F1}) " +
                    $"tris={clusters[c].totalTris} mats=[{string.Join(", ", mats)}] ctr=({cx:F3},{cy:F3},{cz:F3}) sz=({sx:F1}x{sy:F1}x{sz:F1}mm)");
                failures++;
            }

            return failures;
        }

        private static void ExpandAabb(Vec3 v, ref float x0, ref float y0, ref float z0, ref float x1, ref float y1, ref float z1)
        {
            if (v.X < x0) x0 = v.X; if (v.X > x1) x1 = v.X;
            if (v.Y < y0) y0 = v.Y; if (v.Y > y1) y1 = v.Y;
            if (v.Z < z0) z0 = v.Z; if (v.Z > z1) z1 = v.Z;
        }

        private static void PushNeighbors((int, int, int) key, Dictionary<(int, int, int), List<int>> keyToTris, bool[] visited, Stack<int> stack)
        {
            List<int> neighbors = keyToTris[key];
            for (int i = 0; i < neighbors.Count; i++)
            {
                int nb = neighbors[i];
                if (!visited[nb])
                {
                    visited[nb] = true;
                    stack.Push(nb);
                }
            }
        }

        private static float AabbAxisGap(float aMin, float aMax, float bMin, float bMax)
        {
            if (aMin > bMax) return aMin - bMax;
            if (bMin > aMax) return bMin - aMax;
            return 0f;
        }
    }
}
