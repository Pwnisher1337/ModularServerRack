# ModularServerRack — Art Direction & Procedural Asset Library Cookbook

> **Audience:** AI coding agents and contributors adding or modifying 3D models, prefabs, materials, labels, lighting, slots, or construction stages in `ModularServerRack`.
> **Rule #1:** Never invent ad-hoc geometry, raw shaders, custom material hacks, or "gamer RGB" flourishes. Always compose from the reusable primitives in `src/ProcMeshKit/`, runtime kits in `src/UnityKit/`, and locked design conventions below.
> **Rule #2:** 100% original pure-C# procedural code — zero Blender/Unity Editor AssetBundles and zero bundled game assets (vanilla parts are borrowed live at runtime from `WorldManager.Instance.SourcePrefabs`).

---

## 1. Coordinate System & Core Dimensions (`src/Models/Core/RackSpecs.cs`)

All procedural geometry is authored in **meters**, **Unity's left-handed convention** (`+X` Right, `+Y` Up, `+Z` Rear):

| Convention | Value / Constant | Notes |
| --- | --- | --- |
| **Front / Rear face** | Front = `-Z` (`FrontSign = -1f`), Rear = `+Z` | Player faces `+Z` when looking at front of a Rack, Server, or Workbench. |
| **2×2 SmallGrid offset** | `Grid2x2Offset = (0.25, 0, 0.25)` | Applied in `UnityMeshBridge` so models are authored symmetrically around `X = 0, Z = 0`, matching `StructureBatteryLarge`. |
| **Floor grating thickness** | `SubfloorHeight = 0.145f` | Subfloor vaults (`Y = 0..0.145`) sit flush on Iron Frames and tuck cleanly inside Composite Floor Grating / Flat Flooring. |
| **12U Server Rack stance** | `0.98 × 1.852 × 0.98 m` | Straight monolithic stance from floor collar (`BaseDeckTopY = 0.185`) to top cap (`TopCapHeight = 0.104`, zero inward taper!); clears standard `1.870 m` Stationeers ceiling walls (`2.000 - 0.130 m`) cleanly with an `18 mm` gap. |
| **U-Rail pitch & heights** | `UnitPitch = 0.130f`, `RailBottomY = 0.188f` | `1U = 0.124 m`, `2U = 0.254 m`, `4U = 0.514 m` (6 mm vertical seam gap). LibConstruct offsets: `Unit2UOffset = (0, 0.065, 0)`, `Unit4UOffset = (0, 0.195, 0)`. |
| **Unified full-depth servers** | `EarWidth = 0.772 m`, `BodyWidth = 0.696 m`, `Depth = 0.830 m` | Compute (`1U`/`2U`), Blade Enclosure (`4U`), Storage (`2U`), and Network Chassis (`1U`) all span the full `0.83 m` rack depth (`ServerFrontFaceZ = -0.432`, `BackplaneFrontZ = +0.420`). |
| **Twin-Node Compute Blades** | `326 × 106 × 770 mm` (`2 cols × 4 rows` in `4U`) | `BladeBayHalfSpanX = 0.1705 m`, `BladeBayPitchY = 0.111 m`, `BladeCageCenterY = 0.028 m`, `BladeFloorLocalY = -0.044 m` (clears 90 mm T4 CPU heatsinks & flat `+90°` PCIe GPU riser). |
| **Assembly Workbenches** | `1.46 × 0.44 × 0.98 m` (`3×2` SmallGrid) | Both `ServerWorkbench` (14-slot tray for `1U`/`2U` servers) and `BladeWorkbench` (19-slot tray for `S1`/`G1`/`H2` blades) match `RackDepth = 0.98 m` flush beside racks; low `0.44 m` worktop clears eye level with zero overhead gantry/lights, and lower shelf clears `0.145 m` floor grating. |
| **Rear floor cable lugs** | `Power = (0.0, 0, 0.750)`, `Data = (0.5, 0, 0.750)` | Cropped live from `StructureBatteryLarge`, seated flush against the subfloor vault (`OpenEnds` trigger spheres at `Z = 0.824`, radius `0.12`). |

---

## 2. Station-Battery Material Palette (`ProcMeshKit.MaterialRole`)

Stationeers' visual identity relies on **matte painted steel + satin metal trim + dead-black recessed cavities + restrained status lamps**. Every swatch is calibrated directly against Stationeers' master `spaceships_dif.png` atlas and `StructureBatteryLarge`.

| Tier | `MaterialRole` | Hex / Finish | Approved Usage |
| --- | --- | --- | --- |
| **Tier 1 — Dead-Matte Hull** | `StationHull` | `#899291` (matte, `metallic 0`) | Exact Station Battery front-panel sage-gray. Primary non-paintable shell for Rack side panels, server outer bodies, kit crate walls, and T2 hardware accents. |
| | `StationSlate` | `#464646` (matte, `metallic 0.08`) | Exact Station Battery dark slate frame. Primary structural color for Rack frame/posts, Workbench frame, server front bezels/top service lids, kit corner armor, and SSD faceplates. |
| | `PaintableHull` | `#C3C7C8` (matte `smoothness 0.06`, Spray Can paintable) | **Keep restrained!** Use ONLY for Rack top header cap, single slim top accent rail on servers/blanking plates, and kit lid panels — never paint entire large side walls or full chassis blocks. |
| **Tier 2 — Satin Metal & Non-Emissive Accents** | `BrushedMetal` | `#899291` (satin steel, `metallic 0.68`) | Rack mounting ears, pull handles, clasps, latches, tool-less release tabs, T2 machined metal. |
| | `DarkMetal` | `#3F3E3C` (weathered steel, `metallic 0.58`) | Hex bolts, bottom server trim rails, U-rail hardware, handle bars, T1/stiffener trim. |
| | `DarkChassis` | `#363331` (warm charcoal gunmetal) | Subfloor foundations, T1 black hardware bodies/chips. |
| | `AccentOrange` | `#C64100` (matte rust-orange) | Rack fascia accent bar, small right-aligned server asset pull-tabs (`X = +0.236`), `Kit (12U Server Rack)` bands. |
| | `AccentRed` | `#A43231` (matte industrial red) | RAM key notches, `Kit (Server Assembly Workbench)` workshop bands. |
| | `AccentBlue` | `#205E8C` (matte petroleum tech blue) | `Kit (Rack Servers)` Pelican flight-case bands — **never** use emissive `LedCyan` on static kits or plastic! |
| | `CopperAccent` | `#A95D35` (satin copper, `metallic 0.78`) | **Tier 3** hardware identification (CPUs, RAM, GPUs, SSDs, LAN/WAN modules), heatpipes, busbars. |
| | `GoldContact` | `#DEA605` (brass/gold, `metallic 0.80`) | **Tier 4** hardware identification, PCIe edge pins, backplane/midplane contacts. |
| **Tier 3 — Dead-Black Cavities & Tags** | `RecessedDark` | `#141210` (dead matte, `roughness 0.98`) | Recessed slot/bay interiors, aperture shadow backings, rear exhaust cavities (fakes crisp AO). |
| | `RubberMat` | `#2E2F2E` (matte charcoal ESD) | Workbench ESD mat & soft bumpers. |
| | `LabelPlate` | `#D6D9DC` (anodized light silver-putty) | Recessed nameplate backing behind high-contrast black silkscreen/Labeller text. |
| | `PcbGreen` | `#166D10` (classic Stationeers PCB) | Compute Server motherboard, RAM/GPU PCBs, empty Storage/Network backplane cards. |
| **Tier 4 — Power-Driven Emissives** | `LedGreen`, `LedCyan`, `LedAmber`, `LedRed` | Auto-split into `DynamicLeds` child (`LitMaterials` when powered ON, dark matte glass `UnlitMaterials` when OFF) | **Functional pilot lamps and activity indicators ONLY.** Never use for decorative "gamer" light strips on kits, CPUs, RAM, or GPUs. |

---

## 3. Enterprise Design Standards (Locked Visual Language)

### 3.1 Unified Rack-Unit Faceplate Grammar (Millimeter Alignment Rule)
Every rack-mounted unit (`ComputeServer2U`, `StorageServer2U`, `NetworkChassis1U`, `BlankingPlate1U`) MUST align vertically so stacked servers read as one cohesive product line:

- **Top restrained `PaintableHull` rail:** `width = 0.672 m` (`bodyW - 0.024`), centered at `Y = +0.050` (`1U`, `h = 0.018`) or `Y = +0.110` (`2U`, `h = 0.022`).
- **Left anodized `LabelPlate`:** centered at `X = -0.220`, `width = 0.165 m` — hosts live `DiegeticLabelKit.AttachLabellerNameplate` (`"COMPUTE 2U"`, `"STORAGE 2U"`, `"NETWORK 1U"`).
- **Top-right dark status pill:** centered at `X = +0.236`, `width = 0.136 m` — holds a recessed `BrushedMetal` button at `X = +0.188` plus **3 smooth domed `AddPilotLamp`s** (`LedGreen`, `LedCyan`, `LedAmber`) at `X = +0.234, +0.256, +0.278` (`radius = 0.0048 m`). *(Omitted on passive `BlankingPlate1U`.)*
- **Bottom `DarkMetal` grounding trim:** `width = 0.672 m`, centered at `Y = -0.054` (`1U`) or `Y = -0.116` (`2U`), with a small `AccentOrange` enterprise asset pull-tab aligned at `X = +0.236`.
- **Rear exhaust panels:** contrasting `RecessedDark` / `DarkMetal` exhaust vents flanking the rear blind-mate backplane dock (`+Z`). Never waste polygons on full 3D fan hubs behind a server.
- **Internal hardware culling:** Closed `ComputeServer1U`, `ComputeServer2U`, and `ComputeBlade` meshes contain **zero** interior motherboard/CPU/RAM/GPU geometry. Only the Workbench open-lid state (`OpenMesh`) renders internal components; rack/bay-seated units run closed with zero interior triangle overhead.

### 3.1B Stealth Grayscale Compute Blades (`ComputeBladeModel` & `BladeChassis4UModel`)
To keep dense 24-blade racks authoritative and free of distracting color clutter, Compute Blades (`S1`, `G1`, `H2`) and the 4U Enclosure's lower fabric plate use a **pure stealth grayscale** palette (`DarkChassis`, `StationSlate`, `DarkMetal`, `BrushedMetal`, `StationHull` — the only color on the front is the 3 functional status LEDs, while the neutral `PaintableHull` header strip remains Spray-Can paintable):
- **Heavy Armored Cam-Lock Frame (No Wire Handles on Blades):** Replace spindly wire handles with a **full-height machined left cam-lock ejector lever** (brushed grip spine, recessed screwdriver release notch, top/bottom hex pivot bolts) balanced by a **full-height bolted right locking bolster**.
- **Readability by Architectural Silhouette:**
  - **Blade S1 (`1C / 8R`):** Wide 3-vane beveled horizontal `StationHull` enterprise louver bank over recessed `DarkChassis` mullions.
  - **Blade G1 (`1C / 4R / 1G`):** Asymmetric left slatted CPU duct + oversized right `BrushedMetal`-collared GPU turbo intake tunnel exposing a recessed circular turbine ring/hub behind twin horizontal blast-splitter fins.
  - **Blade H2 (`2C / 16R`):** Dark-armored `DarkChassis` bezel split by a heavy bolted central ballistic spine separating twin deep ram-air louver banks with vertical `BrushedMetal` blast cross-braces.

### 3.2 Unified Hardware Tier Coding (T1–T4 — Zero "Gamer RGB")
All 6 modular hardware families (`Cpu`, `Ram`, `Gpu`, `Drive`, `LanModule`, `WanModule`) share one strict non-emissive color progression paired with escalating physical hardware density:

| Tier | Tier Color (`MaterialRole`) | Visual Progression Rules |
| --- | --- | --- |
| **Tier 1** | **Black** (`DarkChassis` / `DarkMetal`) | Entry hardware density (e.g., 4 RAM chips, short CPU fin stack, compact GPU shroud, 4× RJ45 LAN, 1× optical WAN + blank). |
| **Tier 2** | **Gray** (`StationHull` / `BrushedMetal`) | Mid density (6 RAM chips, taller CPU fins, 8× RJ45 LAN, 2× optical WAN). Always frame against `StationSlate` dark bezels so T2 gray never washes out. |
| **Tier 3** | **Bronze / Copper** (`CopperAccent`) | High density (8 RAM chips, taller CPU fins + copper core/screws, 6× RJ45 + 2× SFP+ LAN with copper bails, 4× optical carrier WAN). |
| **Tier 4** | **Gold** (`GoldContact`) | Flagship density (12 RAM chips, tallest CPU fins + gold core/screws, 4× QSFP28 spine LAN with gold bails, 4× dual-lane OSFP WAN). |

- **RAM Sticks:** Full-length clean enterprise ECC heatspreader with uniform gray center detail strip, red alignment key notch (`AccentRed`), visible matte-black chip package border on T1 and solid tier-colored chips on T2–T4.
- **CPUs:** Heatsink grows vertically in height by tier (preserving clean fin spacing — **never** crowd fin density above T1!), with flush center thermal core plate + tier-colored corner mounting screws.
- **GPUs:** Enterprise blower datacenter accelerator shrouds (`DarkChassis` / `StationSlate`) with clean tier-colored accent stripes — zero glowing fans or gamer logos.
- **Storage Drives (SSDs):** Single-row `8`-bay vertical all-flash SSD blades (`74 mm` pitch), dark `StationSlate` sculpted armor front face, top tier bar + single smooth domed power-driven activity lamp.
- **LAN & WAN Modules:** Shared `146 × 76 × 226 mm` horizontal enterprise line-card envelope fitting all 4 universal bays (`156 mm` pitch) of `NetworkChassis1U`, with tier-colored left ejector lever + top tier stripe, captive thumbscrew, side slide rails, rear gold midplane blade, and smooth domed activity lamp (`LedGreen` for LAN; `LedCyan` + subtle orange carrier keying tag for WAN).

### 3.3 Construction Kits (`src/Models/Core/KitModels.cs`)
Every Construction Kit uses matte `StationHull` walls, `StationSlate` corner armor, restrained `PaintableHull` lid panels, chamfered `BrushedMetal` clasps, and a unique silhouette + **non-emissive** accent stripe:

| Prefab / Display Name | `KitVariant` | Silhouette & Handle | Non-Emissive Band |
| --- | --- | --- | --- |
| `ItemMsrKitRack12U` — `Kit (12U Server Rack)` | `RackCrate` (`0.32 × 0.28 × 0.25 m`) | Tall freight crate, twin floor skids, side-lift bail handles | `AccentOrange` |
| `ItemMsrKitWorkbench` — `Kit (Server Assembly Workbench)` | `WorkbenchChest` (`0.40 × 0.20 × 0.25 m`) | Wide workshop chest, continuous plinth, centered top handle | `AccentRed` |
| `ItemMsrKitBladeWorkbench` — `Kit (Blade Assembly Workbench)` | `WorkbenchChest` (`0.40 × 0.20 × 0.25 m`) | Wide workshop chest for 19-slot blade assembly station | `AccentBlue` |
| `ItemMsrKitServers` — `Kit (Rack Servers)` | `ServerFlightCase` (`0.38 × 0.135 × 0.29 m`) | Flat ribbed Pelican flight case, front briefcase handle | `AccentBlue` |
| `ItemMsrKitBladeChassis4U` — `Kit (4U Blade Enclosure)` | `RackCrate` (`0.32 × 0.28 × 0.25 m`) | Freight crate for permanent 8-bay 4U blade enclosure | `AccentBlue` |
| `ItemMsrPortableComputeServer1U` / `ItemMsrPortableComputeServer` | Closed `1U` / `2U` Compute mesh (`initialLit: false`) | Actual handheld chassis with live Labeller nameplate (`Workbench ↔ Rack`) | Server's own paint |
| `ItemMsrBladeStandard` / `ItemMsrBladeGpu` / `ItemMsrBladeHeavy` | Closed stealth grayscale `S1` / `G1` / `H2` blade mesh (`initialLit: false`) | Handheld blade cartridge snapping onto Blade Workbench & 4U Enclosure bays | Blade's own paint |

### 3.4 Anti-Aliasing & Geometry Restraint Rules
- **NO thin shimmering gratings:** Avoid thin multi-slat `AddVentGrille` vents on hero front faces — thin high-frequency bars alias/shimmer badly in Stationeers. Use chunky sculpted armor panels, recessed fan cartridges (`ComputeServer2U`), or solid dark panels with `≥ 10–14 mm` bold chamfered features.
- **NO unseen geometry:** Never model top-of-rack fans above eye level (`1.852 m`) or rear fan assemblies hidden against rack backplanes.
- **Prefer `AddChamferedBox` over `AddRoundedBox`** for small fasteners, clasps, and handles (`~1/3` the triangles, cleaner industrial silhouette).
- **Smooth domed pilot lamps only:** Always use `AddPilotLamp` (single beveled collar + continuous smooth-shaded oblate-spheroid dome with analytic curved normals — no stepped double rings) instead of raw cylinder `AddLedDot` on visible panels (`radius = 0.0125 m` on Rack header, `0.0048 m` on server pills, `0.0026–0.0034 m` on hot-swap modules/SSDs).
- **Triangle budget & measured baseline:** In-game 20-rack benchmark runs at **`195 fps` vs `203 fps` empty** (`~0.2 ms` delta, identical up close and at 39 m) via `StandardInstanced` GPU instancing. Keep 1U/2U chassis `≤ 5,100` tris and individual hardware items `≤ 850` tris (item limit enforced by `AssemblyFitValidator`).

---

## 4. Reusable Geometry Primitives (`ProcMeshKit.IndustrialPrimitives`)

| Primitive | Purpose & Design Rule |
| --- | --- |
| `AddStationeersFloorBase(...)` | **Standard floor-standing machine pedestal** (Station Battery style): `0..0.145 m` subfloor vault + corner pilasters tucked inside floor grating, plus `0.145..0.232 m` straight monolithic collar (when `body ≈ collar`) or flared collar + 45° apron. Set `addFrontVent: false` and `addCornerBolts: false` when straddling corner brackets cover the seam cleanly. |
| `AddPilotLamp(...)` | **Standard smooth-shaded domed LED indicator** (Stationeers door-LED style): one beveled collar + smooth analytic oblate-spheroid dome. Always split via `AttachModelWithDynamicLeds`. |
| `AddRecessedAperture(...)` | **True physical recessed pocket** (4 proud chamfered bezel walls + deep `RecessedDark` back wall). Keep cavity `≥ 2 mm` clear of solid backing geometry to prevent Z-fighting. |
| `AddRecessedBay(...)` | Compact recessed faceplate module pocket (port banks, drive/module wells). |
| `AddChamferedBox(...)` | Iconic Stationeers 45° chamfered industrial block (`chamfer = 0.004..0.011 m` for large housings, `0.002..0.004 m` for trim, clasps, and handles). |
| `AddChamferedFrustum(...)` | 8-sided tapered pedestal/hood transition. |
| `AddRoundedBox(...)` | Smooth curved micro-bevel housing (`arcSteps = 1..2`) — reserve for hero pull handles (`AddPullHandle`) and focal curved shrouds, NOT tiny latches. |
| `AddHexBolt(...)` | Standardized industrial rack/frame fasteners. |

---

## 5. Runtime Unity Kits & Hard-Won Stationeers Integration Rules (`src/UnityKit/`)

### 5.0 Unified Single-DLL Modular Architecture (`Core/` + `Servers/` + Future `Logic/`)
The mod ships as **one unified `ModularServerRack.dll`** organized into cleanly decoupled internal submodules so players install a single mod while toggling optional modules in the BepInEx / StationeersLaunchPad Mod Menu (`src/UnityKit/Core/MsrConfig.cs`):
- **`src/Models/Core/` & `src/UnityKit/Core/`:** 12U Server Rack (`MsrRack12U`), `RackRailBoard`, base `MsrRackUnit`, `MsrBlankingPlate`, Construction Kits, `MsrConfig`, `MsrPrefabFactory.Core.cs`, shared mesh/label/LED/kitbash/save helpers. Never couple `Core/` directly to `Servers/` classes (use extension interfaces like `IMsrCustomMountBoard` and `IMsrCustomDisplayNameThing`).
- **`src/Models/Servers/` & `src/UnityKit/Servers/` + `UI/Tablet/`:** `MsrWorkbench`, `MsrBladeWorkbench`, `MsrServerUnitBase`, `MsrComputeServer1U`, `MsrComputeServer`, `MsrBladeChassis4U` + `BladeEnclosureBoard`, `MsrComputeBladeItem`, `MsrBladeAssemblyUnit`, `MsrStorageServer`, `MsrNetworkChassis`, `MsrComponentItem`, `MsrPortableComputeServer1U`, `MsrPortableComputeServer`, `DiagnosticCartridgeModel` / `MsrDiagnosticCartridge`, `MsrPrefabFactory.Servers.cs`, and `MsrSlotRules`. Controlled by `MsrConfig.EnableDatacenterServers` (disabling hides Electronics Printer recipes and `F1` Stationpedia entries while keeping prefabs registered so existing saves never break).
- **Backlog / Archived PoC (`docs/poc_rack_logic/`):** 1U Rack Logic Chips visual proof-of-concept, renders, and technical notes are archived here for a future `Logic/` submodule without touching active runtime code.

### 5.1 Matte Paint Preservation & Runtime Mesh Swaps (`VanillaKitbash`)
1. Keep raw `VanillaKitbash.PaintableMaterial` on the **prefab** so `Thing.Awake()` builds `_customMaterials` (`Texture2DArray` + `_DiffuseIndex` in a `MaterialPropertyBlock`).
2. On every custom `Structure` / `Device` subclass, override `Awake()`, `CanCacheRenderer(Renderer)` (return `false` for `"DynamicLeds"`), `SelectColorSwatchMaterial(bool)`, and both `SetCustomColor(...)` overloads to apply `VanillaKitbash.ApplyMatteHullToThing(this)`.
3. **CRITICAL — Runtime `sharedMaterials` swap (`MsrComputeServer.SetLidState`):** Never assign static `ColorWhite` to a `PaintableHull` submesh during a runtime mesh swap (`OpenMesh ↔ ClosedMesh`)! Instead, map `PaintableMaterial` slots onto `VanillaKitbash.GetMattePaintMaterial(GameManager.GetTextureArrayColorMaterial())` AND sync `_customMaterials[c].MaterialIndex` to the active mesh's paintable submesh index so Spray Can colors persist across Workbench ↔ Rack transitions.

### 5.2 Power-Driven Dynamic LEDs (`UnityMeshBridge.AttachModelWithDynamicLeds`)
Author each model in **one single `MeshData`** using `MaterialRole.Led*`, then attach via:
```csharp
MeshRenderer mr = UnityMeshBridge.AttachModelWithDynamicLeds(
    go, data, offset, out Mesh bodyMesh, out MsrDynamicLedGroup ledGroup, initialLit: false);
unit.LedGroup = ledGroup;
```
- Toggle at runtime via `ledGroup.SetLit(poweredOn)` (propagated from Rack power to mounted servers AND hot-swap SSD / LAN / WAN items!).
- Always add `ledGroup.gameObject` to `BuildState.LinkedGameObjects` and exclude `"DynamicLeds"` in `CanCacheRenderer`.
- Thumbnails automatically render `LitMaterials`; unpowered/handheld items stay strictly dark (`initialLit: false`).

### 5.3 Live Labeller Nameplates Everywhere (`DiegeticLabelKit`)
Depth-tested `Standard` Cutout 3D text (zero wall bleed, zero bundled fonts):
- Attach live updating nameplates via `DiegeticLabelKit.AttachLabellerNameplate(...)` (`1.0–1.5 mm` proud of `MaterialRole.LabelPlate`, `Quaternion.identity` on `-Z` front, `Quaternion.Euler(0, 180, 0)` on `+Z` rear).
- Wire native Labeller interaction in `AttackWith` via `DiegeticLabelKit.TryHandleLabellerAttack(...)` (works on Rack-mounted servers, Workbench-mounted servers, `MsrWorkbench`, and handheld/floor `MsrPortableComputeServer`!).
- Use `DiegeticLabelKit.TryGetCustomLabel(...)` so clearing a name cleanly reverts to the default silkscreen text, and preserve `CustomName` across packing/unpacking (`PortableUnpackState`).

### 5.4 Floor Placement, Wall-Safe Rotation & Forgiving Snapping
- **Wall-safe `HasFloorSupportFrame`:** Vanilla `SmallGrid.HasFrameBelow()` probes `+0.99 m` along `forward` and falsely rejects walls behind Racks/Workbenches, breaking `C` SmartRotate. Always check `MsrRack12U.HasFloorSupportFrame(SmallGrid)` instead, and keep `RotationAxis = RotationAxis.Y`, `AllowedRotations = AllowedRotations.All` (the `Wall` bit prevents `InventoryManager` from pitching upright SmallGrids `-90°` onto their face!).
- **Workbench, Rack & Blade Board Snapping (`Core/RackRailBoard.cs`, `Servers/MsrWorkbench.cs`, `Servers/MsrBladeWorkbench.cs`, `Servers/MsrBladeUnits.cs`):**
  - `FindCursorBoardPostfix` expands snapping reach to `2.8 m` across workbenches, `12U` rack rails (`1U`/`2U`/`4U` clamping), and `4U` Blade Enclosure bays (`B1–B8`).
  - **CRITICAL — `PlacementBoard.WorldToGrid` mutates its `world` argument in-place (`starg.s world`):** Any custom `PlacementBoard` mapping hit coordinates directly MUST use a `[HarmonyPrefix]` (returning `false` before `WorldToGrid` mutates `world`) paired with a `GridToWorld` `[HarmonyPrefix]`, never a Postfix reading `__0`.
  - **Deferred Local `MoveToSlot` & Per-Blade Selection (`MsrBladeUnits.cs`):** When intercepting `PlacementBoard.CreateBoardStructure` to move a handheld `MultiConstructor` into a `Slot` instead of destroying it, defer `OnServer.MoveToSlot` by 1 frame (`yield return null`) for the local placer so `InventoryManager.<WaitUntilDone>` finishes `ActiveHand.Slot.Occupant.OnPrimaryUseEnd()` without NRE. Override `Thing.GetSelection()` on container units (`MsrBladeChassis4U`) to snap Stationeers' wireframe box cleanly around the individual targeted blade when aiming a Screwdriver or Labeller.

### 5.5 Strict Per-Slot Filtering, Stackable Hardware & Multi-Wrench Packing
- **Dual Slot Filtering Patch (`Servers/MsrPrefabFactory.Servers.cs`):** Stationeers checks **`Slot.IsAllowedType(DynamicThing)`** during in-world clicking (`Thing.HandleSwitch`) and **`Slot.AllowMove(DynamicThing)`** during inventory UI drag/drop. Always enforce slot rules through BOTH (`SlotIsAllowedTypePatch` + `SlotAllowMovePatch` sharing `MsrSlotRules.IsAllowed`)!
- **Stackable Components + 1-at-a-Time Sockets:** `MsrComponentItem` inherits from `Stackable` (`MaxQuantity = 16` for RAM/SSDs, `8` for CPUs/GPUs/LAN/WAN; initialize `StackedGeneCollections = new List<GeneCollection>()`). Server hardware slots use `MsrServerUnitBase.HandleHardwareSlotSwitch` to install or extract **1 unit per click** while leaving the rest of the stack in hand; Workbench Parts Trays keep normal stack storage.
- **Any-Wrench Compatibility:** Always check `BuildStates[0].Tool.IsToolExit(item)` (never `PrefabName == "ItemWrench"`) so Standard, Heavy, and Powered wrenches all work and scale speed by `tool.getToolSpeed()`.

### 5.6 Merged Blueprints, Live-Borrowed Vanilla Parts & Multi-Stage Construction
- **1:1 Merged Blueprints:** Call `DynamicVisualKit.BuildMergedBlueprint(...)` so blueprints include cloned switches + cropped vanilla lugs while skipping `TextMesh` labels and inactive `BuildState00` skeletons.
- **Live-Borrowed Vanilla Parts (`VanillaKitbash`):**
  - `TryCloneVanillaPowerSwitch(...)` — animated glowing `Objects.SwitchOnOff` rocker.
  - `TryAttachVanillaPowerConnector(...)` / `TryAttachVanillaDataConnector(...)` — live-cropped `StructureBatteryLarge` power (94 tris) and data (150 tris) ports.
- **Multi-Stage `BuildStates` (`MsrRack12U`):** Stage 0 (`BuildSkeleton()`, inactive child `BuildState00` on prefab) → Iron Sheets (2) → Stage 1 (`Build()`). Gate `CanDeconstruct()` whenever child boards or hardware slots are occupied.
- **Optional Local Task Lights (`DynamicVisualKit.AttachWorkLight`):** Available if a future enclosed inspection bay needs local shadow-free illumination (always disable when `IsCursor == true`); intentionally omitted from `MsrWorkbench`.

---

## 6. Current Validated Asset Catalog (58 Procedural Meshes)

| Category | Asset / Showcase | Triangles | Source File |
| --- | --- | ---: | --- |
| **Structures** | `ServerRack12U` / `ServerRack12U_Skeleton` | `4,736` / `1,416` | `src/Models/Core/ServerRackModel.cs` |
| | `ServerWorkbench` | `4,280` | `src/Models/Servers/WorkbenchModel.cs` |
| | `BladeWorkbench` (Empty / Populated 19-Slot + H2) | `5,184` / `19,450` | `src/Models/Servers/BladeWorkbenchModel.cs` |
| **Rack Units** | `ComputeServer1U` (Closed / Open Empty / Open Full) | `3,388` / `5,868` / `7,304` | `src/Models/Servers/ComputeServer1UModel.cs` |
| | `ComputeServer2U` (Closed / Open Empty / Open Full) | `3,276` / `6,396` / `11,252` | `src/Models/Servers/ComputeServerModel.cs` |
| | `BladeChassis4U` (8× Blades / Empty Bays) | `11,612` / `2,404` | `src/Models/Servers/BladeChassis4UModel.cs` |
| | `ComputeBlade` S1 / G1 / H2 (Closed) | `930` / `1,214` / `1,230` | `src/Models/Servers/ComputeBladeModel.cs` |
| | `ComputeBlade` S1 / G1 / H2 (Open Populated) | `4,322` / `4,370` / `9,402` | `src/Models/Servers/ComputeBladeModel.cs` |
| | `StorageServer2U` (8× SSD / Empty Bays) | `4,784` / `1,904` | `src/Models/Servers/StorageServerModel.cs` |
| | `NetworkChassis1U` (4× Mod / Empty Bays) | `3,520` / `1,112` | `src/Models/Servers/NetworkChassisModel.cs` |
| | `AccessSwitch1U` (2× LAN / Empty Bays) | `2,756` / `1,632` | `src/Models/Servers/EnterpriseNetworkingModels.cs` |
| | `CoreSwitch2U` (4× LAN / Empty Bays) | `4,160` / `2,008` | `src/Models/Servers/EnterpriseNetworkingModels.cs` |
| | `WanRouter1U` (2× WAN / Empty Bays) | `2,756` / `1,568` | `src/Models/Servers/EnterpriseNetworkingModels.cs` |
| | `FirewallAppliance1U` (2× Firewall / Empty Bays) | `2,608` / `1,488` | `src/Models/Servers/EnterpriseNetworkingModels.cs` |
| | `BlankingPlate1U` | `708` | `src/Models/Core/BlankingPlateModel.cs` |
| **Construction Kits** | `ItemKitServerRack` / `ItemKitWorkbench` / `ItemKitServerUnits` | `916` / `884` / `860` | `src/Models/Core/KitModels.cs` |
| **Hardware (T3 ref)** | CPU / RAM / GPU / SSD / LAN / WAN / Firewall | `380` / `312` / `648` / `366` / `610` / `734` / `590` | `src/Models/Servers/ComponentItemsModel.cs` |
| **Showcases** | Diorama / Populated Rack / Workbench / Kits / All T1–T4 Lineups / Workshop Hero | `1,144`–`107,236` | `src/Models/ShowcaseModel.cs` |

*(Plus `DiagnosticCartridgeModel.cs` in `src/Models/Servers/` — runtime procedural mesh for `ItemMsrDiagnosticCartridge`, `~0.11 × 0.14 × 0.024 m`.)*

---

## 7. Mandatory AI Verification Loop After Any Change

1. **Validate & render `1120×880` SSAA contact sheets** (zero Unity launch required):
   ```powershell
   dotnet run -c Release --project tools/MeshPreview/MeshPreview.csproj
   ```
   Confirm `All meshes & assembly fit checks passed 100% validation` and **visually inspect** every updated PNG in `preview_out/renders/`.
2. **Compile the mod DLL (`0 Warning(s), 0 Error(s)`):**
   ```powershell
   dotnet build src/UnityKit/ModularServerRack.csproj -c Release
   ```
3. **Verify `rocketstation.exe` is closed, then deploy:**
   ```powershell
   $p = Get-Process rocketstation -ErrorAction SilentlyContinue
   if (-not $p) { & .\deploy.ps1 }
   ```
