# Visual Proof-of-Concept: 1U Rack-Mounted Logic & IC10 Blades (Backlog)

> **Status:** Archived for future implementation (after Phase 2 Datacenter Servers & Contracts).
> **Design Goal:** Let players mount Stationeers `IC10` housings and Logic Chips cleanly as full-depth `1U` rack blades inside `StructureMsrRack12U`, replacing messy wall-spaghetti wiring with the Rack's shared rear Power & Data backplane bus.

---

## Saved Visual Assets (`renders/`)

| Render | Description | Triangles |
| --- | --- | ---: |
| `renders/Poc_HybridRack12U.png` | `1.852 m` 12U Rack combining Network Chassis (`U11`), 2× IC10 (`U10–U9`), Logic Processor (`U8`), Logic Memory (`U7`), Blanking Plate (`U6`), 2× Compute Servers (`U4–U2`), and Storage Server (`U0`) | `27,676` |
| `renders/Poc_LogicLineup.png` | Stacked comparison of `IC10`, `Logic Processor`, and `Logic Memory` 1U blades | `5,572` |
| `renders/Poc_LogicIc10_1U.png` | 1U IC10 Programmable Controller: left horizontal IC10 cartridge dock + spring eject lever, 6 chunky `30 mm` `d0–d5` screwdriver rotary dials (`62 mm` pitch), right per-blade Power/Run switch | `2,444` |
| `renders/Poc_LogicProcessor_1U.png` | 1U Logic Processor (Math / Compare / Select / PID / I/O): `In1`/`In2` dials, orange `Mode` dial, recessed digital telemetry window, `Out` dial, Power switch | `1,812` |
| `renders/Poc_LogicMemory_1U.png` | 1U Logic Memory / Setpoint: wide digital value display, `36 mm` precision encoder screwdriver dial, Power switch | `1,316` |

Full working procedural prototype source: [`RackLogicPocPrototype.cs`](./RackLogicPocPrototype.cs) (authored against `ProcMeshKit` + `RackSpecs`).

---

## Technical Reference Notes for Future Implementation

1. **Module Placement:** Add under `src/Models/Logic/` and `src/UnityKit/Logic/`, gated by a new `MsrConfig.EnableRackLogic` toggle in `src/UnityKit/Core/MsrConfig.cs` (visible in the in-game StationeersLaunchPad Mods menu).
2. **Vanilla `ItemIntegratedCircuit10` Measurements:** Full 1:1 bounds are `178 × 250 × 110 mm`. When seated horizontally in the `1U` front cartridge dock (`84 mm` inner window height), scale the slot occupant (`ScaleMultiplier ≈ 0.36–0.42`) or render an enterprise carrier bezel around the seated chip.
3. **Top Cover Polish Note:** Keep the top service cover flush at `h = 0.124 m` (remove the `2.5 mm` raised top pad from the prototype so tightly stacked 1U blades stay exact `124 mm` tall like `NetworkChassis1U`).
4. **Rack Backplane Data/Power Bus Bridge:**
   - Subclass Stationeers' native `CircuitHousing`, `LogicReader`, `LogicMath`, `LogicMemory`, etc. (`LogicUnitBase : SmallDevice : Device`) to inherit 100% of vanilla IC10/logic behavior without reimplementing logic execution.
   - Expose a Backplane Bus hook on `MsrRack12U` (`Core/`) that injects `rack.DataCableNetwork` into mounted logic units' `InputNetwork1`/`InputNetwork2`/`InputNetwork3`/`OutputNetwork1`, registers them on `rack.DataCableNetwork.DataDeviceList`, and aggregates their power state & `UsedPower` through the Rack's power switch and power cable.
5. **Recommended Rollout Order:** Build the Backplane Bus Bridge + `1U IC10 Housing` first as the runtime MVP, then roll out Logic I/O, Processors, Memory, Switches/Dials, and Transmitter using the shared 1U blade faceplate primitives (`AddScrewdriverDial`, `AddNumericReadoutBay`, `AddBladePowerSwitch`).
