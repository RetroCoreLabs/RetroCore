# RetroCore.Machines.Sun4c

📖 **[Read the full API docs on GitHub Pages](https://retrocorelabs.github.io/RetroCore.Machines.Sun4c/)** — auto-generated from the package XML docs by the workflow in `.github/workflows/docs.yml` (lights up after the package moves to its own GitHub repo and Pages is enabled).

Sun-4c family workstation emulator — SPARCstation 1 / 1+ / 2 / IPC / IPX /
ELC / SLC on the canonical NuGet `SystemBus` + `MachineBuilder` stack.

State (2026-10-29): the SPARCstation 1, 2 and IPX OpenBoot 2.9 PROMs boot to their banner and
the `ok` prompt on a cgsix (GX), on the TurboGX+ card in slot 1 or, on the IPX, on its own GX.
No operating system boots yet. The cgthree the other models have by default does not draw yet
(`Nuget/BUGS.md`, "Sun cgthree layout and resolution"). What is left is in [`TODO.md`](TODO.md).

## Boot screens

These pictures are the machine's own frames, written by the boot tests in
[`tests/Sun4cDisplayCardTests.cs`](tests/Sun4cDisplayCardTests.cs). A test replaces its
picture only when the frame passes its check: at least two colours, and at least 1% of the
pixels different from the background, so a black or blank screen fails and is never kept.
The tests boot the real PROMs from the media folder (see [PROM images](#prom-images)) and run
by name.

State on 2026-10-30: only the SS1 picture is from the current code. The SS2 POST now passes
the level 14 interrupt, parity, clock and cache tests and stops at a cache data compare
(`Nuget/BUGS.md`, "Sun-4c SS2 POST: Incorrect Cache Data Compare"); the IPX was not rerun.
Those tests are red, so their three pictures below were kept from earlier runs on 2026-10-29
and are not updated. The IPX on-board GX picture is from a run that
failed its check (POST FAILED, too few lit pixels), so do not take it as a working screen.

| SPARCstation IPX, on its own GX (slot 1 empty) | SPARCstation 1, TurboGX+ in slot 1 |
|---|---|
| ![IPX OpenBoot 2.9 on the on-board GX](screenshots/ipx-openboot29-onboard-gx.png) | ![SS1 OpenBoot 2.9 on the TurboGX+](screenshots/ss1-openboot29-turbogxplus.png) |

| SPARCstation 2, TurboGX+ in slot 1 | SPARCstation IPX, TurboGX+ in slot 1 |
|---|---|
| ![SS2 OpenBoot 2.9 on the TurboGX+](screenshots/ss2-openboot29-turbogxplus.png) | ![IPX OpenBoot 2.9 on the TurboGX+](screenshots/ipx-openboot29-turbogxplus.png) |

A single [`Sun4cMachine`](src/Sun4cMachine.cs) class covers all seven
within-family variants via a constructor `configId`. Default = SS2 (the
variant the legacy emulator reaches `post_main_init` on).

## Variants

| configId | CPU | Clock | RAM | IDPROM | Default display | Notes |
|---|---|---|---|---|---|---|
| `ss1`   | MB86900 v7    | 20 MHz | 16 MB | 0x51 | cgthree | SPARCstation 1 (4/60) |
| `ss1+`  | MB86900 v7    | 25 MHz | 16 MB | 0x53 | cgthree | SPARCstation 1+ (4/65) |
| `ss2`   | CY7C601 v8    | 40 MHz | 32 MB | 0x55 | cgthree | **SPARCstation 2 (4/75) — default** |
| `ipc`   | MB86900 v7    | 25 MHz | 16 MB | 0x52 | cgthree | SPARCstation IPC (4/40) |
| `ipx`   | microSPARC v8 | 40 MHz | 32 MB | 0x57 | cgsix, on the board at slot 3 | SPARCstation IPX (4/50); slot 1 empty |
| `elc`   | microSPARC v8 | 33 MHz | 16 MB | 0x56 | cgthree | SPARCstation ELC (4/25), diskless |
| `slc`   | MB86900 v7    | 20 MHz | 16 MB | 0x54 | bwtwo   | SPARCstation SLC (4/20), diskless, mono |

The IDPROM values are `Sun4cMachineConfig.IdpromMachineType`, which `Sun4cMachineConfigTests`
checks. The `display` option (`--display=cgsix|cgthree|bwtwo`) fits a card in slot 1; the IPX
keeps its own GX whatever is fitted, and the PROM writes its console on the slot 1 card.

Sun-4m (SS5 / SS4 / SS10 / SS20 / LX / Classic) is **permanently out of
scope** for this package — the underlying SRMMU / IOMMU / SLAVIO / TCX
chips do not exist in the legacy emulator. Constructing
`new Sun4cMachine("ss5")` throws `ArgumentException`.

## PROM images

The PROMs are not in this repository. The host loads them from the machine's media folder,
`Machines/Sun4c/Roms` under the RetroCore media root (the file names each variant looks for are in
`Sun4cMachineConfig.PromFileNames`). Where to get them:

| Source | Sun-4c images there |
|---|---|
| [itomato/NeXTSPARC, `ROMs/SPARC`](https://github.com/itomato/NeXTSPARC/tree/master/ROMs/SPARC) | `ipc.bin` — SPARCstation IPC, OpenBoot, 128 KB, SHA1 `277936D32D168B74816AE80639A02A1B635B0700` |
| [andarazoroflove/sparc](https://github.com/andarazoroflove/sparc) | none — same set without `ipc.bin` |
| MAME ROM set `sun4_65` | `525-1108-05_1.3_ver_4.bin` — SPARCstation 1+, OBP 1.3, 128 KB |
| [oldsilicon.com Sun ROM archive](https://oldsilicon.com/technologies/sun-rom-images/) | `ss2_v2.9.zip` → `SS2-29.ROM`, saved as `ss2-29.rom` — SPARCstation 2, OBP 2.9, 256 KB, SHA1 `EF26AFAFA2800B8E2E5E994B3A76CA17CE1314B1`; `ssipx_v2.9.zip` → `IPX-29.ROM`, saved as `ipx-29.rom` — SPARCstation IPX, OBP 2.9, 256 KB, SHA1 `7D8832FEA8E299B89E6EC7137FCDE497673C14F8`; `ss1_v2.9.zip` → `SS1V29.ROM`, saved as `ss1v29.rom` — SPARCstation 1, OBP 2.9 per its README, 128 KB, SHA1 `5E95835F1090EA94859BD005757F0E7B5E86181B` (no readable model string in the image, so the model is the README's claim only); `4.40_v2.9.zip` — SPARCstation IPC 2.9, 256 KB, SHA1 `D86D9E958017B3FECDF510D728A3E46A0CE3281D`, not saved (twice the 128 KB the IPC entry expects). The archive does not name where its images came from |

Both GitHub repositories also hold Sun-4m PROMs (`lx.bin`, `ss4.bin`, `ss5.bin`, `ss10_v2.25_rom`,
`ss20_v2.25_rom`, `voyager.bin`) and 512 KB images (`cpu10.bin`, `cpu24.bin`, `lx564.bin`,
`ross225r.bin`, `ss600mp.bin`, `ss5-170.bin`); none of those is a Sun-4c part. Neither has a
SPARCstation 2 PROM; that one comes from the oldsilicon.com archive. Details per image: [`docs/PROM-IMAGES.md`](docs/PROM-IMAGES.md).

Checksums of the files in the user's `Sun4c/Roms` folder (measured 2026-11-16; the user supplies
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
| `sunw,501-1415.bin` | the cgthree card's FCode PROM; no code loads it today | 2,048 | `40ed1f26309a4584a19903f2120cdc44` | `9bef98b2784b6e70167337bb27cd07952b348b5a` |

- `525-1108-05_1.3_ver_4.bin` (SPARCstation 1+): the ROM sources list (kept outside this repository)
  names planetemu.net (`planetemu.net/rom/mame-roms/sun4-65`) and the SunShack boot ROM mirror on
  the Internet Archive (<https://ia600303.us.archive.org/34/items/sunshack_bootroms/bootroms.html>)
  and records this SHA-1. A copy with the same MD5 is in the repository, in the old machine's
  `Emulated.Machines/Sun/Sun4/ROMChips/`.
- `sunw,501-2253.bin`: from <https://github.com/mdehling/tgx-plus-vesa-mod>, file `sun-tgx+.bin`
  (recorded in `docs/PROM-IMAGES.md`).
- `sunw,501-1415.bin`: from `archive.org/download/mame251/cgthree.zip` (recorded in
  `docs/PROM-IMAGES.md`).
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
[`tests/Sun4cMachinePerfTests.cs`](tests/Sun4cMachinePerfTests.cs) and the
machine-local history in [`perf/perf-history.jsonl`](perf/perf-history.jsonl).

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

Every long `[Explicit]` test of this package (a boot, an install, a ROM start-up) writes a Markdown report of its last run, passed or failed, to `Machines\Sun4c\Reports\<test name>.md` in the RetroCore media folder, with its settings, steps, measurements, the reason it passed or failed, and links to its pictures (`Machines\Sun4c\Screenshots\`), recordings and logs. See [OS-Test-Reports.md](../docs/OS-Test-Reports.md).
