# RetroCore.Chips.Amd

AMD chip emulation for the RetroCore NuGet ecosystem. This package
covers AMD silicon used across a wide range of retrocomputing
platforms — primarily the **Am7990 LANCE** (Local Area Network
Controller for Ethernet), the workhorse Ethernet MAC used in Sun
workstations, DECstations, Apple Quadras, and many Unix workstations
of the late 1980s and early 1990s.

## Chips in this package

- **Am7990 LANCE** — Local Area Network Controller for Ethernet.
  10 Mbps Manchester-encoded Ethernet MAC with descriptor-ring DMA,
  16-bit register interface (RAP / RDP), and CSR-driven configuration.
  Bus-master DMA reads transmit descriptors / packet buffers from
  host memory and writes received frames + status back.

## Consumers

- `RetroCore.Machines.Sun3` — Sun-3 / Sun-3x Ethernet.
- `RetroCore.Machines.Sun4c` — SPARCstation IPC / SLC
  / IPX / ELC.
- `RetroCore.Machines.Sun4m` — SPARCstation 5 / 10 /
  20 / LX / Classic.
- Future Mac (Quadra) and DEC (DECstation) machine packages.

## Design notes

The Am7990 is a single, host-bus-neutral chip implementation. Each
consuming machine wraps it with a small platform-specific glue layer
that handles bus endianness, DMA address translation (IOMMU on Sun-4m,
direct on Sun-3), and interrupt routing.

See the [API reference](api/index.md) for the full surface area.

## References

- AMD Am7990 Family Local Area Network Controller for Ethernet
  (LANCE) data sheet (Publication #05698).
- QEMU `hw/net/lance.c` and `hw/net/pcnet.c` — canonical reference
  implementation.
- NetBSD `sys/dev/ic/am7990.c` — authoritative driver source.
- Sibling `RetroCore.Chips.Sun` — Sun-specific glue
  (DMA / SBus wrappers around LANCE on Sun-4c / Sun-4m).
