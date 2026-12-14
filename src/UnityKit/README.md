# UnityKit (Phase 1 — Stationeers Runtime Bridge)

This folder is intentionally reserved for **Phase 1** once all 3D assets in `src/Models/` are visually finalized via `tools/MeshPreview/`.

When Phase 1 starts, this project (`net48` / Stationeers BepInEx plugin) will reference `src/ProcMeshKit` and `src/Models` directly and add:
- `UnityMeshConverter.cs` — converts `ProcMeshKit.MeshData` into `UnityEngine.Mesh` (with submeshes mapped to live Stationeers materials).
- `VanillaKitbash.cs` — borrows `PaintableMaterial` + flat UV patch from `StructureAreaPowerControl`, reads/crops vanilla cable ports (`StructureAreaPowerControl` / `StructureCableAnalysizer`), clones native `GameAudioEvent`s, and renders `512×512` runtime thumbnails.
- `RackPrefabs.cs` — registers the 12U Server Rack, Server Assembly Workbench, 2U Compute Server, 2U Storage Server, 1U Switch, 1U Router, Rack Control Motherboard, and handheld component items via `LaunchPadBooster` and `LibConstruct`.
