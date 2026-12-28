# TODO — RetroCore.Cli stack

```status
stack: RetroCore.Cli.*
phase: extension-model + chip-browser shipped (2026-05-17)
tests: 198 pass (Core 48, BuiltInCommands 112, Hosts 38)
blocker: —
```

**Status:** Extension model + metadata-driven chip browser landed on master 2026-05-17.
**Last update:** 2026-05-17
**Owner:** —

Covers every `Nuget/RetroCore.Cli.*` package plus the
chip-introspection metadata in
`src/Core/RetroCore.Abstractions/src/Chips/`. The user-facing
extension cookbook is
[`DOCS/RetroCore.Cli.ExtensionModel.md`](../DOCS/RetroCore.Cli.ExtensionModel.md).

---

## What landed (2026-05-17)

### Cli.Abstractions

- **`IMachineAttachmentInfo`** — per-attach service contract the gate
  evaluator reads from `ICommandContext.Services`. Exposes chip set,
  CPU type, family, plus typed `GetChip<T>()` / `GetChips<T>()` /
  `FindChipByName(name)` helpers for command handlers.
- **`NumericRadix` enum + `NumericFormatter`** — session-global integer
  display preference stored in `ctx.State["cli.radix"]`. Hex / Dec /
  Oct / Bin. Commands honour it automatically through
  `NumericFormatter.FormatByte/Word/DWord(ctx, value)`. Replaces the
  legacy `HEX`/`DEC`/`OCT` toggles.
- **No new fields on `CommandModuleAttribute`.** Chip / CPU / family
  gating routes through the existing
  `RequireCapabilities = new[] { "..." }` field plus a published string
  token convention (see `CapabilityTokens` below). Keeps the attribute
  surface lean; lookup of the actual chip / CPU instance happens via
  `IMachineAttachmentInfo` from inside the command handler.

### Cli.Core

- No code changes required. The existing
  `RequireCapabilities`-string evaluator already activates / deactivates
  modules as the bootstrap publishes capability tokens into
  `ctx.State`.
- `AttachmentGateTests` — 8 cases covering chip / CPU / family
  capability tokens, multi-capability AND-gating, and attach / detach
  refresh through `HostChanged`.

### Cli.Hosts

- **`MachineAttachmentInfo`** — internal implementation of
  `IMachineAttachmentInfo`. Walks the attached machine's bus on
  `session.OnAttached`, collects chips from `GetRegisteredDevices()` +
  `GetIODevices16()` + `GetScheduledChips()`, deduplicates by reference,
  indexes by `[Chip].Name`. Filters interfaces to
  `RetroCore.*` namespace so CLR-base interfaces
  (`IDisposable`, `IEquatable<T>`) don't pollute gate matches.
- **`CapabilityTokens`** — publishes capability strings into
  `ctx.State` so `RequireCapabilities` gating works:
  - `chip:<TypeName>` for every chip concrete class
  - `chip:<InterfaceName>` for every `RetroCore.*`
    interface a present chip implements
  - `chip-part:<PartNumber>` per `[Chip].PartNumber`
  - `cpu:<TypeName>` for the active CPU AND every base class up the
    chain (so `cpu:CpuMC68K` matches `CpuMC68030`)
  - `family:<Family>` from `[Machine].Family`
  - `machine:<TypeName>` for the machine class + every base class
  Helper methods `CapabilityTokens.Chip(typeof(T))` /
  `Cpu(typeof(T))` / `Family("name")` give type-safe token strings.
  `PublishToState(state, info)` clears stale tokens before publishing
  the new set, so detach correctly removes the previous machine's
  capabilities.
- `CliIntegrationBootstrap.Create` registers `MachineAttachmentInfo`
  as `IMachineAttachmentInfo` and hooks `session.OnAttached` /
  `OnDetached` so on every transition: (a) the attachment snapshot
  refreshes, (b) `CapabilityTokens.PublishToState` updates
  `ctx.State`, (c) the existing `HostChanged` chain re-evaluates
  every `RequireCapabilities` gate.

### Cli.BuiltInCommands

- **`ChipBrowserCommandModule`** (always active) — metadata-driven chip
  browser:
  - `chip.list` — every chip with `[Chip]` metadata + address window.
  - `chip.info <name>` — full attribute dump.
  - `chip.ports <name>` — register table from `[ChipRegisterMap]` enum.
  - `chip.read <name> <register|offset>` (with `--force`) — one byte.
  - `chip.write <name> <register|offset> <value>` — one byte.
  - `chip.decode <name> <register>` — read + bit-by-bit decode via
    `[ChipRegisterBits]` + `[Description]`.
  - `chip.bits <name> <register>` — bit definitions without reading
    (safe for write-only / side-effecting registers).
  - `chip.dump <name>` — every register; skips `ReadHasSideEffects`.
  - 10-case `ChipBrowserCommandModuleTests` round-trip fixture.
- **`SoundCommandModule`** — gated on `RequireCapabilities =
  new[] { "chip:ISoundChip" }`. Polymorphic across SID / AY-3-8910 /
  POKEY / YM2149 / SAA1099:
  - `sound.list`, `sound.info`, `sound.mute`, `sound.unmute`,
    `sound.solo`, `sound.volume`, `sound.pan`.
- **`CoreCommandModule.SetRadix`** — `set.radix hex|dec|oct|bin`
  (also `h`/`d`/`o`/`b`, or `16`/`10`/`8`/`2`).

### Emulation.Abstractions

- `ChipRegisterMapAttribute` — class-level attribute linking a chip to
  its register-offset enum.
- `ChipRegisterBitsAttribute` — field-level attribute pointing to a
  `[Flags]` bit-decode enum AND/OR declaring `RegisterAccess`
  semantics.
- `RegisterAccess` enum — `Unspecified / ReadOnly / WriteOnly /
  ReadWrite / ReadHasSideEffects`. Bulk-snapshot tools honour this so
  `chip.dump` doesn't trigger side-effecting reads.
- Both attributes are **opt-in**. Chips without them still appear in
  `chip.list` / `chip.info`; only port-level introspection is gated on
  the decoration.

### Documentation

- `DOCS/RetroCore.Cli.ExtensionModel.md` — 11-section comprehensive
  cookbook: mental model, five command levels, attribute reference,
  context API, chip introspection pipeline, radix, package layout,
  testing patterns, anti-patterns, quick-reference checklist.
- Refreshed READMEs in `Cli.Abstractions/src/docs/`,
  `Cli.Hosts/src/docs/`, `Cli.BuiltInCommands/src/docs/`,
  `Emulation.Abstractions/src/docs/`, plus the top-level
  `Emulation.Abstractions/README.md`.
- New `Cli.Hosts/src/docs/CHANGELOG.md` (the package didn't have one
  before).
- CHANGELOG entries in Cli.Abstractions, Cli.Core, Cli.BuiltInCommands,
  Emulation.Abstractions.

---

## Follow-up work

### High value — pick up when a real machine lands

- **ND-100 port (Phase 4 from the original plan).** Deferred until
  `src/Machines/NorskData/RetroCore.Machines.ND100/` exists. Will create:
  - `Nd100CommandModule` (`RequireContextType = typeof(Nd100Machine)`
    OR `RequireCapabilities = new[] { "machine:Nd100Machine" }`) —
    `nd100.bpun`, `nd100.prog`, `nd100.dir`, `nd100.file.lookat`, `nd100.rr`,
    `nd100.wrm`, `nd100.s-bang`, `nd100.s-hash`, `nd100.sync`,
    `nd100.ndconnect`, `nd100.pil`.
  - `Nd100MmuCommandModule` — `nd100.mmu.show`, `nd100.mmu.pages`.
  - First proof of the per-machine `[CommandModule]` pattern outside
    `Generic8080CommandModule`.

- **ND-500 port.** Sister to ND-100: `Nd500CommandModule` for
  `nd500.domload`, `nd500.domain`, `nd500.unload`, `nd500.memmap`,
  `nd500.listpst`, `nd500.listpcb`, `nd500.showcap`, `nd500.showpst`.

- **Decorate existing chips with `[ChipRegisterMap]`.** The `chip.ports`
  / `chip.decode` / `chip.bits` commands only light up for chips that
  declare the metadata. Targets that already have a register enum and
  would benefit immediately:
  - `Chips.Motorola.MC6845` (CRTC) — register map already lives in code,
    just needs the attribute.
  - `Chips.MOS.MOS6526` (CIA) — well-documented register layout.
  - `Chips.MOS.SID` — register layout known; bit decode for voice
    waveform / envelope / filter modes is high-value debug UX.
  - `Chips.Zilog.Z80CTC` (CTC), `Chips.Zilog.Z80PIO`.
  - `Chips.GeneralInstrument.AY38910` (AY-3-8910 / YM2149).

- **`DisplayChipBrowserCommandModule` analogous to `SoundCommandModule`** —
  gated on `RequireChipInterface = typeof(IDisplayChip)`. `display.list`,
  `display.info` (resolution, scale, refresh, framebuffer pointer).
  Distinct from the existing host-surface `DisplayCommandModule`
  (`display.open` / `display.close` / `display.status`) — those manage
  the OS window, this would inspect the emulated display chip(s).

### Polish

- **`chip.read` numeric prefix consistency.** The browser accepts `0x`,
  `0o`, `0b`, `$` for input. Document this prominently in
  `chip.read --help`.

- **`chip.info` row count is hard-coded in the test (11).** If new
  `[Chip]` fields land in `Emulation.Abstractions`, update both the
  module and the test in lockstep.

- **`set.radix` aliases short list.** Currently `h/d/o/b` and
  `16/10/8/2`. Possibly add `hexadecimal` / `decimal` / `octal` /
  `binary` as long-form aliases — trivial but rounds out UX.

- **`chip.dump` could group registers by access type.** Right now
  read-only / write-only / side-effecting are interleaved with
  read-write registers. Optional `--by-access` flag could group them.

- **Hidden command discoverability.** `chip.bits` is implicitly safe for
  side-effecting registers; mention this in the `--help` for
  `chip.read` so users discover the safer alternative.

### Out of scope (deliberately, see ExtensionModel.md §10 anti-patterns)

- Marker interfaces (`IHasMmu`, `ISidHost`). Use the new attribute
  gates instead.
- Re-instantiating modules per attach. Modules stay singletons; reach
  attach-scoped state via `IMachineAttachmentInfo` in handlers.
- Per-chip command modules in `Cli.BuiltInCommands`. They live in the
  chip's own NuGet package (reflection discovers them automatically).
- A unified MMU / sound-voice / network abstraction across architectures.
  Not without evidence the abstraction is real.

---

## How to extend (TL;DR)

1. Read `DOCS/RetroCore.Cli.ExtensionModel.md` §2 to pick the right
   command level.
2. Drop a `[CommandModule]` class into the matching package
   (machine / chip / CPU / family / shared).
3. Pick the right gate field on `[CommandModule]` — match
   ExtensionModel.md §3 table.
4. Reach attached state via `ctx.Services.GetService(typeof(IMachineAttachmentInfo))`.
5. Format integers via `NumericFormatter` so `set.radix` works.
6. Test against a fake `IMachineAttachmentInfo` — see
   `Cli.Core.Tests/AttachmentGateTests.cs` and
   `Cli.BuiltInCommands.Tests/ChipBrowserCommandModuleTests.cs` for
   templates.
