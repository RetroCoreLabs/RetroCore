# RetroCore.Machines.Sun2

Sun-2 family workstation emulator (MC68010 @ 10 MHz, 24-bit virtual addressing via Sun-2 MMU, 4 MB RAM ceiling, bwtwo monochrome console, Z8530 SCC keyboard/mouse/serial, Sun-2 Multibus SCSI board with SCSI disk and QIC tape, 3C400 Ethernet, MM58167B RTC). Variants: Sun-2/50 (VMEbus desktop) and Sun-2/120 (Multibus deskside). Built on the canonical SystemBus + MachineBuilder.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Machines.Sun2.html) for the full surface area exposed by this NuGet package.

**Network** (telnet, ftp, the internet, the real network): [NETWORK.md](../NETWORK.md).

## Variant status

| Variant | Bus | Status | Notes |
|---|---|---|---|
| **Sun-2/120** | Multibus | **Boots** | POST completes, PROM monitor reached, bwtwo painted, keyboard found. |
| Sun-2/50 | VMEbus | Does not boot | Deprioritised. Stalls early in POST. |

### Where the boot PROM comes from

**No PROM bytes are in the package or the repository.** The user puts PROM files they own in
`<data folder>/Machines/Sun2/ROMs`, and each model finds its own through one required ROM slot,
`prom`. A file found by name must have the size and MD5 below.

- **A real launch** (SDL host, Avalonia UI, CLI) calls the discovery constructor
  `new Sun2Machine()` (the Sun-2/120) or `new Sun2Model50Machine()`, which runs the ROM lookup.
  The data folder is resolved from `Environment.SpecialFolder.MyDocuments`, so on a
  OneDrive-redirected profile that is `…\OneDrive\Documents\RetroCore\Machines\Sun2\ROMs\`,
  **not** `…\Documents\…`, which may be a separate and quite different tree.
- With the file missing or wrong the PROM is empty, the slot is reported in the machine's ROM
  report, and the host shows which file to put where instead of a running machine.
- **Tests** get the PROM bytes from `Sun2TestFixtureFactory`, which reads the same folder through
  the ROM lookup. A test that needs a PROM that is not installed fails with a text that names
  the file and the folders searched, so a test can never silently run without one.

`Sun2StallDisasmDiagTests.ReportDiscoveryConstructorFindsPromOnDisk` (`[Explicit]`) prints the
resolved root and confirms POST runs from a PROM found on disk.

### The PROM files

Licence of all three: **not known** (Sun's copyright).

| Model | Slot | File | What it is | Size | MD5 | SHA-1 |
|---|---|---|---|---|---|---|
| Sun-2/120 (`sun2`) | `prom` | `Sun2_multi_bootrom_10f.bin` (tried first) | Multibus boot PROM, revision 1.0F | 65,536 | `04b2f4a8ca50b7eb470cade5f8febf78` | `99f8b491ad124c0f626ff0b28966488a5e7c7269` |
| Sun-2/120 (`sun2`) | `prom` | `Sun2_multi_bootrom_R.bin` (used when the 1.0F file is not there) | Multibus boot PROM, revision R | 32,768 | `ff07ea27859ea275e0789edc1cfa057f` | `4d6bcf09ddc9cc8f5823847b8ea88f98fe4a642e` |
| Sun-2/50 (`sun2-50`) | `prom` | `Sun2_vme_bootrom.bin` | VMEbus boot PROM, revision Q | 32,768 | `7c3c88f21e215bb41c88abd8b70e2d9e` | `5d9cfb14f96d609c5d5fbca3e4dc7c8d7b8f6aa0` |

The ID PROM (machine type, Ethernet address, serial number) is not a file: `Sun2IdpromChip` builds
its 32 bytes in code.

### Sun-2/120 — working

Boots as of 2026-09-02. POST runs to completion, the PROM leaves boot state, takes AM9513
timer interrupts, probes and finds the keyboard, paints the bwtwo framebuffer, and settles in
the monitor's console-input idle loop at `0xEF5370`.

Locked in by `Sun2_120BootTests.Sun2_120_Boot_ReachesPromMonitor`, which asserts on behaviour —
boot state cleared, timer interrupts arriving, the tick cell advancing, framebuffer non-empty —
rather than on a program-counter range, and was verified to go red when the fix is removed. It
also draws through the Avalonia host (`AvaloniaHostMachineBootTests.Sun2_DrawsThroughTheAvaloniaHost`).

Note POST needs roughly **21 million instructions**, most of it a genuine memory test over
4 MB. Anything driving this machine must budget for that, or a perfectly healthy Sun-2 will
look hung.

Both PROM files start. Revision R needs the machine to answer without a bus error where no main memory is fitted,
since it sizes the memory by writing and reading up to 7 MB.

The 3Com 3C400 Ethernet board (`ec0`) is fitted; the option `ethernet` = `none` takes it out. The boot PROM loads
and starts a program over it; it was not tried with SunOS.

### Sun-2/50 — not working, deprioritised

The VMEbus variant does not boot. This is a **real fault, not a missing ROM** — the test reads
the VMEbus PROM from the ROMs folder and fails when it is absent.

Measured: 19 DIAG checkpoints, then a stall at DIAG `0x00BF` / PC `0xEF0DF4`. It never leaves
boot state, paints nothing, and reads unclaimed OBIO `0x7F021F` about 6.5 million times —
spinning on a device that is not there.

The likely cause is known: **the two variants use different OBIO device addresses.** The /120
PROM uses the low aliases (`0x2000` SCC2, `0x2800` timer, `0x3800` RTC, established by
observing what the firmware actually touches); the /50 PROM uses the `0x7F_xxxx` forms. Those
addresses are currently shared constants in `Sun2Machine`, so they can only ever be right for
one variant at a time — fixing the /50 means moving them into `Sun2MachineConfig` per-variant,
next to `PromBaseAddress` / `BwTwoBaseAddress` / `Scc1BaseAddress`, which already are.

`Sun2_50_Boot_ReachesPromMonitor` covers this. It is marked `[Explicit]` — not `[Ignore]` — so
ordinary runs stay green while the test remains real and still fails honestly. Run it with
`--filter Sun2_50_Boot_ReachesPromMonitor` when the /50 becomes interesting again.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Machines.Sun2
```

## Usage

```csharp
using RetroCore.Machines.Sun2;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- END nuget-template-sections -->

<!-- BEGIN docfx-pages-setup (auto-managed by src/eng/scripts/sync-package-readme-pages-setup.ps1) -->

## Publishing docs to GitHub Pages

This package ships a dormant `.github/workflows/docs.yml` that auto-publishes
the [DocFX](https://dotnet.github.io/docfx/) site to GitHub Pages on every push
to `master`. Once the package lives in its own GitHub repository, run this
one-time setup (requires `gh auth login`):

```bash
gh api -X POST /repos/RetroCoreLabs/RetroCore.Machines.Sun2/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Machines.Sun2/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Machines.Sun2/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->

## Test reports

Every long `[Explicit]` test of this package (a boot, an install, a ROM start-up) writes a Markdown report of its last run, passed or failed, to `Machines\Sun2\Reports\<test name>.md` in the RetroCore media folder, with its settings, steps, measurements, the reason it passed or failed, and links to its pictures (`Machines\Sun2\Screenshots\`), recordings and logs. See [OS-Test-Reports.md](../../../docs/OS-Test-Reports.md).
