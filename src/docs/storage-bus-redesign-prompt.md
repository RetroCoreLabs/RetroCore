# Prompt: RetroCore Storage — Redesign Slots as Bus + Per-Unit Media (Option C)

> **You are NOT to start coding when you read this. Your first job is to do
> the research described in §1. After the research, REPORT BACK with a
> design proposal and WAIT for human approval before touching code.**

---

## 0. Hard rules (CLAUDE.md — non-negotiable)

These apply to every change you make and override any contradicting advice
elsewhere. Read `E:\Dev\Repos\Ronny\RetroCore\CLAUDE.md` and
`C:\Users\ronny\.claude\CLAUDE.md` in full before starting. Summary:

- **C# only. No LINQ. No `foreach`. No `async/await/Task/ValueTask`. No
  `Silk.NET`. No `Microsoft.Extensions.Logging`. Use the project's own
  `Logger.Log` only.**
- **No `event Action<...>`** — declare named delegates (e.g.
  `public delegate void BlockReadCallback(...)`).
- **Standard C# member ordering** (fields → constants → delegates → events →
  ctors → properties → public methods → protected → internal → private →
  nested types).
- **Hot-path zero-allocation discipline**: use `Span<T>`, `ArrayPool<T>`,
  `stackalloc`, `readonly struct`, ring buffers; avoid heap allocs and
  closures in per-instruction / per-frame paths.
- **Always full paths** when referencing or creating files (especially `.md`).
- **No assumptions — if uncertain, ASK.**
- **Never modify existing unit tests to make code changes pass.** If tests
  fail, the code is wrong.
- **NEVER mention Claude / AI / "co-authored-by" in git commits.** Ever.
- **Only fix the new NuGet (`Nuget\RetroCoreLabs.*\` and `Nuget\Tools\*`).
  Do not touch `Emulated.*` legacy beyond bug fixes.** This task is
  *analysing* legacy code but only *modifying* NuGet code.
- **No port-time "improvements":** when porting legacy behaviour, port it
  bit-for-bit. Don't rationalise legacy quirks away as "only matters for X".
- **XML doc comments required on every public type/member; inline `//`
  comments on non-obvious lines.** (Overrides the global "default to no
  comments" rule for this codebase.)
- **Don't create test programs outside the unit-test projects.** No scratch
  console apps.
- **Always run `dotnet build` and the relevant `dotnet test` before
  declaring done.** Compilation success is not feature success — manually
  verify behaviour.

---

## 1. **Mandatory first step — analyse the legacy controller / storage model**

The user (Ronny) suspects that during the NuGet port we **dropped the
ability to add controllers**, and replaced a flexible bus + controller +
unit + media model with a flatter slot + unit + file-extension model that
can only express one media type per slot. He wants you to **read the
legacy first** and tell him whether that suspicion is correct before any
redesign is committed.

**Read these legacy files in full and produce a written summary**
(structure described in §1.4 below):

### 1.1 Core legacy abstractions

- `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Common\Machine\MachineBase.cs`
  — focus on `AddController(controllerId, controller)` (line 150 area),
  storage attach paths, `ResolveBootDevice`,
  `AttachDeviceFilesFromConfig`, `AttachDeviceFile`.
- `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Common\Machine\MachineStorageManager.cs`
  — the legacy `StorageManager` lifecycle (mount, unmount, ReadBlock,
  WriteBlock, MountFromData).
- `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Common\Machine\DeviceControllerBase.cs`
  — base class for controllers; note the callback contract
  (`BlockReadCallback`, `BlockWriteCallback`, `CharacterReadCallback`,
  `CharacterWriteCallback`, `BlockReadIntoCallback`, `DeviceInfoCallback`,
  `IsMountedCallback`) and how the machine wires them via `AddController`.
- `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Common\Machine\ICharacterDevice.cs`
  — the character-device side (for serial/terminal/tape character
  streaming).
- `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Common\Machine\IStorageCallbackReceiver.cs`
  — the contract a controller implements to receive storage callbacks.

### 1.2 Legacy controller examples (cross-bus reading)

Read at least three concrete controllers to understand the full surface:

- **SCSI (multi-media bus, heterogeneous targets):**
  - `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Common\SCSI\SCSIFullDevice.cs`
  - `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Common\SCSI\SCSIConfigurableHDD.cs`
  - `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Common\SCSI\SCSICDROM.cs`
  - `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Sun\SCSI\Sun3\Sun3SIBoard.cs`
  - `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Sun\SCSI\Sun2\SCSIHostAdapter.cs`
- **NDBus (mixed block + character + serial controllers):**
  - `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\ND\CPU\NDBUS\NDBusDeviceBase.cs`
  - `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\ND\CPU\NDBUS\NDBusDiscControllerSCSI.cs`
  - `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\ND\CPU\NDBUS\NDBusTerminal.cs`
- **UniBus (DEC PDP-11):**
  - `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\DEC\UniBus\UniBusDeviceBase.cs`

Goal: understand the legacy **conceptual layering**:

```
Machine ──owns──> [Controllers]
                       │
                       ├── Controller "scsi0"  (controllerId, mediaCategory?)
                       │       │
                       │       ├── Unit 0 ── Block device (HDD)
                       │       ├── Unit 4 ── Tape device   ← heterogeneous!
                       │       └── Unit 6 ── CD-ROM device
                       │
                       ├── Controller "term0" (character device)
                       └── Controller "papertape0" (character device, stream)
```

In particular: **can a legacy controller host different media types on
different units?** (Almost certainly yes for SCSI.) **How does the legacy
boot path know which controller hosts the boot device?** **What is the
legacy "controllerId" naming convention** (e.g. `smd0`, `scsi0`, `term0`,
`papertape0`, `hawk0`)? Cite line numbers.

### 1.3 The NuGet "after" state — what we have now

- `E:\Dev\Repos\Ronny\RetroCore\src\Core\RetroCore.Abstractions\src\Storage\StorageSlotDescriptor.cs`
- `E:\Dev\Repos\Ronny\RetroCore\src\Core\RetroCore.Abstractions\src\Storage\IStorageMountable.cs`
- `E:\Dev\Repos\Ronny\RetroCore\src\Core\RetroCore.Machines.Base\src\Storage\StorageSlotRegistry.cs`
  (and any other files in `src\Core\RetroCore.Machines.Base\src\Storage\`)
- `E:\Dev\Repos\Ronny\RetroCore\src\docs\storage.md` — canonical
  StorageSlotRegistry storage contract (slot-ID naming, CLI args, fixed
  vs cartridge categories)
- `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Sun\RetroCore.Machines.Sun3\src\Sun3Machine.cs`
  (`RegisterHddStorageSlot` ~line 943, `Sun3SIBoard` integration) — the
  poster-child for the limitation: one `hdd` slot, 7 units, all hard-coded
  to `MachineMediaType.HardDisks`.
- `E:\Dev\Repos\Ronny\RetroCore\src\Commands\RetroCore.Commands.BuiltIn\src\Modules\MachineCommandModule.cs`
  — the `machine.slots` / `machine.mount` / `machine.unmount` commands.
- Other machines that register slots (search:
  `Storage.RegisterSlot(` across `Nuget\RetroCore.Machines.*\src\`).

### 1.4 Deliverable from step 1

A markdown file at
`E:\Dev\Repos\Ronny\RetroCore\src\docs\storage-port-gap-analysis.md`
containing:

1. **Legacy model** — diagram and ~½-page prose explanation of how
   legacy controllers / units / media were wired, with file:line citations.
2. **Current NuGet model** — same structure for what we have now, with
   citations.
3. **The gap** — concrete list of capabilities the port lost. Examples
   to look for (verify, don't assume):
   - Can we add multiple media types to one bus? (Likely no, currently.)
   - Is there a `controllerId` registry / namespace? (Likely lost.)
   - Do `IStreamDevice` / `ICharacterDevice` map cleanly onto
     `StorageSlotDescriptor`? (Probably not — currently character devices
     route via `ConnectionManager`, not the storage registry.)
   - Does the legacy let mid-mount queries inspect the media type? (Yes,
     via the callbacks.) Can we?
4. **Surprises / corrections** — anything you find that contradicts the
   Option C plan in §2 below. If the legacy already solved this and we
   should be porting it, **say so explicitly** and propose porting
   instead of designing fresh.
5. **A short proposed design** (next §2 is the *initial* proposal — your
   research may improve it).
6. **Open questions for Ronny.** **Do not skip this section** — it is
   the gate between research and implementation.

---

## 2. Initial design proposal — Option C

This is the starting point, NOT the final word. Your research in §1 may
modify it.

### 2.1 The mismatch we're fixing

Today on Sun-3, `machine.slots` reports:

```
Slot  Unit  Category    State
----  ----  ----------  ------------
hdd   0     HardDisks   mounted (rw)
hdd   1     HardDisks   empty
…     6     HardDisks   empty
```

On a real Sun-3 SCSI bus, target ID 4 was tape and ID 6 was CD-ROM. Our
model can't represent that — every unit is `HardDisks` because the slot
descriptor declares one fixed `MachineMediaType`. The Category column lies
for the empty units (and is redundant when occupied).

### 2.2 The intended Option C shape

(Verify against §1 findings; revise freely if legacy points elsewhere.)

- **Slot = bus, not media type.** Sun-3 registers one slot named `scsi`
  (or `scsi0`) with `BusKind = Scsi`, `MaxUnits = 7`. The slot itself
  has no `MachineMediaType` — it accepts heterogeneous media.
- **Per-unit media type lives in the mount.** `MountedMediaInfo` (or a
  successor record) gains a `MediaType` field; `machine.mount` accepts an
  optional `--as=<hdd|cdrom|tape|floppy>` (or auto-detects from the file
  extension when unambiguous, e.g. `.iso` → CD-ROM, `.tap` → tape).
- **The slot descriptor declares the legal set** of media kinds it can
  host (`AcceptedMediaTypes = { HardDisks, Cdrom, Tape }`), not a single
  one. Empty units show `—` in the Category column. Occupied units show
  their actual mounted-media type.
- **Per-unit-fixed-type slots** (e.g. C64 cartridge port, Apple I cassette
  jack) keep working: their `AcceptedMediaTypes` has one entry, and the
  user can't mount the wrong kind.
- **Controllers regain first-class status.** Bring back `AddController` /
  per-controller block + character callbacks where the legacy had them,
  or document why the new model is strictly better. Tie controllers to
  slots so `machine.slots` can show `Controller` (already a column) with
  the actual chip name + bus window. **If your §1 analysis shows we lost
  this, fixing it is part of the deliverable.**

### 2.3 Out of scope for this task

- Adding actual CD-ROM / tape **device emulation** (you can leave those
  as stubs that report "not implemented"). Goal here is the *abstraction*
  and the *registration* path, not the data plane for new media types.
- Reworking the legacy `Emulated.*` codebase. Read it, port the missing
  ideas into NuGet, then leave legacy alone.

---

## 3. Acceptance criteria

Before you can call the task done:

1. **§1 deliverable exists** at the specified path and Ronny has approved
   it (don't move to §2/§3 implementation until then).
2. **Every existing `Storage.RegisterSlot(...)` call** in every NuGet
   machine still works — either unchanged (single-media slots) or
   migrated to the new bus model (multi-media slots). No machine regresses.
3. **`machine.slots` no longer lies.** Empty units show no media type;
   occupied units show the actual mounted media type.
4. **`machine.mount` accepts heterogeneous media on the SCSI bus.**
   Demonstrate by mounting `.img` + `.iso` + `.tap` (the latter two can
   resolve to stub controllers) on different units of a Sun-3 SCSI bus
   and showing the result in `machine.slots`.
5. **Existing Sun-3 SunOS 4.1.1 boot still works** —
   `Sun3_60_BootWithSunosImageTests.cs` and the manual boot in
   retrocore-cli both reach multi-user login.
6. **Controllers are addressable again** if §1 confirmed they were lost.
   `machine.controllers` (new command) or an extension to `machine.slots`
   should list each controller with its bus window and the slots it owns.
7. **All existing unit tests pass.** Do not modify a test to make code
   changes work. If a test fails, the code is wrong.
8. **TODO.md + Nuget/MACHINES-STATUS.md + (if relevant) package CHANGELOG
   updated** in the same commit as the code, per
   `feedback_todo_in_same_commit`.
9. **`pwsh src\eng\scripts\sync-port-status.ps1`** runs clean after your
   changes touch anything under `Nuget\RetroCore.Machines.*`.
10. **Build clean, tests green, code formatted via `dotnet format`**.

---

## 4. Behavioural expectations

- **Be sceptical of your own design.** The user has seen multiple
  rounds of "clean redesign" lose legacy capability. Your default
  assumption should be that the legacy already solved this and you
  should port, not invent.
- **Ask before assuming.** If the legacy SCSI controller mounts media by
  controllerId+unit and the new model can't, that's a question for
  Ronny — not a free pass to invent.
- **Honesty over plausibility.** If you don't know whether a legacy
  controller can host mixed media, say "I don't know — need to read
  more". Don't fabricate confident-sounding architecture claims.
- **Cite line numbers** in every claim about legacy or current
  behaviour. "Legacy SCSI supports mixed media" without
  `SCSIFullDevice.cs:NNN` is not a valid claim.

---

## 5. First reply checklist (before you write any code)

1. Confirm you've read `CLAUDE.md` files in full.
2. Confirm you've read every file listed in §1.1, §1.2, §1.3.
3. Produce the §1.4 markdown deliverable at the specified path.
4. List your open questions for Ronny.
5. **Stop. Wait for approval.** Do not begin §2 implementation until
   the deliverable is approved.
