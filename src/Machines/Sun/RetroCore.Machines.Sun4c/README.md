# RetroCore.Machines.Sun4c

📖 **[Read the full API docs on GitHub Pages](https://retrocorelabs.github.io/RetroCore.Machines.Sun4c/)** — auto-generated from the package XML docs by the workflow in `.github/workflows/docs.yml` (lights up after the package moves to its own GitHub repo and Pages is enabled).

Sun-4c family workstation emulator — SPARCstation 1 / 1+ / 2 / IPC / IPX /
ELC / SLC on the canonical NuGet `SystemBus` + `MachineBuilder` stack.

State (2026-12-28): the SPARCstation 1, 1+ and 2 draw their banner on their cgthree card, the IPC
on the bwtwo and the IPX on the GX they have on the board. The SPARCstation 1, 2 and IPX also draw
on a TurboGX+ in slot 1. No operating system boots yet. What is left is in [`TODO.md`](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Sun/RetroCore.Machines.Sun4c/TODO.md).

## Boot screens

These pictures are the machine's own frames, written by the boot tests in
[`tests/Sun4cDisplayCardTests.cs`](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Sun/RetroCore.Machines.Sun4c/tests/Sun4cDisplayCardTests.cs). A test replaces its
picture only when the frame passes its check: at least two colours, and at least 1% of the
pixels different from the background, so a black or blank screen fails and is never kept.
The tests boot the real PROMs from the media folder (see [PROM images](#prom-images)) and run
by name.

State on 2026-12-27: all these pictures are from the current code. The SS2 and IPX pass their
power-on self-tests and start from the network, where nothing answers. Stop-A (F11 and A) leads to
the `ok` prompt; the last picture is `banner` typed there. No operating system boots yet.

| SPARCstation IPX, on its own GX (slot 1 empty) | SPARCstation 1, TurboGX+ in slot 1 |
|---|---|
| ![IPX OpenBoot 2.9 on the on-board GX](screenshots/ipx-openboot29-onboard-gx.png) | ![SS1 OpenBoot 2.9 on the TurboGX+](screenshots/ss1-openboot29-turbogxplus.png) |

| SPARCstation 2, TurboGX+ in slot 1 | SPARCstation IPX, TurboGX+ in slot 1 |
|---|---|
| ![SS2 OpenBoot 2.9 on the TurboGX+](screenshots/ss2-openboot29-turbogxplus.png) | ![IPX OpenBoot 2.9 on the TurboGX+](screenshots/ipx-openboot29-turbogxplus.png) |

| SPARCstation IPX, `banner` typed at the `ok` prompt |
|---|
| ![IPX at the ok prompt](screenshots/ipx-openboot29-onboard-gx-typed-banner.png) |

| SPARCstation 2 on its cgthree | SPARCstation IPC on its bwtwo |
|---|---|
| ![SS2 on the cgthree](screenshots/ss2-cgthree.png) | ![IPC on the bwtwo](screenshots/ipc-onboard-bwtwo.png) |

A single [`Sun4cMachine`](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Sun/RetroCore.Machines.Sun4c/src/Sun4cMachine.cs) class covers all seven
within-family variants via a constructor `configId`. Default = SS2 (the
variant the legacy emulator reaches `post_main_init` on).

## Variants

| configId | CPU | Clock | RAM | IDPROM | Default display | Notes |
|---|---|---|---|---|---|---|
| `ss1`   | MB86900 v7    | 20 MHz | 16 MB | 0x51 | cgthree | SPARCstation 1 (4/60) |
| `ss1+`  | MB86900 v7    | 25 MHz | 16 MB | 0x53 | cgthree | SPARCstation 1+ (4/65) |
| `ss2`   | CY7C601 v8    | 40 MHz | 32 MB | 0x55 | cgthree | **SPARCstation 2 (4/75) — default** |
| `ipc`   | MB86900 v7    | 25 MHz | 16 MB | 0x52 | bwtwo, on the board at slot 3 | SPARCstation IPC (4/40); slot 1 empty |
| `ipx`   | microSPARC v8 | 40 MHz | 32 MB | 0x57 | cgsix, on the board at slot 3 | SPARCstation IPX (4/50); slot 1 empty |
| `elc`   | microSPARC v8 | 33 MHz | 16 MB | 0x56 | cgthree | SPARCstation ELC (4/25), diskless. **Not tested yet, no boot ROM found** |
| `slc`   | MB86900 v7    | 20 MHz | 16 MB | 0x54 | bwtwo   | SPARCstation SLC (4/20), diskless, mono. **Not tested yet, no boot ROM found** |

The IDPROM values are `Sun4cMachineConfig.IdpromMachineType`, which `Sun4cMachineConfigTests`
checks. The `display` option (`--display=cgsix|cgthree|bwtwo`) fits a card in slot 1; the IPX
keeps its own GX whatever is fitted, and the PROM writes its console on the slot 1 card. The IPC
keeps its bwtwo.

Sun-4m (SS5 / SS4 / SS10 / SS20 / LX / Classic) is **permanently out of
scope** for this package — the underlying SRMMU / IOMMU / SLAVIO / TCX
chips do not exist in the legacy emulator. Constructing
`new Sun4cMachine("ss5")` throws `ArgumentException`.

## PROM images

The PROMs are not in this repository. The host loads them from the machine's media folder,
`Machines/Sun4c/ROMs` under the RetroCore media root (the file names each variant looks for are in
`Sun4cMachineConfig.PromFileNames`). The user supplies every file; what each image is,
is in [`docs/PROM-IMAGES.md`](docs/PROM-IMAGES.md).

Checksums of the files in the user's `Sun4c/ROMs` folder (measured 2026-11-16; the user supplies
every one, and no checksum is checked by the code). Licence of all of them: **not known**; the
sources state none.

| File | Used by | Size | MD5 | SHA-1 |
|---|---|---|---|---|
| `ss1v29.rom` | SPARCstation 1 | 131,072 | `00dde9f63983961025740d0e9ff990f7` | `5e95835f1090ea94859bd005757f0e7b5e86181b` |
| `525-1108-05_1.3_ver_4.bin` | SPARCstation 1+ | 131,072 | `0f02374ccb2358216104c20dc669ec69` | `276ec5ca1dcbdfa202120560f55d52036720f87d` |
| `ss2-29.rom` | SPARCstation 2 | 262,144 | `c4235abf7ee26046a11892a2329aabf7` | `ef26afafa2800b8e2e5e994b3a76ca17ce1314b1` |
| `ipc.bin` | SPARCstation IPC | 131,072 | `d73a2d2b27bc7254c4eb74794c8a8909` | `277936d32d168b74816ae80639a02a1b635b0700` |
| `ipx-29.rom` | SPARCstation IPX | 262,144 | `4671385b96e3e9b4bc1bae7b6ac07939` | `7d8832fea8e299b89e6ec7137fcde497673c14f8` |
| `sunw,501-2253.bin` | the TurboGX+ card's FCode PROM, loaded with `--display=cgsix` | 32,768 | `6b43b40d94ea67ef39c2ef5b6ce6e5a7` | `721fc378d4b952b5cbb271e16bd67bc02439efdc` |
| `sunw,501-1415.bin` | the cgthree card's FCode PROM | 2,048 | `40ed1f26309a4584a19903f2120cdc44` | `9bef98b2784b6e70167337bb27cd07952b348b5a` |

- The ID PROM is not a file: the MK48T02 NVRAM code builds it.

## Reference

- Architectural briefing: `src/docs/architecture/sun4c-machine-port-briefing.md` (monorepo-internal; not carried into the standalone repo)
- Legacy source of truth: `Emulated.Machines/Sun/Sun4/`
- SPARC CPU NuGet: `RetroCore.CPU.SPARC`
- Sun-4c MMU + Sun-vendor chips: `RetroCore.Chips.Sun`
- Mostek MK48T02 NVRAM + IDPROM helpers: `RetroCore.Chips.Mostek`

## Performance baseline

Tight NOP loop running from RAM (MMU bypassed, briefing unknown #4 still
open): **~91 M instr/sec** on commodity x64 (Release). Hard floor on every
commit is `> 1 M instr/sec` — see
[`tests/Sun4cMachinePerfTests.cs`](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Sun/RetroCore.Machines.Sun4c/tests/Sun4cMachinePerfTests.cs) and the
machine-local history in [`perf/perf-history.jsonl`](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Sun/RetroCore.Machines.Sun4c/perf/perf-history.jsonl).

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Machines.Sun4c
```

## Usage

```csharp
using RetroCore.Machines.Sun4c;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.Machines.Sun4c/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Machines.Sun4c/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Machines.Sun4c/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->

## Test reports

Every long `[Explicit]` test of this package (a boot, an install, a ROM start-up) writes a Markdown report of its last run, passed or failed, to `Machines\Sun4c\Reports\<test name>.md` in the RetroCore media folder, with its settings, steps, measurements, the reason it passed or failed, and links to its pictures (`Machines\Sun4c\Screenshots\`), recordings and logs. See [OS-Test-Reports.md](../../../docs/OS-Test-Reports.md).
