# Custom XML Contracts & Story Packs (`SchemaVersion="1"`)

**Modular Server Rack** loads all 12 official Stationeers Factions, 164 commercial contracts, and 36 Story Arc chapters from forward-compatible XML packs — and lets players or Workshop modders add new contracts, write multi-stage Story Arcs, or tweak existing contract multipliers without touching C# code or breaking on future mod updates.

---

## 1. Where to Put Custom XML Packs

Files are loaded in the following priority order (later packs can add new entries or **partially override** earlier entries by matching `Id`):

1. **Built-in defaults:** Embedded inside `ModularServerRack.dll` and bundled in `<Mod>/Contracts/*.xml` (`factions.xml`, `story_arcs.xml`, `contracts.xml`).
2. **Player custom packs *(survives Steam Workshop updates)*:**
   ```text
   <Stationeers>/BepInEx/config/ModularServerRack/Contracts/*.xml
   ```
   *(Automatically created on first launch with a ready-to-edit `EXAMPLE_custom_contracts.xml.disabled` template — rename it to `.xml` to activate.)*
3. **Sibling Workshop / local mod packs:**
   ```text
   <AnyModFolder>/ModularServerRackContracts/*.xml
   ```
   *(Lets community authors publish standalone Contract Packs on the Steam Workshop without editing Modular Server Rack!)*

> **Live Hot-Reload:** Edit your `.xml` file while the game is running and click **`Reload XML Packs`** inside **`Contracts -> Market & Factions`** — the loader re-parses all packs immediately and reports loaded counts, warnings, and errors in `BepInEx/LogOutput.log`.
> **Multiplayer:** Contract catalogs run on the **Host/Server**. Custom contracts active on the host sync automatically to all connected clients.

---

## 2. Pack Root & Forward-Compatibility Rules

Every file starts with `<MsrContractPack SchemaVersion="1">`:

```xml
<?xml version="1.0" encoding="utf-8"?>
<MsrContractPack SchemaVersion="1" Author="YourName" PackId="my_custom_pack">
  <!-- Mix <Contract>, <StoryContract>, and optional <Faction> overrides freely -->
</MsrContractPack>
```

- **Tolerant reader:** Unknown tags/attributes emit a soft warning instead of crashing.
- **Per-entry quarantine:** A typo in one `<Contract>` skips only that entry and logs the exact reason — the rest of your pack still loads.
- **Partial overrides:** Reuse an existing `Id` (for example from `mod/Contracts/contracts.xml`) and specify **only** the attributes you want to tweak (e.g., `<Shape PayoutMul="1.25" />`); omitted fields inherit cleanly from the base definition.

---

## 3. Adding Commercial Contracts (`<Contract>`)

```xml
<Contract Id="custom_exmin_belt_assay"
          Faction="ExMin"
          Path="ScientificSims"
          Tier="2"
          Mode="BatchJob"
          Title="Ceres Deep-Core Isotope Assay"
          CoreRoles="ctrl,assay,spec"
          ScaleRoles="assay">
  <Brief>ExMin's survey barge returned uncalibrated Lorenz spectrometer sweeps from the outer Belt. Process the core-density batch before the Manaus freight window closes.</Brief>
  <Shape VmCountMul="1.0" MaxScaleMul="1.0" CpuMul="1.15" RamMul="1.10"
         GpuMul="1.0" AddGpuBaseCores="0" StorageMul="1.20" IoMul="1.0"
         WanMul="1.0" BatchDurationMul="1.10" PayoutMul="1.15" />
  <Security ExtraMinWanTier="0" RequirePin="false" RequireBlackBox="false" RequireZeroThrottle="false" />
</Contract>
```

### `<Contract>` Attributes
| Attribute | Required | Notes & Clamps |
| --- | --- | --- |
| `Id` | Recommended | Unique stable string ID (auto-slugged from `Title` if omitted). Matching an existing `Id` merges as a partial override. |
| `Title` | Yes *(new)* | Display title on the Tender Board and Active Contracts list. |
| `Faction` | Optional | One of the 12 official Stationeers Factions (inferred from `Path` if omitted). |
| `Path` | Yes *(new)* | Hosting specialty (see enum table below). |
| `Tier` | Optional | `1` – `4` (default `1`). Gated live by Strict Dual-Gate Tier Progression. |
| `Mode` | Optional | `SlaContinuous` *(or `SLA`, `Continuous`)* / `BatchJob` *(or `Batch`)*. Default `SlaContinuous`. |
| `CoreRoles` | Optional | Comma-separated VM role tags (`ctrl,db,api,wrk`, etc.). |
| `ScaleRoles` | Optional | Comma-separated role tags used when scaling up large/medium/high tenders. |
| `<Brief>` | Optional | Story brief shown on the Tender Board and Onboarding modal. |

### `<Shape>` & `<Security>` Child Elements *(all optional)*
- **`<Shape>`** multipliers (safely clamped): `VmCountMul` (`0.4–3.0`), `MaxScaleMul` (`0.5–3.0`), `CpuMul` (`0.4–4.0`), `RamMul` (`0.4–4.0`), `GpuMul` (`0.25–4.0`), `AddGpuBaseCores` (`>= 0`), `StorageMul` (`0.4–5.0`), `IoMul` (`0.4–4.0`), `WanMul` (`0.4–4.0`), `BatchDurationMul` (`0.35–4.0`), `PayoutMul` (`0.25–4.0`).
- **`<Security>`:** `ExtraMinWanTier` (`0–4`), `RequirePin` (`true`/`false`), `RequireBlackBox` (`true`/`false`), `RequireZeroThrottle` (`true`/`false`).

---

## 4. Adding Multi-Stage Story Arcs (`<StoryContract>`)

`<StoryContract>` defines sequential story chapters (e.g., Stage `1` → `2` → `3`) with persistent completion tracking, custom completion debrief notes, and bonus Standing XP:

```xml
<StoryContract Id="custom_oda_relay_01"
               Faction="ODA"
               Stage="1"
               PrereqId=""
               Path="CloudVms"
               Tier="1"
               Mode="SlaContinuous"
               Size="Low"
               TermDays="4"
               BonusRepXp="75"
               Title="Frontier Relay Telemetry Pilot"
               VmPrefix="oda-rly"
               CoreRoles="gw,ing,tsdb,api"
               ScaleRoles="ing">
  <Brief>The Offworld Development Agency needs an independent relay node to keep outer-rim Stationeer beacons synchronized during solar conjunction.</Brief>
  <CompletionNote>ODA certified your outpost relay and cleared Stage 2 logistics routing.</CompletionNote>
  <Shape PayoutMul="1.20" />
  <Security RequirePin="false" />
</StoryContract>
```

- Chain chapters by setting `PrereqId="custom_oda_relay_01"` on Stage `2`, etc.
- `Size` accepts `Low` (`Small`), `Medium` (`Med`), `High` (`Large`), or `DedicatedGroup` (`Dedicated`).
- `TermDays` overrides the default fixed term length (`0` uses standard tier length); `BonusRepXp` defaults to `50 * Tier`.

---

## 5. Customizing Faction Flavor (`<Faction>`)

You can override display metadata on any of the 12 built-in factions using `<Faction Id="...">`:

```xml
<Faction Id="ExMin" Name="ExMin Deep-Core" ShortTag="EXM" AccentColor="#FF9E3B" PrimaryPath="ScientificSims" SecondaryPath="CadRendering">
  <Tagline>Outer-Belt Extraction &amp; Automated Assay</Tagline>
  <Lore>Custom lore override displayed in Market &amp; Factions.</Lore>
</Faction>
```

---

## 6. Valid Identifiers & Aliases (Case-Insensitive)

- **Factions (`Faction`):** `ODA`, `Xigo`, `Hiiragi`, `Sinotai`, `ExMin`, `RecursoEspaciais`, `Agrizero`, `AsuraBiomedia`, `TKSystems`, `CHAC`, `GeFabrik`, `Norsec`
- **Hosting Paths (`Path`):**
  - `CloudVms` *(alias: `Cloud`)*
  - `ScientificSims` *(aliases: `Scientific`, `Science`)*
  - `ColdStorage` *(aliases: `Storage`, `Archival`)*
  - `AiTrainingHosting` *(aliases: `AiTraining`, `AI`)*
  - `FinancialTrading` *(aliases: `Financial`, `Finance`)*
  - `MediaEntertainment` *(aliases: `Media`, `CDN`)*
  - `CadRendering` *(alias: `CAD`)*
  - `BlackBoxDefense` *(aliases: `BlackBox`, `Defense`)*
- **Modes (`Mode`):** `SlaContinuous` (`SLA`, `Continuous`) · `BatchJob` (`Batch`)
- **Sizes (`Size`):** `Low` (`Small`) · `Medium` (`Med`) · `High` (`Large`) · `DedicatedGroup` (`Dedicated`)
