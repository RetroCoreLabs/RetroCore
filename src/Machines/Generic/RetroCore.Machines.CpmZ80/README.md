# RetroCore.Machines.CpmZ80

Cpuville-compatible Z80 CP/M machine — Zilog Z80 CPU + flat 64KB RAM + 2KB monitor ROM overlay at 0x0000 + 8251A-style serial UART + IDE-style disk controller. Ships with the real cpuville CP/M monitor, BIOS, and DUMP.COM commands embedded as byte arrays.

## ROMs

Everything is in the repository, as byte arrays under `src/Rom/`; nothing is read from the RetroCore
machines folder and there is no ROM slot. Only the monitor is mapped as ROM (2 KB at 0x0000); the
other images are written to the disk or to RAM. The checksums are of the arrays. These are the
programs of the cpuville single-board Z80 computer kit (<http://cpuville.com/>); the cpuville site
did not answer when checked on 2026-11-16, so the links below were not opened. Licence of all of
them: **not known**.

| Image | Size | MD5 | SHA-1 | Where it came from |
|---|---|---|---|---|
| `CpmMonitor.monitor_v8_rom` (the ROM monitor) | 2,026 | `145d50384625a99cfc2c2e3255dcf940` | `c9c4ab27a5b53e62b09ce401c48db863599d2e1e` | source not recorded (no link in the file) |
| `CpmMonitor.monitor_v8_ram` | 2,009 | `7fc3861afbbd0be804f62d5205b6fcef` | `07bfa45268efa4de95d761334374f656e7821075` | source not recorded |
| `CpmMonitor.monitor_v15_rom` | 2,025 | `605ff8d240e1deffdcd1ec9059566ce2` | `6189a9e92779acc973f1c0cf160f845eb6375f23` | source not recorded |
| `CpmBios.z80_cbios` (CP/M BIOS) | 1,138 | `6882a39307963ac7c389c62f5a9d9209` | `3d7d70d5536084acf6bf278daa809eed8762e70a` | <http://cpuville.com/Code/z80_cbios.bin> (named in the code) |
| `CpmOS.cpm22sys` (CP/M 2.2) | 5,683 | `064b6eabef000aeb3b29bef023b0f696` | `18571cc613ed08b10d9c5e94d6abe4ffb91be72d` | "based on" <http://cpuville.com/Kits/Single-board-instructions.pdf> (named in the code) |
| `CpmTools.format` | 265 | `c822375660dce06d9d8d5ce4a4630cb9` | `d1d0b4cb96c14425977b15ff1924c7732a61aeb6` | <http://cpuville.com/Code/format.bin> (named in the code) |
| `CpmTools.putsys` | 131 | `a8c7f62ed1d5636aa3676dc0aeca6579` | `9346f6823e2d94b8a93e39911af34d070324ce94` | the cpuville code folder, per the comment over `CpmTools` |
| `CpmTools.cpm_loader` | 136 | `f6f05a3f46ea0eddfa768653106c5a99` | `dcd80b04d03e9c3955f84b5938d87e87dd3e8b3d` | the cpuville code folder, per the comment over `CpmTools` |
| `CpmCommands.dump_com` (DUMP.COM) | 512 | `b2691187dd5d19e71193a0d9f690b018` | `c56238b3ba5cd208c751961fef5abbf34d69d701` | source not recorded |
| `TinyBasic.tinyBasic` | 1,897 | `1526e0672d9c9e0b8090db5ce5c4a1b8` | `77420593cfb5d479381f09c06a31786b8b644173` | <http://cpuville.com/Code/Tiny-BASIC.html> (named in the code) |

See the [API reference](api/index.md) for the full surface area exposed by this NuGet package.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Machines.CpmZ80
```

## Usage

```csharp
using RetroCore.Machines.CpmZ80;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.Machines.CpmZ80/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Machines.CpmZ80/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Machines.CpmZ80/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
