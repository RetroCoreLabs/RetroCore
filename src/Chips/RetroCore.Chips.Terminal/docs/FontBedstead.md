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

## Remaining / known limitations

- **Other regional G0 sets are intentionally not provided.** The BBC Micro's SAA5050 is
  the **UK English** mask ROM, which is what this font emulates. The German / Swedish /
  Italian / etc. variants were *different chips* (SAA5051, SAA5052, SAA5053, …) that the
  BBC never used, so they are out of scope here. If a future machine needs one, the same
  BDF-import recipe produces it from a different national sub-set table.
- **Hold-graphics + double-height interaction** (the chip's quirk of clearing the held
  mosaic specifically on a height-change code) is not specially modelled beyond the
  general reset above — a rarely-hit corner of a corner.
