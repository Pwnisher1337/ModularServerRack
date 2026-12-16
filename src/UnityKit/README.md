# UnityKit (`ModularServerRack.dll`)

Runtime Stationeers BepInEx 5 / StationeersLaunchPad plugin (`net48`) that bridges the pure-C# procedural meshes in `src/ProcMeshKit/` and `src/Models/` into live Stationeers prefabs, thermal & hypervisor simulation, spatial 3D rack audio, and the floating Dear ImGui Datacenter Console.

## Directory Architecture

- **`ModularServerRackPlugin.cs`** — BepInEx entry point, `LaunchPadBooster` SaveData registration, and isolated per-class Harmony patching.
- **`Core/`** — Core infrastructure, kitbashing, audio, and diagnostics:
  - `MsrRackHost.cs` (`MsrRack12U`, `MsrRackUnit`), `RackRailBoard.cs` (`1U`/`2U`/`4U` rail board), `MsrRackAudioSystem.cs` (4-pillar procedural 3D spatial fan acoustics, detail one-shots & Locate pings), `MsrConfig.cs` (live Mod Config), `MsrPerfProfiler.cs` (zero-overhead runtime profiler), `MsrPrefabFactory.Core.cs`, `MsrPrefabNames.cs`, `MsrSaveData.cs`, `VanillaKitbash.cs`, `UnityMeshBridge.cs`, `DynamicVisualKit.cs`, and `DiegeticLabelKit.cs`.
- **`Servers/`** — Assembly workbenches, rack-mounted server units, 4U blade ecosystem, handheld hardware tiers, and slot rules:
  - `MsrWorkbench.cs`, `MsrBladeWorkbench.cs` (19-slot blade ESD station), `MsrServerUnits.cs` (`MsrComputeServer1U`, `MsrComputeServer`, `MsrStorageServer`, `MsrNetworkChassis`, `MsrBlankingPlate`, `MsrPortableComputeServer1U`, `MsrPortableComputeServer`, `MsrComponentItem`, `MsrFirewallModuleItem`), `MsrBladeUnits.cs` (`MsrBladeChassis4U`, `BladeEnclosureBoard`, `MsrComputeBladeItem`, `MsrBladeAssemblyUnit`), and `MsrPrefabFactory.Servers.cs` (prefab builders + `MsrSlotRules`).
- **`Simulation/`** — Hardware specs, thermal physics, contracts, R&D, and the modular Hypervisor:
  - `MsrHardwareSpecs.cs`, `MsrRackThermalSim.cs`, `MsrServerGroups.cs`, `MsrContractsModel.cs`, `MsrContractCatalog.cs`, `MsrContractGenerator.cs`, `MsrCreditCardPayout.cs`, `MsrResearchEngine.cs` (`10`-node Tech Tree including `AutoDrs`).
  - **`Hypervisor/`** — Thin `MsrHypervisorEngine` orchestrator + `MsrHypervisorContext`, `MsrHypervisorNetworkTopology`, `MsrHypervisorPatches`, `MsrHypervisorPersistence` (`V6`), `MsrVeClusterModel` (`MSR-VE` clusters, VLANs, HA Quorum, Maintenance Mode), `MsrSiteTunnelService` (Firewall-to-Firewall tunnels & cross-site migration), and focused domain services:
    - `Scheduling/` (`MsrGroupAdmissionService`, `MsrVmPlacementScheduler`)
    - `Workloads/` (`MsrContractCommandService`, `MsrComputePhysics`, `MsrLivingVmSim`, `MsrTransferPipeline`, `MsrWorkloadSlaEvaluator`)
    - `Billing/` (`MsrContractBillingService`, `MsrMeteredBilling`, `MsrCalendarAndMarketMath`, `MsrGlobalMarketEngine`)
    - `Telemetry/` (`MsrPowerTelemetryPublisher`, `MsrResearchWorkerScheduler`)
- **`UI/`** — Motherboard bridge, snapshots, widgets, vector charts, tablet screen, and modular ImGui Console:
  - `MsrRackControlMotherboard.cs`, `MsrNetworkSnapshot.cs`, `MsrPrefabFactory.UI.cs`, `MsrImGuiStyle.cs`, `MsrImGuiWidgets.cs` (incl. `MsrListClipper`), `MsrImGuiCharts.cs`, `MsrUiBuilder.cs`, `MsrUiTheme.cs`, `MsrLaptopBridge.cs`.
  - **`Tablet/`** — `MsrDiagnosticCartridge` (first-person raycast & 3-page handheld Cartridge) and `MsrTabletDiagScreenView` (pooled `4 Hz` zero-GC `360 × 280` uGUI screen).
  - **`Console/`** — `MsrDatacenterConsole` shell, `MsrConsoleContext`, `IMsrConsoleTab`, `IMsrPopupWindow`, `MsrConsoleFormatters`, reusable `Components/` (Onboarding & Progression tracker, Telemetry & Perf popups, `MsrTelemetryChartsView`, `MsrAudioDebugOverlay`, server/blade bay schematics, VM tables, dual usage bars, group/rack cards), and 6 self-contained `Tabs/` (`Overview`, `Racks` [`Hardware`], `MsrVe` [`MSR-VE`], `Monitoring`, `Contracts`, `Research`).

## Build & Deploy

```powershell
# Compile Release DLL
dotnet build src/UnityKit/ModularServerRack.csproj -c Release

# Build & deploy to local Stationeers mods folder
.\deploy.ps1
```
