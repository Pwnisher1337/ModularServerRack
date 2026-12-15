# UnityKit (`ModularServerRack.dll`)

Runtime Stationeers BepInEx 5 / StationeersLaunchPad plugin (`net48`) that bridges the pure-C# procedural meshes in `src/ProcMeshKit/` and `src/Models/` into live Stationeers prefabs, thermal & hypervisor simulation, spatial 3D rack audio, and the floating Dear ImGui Datacenter Console.

## Directory Architecture

- **`ModularServerRackPlugin.cs`** — BepInEx entry point, `LaunchPadBooster` SaveData registration, and isolated per-class Harmony patching.
- **`Core/`** — Core infrastructure, kitbashing, audio, and diagnostics:
  - `MsrRackHost.cs` (`MsrRack12U`, `MsrRackUnit`), `RackRailBoard.cs` (`1U`/`2U`/`4U` rail board), `MsrRackAudioSystem.cs` (4-pillar procedural 3D spatial fan acoustics, detail one-shots & Locate pings), `MsrConfig.cs` (live Mod Config), `MsrPerfProfiler.cs` (zero-overhead runtime profiler), `MsrPrefabFactory.Core.cs`, `MsrPrefabNames.cs`, `MsrSaveData.cs`, `VanillaKitbash.cs`, `UnityMeshBridge.cs`, `DynamicVisualKit.cs`, and `DiegeticLabelKit.cs`.
- **`Servers/`** — Assembly workbenches, rack-mounted server units, 4U blade ecosystem, handheld hardware tiers, and slot rules:
  - `MsrWorkbench.cs`, `MsrBladeWorkbench.cs` (19-slot blade ESD station), `MsrServerUnits.cs` (`MsrComputeServer1U`, `MsrComputeServer`, `MsrStorageServer`, `MsrNetworkChassis`, `MsrBlankingPlate`, `MsrPortableComputeServer1U`, `MsrPortableComputeServer`, `MsrComponentItem`, `MsrFirewallModuleItem`), `MsrBladeUnits.cs` (`MsrBladeChassis4U`, `BladeEnclosureBoard`, `MsrComputeBladeItem`, `MsrBladeAssemblyUnit`), and `MsrPrefabFactory.Servers.cs` (prefab builders + `MsrSlotRules`).
- **`Simulation/`** — Hardware specs, thermal physics, contracts, R&D, and the modular Hypervisor:
  - `MsrHardwareSpecs.cs`, `MsrRackThermalSim.cs`, `MsrServerGroups.cs`, `MsrContractsModel.cs`, `MsrContractCatalog.cs`, `MsrContractGenerator.cs`, `MsrCreditCardPayout.cs`, `MsrResearchEngine.cs`.
  - **`Hypervisor/`** — Thin `MsrHypervisorEngine` orchestrator + `MsrHypervisorContext`, `MsrHypervisorNetworkTopology`, `MsrHypervisorPatches`, `MsrHypervisorPersistence`, and focused domain services:
    - `Scheduling/` (`MsrGroupAdmissionService`, `MsrVmPlacementScheduler`)
    - `Workloads/` (`MsrContractCommandService`, `MsrLivingVmSim`, `MsrTransferPipeline`, `MsrWorkloadSlaEvaluator`)
    - `Billing/` (`MsrContractBillingService`, `MsrMeteredBilling`)
    - `Telemetry/` (`MsrPowerTelemetryPublisher`, `MsrResearchWorkerScheduler`)
- **`UI/`** — Motherboard bridge, snapshots, widgets, vector charts, and modular ImGui Console:
  - `MsrRackControlMotherboard.cs`, `MsrNetworkSnapshot.cs`, `MsrPrefabFactory.UI.cs`, `MsrImGuiStyle.cs`, `MsrImGuiWidgets.cs`, `MsrImGuiCharts.cs`, `MsrUiBuilder.cs`, `MsrUiTheme.cs`, `MsrLaptopBridge.cs`.
  - **`Console/`** — `MsrDatacenterConsole` shell, `MsrConsoleContext`, `IMsrConsoleTab`, `IMsrPopupWindow`, `MsrConsoleFormatters`, reusable `Components/` (Telemetry & Perf popups, `MsrAudioDebugOverlay`, server/blade bay schematics, VM tables, dual usage bars, group/rack cards), and 7 self-contained `Tabs/` (`Overview`, `Racks`, `Groups`, `Security`, `Workloads`, `Contracts`, `Research`).

## Build & Deploy

```powershell
# Compile Release DLL
dotnet build src/UnityKit/ModularServerRack.csproj -c Release

# Build & deploy to local Stationeers mods folder
.\deploy.ps1
```
