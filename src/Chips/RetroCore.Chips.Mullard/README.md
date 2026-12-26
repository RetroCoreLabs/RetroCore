# RetroCore.Chips.Mullard

Mullard / Philips custom silicon for the RetroCore emulation framework.

## Ships

### SAA5050 Teletext Character Generator

The chip that renders the BBC Micro's **MODE 7** (and any other CCIR teletext
display): a 40&times;25 grid of 7-bit character codes turned into an ARGB
framebuffer.

- **Control codes** `0x00`&ndash;`0x1F`: alphanumeric + graphics colours,
  flash/steady, normal/double height, conceal, contiguous/separated graphics,
  black/new background, hold/release graphics &mdash; with the correct
  *set-at* vs *set-after* timing.
- **Block mosaic graphics**: displayable codes with bit 5 set become 2&times;3
  block mosaics built from the data bits (contiguous or separated).
- **8 teletext colours** (3-bit RGB primaries).
- **Hold graphics**: control codes display the last mosaic instead of a space.

A `DisplayChipBase` &mdash; the machine feeds it the teletext screen RAM (via a
read callback, like the MC6847 VDG) and pulls an ARGB framebuffer.
`ReadTextScreen()` reads the same 40&times;25 codes back as text (control codes as spaces,
mosaics as `?`) for `machine.screen.text`.

The teletext *logic* (control parsing, mosaics, character rounding) is a
clean-room reimplementation (behaviour cross-checked against MAME
`saa5050.cpp`; no code or ROM copied). The alphanumeric **glyph shapes** reuse
the in-repo MIT `FontVT100` rather than copying the copyrighted SAA5050
character ROM.

#### ROM

No SAA5050 character ROM is used or needed. The sentence above is out of date on one point: the
glyphs now come from `FontBedstead` in `RetroCore.Chips.Terminal`, not `FontVT100`.
That is the Bedstead font 3.261 by Ben Harris (<https://bjh21.me.uk/bedstead/>, mirror
<https://github.com/glxxyz/bedstead>), public domain (mirror: CC0-1.0); see that package's
`docs/FontBedstead.md`.

## License

MIT — see the repository root.
