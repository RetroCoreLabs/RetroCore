# Mac IIci MMIO Map (ROM analysis + hardware reference)

**CONFIDENCE:** HIGH for Apple-published regions; MEDIUM for ROM's `0x50Fxxxxx` aliases.

---

## Physical regions

| Range | Content |
|-------|---------|
| `0x00000000`–`0x3FFFFFFF` | RAM |
| `0x40000000`–`0x4FFFFFFF` | ROM (512 KB image; reset at `0x4080002A`) |
| `0x50000000`–`0x5FFFFFFF` | I/O (IIci — **no mirroring**) |
| `0x60000000`–`0xF0FFFFFF` | NuBus super-slot |
| `0xF1000000`–`0xFFFFFFFF` | NuBus slot space |

---

## IIci on-board I/O (canonical — no mirror)

| Device | Address | ROM usage |
|--------|---------|-----------|
| VIA1 | `0x50000000` | POST_Test01 probe; RBV/VIA scripts |
| SCC | `0x50004000` | Monitor uses A3 from USP; ChA modem |
| SCSI (NCR5380) | `0x50010000` | Phase 4 init cluster |
| ASC | `0x50014000` | Sound init |
| SWIM | `0x50016000` | Floppy |
| VDAC | `0x50024000` | Video DAC |
| RBV | `0x50026000` | Video/control |
| RBV VRAM | `0x51000000` | Framebuffer |
| Model ID | `0x5FFFFFFC` | Model detection |

---

## Legacy aliases in ROM tables (`0x50F00000` family)

Shared Mac II ROM sources encode:

| Alias | Nominal |
|-------|---------|
| `0x50F00000` | VIA1 |
| `0x50F04000` | SCC |
| `0x50F24000` / `0x50F26000` | RBV (stale in some tables) |

On **real IIci**, these are not mirrored to `0x50000000`; POST_Test01 distinguishes II from IIci by alias behavior.

---

## SCC register access (monitor path)

Indexed by `(disp, A3, D3*1)` where A3 = SCC base, D3 = channel/control index:

| Offset | Register |
|--------|----------|
| `+0x2` | Control (RR0 read / WRn write) |
| `+0x6` | Data (RR8 / WR8) |

(CONFIDENCE: HIGH — `SCC_Poll_ChA_RR0_RxByte`, `SCC_ChA_TxByte_D0`.)

---

## Low memory globals

TBD — Phase 1 VBR self-pointer at `0x00000008` fallback documented in walkthrough. Full low-memory map: **pending**.
