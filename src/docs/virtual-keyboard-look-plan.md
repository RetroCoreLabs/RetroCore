# On-screen keyboards: draw them like the real ones - plan

**Next:** nothing yet. Wait until the ND-100 move into this repository is finished and Ronny says
go, then start at step 1.

Ronny likes how RetroTerm draws its IBM keyboards and wants RetroCore's on-screen keyboards to look
as good. How keyboards are defined and how a press reaches the machine is described in
[virtual-keyboard-architecture.md](virtual-keyboard-architecture.md); this page is only about the look.

## Decided (Ronny, 2026-12-27)

- No code changes until the ND-100 move is done.
- Every machine gets the colours of its own real keyboard, from a photo or manual of that exact
  keyboard. No shared colour set. A keyboard with no source yet keeps the look it has now.
- RetroTerm draws its Tandberg keyboard with separate code, but that code is a source for the colours.

A rule carried over from RetroTerm: key positions and printed text also come only from a source for
that keyboard, never from another keyboard.

## What is there today

RetroCore already describes a keyboard as data: sections, keys sized in key units, printed text,
lamps and what each key sends (`Core/RetroCore.Abstractions/src/Input/`). RetroTerm does the same with
its own types. RetroCore's types stay; the difference is in the drawing
(`Apps/RetroCore.Desktop/Controls/VirtualKeyboardControl.cs`):

| | RetroTerm | RetroCore |
|---|---|---|
| Key colour | the real keyboard's | the window theme's button colour; only `ColorKey` "function" (red) and "break" (black) have their own |
| Printed text | measured, made smaller until it fits | fixed sizes and offsets |
| Text colour | dark on light keys, light on dark keys | light grey unless the text has its own colour |
| Arrows, padlock and so on | drawn as shapes | text characters |
| L-shaped Return key | yes | no |
| Lamp in a key | placed anywhere in the key | always top right |

## RetroTerm files to learn from

Paths are in the RetroTerm repository.

| File | What it shows |
|---|---|
| `src/RetroTerm.Desktop/Controls/DescribedKeyboardView.cs` | the IBM drawing: text layout, shapes, L-shaped key, choice of light or dark text |
| `src/RetroTerm.Core/Terminal/Input/Keyboards/KeyboardDescription.cs` | the data behind it |
| `src/RetroTerm.Ibm3270/Ibm3270Keyboards.cs` | how a real keyboard is written down as a list |
| `src/tests/RetroTerm.Tests/Avalonia/DescribedKeyboardViewTests.cs` | tests that measure what is drawn |
| `src/RetroTerm.Core/Terminal/Emulators/TDV/TDV2200KeyVisualRegistry.cs` | Tandberg: colour, position and size of each key |
| `src/RetroTerm.Desktop/Controls/VirtualKeyboardPanel.axaml.cs` | Tandberg: the shades and the round key tops |
| `docs/spec/TDV2200/kbd-ND246-1.jpeg`, `kbd-ND246-2.jpeg` | photos of the real ND 246 keyboard, English and Norwegian |
| `src/tests/RetroTerm.Tests/Avalonia/images/rendered/` | pictures of the result |

## Steps

### 1. The drawing

In `VirtualKeyboardControl.cs`:

- Measure each printed text and make it smaller until it fits its key and touches no other text.
- Dark text on light keys, light text on dark keys.
- Draw arrows and other symbols as shapes.
- Add round key tops and L-shaped keys, and let a lamp sit where the real one sits.
- Must keep working: names on hover, lamps, a key lighting up when its PC key is pressed, latched
  Shift and Ctrl, text above and below a key (ZX Spectrum), the C64's graphic characters.
  `VirtualKeyboardKeyNameTests` finds keys as `Button` controls, so drawing the whole keyboard in one
  control instead would mean changing that test too.

### 2. Colours as data

- Each keyboard lists its own colours, with the source named beside them. `KeyDefinition.ColorKey`
  exists and is the natural place to hang them on.
- These are the hardware's colours, so they do not follow the window theme.
- A keyboard with no list looks as it does now.

### 3. Tandberg TDV 2200 (keyboard 4580, layout 965313)

This is the keyboard in the ND 246 photos. The key names of layout 965313 (listed in the machine's
`tests/Tdv2200SpecGenerator.cs`) match the Norwegian photo: MERK, FELT, AVSN, SETN, ORD, LOKAL, STRYK, KOPI,
FLYTT, FUNK, SKRIV, HJELP, SLUTT, ANGRE. Both programs use the same position names, so colours copy
across by position:

| Colour | Positions |
|---|---|
| Orange | G0, G9-G13, G47-G49, G51-G54, F47-F49, F51-F54, E13, E14, E47-E49, E51-E54, D99, D13, D48, C99, C13 |
| Brown | G1-G8, G14, D47, D49, C47-C49, B47-B49, A47-A49 |
| Off-white | every other key on the photo |

RetroTerm's shades (red, green, blue):

| | Key square | Round top | Edge of top |
|---|---|---|---|
| Off-white | 235, 235, 225 | 245, 245, 240 | 195, 195, 190 |
| Orange | 210, 160, 70 | 230, 195, 120 | 180, 140, 60 |
| Brown | 140, 95, 55 | 170, 130, 85 | 120, 80, 45 |

The two photos are lit so differently that neither gives an exact shade; use RetroTerm's.

Also in this step, in `Tdv4580KeyboardLayout.cs`:

- Real key widths and the tall Return and ENTER keys. Every key is one unit today.
- The name on every key. Keys without a typewriter character show a hex code today.
- The CAPS and LOCK lamps go inside their keys, at the left edge, where the photo shows them. They are
  drawn below the keyboard today. The photo shows them unlit, so their lit colour is still not known.
- Positions A50, B50, C50, D50, E50, F50 and G50 are in the ROM table with no name and are not on the
  photographed keyboard. Decide how to show the ones that send a code.

The TDV-2215 keyboard (layout 129903) is a different one, with other key names and a wider keypad. Do
not give it these colours. `TdvKeyboardLayout.cs` says its shapes came from a photo; find that photo
first.

### 4. The other machines, one at a time

Find the source first, then the colours. No photos have been looked for yet.

| Keyboard | Layout comes from |
|---|---|
| Commodore 64 | `C64KeyboardMatrix.cs` |
| Commodore 128 | `C128KeyboardMatrix.cs` |
| BBC Micro | `BbcKeyboardMatrix.cs` (function keys already red; no source named for the shade) |
| ZX Spectrum | `ZXSpectrumKeyboard.cs` (printed text already coloured; no source named for the shades) |
| Apple II, Apple //e | `AppleKeyboards.cs` |
| Commodore LCD | the key matrix, in `CommodoreLcdKeyboard.cs` |
| Dragon 32 and 64, CoCo 1/2 and 3, TIKI-100 | built from the key matrix; check key positions against the photo too |

### 5. The browser version

`Apps/RetroCore.Web/Pages/Home.razor` draws keyboards with its own code and needs the same colours.

It also places keys by their own row and column only and never adds the section's origin. A layout with
several sections, such as the TDV-2215 with its editing keys and keypad, should therefore draw them on
top of the main keys. This was read in the code, not seen running: run it first, then fix it.

### 6. Tests, with each step

- Every printed text fits inside its key and touches no other text, for every keyboard.
- No two keys overlap.
- Each key has the colour its keyboard lists.
- A saved picture of each keyboard, for Ronny to look at.
