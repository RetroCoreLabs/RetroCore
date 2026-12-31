# Changelog — RetroCore.Chips.NationalSemi

## Unreleased

- NS16550: the registers behind the line control register's bank bit (divisor, interrupt enable, FIFO control) are
  shown by name whichever bank the program has chosen.
- MM58167B: looking at a counter shows the time up to the last access and changes nothing in the chip.
- MM58167B: the status bit (register 14H) tells that the 1 kHz clock came during or after a counter read.
- MM58167B: its 56 bits of RAM can be kept in a file by the machine (`IBatteryBackedMemory`).
- MM58167B: counts on from the time the guest writes, and shows thousandths when it is read often. It
  runs from its 32.768 kHz crystal and needs no scheduler call while nobody reads it.
- DP8390 Network Interface Controller, from National's DP8390D data sheet (July 1995): the
  three register pages, the receive buffer ring (PSTART, PSTOP, BNRY, CURR) with its 4-byte
  header, remote DMA read, write and send packet, transmit at the 10 Mbit/s wire rate, the
  interrupt status and mask bits, the address filter (physical, multicast hash, broadcast,
  promiscuous, monitor), the three tally counters and the three loopback modes.
- `Dp8390EthernetController`: the chip on a machine's Ethernet manager.
- 2026-12-22: the MM58167B real-time clock and the NS16550A / NS16450 UART moved here from the
  package `RetroCore.Chips.NationalSemi`, which no longer exists. Their namespace
  is now `RetroCore.Chips.NationalSemi`; nothing else about them changed.
