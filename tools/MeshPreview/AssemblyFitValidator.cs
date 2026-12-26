using System;
using System.Collections.Generic;
using ModularServerRack.Models;
using ProcMeshKit;

namespace ModularServerRack.MeshPreview
{
    /// <summary>
    /// Automated cross-asset mechanical fit and coplanar Z-fighting validator.
    /// Catches ear-width collisions, rail-notch bleed through faceplates, rear blind-mate dock offsets,
    /// workbench tray seating regressions, and different-material coplanar face flicker on every MeshPreview run.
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

            // 2. Rack U-rail index notches stay strictly behind ServerFrontFaceZ (-0.432m) across the ear zone
            failures += CheckRackRailNotchClearance(rack);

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
                ComponentItemsModel.BuildStorageDrive(true, 1, includeDynamicFaultLeds: true),
                ComponentItemsModel.BuildStorageDrive(true, 2, includeDynamicFaultLeds: true),
                ComponentItemsModel.BuildStorageDrive(true, 3, includeDynamicFaultLeds: true),
                ComponentItemsModel.BuildStorageDrive(true, 4, includeDynamicFaultLeds: true),
                ComponentItemsModel.BuildFirewallModule(true, 1),
                ComponentItemsModel.BuildFirewallModule(true, 2),
                ComponentItemsModel.BuildFirewallModule(true, 3),
                ComponentItemsModel.BuildFirewallModule(true, 4),
                DiagnosticCartridgeModel.Build()
            };
            foreach (MeshData m in zScanTargets)
                failures += CheckCoplanarDifferentMaterialOverlaps(m);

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

        private static int CheckRackRailNotchClearance(MeshData rack)
        {
            float minZInEarZone = float.PositiveInfinity;
            for (int r = 0; r < rack.MaterialRoles.Count; r++)
            {
                var tris = rack.GetTriangles(rack.MaterialRoles[r]);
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
                    if (triMinZ < minZInEarZone) minZInEarZone = triMinZ;
                }
            }

            float earFrontZ = RackSpecs.ServerFrontFaceZ + 0.001f; // Server ears step 1mm behind bezel (-0.4310)
            float margin = minZInEarZone - earFrontZ;
            if (margin < 0.001f)
            {
                Console.WriteLine($"[FAIL] RackRailClearance: rail geometry at Z={minZInEarZone:F4} protrudes past earFrontZ={earFrontZ:F4} (margin={margin * 1000f:F1}mm)");
                return 1;
            }
            Console.WriteLine($"[FIT]  RackRailClearance: front-most rail notch at Z={minZInEarZone:F4} ({margin * 1000f:F1}mm behind server ear plane)");
            return 0;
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
                var list = kv.Value;
                if (list.Count < 2) continue;

                for (int i = 0; i < list.Count; i++)
                {
                    Tri2D t1 = list[i];
                    for (int j = i + 1; j < list.Count; j++)
                    {
                        Tri2D t2 = list[j];
                        if (t1.Role == t2.Role) continue;
                        if (Math.Abs(t1.PlaneCoord - t2.PlaneCoord) > 0.00015f) continue;
                        if (t1.MaxU <= t2.MinU + 0.0005f || t2.MaxU <= t1.MinU + 0.0005f) continue;
                        if (t1.MaxV <= t2.MinV + 0.0005f || t2.MaxV <= t1.MinV + 0.0005f) continue;

                        if (TrianglesOverlapInterior2D(t1, t2))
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

        private static bool TrianglesOverlapInterior2D(Tri2D a, Tri2D b)
        {
            // Shrink both triangles microscopically toward their centroids (0.3mm) so edge-touching neighbors never trigger
            ShrinkTowardCentroid(a, 0.0003f, out float au0, out float av0, out float au1, out float av1, out float au2, out float av2);
            ShrinkTowardCentroid(b, 0.0003f, out float bu0, out float bv0, out float bu1, out float bv1, out float bu2, out float bv2);

            float[] ax = { au0, au1, au2 }, ay = { av0, av1, av2 };
            float[] bx = { bu0, bu1, bu2 }, by = { bv0, bv1, bv2 };

            // 2D Separating Axis Theorem on all 6 triangle edges
            if (HasSeparatingEdge(ax, ay, bx, by)) return false;
            if (HasSeparatingEdge(bx, by, ax, ay)) return false;
            return true;
        }

        private static void ShrinkTowardCentroid(
            Tri2D t, float eps,
            out float u0, out float v0, out float u1, out float v1, out float u2, out float v2)
        {
            float cu = (t.U0 + t.U1 + t.U2) / 3f;
            float cv = (t.V0 + t.V1 + t.V2) / 3f;
            Pull(t.U0, t.V0, cu, cv, eps, out u0, out v0);
            Pull(t.U1, t.V1, cu, cv, eps, out u1, out v1);
            Pull(t.U2, t.V2, cu, cv, eps, out u2, out v2);
        }

        private static void Pull(float u, float v, float cu, float cv, float eps, out float ou, out float ov)
        {
            float du = cu - u, dv = cv - v;
            float d = (float)Math.Sqrt(du * du + dv * dv);
            if (d <= eps) { ou = cu; ov = cv; }
            else { float s = eps / d; ou = u + du * s; ov = v + dv * s; }
        }

        private static bool HasSeparatingEdge(float[] px, float[] py, float[] qx, float[] qy)
        {
            for (int i = 0; i < 3; i++)
            {
                int j = (i + 1) % 3;
                float nx = -(py[j] - py[i]);
                float ny = px[j] - px[i];

                float minP = float.PositiveInfinity, maxP = float.NegativeInfinity;
                float minQ = float.PositiveInfinity, maxQ = float.NegativeInfinity;
                for (int k = 0; k < 3; k++)
                {
                    float dp = px[k] * nx + py[k] * ny;
                    if (dp < minP) minP = dp;
                    if (dp > maxP) maxP = dp;
                    float dq = qx[k] * nx + qy[k] * ny;
                    if (dq < minQ) minQ = dq;
                    if (dq > maxQ) maxQ = dq;
                }
                if (maxP <= minQ || maxQ <= minP) return true;
            }
            return false;
        }
    }
}
