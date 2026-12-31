# Changelog — RetroCore.Chips.RiscV

## Unreleased

- The chip tools show the registers of the CLINT, the PLIC, the clock and the test device as the 32-bit registers they
  are, and the priority of all 31 interrupt sources.

## 0.3.0 — Goldfish RTC time set from the host; chip browser metadata

- `GoldfishRtc.SetTime`: sets the time the guest reads, as a guest write of TIME_HIGH then
  TIME_LOW does; the virt machines' `rtc-base` option uses it. 1 test.
- Register maps for the chip browser (`chip.ports`, `chip.read`, `chip.dump`): `ClintRegister`,
  `PlicRegister`, `GoldfishRtcRegister`, `SiFiveTestRegister`, with the bit enums
  `ClintMsipBits`, `GoldfishRtcEnableBits` and `GoldfishRtcAlarmBits`. Every `[Chip]` now
  names its year.
- `Plic` and `GoldfishRtc`: `PeekByte` no longer has side effects. A peek of a claim register
  shows the source a read would claim and claims nothing; a peek of TIME_LOW shows the time
  and leaves the TIME_HIGH latch. Each chip has one read path with a peek flag. 2 tests.
- `RegisterMapTests`: every map lies inside its chip's window and every register has a
  description. 4 tests.

## 0.2.0 — Goldfish RTC

- `GoldfishRtc`: the RTC on QEMU's virt board, with the register layout of Linux's
  `timer-goldfish.h`. Reading TIME_LOW latches TIME_HIGH; writing TIME_HIGH then TIME_LOW
  sets the time; ALARM_HIGH then ALARM_LOW arms the alarm, which fires once and raises the
  interrupt line when IRQ_ENABLED is set. Time is a nanosecond clock from the machine plus
  an offset; reset keeps it. `NextDeadline` says when `Update` is next due.
- 7 tests.

## 0.1.0 — CLINT, PLIC, SiFive test device

- `Clint`: msip, mtimecmp and mtime for 1 to 4095 harts. mtime is a tick source plus an
  offset, so writing it moves the offset. mtimecmp is 0 at power-on and kept by reset, as
  the ACLINT spec allows and QEMU's virt board does; MTIE is clear after reset, so the high
  MTIP is not taken.
- `Plic`: 1 to 1023 sources, any number of contexts, 3 priority bits. Claim returns the
  pending, enabled source with the highest priority above the threshold, lowest ID on a tie.
  A complete for a source the context has not enabled is ignored. A line that drops before
  its claim withdraws the request.
- `SiFiveTest`: pass, fail with exit code, reset.
- 23 tests: register layout, line levels, deadline, claim order, gateway, enables per
  context.
