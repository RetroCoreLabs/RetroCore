# RetroCoreLabs Emulation Packages

Modular NuGet package ecosystem for hardware emulation. Each package emulates a specific piece of retro computing hardware — CPUs, chips, I/O controllers, video, audio, storage — and can be composed together to build complete machine emulations.

Every package in this folder is self-contained and designed to eventually become its own GitHub repository under `github.com/RetroCoreLabs/`.

## Build and install RetroCore

```bash
./build.sh --install       # Linux, macOS
```
```powershell
.\build.ps1 --install      # Windows
```

This builds the program as one file and puts it in the program menu. `--help` shows the other choices. What you
need first, and how to pin it to the toolbar: [Build the RetroCore program](#build-the-retrocore-program-one-file).

## Folder Structure

```
Nuget\
├── _shared\                                         Shared build config & docs
│   ├── build\                                       MSBuild props (all packages import these)
│   ├── docs\                                        Ecosystem documentation
│   ├── nuget-icon.png                               Shared package icon
│   └── PACKAGE-STANDARD.md                          Rules every package must follow
│
├── _template\                                       Copy & rename to create a new package
│
├── RetroCore.CPU.MC68K\              Motorola 68000 CPU emulator
│
├── Directory.Build.props                            Root MSBuild entry point
├── Directory.Packages.props                         Root Central Package Management
└── README.md                                        This file
```

Each package contains: `src\`, `tests\`, `benchmarks\`, its own `.sln`, `LICENSE`, and `README.md`.

## Documentation Index

| Document | Path | What it covers |
|----------|------|----------------|
| **Running a Machine** | [`machine-run.md`](machine-run.md) | Every way to start an emulated machine — runners, catalogue, `MachineBuilder`, plus the `Makefile` cheat-sheet (`make help`) |
| **Package Standard** | [`docs\PACKAGE-STANDARD.md`](docs/PACKAGE-STANDARD.md) | Naming conventions, folder structure, code standards, dependency rules |
| **Architecture** | [`docs\architecture.md`](docs/architecture.md) | Layer diagram, dependency rules, GitHub org layout |
| **Package Catalog** | [`docs\package-catalog.md`](docs/package-catalog.md) | Index of all active and planned packages |
| **Getting Started** | [`docs\getting-started.md`](docs/getting-started.md) | Step-by-step for creating packages, LLM prompts, Azure DevOps feeds, repo extraction |
| **Storage Contract** | [`docs\storage.md`](docs/storage.md) | StorageSlotRegistry pattern, mount conventions, machine slot ids |
| **ISymbolProvider design** | [`docs\symbol-provider.md`](docs/symbol-provider.md) | Phase D contract design — symbol-type taxonomy, consumer/lookup buckets, DAP-request-to-method map, zero-alloc rules |
| **DocFX (per-package API docs)** | [`docs\docfx.md`](docs/docfx.md) | Every `RetroCoreLabs.*` package ships a self-contained DocFX site under `<pkg>/docfx/`. How to build one or all, how to add to a new package, what's deferred until GitHub-repo migration |
| **DocFX → GitHub Pages publish plan** | [`docs\docfx-publish-plan.md`](docs/docfx-publish-plan.md) | Dormant `.github/workflows/docs.yml` in every package; activates on extraction to its own GitHub repo. Workflow design, README + CHANGELOG + docs/*.md injection, sync script, migration sequence |
| **README + CHANGELOG standards** | [`docs\readme-standards.md`](docs/readme-standards.md) | One README + one CHANGELOG per package at `<pkg>/`. Template structure, the eight `scripts/sync-*` + `scripts/audit-*` tools that propagate template edits to every package and grade conformance, current audit state (78/78 clean) |
| **Port Status** | [`PORT-STATUS.md`](PORT-STATUS.md) | Per-machine porting status table |
| **Machines Status** | [`MACHINES-STATUS.md`](MACHINES-STATUS.md) | In-flight machine work + boot anchors |
| **Terminal-IO Roadmap** | [`TERMINAL-IO-ROADMAP.md`](TERMINAL-IO-ROADMAP.md) | Console + serial port migration plan |

## Folders outside the repository

Files in this repository name other files by their path from the repository's root. A folder that lies
outside it has a name instead, and the names are the same in all documents. A name in **bold** is an
environment variable that a program, a test or a script reads; the others only stand for a folder.

| Name | The folder |
|---|---|
| **`RETROCORE_HOME`** | The user's data folder: machines, ROMs, disks |
| **`RETROCORE_TESTDATA`** | The files the tests read; without it, `TestData` in the data folder |
| **`PCAT_ROM_LIBRARY`** | A collection of PC BIOS files with one folder for each board |
| **`ND500_CORPUS`** | The ND-500 instruction tests that `build-coverage-matrix.ps1` reads |
| `RETROCORE_REPO` | Your checkout of this repository |
| `RETRO_REPOS` | The folder that holds the other repositories, such as `NDInsight` and `ND500UC` |
| `RETRO_EMULATORS` | Other programs used for comparison |
| `RETRO_DOCS`, `RETRO_HARDWARE` | Manuals, and files about real hardware |
| `MAME_0244`, `VICE_35`, `GHIDRA_HOME` | Installed programs |
| `RETROFS_HOME` | The data folder of RetroFS |

## Per-stack TODOs

Each major stack has its own phased-rollout TODO at the `Nuget/` root —
status fence at the top says what's landed, what's next, and which
tests are passing. Pick one up by reading the status fence + the
"Resume here" callout.

| TODO | Stack | Current pickup point |
|---|---|---|
| [`RetroCore.Cli.TODO.md`](RetroCore.Cli.TODO.md) | `RetroCore.Cli.*` (Abstractions, Core, Hosts, BuiltInCommands) | Extension model + chip browser shipped 2026-05-17 |
| [`RetroCoreLabs.Debugger.TODO.md`](RetroCoreLabs.Debugger.TODO.md) | `RetroCore.Debugger.*` (Abstractions, Dap.Protocol/Server/Client/Cli, Symbols) | Phase D Wave D5 (ND-100 PCC readers) is next |

## Package Naming

| Level | Pattern | Example |
|-------|---------|---------|
| NuGet ID | `RetroCore.{Category}.{Name}` | `RetroCore.CPU.MC68K` |
| C# Namespace | `RetroCore.{Category}.{Name}` | `RetroCore.CPU.MC68K` |
| GitHub Repo | `Emulation.{Category}.{Name}` | `Emulation.CPU.MC68K` |
| Folder | `RetroCore.{Category}.{Name}\` | `RetroCore.CPU.MC68K\` |

**Categories:** CPU, Chips, Machines, Core, IO, Video, Audio, Storage, Formats, Diagnostics

---

## Creating a New Package

### Quick Version

1. Copy `_template\` to `RetroCore.{Category}.{Name}\`
2. Replace all `TEMPLATE` in file names, folder names, and file contents
3. Set `PackageId`, `RootNamespace`, `Description`, `PackageTags` in the `.csproj`
4. Generate new GUIDs for the `.sln` file
5. Build: `dotnet build .\RetroCore.{Category}.{Name}\RetroCore.{Category}.{Name}.sln`
6. Test: `dotnet test .\RetroCore.{Category}.{Name}\RetroCore.{Category}.{Name}.sln`
7. Update [`docs\package-catalog.md`](docs/package-catalog.md)

Full step-by-step with checklist and LLM prompt: [`docs\getting-started.md`](docs/getting-started.md)

---

## Building and Testing

Each package has its own `.sln` and can be built/tested independently:

```powershell
# Build a package
dotnet build .\RetroCore.CPU.MC68K\RetroCore.CPU.MC68K.sln

# Run tests
dotnet test .\RetroCore.CPU.MC68K\RetroCore.CPU.MC68K.sln

# Pack a NuGet package (local .nupkg, does NOT publish anywhere)
dotnet pack .\RetroCore.CPU.MC68K\src\RetroCore.CPU.MC68K\RetroCore.CPU.MC68K.csproj -c Release
```

The `.nupkg` is output to `src\{PackageName}\bin\Release\`.

### RetroIO packages (local folder, until RetroIO is on nuget.org)

The `disk.*` commands, both hosts and their tests use RetroIO's storage packages
(`RetroIO.Storage.Core`, `RetroIO.Storage.Local`), which are not on nuget.org yet. They are read
from the folder `src/eng/localfeed`, which git ignores. Fill it once, and again after a
RetroIO change, by running RetroIO's pack script from a RetroIO checkout:

```powershell
pwsh src/eng/publish-local.ps1 -Feed <this repository>/src/eng/localfeed
dotnet restore --force-evaluate
```

When the folder is missing or empty, the restore stops with a message that says the same
(`src/eng/build/RetroIoLocalFeed.targets`). The Azure build needs the same step.

### Build the RetroCore program (one file)

Two scripts in the root of the repository build the program as one file that needs no .NET on the computer
that runs it. Both take the same words.

| | Linux, macOS | Windows |
|---|---|---|
| Show the help | `./build.sh --help` | `.\build.ps1 --help` |
| Build | `./build.sh` | `.\build.ps1` |
| Build, and put it in the program menu | `./build.sh --install` | `.\build.ps1 --install` |
| The same, and pin it to the toolbar or Dock | `./build.sh --pin` | not possible from a script |
| Remove the installed program | `./build.sh --uninstall` | `.\build.ps1 --uninstall` |

Run `--install` again to update. Your machines, setups and disks are never touched.

- **Linux:** `--pin` works on GNOME. On other desktops, pin RetroCore from the program menu.
- **Windows:** if running scripts is disabled, use
  `powershell -ExecutionPolicy Bypass -File build.ps1 --install`. To pin the program, right-click RetroCore in
  the Start menu and choose "Pin to taskbar".
- **Tried:** Linux with GNOME. Installing on Windows and on macOS is not tested yet.

The build fetches the RetroIO and RetroFrame packages from GitHub Packages, which needs a GitHub login that may
read them: `gh auth login --scopes read:packages`, or set `RETROCORE_NUGET_USER` and `RETROCORE_NUGET_TOKEN`.

### Running every test in the repo

For a full sweep across **every** `*.Tests.csproj` (with per-project hang detection and a live progress log), use the sequential runner:

```powershell
pwsh src\eng\scripts\run-all-tests.ps1
```

71 test projects · ~8,400 tests · ~50 min on a clean working tree. Outputs `test-progress.log` (tail mid-run for visibility), `test-results.csv` (final summary), and per-project stdout under `test-output/` — all gitignored.

### Repository-wide maintenance scripts

`src\eng\scripts\` holds PowerShell helpers that operate across many packages at once — see **[`scripts/README.md`](scripts/README.md)** for the full reference. Highlights:

| Script | What it does |
|---|---|
| [`run-all-tests.ps1`](scripts/README.md#run-all-testsps1) | Sequential test runner described above. |
| [`sync-port-status.ps1`](scripts/README.md#sync-port-statusps1) | **Required** after any `Machines.*` change — reconciles `PORT-STATUS.md` with each TODO's ` ```status ` fence. |
| [`aggregate-dap-test-report.ps1`](scripts/README.md#aggregate-dap-test-reportps1) | Stitches every CPU's DAP integration test reports into `DOCS/DAP_Integration_Test_Report.md`. |
| [`expand-dap-doc.ps1`](scripts/README.md#expand-dap-docps1) | Regenerates per-CPU `DAP.md` from the shared template + per-CPU tail. |

---

## Testing Packages via Azure DevOps Artifacts

Before pushing to nuget.org, test packages through a private Azure DevOps feed.

### Setup (one-time)

1. Create a feed at https://dev.azure.com/ under **Artifacts**
2. Install the credential provider:
   ```powershell
   iex "& { $(irm https://aka.ms/install-artifacts-credprovider.ps1) }"
   ```
3. Add the feed to your `nuget.config`:
   ```xml
   <add key="RetroCoreLabs" value="https://pkgs.dev.azure.com/{ORG}/_packaging/{FEED}/nuget/v3/index.json" />
   ```

### Push to Azure DevOps

```powershell
dotnet pack src\RetroCore.CPU.MC68K\RetroCore.CPU.MC68K.csproj -c Release

dotnet nuget push `
  "src\RetroCore.CPU.MC68K\bin\Release\RetroCore.CPU.MC68K.0.1.0.nupkg" `
  --source "RetroCoreLabs" `
  --api-key az
```

### Pre-release versions

```powershell
dotnet pack -c Release /p:VersionSuffix=alpha.1
# Produces: RetroCore.CPU.MC68K.0.1.0-alpha.1.nupkg
```

Full Azure DevOps setup (PAT auth, consuming packages, workflow): [`docs\getting-started.md`](docs/getting-started.md)

---

## Publishing to nuget.org via GitHub Actions

Each package is designed to become its own GitHub repo. Once extracted, use GitHub Actions for automated NuGet publishing.

### Repository Setup

1. Extract the package to its own repo (see [Repo Extraction](docs/getting-started.md#repo-extraction-moving-a-package-to-its-own-github-repo))
2. Add your nuget.org API key as a GitHub secret:
   - Go to https://www.nuget.org/account/apikeys
   - Create a key scoped to your package(s)
   - In your GitHub repo: **Settings** > **Secrets and variables** > **Actions** > **New repository secret**
   - Name: `NUGET_API_KEY`, Value: your API key

### GitHub Actions Workflow

Create `.github/workflows/publish.yml` in your extracted repo:

```yaml
name: Build, Test & Publish

on:
  push:
    branches: [ main ]
    tags: [ 'v*' ]
  pull_request:
    branches: [ main ]

jobs:
  build:
    runs-on: ubuntu-latest

    steps:
    - uses: actions/checkout@v4

    - name: Setup .NET
      uses: actions/setup-dotnet@v4
      with:
        dotnet-version: '9.0.x'

    - name: Restore
      run: dotnet restore

    - name: Build
      run: dotnet build -c Release --no-restore

    - name: Test
      run: dotnet test -c Release --no-build --verbosity normal

    - name: Pack
      if: startsWith(github.ref, 'refs/tags/v')
      run: dotnet pack src/RetroCore.CPU.MC68K/RetroCore.CPU.MC68K.csproj -c Release --no-build -o ./artifacts

    - name: Push to NuGet
      if: startsWith(github.ref, 'refs/tags/v')
      run: dotnet nuget push "./artifacts/*.nupkg" --source "https://api.nuget.org/v3/index.json" --api-key ${{ secrets.NUGET_API_KEY }} --skip-duplicate
```

### Publishing Workflow

1. Develop and test in the monorepo
2. Extract package to its own GitHub repo
3. Push to Azure DevOps for integration testing
4. When ready for public release:
   ```powershell
   # Tag the release (triggers GitHub Actions)
   git tag v0.1.0
   git push origin v0.1.0
   ```
5. GitHub Actions builds, tests, packs, and pushes to nuget.org automatically

### Pre-release via GitHub Actions

For pre-release versions, use a tag like `v0.2.0-beta.1`. Update the workflow's pack step to extract the version from the tag:

```yaml
    - name: Pack
      if: startsWith(github.ref, 'refs/tags/v')
      run: |
        VERSION=${GITHUB_REF#refs/tags/v}
        dotnet pack src/RetroCore.CPU.MC68K/RetroCore.CPU.MC68K.csproj \
          -c Release --no-build -o ./artifacts \
          /p:PackageVersion=$VERSION
```

---

## Code Standards

These are mandatory for all packages. Full details in [`PACKAGE-STANDARD.md`](docs/PACKAGE-STANDARD.md).

- **No LINQ** in emulation code
- **No `foreach()` in hot paths** — use indexed `for` loops
- **Use `Span<T>` and `ArrayPool<T>`** to avoid allocations
- **NUnit only** for tests, **no FluentAssertions**
- **XML doc comments** on all public APIs
- **Target:** net9.0

---

## Architecture

```
  Machines       (compose components into full systems)
     |
  Components     (CPU, Chips, Video, Audio, Storage, IO, Formats)
     |
  Core           (shared abstractions: IBus, IMemory, ICpu, IClock)
     |
  Diagnostics    (cross-cutting: profiler, tracer)
```

Full architecture diagram: [`docs\architecture.md`](docs/architecture.md)
