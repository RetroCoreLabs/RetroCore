# RetroCore.Chips.Yamaha

Yamaha sound chips for the RetroCore emulation framework.

## Ships

### YM3812 (OPL II)

The FM sound chip of the AdLib Music Synthesizer Card and the Sound Blaster: nine
two-operator FM channels (or six plus five rhythm sounds), two timers and an interrupt line.
Built from Yamaha's "YM3812 Application Manual" (catalog LSI-2438124, June 1994).

- `Write(a0, value)`: A0 = 0 writes the register address, A0 = 1 the data.
- `ReadStatus()`: the status byte (IRQ, timer 1 flag, timer 2 flag).
- `Tick()`: one sample period, 72 master clocks; schedule the chip at its master clock / 72.
  Each tick also makes one output sample.
- `OnIrqChanged`: the IRQ pin.
- `ISoundChip`: register the chip with a sound mixer and it pushes its samples at the mixer's
  rate. Give the constructor the board's master clock (default 3.6 MHz, the manual's figure).

The two operator ROMs (log-sine and exponent) are built from the formulas Olli Niemitalo and
Matthew Gambrell read off the chip's die ("OPLx decapsulated", 2008). The envelope generator
is not described in Yamaha's manual; it follows published measurements of the YMF262 and the
YM2413, two chips of the same family, and gives every attack and decay time of the manual's
Table 3-6 (0 dB - 96 dB) to the sample.

## Status

- Done: the register file, the two timers, the status byte, the IRQ pin, and the nine melody
  channels: phase and envelope generators, the four waves, key scale level, feedback, FM and
  parallel connection, vibrato, tremolo, the 13-bit output format and the mixer output.
- Done too: rhythm mode (the five drums on channels 7-9, register BD) and composite sine
  speech mode (timer 1 keys every slot, register 08 D7). How the drums are made is not in
  Yamaha's manual; it follows published measurements of the YMF262 and the YM2413.
