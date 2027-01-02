# RetroCore.Chips.Sinclair

📖 **[Read the full API docs on GitHub Pages](https://retrocorelabs.github.io/RetroCore.Chips.Sinclair/)** — auto-generated from the package XML docs by the workflow in `.github/workflows/docs.yml` (lights up after the package moves to its own GitHub repo and Pages is enabled).

Sinclair Research custom silicon for the RetroCore emulator ecosystem.

Currently ships:

- **ULA (Uncommitted Logic Array)** — the Ferranti gate array at the heart of
  the ZX Spectrum. A single chip that does video (256×192 attribute-cell
  colour), the border, the 50 Hz interrupt, the keyboard and port `$FE` with
  its tape and loudspeaker bits. It works T-state by T-state and draws as the
  beam moves, so border stripes, multicolour and a screen switch in the middle
  of a picture are shown. `UlaContention` calculates how long the processor
  has to wait for the picture memory. Implemented as
  `IDisplayChip + IIODevice` (port `$FE`). Three variants: `Ula48K`
  (224 T-states/line × 312 lines = 69888 T-states/frame), `Ula128K`
  (228 × 311 = 70908) and `GateArray40077`, the gate array of the +2A and
  the +3: the times of the 128K, its own waits (1, 0, 7, 6, 5, 4, 3, 2 from
  T-state 14365, for the banks 4 to 7, at the start of a memory cycle only),
  255 on the data bus for a port that no device answers, and bit 6 of port
  `$FE` from the tape alone.

- **Beeper** — the sound pin of the ULA with what it drives: the loudspeaker of
  the 48K, or the television sound of the 128. Takes the loudspeaker bit and the
  cassette bit of port `$FE`, and pushes samples into a `SoundMixer`.

The 128K's AY-3-8912 sound chip is NOT here — it lives in
`RetroCore.Chips.GeneralInstruments` (the AY-3-8910 lineage)
and is reused by the ZX Spectrum 128 machine.

## Used by

- `RetroCore.Machines.ZXSpectrum`

## License

MIT License — see [LICENSE](LICENSE).
