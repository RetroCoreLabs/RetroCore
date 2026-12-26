# RetroCore.Chips.Sinclair

Sinclair Research custom silicon for the RetroCoreLabs RetroCore ecosystem.

## Chips

- **ULA (Uncommitted Logic Array)** — the Ferranti gate array at the heart of
  the ZX Spectrum. A single chip that does video (256x192 attribute-cell
  colour), the 50 Hz IM 1 interrupt, the keyboard read multiplexer, the
  border-colour latch, and the beeper bit shadow. Implemented as
  `IDisplayChip + IIODevice` on port `$FE`.
- **Beeper** — the 1-bit speaker found on every Spectrum (and reusable for the
  Apple II and other 1-bit speaker systems). Converts CPU-rate ON/OFF state
  changes to audio samples with a DC-removal filter. `ISoundChip` — pushes
  samples into a `SoundMixer`.

## Timing variants

- **`Ula48K`** — 224 T-states/line x 312 lines = 69888 T-states/frame.
- **`Ula128K`** — 228 T-states/line x 311 lines = 70908 T-states/frame.

The 128K's AY-3-8912 sound chip is **not** here — it lives in
`RetroCore.Chips.GeneralInstruments` (the AY-3-8910 lineage) and
is reused by the ZX Spectrum 128 machine.

## Used by

- `RetroCore.Machines.ZXSpectrum`

See the [API reference](api/index.md) for the full surface area.

## References

- ULA / contended-memory timing: <https://sinclair.wiki.zxnet.co.uk/wiki/Contended_memory>
- ZX Spectrum hardware reference: <https://worldofspectrum.org/faq/reference/48kreference.htm>
