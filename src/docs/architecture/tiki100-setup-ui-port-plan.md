# Configuration logic worth taking from the TIKI-100 emulator

Analysis of `E:\Dev\Emulators\Z80\ronny-tiki100` (the extended C/SDL TIKI-100 emulator),
and a plan for the NuGet ecosystem.

Written 2026-09-02, corrected 2026-09-04. Read `src\PORT-STATUS.md` first for where the
machines actually stand.

> **Correction, 2026-09-04.** The first draft of this plan treated the TIKI-100 as a machine
> still to be ported. It is not. `Machines.Tiki100` has been a finished, booting NuGet package
> since 2026-06-18, and it already implements the storage-slot and media-directory halves of
> what this plan proposes. That should have been checked before a line of the plan was written.
> Phase 5 is now a gap-close against the real package, not a port.

> **Scope: LOGIC ONLY. No graphics, no layout, no UI shape is inherited from the TIKI-100
> emulator.** Its front end is Nuklear immediate-mode over SDL_Renderer, which has nothing
> to do with how the Avalonia UI should look or be organised. What is worth taking is the
> *behaviour underneath*: how a catalogue is modelled, how the UI is kept from touching the
> machine, and when a change is applied. Every mention of a TIKI tab or control below is
> describing where that logic lives in the C code, not proposing we copy it. The Avalonia
> UI's own structure is decided separately, on its own merits, in
> `project_retrocore_ui_theming_and_display` and the `retrocore-avalonia-ui` skill.

---

## 1. What the TIKI-100 emulator does today

The whole configuration surface is one **F12 overlay** (Nuklear immediate-mode over
SDL_Renderer) with five tabs. The Z80 is **paused while it is open**, so disks, ROMs and
serial ports can be changed without disturbing the running OS. Source:
`src\frontend\tiki100sdl\menu.c` / `menu.h`; user-facing spec: `docs\MENU.md`.

| Tab | Controls |
|---|---|
| **Machine** | CPU speed (5 discrete stops), PSG volume 0–100%, ROM radio list, *Reboot* button |
| **Floppy** | FD0/FD1 cards, catalogue-or-path source toggle, filter box, Mount/Swap/Eject |
| **Hard Disk** | HD0/HD1, path + Browse, Mount/Eject, head-mapping note |
| **Serial** | Two DART channels; Listen / Connect / Modem; per-mode fields; explicit *Apply* |
| **About** | Version, build stamp, hardware summary, upstream credits |

### The three pieces of LOGIC worth taking

None of these is a visual idea; all three are behaviour that would matter in any front end,
including a headless or web one.

**a) The UI never touches the machine — it queues intent.** The host drains one action per
frame through a poll API (`menuWantsMountFloppy(&drive, path, max)`,
`menuWantsSpeedChange(&idx)`, `menuWantsROMChange(path, max)` …) and pushes state back with
setters (`menuSetFloppyMounted`, `menuSetCPUSpeed`, …). See `tiki100sdl.c:197-270`
(`handleMenuActions`). The UI includes no emulator headers at all. That decoupling is why
the same configuration layer serves the SDL build and the WASM build unchanged — and it is
the property worth preserving whatever our UI looks like.

**b) Media is a catalogue, not a filename.** `disks\disks.json` and `rom\roms.json` give
each image a **label**, a size and a tag; `roms.json` marks one `"default": true`. This is
a *data model* decision, independent of presentation: the emulator knows a set of known
images with human names, so any front end can offer "Pac-Man" instead of a path. We have no
such model at all — only a file picker.

**c) Applying a change is an explicit, modelled step.** A ROM choice stays *pending* until
a reboot; serial edits until *Apply*. The useful part is that "this setting needs a
restart" is state the configuration layer tracks, not a convention buried in a dialog.

### What it does NOT have

**No persistence.** Nothing is saved. Every setting is session-only, established by CLI
flags (`-sera`, `-serb`, …) or the F12 menu, and lost on exit. The NuGet stack is already
ahead here.

---

## 2. What the NuGet stack already has

This is the important half of the analysis: **most of the architecture the question asks
for is already built.** The work is filling gaps, not designing a system.

### Machine-specific config — solved, and generically

`[MachineOption]` (`Abstractions\src\Machines\MachineOptionAttribute.cs`) declares a knob
on a machine class: `Name`, `Description`, `Default`, `Values` (pipe-separated),
`DynamicValues`, `Repeatable`, `Min`/`Max`, `RequiresReset`, and a `Kind`
(`Enum` / `Text` / `Int` / `Bool` / `File` / `Auto`).

`MachineConfigWindow` (`UI.RetroCore\MachineConfigWindow.cs`) reflects those declarations
and renders one control per option — dropdown, checkbox, numeric stepper, path + Browse,
or multi-line list — validates through `MachineOptionParser.BuildArgs`, persists to the
per-machine `config.json`, and reboots. Its own summary says it best: *"a machine grows
its config UI purely by adding `[MachineOption]` declarations."*

**This is exactly the "generic window, machine-specific content" the question asks for,
and it already works.** The Ethernet options went in this way.

### Shared config — solved for storage

`StorageSlotRegistry` (`Machines.Base\src\StorageSlotRegistry.cs`) +
`StorageSlotDescriptor` (`Abstractions\src\Storage\`) give every machine the same shape:
slots with `SlotId`, `MediaCategory`, `MaxUnits`, `UnitLabels`, `FileExtensions`,
`SupportsFolderMount`, and `Mount` / `MountFile` / `Unmount` / `IsMounted` /
`GetMountInfo` plus a `StorageChanged` event. `StorageWindow` renders that generically for
any machine — one row per drive, native file picker filtered to the slot's extensions.

So **floppy and hard-disk mounting is already machine-independent**, which is the first
thing the question asks to make reusable.

### Also present

- `AudioWindow` — per-chip volume sliders and a mixer (Tiki has one global PSG volume).
- `[MachineRom]` — declares ROM slot, filenames, MD5s, sizes, required-ness.
- `[MediaDirectory]` — per-machine media folders (`ROMs`, `Disks`, `HardDisks`).
- Per-machine `config.json` persistence via `RetroCoreConfigService`.
- Serial transports (TCP / Hayes modem) already exist in `Transports.*`.

---

## 3. The generic / machine-specific split

The question is the right one, and the existing answer is a **three-tier** split. Stated
plainly so new machines don't have to re-litigate it:

| Tier | Lives in | Rendered by | Examples |
|---|---|---|---|
| **Universal** | engine / host | fixed UI | volume, mute, pause, window scale, theme |
| **Shared capability** | a capability interface a machine opts into | one generic window per capability | storage slots (floppy, HDD, tape), serial ports, printer, IEC devices |
| **Machine-specific** | `[MachineOption]` on the machine class | `MachineConfigWindow`, reflected | ROM version, RAM size, bus variant, keyboard layout |

The rule: **if two machines could ever want it, it is a capability, not a `[MachineOption]`.**
A machine declares *that* it has floppies (`RegisterSlot`) and the shared window does the
rest; it declares *which ROM* through `[MachineOption]` because only it knows the choices.

**CPU speed is the interesting edge case.** Every machine has a clock, so the *control* is
universal — but the stops are machine-specific (TIKI: 2/4/8/16 MHz + unthrottled; a Mac
Plus would want 8 MHz native). Model it as a **universal control over a machine-supplied
range**: a `[MachineOption]`-style declaration of native Hz plus allowed multipliers, with
one shared slider. Do *not* let each machine draw its own speed UI.

---

## 4. Gaps — what TIKI has that the NuGet stack does not

Verified by reading the code, not assumed:

1. **No media catalogue.** `StorageWindow` offers only a native file picker. There is no
   labelled, filterable list of known images — no equivalent of `disks.json`. This is the
   single biggest usability gap, and it is fully generic work: every machine benefits.
   (`nd100x` has a `floppydb` catalogue in C; the NuGet side has nothing.)
2. **No CPU speed control.** Speed appears only as a *readout* in the status bar
   (`MainWindow.axaml.cs:1159`). Nothing changes it at runtime. Confirmed 2026-09-04: **not
   one machine in the ecosystem declares a speed option**, and machines hard-code their
   clock as a constant — `Tiki100Machine.CpuSpeedHz` is a `private const uint` of 4 MHz.
3. **No ROM-version picker.** `[MachineRom]` declares files and sizes, but nothing surfaces
   "which ROM revision do you want?" as a choice with labels and a marked default —
   TIKI's `roms.json` does exactly that. The live example is the NuGet TIKI-100 itself: it
   has four KONTIKI revisions in a `RomVariant` enum, reachable only through a hand-parsed
   `--rom=` string in `ConfigureFromArgs`, so `MachineConfigWindow` cannot render the choice.
4. **Config is spread over five windows.** `MachineConfigWindow`, `StorageWindow`,
   `AudioWindow`, the Settings tab (the `PreferencesWindow` until 2026-12-03), `IecDevicesWindow`. Whether that is a problem, and
   what to do about it, is an Avalonia design question — noted, not prescribed.
5. **No explicit pending/apply.** TIKI marks a ROM change pending until Reboot. Ours
   reboots on save, which is fine, but there is no "these two changes need a restart"
   signal short of that.

---

## 5. Plan

Ordered so each phase is useful alone and nothing is a prerequisite for the machines that
already boot. **Nothing here requires touching a working machine.**

> **All three features below share one shape, and it is the shape the stack already uses:
> a reusable mechanism, with per-machine data.** The catalogue, the speed control and the
> ROM picker are each written once, generically, and each machine supplies only its own
> content — its disk list, its clock and multipliers, its ROM revisions. No machine gets
> its own catalogue code, its own speed slider, or its own ROM dialog. That is the same
> bargain `StorageSlotRegistry` and `[MachineOption]` already strike, so these three slot
> in beside them rather than introducing a new pattern.

### Phase 1 — Media catalogue (reusable mechanism, per-machine catalogue)

Add a catalogue alongside the file picker. The loader, filter and selection logic are
written once; each machine ships its own `catalog.json`.

- `MediaCatalogEntry` — `File`, `Label`, `SizeBytes`, `Tags[]`, optional `Md5`.
- `IMediaCatalog` / `MediaCatalogService` — loads `catalog.json` from each
  `[MediaDirectory]` folder, and synthesises entries for loose files found there so a
  folder with no catalogue still lists its contents.
- The **filtering and selection logic** lives in the service, not the window: given a
  filter string it returns the matching entries. How that is presented — list, tree,
  search box, something else — is an Avalonia decision made on its own terms.
- `StorageWindow` gains a way to mount from the catalogue as well as from a path.
- Tests: catalogue parses; filtering narrows correctly and is case-insensitive; a folder
  with no `catalog.json` still lists loose images; mounting from a catalogue entry reaches
  `StorageSlotRegistry.MountFile`. All of that is testable headlessly, with no UI.

Ship a `catalog.json` for TIKI-100 and Sun-3 first — one has many disks, one many ROMs.

### Phase 2 — CPU speed (reusable control, per-machine range)

One speed control, written once. Each machine supplies its native clock and the
multipliers that make sense for it — nothing else is machine-specific.

- Declare native clock + allowed multipliers per machine (extend `[Machine]` or add
  `[MachineSpeed]`; prefer extending, per `feedback_extend_machine_attribute`).
- One shared speed control, wherever the Avalonia UI decides to put it. The multiplier set
  is ours to choose; TIKI's `0.5x / 1x / 2x / 4x / full` is offered only as evidence that a
  small set of discrete stops works better in practice than a free slider.
- The engine already paces on `ClockSpeed`; `ClockSpeed = 0` already means unthrottled
  (see `reference_clockspeed_zero_realtime_paced`), so "full" needs no new mechanism.
- Test: setting each stop changes measured instructions/second in the expected direction.

### Phase 3 — ROM version picker (reusable picker, per-machine ROM list)

No new UI at all: the machine declares its ROM revisions and the existing generic window
renders the choice.

- Extend `[MachineRom]` with per-file `Labels[]` and a `DefaultIndex`, so a machine can
  offer "TIKI-ROM V1.30 / V1.35 / V2.03 W (default)" the way `roms.json` does.
- Surface it as a normal `[MachineOption]` of `Kind = Enum` fed by `DynamicValues`, so it
  renders in the existing `MachineConfigWindow` with **no new UI code**.
- `RequiresReset = true` already gives the pending/reboot behaviour TIKI has.

### Phase 4 — Where the config surface lives (an Avalonia decision, not a port)

Config is currently spread over `MachineConfigWindow`, `StorageWindow`, `AudioWindow`,
the Settings tab (the `PreferencesWindow` until 2026-12-03) and `IecDevicesWindow`. Whether that becomes one window, stays five, or
turns into a docked panel is a **UI design question for the Avalonia front end**, to be
settled against `project_retrocore_ui_theming_and_display` and the existing dock/MVVM
foundation — not inherited from a C emulator's overlay.

Listed here only so the phase is not forgotten. Nothing in Phases 1–3 depends on it, and
none of it should be decided by what TIKI happens to do.

### Phase 5 — Close the gaps in the NuGet TIKI-100 that already exists

**There is no machine to port.** `src\Machines\Tiki\RetroCore.Machines.Tiki100` is
`phase: done`, `boots: yes`, on master and past the regression gate since 2026-06-18.
Verified on disk 2026-09-04:

- `src\Tiki100Machine.cs` (926 lines) — Z80 on the canonical SystemBus + MachineBuilder,
  `InstallOverlay` / `SetOverlayEnabled` ROM banking, WD1797 floppies, WD1010 hard disk,
  AY-3-8910, Z80 CTC / SIO / PIO, Centronics printer. Eight test files, including
  `Tiki100BootMilestoneTests`, `Tiki100StorageSlotTests` and `Tiki100RomSlotTests`.
- It **already implements Phase 1's storage half**: `RegisterStorageSlots()` declares a
  two-unit `floppy` slot and a two-unit `hdd` slot with real mount/unmount handlers, plus
  five `[MediaDirectory]` entries (Disks, HardDisks, Programs, SaveStates, Screenshots).
- It **already declares its ROM slot**: `[MachineRom("system", Required = false, Files = …,
  Sizes = new[] { 0x2000 })]`, and a `RomVariant` enum of the four KONTIKI revisions
  (V130 / V135 / V203w / WithHD).
- Serial is done: both SIO channels surface as `serial0` / `serial1` consoles
  (`Tiki100ConsoleHostTests`). Its TODO's one open item is Stage 2b — Hayes transport plus a
  shared `console.attach` CLI module — which has nothing to do with configuration.

So this is a small gap-close, and the TIKI-100 is the **natural first consumer of Phases 2
and 3** — it is the one machine that visibly needs both:

- **ROM picker (Phase 3).** The four ROM revisions are reachable only through a hand-rolled
  `--rom=v130|v135|v203w|withhd` string parsed in `ConfigureFromArgs`. It is not a
  `[MachineOption]`, so `MachineConfigWindow` cannot render it and no UI can offer the choice.
  Turning that flag into a declared enum option is exactly what Phase 3 is for.
- **Speed (Phase 2).** `CpuSpeedHz` is a `private const uint` of 4 MHz. Nothing can change it.

Scope note for Phases 2 and 3: **no machine in the ecosystem has a speed option today**, and
only eight declare any `[MachineOption]` at all — AtariST, BBCMicro, CommodoreLCD, PC/XT,
Sun3, Sun4m, TDV2215, ZXSpectrum. Tiki100 is not among them.

---

## 6. Notes and open questions

- **Nothing visual is inherited.** Not Nuklear, not the overlay, not the tab set, not the
  F12 key, not the card layout. The Avalonia UI is designed on its own terms. What comes
  across is the catalogue data model, the UI-queues-intent decoupling, and the
  pending-versus-applied distinction — all of which are testable headlessly and would hold
  in any front end.
- **The action-queue pattern is the one to keep** where the UI runs on a different thread
  from the emulation loop — it is why the same TIKI configuration layer serves both its SDL
  and WASM builds unchanged, and it is what would let ours serve the Avalonia UI, the SDL
  host and the CLI from one place.
- **Settled:** the catalogue is **per machine** (`Machines\<X>\Disks\catalog.json`), matching
  `[MediaDirectory]`. The loader is shared; the data is not. Where one image suits several
  machines it is listed in each — duplicated data beats a shared index that every machine
  then has to be filtered out of (Ronny, 2026-09-03).
- **Open:** whether "full speed" is a speed stop or a separate toggle. TIKI makes it a stop;
  that is simpler and is what Phase 2 assumes.
- **Not doing:** pausing the machine while a config window is open. TIKI does it; we do not
  need it (Ronny, 2026-09-03).

**Full path of this document:**
`E:\Dev\Repos\Ronny\RetroCore\src\docs\architecture\tiki100-setup-ui-port-plan.md`
