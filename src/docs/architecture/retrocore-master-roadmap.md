# RetroCore — Master Roadmap

> Single ordered plan that merges the previously-scattered planning docs into
> one "what we should be doing next" list. This is the **index of intent**;
> each milestone points at the authoritative source doc rather than copying its
> detail (so the sources stay the single point of truth and this file does not
> drift).
>
> Created 2026-06-25. Owner: Ronny Hansen.

## Sources merged into this roadmap

| Source doc | What it holds | Status here |
|---|---|---|
| `E:\Dev\Repos\Ronny\RetroCore\PORT-PRI.MD` | 12 legacy `Emulated.*` → NuGet port tasks (delegation catalogue) | Folded into Phases 2–4 below |
| `E:\Dev\Repos\Ronny\RetroCore\src\Apps\RetroCore.Desktop\todo-extend-avalonui.md` | UI.RetroCore feature roadmap (P0–P4) | Folded into Phases 1 & 5 |
| `E:\Dev\Repos\Ronny\RetroCore\src\Apps\RetroCore.Desktop\HANDOFF-debugger-tcp.md` | TCP DAP additive to in-process backend | Phase 5 (debugger cluster) |
| `E:\Dev\Repos\Ronny\RetroCore\DOCS\Architecture\bus-debug-window-ui-prompt.md` | Bus-debug window build brief | Phase 5 (debugger cluster) |
| `E:\Dev\Repos\Ronny\RetroCore\TODO-PRIO.md` (Avalonia section) | Avalonia host port — now **realized** as `UI.RetroCore` | Done; see that file |

The **Avalonia host is `RetroCore.Desktop`** (the empty
`Cli.Hosts.Avalonia` scaffold was removed 2026-06-25). All host work below
lands there.

## Shared engineering rules (apply to every milestone)

Carried over verbatim from `PORT-PRI.MD` §"Rules every task shares":

1. **Port — don't reinvent.** If you're writing an algorithm that isn't in the
   legacy source, STOP and ask.
2. **Surface missing ecosystem pieces** in the task's Ambiguities and WAIT —
   never silently route around them.
3. **No LINQ, no `foreach`, no `async`/`await`** in emulation/host code; indexed
   `for`; `RetroCore.Common.Logger`; named delegates (no
   `Action`/`Func`/`EventArgs`); zero-alloc hot paths.
4. **One public type per file**; `dotnet format` clean before every commit.
5. **Tests are real** — no `Assert.Pass()` filler. ALWAYS run them; never assume.
6. **Commits never mention Claude / AI / Generated-with.**

---

## Phase 1 — Host UX completeness (UI.RetroCore)

The app already boots machines, mounts media, persists layered config, and has
gallery / storage / cartridge / ROM / audio / joystick windows + virtual
keyboard + Power Off + About. Remaining Phase-1 work:

### ▶ Milestone 1 (NEXT, in progress) — Generic per-machine Config window

**Goal:** one generic window that discovers each machine's configurable knobs,
renders a UI for them, saves to the per-machine `config.json` in
`%Documents%\RetroCore\Machines\<folder>\config.json`, and applies by
**Save & Reboot**. A machine grows its config UI purely by adding declarations —
**no UI code changes per machine**.

**Decisions locked (2026-06-25):**
- **Schema source = extend the existing `[MachineOption]` attribute** (Option A).
- **Apply model = Save & Reboot** the machine; saved options auto-apply on every
  future launch (same pattern storage/cartridge restore already use).

**What already exists (reuse, do not rebuild):**
- `[MachineOption]` attribute — `Name`, `Description`, `Default`,
  `Values` (pipe-list), `Repeatable`. Class-level, multiple-per-class.
  `...Abstractions\src\Machines\MachineOptionAttribute.cs`.
- Generic reflection over it: `MachineCommandModule.RenderMachineOptions()`
  (`Cli.BuiltInCommands\src\Modules\MachineCommandModule.cs:129`) — already
  enumerates options for `machine.info`. The new parser/UI mirrors this path.
- Apply path: `IConfigurableMachine.ConfigureFromArgs(string[])`
  (`Machines.Base\src\IConfigurableMachine.cs:20`), 11 implementers.
- Persistence: `RetroCoreConfigService` + `MachineConfig` (with
  `[JsonExtensionData] Extra`) — `UI.RetroCore\Hosting\Config\`.
- Slug: `RetroCorePaths.GetMachineFolderName(Type)`.
- Window pattern: code-behind window, ctor takes live state, callback → host
  persists (see `RomConfigWindow.cs` — closest sibling; it also reboots on save).

**Known gaps this milestone resolves:**
1. **Thin coverage** — only 3/11 machines declare `[MachineOption]` (Sun4m,
   AtariST, AtariMegaST). The other 8 (AppleII, CommodoreLCD, CoCo3, CPM80,
   CpmZ80, PC/XT, Sun3, Tiki100, ZXSpectrum) parse args ad-hoc with no
   declaration. Until backfilled, their config tab shows "no declared options."
2. **Two arg conventions** — `[MachineOption]` documents `name=value`; most
   `ConfigureFromArgs` parsers expect `--name=value` (verified: AtariST declares
   option `rom` but parses `--rom=value`). A new shared **`MachineOptionParser`**
   helper (already foreshadowed in the attribute's own XML-doc) bridges
   declared `name` → the exact token each parser accepts and validates against
   `Values`. This kills the split for good.
3. **No reset flag** — add `RequiresReset` (default `true`) to `[MachineOption]`
   for the future live-knob door; v1 always reboots.

**Work items:**
- [x] Extend `MachineOptionAttribute`: added `Kind` (Auto|Enum|Text|Int|Bool|File),
      `Min`/`Max`, `RequiresReset = true`. Backward compatible. New
      `MachineOptionKind` enum. Commit `d8ce2bf60`.
- [x] `MachineOptionParser` helper — placed in **Abstractions** (next to the
      attribute, so the CLI, UI, and machines all reuse it with zero new deps,
      rather than Machines.Base): reflects options → resolved
      `MachineOptionDescriptor`s, validates a `name→value` map (enum membership,
      int parse + range), emits canonical `--name=value` tokens. **20 NUnit tests
      pass.** Commit `d8ce2bf60`.
- [x] Extend `MachineConfig` DTO: added `Dictionary<string,string>? Options`
      (repeatable → newline-joined via `MachineOptionParser.RepeatableSeparator`);
      `RetroCoreConfigService.Get/SetMachineOptions`. Commit `70d8ee08c`.
- [x] `MachineConfigWindow` (code-behind, matches `RomConfigWindow` style):
      reflects options, renders dropdown / textbox / checkbox / numeric /
      file+Browse / multi-line-repeatable; pre-fills saved else default;
      validates on save; Save & Reboot. Commit `70d8ee08c`.
- [x] Host wiring: **Machine → Configure…** menu item + ⚙ toolbar button gated by
      new `HasConfigurableOptions` VM flag (machine implements
      `IConfigurableMachine` AND declares ≥1 `[MachineOption]`); save persists +
      reboots via the full-reconstruct path; both boot paths call
      `ApplyMachineOptions` → `RetroCoreHost.ConfigureCurrentMachine` (applies the
      validated token array straight to `ConfigureFromArgs`, no whitespace
      re-split). **Full solution build green (0/0).** Commit `70d8ee08c`.
- [x] Backfill `[MachineOption]` onto the machines with **behavioral** knobs:
      CommodoreLCD `app` (`8f…`), ZX Spectrum `joystick` (inherited by 128/Plus),
      Sun-3 `display`, PC/XT `video`+`hdd-bios` (defaults verified from field
      initializers, not assumed). AtariST/AtariMegaST already declared theirs.
      **Conclusion:** the remaining `IConfigurableMachine`s (AppleII, CoCo3, CPM80,
      CpmZ80) parse **only file-path / one-shot-action** switches (`--rom`/`--disk`/
      `--tape`/`--dir`/`--install-cpm`) — those stay with the Storage / ROM /
      Cartridge windows by design, so there is nothing to declare for them. The
      behavioral-option backfill is therefore **complete**.
- [ ] Wire Sun4m's doc-only options to a real `ConfigureFromArgs` (currently
      declared but not applied — see `Sun4mMachine.cs:98`).
- [ ] DTO round-trip + VM-flag-gating tests — **BLOCKED**: the
      `UI.RetroCore.Tests` project does not build (orphaned `DropClassifierTests.cs`
      references the uncommitted-deleted `Hosting/Drop/*.cs`). Add once that
      external breakage is resolved.

### ▶ BBC Micro family — unique catalogue machines (DONE; hardware follow-up delegated)

- [x] Split the BBC Micro into **5 unique `[Machine]` entries** (`bbcmicro` = Model B
      base, `bbcmicroa`, `bbcmicrobplus64`, `bbcmicrobplus128`, `bbcmaster128`) using
      the unsealed-base + sealed-subclass pattern. Model A/B fully wired; B+/Master
      construct best-effort (WIP-tagged) so they appear in the catalogue and boot a
      working BBC. 136 package tests green, full solution green. Commit `f0449c768`.
- [ ] **Delegated to the BBC LLM:** implement the WIP variants' real hardware
      (B+ shadow/sideways-RAM paging, Master 65C02 + ACCCON + CMOS/RTC + MOS 3.20
      ROM set). Self-contained prompt: `DOCS\Architecture\bbc-variants-handoff-prompt.md`.

### ▶ Monolithic machine-family splits (audit + split into unique catalogue machines)

An audit (2026-06-25) of every `Machines.*` package found only two still hid
several hardware variants behind one `[Machine]` + a constructor configId
(everything else is already split — ZX/CoCo/AppleII/Dragon/AtariST — or is
single-variant / a generic CPU test rig).

- [x] **MacClassic → 4 unique machines** (`macclassic` = Plus base, `mac128`,
      `mac512`, `macse`). The Plus boots to Finder, so the split is live. 39 tests
      green. Commit (see git log "MacClassic: split the compact-Mac family…").
- [ ] **Sun4m → 6 machines — DEFERRED until it boots.** Code was written + built
      green (base = SS5, subclasses SS4/SS10/SS20/LX/Classic via a protected
      auto-resolving ctor) but **reverted**: the whole sun4m family is WIP and does
      **not boot yet**, so adding 5 more non-booting catalogue cards is premature.
      Re-do the split (mechanical — configIds ss5/ss4/ss10/ss20/lx/classic already
      parse) once Sun4m reaches a boot anchor. Kept as the single `sun4m` WIP entry
      meanwhile.

### Other Phase-1 items (from `todo-extend-avalonui.md`)
- [ ] `[CommandMenu]` attribute — auto-populate menus from active command modules
      (now lives in `UI.RetroCore`, was the removed `Cli.Hosts.Avalonia` TODO).
- [ ] `FeaturesConfig` section + `IsXxxEnabled` flags — **deferred** (gates a
      not-yet-ported analysis engine; no consumer yet).

---

## Phase 2 — High-severity legacy ports (user-visible gaps)

**RE-AUDITED 2026-06-25 — `PORT-PRI.MD` §1–2 are badly stale; Phase 2 is almost
entirely already done.** See the STATUS banners added to those two tasks in
`PORT-PRI.MD`.

- [x] **Task 1 — Joystick input — DONE.** Full stack exists: `JoystickKey`,
      `Sdl2JoystickManager` + `Sdl2JoystickTranslation`, the `MachineBase` joystick
      API, hosting dispatch, the Avalonia `XInputGamepadPoller`/`JoystickWindow` +
      per-machine persistence, and **9 machines wired** (C64/BBC/ZX/C128/AtariST/
      CoCo3/AppleII/Dragon32-64). Delivered via `MachineBase` events, not a separate
      `IJoystickMachine` interface.
- [x] **Task 2 — Connection/Network — DONE (Ethernet) / superseded (rest).** The
      character-device + TCP + modem core is delivered by `CharacterDeviceManager`
      (Machines.Base) + `ICharacterDeviceRegistry` (Abstractions) +
      `Transports.Tcp`/`Transports.Modem` — the legacy `ConnectionManager`/`NetworkServer`
      were NOT ported (would duplicate). The Ethernet stack is now BUILT:
      `IEthernetBackend`/`IEthernetController` + `EthernetManager` (on MachineBase) +
      `NullEthernetBackend` + `PcapEthernetBackend` (opt-in SharpPcap), configurable via
      the generic `[MachineOption]` system (net=pcap + a live adapter dropdown) and the
      `net.*` CLI commands. **Sun-3/60 boots SunOS 4.1.1 to login and can be bridged to a
      real LAN now** (`start-sun3.bat`). Remaining: `HDLCFrame` (serial framing for ND-100;
      Econet has its own ADLC path) — separate, deferred.

**Net: Phase 2 has no high-value work left.** The only buildable remnant (Ethernet/
PCAP backend) is low-value (WIP target machines) and needs user decisions first.

---

## Phase 3 — Medium-severity legacy ports

From `PORT-PRI.MD` §3–10. Dependency order: CPU-layer before machine before host.

- [ ] **Task 3** — CPU symbol registry + `CallStackTracker` wiring +
      register-layout reflection, ~900 lines.
- [ ] **Task 4** — `IMemoryHookProvider` uniform wiring audit (investigate-first).
- [ ] **Task 5** — Display chip enumeration + vsync event + multi-display
      switching, ~300 lines.
- [ ] **Task 6** — Sound chip enumeration + master volume/mute, ~150 lines.
- [ ] **Task 7** — Mouse input (`IMouseMachine` + SDL2 forwarding), ~200 lines.
      (Host-side mouse wiring already done in Sdl2 `Program.cs`; MacIIci ADB is
      the worked example — see memory `reference_mouse_interface_pattern`.)
- [ ] **Task 8** — Save-states investigation + port if viable (investigate-first).
- [ ] **Task 9** — Script metadata substitution (`%MACHINENAME%` etc.), ~120 lines.
- [ ] **Task 10** — Storage activity events + keyboard-routing unification
      (host audit). (Storage activity LEDs already generic via
      `StorageManager.BlockActivity` → `StorageActivityHub` — audit, don't dup.)

---

## Phase 4 — Low-severity legacy ports

From `PORT-PRI.MD` §11–12.

- [ ] **Task 11** — CPU assembler + rich `DisassembleDetails` +
      `GetHardwareDevices()`, ~1500 lines (placeholder/deferred).
- [ ] **Task 12** — Tracer parity spot-check (legacy `TraceExecution` vs NuGet
      `TraceInstruction`), investigate-only.

---

## Phase 5 — Debugger cluster (UI.RetroCore, P4 in the UI todo)

Blocked on settling the DAP spec; do after Phases 1–2. All three share the
`HasMmu` / `SupportsCallStack` capability-gating groundwork.

- [ ] **Bus-debug window** — two-tier observability (low-level edge events +
      high-level passive protocol sniffers) for SystemBus / IEC / SCSI / Econet.
      Brief: `DOCS\Architecture\bus-debug-window-ui-prompt.md`. Backend hooks
      already exist (`MachineBase.DebugBuses`, `SystemBus.MemoryAccessed` /
      `IMemoryStreamer` / `IOAccessed`).
- [ ] **TCP DAP transport** — additive to the in-process DAP backend; lets the
      DAP MCP tools / external clients attach. Handoff:
      `src\Apps\RetroCore.Desktop\HANDOFF-debugger-tcp.md`.
- [ ] **MMU inspector dockable** — needs a chip-enumeration accessor on
      `MachineBase`/`EmulationEngine` to find `IMmuInspectable` (it's implemented
      by a CHIP — CoCo3 GIME is the exemplar — not the machine/CPU). Verified
      2026-06-25. Ecosystem-level change; do once the solution builds clean.
- [ ] CPU trace ring + memory-stream surfaces are already exposed
      (`CpuBase.EnableTraceRingBuffer`/`GetTraceRingSnapshot`/`EnableTraceFile`;
      `SystemBus` memory/IO streams). Verified 2026-06-25 — wire UI only.

---

## Cross-cutting (no fixed phase — pick up opportunistically)

From `TODO-PRIO.md`. Not re-ordered here; that file remains the backlog of
machine-specific and subsystem deep-dives (ND SCSI/HDLC, Mac SCSI/HDD, AtariST
boot, C64 VIC/SID game regression, performance, etc.). When one becomes the
active task, link it from the relevant phase above.

- **Performance:** "AvalonUI run of machines is slow" — profile host CPU usage,
  fast read/write paths, memory-map fastpath. Affects every machine; promote to
  a phase of its own if it blocks playability.
  - **Investigation 2026-06-25 (PARKED — resume with measurement, not guesses).**
    Ruled out the obvious structural causes with evidence:
    - **CPU cores are fast** — the repo perf harness records MOS6502 ≈ **9.18M
      instr/sec** (108 ns/instr), i.e. ~20× real-time headroom for a 1 MHz machine.
    - **Host loop sound** — `EmulationEngine.RunLoop`: budget = `clockHz/fps`
      (cap 2M, rarely hit), 1 ms-resolution wall-clock pacing + audio
      back-pressure; **no per-frame allocation**.
    - **Bus fast-path sound** — `SystemBus.ReadMemory` (hottest fn): mask → a few
      null-checks → short fast-range scan → return. No alloc / LINQ / foreach;
      debug hooks (`MemoryAccessed?.Invoke`) short-circuit when no debugger.
    - Only nit found: a fading-LED `new SolidColorBrush` at the **8 Hz** status
      tick (`DeviceActivityLedBar.Paint`) — negligible; left alone.
    - **Conclusion:** no structural smoking gun. Real slowness is most likely
      (a) a **Debug build** (5–10× slower — "run perf in Release"), (b) an
      inherently **core-bound fast machine** (68K/SPARC/ND at tens of MHz, visible
      as low effective-MHz% in the status bar), or (c) a specific machine's
      per-cycle chip-`Tick` cost. **Next step needs a target:** pick one slow
      machine + confirm Release, then profile its CPU dispatch + chip ticks. An
      8-bit (C64/BBC/ZX) running slow = a real bug; a fast machine = expected
      core cost, optimize per-core.
