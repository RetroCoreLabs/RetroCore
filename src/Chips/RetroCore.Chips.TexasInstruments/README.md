# RetroCore.Chips.TexasInstruments

Texas Instruments peripheral chips for the RetroCore emulation framework.

## Ships

### SN76489 PSG (Programmable Sound Generator)

A 4-channel sound chip: three independent square-wave **tone** channels and one
**noise** channel (a 15-bit linear-feedback shift register, switchable between
white and periodic noise). Each channel has its own 4-bit **attenuator**
(logarithmic, 2&nbsp;dB per step; `0` = full volume, `0xF` = silence).

Used by the BBC Micro, Sega Master System / Game Gear, ColecoVision, Tandy 1000,
and numerous arcade boards.

- Implements `ISoundChip`: supports both the **pull** path (`Render` — the host
  audio callback asks for stereo frames) and the **push** path (`Tick` →
  `ISoundMixer.PushSample`).
- The internal tone/noise generators run at `inputClock / 16` (250&nbsp;kHz for
  the BBC's 4&nbsp;MHz part); the chip box-averages that grid down to the audio
  rate to suppress aliasing.
- Faithful register write protocol: a **latch** byte (`bit7=1`) selects the
  channel + register and carries the low data nibble; a **data** byte
  (`bit7=0`) supplies the high 6 bits of a 10-bit tone period.

Reference: SN76489AN datasheet; MAME `sn76496.cpp` (constants cross-checked,
clean-room reimplementation).

## License

MIT — see the repository root.

Parts of this package come from [MAME](https://github.com/mamedev/mame), each under its own licence: see
`THIRD-PARTY-NOTICES.txt`.
