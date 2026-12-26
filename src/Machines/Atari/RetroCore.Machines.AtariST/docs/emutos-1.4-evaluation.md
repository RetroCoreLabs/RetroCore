# EmuTOS 1.4 Evaluation for the RetroCore Atari ST Port

**Date:** 2026-06-12
**Machine:** `RetroCore.Machines.AtariST` (MC68000 Atari ST)
**Author:** porting agent
**Scope:** (a) EmuTOS 1.4 as a legally-redistributable replaceable test ROM, and
(b) EmuTOS source as an open-source oracle for the colour GEM/VDI desktop draw path.

---

## TL;DR — headline findings

1. **EmuTOS 1.4 256 KB `$E00000` ROM obtained and placed.** `etos256uk.img`
   (English **PAL**, matching our 50 Hz / 313-line PAL timing) is installed as
   `C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\AtariST\ROMs\emutos.img`.
   The NTSC English variant is also placed as `emutos-us.img`. The existing
   copyrighted `tos.img` (TOS 2.06) was left untouched.

2. **EmuTOS is GPL v2 → freely redistributable / bundleable.** Confirmed from
   the archive's `doc/license.txt` (full GPL v2 text). Unlike TOS 2.06
   (copyright Atari, **cannot** be shipped), EmuTOS **can** be a bundled default
   that boots out-of-the-box with no copyright issue.

3. **DECISIVE for the colour-desktop bug:** EmuTOS **reproduces the exact same
   colour work-area under-fill** on our emulator that TOS 2.06 shows:
   - **Colour (Shifter low-res, 320×200×16, res=0): 0.5 % screen-RAM fill** (under-filled)
   - **Mono (high-res, 640×400, res=2): 99.8 % fill** (fully painted)

   Two **independent** TOS implementations (Atari TOS 2.06 + GPL EmuTOS 1.4)
   both fill mono and both under-fill colour on our hardware model. **Therefore
   the bug is in OUR hardware emulation — the colour 4-bitplane interleaved
   low-res screen-write path — NOT the TOS image.** This eliminates the
   "TOS-2.06-specific quirk" hypothesis.

---

## 1. Obtaining EmuTOS 1.4

### Download (succeeded)

The SourceForge 1.4 release directory:
<https://sourceforge.net/projects/emutos/files/emutos/1.4/>

Release archives at 1.4 (by ROM size / contents):

| Archive | Contents |
| --- | --- |
| `emutos-192k-1.4.zip` | 192 KB ROMs (`$FC0000`, TOS 1.x layout — ST/STe single-language, no desktop in some) |
| **`emutos-256k-1.4.zip`** | **256 KB ROMs (`$E00000`, TOS 2.x layout — STe / Mega STe; this is the one we want)** |
| `emutos-512k-1.4.zip` | 512 KB ROMs (TT / Falcon, multi-language) |
| `emutos-1024k-1.4.zip` | 1024 KB ROMs (all languages, all machines) |
| `emutos-aranym-1.4.zip` | ARAnyM build |
| `emutos-amiga-1.4.zip`, `emutos-lisa-1.4.zip`, `emutos-m548x-…` | other platforms |
| `emutos-prg-1.4.zip` | RAM-loadable `.prg` (boots from disk under an existing TOS) |
| `emutos-src-1.4.tar.bz2` | full source |

**Direct download URL used (worked, HTTP 200, 2 933 355 bytes):**

```
curl -L -o emutos-256k-1.4.zip \
  "https://downloads.sourceforge.net/project/emutos/emutos/1.4/emutos-256k-1.4.zip"
```

(Alternate equivalent form:
`https://sourceforge.net/projects/emutos/files/emutos/1.4/emutos-256k-1.4.zip/download`)

### The 256 KB `$E00000` ST ROM images inside the archive

The `emutos-256k-1.4.zip` archive contains **one 256 KB `.img` per language**,
all named `etos256<cc>.img` (country code `cc`). Each is exactly **262 144 bytes
(256 KB)** and maps at **`$E00000`** with reset PC **`$E00030`**:

```
etos256ca.img  Catalan (PAL)      etos256no.img  Norwegian (PAL)
etos256cz.img  Czech (PAL)        etos256pl.img  Polish (PAL)
etos256de.img  German (PAL)       etos256ro.img  Romanian (PAL)
etos256es.img  Spanish (PAL)      etos256ru.img  Russian (PAL)
etos256fi.img  Finnish (PAL)      etos256se.img  Swedish (PAL)
etos256fr.img  French (PAL)       etos256sg.img  Swiss German (PAL)
etos256gr.img  Greek (PAL)        etos256tr.img  Turkish (PAL)
etos256hu.img  Hungarian (PAL)    etos256uk.img  English (PAL)   ← chosen primary
etos256it.img  Italian (PAL)      etos256us.img  English (NTSC)  ← alternate
etos256nl.img  Dutch (PAL)
```

**Header verification** (`etos256us.img` / `etos256uk.img`, first 8 bytes):

```
60 2E 02 06   00 E0 00 30
└── BRA.S ┘   └ reset PC = $00E00030 ┘   (longword at offset +4)
```

This matches our `LoadTosRom` 256 KB → `$E00000` install and the verified TOS
2.06 reset PC `$E00030`. Confirmed at runtime: both ROMs reset the CPU to
`0xE00030`.

> **PAL vs NTSC note.** `us` = **NTSC** (60 Hz), `uk` = **PAL** (50 Hz). Our
> machine runs **PAL timing** (`ScanlinesPerFrame = 313`, Shifter at 50 Hz).
> We therefore standardise on **`etos256uk.img` (English PAL)** as the primary
> `emutos.img`; the NTSC `us` image is kept as `emutos-us.img` for comparison.

### Source (succeeded)

```
git clone --depth 1 --branch VERSION_1_4 https://github.com/emutos/emutos
```

Tag `VERSION_1_4` resolved to commit `978e37569bff95841e42675d11fcc6799aad8483`.
Relevant subdirs: `vdi/`, `bios/`, `desk/`, `aes/`.

---

## 2. Licensing — VERDICT: redistributable (GPL v2)

`emutos-256k-1.4/doc/license.txt` contains the verbatim **GNU GENERAL PUBLIC
LICENSE Version 2, June 1991**. `readme.txt` confirms the build's purpose
("EmuTOS — 256 KB versions … desktop features are comparable to Atari TOS 2").

**Verdict:**

- **EmuTOS 1.4 is GPL v2 and freely redistributable.** It may be bundled with
  RetroCore as a default / test ROM, provided we honour GPL v2 (ship/offer the
  corresponding source + the licence text, and keep the ROM image unmodified or
  document modifications). Since we ship it **verbatim** as `emutos.img`, the
  obligation is simply: include `doc/license.txt` and a pointer to the EmuTOS
  source (the SourceForge / GitHub URLs above) alongside the ROM.
- **Contrast — TOS 2.06 (`tos.img`) is copyright Atari and CANNOT be shipped.**
  It must remain a user-supplied file.

This makes EmuTOS the only TOS we can legally include for an out-of-the-box
boot.

---

## 3. Placement + boot test

### Files placed (existing `tos.img` untouched)

```
C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\AtariST\ROMs\
    tos.img        262144   (UNCHANGED — copyrighted Atari TOS 2.06)
    emutos.img     262144   (NEW — copied from etos256uk.img, English PAL)
    emutos-us.img  262144   (NEW — copied from etos256us.img, English NTSC)
```

### Diagnostic test added

`E:\Dev\Repos\Ronny\RetroCore\src\Machines\Atari\RetroCore.Machines.AtariST\tests\AtariSTEmuTosBootDiagnostic.cs`

- `[TestFixture, Explicit]` — not part of the normal suite; run on demand.
- Does **not** edit any production code. It reads the EmuTOS image directly from
  the `ROMs` folder (`emutos.img` → `emutos-us.img` → `etos256uk.img` →
  `etos256us.img`, first match wins) and installs it via the existing public
  `AtariSTMachine.LoadTosRom(byte[])` path — the same install the auto-resolver
  uses for `tos.img`, just with a different file. When no EmuTOS image is
  present it `Assert.Ignore`s (like the TOS-2.06 boot tests).
- Tests:
  - `EmuTos_Color_WorkAreaFill` — boots colour, reports work-area fill %.
  - `EmuTos_Mono_WorkAreaFill` — boots mono (baseline).
  - `EmuTos_Color_Progressive` — fill % at rising instruction counts.
- **Builds warning-clean** (`dotnet build … -c Debug` → `0 Warning(s), 0 Error(s)`).
- Follows repo C# standards: no LINQ, no `foreach`, NUnit `Assert.That`,
  full XML doc comments, block-scoped namespace.

### Boot-test result

Run: `dotnet test … --filter EmuTos_Color_WorkAreaFill|EmuTos_Mono_WorkAreaFill --logger "console;verbosity=detailed"`

EmuTOS reaches a sane reset PC (`$E00030`), advances normally, and renders a
non-blank framebuffer in both monitor modes:

| Mode | Idle PC | res | videoBase | Screen-RAM fill | Verdict |
| --- | --- | --- | --- | --- | --- |
| **Colour** | `0xE082C8` | 0 (low, 320×200×16) | `0x0F8000` | **0.5 %** | **UNDER-FILLED** |
| **Mono** | `0xE08C34` | 2 (high, 640×400) | `0x0F8000` | **99.8 %** | **FILLED** |

Both tests **Passed**. EmuTOS programmed a sensible 16-colour palette
(index 0 = white `0x777`, 1 = red, … 7 = light-grey `0x555`, 15 = black `0x000`)
— the palette/render path is fine; the screen RAM itself is ~99.5 % index-0 in
colour low-res.

**→ EmuTOS reproduces the colour work-area under-fill.** Combined with TOS
2.06's ~8 % colour fill, this is the gold data point: **the bug is in our
hardware emulation, not the TOS image.**

---

## 4. Source mining — the colour work-area fill path

All citations are against the EmuTOS 1.4 source (`VERSION_1_4`,
commit `978e3756`). File paths below are relative to the source root.

### 4.1 Desktop background object — it is a HALFTONE pattern fill, not hollow

The desktop root object is initialised from a template, then its `ob_spec`
(pattern + colour) is overwritten at runtime per plane-count:

`desk/deskapp.c:118-123` — the default desktop/window pattern+colour table:

```c
#define INF_Q1_DEFAULT  (IP_4PATT << 4) | BLACK   /* desktop, 1 plane  */
#define INF_Q3_DEFAULT  (IP_4PATT << 4) | GREEN   /* desktop, 2 planes */
#define INF_Q5_DEFAULT  (IP_4PATT << 4) | GREEN   /* desktop, >2 planes */
```

`desk/deskapp.c:1326-1327` — applied to the desktop root at runtime:

```c
tree->ob_spec = G.g_patcol[n].window | BORDER_TEXT_COLOURS;
G.g_screen[DROOT].ob_spec = G.g_patcol[n].desktop | BORDER_TEXT_COLOURS;
```

So in **colour low-res (>2 planes)** the desktop work area is
`ob_spec = (IP_4PATT << 4) | GREEN` → **pattern index 4 (the standard grey
halftone), inside colour GREEN (palette index 2).** This is a real
**pattern fill**, not `IP_HOLLOW`. (The static template in `desk/deskobj.c:36`
shows `IP_HOLLOW` only as the pre-runtime placeholder; the runtime overwrite
above is authoritative.)

### 4.2 The AES → VDI fill chain

`aes/gemoblib.c` (`ob_draw` G_BOX case) decodes the spec and calls
`gr_rect(icol, ipat, &t)` to fill the work area. `gr_rect`:

`aes/gemgraf.c:547-559`:

```c
void gr_rect(UWORD icolor, UWORD ipattern, GRECT *pt)
{
    WORD fis = FIS_PATTERN;
    if (ipattern == IP_HOLLOW) fis = FIS_HOLLOW;
    else if (ipattern == IP_SOLID) fis = FIS_SOLID;
    vsf_color(icolor);
    bb_fill(MD_REPLACE, fis, ipattern, pt->g_x, pt->g_y, pt->g_w, pt->g_h);
}
```

With `ipattern = IP_4PATT (4)` → `fis = FIS_PATTERN` (a real pattern fill).
`bb_fill` (`aes/gemgraf.c:434-453`) sets the interior style + pattern via
`vsf_interior` / `vsf_style`, loads `ptsin`, and calls **`vr_recfl(ptsin)`** —
the VDI "fill rectangle" entry.

### 4.3 The VDI rectangle fill → the interleaved-plane software blitter

`vdi/vdi_fill.c:293` — `vdi_vr_recfl()` → `draw_rect(vwk, &rect, fill_color)`.

The inner loop that actually writes screen RAM for indexed-colour modes is the
software blitter `swblit_rect_common()` in `vdi/vdi_line.c:575-784`. The
replace-mode core (`vdi/vdi_line.c:744-783`):

```c
for (y = rect->y1; y <= rect->y2; y++, b.addr += yinc) {
    int patind = patmsk & y;            /* pattern row from Y          */
    for (plane = 0, color = attr->color; plane < vplanes; plane++, color>>=1, b.addr++) {
        UWORD pattern = (color & 0x0001) ? attr->patptr[patind] : 0x0000;
        /* left mask word */
        data = *work & ~b.leftmask;  data |= pattern & b.leftmask;  *work = data;
        work += vplanes;
        /* centre: write `pattern` to each 16-px column, stride 2*vplanes bytes */
        __asm("1: move.w %2,(%1)\n adda.w %3,%1\n dbra %0,1b"
              : "+d"(n),"+a"(work) : "r"(pattern), "r"(2*vplanes) : "memory","cc");
        /* right mask word */
        if (b.rightmask) { data = *work & ~b.rightmask; data |= pattern & b.rightmask; *work = data; }
    }
}
```

Key facts:
- Outer loop = **scanlines**; for each scanline an inner loop over **planes 0→3**.
- For colour index *c*, plane *p* gets the **halftone pattern** word when
  `(c >> p) & 1`, else **`0x0000`**. (For desktop GREEN = palette index 2 =
  binary `0010` → only **plane 1** carries the pattern; planes 0/2/3 get 0.)
- The centre inner loop steps the destination pointer by **`2*vplanes`** bytes
  (= 8 bytes in low-res) per 16-pixel column — i.e. it skips the other 3 planes'
  words, writing only its own plane's word in each interleaved 4-word group.

### 4.4 Interleaved addressing for ST low-res

`vdi/vdi_misc.c:156-177` — `get_start_addr(x,y)`:

```c
WORD x2 = x & 0xfff0;                  /* align to 16-px group        */
addr  = v_bas_ad;                      /* screen base                 */
addr += x2 >> v_planes_shift;          /* low-res: shift 2 → word off */
addr += muls(y, v_lin_wr);             /* y * bytes-per-line (160)    */
```

`vdi/vdi_line.c:578-579` (in `swblit_rect_common`):

```c
const int vplanes = v_planes;                  /* 4 in ST low-res     */
const int yinc    = (v_lin_wr>>1) - vplanes;   /* (80)-4 = 76 words(*) */
```

Per-plane horizontal stride = `vplanes` words (skip the other 3 planes' words).

### 4.5 Shifter resolution + palette

`bios/screen.c:1270-1316` selects the Shifter register (ST: `0xffff8260`,
2 low bits = resolution; **ST low = 0**, mono high = 2). Palette is the default
16-colour table (`bios/screen.c:53-70`, index 7 = light grey `RGB_LTGRAY` =
`0x0555`) written to `0xff8240+`. Our runtime probe confirms EmuTOS programmed
exactly this palette and set `res=0` (low) for colour / `res=2` (high) for mono.

### 4.6 Exact correct colour work-area fill write pattern

For a **320×200 low-res** work-area fill (the desktop background), a correct
fill produces, **per visible scanline**:

- **80 words per line** total (320 px / 16 px-per-group × 4 planes = 20 columns
  × 4 planes = 80 words = 160 bytes), laid out **interleaved**:
  `[P0 P1 P2 P3] [P0 P1 P2 P3] … ×20`.
- For each of the 4 planes, the blitter writes **20 sixteen-bit words** at a
  **stride of 8 bytes** (4 planes × 2 bytes), so each plane's 20 words land in
  its own slot of the 4-word interleave group.
- The **pattern (halftone) word** is written to plane *p* only when the fill
  colour's bit *p* is set; other planes get `0x0000`. For the desktop GREEN
  (index 2 = `0010`) halftone, **only plane 1** carries the `IP_4PATT` halftone
  word on each line; planes 0/2/3 are zeroed.
- Line stride: after all 4 planes of a column-row, advance by `v_lin_wr` (160
  bytes) to the next scanline's plane-0 word.

So across the full work area there should be **on the order of
80 words/line × ~180 visible lines ≈ 14 400 word writes** into screen RAM at
`videoBase` (`0x0F8000`), of which the plane-1 words carry the halftone and the
rest are zero-fills that still *touch* their words.

**Our emulator's colour screen RAM is ~99.5 % index-0** (0.5 % non-zero) — i.e.
those plane writes are **not reaching screen RAM** the way they do in mono. The
diff to hunt:

- The interleaved 4-plane write addressing (`get_start_addr` shift by
  `v_planes_shift=2`, per-plane stride `vplanes`, the `2*vplanes`-byte centre
  stride) vs. how our Shifter/RAM model lays out / fast-paths low-res writes.
- Whether our colour-mode RAM write path swallows or mis-strides the
  interleaved plane words (the mono single-plane path works, so the regression
  is specific to the multi-plane interleave). See the note in MEMORY about
  `useFastPath:false` when a chip shares RAM address space — the colour video
  base `0x0F8000` is in main RAM, and the VDI writes go through the CPU→RAM
  path, so this is a CPU/RAM-write or Shifter-readback-interleave issue, **not**
  a palette or render issue (the render path is proven by the 99.8 % mono fill
  and the correct palette).

---

## 5. Recommendation

**Yes — EmuTOS 1.4 is a viable replaceable test ROM for our ST**, and should be
documented as an **optional, bundleable default** in the machine's `ROMs`
folder.

**Pros:**
- **GPL v2 → legally shippable.** Could be a bundled default so `machine.start
  atarist` boots out-of-the-box with no copyright exposure (TOS 2.06 cannot).
- **Open-source oracle.** The VDI/AES/desktop draw path is readable; it already
  pinned down the exact colour fill write pattern (§4) to diff against.
- **Same `$E00000` / `$E00030` layout** as TOS 2.06 → drops straight into
  `LoadTosRom` with zero machine-code change.
- Desktop "comparable to Atari TOS 2", smaller/simpler, actively maintained.

**Cons:**
- Not 100 % TOS-2.06-compatible (its own desktop, slightly different code paths;
  some TT/Falcon hardware unsupported — irrelevant for a plain ST).
- Different idle PC / internals than TOS 2.06, so boot-progress anchor tests
  written against TOS-2.06 ROM offsets do **not** transfer (EmuTOS idle PC
  `0xE082C8` colour / `0xE08C34` mono).

**Standardise on:** **`etos256uk.img` (English, 256 KB, PAL)** placed as
`emutos.img`. Rationale: English UI + **PAL** timing matches our 50 Hz /
313-line machine. Keep `etos256us.img` (NTSC) as a secondary for NTSC checks.

**DONE (2026-06-13):** EmuTOS is now the **default** ROM family. The catalogue
(parameterless) ctor calls `AutoResolveDefaultRom(AtariSTRom.EmuTos)`, which
tries `emutos.img` / `etos256us.img` / `etos256uk.img` / `etos256.img` first and
falls back to the original Atari TOS names (`tos.img` / `tos206.img` / …) so the
machine still boots whatever the user has. `machine.start atarist` therefore
boots the bundled GPL EmuTOS out of the box; `machine.start atarist --args
"--rom=tos"` boots an original Atari TOS image from the same ROMs folder
(`AtariSTMachine.SelectRom` re-resolves, reinstalls, and resets). Ship
`doc/license.txt` + the EmuTOS source URL beside the ROM to satisfy GPL v2.

---

## Appendix — reproduction commands

```powershell
# Download + extract (Git Bash):
curl -L -o emutos-256k-1.4.zip \
  "https://downloads.sourceforge.net/project/emutos/emutos/1.4/emutos-256k-1.4.zip"
unzip emutos-256k-1.4.zip

# Place (PowerShell):
Copy-Item etos256uk.img "C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\AtariST\ROMs\emutos.img"
Copy-Item etos256us.img "C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\AtariST\ROMs\emutos-us.img"

# Source:
git clone --depth 1 --branch VERSION_1_4 https://github.com/emutos/emutos

# Boot diagnostic:
dotnet test src\Machines\Atari\RetroCore.Machines.AtariST\tests\RetroCore.Machines.AtariST.Tests.csproj `
  --filter "FullyQualifiedName~AtariSTEmuTosBootDiagnostic" `
  --logger "console;verbosity=detailed"
```
