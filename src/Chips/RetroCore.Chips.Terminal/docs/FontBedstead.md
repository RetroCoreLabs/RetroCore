# FontBedstead — provenance & the BBC MODE 7 text-quality fix

This document records **where the teletext font came from**, why it is licence-clean
for an MIT repository, exactly how it was imported, and the before/after of the BBC
Micro MODE 7 display quality it fixes.

## TL;DR

`FontBedstead` (`src/FontBitmaps/FontBedstead.cs`) is the alphanumeric glyph source
for the SAA5050 teletext renderer (`RetroCore.Chips.Mullard/SAA5050.cs`).
Its glyphs are imported from the **public-domain Bedstead font**, a faithful
reproduction of the Mullard SAA5050 teletext character generator that already bakes in
the chip's diagonal **character rounding**. This replaced the previous placeholder,
which used `FontVT100` (a DEC VT100 font, pixel-doubled, no rounding) and made MODE 7
text look blocky.

## The problem

The BBC Micro sign-on / BASIC screen is MODE 7 (teletext), rendered by the SAA5050.
The real chip stores 5×9 glyphs and smooths them — "character rounding" — into a
12×20-ish cell, filling diagonal steps with half-pixels so letters look curved and
smooth. Our SAA5050 logic (control codes, mosaics, colours) was a correct clean-room
implementation, but the **glyph shapes** were borrowed from `FontVT100`:

- wrong typeface (DEC VT100, not teletext), and
- an ~8×10 design **pixel-doubled** to 16×20, so every dot became a hard 2×2 block, and
- **no character rounding** at all.

Result: chunky, square text — visibly worse than emulators like BeebEm, whose MODE 7
text is smooth because BeebEm ships a pre-rounded teletext font (`Teletext.fnt`).

## The font: Bedstead

- **Name:** Bedstead, version **3.261**, file `bedstead-20.bdf`.
- **Author:** Ben Harris (bjh21).
- **Home page:** https://bjh21.me.uk/bedstead/
- **Mirror / tooling:** https://github.com/glxxyz/bedstead (Teletext50)
- **What it is:** a font that reproduces the SAA5050 MODE 7 characters *including the
  character rounding*. It is derived from a 5×9 source matrix that the SAA5050 smooths
  to 10×18; Bedstead extends that smoothing to a clean bitmap/outline.

### Licence — why it is safe in this MIT repo

- The Bedstead author states the original parts of Bedstead are **dedicated to the
  public domain** ("Original parts of Bedstead are now dedicated to the public domain",
  bedstead `NEWS` / the project home page).
- The Teletext50 mirror is released under **CC0-1.0** (public-domain dedication).
- Both are compatible with this repository's **MIT** licence.
- We deliberately did **not** copy BeebEm's `Teletext.fnt`: BeebEm is **GPL-2**, which
  would be incompatible with our MIT licensing. The SAA5050 character ROM itself was
  also avoided (it is the copyrighted Mullard/Philips ROM).

> Note: this is a licensing summary, not legal advice. The upstream public-domain /
> CC0 statements are the authority; the URLs above are the primary sources.

## Exactly how it was imported

The font was downloaded and transcribed mechanically — **no glyph shapes were
hand-drawn or edited**, so the result is a lossless copy of the public-domain data.

1. Downloaded `bedstead-20.bdf` (v3.261) from https://bjh21.me.uk/bedstead/.
2. The BDF cell is **12 wide × 20 tall** (`FONTBOUNDINGBOX 12 20 0 -4`, `DWIDTH 12`),
   and every ASCII glyph (0x20–0x7E) shares that exact geometry — verified, all 95
   present and uniform.
3. Each BDF `BITMAP` row is 4 hex chars = one 16-bit value, **MSB = leftmost pixel** —
   already the exact layout `BitmapFontBase` expects (no bit-reversal needed).
4. Code points **0x20–0x7E** are populated as the SAA5050 **English G0** set (not raw
   ASCII). Most positions match ASCII, but the English national-option slots are
   substituted with the matching Unicode glyph pulled from the same BDF:
   `0x23=£ 0x5B=← 0x5C=½ 0x5D=→ 0x5E=↑ 0x5F=# 0x60=− 0x7B=¼ 0x7C=‖ 0x7D=¾ 0x7E=÷`
   (the ASCII hash relocates to 0x5F). The mapping is per the teletext English
   national-option sub-set (EN 300 706 / SAA5050 UK ROM). 0x00–0x1F are blank; 0x7F is
   the teletext display block (Bedstead `filledbox`, U+25A0).
5. Each row was shifted **right by 2 bits (`>> 2`)** to **centre** the 12-pixel-wide
   glyph inside the 16-pixel cell the renderer advertises (`FontBedstead.Width = 16`),
   keeping an even 16-pixel character pitch. (The SAA5050 framebuffer is 640×500 =
   40×16 × 25×20.)

The transform is trivially reproducible: re-run the `>> 2` shift over a fresh
`bedstead-20.bdf`. The original BDF is **not** committed (it is upstream and
re-downloadable); the committed artifact is the generated `FontBedstead.cs` table.

## What changed in the code

- **New:** `src/FontBitmaps/FontBedstead.cs` — the imported glyph table (128 code
  points × 20 rows; 0x20–0x7E populated).
- **Changed:** `RetroCore.Chips.Mullard/src/SAA5050.cs` —
  `_font` is now `FontBedstead` instead of `FontVT100`; the `<remarks>` that said the
  glyphs reuse VT100 and that character-rounding is "not applied" were corrected (the
  rounding is now pre-baked into the Bedstead shapes). The renderer's 16-wide cell loop
  is unchanged.
- **Tests:** `RetroCore.Chips.Mullard/tests/SAA5050Tests.cs` gains
  `AlphaGlyph_UsesRoundedBedsteadShapes`, which probes the rounded 'C' (top curve lit
  mid-cell, top-left corner dark) to lock the rounded font in. Full suite:
  **Mullard 15/15**, **BBCMicro 134/134** green after the change.

## Done since the initial import

- **Teletext English G0 code points** — the national-option slots (`£`, `←`, `½`, `→`,
  `↑`, `#`@0x5F, `−`, `¼`, `‖`, `¾`, `÷`) are now substituted in (see step 4 above).
  Locked by `EnglishG0_PoundAt0x23_DiffersFromHashAt0x5F`.
- **Double-height MODE 7 text** (codes 0x0C/0x0D) now renders properly — top halves on
  the row with the code, bottom halves on the row below, with the bottom-half row's
  plain cells blanked. Implemented in `SAA5050.cs` (`RenderRow`/`RenderAlpha`/
  `RenderMosaic` + the cross-row `_currentRowBottomHalf`/`_nextRowBottomHalf` walk).
  Locked by `DoubleHeight_TopHalf_StretchesGlyphToCellBottom` and
  `DoubleHeight_NextRowShowsBottomHalf_AndBlanksPlainCells`.

## Also completed

- **0x7F display block (▮)** — now rendered from Bedstead's real `filledbox` (U+25A0)
  glyph. Locked by `BlockChar_0x7F_RendersFilledBlock`.
- **Hold-graphics held-mosaic reset** — the held mosaic is now cleared to a space when a
  control code is processed while not holding, and when an alphanumeric colour code is
  seen (the SAA5050 behaviour, cross-checked against BeebEm `Video.cpp`). Locked by
  `HoldGraphics_HeldMosaicIsResetByInterveningControlCode`.
- **Optional output smoothing** — `FrameSurfaceControl.Smoothing` (host UI) switches the
  surface to bilinear upscaling; default off (crisp), so pixel-art machines are never
  blurred. A host can enable it for the BBC MODE 7 head if desired.

## Remaining / known limitations

- **Other regional G0 sets are intentionally not provided.** The BBC Micro's SAA5050 is
  the **UK English** mask ROM, which is what this font emulates. The German / Swedish /
  Italian / etc. variants were *different chips* (SAA5051, SAA5052, SAA5053, …) that the
  BBC never used, so they are out of scope here. If a future machine needs one, the same
  BDF-import recipe produces it from a different national sub-set table.
- **Hold-graphics + double-height interaction** (the chip's quirk of clearing the held
  mosaic specifically on a height-change code) is not specially modelled beyond the
  general reset above — a rarely-hit corner of a corner.
