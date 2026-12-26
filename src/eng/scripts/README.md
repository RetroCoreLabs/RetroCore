# `src/eng/scripts/` — repository-wide PowerShell helpers

Maintenance scripts that operate across many `Nuget/RetroCoreLabs.*` packages at once. Each script is self-contained (resolves the repo root from its own path) and runnable via `pwsh` from anywhere in the tree.

| Script | One-line purpose |
|---|---|
| [`run-all-tests.ps1`](#run-all-testsps1) | Sequential per-project `dotnet test` runner with hang detection + a progress log you can tail mid-run. |
| [`sync-port-status.ps1`](#sync-port-statusps1) | Reconciles `src/PORT-STATUS.md` against each `Machines.*` package's `TODO.md` ` ```status ` fence. Required after editing any machine's status. |
| [`aggregate-dap-test-report.ps1`](#aggregate-dap-test-reportps1) | Re-runs every CPU's DAP integration tests + stitches per-fixture Markdown into `DOCS/DAP_Integration_Test_Report.md`. |
| [`expand-dap-doc.ps1`](#expand-dap-docps1) | Regenerates per-CPU `DAP.md` from the shared template + per-CPU tail. |
| `c64/get-test-programs.sh`, `c64/run-test-programs.sh` | Fetch and run the C64 test program collection (bash). See the "C64 test programs" part of the [C64 README](../../Machines/Commodore/RetroCore.Machines.C64/README.md). |

---

## `run-all-tests.ps1`

Sequential test runner for every `*.Tests.csproj` under `Nuget/`. Each project gets its own bounded `--blame-hang-timeout`, so a single hanging test cannot hang the whole sweep. Real-time progress is written to a flat log file you can `cat` from another shell to confirm forward motion.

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

- **Machines.Sun3** — the SunOS 4.1.1 root image gets written to during boot (superblock / lastlog / utmp / swap). The runner refreshes it from the read-only master at `%OneDrive%\Documents\RetroCore\Machines\Sun3\Media\Disks\org\HD0.sun360.sunos-4-1-1.img` before the suite runs. If the master is missing (e.g. CI without OneDrive), a `[pre] WARN` line is logged and the affected Sun-3 tests `Assert.Ignore`.

### Adding a new project to the order

The runner discovers `*.Tests.csproj` automatically — any new test project is picked up without code changes. To control its ordering relative to the existing buckets, add its short name (without `RetroCoreLabs.{Emulation,Cli}.` prefix and `.Tests` suffix) to the appropriate `$fast` / `$chips` / `$cpu` / `$cli` / `$dap` / `$machines` array near the top of the script. Projects not in any bucket run last in arbitrary order — the runner does not skip anything.

---

## `sync-port-status.ps1`

Walks every `Nuget/RetroCore.Machines.*/TODO.md`, extracts its first ` ```status ` fenced block, and rewrites the matching block in `src/PORT-STATUS.md` under the **"## In flight"** section.

### Usage

```powershell
pwsh src\eng\scripts\sync-port-status.ps1            # check mode (default) — exit 1 on drift
pwsh src\eng\scripts\sync-port-status.ps1 -Sync      # push TODO.md fences into PORT-STATUS.md
```

### When to run

**Required after any change** under `Nuget/RetroCore.Machines.*/` — code, tests, the `TODO.md` status fence, the README, anywhere. See the project-level `CLAUDE.md` for the full rule. The TL;DR:

1. Edit the machine's `TODO.md` status fence to reflect the new state.
2. Run `pwsh src\eng\scripts\sync-port-status.ps1 -Sync` to push the change into `PORT-STATUS.md`.
3. Commit both files together.

`PORT-STATUS.md` is the master index every porting agent reads first. Letting it drift silently produces false "Done" claims for machines that don't boot.

---

## `aggregate-dap-test-report.ps1`

Re-runs every CPU package's DAP integration tests, captures the per-fixture Markdown emitted by `DapTestReporter`, and stitches them into a single aggregate at `DOCS/DAP_Integration_Test_Report.md`.

### Usage

```powershell
pwsh src\eng\scripts\aggregate-dap-test-report.ps1                # re-run tests + aggregate
pwsh src\eng\scripts\aggregate-dap-test-report.ps1 -NoTest        # aggregate from the last run's reports only
pwsh src\eng\scripts\aggregate-dap-test-report.ps1 -Open          # open the result when done
```

Used after any change to the DAP integration contract (see the `retrocore-cpu-dap-validation` skill) so the cross-CPU report stays current.

---

## `expand-dap-doc.ps1`

Regenerates per-CPU `DAP.md` files from `src/docs/dap-cpu-template.md` + the per-CPU tail at `src/docs/dap-cpu-tails/<CPU_FOLDER>.md`.

### Usage

```powershell
pwsh src\eng\scripts\expand-dap-doc.ps1                # regenerate all CPUs
pwsh src\eng\scripts\expand-dap-doc.ps1 -Cpu MC68K     # regenerate just one
```

Run after editing either the shared template or any per-CPU tail; commit the regenerated `Nuget/RetroCore.CPU.<CPU>/DAP.md` files alongside the source change.
