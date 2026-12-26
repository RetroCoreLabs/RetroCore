# Prompt: Debug and Fix Sun-3/60 LANCE Ethernet Controller (le0)

## Objective

The Sun-3/60 emulator's onboard LANCE Ethernet controller (`le0`) is not working correctly. Your job is to:

1. **Verify alignment** between our Am7990 LANCE implementation and authoritative source code (SunOS 4.1.4 kernel driver, TME, MAME, QEMU)
2. **Fix any bugs** found in the chip emulation, the Sun-3 wrapper, or the machine integration
3. **Add comprehensive unit tests** covering all LANCE operations
4. **Implement pcap-based host networking** using SharpPcap/npcap so the emulated LANCE can send/receive real Ethernet frames
5. **Verify** the PROM le() boot device probe passes, and SunOS `le0` attaches successfully

---

## Architecture Overview

The LANCE integration has three layers:

```
┌─────────────────────────────────────────────────────────┐
│  MachineSun3Memory.cs  (machine integration)            │
│  - LANCE at OBIO 0x120000, 4 bytes                      │
│  - DMA wired to system RAM (big-endian read/write)      │
│  - Interrupt routed to IPL 3                            │
│  - Clocked every 64 CPU cycles                          │
└──────────┬──────────────────────────────────────────────┘
           │
┌──────────▼──────────────────────────────────────────────┐
│  SunLance.cs  (Sun-3 wrapper)                           │
│  - Big-endian ↔ little-endian byte order conversion     │
│  - MSB latch: Sun CPU writes MSB first (even addr),     │
│    LSB second (odd addr), wrapper feeds Am7990 in LE    │
│  - IRQ edge detection → OnInterrupt event               │
└──────────┬──────────────────────────────────────────────┘
           │
┌──────────▼──────────────────────────────────────────────┐
│  Am7990Lance.cs  (raw AMD Am7990 chip)                  │
│  - CSR0-3 indirect register access via RAP/RDP          │
│  - Init block DMA (24 bytes)                            │
│  - TX/RX descriptor ring processing                     │
│  - Packet transmit/receive with address filtering       │
│  - Loopback support (internal/external)                 │
│  - DMA via DmaIn/DmaOut callbacks                       │
│  - Events: OnPacketTransmit, OnLANCEIRQ                 │
│  - Public: ReceivePacket(byte[], int)                   │
└─────────────────────────────────────────────────────────┘
```

## Key Files

### Our Implementation
| File | Purpose |
|------|---------|
| `Emulated.HW/AMD/LANCE/Am7990/Am2990Lance.cs` | Raw Am7990 chip (~600 lines). CSR registers, init block, TX/RX rings, DMA, interrupts |
| `Emulated.HW/AMD/LANCE/Am7990/Enums.cs` | CSR0 flags, CSR3 flags, mode flags, descriptor flags |
| `Emulated.HW/Sun/Ethernet/Lance/SunLance.cs` | Sun-3 big-endian wrapper (byte-order latch, IRQ routing) |
| `Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs` | Machine integration: LANCE creation (line ~707), DMA wiring, clock (line ~1203), interrupt (line ~1615) |
| `Emulated.Tests.Chips/Am7990LanceTests.cs` | Existing chip-level tests |
| `Emulated.Tests/Ethernet/LancePROMInitTests.cs` | Existing PROM init sequence tests |

### SunOS 4.1.4 Source (READ-ONLY REFERENCE — do NOT modify)
| File | Purpose |
|------|---------|
| `D:\Data\...\sunos-414-source/solaris_112/sys/sunif/if_lereg.h` | Register defs, init block struct, descriptor structs |
| `D:\Data\...\sunos-414-source/solaris_112/sys/sunif/if_le.c` | Kernel LANCE driver (49 KB) — init, TX, RX, interrupt handler |
| `D:\Data\...\sunos-414-source/solaris_112/sys/sunif/if_levar.h` | Driver internal structures |
| `D:\Data\...\sunos-414-source/solaris_112/sys/sunif/le_conf.c` | Driver config |
| `D:\Data\...\sunos-414-source/solaris_112/sys/boot/lib/common/if_le.c` | Boot loader LANCE driver |

Full path prefix: `D:\Data\Torrent2\titor-special_torrent\UNIX-Source-Code\SUN\sunos-414-source`

### Reference Emulators (READ-ONLY REFERENCE)
| File | Purpose |
|------|---------|
| `E:\Dev\Emulators\68k\SUN\tme-0.8\ic\am7990.c` | TME Am7990 (1310+ lines) — authoritative for Sun behavior |
| `E:\Dev\Emulators\mame\src\devices\machine\am79c90.cpp` | MAME Am7990 (876 lines) — clean, well-structured |
| `E:\Dev\Emulators\mame\src\devices\machine\am79c90.h` | MAME Am7990 header |
| `E:\Dev\Emulators\qemu\hw\net\pcnet.c` | QEMU PCNet/LANCE — extensive, handles both 16/32-bit modes |
| `E:\Dev\Emulators\qemu\hw\net\pcnet.h` | QEMU PCNet header |

### Existing Documentation
| File | Purpose |
|------|---------|
| `DOCS/Sun_Ethernet_Plan.md` | Implementation roadmap |
| `DOCS/Sun3_Ethernet_PROM_Init.md` | PROM le_init sequence details |
| `Emulated.HW/AMD/LANCE/Am7990/Docs/Am79C90.pdf` | C-LANCE datasheet |

---

## Critical Technical Details

### Sun-3 LANCE Memory Map
```
OBIO 0x120000 +0: RDP (Register Data Port)  — 16-bit
OBIO 0x120000 +2: RAP (Register Address Port) — 16-bit
Total: 4 bytes mapped
Interrupt: IPL 3
```

### Byte Order — THIS IS CRITICAL
The Sun-3 CPU is MC68020 (big-endian). The Am7990 LANCE uses little-endian 16-bit register access.

**SunLance wrapper handles conversion:**
- Sun CPU writes even address (MSB first), then odd address (LSB)
- Wrapper latches MSB, then feeds Am7990 in LE order: even=LSB, odd=MSB
- Read: swaps Am7990's even(LSB)/odd(MSB) to return even(MSB)/odd(LSB)

**DMA byte order:**
- CSR3 BSWP bit (0x04) is set by SunOS for big-endian DMA
- When BSWP=1, LANCE swaps bytes within each 16-bit DMA word
- In MachineSun3Memory, DMA callbacks already read/write big-endian:
  ```csharp
  DmaIn = pa => (ushort)((_ram.ReadFast(pa) << 8) | _ram.ReadFast(pa + 1))  // BE read
  DmaOut = (pa, val) => { WriteFast(pa, (byte)(val >> 8)); WriteFast(pa+1, (byte)val); }  // BE write
  ```
- **IMPORTANT**: When BSWP is set AND DMA callbacks already do BE access, the net effect must be verified. Check TME's implementation of BSWP to ensure we don't double-swap.

### LANCE Init Block (24 bytes, from SunOS if_lereg.h)
```
Offset  Size  Field
0x00    2     MODE (control bits: PROM, INTL, DRTY, COLL, DTCR, LOOP, DTX, DRX)
0x02    6     PADR (physical MAC address — byte-swapped within word pairs!)
0x08    8     LADRF (logical address filter — 64-bit multicast hash)
0x10    4     RDRA (RX ring: low 16 addr, high 8 addr + RLEN in bits 15:13)
0x14    4     TDRA (TX ring: low 16 addr, high 8 addr + TLEN in bits 15:13)
```

MAC address byte swap (from SunOS):
```
Input:  08:00:20:01:25:5A
Stored: 00 08 01 20 5A 25  (swapped within each 16-bit word)
```

### Descriptor Format (8 bytes each)
```
Word 0: Buffer address low 16 bits
Word 1: [15]=OWN [14]=ERR [13:8]=flags [7:0]=buffer addr high 8 bits
Word 2: Buffer byte count (two's complement, bits 11:0, upper bits = 1)
Word 3: Status/message count
```

### LANCE DMA Address Space
The Am7990 has a 24-bit address bus. On Sun-3:
- LANCE DMA addresses are in the DVMA range (0x0F000000-0x0FFFFFFF)
- The Sun-3 MMU translates DVMA addresses to physical RAM
- Currently, MachineSun3Memory passes DMA addresses directly to RAM — this may need DVMA mapping!
- Check how TME handles DVMA for the LANCE

### SunOS Driver Init Sequence (from if_le.c)
1. `leprobe()` — probe device presence
2. `leattach()` — allocate init block, descriptors, buffers in DVMA memory
3. `leinit()` — STOP, write CSR1/2/3, INIT, wait IDON, STRT
4. `lestart()` — queue packets for TX
5. `leintr()` — interrupt handler: process RINT, TINT, errors
6. `lerecv()` — process received packets from RX ring
7. `leread()` — copy packet data to mbufs

### Known Issues to Investigate
1. **DVMA mapping**: DMA callbacks wire directly to RAM — LANCE DMA should go through DVMA (MMU translation from 0x0Fxxxxxx range)
2. **BSWP interaction**: BSWP=1 + BE DMA callbacks — verify no double-swap
3. **Clock frequency**: LANCE clocked every 64 CPU cycles — is this sufficient for TX/RX ring polling?
4. **Loopback**: PROM runs internal loopback test — existing test has `tint || true` workaround, meaning loopback may not work
5. **Interrupt delivery**: IPL 3 interrupt routing — verify it reaches the CPU correctly
6. **Init block addressing**: CSR1/CSR2 address formation — verify 24-bit address masking
7. **TX ring scanning**: Does Clock() properly poll the TX ring for OWN=1 descriptors?
8. **RX packet injection**: ReceivePacket() path — does it correctly write to RX descriptors via DMA?
9. **Address filtering**: Unicast, broadcast, multicast CRC hash — verify against SunOS expectations

---

## Task Breakdown

### Phase 1: Audit and Fix Am7990 Chip (compare with TME/MAME/SunOS)

Read all four reference implementations carefully. For each of these areas, compare our code against TME (primary), MAME (secondary), and SunOS source:

1. **CSR0 read/write semantics**: Write-1-to-clear bits vs read-only vs read-write. Compare our bitmask handling.
2. **CSR3 BSWP behavior**: How does TME handle BSWP in DMA? Does it swap within the DMA function or expect the bus to handle it?
3. **Init block parsing**: Word-by-word comparison of init block read. Ring address extraction (mask=0xFFFFF8). Ring length extraction (bits 15:13 = 1 << n).
4. **TX ring processing**: OWN bit check, STP/ENP chaining, buffer address formation, DMA read of packet data, descriptor status writeback, TINT generation.
5. **RX ring processing**: OWN bit check, packet data DMA write, STP/ENP marking, MCNT writeback, RINT generation, MISS on no-buffer.
6. **Loopback**: Internal loopback (MODE LOOP+INTL): TX → copy to internal buffer → feed to RX path. External loopback (MODE LOOP without INTL).
7. **Interrupt logic**: INTR flag calculation, INEA gating, edge detection for IRQ output.
8. **Address filtering**: Physical address match, broadcast ff:ff:ff:ff:ff:ff, multicast CRC32 hash into LADRF.
9. **Clock/polling**: How often TME/MAME poll the TX ring. Do they use timers or immediate processing?

### Phase 2: Fix SunLance Wrapper

1. **Byte order verification**: Trace a complete CSR write through SunLance → Am7990 and verify the value arrives correctly.
2. **DMA BSWP interaction**: If BSWP is set and our DMA callbacks already do BE access, we may need to NOT swap in the chip. Check TME's bus routing.
3. **DVMA support**: Verify whether LANCE DMA addresses need MMU translation. In the Sun-3 machine, DVMA is mapped at 0x0F000000-0x0FFFFFFF. The DMA callbacks currently index directly into RAM — this only works if the init block and descriptors are at low physical addresses (not DVMA virtual addresses). SunOS allocates DVMA memory for the LANCE, so the DMA addresses WILL be in the 0x0F000000 range and MUST be MMU-translated.

### Phase 3: Fix Machine Integration

1. **DVMA DMA callbacks**: Replace direct RAM access with DVMA-aware callbacks that translate through the MMU (same pattern used for SCSI DMA in MachineSun3Memory — see ScsiDmaRead/ScsiDmaWrite around line 727).
2. **Clock rate**: Evaluate if 64-cycle tick rate is sufficient or if LANCE needs faster clocking.
3. **IDPROM MAC address**: Verify the LANCE receives the correct MAC from the IDPROM (bytes 2-7 of _idprom[]).
4. **EEPROM le boot device**: Verify PROM can le() boot (probe and init the LANCE) without hanging.

### Phase 4: Comprehensive Unit Tests

Add tests to `Emulated.Tests.Chips/Am7990LanceTests.cs` and `Emulated.Tests/Ethernet/LancePROMInitTests.cs`:

**Chip-level tests:**
- CSR0 write-1-to-clear behavior for all RC bits
- CSR3 BSWP effect on DMA
- Init block: verify all fields parsed correctly (MODE, PADR, LADRF, RDRA, TDRA, ring lengths)
- TX single packet: OWN→transmit→clear OWN→STP+ENP→TINT
- TX chained packet: multiple descriptors with STP...ENP
- TX no OWN: verify no action when OWN=0
- RX single packet: inject via ReceivePacket→descriptor filled→OWN cleared→STP+ENP→RINT
- RX missed: no available descriptors → MISS flag
- RX address filter: unicast match, unicast reject, broadcast accept, multicast CRC hash
- Internal loopback: TX→internal copy→RX with data verification
- Interrupt: INEA enable/disable, multiple pending flags, write-1-to-clear
- STOP resets state
- MERR on DMA failure

**Integration tests:**
- PROM full init sequence (already exists — verify it still passes)
- PROM internal loopback with actual data verification (fix the `tint || true` hack)
- SunOS-style init: STOP→CSR1/2/3→INIT→IDON→clear→STRT→verify RXON/TXON
- SunOS-style TX: set up descriptors, TDMD, verify packet transmitted
- SunOS-style RX: inject packet, verify interrupt and descriptor status
- DVMA address translation: DMA to 0x0F00xxxx → MMU → physical RAM

### Phase 5: Host Network Integration (pcap)

**Goal**: Allow the emulated LANCE to send/receive real Ethernet frames on the host network using npcap/SharpPcap.

**Prerequisites**:
- Install npcap on Windows (https://npcap.com/) — WinPcap API compatible, required for raw packet capture
- Add `SharpPcap` NuGet package to the relevant project (likely `Emulated.HW` or a new `Emulated.Network` project)
- Add `PacketDotNet` NuGet package for packet parsing/construction

**Implementation**:

1. **Create `IEthernetBackend` interface** (in `Emulated.HW/Common/Network/`):
   ```csharp
   public interface IEthernetBackend
   {
       void Start();
       void Stop();
       void SendPacket(byte[] data, int offset, int length);

       delegate void PacketReceivedDelegate(byte[] data, int length);
       event PacketReceivedDelegate OnPacketReceived;

       bool IsActive { get; }
       string Description { get; }
   }
   ```

2. **Create `NullEthernetBackend`** — drops all packets, never receives (for testing/offline mode)

3. **Create `PcapEthernetBackend`** — wraps SharpPcap:
   - Constructor takes interface name or index
   - `Start()` opens the pcap device in promiscuous mode, starts capture thread
   - `SendPacket()` sends raw Ethernet frame via pcap
   - Capture callback filters by our MAC + broadcast + multicast, fires `OnPacketReceived`
   - `Stop()` closes the device
   - Thread-safe: capture runs on background thread, events marshalled appropriately

4. **Wire to LANCE**:
   - `Am7990Lance.OnPacketTransmit += backend.SendPacket`
   - `backend.OnPacketReceived += lance.ReceivePacket`
   - This is the existing event/method pattern — no chip changes needed!

5. **Configuration**:
   - Add to machine config (.ini files): `network_interface = <name or index>`
   - Add CLI option: `--net=<interface>` or `--net=list` to enumerate available interfaces
   - Default: NullEthernetBackend (no network)

6. **Testing**:
   - Unit test: NullEthernetBackend (packets dropped, no crash)
   - Integration test: Wire PcapBackend to LANCE, verify packet round-trip (requires npcap installed)
   - Loopback test: Send ARP request via LANCE, verify it appears on pcap capture

---

## Coding Standards — MUST FOLLOW

- **NO LINQ** — use for loops, manual iteration
- **NO foreach** — use `for (int i = 0; ...)` with indexer
- **NO dynamic** — strong typing only
- **NO closures on hot paths** — the Clock() path is hot
- Use `Span<T>`, `ArrayPool<T>`, `stackalloc` where appropriate for performance
- Use `[Flags] enum` for bit field registers
- Follow member ordering: Fields, Constants, Delegates, Events, Constructors, Properties, Methods
- Use `_camelCase` for private fields, `PascalCase` for public
- Use `Logger.Log()`, never `Console.WriteLine()`
- **NEVER modify existing unit tests** — if they fail after your code changes, your CODE is wrong
- **NEVER use FluentAssertions** — use NUnit `Assert.That()` only
- Always verify builds compile: `powershell -Command "cd E:\Dev\Repos\Ronny\RetroCore; dotnet build"`
- Always run tests: `powershell -Command "cd E:\Dev\Repos\Ronny\RetroCore; dotnet test --filter Category=LANCE"`
- Use PowerShell for all build/test commands (Windows environment)
- Read the full coding standards: `E:\Dev\Repos\Ronny\RetroCore\DOCS\CSharp_Coding_Standards.md`

---

## Verification Checklist

- [ ] All existing Am7990LanceTests pass WITHOUT modification
- [ ] All existing LancePROMInitTests pass WITHOUT modification
- [ ] New chip-level tests pass (CSR, init, TX, RX, loopback, interrupt, address filter)
- [ ] New integration tests pass (PROM sequence, SunOS-style operations, DVMA)
- [ ] PROM le() boot probe completes without hanging
- [ ] SunOS `le0` attaches at boot (check trace log for `le0 at obio`)
- [ ] `dotnet build RetroCore/RetroCore.csproj` succeeds
- [ ] Internal loopback actually works (no `|| true` hacks)
- [ ] DVMA addresses are properly translated through MMU
- [ ] Byte order is correct end-to-end (CPU → SunLance → Am7990 → DMA → RAM)
- [ ] pcap backend compiles and can list host interfaces
- [ ] pcap backend can send/receive packets (with npcap installed)

---

## How to Start

1. Read ALL the reference source files listed above before writing any code
2. Start with the Am7990 chip audit — compare each function against TME's am7990.c
3. Pay special attention to BSWP and DMA byte ordering — this is where most LANCE bugs hide
4. Fix bugs found during audit
5. Add unit tests for each fixed area
6. Then move to SunLance wrapper and DVMA integration
7. Finally implement pcap backend

**CRITICAL**: Be methodical. Read the source. Verify against references. Do NOT guess. If something is unclear, read the SunOS kernel driver — it's the ultimate consumer of this hardware.
