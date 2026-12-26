# RetroCore WASM — Asset Access & Persistence Model

How the browser (Blazor WebAssembly) front end gives the emulated machines their ROMs, disks, and
other files — and where it can be improved.

Full path: `E:\Dev\Repos\Ronny\RetroCore\src\Apps\RetroCore.Desktop.Wasm\docs\WASM-ASSET-MODEL.md`

---

## 1. The core principle — the machine is browser-unaware

The emulated machines load ROMs **exactly as they do on desktop**: `RetroCorePaths.GetRoot()` +
`System.IO.File.ReadAllBytes(...)`. There is **no per-machine browser code**.

This works because **.NET on WebAssembly exposes a real `System.IO` filesystem**, backed by
**Emscripten MEMFS** — an in-memory, per-session virtual filesystem. So the only browser-specific job
is: *put the right bytes at the right path in MEMFS before the machine boots.* The machine then reads
them with ordinary file I/O and never knows it is in a sandbox.

```
Browser tab
└─ .NET WASM runtime
   └─ MEMFS (Emscripten in-memory FS)   ←─ host writes ROM bytes here
      └─ /retrocore/Machines/<Folder>/ROMs/...   (== the desktop data root layout)
         ↑
         └─ machine: File.ReadAllBytes( RetroCorePaths.GetRoot() + "Machines/<Folder>/ROMs/..." )
```

The root is fixed at host construction (`RetroCoreWasmHost`):

```csharp
public const string AssetRoot = "/retrocore";
RetroCorePaths.UseFolders(AssetRoot, AssetRoot);
```

`RetroCorePaths.GetRoot()` returns the folder given with `UseFolders` first, so every machine resolves under `/retrocore`
in MEMFS — the same `ROOT\Machines\<Folder>\ROMs` layout the desktop uses.

---

## 2. ROMs / firmware — HTTP fetch on demand → MEMFS

ROMs are **not** all uploaded at startup. They are fetched **per-machine, lazily, just before boot**.

Flow (`Home.razor` `Boot(id)` → `RetroCoreWasmHost.StageMachineAssetsAsync` → `WasmRomStager`):

1. `StageMachineAssetsAsync(id)` resolves the machine's `[Machine].FolderName` and calls
   `WasmRomStager.StageAsync("/retrocore", "Machines/<folder>/")`.
2. The stager fetches `retrocore-assets/manifest.json` over **HTTP from the app origin** (the static
   web host), then for every manifest entry under that machine's prefix:
   ```csharp
   byte[] bytes = await _http.GetByteArrayAsync("retrocore-assets/" + relativePath);
   Directory.CreateDirectory(dir);
   File.WriteAllBytes("/retrocore/" + relativePath, bytes);   // → MEMFS
   ```
   It is **idempotent** (skips files already present in MEMFS), so re-booting a machine fetches nothing.
3. *Then* `BootMachine(id)` constructs the machine, whose normal ROM loader finds the files in MEMFS.

So the answer to "uploaded at startup, or HTTP-then-stored": **HTTP-fetched from the server into MEMFS,
on demand, only for the machine being booted.**

### Where the served ROMs come from (build-time)

`scripts\stage-wasm-assets.ps1` copies ROM/firmware files from the desktop user-asset root
(`%Documents%\RetroCore\Machines\<Folder>\ROMs`) into `wwwroot\retrocore-assets\` and regenerates
`manifest.json`. Those become static files the web server hands out. **ROM bytes are gitignored** — the
script stages them locally for the dev demo / a manual publish. (Public-deploy ROM sourcing is a
separate licensing decision — see §5.)

> A machine can only boot in the browser if its ROMs were staged into `wwwroot` (hence appear in the
> manifest). Machines referenced by the app but absent from the staged set (e.g. CP/M, PC/AT) show in
> the gallery but fail at boot with a "ROM missing" message.

---

## 3. Disks / cartridges / HDD — user-supplied, in-memory streams

Removable media does **not** come from the server. It comes from **file upload (picker) or drag-drop**,
and is held as **in-memory streams**, not staged files:

- `MountImage(slotId, unit, byte[] data, name, readOnly)` → wraps `data` in a `MemoryStream`
  (writable unless read-only), tracked in `_mountStreams`, handed to the machine's `StorageManager`.
- `InsertCartridgeBytes(byte[], name)` / `DropImage(name, byte[])` for cartridges and dropped files.

A writable disk's changes accumulate in its `MemoryStream` for the session. (Cartridges that need a
file path are written to a MEMFS scratch dir first, then opened by path.)

---

## 4. Lifetime & current state

| Asset | Source | Backing | Persists reload? |
|---|---|---|---|
| ROMs / firmware | bundled static (HTTP) | MEMFS | ✗ (re-fetched each load; cheap) |
| Uploaded disk/tape | user upload / drop | `MemoryStream` | ✗ |
| Cartridge | user upload / drop | MEMFS scratch / stream | ✗ |
| Disk writes | guest | the mount `MemoryStream` | ✗ |
| Window / DAP / audio prefs | app | (config service) | depends on backend |

**MEMFS and the mount streams are per-session — wiped on page reload.** Staging re-runs each load.
There is currently **no durable storage** of uploaded media or disk writes.

The intended layered asset provider (from the `WasmRomStager` design note) is:

```
bundled static (HTTP)  →  user upload / drop  →  IndexedDB cache  →  backend
        (done)                  (done)              (planned)        (HTTP = de-facto)
```

All four write into the **one** MEMFS tree the machines read from, through the same path contract.

---

## 5. Improvement options (delivery / size / correctness)

1. **Stage only the app's machines (DONE — see the script fix).** The staging script previously
   mirrored *every* ROM folder in `%Documents%`, including Mac/Sun machines the WASM app doesn't
   reference — pure deploy bloat. It now defaults to the machine set in the app's `.csproj`.
2. **Per-file integrity + cache-busting.** Add a SHA-256 (or size+mtime) per manifest entry. Lets the
   client verify a fetched ROM and lets a CDN cache aggressively while still invalidating on change.
   (Note: browser SubtleCrypto has **no MD5** — `RomManager.ComputeMd5` already returns empty in WASM;
   use SHA-256 here.)
3. **Compress bundled ROMs.** Serve `.rom.br`/`.gz` (most are highly compressible) or rely on the host's
   transport compression; halves the download for the bigger sets (BBC, Sun3).
4. **Parallel + progress staging.** `StageAsync` fetches serially; fan out a few concurrent
   `GetByteArrayAsync` and surface a progress bar for the first boot of a ROM-heavy machine.
5. **Lazy / streamed disk images.** Large disks/HDDs are loaded whole into a `MemoryStream`. For big
   images, back the storage with an HTTP **range-request** reader (fetch 512-byte sectors on demand) or
   an OPFS-backed file, so a 40 MB HDD doesn't cost 40 MB of heap up front.
6. **Backend ROM service (licensing-gated).** Swap the static `assetsBaseUrl` for an authenticated
   backend endpoint that serves ROMs the user is entitled to — same `WasmRomStager` contract, just a
   different base URL + auth header.
7. **Map a real source of truth for CP/M / PC/AT.** These need a CP/M system / AT BIOS the staging
   doesn't supply; document the expected files and add them to the staged set (or a backend) so they
   boot.

---

## 6. Persistence options (survive reload)

The gap today is durability. Candidates, roughly in order of fit:

### A. IndexedDB asset cache (recommended first step)
- **What:** cache fetched ROMs **and** user-uploaded media in IndexedDB keyed by relative path (+ hash).
- **How:** on stage, check IndexedDB before HTTP; on upload, write the bytes to IndexedDB and to MEMFS.
  On load, re-hydrate MEMFS from IndexedDB before staging (so an offline reload still boots, and an
  uploaded disk survives).
- **Why:** large quota (hundreds of MB+), binary-friendly, broad support. This is exactly the "later
  phase" the `WasmRomStager` doc anticipates — same MEMFS path contract.
- **Cost:** a small JS interop layer (open DB, get/put/keys) + a `IAssetStore` abstraction the stager
  consults first.

### B. OPFS (Origin Private File System) for disk images
- **What:** back **writable disk/HDD images** with OPFS files instead of `MemoryStream`.
- **Why:** real random-access file handles, no full-image heap copy, changes persist. Ideal pairing
  with §5.5 (range/sector I/O). Chrome/Edge solid; Safari improving.
- **Cost:** an `OpfsStorageBackend : IStorageBackend` (or stream shim) + feature detection.

### C. Cache API for the bundled ROM set
- **What:** put `retrocore-assets/*` behind a service worker + Cache API.
- **Why:** turns the app into an installable PWA that boots offline; the browser owns eviction.
- **Cost:** a service worker + the publish wiring; orthogonal to A/B (can do both).

### D. localStorage for small config only
- Window/DAP/audio/last-machine prefs (not binary assets). Tiny, synchronous, already a natural fit for
  the config service.

### Suggested order
1. **IndexedDB asset cache (A)** — biggest UX win: uploaded disks + ROMs survive reload, offline boot.
2. **OPFS-backed writable disks (B)** — correctness + memory for HDD-class media.
3. **PWA / Cache API (C)** — offline install.
4. **localStorage config (D)** — cheap polish.

All four keep the same invariant: the **machine still just reads `System.IO` from MEMFS**; persistence
is a layer the host consults to populate (and write back) that tree.

---

## 7. Key code references

| Concern | File / member |
|---|---|
| Fixed MEMFS root | `Host\RetroCoreWasmHost.cs` — `AssetRoot = "/retrocore"`, given to `RetroCorePaths.UseFolders` (until 2026-12-04 the `RETROCORE_ROOT` environment variable, which nothing reads any more) |
| On-demand ROM staging | `Host\RetroCoreWasmHost.cs` — `StageMachineAssetsAsync(id)` |
| HTTP→MEMFS stager + manifest | `Host\WasmRomStager.cs` — `StageAsync(root, prefix)`, `GetManifestAsync` |
| Boot triggers staging | `Pages\Home.razor` — `Boot(id)` |
| Disk/cart mounting (streams) | `Host\RetroCoreWasmHost.cs` — `MountImage`, `InsertCartridgeBytes`, `DropImage`, `_mountStreams` |
| Build-time ROM staging | `scripts\stage-wasm-assets.ps1` |
| Path resolution (shared) | `RetroCore.Abstractions...RetroCorePaths` |
