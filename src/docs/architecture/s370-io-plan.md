# System/360 and System/370 I/O plan: console, disks, booting an operating system

Every step of this plan is built: the interruption system, the channel subsystem
(`RetroCore.Buses.S370Channel`), the consoles, 3270s, disks, tapes and unit record devices on the
device list, and the real IPL. TK5 (MVS 3.8J) boots to "system initialization complete". What is
still to do is in `src/Machines/Ibm/RetroCore.Machines.S370/TODO.md` and the package READMEs.

**Goal:** boot **MVS 3.8J**, the free public-domain IBM operating system for the System/370
(confirmed by Ronny, 2026-12-01).

The IBM manuals are the authority: GA22-7000-4 (System/370 Principles of Operation),
GA22-6821-8 (System/360 Principles of Operation), and the channel-to-device and device manuals
named per step. Other emulators' code may be read as a spec only.

## Channel program rules (GA22-7000-4 pages 212-215)

Kept here as a short reference; the channel package follows them.

- command code: low two bits (or four when those are 00) tell the channel the operation:
  xxxx0000 invalid (program check), mmmm0100 sense, xxxx1000 TIC, mmmm1100 read backward,
  mmmmmm01 write, mmmmmm10 read, mmmmmm11 control; during data chaining the code is
  ignored unless it is a TIC;
- count zero (except TIC) is a program check; in the first CCW it is reported by SIO;
- read backward stores in descending addresses; skip suppresses storing (and its address
  checks) on read, read backward and sense;
- chaining goes to CCW address + 8; status modifier with device end skips to + 16;
- the end-of-count table (page 214): CD set chains data; otherwise CC set chains commands
  on device end when status is only DE, DE+SM, DE+CE, DE+CE+SM and incorrect length is
  absent or suppressed by SLI; any unusual condition ends the chain with an interruption;
  incorrect length is indicated unless SLI is set (and CD is zero);
- an immediate operation (channel end at initial selection) in the first CCW with no
  chaining ends SIO with CC 1 and the status part of the CSW stored;
- a TIC cannot follow a TIC and cannot be first; its CD/CC flags are ignored and chaining
  type carries through it.
