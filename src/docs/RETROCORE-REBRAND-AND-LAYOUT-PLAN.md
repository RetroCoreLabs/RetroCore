OWNER: this repo's LLM (Ronny decides section 8)
STATUS: open — plan only, nothing renamed yet

# Rebrand the NuGet tree: `RetroCoreLabs.*` -> `RetroCore.*`, and a new folder layout

**Next:** Ronny decides what happens to the 5 legacy files that reference `Nuget\` (section 8.5, "look at each one"). Then, in the agreed window: `rename.py --init-repos`, `rename.py --family retrocore` (the real write), `dotnet build`, `run-all-tests.ps1`, compare with the baseline, commit.

**Dry run DONE 2026-09-09** — five iterations, the last one clean:
`python Migration\tools\retrocore\rename.py --family retrocore --dry-run` (in the RetroCoreLabs workspace folder) -> 4 min,
**4 996 files, 0 errors, 2 warnings, 0 occurrences of `RetroCoreLabs` left anywhere in the output**
(2 830 namespace lines, 4 652 `using` lines, 1 054 qualified names in comments/crefs, 33 XAML
namespaces, 96 string-literal rules all hit, 3 638 text-rule hits in md/yml/ps1/bat/json/jsonl,
1 844 untracked files skipped because only what git tracks is imported). Report and full diff:
`Migration\tools\retrocore\out\retrocore-dry-run.txt` / `.diff` (12 MB) in the RetroCoreLabs workspace folder.
`showdiff.py <path-substring>` prints one file's changes.

Checked by eye in the diff: the three reflection filters (`MachineAttachmentInfo.cs` etc.), a
`docs.yml`, a `perf-history.jsonl` (`cpuPackage` keys rewritten), the `Makefile` (`Tools/` ->
`apps/`), the root `Directory.Build.props` (`eng\build` -> `eng\build`), `PORT-STATUS.md`,
a package README, and the csproj of a package, a test project, the Desktop app (AssemblyName
`RetroCore`), Sdl2 (namespace `SDL2` kept), Web and the multi-TFM Transports.Tcp (TFMs kept).
ProjectReferences come out right for the L2b depth (`..\..\..\Buses\RetroCore.Buses.SCSI\src\...`).

What the tool grew for RetroCore (all in `patch-rename-retrocore-*.py`, kept as the record):
package-root extras (README/TODO/docfx/.github/perf/docs beside `src\`), `only_git_tracked`,
map-driven csproj rules (keep Description/PackageTags/TargetFramework; RetroCore already uses CPM),
global `text_rules`, the CS0118 alias rule switched off (it was adding a WRONG alias in CPU.Base),
`as` on copy rules, a diff writer that survives a file another session deletes mid-run.

Still by hand after the real run (the tool cannot know these):
 - `eng\scripts\sync-port-status.ps1` computes `$nugetRoot = Join-Path $repoRoot 'Nuget'` and globs
   `RetroCore.Machines.*\TODO.md` — the glob text is rewritten, the root is not:
   one-line fix (`$repoRoot` is the root now) plus the `src\Machines\*\*\TODO.md` depth.
 - the 77 `docs.yml` now name repos `RetroCoreLabs/RetroCore.X` that do not exist (they named
   non-existent `RetroCoreLabs.X` repos before; nothing lost, nothing gained).
 - 2 warnings: `Machines.Accp` and `Machines.PCXT` csproj pack `..\README.md`, and neither
   package has a README.md at its root in the source — pre-existing (`dotnet pack` would fail there
   today too). Write the two READMEs.
 - ~88 prose lines in .md files still say `Nuget/RetroCore.X` where X is a package that no longer
   exists under that name (`CPU.Intel8086` history notes, wildcard mentions like `Nuget/RetroCore.CPU.*`,
   a bare `Nuget\Tools`). Text, not paths anything runs; grep `Nuget[/\\]` in the new repo and fix by hand
   or leave.
 - 2 test projects LEFT BEHIND (they `ProjectReference` the legacy `Emulated.HW`):
   `CPU.Microcode.ND5000UC\tests`, `CPU.Microcode.ND500UC\tests`. They move with ND port wave B.

**Decided 2026-09-09 (Ronny):**
1. **NEW repo** (the empty `RetroCore` folder in the RetroCoreLabs workspace folder) (RCL `PLAN.md` item 3). This repo becomes `RetroCore-legacy` on Azure. The tool writes the renamed tree into the empty folder; one import commit "Import Nuget from RetroCore @ <sha>".
2. **Layout L2b** (section 4). Maker table below.
3. **The four special names** in 3.2 accepted: `RetroCore.Desktop` (exe `RetroCore`), `RetroCore.Desktop.Tests`, `RetroCore.Web`, `RetroCore.Sdl2`.
4. **`_shared\` -> `eng\` in the same commit.** `_template\` -> `eng\_template`, `scripts\` -> `eng\scripts`.

Consequence of (1) for the legacy `Emulated.*` tree: its 5 csproj/sln (37 lines) keep pointing at
`Nuget\RetroCoreLabs.*` inside the legacy repo, which is NOT deleted — the legacy repo keeps its
old `Nuget\` as a frozen copy until the ND work that still lives there is done. Nothing in the
legacy repo changes on rename day. (Alternative, not chosen yet: PackageReferences to the local
feed `0.1.0-local.*` like the app repos — decision 8.3.)

Generated so far (all in `Migration\tools\retrocore\` of the RetroCoreLabs workspace folder, nothing touches a tracked file):
`gen-retrocore-map.py` -> `retrocore-rename-map.json` (same schema as the RetroIO map: 231 project
rows, 105 string-literal rules, 16 copy rules, 27 leave lines), `RetroCore name map.md` (the review
table), `gen-report.txt`. The ND wave-A manifest moved there too (`nd-port\manifest.json`) with the
new names and L2b paths.

Maker table for `src\Machines\<Maker>\` (the only hand-written part of the map — review):
Commodore {C64, C128, Vic20, CommodoreLCD} · NorskData {ND100, ND500, Accp, TDV2215} · Sun {Sun2,
Sun3, Sun4c, Sun4m} · Apple {AppleI, AppleII, MacClassic, MacIIci} · Acorn {BBCMicro} · Atari
{AtariST} · Tandy {Coco} · DragonData {Dragon} · Sinclair {ZXSpectrum} · IbmPc {PCAT, PC/XT}
· Dec {PDP11} · Tiki {Tiki100} · Generic {Generic6502, Generic6809, Generic68K, Generic8080,
GenericZ80, M68000, CPM80, CpmZ80, RV32I}. (The `[Machine(Family=...)]` attribute holds the CPU
family — 6502, MC68K, Z80 — not the maker, so it could not be used as-is.)

Written 2026-09-09 from measurements on this repository at `5096cd98c`. This plan
comes BEFORE the ND-100 port (`ND-LEGACY-TO-NUGET-PORT-PLAN.md`): Ronny, 2026-09-09 — "before we
copy ANY code into the Nuget folders we need to plan the complete rebranding".

The standard is `NAMING.md` at the root of the RetroCoreLabs workspace folder (canonical copy in the private `repo-standards` repository). Package id = root namespace = folder name, root `RetroCore.`,
no `Emulation` segment, layer second, thing third. Company text `RetroCoreLabs`. Org
`github.com/RetroCoreLabs`. Pages `retrocorelabs.github.io/<repo>/`.

**The whole job is done by ONE tool from ONE map, never by hand.** The tool already exists:
`Migration\tools\rename.py` in the RetroCoreLabs workspace folder did exactly this for RetroIO on 2026-09-04 (85 projects,
1 228 files moved, byte-preserving, dry-run diff, `--check`, `--selftest`; git read the result as
renames, every test count matched its baseline). It needs a RetroCore map and a few new rules
(section 5), not a rewrite.

---

## 1. What "dotnet format" would and would not do

Ronny's guess was that `dotnet format` fixes the copyright and the HackerCorp text. Measured:

- The file header is ALREADY the new one. 3 022 of 3 146 tracked `.cs` files under `Nuget\` start
  with `SPDX ... Copyright (c) 1985-2026 Ronny Hansen / RetroCore Labs — https://github.com/RetroCoreLabs`.
  `.editorconfig` line 280 holds that template, IDE0073 = warning. So `dotnet format` has nothing
  to change in headers, except adding the header to the 124 files that lack one (separate, optional).
- The old name that remains in those files is the **`namespace RetroCoreLabs....` line** (2 991 of
  3 146 files carry it in their first 15 lines) and the `using` lines. `dotnet format` never renames
  a namespace. That is the rename tool's job.
- `Directory.Build.props` says `<Company>RetroCore Labs</Company>`; NAMING.md and RetroIO say
  `RetroCoreLabs`. One line, fixed by the tool's csproj pass.
- `dotnet format whitespace` run repo-wide has stripped provenance banners before (memory
  `dotnet_format_strips_banner_comments`). It is not part of this job. If it is ever run, per file,
  and diff before staging.

## 2. The surface (measured, tracked files only, `Nuget\` unless said)

| What | Count |
|---|---:|
| package folders `Nuget\RetroCoreLabs.*` | 116 (36 Machines, 23 Chips, 16 CPU, 12 Cli, 7 Debugger, 4 Buses, 3 UI, 3 Devices, 2 Transports, 2 Network, Abstractions, Common, SystemBus, Hosting, Adapters, Keyboards, Diagnostics, SDL2Wrapper) |
| tool projects `Nuget\Tools\*` | 10 (RootNamespace `RetroCore.Tools.X`) |
| `.cs` files with the old name | 3 078 (of 3 146), 842 835 lines total |
| `.csproj` | 225, with 896 `ProjectReference` lines of which 892 name a `RetroCoreLabs.*` path |
| `.sln` | 41 (`Nuget\RetroCore.slnx` has 362 project entries; root `RetroCore.sln` names 3 Nuget projects) |
| `.md` | 603 (READMEs, TODOs, PORT-STATUS, docs) |
| `.json` | 79 (docfx.json x76, cfg) |
| workflow `.yml` | 77 (`.github\workflows\docs.yml` per package: restore/build paths, Pages URL `retrocorelabs.github.io/RetroCoreLabs.X/`, `gh api /repos/RetroCoreLabs/RetroCoreLabs.X/pages`) |
| `.axaml` | 24 (`x:Class`, `xmlns:` namespaces) |
| `.ps1` / `.bat` / `.sh` / `.py` | 21 / 7 / 2 / 3 (scripts with package paths) |
| `.jsonl` | 16 (`perf/perf-history.jsonl`; the `cpuPackage` KEY is the package id — if not rewritten, every CPU loses its processor-local median) |
| `.props` | 3 |
| C# **string literals** carrying the old name | 136 lines. Three are load-bearing: `Cli.Hosts\Bootstrap\MachineAttachmentInfo.cs:249` (`ns.StartsWith("RetroCore")`), `Cli.BuiltInCommands\...\ChipBrowserCommandModule.cs:713` (`StartsWith("RetroCore.SystemBus")`), `MachineCommandModule.cs:1342` (`FullName == "RetroCore.Abstracti...`). Miss those and `machine.list` / `chip.list` go silently empty. The rest: 37 `InternalsVisibleTo`, version/banner strings, `McpServerOptions.ServerName`, perf-test `CpuPackage` consts, SCSI factory error texts, test asserts on the banner. |
| **Legacy tree** (`Emulated.*`) referencing Nuget packages by path | 5 files (`Emulated.HW.csproj`, `Emulated.Machines.csproj`, `Emulated.Tests.csproj`, `Emulated.Tests.ND500.csproj`, `RetroCore.sln`), 37 lines; plus `using RetroCoreLabs.*` in ~40 legacy `.cs` files (Emulated.HW 16, Emulated.Tests 14, Emulated.Machines 11, ...) |
| **Outside the repo**: skills, CLAUDE.md, memory naming `Nuget\RetroCoreLabs...` paths | 136 files (20 skill files) — updated AFTER the move, not by the tool |
| GitHub: per-package repos `RetroCoreLabs/RetroCoreLabs.X` | **none exist** (checked `gh repo list RetroCoreLabs`, 2026-09-09) — the 77 docs workflows point at repos never created, so the rename costs nothing there |
| nuget.org | nothing published under either name |
| the local NuGet folder feed (`localfeed` in the RetroCoreLabs workspace folder) | 0 RetroCoreLabs packages |

Not tracked, not a problem: `docfx\api\*.yml` (1 798 generated files), `bin\`/`obj\`, 9 stale
`.claude\worktrees` (prune with `scripts\clean-session-leftovers.ps1`).

## 3. The name map

### 3.1 Packages (mechanical rule, no exceptions)

| Old | New |
|---|---|
| `RetroCore.<X>` | `RetroCore.<X>` (159 folders minus the 3 UI + SDL2Wrapper below) |
| `RetroCore.Cli.<X>` | `RetroCore.Cli.<X>` |
| `RetroCore.Tools.<X>` (RootNamespace of `Nuget\Tools\*`) | `RetroCore.Tools.<X>` |
| `RetroCore.TEMPLATE` (`_template`) | `RetroCore.TEMPLATE` |
| `RetroCore.Machines.Base.Scheduler` | `RetroCore.Machines.Base.Scheduler` |
| `RetroCore.Debugger.Dap.Parity.Tests` | `RetroCore.Debugger.Dap.Parity.Tests` |
| test assemblies `<pkg>.Tests` | `<new pkg>.Tests` |

No collisions: nothing under `RetroCore.` exists yet (checked: only `Nuget\RetroCore.slnx`
and `Nuget\RetroCore\README.md`).

### 3.2 The four that NAMING.md names differently (Ronny confirms)

| Old | Proposed new | Why |
|---|---|---|
| `RetroCore.Desktop` (Avalonia desktop) | `RetroCore.Desktop`, AssemblyName `RetroCore` -> `RetroCore.exe` | NAMING.md "Avalonia desktop app = `<Root>.Desktop`, exe = product name" |
| `RetroCore.Desktop.Tests` | `RetroCore.Desktop.Tests` | |
| `RetroCore.Desktop.Wasm` (Blazor) | `RetroCore.Web` | NAMING.md web app = `<Root>.Web` |
| `RetroCore.Sdl2` (RootNamespace `SDL2`) | `RetroCore.Sdl2` | not in NAMING.md; layer-less package, `Sdl2` reads as what it wraps. Alternative: keep `SDL2` as-is (it is a vendored binding). |

`src\Apps\RetroCore.Cli` etc. keep their project names (`retrocore-cli`, `MachineRunner`, ...); only
their RootNamespace changes. NAMING.md would make them `RetroCore.Cli` front ends in their own repo
later (RCL `PLAN.md` item 3) — not this job.

### 3.3 Not renamed

- `[Machine(FolderName=...)]`, `Documents\RetroCore\Machines\...` media paths — already RetroCore.
- NuGet source key `RetroCoreLabs` in `nuget.config` if any local feed still uses it — rewrite only
  if the feed is renamed the same day (it is not published anywhere, so: rename it too).
- The legacy `Emulated.*` tree's own names. Only its 37 path lines and ~40 `using` lines get the
  new package names so it keeps building.

## 4. Where the tree goes — the layout options

Today: `Nuget\` holds 116 package folders + `Tools\` + `_shared\` + `_template\` + `scripts\` +
`cfg\` + `nvram\` + `snap\` + `RetroCore\` (a README) side by side. `ls Nuget` = 168 entries. Inside
a package the shape is right already (`<pkg>\src`, `<pkg>\tests`, `README.md`, `TODO.md`, `docfx\`).

MSBuild routing is depth-independent: `eng\build\Directory.Build.props` is reached by
`GetPathOfFileAbove`, so any of the layouts below works without touching the props (RetroIO proved
it on 2026-09-04, "1228 renames plus 11 path edits").

### Option L1 — RetroIO shape (flat under `src\`)

```
RetroCore\
  README.md LICENSE CHANGELOG.md .editorconfig global.json nuget.config
  Directory.Build.props Directory.Packages.props RetroCore.slnx
  .github\workflows\
  eng\build\*.props  eng\nuget-icon.png  eng\scripts\*.ps1  eng\_template\
  src\RetroCore.Abstractions\{src,tests}
  src\RetroCore.CPU.MC68K\{src,tests,docs,perf}
  ... 159 flat, alphabetical ...
  apps\RetroCore.Desktop\  apps\RetroCore.Web\  apps\retrocore-cli\ ... (the 10 Tools that are hosts)
  tools\PerfReport\ tools\Docs\ (dev-only)
  tests\  (cross-package: Cli.IntegrationTests, Debugger.Dap.Parity.Tests)
  cfg\ nvram\ snap\
```

Root goes from 168 entries to ~12. `src\` still has 159 folders, but they sort by layer because the
id starts with the layer (`RetroCore.CPU.*`, `RetroCore.Chips.*`, ...). Identical to RetroIO, so one
convention across both library repos. Cost: nothing beyond the rename itself.

### Option L2 — grouped by layer (aspnetcore shape)

```
  src\Core\      RetroCore.Abstractions  RetroCore.Common  RetroCore.SystemBus
                 RetroCore.CPU.Base  RetroCore.Chips.Base  RetroCore.Machines.Base  RetroCore.Machines.Base.Scheduler
  src\CPU\       RetroCore.CPU.MC68K ... (15)
  src\Chips\     RetroCore.Chips.Zilog ... (22)
  src\Buses\     ATA Econet IEC SCSI
  src\Devices\   ATA IEC SCSI
  src\Machines\  RetroCore.Machines.C64 ... (35)
  src\Debugger\  Abstractions Dap.* Symbols  (6)
  src\Hosting\   RetroCore.Hosting  Cli.* (11)  Transports.* (2)  Network.* (2)  Adapters.* Keyboards.* Diagnostics.*
  apps\ tools\ tests\ eng\ cfg\ nvram\ snap\
```

Nine groups; no folder has more than 35 entries. `PACKAGE-STANDARD.md` "folder name = package id"
still holds (the group is above the package). The catalogue, scripts and docfx all address packages
by relative path, and the tool rewrites every path anyway, so L2 costs the same as L1 in tool work.
It costs one extra `..\` in every `ProjectReference` and in `sync-port-status.ps1`'s glob
(`Machines.*\TODO.md` -> `src\Machines\*\TODO.md`).

### Option L2b — L2, plus machines by family

```
  src\Machines\Commodore\  C64 C128 Vic20 CommodoreLCD
  src\Machines\NorskData\  ND100 ND500 Accp TDV2215
  src\Machines\Sun\        Sun2 Sun3 Sun4c Sun4m
  src\Machines\Apple\      AppleI AppleII MacClassic MacIIci
  src\Machines\Acorn\ BBCMicro     src\Machines\Atari\ AtariST     src\Machines\Tandy\ Coco Dragon
  src\Machines\Sinclair\ ZXSpectrum   src\Machines\Intel\ PCAT PC/XT   src\Machines\Generic\ Generic6502 Generic6809 Generic68K Generic8080 GenericZ80 M68000 CPM80 CpmZ80 Tiki100 RV32I PDP11
```

Only the Machines layer gets a second level (35 -> 10 families). Chips already carry the vendor in
the id. `[Machine(Family=...)]` exists on the attribute, so the family grouping is data the code
already states. Cost over L2: one more `..\` for machine ProjectReferences; the family names must
be fixed in the map first (Tiki100 = Tiki, Dragon = Dragon Data not Tandy, and so on — a naming
list to agree, 10 lines).

### Option L3 — leave `Nuget\` flat, rename only

`src\CPU\RetroCore.CPU.MC68K\...`. Zero layout change; 159 renamed folders in one directory. Cheapest
today; diverges from RetroIO and from NAMING.md's "App repos" section, and the `Nuget\` name itself
is wrong once the repo IS the library ("src" is the convention; "Nuget" describes a feed).

### Recommendation

**L2b.** Same tool cost as L1 (every path is rewritten regardless), and it is the only option that
makes 159 packages readable by a person. The ND port then lands in `src\Machines\NorskData\` and
`src\CPU\RetroCore.CPU.ND100\` and `src\Buses\RetroCore.Buses.NDBus\` and never moves again.
If two conventions across the two library repos is unwanted, L1 (RetroIO's) is the fallback.

## 5. The tool — reuse `rename.py`, add a RetroCore map

`Migration\tools\rename.py` (in the RetroCoreLabs workspace folder, 113 KB) passes: 0 copy + place (by `new_dir` per project),
1 csproj rewrite (ProjectReference paths, InternalsVisibleTo, AssemblyName/RootNamespace, package
metadata), 2 namespace declarations + type index, 3 usings + qualified names + crefs + XAML
`x:Class`/`xmlns`, 4 string-literal rules + verification + report + unified diff. Bytes in, bytes
out; line endings and BOM preserved; edits are offset-based on a comment/string-blanked copy so
literals change only by explicit rule. `--dry-run` writes `out\<family>-dry-run.txt` + `.diff`;
`--check` recomputes and compares; `--selftest` runs on a fixture.

What it needs for RetroCore (all in the map or small rule additions, listed so they are not
discovered mid-run):

| Need | Where |
|---|---|
| a `retrocore` family: source = this repo's `Nuget\`, target = the chosen root | `rename-map.json` `sources`/`repos` (new file `retrocore-rename-map.json`, generated from the 159 folders by a small `gen-retrocore-map.py`, then hand-reviewed like `RetroIO name map.md`) |
| `new_dir` per project = the L1/L2/L2b path | map, generated from the id (layer) + a family table for Machines |
| `old_roots`: `RetroCore`, `RetroCore.Cli`, `RetroCoreLabs.UI`, `RetroCoreLabs` | map |
| literal rules for the 136 string lines: the three reflection filters, 37 `InternalsVisibleTo` (pass 1 already does these), `McpServerOptions.ServerName`, `CoreCommandModule` banner + its 3 test asserts, perf `CpuPackage` consts, SCSI factory texts | map `string_literals` — generated from the grep in section 2, reviewed |
| rewrite `perf\perf-history.jsonl` `cpuPackage` values | NEW small rule type: `json_field_rules` (16 files) — or accept the history loss (no) |
| rewrite `.github\workflows\docs.yml` paths + Pages URL + `gh api` repo name; `docfx.json` `src` globs; `README.md`/`TODO.md`/`PORT-STATUS.md`/`docs\*.md` text; `scripts\*.ps1`, `Makefile`, `*.bat`, `*.sh` | pass 4 text rules already cover `.md`/`.yml`/`.json`/`.ps1` by plain replacement of the old ids + old paths (RetroIO did the same for its READMEs); verify by `grep -c RetroCoreLabs` = 0 afterwards |
| `Company` -> `RetroCoreLabs`, `PackageProjectUrl`/`RepositoryUrl` -> `https://github.com/RetroCoreLabs/RetroCore` | `eng\build\Directory.Build.props` (one file, tool or hand — 3 lines) |
| the legacy tree's 37 csproj/sln path lines and ~40 `using` lines | a `consumers` rule: files outside the moved tree whose `using`/`ProjectReference` lines are rewritten in place (RetroIO had no such consumer; NEW, ~30 lines of tool) |
| regenerate `RetroCore.slnx` (replaces the 362-entry `.sln`) | `make_solutions` exists (`dotnet sln add`) |
| target framework | **stays `net9.0`** in this job (NAMING.md says net10 for new repos; RetroIO moved. Moving RetroCore to net10 is a separate decision — 159 packages + the SDL2/Avalonia/Blazor hosts must be tested on it; do not mix it into the rename or a red test cannot be blamed) |

**In-place vs new repo — the one thing the tool cannot decide.** `rename.py` never writes into a
source tree; it produces a target tree. Two ways to use that:

| | A. New repo (the empty `RetroCore` folder in the RetroCoreLabs workspace folder; RCL `PLAN.md` item 3, decided 2026-08-29) | B. In place, this repo |
|---|---|---|
| how | tool writes the renamed tree into that empty folder; `git init`, one import commit "Import Nuget from RetroCore @ 5096cd98c"; this repo becomes `RetroCore-legacy` on Azure | tool writes to a scratch tree; a script applies it as `git mv` + content rewrite in this checkout; one commit; git shows renames, blame follows |
| legacy `Emulated.*` | stays here, its 37 path lines repointed to... nothing local — it would need PackageReferences to the local feed (`0.1.0-local.*`, like the app repos) | stays beside, 37 path lines rewritten, keeps building the same day |
| ND port (the reason for all this) | copies FROM this repo INTO the new one; two repos open, two commits per step | one repo, one commit per step |
| history | one commit deep (RetroIO accepted this) | full history, renames detected |
| CI / Pages | new repo's workflows from day one | Azure stays; GitHub later |
| **fit with "we are working on the code now"** | poor: every other session on this tree would have to move | good: nothing moves for anyone until the one commit lands |

Recommendation for NOW: **B (in place)**, then the ND wave A, then — when the legacy tree is retired
— the repo split of `PLAN.md` item 3 is a plain `git filter-repo --subdirectory-filter` of a tree
that is already named right. A is not wrong; it is early.

## 6. Order of work, gates

| # | Step | Gate |
|---|---|---|
| 0 | `scripts\clean-session-leftovers.ps1`. Every session on this tree told: the rename lands as one commit at an agreed time; nobody edits `Nuget\` in the window. Baseline: `src\eng\scripts\run-all-tests.ps1` (writes `test-results.csv`) — pass/fail/skip per project WRITTEN into `src\docs\rebrand-baseline-tests.md`; `dotnet build Nuget\RetroCore.slnx -nodeReuse:false` warning count. | numbers on file |
| 1 | `gen-retrocore-map.py`: walk the 159 folders + 10 tools, emit `retrocore-rename-map.json` with old id, new id, `new_dir` (per chosen layout), literal rules from the section-2 grep. Hand-review the generated `RetroCore name map.md`. | zero unmapped ids; the 4 special names in 3.2 confirmed |
| 2 | Extend `rename.py`: `retrocore` family, `json_field_rules`, `consumers` rule; `--selftest` extended with a fixture for each. | `--selftest` exit 0 |
| 3 | `--dry-run`. Read `out\retrocore-dry-run.txt`: file counts, per-rule hit counts, unmapped names = 0. Spot-check the `.diff` on: a CPU package, a machine with AXAML, `MachineAttachmentInfo.cs`, one `docs.yml`, one `perf-history.jsonl`, `Emulated.HW.csproj`. | `grep -rc RetroCoreLabs` on the dry-run output = 0 (except the "formerly RetroCoreLabs" line in the root README, whitelisted) |
| 4 | Apply (B: the `git mv` + rewrite script) in the agreed window. `git status` must show renames, not delete+add. | `dotnet build` 0 errors, warning count = baseline |
| 5 | `run-all-tests.ps1` again; compare CSV to baseline per project. retrocore-cli: `machine.list` shows the same count as before; `machine.start tiki100`, `machine.start tdv2215` boot. Avalonia host starts, gallery lists the same machines. | same pass counts; both hosts show machines (the reflection-filter literal rule is what this proves) |
| 6 | `sync-port-status.ps1` (its glob updated for the layout); `_template`, `scripts\README.md`, `Makefile`, `run-*.bat` verified by running one of each. Commit. | scripts run |
| 7 | AFTER the commit, outside the repo: the 20 skill files, `~/.claude/CLAUDE.md`, the memory files, the workspace `PLAN.md` item 3 and `NAMING.md` ("RetroCore repo layout") — path text updated. | `grep -rl 'Nuget\\RetroCoreLabs' ~/.claude` = 0 |
| 8 | Then `ND-LEGACY-TO-NUGET-PORT-PLAN.md` wave A, into the new layout. | its own gates |

Steps 1–3 touch no tracked file and can start today while the octobus work continues. Step 4 is
the only one that needs the window.

## 7. Risks

| Risk | Handling |
|---|---|
| A reflection filter literal is missed -> `machine.list` empty in every host, tests that build machines directly stay green | the three lines are named in section 2; step 5 checks `machine.list` count explicitly |
| Another session edits `Nuget\` during step 4 | announce the window; the apply script refuses if `git status --porcelain Nuget` is non-empty |
| `perf-history.jsonl` keys not rewritten -> every CPU perf test reports "no processor-local history" and the PerfReport dashboard splits history in two | `json_field_rules`; verified by running one perf test and reading its "baseline:" line |
| 77 `docs.yml` reference repos that do not exist — before AND after | not a regression; noted in the root README |
| `RetroCore.sln` at the root (legacy solution, 35 projects) names 3 Nuget projects | `consumers` rule covers `.sln` lines too |
| net10 temptation | out of scope, section 5 |
| `git mv` of 159 folders with `core.autocrlf=true` shows every file modified | content rewrite is byte-preserving; the tool keeps CRLF/LF per file; `git diff --stat -M` must show `rename` lines and only the rewritten lines as changes |
| `_shared\` -> `eng\` (NAMING.md) at the same time | do it in the same commit; `GetPathOfFileAbove` in every per-package `Directory.Build.props` names `eng\build\Directory.Build.props` literally — 159 one-line rewrites, tool rule |

## 8. Decisions for Ronny (asked in the session, answers recorded here)

1. **In place (B) or new repo (A)?** Recommended B now, A later as a subdirectory-filter.
2. **Layout:** L1 flat `src\`, L2 by layer, L2b by layer + machine family, L3 rename only. Recommended L2b.
3. **The four special names** in 3.2 (`RetroCore.Desktop` / `.Desktop.Tests` / `.Web` / `.Sdl2`).
4. **`_shared\` -> `eng\` in the same commit?** Recommended yes (one move, one set of path rewrites).
