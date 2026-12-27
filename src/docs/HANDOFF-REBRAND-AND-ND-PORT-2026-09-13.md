OWNER: this repo's LLM (next session), Ronny decides when the real run happens
STATUS: open — everything is planned and dry-run; nothing has been written into the new repo yet

# Handoff: RetroCore rebrand (into a new repo) and the ND-100 port behind it

Written 2026-09-13 at the end of the planning sessions of 2026-09-09. Read this first, then the
two plans it points at. Paths inside this file are repo-relative; the tooling lives OUTSIDE this
repository, in the RetroCoreLabs workspace folder that also holds the RetroIO migration
(`Migration\tools\retrocore\`, beside `Migration\tools\rename.py`).

## Where things stand

| Piece | State |
|---|---|
| `docs` plan for the rebrand | `src\docs\RETROCORE-REBRAND-AND-LAYOUT-PLAN.md` — decisions recorded, surface measured, dry run clean |
| `docs` plan for the ND-100 port | `src\docs\ND-LEGACY-TO-NUGET-PORT-PLAN.md` — blocked behind the rebrand; wave A / wave B split; manifest written on the new names |
| the map generator | workspace `Migration\tools\retrocore\gen-retrocore-map.py` -> `retrocore-rename-map.json` (231 rows), `RetroCore name map.md` (review table), `gen-report.txt` |
| the move tool | workspace `Migration\tools\retrocore\rename.py` — a COPY of the RetroIO tool with the `retrocore` family; the four `patch-*.py` files beside it are the record of every change against the RetroIO original (which is untouched) |
| last dry run | 2026-09-09, seven iterations: **4 849 files, 0 errors, 2 warnings, 0 `RetroCoreLabs` anywhere in the output**, 81 prose lines still saying `Nuget/...` (text only). Report + diff in `Migration\tools\retrocore\out\` |
| the new repo folder | exists, EMPTY. Nothing written yet. |
| this repo | untouched by the tool; the only files added here are the three docs in `src\docs\` |
| ND wave-A copy manifest | workspace `Migration\tools\retrocore\nd-port\manifest.json` — the copy script `port.py` is NOT written yet |

## Decisions already made (Ronny, 2026-09-09) — do not reopen

1. Rebrand goes into the **new repo** (the empty `RetroCore` folder in the workspace), not in place. This repo becomes the legacy repo; its `Nuget\` stays as a **frozen** copy so the legacy `Emulated.*` tree (5 csproj/sln lines, 37 references, 3 test-data links) keeps building unchanged. Nothing in this repo changes on rename day.
2. Layout **L2b**: `src\Core`, `src\CPU`, `src\Chips`, `src\Buses`, `src\Devices`, `src\Machines\<Maker>`, `src\Debugger`, `src\Hosting`, `apps\`, `tools\`, `tests\`, `eng\` (was `_shared\` + `_template\` + `scripts\`), `docs\` (was `docs`), `cfg\ nvram\ snap\`. Maker table as generated (Commodore, NorskData, Sun, Apple, Acorn, Atari, Tandy, DragonData, Sinclair, IbmPc, Dec, Tiki, Generic).
3. Names: `RetroCore.X` -> `RetroCore.X`; `RetroCore.Cli.X` -> `RetroCore.Cli.X`; `UI.RetroCore` -> `RetroCore.Desktop` (exe `RetroCore`); `UI.RetroCore.Wasm` -> `RetroCore.Web`; `SDL2Wrapper` -> `RetroCore.Sdl2` (C# namespace `SDL2` kept); Tools keep their project names, RootNamespace `RetroCore.Tools.X`, lowercase exe names kept.
4. `_shared\` -> `eng\` in the same commit. TFM stays net9.0 for the rename (net10 is a separate decision).
5. Scratch files at the `Nuget\` root (19 tracked `_*.txt/.bmp/.png/.wav`, `monitor.log`, `.cursor\`) are left behind.
6. ND port: COPY not move; ND-100 first; `RetroCore.Buses.NDBus` is the home for the bus cards; wave A now (CPU + cards that do not touch ND-500/5000 + the machine without its attach partials), wave B later (the 500/5000 interfaces — another session is editing them).

## Options for moving forward (the ones Ronny asked to remember)

**A. The real rebrand run** — when Ronny names the commit. In a window where nobody edits `Nuget\`:

```
python Migration\tools\retrocore\gen-retrocore-map.py          (regenerate from the tree as it is)
python Migration\tools\retrocore\rename.py --family retrocore --dry-run   (must be 0 errors again)
python Migration\tools\retrocore\rename.py --init-repos                    (skeleton in the empty repo)
python Migration\tools\retrocore\rename.py --family retrocore              (the write; ~4 min)
```
then in the new repo: `dotnet build RetroCore.slnx -nodeReuse:false` (0 warnings expected — the tree is TreatWarningsAsErrors), `eng\scripts\run-all-tests.ps1`, compare `test-results.csv` with the baseline (section "Baseline" below — NOT measured yet), `machine.list` in retrocore-cli and the Desktop gallery must show the same machine count as before (this is what proves the three reflection-filter literal rules), commit "Import Nuget from RetroCore @ <sha>". Then the hand items listed in the rebrand plan ("Still by hand after the real run"), then the skills/CLAUDE.md/memory path text outside the repo (20 skill files name `Nuget\RetroCoreLabs...`).

**B. Baseline first (recommended before A)** — `src\eng\scripts\run-all-tests.ps1` on this repo at the chosen commit, numbers written into `src\docs\rebrand-baseline-tests.md` (pass/fail/skip per project, wall time). Without it a red test after the move cannot be blamed on the move. Takes a while (Sun-3 alone ~12 min).

**C. ND port wave A** — only after A is committed. Write `port.py` next to the manifest (spec in the ND plan, section 4: copy, verify byte-for-byte minus the namespace/using lines, scan for leftovers, scaffold, build-and-count), dry-run into the scratch folder, then the seams (CPU shell, `Nd100Mmu : IAddressTranslator`, `MachineBuilder` bus, `NDBusDeviceBase` re-base, the machine class, hosts). Gate: SINTRAN `@` prompt in both hosts.

**D. Repo split / GitHub** — after A: the new repo gets its `origin` under `github.com/RetroCoreLabs/RetroCore`; this repo is renamed `RetroCore-legacy` on Azure DevOps (RCL `PLAN.md` item 3). Not before A is green.

**E. net10** — separate decision, separate commit, after A. The tool keeps every `TargetFramework` as it is on purpose (netstandard2.0 generators, `net9.0;net9.0-browser` in Transports.Tcp).

## Traps found while dry-running (so nobody re-finds them)

- `dotnet format` does NOT do the rename: 3 022 of 3 146 files already carry the "RetroCore Labs" header; the old name is in the `namespace`/`using` lines.
- Three string literals are reflection filters (`Cli.Hosts\...\MachineAttachmentInfo.cs`, `Cli.BuiltInCommands\...\ChipBrowserCommandModule.cs`, `...\MachineCommandModule.cs`). Missing them empties `machine.list` silently. They are literal rules in the map; the `machine.list` count check exists for this.
- Package-root files (README, TODO, docfx, .github, perf, docs) sit BESIDE `src\`; the RetroIO tool copied only project folders. Fixed (`copy_package_root_extras`).
- Import only what git tracks (`only_git_tracked`): another session's `publish\` output vanished mid-run and crashed the diff writer; 1 844 untracked files are skipped now.
- The RetroIO CS0118 alias rule must stay OFF for this family: the rename keeps every namespace shape, and the rule was inserting a wrong alias into CPU.Base.
- `perf\perf-history.jsonl` keys carry the package id; they are rewritten (text rule) so the processor-local medians survive.
- Two csproj pack a `..\README.md` that does not exist in the source (`Machines.Accp`, `Machines.PCXT`) — pre-existing; write the READMEs.
- Two test projects cannot move (they `ProjectReference` the legacy `Emulated.HW`): `CPU.Microcode.ND5000UC\tests`, `CPU.Microcode.ND500UC\tests`. They are `leave` rows and come over with ND wave B.

## Baseline (to be measured in option B)

| Suite | pass | fail | skip | wall | commit |
|---|---:|---:|---:|---|---|
| (every `*.Tests.csproj` under `Nuget\`, via `run-all-tests.ps1`) | | | | | |
