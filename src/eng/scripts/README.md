# `src/eng/scripts/` — helper scripts for the whole repository

Scripts that work on many packages at once, or that build files the tests and the machines need. The PowerShell scripts find their folders from their own place, so they can be started with `pwsh` from anywhere in the tree.

| Script | One-line purpose |
|---|---|
| [`build-sb-dsp-rom.ps1`](#build-sb-dsp-romps1) | Builds the Sound Blaster 2.0 DSP program (`sbv202.bin`) on your machine and puts it where the PC machines look for it. |
| [`riscv/build-guests.ps1`, `riscv/build-guests.sh`](#riscvbuild-guestsps1) | Build the RISC-V guest programs the tests load (riscv-tests, FreeRTOS, xv6, NuttX, OpenSBI, Linux, Debian), in WSL. |
| `c64/get-test-programs.sh`, `c64/run-test-programs.sh` | Fetch and run the C64 test program collection (bash). `c64/data-folder.sh` is read by both: it finds the RetroCore data folder. See the "C64 test programs" part of the [C64 README](../../Machines/Commodore/RetroCore.Machines.C64/README.md). |
| [`run-all-tests.ps1`](#run-all-testsps1) | Sequential per-project `dotnet test` runner with hang detection + a progress log you can tail mid-run. |
| [`aggregate-dap-test-report.ps1`](#aggregate-dap-test-reportps1) | Re-runs the DAP integration tests of five CPUs + stitches per-fixture Markdown into `src/docs/DAP_Integration_Test_Report.md`. |
| [`expand-dap-doc.ps1`](#expand-dap-docps1) | Regenerates per-CPU `DAP.md` from the shared template + per-CPU tail. |
| [`audit-readme-quality.ps1`, `sync-package-readme-template-sections.ps1`, `migrate-readmes-to-root.ps1`](#package-readme-scripts) | Check and repair the README files of the packages. |

Six of these scripts still look for the folders of an older layout of the repository, and do not find the packages where they are now. Each part below says where its script looks.

---

## `build-sb-dsp-rom.ps1`

The Sound Blaster 2.0 card (`RetroCore.Chips.Creative`, card id `sb20`) runs Creative's own DSP program, version 2.02. That program is not in the repository. The script downloads the published assembly listing and the as31 assembler at fixed commits, assembles the listing, checks the result against the known MD5 and SHA-1, and copies it to `IsaCards\ROMs\sb20\sbv202.bin` in the machines folder of the RetroCore data folder. On Windows the assembler is compiled inside WSL. Everything downloaded goes into a new folder under the system temp folder, which is deleted at the end.

```powershell
pwsh src\eng\scripts\build-sb-dsp-rom.ps1
```

`-Destination` names another file to write. `-As31` uses an as31 you already have instead of building one.

---

## `riscv/build-guests.ps1`

Builds the RISC-V guest programs from pinned sources and puts them in the RiscV media folder (default: `RetroCore\Machines\RiscV` in your Documents folder). The work is done by `build-guests.sh` inside WSL; the PowerShell script finds the media folder and passes it in.

```powershell
pwsh src\eng\scripts\riscv\build-guests.ps1                  # all sets but the two Debian ones
pwsh src\eng\scripts\riscv\build-guests.ps1 -Only linux      # one set
```

`-Only` takes `riscv-tests`, `hello`, `freertos`, `xv6`, `nuttx`, `opensbi`, `linux`, `testfloat`, `debian`, `debian-desktop` or `archtest`. `-Out` names another media folder. `-ArchtestWork` names the work folder for `archtest` (about 8 GB). The folders `riscv/arch-test` and `riscv/buildroot` hold the settings these builds read.

---

## `run-all-tests.ps1`

Sequential test runner for every `*.Tests.csproj` it finds. Each project gets its own bounded `--blame-hang-timeout`, so a single hanging test cannot hang the whole sweep. Real-time progress is written to a flat log file you can `cat` from another shell to confirm forward motion.

**Where it looks:** in a folder named `Nuget` beside `eng` (`src/Nuget`). The test projects are in `src/<area>/.../tests/` now and there is no such folder, so the script finds no project until its search folder is changed.

### Usage

```powershell
pwsh src\eng\scripts\run-all-tests.ps1                  # default: 15 min per-project budget
pwsh src\eng\scripts\run-all-tests.ps1 -HangBudgetMinutes 10
```

### Outputs

| File | Purpose | Gitignored |
|---|---|---|
| `src\eng\scripts\test-progress.log` | One `START`/`FINISH` line per project with timestamps. Tail to confirm forward motion. | ✅ |
| `src\eng\scripts\test-results.csv` | `project,status,passed,failed,skipped,duration_sec`. Final summary for triage. | ✅ |
| `src\eng\scripts\test-output\<project>.log` | Full stdout per project. Full stderr in `<project>.log.err`. | ✅ |

### Status values in `test-results.csv`

| Status | Meaning |
|---|---|
| `PASS` | All tests green (`dotnet test` exit 0 + `Passed!` line). |
| `FAIL` | One or more tests red. |
| `HANG` | The project did not return within `HangBudget + 2 min`. Outer guard killed it. |
| `BUILD` | Project failed to compile. |
| `UNKNOWN` | No tests discovered, or the output didn't match the expected end markers. |

### Hang detection — three independent layers

1. **Per-test:** `dotnet test --blame-hang-timeout <N>m` kills a single test that stalls inside the runner.
2. **Per-project outer guard:** PowerShell `Process.WaitForExit((N + 2) min)` kills the `dotnet` process if (1) ever fails to fire.
3. **Visible state:** every project writes a `START` and a `FINISH` line. If a `START` exists with no matching `FINISH`, the project is currently hung (visible immediately, no need to wait for buffered stdout).

### Project order

Small/fast suites first (Abstractions, Common, Diagnostics, Cli.*, Dap.* protocol/client), then chip packages, then CPU emulators, then Cli runtime hosts + integration, then DAP server + Machines.Base, then the heavy machine boot suites (CpmZ80 … Sun3). Failures in cheap projects surface early instead of being hidden behind Sun-3's 12-minute multi-user boot.

### Project-specific preconditions

The runner handles preconditions inline before invoking `dotnet test`:

- **Machines.Sun3** — the SunOS 4.1.1 root image gets written to during boot (superblock / lastlog / utmp / swap). The runner refreshes it from the read-only master `Machines\Sun3\Media\HardDisks\org\HD0.sun360.sunos-4-1-1.img` in the RetroCore data folder (the folder `RETROCORE_HOME` names, else `RetroCore` in your Documents folder) before the suite runs. If the master is missing, a `[pre] WARN` line is logged.

### Adding a new project to the order

The runner discovers `*.Tests.csproj` automatically — any new test project is picked up without code changes. To control its ordering relative to the existing buckets, add its short name to the appropriate `$fast` / `$chips` / `$cpu` / `$cli` / `$dap` / `$machines` array near the top of the script. The short name is the project name without the `.Tests` suffix and without a leading `RetroCoreLabs.Emulation.` or `RetroCoreLabs.Cli.`; the names in the arrays are of that older kind (`CPU.Z80`, `Machines.Sun3`). Projects not in any bucket run last in arbitrary order — the runner does not skip anything.

---

## `aggregate-dap-test-report.ps1`

Re-runs the DAP integration tests of five CPU packages (Intel 8080, Z80, MOS 6502, MC6809, MC68000), captures the per-fixture Markdown emitted by `DapTestReporter`, and stitches them into a single aggregate, `DAP_Integration_Test_Report.md` in `src/docs`.

**Where it looks:** it takes `src` as the top of the repository and then names the test projects `src/CPU/...` under it, so it does not find them where they are now. It names the output folder `DOCS`, which is `src/docs` only where file names ignore upper and lower case.

### Usage

```powershell
pwsh src\eng\scripts\aggregate-dap-test-report.ps1                # re-run tests + aggregate
pwsh src\eng\scripts\aggregate-dap-test-report.ps1 -NoTest        # aggregate from the last run's reports only
pwsh src\eng\scripts\aggregate-dap-test-report.ps1 -Open          # open the result when done
```

Used after any change to the DAP integration tests so the cross-CPU report stays current.

---

## `expand-dap-doc.ps1`

Regenerates per-CPU `DAP.md` files from `src/docs/dap-cpu-template.md` + the per-CPU tail at `src/docs/dap-cpu-tails/<CPU_FOLDER>.md`.

**Where it looks:** it takes `src` as the top of the repository and looks for the template in `src/docs` under it, so it stops with "Template not found" where it is now.

### Usage

```powershell
pwsh src\eng\scripts\expand-dap-doc.ps1                # regenerate all CPUs
pwsh src\eng\scripts\expand-dap-doc.ps1 -Cpu MC68K     # regenerate just one
```

Run after editing either the shared template or any per-CPU tail; commit the regenerated `src/CPU/RetroCore.CPU.<CPU>/DAP.md` files alongside the source change.

---

## Package README scripts

| Script | What it does |
|---|---|
| `audit-readme-quality.ps1` | Grades the `README.md` of every package against the package template (`src/eng/_template/README.md`): a heading with the package name, a description, Installation with a `dotnet add package` line, Usage with code, License. Exit 0 when every README passes. `-Filter` takes part of a package name, `-ShowAll` prints the table for clean packages too. |
| `sync-package-readme-template-sections.ps1` | Puts the Installation, Usage and License parts that are missing into every package README, between the marks `<!-- BEGIN nuget-template-sections -->` and `<!-- END nuget-template-sections -->`. A second run replaces what is between the marks. |
| `migrate-readmes-to-root.ps1` | Leaves one `README.md` and one `CHANGELOG.md` per package, in the package folder, and makes the project file pack those. |

**Where they look:** for folders named `RetroCoreLabs.*` in the folder above the scripts (`src/eng`). The packages are named `RetroCore.*` and are in `src/<area>/` now, so `audit-readme-quality.ps1` finds no package, and the other two find only the package template.
