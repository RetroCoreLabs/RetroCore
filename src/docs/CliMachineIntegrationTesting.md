# Cli Machine Integration Testing

How to add a per-machine integration test that drives a real
`RetroCore.Machines.*` package through the
`RetroCore.Cli.*` command framework — using only the public command
surface, not direct calls into the machine.

The goal of this document is to capture the concrete pattern that
emerged from porting Dragon 32 into the Cli framework, so future
machines (Apple II, Tiki-100, Sun-3, …) can drop in alongside without
reinventing the wiring.

> **Reference test**:
> `E:\Dev\Repos\Ronny\RetroCore\src\tests\RetroCore.Cli.IntegrationTests\tests\MachineIntegration\Dragon32IntegrationTests.cs`

---

## Where the test lives

| Test type                                         | Location                                                                                              |
|---------------------------------------------------|-------------------------------------------------------------------------------------------------------|
| Framework wiring smoke test (one per machine)     | `src/tests/RetroCore.Cli.IntegrationTests/tests/MachineIntegration/<Machine>IntegrationTests.cs`     |
| Deeper machine-specific integration / boot tests  | The machine package's own `tests/` folder (e.g. `src/Machines/DragonData/RetroCore.Machines.Dragon/tests/Dragon32BootTests.cs`) |

Rule of thumb:

* `Cli.IntegrationTests` answers **"does this machine plug into the
  framework?"** Catalogue discovery, `machine.start`, CPU advances PC,
  `machine.stop` detaches. One file, ~7 short tests.
* The machine package answers **"does this machine actually boot?"** —
  ROM signatures, framebuffer canaries, BASIC prompt characters in
  VRAM, hardware-specific IRQ wiring. Belongs alongside the rest of the
  machine's correctness tests.

If a test needs anything more than `machine.start <id>` to reach the
state being asserted (mounting a tape, applying a `--rom` arg,
fast-forwarding the cassette to a known position), it belongs in the
machine package.

---

## Required references

The `Cli.IntegrationTests.csproj` already references:

* `RetroCore.Commands.Abstractions`
* `RetroCore.Commands`
* `RetroCore.Commands.Scripting`
* `RetroCore.Commands.Console`, `RetroCore.Commands.Console.Spectre`
* `RetroCore.Commands.BuiltIn`
* `RetroCore.Hosting.Machines`, `RetroCore.Hosting.Abstractions`

Add the new machine's package as a `<ProjectReference>` in
`Cli.IntegrationTests.csproj`:

```xml
<ProjectReference Include="..\..\RetroCore.Machines.<Foo>\src\RetroCore.Machines.<Foo>.csproj" />
```

That's the only build-graph change needed. The CPU and chip packages
the machine depends on come along transitively.

---

## The seven smoke tests

Every per-machine integration test fixture should cover the same seven
checkpoints. Copy `Dragon32IntegrationTests.cs` and rename the type
references — the assertions are mechanical.

| #   | Test name                                                  | What it proves                                                                              |
|-----|------------------------------------------------------------|---------------------------------------------------------------------------------------------|
| 1   | `Catalogue_Discovers_<Machine>_From_LoadedAssembly`        | The `[Machine]` attribute lands in the catalogue with the right `Id` / `DisplayName`.       |
| 2   | `MachineList_Command_Includes_<Machine>_In_Table`          | `machine.list` finds and renders it.                                                        |
| 3   | `MachineStart_Attaches_A_Real_<Machine>`                   | `machine.start <id>` attaches the concrete type and fires `HostChanged`.                    |
| 4   | `Stepping_The_Attached_Machine_Advances_The_PC`            | The CPU is wired and runs real ROM code (PC moves).                                         |
| 5   | `KbType_Routes_Directly_When_Module_Has_Services`          | `MachineInputHelper.InjectBatch` accepts characters into the machine's input surface.       |
| 6   | `MachineStop_Detaches_Cleanly`                             | `machine.stop` releases the machine and clears `IsAttached`.                                |
| 7   | `Full_Lifecycle_Sequence_Roundtrips_Cleanly`               | `machine.list → machine.start → Run → machine.current → display.status → machine.stop` end-to-end with no errors. |

If a test in this list doesn't apply to the machine (e.g. it has no
keyboard at all), drop it and add a one-line comment in the fixture
explaining why.

---

## Pinning the machine type

The catalogue scan walks `AppDomain.CurrentDomain.GetAssemblies()`. NUnit
won't load an assembly until at least one type from it is referenced by
the running test code. Keep one `private static readonly` reference at
the top of the fixture:

```csharp
private static readonly Type _pin = typeof(Dragon32Machine);
```

Without this, the catalogue's already-loaded scan finds zero machines
and every test fails with "no machine with id 'foo' in the catalogue."

---

## Bootstrap helper

Use `CliIntegrationBootstrap.Create` exactly as the Sdl2 demo does —
that's what's being validated. Two services need to be supplied via
`ExtraServices` for `kb.*` commands to even compile a callable graph:

```csharp
PasteQueue pasteQueue = new PasteQueue(framesBetweenChars: 6);
IClipboardSource clipboard = new StubClipboard();   // local no-op
CliBootstrapResult r = CliIntegrationBootstrap.Create(new CliBootstrapOptions
{
    OutputSink = sink,
    Prompter   = new ScriptedPrompter(),
    ExtraServices = new object[] { pasteQueue, clipboard },
});
```

A `StubClipboard` lives in the fixture as a private nested class — a
~10-line `IClipboardSource` whose `GetText`/`SetText` mutate an
in-memory string. No need to touch the SDL2 host's clipboard.

---

## Asserting CPU advance

`MachineBase.Run(int maxInstructions)` returns the number of CPU
instructions executed. Compare PC before / after through the concrete
machine's `.Cpu<XYZ>.Registers.PC` accessor:

```csharp
ushort pcBefore = (ushort)machine.Cpu6809.Registers.PC;
long executed = machine.Run(maxInstructions: 50);
ushort pcAfter = (ushort)machine.Cpu6809.Registers.PC;

Assert.That(executed, Is.GreaterThan(0L));
Assert.That(pcAfter, Is.Not.EqualTo(pcBefore));
```

Don't assert *what* the PC advances to — that's a boot-sequence claim
and lives in the machine's own boot tests. Just that it moves at all,
which proves the CPU/bus/ROM-overlay graph is intact.

---

## How `kb.*` / `bg.*` / `input.*` get their services

`ReflectionDiscoverer.ActivateModuleInstance` prefers the parameterless
constructor when present (per its own xmldoc). Without help, that means
modules with both a parameterless degraded-mode ctor and a
service-injecting ctor — `KeyboardCommandModule`,
`BackgroundCommandModule`, `InputCommandModule` — would always land in
degraded mode through reflection.

`CliIntegrationBootstrap.Create` works around this by pre-registering
the rich ctor *before* the reflection scan when the matching services
are present in `ExtraServices`. Same pattern as `DebugCommandModule`:
register if you have what it needs, otherwise let reflection produce
the parameterless degraded form.

**What the host needs to put in `ExtraServices`** for the rich form to
win:

| Module                     | Required services                                                           |
|----------------------------|-----------------------------------------------------------------------------|
| `KeyboardCommandModule`    | `PasteQueue`, `IClipboardSource` (session is auto-registered by bootstrap)  |
| `BackgroundCommandModule`  | `BackgroundVisibilityState`                                                 |
| `InputCommandModule`       | `InputModeState`                                                            |
| `DebugCommandModule`       | An `IDapRequestSink` (typically a `DapDebugSession`)                        |

If a runner doesn't supply one of these, the corresponding command
group runs in degraded mode and reports
`"Host did not register..."` on every invocation — that's intentional;
plain console runners that don't have a clipboard or paste queue still
get a working command stub instead of a hard failure.

**DAP — extra step for debug commands**: passing a `DapDebugSession`
via `ExtraServices` makes `DebugCommandModule` resolvable, but the
session still needs to attach to the machine. The bootstrap doesn't
do this for you — wire it on `OnAttached` / `OnDetached`:

```csharp
boot.Session.OnAttached += (m, _) =>
{
    if (m is MachineBase mb && !dap.IsAttached) dap.Attach(mb);
};
boot.Session.OnDetached += (_, _) =>
{
    if (dap.IsAttached) dap.Detach();
};
```

The Dragon32 test harness does exactly this so `cpu.regs`, `mem.dump`,
`cpu.disasm`, `break.set`, etc. all reach a live machine.

---

## What NOT to put in this test

The integration test is a tripwire for framework-machine wiring, not a
machine correctness suite. Per-machine tests in the machine's own
package own:

* ROM signature checks (e.g. "first byte of BASIC ROM is `0x7E`").
* Framebuffer canaries (VDG / VRAM regression watchdogs).
* Boot-to-prompt assertions ("after 100,000 instructions, the BASIC
  ready prompt is in VRAM").
* Cartridge / tape / disk format handling.
* Keyboard matrix shift-cell synthesis correctness.
* IRQ / FIRQ / NMI plumbing.

If those concerns drift into `Dragon32IntegrationTests.cs`, move them
to `src/Machines/DragonData/RetroCore.Machines.Dragon/tests/`.

---

## Adding the next machine

1. Add a `<ProjectReference>` to the new machine's csproj inside
   `src/tests/RetroCore.Cli.IntegrationTests/tests/RetroCore.Cli.IntegrationTests.csproj`.
2. Copy
   `src/tests/RetroCore.Cli.IntegrationTests/tests/MachineIntegration/Dragon32IntegrationTests.cs`
   to `<Machine>IntegrationTests.cs`.
3. Update the `_pin` field, the catalogue id (`"dragon32"` → `"<id>"`),
   the concrete machine type, and the CPU-register accessor used in the
   PC-advance test.
4. Run `dotnet test --filter Category=<Machine>` — all seven should pass
   green on a clean machine port.
5. Anything more elaborate (boot-screen assertions, mounting a known
   disk and checking the directory) goes into the machine package.
