# RetroCore.Chips.Creative

Creative Labs sound cards for the RetroCore emulation framework.

## Sound Blaster 2.0 (ISA card `sb20`)

The card runs Creative's own DSP program, version 2.02, on the emulated Intel 8051 of
`RetroCore.CPU.MCS51`. Nothing of the DSP's behaviour is written in C#: the commands, the
sample timing, the DMA requests and the interrupts all come from the program. Around the 8051
the card has the board's wiring:

- the DSP ports at base + 6h (reset), Ah (read data), Ch (write data and status), Eh (data
  waiting, interrupt acknowledge); A0 is not decoded, so the odd port of each pair does the same;
- the two one-byte mailboxes and their flags on 8051 pins P2.6 and P2.7, the busy pin P3.3;
- the interrupt flip-flop (set by P3.2, cleared by a read of base + Eh) on the IRQ jumper;
- the DMA request flip-flop (set by P3.5) on DMA channel 1, enabled by P3.4;
- the 8-bit DAC on port P1 and the mute pin P2.0, into the machine's sound mixer;
- a YM3812 FM chip (`RetroCore.Chips.Yamaha`) at base + 8h and 388h;
- the microphone comparator on P2.5, which compares the DAC's output with the recorded level
  (`MicrophoneLevel`), so the program's own successive approximation records a sample; the card
  is an `IAudioInputPort`: a host recording device (the `audio.input` command) feeds the level,
  one sample per sample period of the device on the card's own time;
- the 8051's serial port as the MIDI port at 31.25 kbaud: what the program sends raises
  `MidiByteSent`, and `MidiIn` sends a byte onto its receive pin; the card is an `IMidiPort`, so
  the `audio.midi.out` command sends its MIDI OUT to a host MIDI device (Windows);
- the two C/MS sockets at base + 0h-5h, empty as the card left the factory (the chips were sold
  separately), so nothing answers there;
- the 8051 clocked from the board's 12 MHz crystal: one machine cycle a microsecond.

Jumpers: I/O 220h or 240h, IRQ 2, 3, 5 or 7 (default 7), and JP1, the joystick port (default
on). The card also answers at 380h-38Fh, as the board's second address decoder does. With JP1 on
the joystick port answers at 200h-207h: it is the PC game port of `RetroCore.Buses.Isa`
(`PcGamePort`), the same code as the IBM Game Control Adapter, measured on the machine's time
(`IIsaSlot.Nanoseconds`). What is not built fails loudly, and each gap is a row in
`Nuget/BUGS.md` "Sound Blaster 2.0 ..." (the C/MS chips themselves, the microphone amplifier, the
analog side).

### The DSP program is not included

The program is Creative's code. The only public copy is the listing at
https://github.com/schlae/sb-firmware, which carries no licence, so it is not in this
repository. Build the file on your own machine:

```
pwsh src/eng/scripts/build-sb-dsp-rom.ps1
```

The script downloads the listing and the as31 assembler (BSD licence) at fixed commits,
assembles the program, checks it (4096 bytes, MD5 e49590b0d13897cfa5cc8844533922f7) and puts it
in `IsaCards/ROMs/sb20/sbv202.bin` under the RetroCore machines folder, where every PC model
looks for card ROMs. A machine also finds the file in its own ROMs folder (or any folder under
it), or where `--rom:sb20.dsp=PATH` points. Without the file the card is not fitted, and the
machine says which file is missing and how to make it.

### In a PC/AT

`--isa3=sb20` puts the card in slot 3 (`--isa3=sb20,io=240,irq=5` with other jumpers). The
card and an AdLib card (`adlib`) cannot both be fitted: both answer at 388h-389h, and the one in
the higher slot is left out with a message.

Windows 3.11 plays through it with its own "Creative Labs Sound Blaster 1.5" driver (Control
Panel, Drivers, Add, from Windows disks 4 and 5). The driver's setup dialog only marks a port and
an interrupt when SYSTEM.INI already names them, and its buttons cannot be reached with Tab, so
click 220 and 7 with the mouse. The explicit test `PcAtWin311SoundBlasterTests` does this and
records the start sound.

Windows 95's own driver (MSSBLST.DRV and MSSBLST.VXD, from its CD through Add New Hardware) holds
the DSP reset only for the time two port reads take. On the PC/AT boards that is too short until
ISA I/O cycles are timed, and the card then stops with "the DSP reset was held for 1 machine
cycle(s)" (`Nuget/BUGS.md`, the CS4031 ISA I/O row).

## Sources

The sources, with links, are listed at the top of `src/SoundBlaster20.cs`.
