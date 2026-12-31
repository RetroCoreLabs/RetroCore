# Changelog — RetroCore.Chips.Creative

## Unreleased

- The registers of the Sound Blaster 2.0 card are shown with their names and bits by the Chip Inspector and the chip commands. A look at the data port or the status
  port takes no byte and clears no interrupt (2026-12-31).

- `SoundBlaster20`: the microphone comparator (P2.5) against `MicrophoneLevel`, so the DSP
  program records; the MIDI port (`MidiByteSent`, `MidiIn`, 31.25 kbaud on RXD); the empty C/MS
  sockets no longer throw (nothing answers there, as on a card from the factory).
- `SoundBlaster20`: the Sound Blaster 2.0 as an ISA card. Creative's DSP 2.02 program runs on
  the MCS-51 core; the board's reset latch, mailboxes, flags, interrupt and DMA request
  flip-flops, DAC, mute pin and a YM3812 are wired as the Snark Barker board file shows. The
  DSP program is loaded through the card's ROM slot `dsp` (file `sbv202.bin`, not shipped;
  `src/eng/scripts/build-sb-dsp-rom.ps1` builds it).
- Tests: the board wiring with small 8051 programs written for the tests, and (explicit, they
  need the DSP program) the real program answering reset, version, identification, forced
  interrupt and playing a DMA block.
