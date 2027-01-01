# RetroCore.Chips.Sinclair

📖 **[Read the full API docs on GitHub Pages](https://retrocorelabs.github.io/RetroCore.Chips.Sinclair/)** — auto-generated from the package XML docs by the workflow in `.github/workflows/docs.yml` (lights up after the package moves to its own GitHub repo and Pages is enabled).

Sinclair Research custom silicon for the RetroCore emulator ecosystem.

Currently ships:

- **ULA (Uncommitted Logic Array)** — the Ferranti gate array at the heart of
  the ZX Spectrum. A single chip that does video (256×192 attribute-cell
  colour), the 50 Hz IM 1 interrupt, the keyboard read multiplexer, the
  border-colour latch, and the beeper bit shadow. Implemented as
  `IDisplayChip + IIODevice` (port `$FE`). Two timing variants: `Ula48K`
  (224 T-states/line × 312 lines = 69888 T-states/frame) and `Ula128K`
  (228 × 311 = 70908).

- **Beeper** — the 1-bit speaker found on every Spectrum (and reusable for
  Apple II and other 1-bit sound systems). Converts CPU-rate ON/OFF state
  changes to audio samples with a DC-removal filter. `ISoundChip` — pushes
  samples into a `SoundMixer`.

The 128K's AY-3-8912 sound chip is NOT here — it lives in
`RetroCore.Chips.GeneralInstruments` (the AY-3-8910 lineage)
and is reused by the ZX Spectrum 128 machine.

## Used by

- `RetroCore.Machines.ZXSpectrum`

## License

MIT License — see [LICENSE](LICENSE).

Parts of this package come from [chips](https://github.com/floooh/chips), each under its own licence: see
`THIRD-PARTY-NOTICES.txt`.
