# RetroCore WASM — Asset Access & Persistence Model

How the browser (Blazor WebAssembly) front end gives the emulated machines their ROMs, disks, and
other files — and where it can be improved.

Path in the repository: `src\Apps\RetroCore.Desktop.Wasm\docs\WASM-ASSET-MODEL.md`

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
