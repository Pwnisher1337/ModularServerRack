using ProcMeshKit;

namespace ModularServerRack.Models
{
    /// <summary>
    /// Shared millimeter-exact Stationeers dimensions for the 12U Server Rack ecosystem.
    /// Coordinate convention (matches Unity LH and Stationeers AreaPowerControl / Locker):
    ///   -Z = Front (facing player & Windows 3D Viewer camera after GlbExporter Z-negation)
    ///   +Z = Rear (backplane & cable side)
    ///   +X = Right (when standing in front looking at the rack)
    ///   +Y = Up (floor sits at Y = 0.0)
    /// </summary>
    public static class RackSpecs
    {
        public const float FrontSign = -1f;

        // 12U Full Server Rack (1.852m tall, 2x2 SmallGrid = 1.0m x 1.0m footprint)
        // Full 0.98m x 0.98m monolithic Station-Battery-matched stance from floor collar to top cap
        // (zero inward taper!), resting on a 0.934m subfloor vault below Y = 0.145m for floor grating & ports.
        // 1.852m clears standard Stationeers ceiling walls (2.000m - 0.130m = 1.870m) cleanly with an 18mm gap!
        public const float RackWidth = 0.98f;
        public const float RackDepth = 0.98f;
        public const float SubfloorHeight = 0.145f;   // Exact Stationeers Composite Floor Grating thickness
        public const float BaseCollarTopY = 0.185f;   // Top of above-floor seating collar (40mm plinth above floor)
        public const float BaseDeckTopY = 0.185f;     // Top of straight base plinth
        public const float TopCapHeight = 0.104f;     // Compact top header cap height
        public const float RackHeight = 1.852f;       // Clears 1.870m Composite/Flat Wall ceiling & 1.855m grating ceiling!

        // U-Rail geometry (12U total, chunky Stationeers scale for crisp first-person aiming)
        public const int TotalUnits = 12;
        public const float UnitPitch = 0.130f;        // 13.0 cm per U (12U = 1.560 m)
        public const float RailBottomY = 0.188f;      // Bottom of U0 (3mm above 0.185m base deck)
        public const float RailTopY = RailBottomY + TotalUnits * UnitPitch; // 1.748 m (flush with colTop = 1.852 - 0.104!)

        // Rack horizontal opening & server chassis fit
        public const float PostWidth = 0.098f;        // Chunky Stationeers corner pillars (inner edge +-0.392, clear of +-0.386 server ears!)
        public const float RailOpeningWidth = 0.708f; // Clear interior width between vertical U-rails
        public const float ServerEarWidth = 0.772f;   // Front mounting ears span across the rails
        public const float ServerEarFrontOffsetZ = 0.001f; // Server ears step 1mm behind front bezel face (Z = -0.4310 in Rack)
        public const float ServerEarDepth = 0.010f;        // 10mm brushed steel flange bolting flush onto front U-rail at Z = -0.4210
        public const float ServerEarCenterZ = ServerEarFrontOffsetZ + ServerEarDepth * 0.5f; // +0.006m
        public const float ServerBodyWidth = 0.696f;  // 6 mm clearance on each side inside rails

        public const float Unit1UHeight = 0.124f;     // 6 mm visual seam gap
        public const float Unit2UHeight = 0.254f;     // 2 * 0.130 - 0.006
        public const float Unit4UHeight = 0.514f;     // 4 * 0.130 - 0.006

        public const float ComputeServerDepth = 0.83f;
        public const float StorageServerDepth = 0.83f;
        public const float NetworkUnitDepth = 0.83f;
        public const float BladeChassisDepth = 0.83f;

        // Z reference planes inside the rack (centered at Z = 0, Front = -RackDepth/2 = -0.49)
        public const float RackFrontZ = -RackDepth * 0.5f;   // -0.490 m
        public const float RackRearZ = RackDepth * 0.5f;     // +0.490 m
        public const float ServerFrontFaceZ = -0.432f;       // Recessed 58mm behind outer posts so 36mm handles stay protected inside the frame
        public const float BackplaneFrontZ = ServerFrontFaceZ + ComputeServerDepth + 0.022f; // +0.420 m (flush at rear of 0.98m Rack!)

        // Server Assembly Workbench dimensions (exact 3x2 SmallGrid = 1.50m x 1.00m footprint, zero overhang!)
        // Depth (0.98m) matches RackDepth to the millimeter so benches line up flush beside 12U Racks.
        // Low 0.44m worktop keeps an open 2U server (top at 0.70m) well below eye level for clear top-down assembly,
        // while keeping the lower shelf (Y = 0.203m) cleanly above 0.145m Stationeers Composite Floor Grating.
        public const float WorkbenchWidth = 1.46f;
        public const float WorkbenchDepth = 0.98f;
        public const float WorkbenchHeight = 0.44f;
        public const float WorkbenchBacksplashHeight = 0.12f;
        public const float WorkbenchServerCenterX = -0.23f;  // Left/center ESD server work zone
        public const float WorkbenchServerCenterZ = -0.015f; // 0.83m server sits Z = -0.430..+0.400 (handles clear -0.490 edge!)
        public const float WorkbenchTrayCenterX = 0.45f;     // Right-side 14-slot typed ESD staging organizer tray
        public const float WorkbenchTrayCenterZ = -0.010f;
        public const float WorkbenchTrayWidth = 0.44f;
        public const float WorkbenchTrayDepth = 0.84f;
        public const float WorkbenchTrayMatTopY = WorkbenchHeight + 0.0185f;

        // 14-slot Component Staging Layout (matches 1 full 2U Compute Server build: Top 4 GPU, Middle 8 RAM, Bottom 2 CPU!)
        public const int WorkbenchGpuStagingCount = 4;       // Slots 0..3   (Top / Rear +Z)
        public const int WorkbenchRamStagingCount = 8;       // Slots 4..11  (Middle)
        public const int WorkbenchCpuStagingCount = 2;       // Slots 12..13 (Bottom / Front -Z)
        public const int WorkbenchTotalStagingSlots = 14;

        public const float WorkbenchGpuZoneZ =  0.209f;
        public const float WorkbenchRamZoneZ = -0.097f;
        public const float WorkbenchCpuZoneZ = -0.316f;

        public const float WorkbenchGpuPitchX = 0.094f;
        public const float WorkbenchRamPitchX = 0.046f;
        public const float WorkbenchCpuPitchX = 0.190f;

        public static Vec3 GetWorkbenchGpuSlotPos(int i) =>
            new Vec3(WorkbenchTrayCenterX + (i - 1.5f) * WorkbenchGpuPitchX, WorkbenchTrayMatTopY + 0.002f, WorkbenchGpuZoneZ);

        public static Vec3 GetWorkbenchRamSlotPos(int i) =>
            new Vec3(WorkbenchTrayCenterX + (i - 3.5f) * WorkbenchRamPitchX, WorkbenchTrayMatTopY + 0.002f, WorkbenchRamZoneZ);

        public static Vec3 GetWorkbenchCpuSlotPos(int i) =>
            new Vec3(WorkbenchTrayCenterX + (i - 0.5f) * WorkbenchCpuPitchX, WorkbenchTrayMatTopY + 0.0095f, WorkbenchCpuZoneZ);

        /// <summary>
        /// Center Y of a rack unit spanning `spanU` units starting from `bottomUnitIndex` (0..11).
        /// </summary>
        public static float GetUnitCenterY(int bottomUnitIndex, int spanU)
        {
            return RailBottomY + (bottomUnitIndex + spanU * 0.5f) * UnitPitch;
        }

        /// <summary>
        /// Local position inside the 12U Rack where a mounted Server's local origin sits
        /// (every Server model has its front faceplate at local Z = 0, body extending to +Z, vertically centered at Y = 0).
        /// </summary>
        public static Vec3 GetRackMountOrigin(int bottomUnitIndex, int spanU)
        {
            return new Vec3(0f, GetUnitCenterY(bottomUnitIndex, spanU), ServerFrontFaceZ);
        }

        /// <summary>
        /// Storage Server 8-bay single-row vertical All-Flash SSD layout (8 columns x 1 row, 74mm pitch) on faceplate (Z = 0).
        /// </summary>
        public const int StorageDriveBayCount = 8;
        public const float StorageDriveBayPitchX = 0.074f;

        public static Vec3 GetStorageDriveBayLocalPos(int bayIndex)
        {
            float x = (bayIndex - (StorageDriveBayCount - 1) * 0.5f) * StorageDriveBayPitchX;
            return new Vec3(x, 0f, 0f);
        }

        /// <summary>
        /// 1U Modular Network Chassis 4-bay horizontal hot-swap line-card layout (4 columns x 1 row, 156mm pitch) on faceplate (Z = 0).
        /// Accepts both LAN Switch Modules and WAN Uplink Modules in any bay.
        /// </summary>
        public const int NetworkModuleBayCount = 4;
        public const float NetworkModuleBayPitchX = 0.156f;
        public const float NetworkModuleBayCenterY = -0.004f;

        public static Vec3 GetNetworkModuleBayLocalPos(int bayIndex)
        {
            float x = (bayIndex - (NetworkModuleBayCount - 1) * 0.5f) * NetworkModuleBayPitchX;
            return new Vec3(x, NetworkModuleBayCenterY, 0f);
        }

        /// <summary>
        /// 1U Enterprise Networking Appliances (Access Switch, WAN Edge Router, Firewall Appliance):
        /// 2 left-aligned hot-swap module bays (matching columns 0 &amp; 1 of NetworkChassis1U at X = -0.234, -0.078)
        /// leaving the entire right half (X = +0.010..+0.314) for each appliance's distinct fixed industrial faceplate!
        /// </summary>
        public const int Enterprise1UModuleBayCount = 2;

        public static Vec3 GetEnterprise1UModuleBayLocalPos(int bayIndex)
        {
            return GetNetworkModuleBayLocalPos(bayIndex);
        }

        /// <summary>
        /// 2U Core Switch Spine Fabric: 4 left-aligned hot-swap Trunk bays (2 cols x 2 rows) accepting LAN T1..T4 modules
        /// as high-speed SFP+/QSFP Trunk Blades, paired with a bold 2U Spine Supervisor &amp; dual grilles on the right half.
        /// </summary>
        public const int CoreSwitchBayCols = 2;
        public const int CoreSwitchBayRows = 2;
        public const int CoreSwitchBayCount = 4;
        public const float CoreSwitchTopRowY = 0.0465f;
        public const float CoreSwitchBotRowY = -0.0565f;

        public static Vec3 GetCoreSwitchBayLocalPos(int bayIndex)
        {
            int col = bayIndex & 1;
            int row = (bayIndex >> 1) & 1;
            float x = GetNetworkModuleBayLocalPos(col).X;
            float y = row == 0 ? CoreSwitchTopRowY : CoreSwitchBotRowY;
            return new Vec3(x, y, 0f);
        }

        // =====================================================================
        // 4U TWIN-NODE BLADE ENCLOSURE (8 Universal Front Horizontal Bays: 2 cols x 4 rows)
        // =====================================================================
        public const int BladeBayCols = 2;
        public const int BladeBayRows = 4;
        public const int BladeBayCount = 8;

        public const float BladeWidth = 0.326f;             // 326mm blade outer width (fits inside 331mm bay opening)
        public const float BladeHeight = 0.106f;            // 106mm blade outer height (99mm clear interior -> clears 90mm T4 CPU!)
        public const float BladeDepth = 0.770f;             // 770mm blade length (kisses internal midplane at Z = 0.772m)
        public const float BladeBayHalfSpanX = 0.1705f;     // Left col X = -0.1705, Right col X = +0.1705 (10mm center bulkhead)
        public const float BladeBayPitchY = 0.111f;         // 4 rows x 111mm pitch (5mm shelf gap between blades)
        public const float BladeCageCenterY = 0.026f;       // Exact midpoint of [-0.195..+0.247] cage -> zero Row 0 top rail clip!
        public const float BladeFloorLocalY = -0.044f;      // Motherboard PCB floor inside every open-lid blade

        /// <summary>
        /// Local position of Blade Bay B1..B8 (index 0..7, row-major top-to-bottom, left-to-right) on faceplate (Z = 0).
        /// </summary>
        public static Vec3 GetBladeBayLocalPos(int bayIndex)
        {
            int col = bayIndex & 1;
            int row = bayIndex >> 1;
            float x = (col == 0 ? -1f : 1f) * BladeBayHalfSpanX;
            float y = BladeCageCenterY + (1.5f - row) * BladeBayPitchY;
            return new Vec3(x, y, 0f);
        }

        // =====================================================================
        // BLADE ASSEMBLY WORKBENCH (3x2 SmallGrid = 1.46m x 0.98m, Left Blade Cradle + 19-Slot Right Tray)
        // =====================================================================
        public const float BladeWorkbenchCradleCenterX = -0.44f;
        public const float BladeWorkbenchCradleCenterZ = -0.015f;
        public const float BladeWorkbenchTrayCenterX = 0.24f;
        public const float BladeWorkbenchTrayCenterZ = -0.010f;
        public const float BladeWorkbenchTrayWidth = 0.86f;
        public const float BladeWorkbenchTrayDepth = 0.84f;

        // 19-Slot Typed ESD Staging Layout (matches 1 full Blade H2 [2 CPU + 16 RAM] or Blade G1 [1 CPU + 4 RAM + 1 GPU])
        public const int BladeWorkbenchCpuCount = 2;        // Slots 0..1   (Top-Left: 2x CPU pads)
        public const int BladeWorkbenchGpuCount = 1;        // Slot  2      (Top-Right: 1x GPU cradle)
        public const int BladeWorkbenchRamCount = 16;       // Slots 3..18  (Middle + Front: 2 rows x 8 RAM holsters)
        public const int BladeWorkbenchTotalSlots = 19;

        public const float BladeWbTopZoneZ = 0.215f;
        public const float BladeWbRamRowAZ = -0.072f; // exact midpoint of [-0.172 .. +0.028] bay -> clears Divider 1 & 2 cleanly!
        public const float BladeWbRamRowBZ = -0.301f; // exact midpoint of [-0.414 .. -0.188] front bay
        public const float BladeWbRamPitchX = 0.090f;

        public static Vec3 GetBladeWorkbenchCpuSlotPos(int i) =>
            new Vec3(i == 0 ? -0.020f : 0.180f, WorkbenchTrayMatTopY + 0.0095f, BladeWbTopZoneZ);

        public static Vec3 GetBladeWorkbenchGpuSlotPos() =>
            new Vec3(0.500f, WorkbenchTrayMatTopY + 0.002f, BladeWbTopZoneZ);

        public static Vec3 GetBladeWorkbenchRamSlotPos(int i)
        {
            int row = i / 8;
            int col = i % 8;
            float x = BladeWorkbenchTrayCenterX + (col - 3.5f) * BladeWbRamPitchX;
            float z = row == 0 ? BladeWbRamRowAZ : BladeWbRamRowBZ;
            return new Vec3(x, WorkbenchTrayMatTopY + 0.002f, z);
        }
    }
}
