# Changelog — RetroCore.Chips.NationalSemi

## Unreleased

- DP8390 Network Interface Controller, from National's DP8390D data sheet (July 1995): the
  three register pages, the receive buffer ring (PSTART, PSTOP, BNRY, CURR) with its 4-byte
  header, remote DMA read, write and send packet, transmit at the 10 Mbit/s wire rate, the
  interrupt status and mask bits, the address filter (physical, multicast hash, broadcast,
  promiscuous, monitor), the three tally counters and the three loopback modes.
- `Dp8390EthernetController`: the chip on a machine's Ethernet manager.
- 2026-12-22: the MM58167B real-time clock and the NS16550A / NS16450 UART moved here from the
  package `RetroCore.Chips.NationalSemi`, which no longer exists. Their namespace
  is now `RetroCore.Chips.NationalSemi`; nothing else about them changed.
