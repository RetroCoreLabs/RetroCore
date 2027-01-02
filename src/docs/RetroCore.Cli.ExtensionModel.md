# RetroCore.Cli — Extension Model

> Comprehensive guide to writing command modules for the RetroCoreLabs Cli
> framework: how the gates work, where modules live, when to use which
> mechanism, how chips opt into metadata-driven introspection, and how
> session-global preferences (radix) work.

**Audience:** every author of a NuGet package that ships emulator machines,
chips, CPUs, or generic tooling, AND every author of a `[CommandModule]` —
whether it lives inside a machine package, a chip package, or a stand-alone
command library.

---

## 1. Mental model

The Cli runtime is a **reflection-discovered, attribute-driven, capability-gated**
command system. The discovery loop is built once at startup; activation is
re-evaluated every time the user attaches a different machine.

```
┌─────────────────────────┐    discover at startup
│  every loaded assembly  │ ───────────────────────┐
│   [CommandModule]…       │                        │
└─────────────────────────┘                        ▼
                                        ┌──────────────────┐
                                        │ CommandRegistry  │
                                        │  ┌──────────────┐│
       machine.attach / detach          │  │ ModuleEntry  ││
                  ─────────────────────▶│  │  Active?     ││──── help / dispatch
                                        │  └──────────────┘│
                                        │       …          │
                                        └──────────────────┘
                                            ▲
                       ┌────────────────────┴──────────────────┐
                       │                                       │
              ICommandContext.Host                  IMachineAttachmentInfo
              ICommandContext.State                 (per-attach service)
```

Each module declares **which contexts it cares about** via attribute fields on
`[CommandModule]`. The registry evaluates those gates against
`ICommandContext.Host` + `ICommandContext.State` + the
`IMachineAttachmentInfo` service. Modules whose gates don't match disappear
from `help`, completion, and dispatch.

---

## 2. The five command levels

Cli supports five levels of command scope. **Pick the highest level that
genuinely applies** to your command — that's where you minimise duplication
and maximise re-use.

| Level                | Where commands live                              | Gate mechanism                                                          | Examples                              |
|----------------------|--------------------------------------------------|-------------------------------------------------------------------------|---------------------------------------|
| 1. Repo-wide         | `Cli.BuiltInCommands` (`CoreCommandModule` etc.) | None (no gate)                                                          | `help`, `exit`, `echo`, `set.radix`   |
| 2. Smart shared      | `Cli.BuiltInCommands` (`ChipBrowserCommandModule`) | None — metadata-driven discovery via the bus                          | `chip.list`, `chip.info`, `chip.read` |
| 3. Family            | Family base package, e.g. `Machines.Sun.Base`    | `RequireCapabilities = new[] { "family:Sun" }`                          | `sun.idprom`, `mac.adb-scan`          |
| 4a. Chip category    | `Cli.BuiltInCommands` or a chip-family package   | `RequireCapabilities = new[] { "chip:ISoundChip" }`                     | `sound.voices`, `display.fb-info`     |
| 4b. Specific chip    | The chip's own package                            | `RequireCapabilities = new[] { "chip:Sid" }`                            | `sid.combined-waveforms`              |
| 5. CPU               | The CPU's own package                             | `RequireCapabilities = new[] { "cpu:CpuMC68K" }`                        | `68k.sr.decode`, `sparc.asi`          |
| 6. Concrete machine  | The machine's own package                         | `RequireContextType = typeof(Nd100Machine)` or `"machine:Nd100Machine"` | `nd100.bpun`, `nd500.domload`         |

Levels 3–5 ride the existing `RequireCapabilities` string-token field
on `[CommandModule]`; the Cli host bootstrap publishes the tokens into
`ICommandContext.State` on every machine attach via
`RetroCore.Hosting.Machines.Bootstrap.CapabilityTokens`. Level 6 can use
`RequireContextType` directly (typed CLR check on `ctx.Host`) or the
`machine:<TypeName>` token — pick whichever is more readable. Handler
code reaches the typed chip / CPU instance via
`IMachineAttachmentInfo` from `ctx.Services`, **not** via the gate.

### How to choose

1. **Can it use existing metadata?** → write a Level 2 smart shared command
   in `ChipBrowserCommandModule` / extend `CoreCommandModule`.
2. **Does a category interface cover the surface?** (`ISoundChip`,
   `IDisplayChip`, ...) → Level 4a.
3. **Is the command genuinely per-chip?** → Level 4b.
4. **Is it per-CPU / per-family / per-concrete-machine?** → Level 5 / 3 / 6.
5. **Otherwise** → Level 1 (`Cli.BuiltInCommands`).

The default is **the highest level that applies**. Per-chip-quirk modules
(Level 4b) are the exception, not the norm — most chip work belongs at
Level 4a (`RequireCapabilities = new[] { "chip:<Interface>" }`).

---

## 3. Attribute reference

### `[CommandModule]`

```csharp
[CommandModule(
    Name = "sound",                            // module key in help / overview
    Description = "Generic sound-chip commands.",
    Category = "Audio",                        // optional grouping for UIs
    RequireContextType = null,                 // host type (concrete or interface/base)
    RequireCapabilities = new[] {              // tokens read from ctx.State
        "chip:ISoundChip"                      // any chip implementing ISoundChip
    })]
public sealed class SoundCommandModule { … }
```

Capability tokens published by the Cli host bootstrap on every machine
attach (see `RetroCore.Hosting.Machines.Bootstrap.CapabilityTokens`):

| Token                       | Meaning                                                                  |
|-----------------------------|--------------------------------------------------------------------------|
| `chip:<TypeName>`           | A chip whose CLR type / interface has this simple name is present.       |
| `chip-part:<PartNumber>`    | A chip whose `[Chip].PartNumber` matches is present.                     |
| `cpu:<TypeName>`            | Active CPU class — also published for every base class in the chain.    |
| `family:<Family>`           | Attached machine's `[Machine].Family` (case-insensitive match).         |
| `machine:<TypeName>`        | Attached machine class — also every base class in the chain.            |

All `RequireCapabilities` tokens must be present (AND-gating). The
registry's existing string-token evaluator handles activation; no new
attribute fields needed.

### `[Command]` / `[Arg]` / `[Opt]`

```csharp
[Command("sound.voices",
         Description = "Show voice state for a sound chip (default: first one).",
         Category = "Audio",
         Aliases = new[] { "sound.v" },
         Hidden = false,
         RequiresMachineThread = false)]
public void Voices(
    [Arg(Name = "chip", Description = "Chip name (optional).", Required = false)] string? chip,
    [Opt(Name = "format", Aliases = new[]{"f"}, Description = "Output format.")] string format,
    ICommandContext ctx)
{
    // command body
}
```

The `ICommandContext` parameter must be **last** when present. The reflection
discoverer treats it specially and injects the live context at dispatch time.

---

## 4. Reaching state from inside a command

Use `ICommandContext` as the universal portal:

```csharp
public void List(ICommandContext ctx)
{
    // The attached machine (cast to MachineBase or your concrete type
    // when the gate guarantees it).
    object? machine = ctx.Host;

    // Per-attach chip catalogue. The Cli host bootstrap refreshes this
    // automatically on attach/detach. Returns null when no machine attached.
    IMachineAttachmentInfo? attach =
        ctx.Services.GetService(typeof(IMachineAttachmentInfo)) as IMachineAttachmentInfo;

    // Typed chip lookup. Empty list when no machine attached or no match.
    IReadOnlyList<ISoundChip> chips = attach?.GetChips<ISoundChip>()
                                      ?? Array.Empty<ISoundChip>();

    // Run on the machine thread when the command touches CPU state.
    ctx.InvokeOnMachineThread(() => { /* … */ });

    // Output sink — never write to Console.* directly.
    ctx.Output.WriteLine("…");
    ctx.Output.WriteTable(new TableModel("Col1", "Col2"));

    // Free-form per-session state (radix, user preferences).
    NumericRadix radix = NumericFormatter.GetRadix(ctx);
}
```

### Constructor injection

Modules may declare a non-parameterless constructor; the discoverer resolves
arguments from `IRunnerServiceCollection`. Commonly available services:

| Service                       | Source                                          |
|-------------------------------|-------------------------------------------------|
| `IMachineSession`             | Cli host bootstrap                              |
| `IMachineCatalogue`           | Cli host bootstrap                              |
| `IDisplaySurface`             | Host (SDL3 / Avalonia) or `NullDisplaySurface`  |
| `ICommandOutputSink`          | Host                                            |
| `IMachineAttachmentInfo`      | Cli host bootstrap (per-attach)                 |
| `ILogBridge`                  | Optional, when host supplies one                |
| `IDapRequestSink`             | Optional, when debugger is wired                |
| Runner-supplied extras        | Via `CliBootstrapOptions.ExtraServices`         |

```csharp
[CommandModule(Name = "machine.diag")]
public sealed class MachineDiagModule
{
    private readonly IMachineSession _session;
    private readonly IMachineCatalogue _cat;

    public MachineDiagModule(IMachineSession session, IMachineCatalogue cat)
    { _session = session; _cat = cat; }

    // Also provide a parameterless ctor for the BuiltInCommands tests
    // that don't construct a full bootstrap.
    public MachineDiagModule() { _session = null!; _cat = null!; }

    [Command("machine.diag", Description = "Quick diagnostic dump.")]
    public void Diag(ICommandContext ctx) { … }
}
```

> The discoverer prefers the **parameterless** constructor when present.
> If the rich ctor is required (because the module needs services that have
> no degraded fallback), omit the parameterless ctor or pre-register a
> canonical instance via `registry.AddModule(...)` in the host bootstrap.

---

## 5. Chip introspection — the metadata pipeline

The chip browser (`chip.list`, `chip.info`, `chip.ports`, `chip.read`,
`chip.write`, `chip.decode`, `chip.bits`, `chip.dump`) is **entirely
metadata-driven**. New chips light up the entire surface the moment they're
added to the bus; chips that declare a register map gain port-level
introspection automatically.

### Decorate the chip class

```csharp
using RetroCore.Abstractions.Chips;

[Chip(
    Name = "MC6845",
    PartNumber = "MC6845",
    Manufacturer = "Motorola",
    Year = 1977,
    Frequency = 1_000_000)]
[ChipRegisterMap(typeof(CrtcRegister))]
public sealed class Mc6845 : IIODevice
{
    // … implements ReadPort / WritePort, etc.
}
```

### Decorate the register enum

```csharp
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

public enum CrtcRegister
{
    [Description("Horizontal Total — number of character columns per row")]
    HTotal = 0,

    [Description("Horizontal Displayed — visible column count")]
    HDisplayed = 1,

    [Description("Video Control Register — display enable, cursor blink, …")]
    [ChipRegisterBits(typeof(VideoControlBits), Access = RegisterAccess.ReadWrite)]
    VideoControl = 8,

    [Description("Status — read clears pending vertical-blank interrupt")]
    [ChipRegisterBits(typeof(StatusBits), Access = RegisterAccess.ReadHasSideEffects)]
    Status = 10,
}
```

### Decorate the bit-decode enum

```csharp
[Flags]
public enum VideoControlBits : byte
{
    [Description("Display enable — video output active when set")]
    DEN = 1 << 0,

    [Description("Cursor blink rate: 0 = solid, 1 = blink")]
    CB = 1 << 5,
}
```

### What the user sees

```text
> chip.list
 #  Name     Part #   Manufacturer  Year  Address window     Map?
 1  MC6845   MC6845   Motorola      1977  0x0100..0x010F     yes

> chip.ports MC6845                          # or: chip.ports 1
 Offset  Name          Access               Bits              Description
 0x0     HTotal        Unspecified                            Horizontal Total — character columns per row
 0x1     HDisplayed    Unspecified                            Horizontal Displayed — visible column count
 0x8     VideoControl  ReadWrite            VideoControlBits  Video Control Register — display enable, cursor blink
 0xA     Status        ReadHasSideEffects   StatusBits        Status — read clears pending vertical-blank IRQ

> chip.read MC6845 VideoControl              # or: chip.read 1 VideoControl
MC6845.VideoControl = 0x21  [peek]            # auto-decode follows because [ChipRegisterBits] is present
 Bit  Name  Value  Description
  0   DEN    1     Display enable — video output active when set
  5   CB     1     Cursor blink rate: 0 = solid, 1 = blink

> chip.read MC6845 Status                    # peek — safe, returns latched value without clearing IRQ
MC6845.Status = 0x80  [peek]
 Bit    Name    Value  Description
  7     VBlank   1     Vertical blanking interrupt pending

> chip.read MC6845 Status --live             # invokes the side-effecting read; clears pending IRQ
MC6845.Status = 0x80  [live read]
 …

> chip.read 1 Status                         # exactly the same chip — by # ID
MC6845.Status = 0x00  [peek]                 # IRQ was cleared by the previous --live read
```

### Debug-safe reads — the `Peek*` interface methods

Every chip and every memory writes its own `PeekPort` (port bus) or `PeekByte`
(memory bus). It returns the byte a real read would return and leaves out
everything else that read does: clearing an interrupt flag, moving a queue on,
clearing latched data. The base class `ChipBase` declares both, and refuses for a
chip that has written neither; `MemoryBase` demands it. A test looks through every
device class and fails on one without its own.

```csharp
public class Mc68B50Acia : ChipBase, IIODevice
{
    public byte ReadPort(uint port)
    {
        if ((port - StartPort) == 0)
        {
            // Real-hardware read: clear the IRQ flag on status read.
            byte status = _statusLatched;
            _statusLatched &= ~IrqFlag;
            return status;
        }
        return ReadData(port);
    }

    public override byte PeekPort(uint port)
    {
        if ((port - StartPort) == 0) return _statusLatched;   // no clear
        return PeekData(port);
    }
}
```

The Cli `chip.read` / `chip.decode` / `chip.dump` all call `Peek*` by default
so the user can pull register state from a running machine without
disturbing it. Pass `--live` to deliberately invoke the side-effecting
read.

### Side-effect safety table

| `Access` value           | `chip.read` default (peek) | `chip.read --live`              | `chip.dump`                         |
|--------------------------|----------------------------|---------------------------------|--------------------------------------|
| `Unspecified` (default)  | Peek — no side effects     | Side-effecting read             | Peek                                 |
| `ReadOnly`               | Peek                       | Side-effecting read             | Peek                                 |
| `WriteOnly`              | Error — write-only         | Error — write-only              | Shown as `—`                          |
| `ReadWrite`              | Peek                       | Side-effecting read             | Peek                                 |
| `ReadHasSideEffects`     | Peek                       | Side-effecting read             | Peek (note column flags it)          |

`chip.bits` is always safe — it reads metadata only, never touches the chip.

---

## 6. Session-global radix

`set.radix hex|dec|oct|bin` (in `CoreCommandModule`) writes to
`ctx.State["cli.radix"]`. Every command that formats integers should call
through `NumericFormatter`:

```csharp
public void Show(ICommandContext ctx)
{
    ushort pc = 0x1234;
    ctx.Output.WriteLine("PC = " + NumericFormatter.FormatWord(ctx, pc));
}

//  >>> default (hex):                    PC = 0x1234
//  >>> after "set.radix oct":            PC = 0o011064
//  >>> after "set.radix bin":            PC = 0b0001001000110100
//  >>> after "set.radix dec":            PC = 4660
```

The formatter exposes:

- `FormatByte(ICommandContext, byte)`
- `FormatWord(ICommandContext, ushort)`
- `FormatDWord(ICommandContext, uint)`
- `Format(ICommandContext, ulong, width = 0)`
- `Format(NumericRadix, ulong, width = 0)` — bypass the context
- `GetRadix(ICommandContext)` / `SetRadix(ICommandContext, NumericRadix)`

**Radix is a display preference, not a per-machine capability.** Never gate a
module on `RequireCapabilities = new[]{"oct"}`; just call through the
formatter and let the user pick.

---

## 7. Layout — where the package lives

| Package contents                                          | Lives in…                                                  |
|-----------------------------------------------------------|------------------------------------------------------------|
| Cross-cutting / chip-browser / sound / display surface    | `RetroCore.Commands.BuiltIn`                       |
| Concrete-machine commands                                 | the machine's own NuGet (e.g. `Machines.ND100`)            |
| Chip-specific quirks                                      | the chip's own NuGet (e.g. `Chips.MOS.Sid`)                |
| Family-wide commands                                      | the family base NuGet (e.g. `Machines.Sun.Base`)           |
| CPU-specific decoders                                     | the CPU's own NuGet (e.g. `CPU.MC68K`)                     |

Drop a `[CommandModule]` class anywhere in any package; the bootstrap's
reflection scan picks it up. No central registry edit needed.

---

## 8. Testing patterns

### Fake `IMachineAttachmentInfo`

The `Cli.Core.Tests` and `Cli.BuiltInCommands.Tests` projects contain
`FakeAttachmentInfo` / `ChipFakeAttachmentInfo` test doubles you can crib
from. Install them via a minimal `IServiceProvider`:

```csharp
[Test]
public void Module_Activates_When_Sid_Present()
{
    FakeAttachmentInfo info = new FakeAttachmentInfo();
    info.AddChip(new FakeSid());

    MiniServiceProvider services = new MiniServiceProvider();
    services.Add<IMachineAttachmentInfo>(info);

    CommandRegistry reg = new CommandRegistry();
    reg.AddModule(new SoundCommandModule());
    reg.BindContext(new TestContext(host: info, services: services));

    Assert.That(reg.GetActiveCommands(), Has.Count.GreaterThan(0));
}
```

### Gate toggle test

`AttachmentGateTests` in `Cli.Core.Tests` covers every gate type
(interface, type, CPU, family) and verifies `HostChanged` refreshes
activation. Use it as the template for new gate fields.

### Chip-browser round-trip

`ChipBrowserCommandModuleTests` in `Cli.BuiltInCommands.Tests` decorates a
test chip with the full metadata stack and exercises `chip.list` /
`chip.info` / `chip.ports` / `chip.read` / `chip.write` / `chip.decode` /
`chip.bits` / `chip.dump` against it. Side-effect safety is asserted by
flagging one register with `ReadHasSideEffects`.

---

## 9. What's NOT a module

- **Settings stored in `[Machine]` or `[Chip]` metadata** — that's
  configuration, not behaviour. Read it via reflection in a Level-2
  shared command (`chip.info`).
- **Per-instruction CPU decoders** — those belong in the CPU's
  `Disassembler` and are reached via `disasm.*` commands (in
  `DebugCommandModule`).
- **DAP debug commands** — they live in `DebugCommandModule` and route via
  `IDapRequestSink`; don't reimplement them as bare modules.
- **UI overlays / window management** — those are host responsibilities,
  not modules. `display.open` is the exception (it routes via
  `IDisplaySurface`).

---

## 10. Anti-patterns

- ❌ **Marker interfaces** (`IHasMmu`, `ISidHost`) — the metadata already
  expresses the same thing via `[Chip]` / `[Machine]` / `[CpuDescription]`.
  Use the gate fields instead.
- ❌ **Stringly-typed `ctx.State["chip-types"]` matching** — use the
  attribute fields; they're refactor-safe and discoverable.
- ❌ **Catching gate-evaluator gaps in the handler body** (`if (chip == null) { … }`)
  for everything. If the module needs a chip, gate on it and trust the
  registry; the handler can `null`-check defensively but shouldn't carry
  the activation logic.
- ❌ **Cross-package chip-specific commands in `Cli.BuiltInCommands`** —
  put them in the chip's own package. The bootstrap auto-discovers them.
- ❌ **Re-instantiating modules per attach** — modules are singletons.
  Reach attach-scoped state via `IMachineAttachmentInfo` from inside the
  handler, not via constructor injection.

---

## 11. Quick-reference checklist

When adding a new command:

- [ ] What's the **highest** level that applies? (cookbook §2)
- [ ] Right **gate field** picked? (reference §3)
- [ ] Module lives in the **right package**? (layout §7)
- [ ] Handler uses `ctx.Output`, not `Console.*`? (§4)
- [ ] Integer values go through `NumericFormatter`? (§6)
- [ ] Side-effecting chip reads are guarded by `RegisterAccess`? (§5)
- [ ] Unit test fixed for the new gate behaviour? (§8)
- [ ] CHANGELOG entry in the package's own folder?

---

## Related documents

- `src/Commands/RetroCore.Commands.Abstractions/src/docs/README.md` — package overview
- `src/Hosting/RetroCore.Hosting.Machines/src/docs/README.md` — bootstrap + integration
- `src/Commands/RetroCore.Commands.BuiltIn/src/docs/README.md` — built-in module catalogue
- `DOCS/RetroCore.Hosting.Machines.Architecture.md` — host integration architecture
- `DOCS/RetroCore.Cli.UserGuide.md` — end-user CLI guide

## License

MIT
