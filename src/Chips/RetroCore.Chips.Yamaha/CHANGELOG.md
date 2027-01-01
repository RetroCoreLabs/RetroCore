# Changelog — RetroCore.Chips.Yamaha

## Unreleased

- YM3812: the envelope, phase and noise generators, the tremolo and the vibrato are written new
  from Yamaha's manual and published measurements. The noise is now the full-length 23-bit
  sequence, all envelope steps come from one counter, and every time of Table 3-6 is exact.
- YM3812: the register file, the two timers, the status byte and the IRQ pin, from the
  YM3812 Application Manual (pages 6-10 and 23).
- YM3812: the sound of the nine melody channels: phase generator, the log-sine and exponent
  ROMs, envelope generator (held to the manual's Table 3-6 times), the four waves, key scale
  level (Table 3-5), feedback, FM and parallel connection, vibrato, tremolo, the output format
  of page 22 and the push to the sound mixer.
- YM3812: rhythm mode (bass drum, snare drum, tom tom, top cymbal, high hat with the noise
  generator) and composite sine speech mode (a timer 1 overflow keys every slot on and off).
