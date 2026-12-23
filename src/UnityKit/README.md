# UnityKit (`ModularServerRack.dll`)

Runtime Stationeers BepInEx 5 / StationeersLaunchPad plugin (`net48`) that bridges the pure-C# procedural meshes in `src/ProcMeshKit/` and `src/Models/` into live Stationeers prefabs, thermal & hypervisor simulation, spatial 3D rack audio, and the floating Dear ImGui Datacenter Console.

## Directory Architecture

- **`ModularServerRackPlugin.cs`** — BepInEx entry point, `LaunchPadBooster` SaveData registration, and isolated per-class Harmony patching.
- **`Core/`** — Core infrastructure, kitbashing, audio, and diagnostics:
  - `MsrRackHost.cs` (`MsrRack12U`, `MsrRackUnit`), `MsrAtmosCompat.cs` (zero-GC thread-safe `SampleGlobalAtmosphere` ABI bridge), `MsrUninstallCommand.cs` (`msr_uninstall` clean save-removal F3 command), `RackRailBoard.cs` (`1U`/`2U`/`4U` rail board), `MsrRackAudioSystem.cs` (4-pillar procedural 3D spatial fan acoustics, detail one-shots & Locate pings), `MsrConfig.cs` (live Mod Config), `MsrPerfProfiler.cs` & `MsrRenderPerfMonitor.cs` (zero-overhead CPU & 3D rendering/shadow profilers), `MsrPrefabFactory.Core.cs`, `MsrPrefabNames.cs`, `MsrSaveData.cs`, `VanillaKitbash.cs`, `UnityMeshBridge.cs`, `DynamicVisualKit.cs`, and `DiegeticLabelKit.cs` (distance-culled, pose-cached `MsrNameplateManager`).
- **`Servers/`** — Assembly workbenches, rack-mounted server units, 4U blade ecosystem, handheld hardware tiers, and slot rules:
  - `MsrWorkbench.cs`, `MsrBladeWorkbench.cs` (19-slot blade ESD station), `MsrServerUnits.cs` (`MsrComputeServer1U`, `MsrComputeServer`, `MsrStorageServer`, `MsrNetworkChassis`, `MsrBlankingPlate`, `MsrPortableComputeServer1U`, `MsrPortableComputeServer`, `MsrComponentItem`, `MsrFirewallModuleItem`), `MsrBladeUnits.cs` (`MsrBladeChassis4U`, `BladeEnclosureBoard`, `MsrComputeBladeItem`, `MsrBladeAssemblyUnit`), and `MsrPrefabFactory.Servers.cs` (prefab builders + `MsrSlotRules`).
- **`Simulation/`** — Hardware specs, thermal physics, contracts, R&D, deterministic orbital freight, and the modular Hypervisor:
  - `MsrHardwareSpecs.cs`, `MsrRackThermalSim.cs`, `MsrServerGroups.cs`, `MsrContractsModel.cs`, `MsrContractCatalog.cs`, `MsrContractGenerator.cs`, `MsrCreditCardPayout.cs`, `MsrResearchEngine.cs` (4-track, `19`-node Tech Tree + Living R&D Labs).
  - **`Contracts/`** — `MsrFactionCatalog.cs` (12 official Stationeers Factions + legacy fallback), `MsrStoryArcService.cs` (36 3-stage Story Arc chapters + `STORY|` state), `MsrContractXmlLoader.cs` (`SchemaVersion="1"` loader for embedded, `mod/Contracts/*.xml`, BepInEx user packs & sibling Workshop packs), `MsrTenderBoardService.cs` (organic rolling tender windows + `TBRD|` state), `MsrContractTierGate.cs` (Strict Dual-Gate `T1–T4` access rules), and `MsrDifficultyProfile.cs` (native `Creative`/`Easy`/`Normal`/`Stationeer` world difficulty scaling).
  - **`Trading/`** — `MsrTradingModels.cs`, `MsrTradingCatalog.cs` (7 Stationeers Factions / 8 Route Commissioning stages & single-unit vanilla catalog), `MsrLandingPadScanner.cs` (pad size, breathable atmosphere, Vending/Refrigerated slots & gas pipe inspection), `MsrTradingEngine.cs` (orbital transit countdown, automated 3D `TraderShuttle` controller, stack-packing unload, bulk gas pumping & `TRUN|`/`TRDL|` persistence), and `MsrTradingPatches.cs`.
  - **`Hypervisor/`** — Thin `MsrHypervisorEngine` orchestrator + `MsrHypervisorContext`, `MsrHypervisorNetworkTopology`, `MsrNetworkBridgeMergeService` (Non-Destructive Bridge Hold & explicit merge), `MsrHypervisorPatches`, `MsrHypervisorPersistence`, `MsrTelemetryWireCodec` (pure-C# `CON|`/`CTEL|`/`VTEL|`/`ATEL|` codec shared with `tools/SimBench`), `MsrVeClusterModel` (`MSR-VE` clusters, Site-wide VLANs, HA Quorum, Maintenance Mode), `MsrSiteTunnelService`, and focused domain services:
    - `Scheduling/` (`MsrGroupAdmissionService`, `MsrVmPlacementScheduler`)
    - `Storage/` — Pure-C# models & math shared with `tools/SimBench` (`MsrStorageArrayModel`, `MsrStorageArrayMath`, `MsrStorageTopologyMath`, `MsrStoragePlacementMath`, `MsrStorageHaMirrorMath`), hardware array services (`MsrStorageArrayService`, `MsrStorageRebuildService`, `MsrStorageCommandService`), and OpenZFS ZVOL / Migration / DRS / ZPool / Replication / Multi-Host HA services (`MsrStorageVolumeScheduler`, `MsrStorageVolumeReconciler`, `MsrStorageMigrationService`, `MsrStorageDrsEngine`, `MsrStoragePoolService`, `MsrStoragePoolMigrationService`, `MsrStorageReplicationService`, `MsrStorageHaHealService`)
    - `Workloads/` (`MsrWorkloadDirector`, `MsrContractCommandService`, `MsrComputePhysics`, `MsrDiskWearService`, `MsrLivingVmSim`, `MsrTransferPipeline`, `MsrWorkloadSlaEvaluator`)
    - `Billing/` (`MsrContractBillingService`, `MsrMeteredBilling`, `MsrCalendarAndMarketMath`, `MsrGlobalMarketEngine`)
    - `Telemetry/` (`MsrPowerTelemetryPublisher`, `MsrResearchWorkerScheduler`, `MsrResearchLabFleet`)
- **`UI/`** — 3-Motherboard wallboard suite, snapshots, UI Kit, native baked fonts, vector charts, tablet screen, and modular ImGui Console:
  - `MsrRackControlMotherboard.cs`, `MsrMonitorWallboardView.cs` (`MsrMonitoringMotherboard`, `MsrOperationsMotherboard`, pooled zero-GC 3D monitor wallboards), `MsrNetworkSnapshot.cs`, `MsrPrefabFactory.UI.cs`, `MsrPaintColors.cs`, `MsrImGuiStyle.cs`, `MsrImGuiFonts.cs`, `MsrImGuiNav.cs`, `MsrImGuiKit.cs`, `MsrImGuiKitActions.cs`, `MsrImGuiKitTables.cs`, `MsrImGuiWidgets.cs` (incl. `MsrListClipper` & `DrawOverlayToast`), `MsrImGuiCharts.cs`, `MsrUiBuilder.cs`, `MsrUiTheme.cs`, `MsrLaptopBridge.cs`.
  - **`Tablet/`** — `MsrDiagnosticCartridge` (first-person raycast & 3-page handheld Cartridge) and `MsrTabletDiagScreenView` (pooled `4 Hz` zero-GC `360 × 280` uGUI screen).
  - **`Console/`** — `MsrDatacenterConsole` shell (with global always-on-top `IMsrPopupWindow` Z-order), `MsrConsoleContext`, `IMsrConsoleTab`, `IMsrPopupWindow`, `MsrConsoleFormatters`, reusable `Components/` (Onboarding & Progression tracker, `MsrFactionBadge`, `MsrGuideCatalog` & `MsrGuidePopup` 23-topic Internal Datacenter Handbook, `MsrFreightOrderPopup`, `MsrContractDeployPopup`, `MsrClusterCreatePopup`, `MsrClusterPolicyEditor`, `MsrAutoNamePopup`, `MsrZpoolCreatePopup`, `MsrZpoolTopologyPopup`, `MsrZpoolReplicationPopup`, `MsrZpoolPicker`, `MsrHardwareAssignPopup`, `MsrHostMigratePopup`, `MsrNetworkMergePopup`, `MsrComponentGalleryPopup`, Telemetry, Perf & 3D Render HUD popups, `MsrTelemetryChartsView`, `MsrAudioDebugOverlay`), and 7 self-contained `Tabs/` (`Overview`, `Racks` [`Hardware`], `MsrVe` [`MSR-VE`], `Monitoring`, `Contracts`, `Trading`, `Research`).

## Build & Deploy

```powershell
# Compile Release DLL
dotnet build src/UnityKit/ModularServerRack.csproj -c Release

# Build & deploy to local Stationeers mods folder
.\deploy.ps1
```
