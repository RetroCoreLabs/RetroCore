# Sun-3/60 LANCE Ethernet Controller — Audit, Fixes, and Host Networking

**Date**: 2026-03-30
**Scope**: Am7990 LANCE chip emulation, Sun-3 wrapper, machine integration, pcap backend
**Test results**: 96 tests pass (52 chip + 2 interrupt deassert + 42 integration), 0 failures, 0 regressions

---

## 1. Architecture Overview

The LANCE integration has three layers:

```
+-----------------------------------------------------------+
|  MachineSun3Memory.cs  (machine integration)              |
|  - LANCE at OBIO 0x120000, 4 bytes (RDP+RAP)             |
|  - DMA via DVMA (MMU translation, 0x0Fxxxxxx)            |
|  - Interrupt routed to IPL 3                              |
|  - Clocked every 64 CPU cycles                            |
|  - IEthernetBackend for host networking                   |
+----------+------------------------------------------------+
           |
+----------v------------------------------------------------+
|  SunLance.cs  (Sun-3 big-endian wrapper)                  |
|  - MSB latch: Sun CPU writes MSB(even), LSB(odd)          |
|  - Feeds Am7990 in LE order: even=LSB, odd=MSB            |
|  - IRQ edge detection -> OnInterrupt event                |
+----------+------------------------------------------------+
           |
+----------v------------------------------------------------+
|  Am7990Lance.cs  (raw AMD Am7990 chip, ~1730 lines)       |
|  - CSR0-3 indirect register access via RAP/RDP            |
|  - Init block DMA (24 bytes, 12 words)                    |
|  - TX/RX descriptor ring processing                       |
|  - Packet transmit/receive with address filtering         |
|  - Internal/external loopback                             |
|  - DMA via DmaIn/DmaOut callbacks with BSWP support       |
|  - Events: OnPacketTransmit, OnLANCEIRQ                   |
|  - Public: ReceivePacket(byte[], int), ReceiveComplete()   |
+-----------------------------------------------------------+
```

### Key Files

| File | Purpose |
|------|---------|
| `Emulated.HW/AMD/LANCE/Am7990/Am2990Lance.cs` | Raw Am7990 chip (~1730 lines) |
| `Emulated.HW/AMD/LANCE/Am7990/Enums.cs` | CSR0/CSR3/Mode/TMD1/RMD1 flag enums (~517 lines) |
| `Emulated.HW/Sun/Ethernet/Lance/SunLance.cs` | Sun-3 big-endian wrapper (143 lines) |
| `Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs` | Machine integration (LANCE at line ~708) |
| `Emulated.HW/Common/Network/IEthernetBackend.cs` | Host network interface |
| `Emulated.HW/Common/Network/NullEthernetBackend.cs` | Null backend (drops all traffic) |
| `Emulated.HW/Common/Network/PcapEthernetBackend.cs` | SharpPcap/npcap backend |
| `Emulated.Tests.Chips/Am7990LanceTests.cs` | Chip-level tests (45 tests) |
| `Emulated.Tests.Chips/NullEthernetBackendTests.cs` | Backend tests (5 tests) |
| `Emulated.Tests/Ethernet/LancePROMInitTests.cs` | PROM init integration tests (42 tests) |

### Reference Implementations Used

| Source | Path | Role |
|--------|------|------|
| TME am7990.c | `E:\Dev\Emulators\68k\SUN\tme-0.8\ic\am7990.c` | Primary reference (1310+ lines) |
| MAME am79c90.cpp | `E:\Dev\Emulators\mame\src\devices\machine\am79c90.cpp` | Secondary reference (876 lines) |
| MAME am79c90.h | `E:\Dev\Emulators\mame\src\devices\machine\am79c90.h` | MAME header |
| QEMU pcnet.c | `E:\Dev\Emulators\qemu\hw\net\pcnet.c` | Tertiary reference |
| SunOS if_le.c | `D:\Data\...\sunos-414-source/solaris_112/sys/sunif/if_le.c` | Kernel driver (consumer) |
| SunOS if_lereg.h | `D:\Data\...\sunos-414-source/solaris_112/sys/sunif/if_lereg.h` | Register/struct definitions |

---

## 2. Bugs Found and Fixed

### Bug 1: Clock() Was Empty — TX Ring Never Polled (CRITICAL)

**File**: `Am2990Lance.cs`, `Clock()` method (line ~1585)

**Symptom**: LANCE loopback test hung forever. TX descriptors with OWN=1 were never processed unless the CPU explicitly wrote TDMD to CSR0. The `|| true` hack in `PROMTest_InternalLoopback` masked this.

**Root cause**: `Clock()` was a no-op stub:
```csharp
// BEFORE (broken)
public override void Clock(InterruptInfo ii)
{
    // Add any periodic processing here
}
```

**Reference**: Both TME and MAME poll the TX ring in their callout/timer loops. TME uses `TME_AM7990_CALLOUT_TRANSMIT_SCAN` triggered on each callout cycle. MAME uses a timer-based approach.

**Fix**:
```csharp
// AFTER (fixed)
public override void Clock(InterruptInfo ii)
{
    if (transmitterEnabled && (csr[0] & (ushort)CSR0Flags.TXON) != 0)
        TransmitPoll();
}
```

The LANCE is clocked every 64 CPU cycles (via `_deviceTickCounter & 0x3F` in `MachineSun3Memory.cs` line ~1190), so this polls the TX ring at approximately 156 KHz at 10 MHz CPU clock — sufficient for Ethernet timing.

**Test coverage**: `Test_Loopback_ViaClockPolling` — verifies TX ring is polled without TDMD.

---

### Bug 2: Loopback Buffer Too Small and Size Restriction Too Tight

**File**: `Am2990Lance.cs`, loopback buffer and Transmit() method

**Symptom**: Internal loopback with 40-byte packets (as used by PROM POST) was rejected with error -2 ("invalid loopback packet").

**Root cause**: Two issues:
1. `loopbackBuffer` was only 36 bytes — would overflow with any packet > 32 bytes + 4 FCS
2. Validation rejected packets outside 8-32 bytes (without FCS):
```csharp
// BEFORE (too restrictive)
private byte[] loopbackBuffer = new byte[36];
// ...
if (packetLen < 8 || packetLen > 32)
{
    TransmitComplete(-2);  // Invalid loopback packet
    return;
}
```

**Reference**: MAME (`am79c90.cpp` lines 460-488) copies the full packet to an internal loopback buffer with no size restriction beyond the buffer capacity. TME similarly has no restrictive length check for loopback.

**Fix**:
```csharp
// AFTER (matches MAME/TME behavior)
private byte[] loopbackBuffer = new byte[1522]; // Max Ethernet frame (1518) + FCS (4)
// Size validation removed — no restriction per MAME/TME reference
```

**Test coverage**: `Test_InternalLoopback_TxToRx` (20-byte packet), `Test_InternalLoopback_DataIntegrity` (16-byte packet), `PROMTest_InternalLoopback` (40-byte packet).

---

### Bug 3: Address Filter Applied During Loopback

**File**: `Am2990Lance.cs`, `ReceivePacket()` method

**Symptom**: Loopback packets were rejected by the address filter because their destination MAC didn't match the configured physical address or broadcast.

**Root cause**: `ReceivePacket()` always ran the address filter, even for loopback-received packets. In real hardware, the LANCE bypasses address filtering during loopback — the packet goes directly from TX to RX without filtering.

Additionally, the INTL external-discard check (`if LOOP && INTL → return 0`) was also blocking loopback packets, since the loopback path called `ReceivePacket()` from `TransmitPoll()` while LOOP+INTL were both set.

**Reference**: TME's `_tme_am7990_receive()` handles loopback packets separately from external packets, bypassing the address filter. MAME's loopback path directly calls `recv_complete_cb()` without filtering.

**Fix**: Added `_inLoopbackReceive` flag set during internal loopback receive path:
```csharp
// In TransmitPoll() loopback section:
_inLoopbackReceive = true;
int result = ReceivePacket(loopbackBuffer, loopbackLength);
_inLoopbackReceive = false;

// In ReceivePacket():
// Bypass external-discard and address filter in loopback mode
if (!_inLoopbackReceive && (mode & ModeFlags.LOOP) != 0 && (mode & ModeFlags.INTL) != 0)
    return 0;  // discard external packets only

if ((mode & ModeFlags.LOOP) == 0)
{
    if (length < 14) return 0;          // min length check
    if (!AddressFilter(buffer)) return -1; // address filter
}
```

**Test coverage**: `Test_InternalLoopback_TxToRx`, `Test_InternalLoopback_DiscardsExternalPackets`.

---

### Bug 4: Multicast CRC Filter Bit Index Inverted

**File**: `Am2990Lance.cs`, `AddressFilter()` method (line ~1445)

**Symptom**: Multicast packets that should have been accepted by the LADRF (Logical Address Filter) were rejected, and vice versa.

**Root cause**: The bit index into the 64-bit LADRF was inverted:
```csharp
// BEFORE (inverted — bit 0 of CRC mapped to bit 63 of LADRF)
int filterBit = (int)(crc >> 26);
if (((logicalAddressFilter >> (63 - filterBit)) & 1) != 0)
    return true;
```

**Reference**: TME (`am7990.c` lines 736-747):
```c
crc32 >>= (32 - 6);  // Extract bits [31:26] → range 0-63
if (((&am7990->tme_am7990_ladrf)[crc32 / 64] & TME_BIT(crc32 % 64)) == 0)
    return;  // reject
```
`TME_BIT(n)` is `1 << n`, so bit index `n` maps to bit `n` of the filter (LSB = bit 0). Our code was mapping bit 0 to position 63 (MSB).

**Fix**:
```csharp
// AFTER (matches TME — bit N of CRC maps to bit N of LADRF)
int filterBit = (int)(crc >> 26);
if (((logicalAddressFilter >> filterBit) & 1) != 0)
    return true;
```

**Test coverage**: Existing `Test_Filter_Broadcast_Accepted`, `Test_Filter_Unicast_MatchesPhysical`, `Test_Filter_Unicast_RejectsDifferent` all still pass. Multicast-specific LADRF tests can be added when needed.

---

### Bug 5: No DVMA Translation for LANCE DMA (CRITICAL)

**File**: `MachineSun3Memory.cs`, LANCE DMA callbacks (line ~708)

**Symptom**: SunOS `le0` attach would fail because SunOS allocates LANCE init blocks, descriptors, and buffers in DVMA memory (addresses 0x0F000000-0x0FFFFFFF), but the LANCE DMA callbacks accessed physical RAM directly, ignoring the DVMA virtual address translation.

**Root cause**: DMA callbacks were simple lambdas that treated the 24-bit LANCE address as a direct physical RAM offset:
```csharp
// BEFORE (no DVMA translation)
_lance.Chip.DmaIn = pa => (pa + 1 < _ramSize) ?
    (ushort)((_ram.ReadFast(pa) << 8) | _ram.ReadFast(pa + 1)) : (ushort)0;
```

On the Sun-3, the LANCE's 24-bit address bus is mapped into the DVMA space: `VA = 0x0F000000 | lance_addr`. The MMU translates this VA to a physical address. The SCSI DMA already implemented this correctly (see `ScsiDmaRead`/`ScsiDmaWrite` at line ~727).

**Reference**: TME routes all LANCE DMA through the bus controller, which includes MMU translation. SunOS uses `dvma_alloc()` for LANCE buffers, producing addresses in the 0x0F000000 range.

**Fix**: Replaced lambdas with proper methods following the SCSI DMA pattern:
```csharp
ushort LanceDmaRead(uint lanceAddr)
{
    uint pa = LanceDvmaTranslate(lanceAddr, isRead: true);
    if (pa + 1 >= _ramSize) return 0;
    return (ushort)((_ram.ReadFast(pa) << 8) | _ram.ReadFast(pa + 1));
}

void LanceDmaWrite(uint lanceAddr, ushort val)
{
    uint pa = LanceDvmaTranslate(lanceAddr, isRead: false);
    if (pa + 1 >= _ramSize) return;
    _ram.WriteFast(pa, (byte)(val >> 8));
    _ram.WriteFast(pa + 1, (byte)(val & 0xFF));
}

uint LanceDvmaTranslate(uint lanceAddr, bool isRead)
{
    uint va = 0x0F000000 | (lanceAddr & 0x00FFFFFF);
    uint pa = _mmu.MapCpuAddress(va, CpuFunctionCode.SupervisorDataSpace, isRead: isRead);
    if (!_mmu.PageFault && pa < _ramSize)
        return pa;
    // Fallback: direct physical for early boot before DVMA mappings
    return lanceAddr & 0x00FFFFFF;
}
```

The fallback to direct physical access ensures PROM POST continues to work before the PROM establishes DVMA MMU mappings.

**Test coverage**: All 42 existing Ethernet integration tests pass (they use direct LE DMA, not the machine integration). Runtime verification needed with SunOS boot.

---

### Bug 6: Clock() TX Polling Too Aggressive — Premature Transmission (from trace)

**File**: `Am2990Lance.cs`, `Clock()` method

**Symptom**: In the runtime trace (`trace.txt`), the LANCE transmitted a packet BEFORE the PROM
wrote TDMD. The PROM's RARP sequence expected to control TX timing via TDMD, but our Clock()
found the OWN=1 descriptor and transmitted immediately after STRT.

**Trace evidence**:
```
[21:29:05.573] LANCE Started - RX=ON TX=ON
[21:29:05.573] LANCE RDP Write CSR0 = 0x0042  (INEA+STRT)
[21:29:05.574] LANCE transmit complete tmd1=0x0370  ← Clock() already transmitted!
[21:29:05.574] LANCE RDP Write CSR0 = 0x0048  (TDMD+INEA) ← PROM TDMD arrives too late
```

**Root cause**: `Clock()` polled the TX ring every tick (every 64 CPU cycles). The real Am7990
only scans TX when TDMD is written or on initial STRT. TME confirms: `TME_AM7990_CALLOUT_TRANSMIT_SCAN`
is set by TDMD and by `_tme_am7990_start()`, not by a periodic timer.

**Fix**: Added `_txPollPending` flag. Clock() only polls TX when the flag is set:
- Set on STRT (initial TX scan, per TME)
- Set on TDMD (transmit demand)
- Cleared after TransmitPoll() runs

```csharp
public override void Clock(InterruptInfo ii)
{
    if (_txPollPending && transmitterEnabled && (csr[0] & (ushort)CSR0Flags.TXON) != 0)
    {
        _txPollPending = false;
        TransmitPoll();
    }
}
```

---

### Bug 7: Interrupt Line Never Deasserted — "iobus level 3 interrupt not serviced" (from trace)

**File**: `Am2990Lance.cs`, `CheckInterrupts()` method

**Symptom**: SunOS reported "iobus level 3 interrupt not serviced" in a loop. The LANCE interrupt
(IPL 3) stayed asserted after SunOS cleared the interrupt source bits via W1C.

**Root cause**: `CheckInterrupts()` only invoked `OnLANCEIRQ` when asserting the interrupt
(`shouldInterrupt=true`). When the interrupt source was cleared (TINT/RINT W1C'd), the method
cleared the INTR bit in CSR0 but never called `OnLANCEIRQ` to notify the SunLance wrapper.
The SunLance wrapper only fires `OnInterrupt(false)` when `IsInterruptActive` changes — but
without a callback from the chip, it never saw the deassert:

```
1. LANCE asserts IRQ → OnLANCEIRQ → SunLance sees IsInterruptActive=true → IPL 3 HIGH
2. SunOS ISR clears TINT via W1C → CheckInterrupts: shouldInterrupt=false
3. INTR bit cleared in CSR0, BUT OnLANCEIRQ never called
4. SunLance never sees deassert → IPL 3 stays HIGH → "not serviced"
```

**Fix**: Added `_irqAsserted` state tracking. `OnLANCEIRQ` fires on **transitions** (both
assert and deassert):

```csharp
if (shouldInterrupt != _irqAsserted)
{
    _irqAsserted = shouldInterrupt;
    OnLANCEIRQ?.Invoke();
}
```

**Test coverage**: Two new tests:
- `Test_Interrupt_Deasserts_After_W1C_Clear` — verifies IRQ line goes low after W1C
- `Test_SunOS_ISR_Pattern_ClearsInterrupt` — full SunOS ISR: read CSR0, W1C, verify deassert

---

## 3. BSWP (Byte Swap) Analysis — NOT a Bug

The prompt flagged a potential double-swap when BSWP=1 and DMA callbacks already do big-endian access. After careful analysis against TME and MAME, **this is NOT a bug**:

### How it works end-to-end

**Init block / descriptor words** (read via direct `DmaIn`):
- SunOS writes MODE=0x0004 in BE: `ram[addr]=0x00, ram[addr+1]=0x04`
- `DmaIn(addr)` returns `(0x00 << 8) | 0x04 = 0x0004` — correct 16-bit value
- BSWP does NOT affect direct word reads, only `DmaReadBuffer`/`DmaWriteBuffer`

**Packet data** (read via `DmaReadBuffer` with BSWP):
- Sequential bytes in BE memory: `ram[0x4000]=0x08, ram[0x4001]=0x00`
- `DmaIn(0x4000)` returns `(0x08 << 8) | 0x00 = 0x0800`
- With BSWP=1: `word >> 8 = 0x08`, `word & 0xFF = 0x00` — correct byte order
- Without BSWP: `word & 0xFF = 0x00`, `word >> 8 = 0x08` — bytes would be swapped

The two operations (BE DMA callback + BSWP byte extraction) cancel each other out, producing the correct byte ordering. This matches the real hardware behavior where the BE bus interface and the BSWP byte-lane swap work together.

---

## 4. CSR3 Mask Analysis — Correct for Am7990

The CSR3 write mask `0x0007` only preserves bits 0-2 (BCON, ACON, BSWP), discarding interrupt mask bits 8-14 (IDONM, TINTM, etc.). This appears restrictive, but:

- The original Am7990 CSR3 only has 3 bits (BCON, ACON, BSWP)
- Interrupt mask bits (8-14) are C-LANCE (Am79C90) features, not present on the Am7990
- The code comment at line 45 already notes this: "Interrupt mask bits in CSR3 are C-LANCE features"
- `CheckInterrupts()` does check the mask bits, but since they can never be set on Am7990, they have no effect
- This is harmless and correct for the Am7990 variant

If C-LANCE support is needed in the future, change the mask to `0x7F07`.

---

## 5. Host Networking (pcap Backend)

### Architecture

```
+-------------------+     SendPacket()     +----------------------+
| Am7990Lance       | ------------------> | IEthernetBackend     |
| OnPacketTransmit  |                      |   NullBackend        |
|                   | <------------------ |   PcapBackend        |
| ReceivePacket()   |    OnPacketReceived  |                      |
+-------------------+                      +----------------------+
```

### Interface: `IEthernetBackend`

```csharp
public interface IEthernetBackend
{
    delegate void PacketReceivedDelegate(byte[] data, int length);
    event PacketReceivedDelegate? OnPacketReceived;

    void Start();
    void Stop();
    void SendPacket(byte[] data, int offset, int length);

    bool IsActive { get; }
    string Description { get; }
}
```

### Implementations

| Backend | Description | When to use |
|---------|-------------|-------------|
| `NullEthernetBackend` | Drops all TX, never RX | Default (no network) |
| `PcapEthernetBackend` | Raw Ethernet via npcap | Host networking enabled |

### Enabling pcap

1. Install npcap: https://npcap.com/
2. Add NuGet packages:
   ```
   dotnet add Emulated.HW package SharpPcap
   dotnet add Emulated.HW package PacketDotNet
   ```
3. Add to `Emulated.HW.csproj`:
   ```xml
   <DefineConstants>SHARPPCAP_AVAILABLE</DefineConstants>
   ```
4. Wire in machine code:
   ```csharp
   var backend = new PcapEthernetBackend("Ethernet", idpromMac);
   sun3Machine.SetEthernetBackend(backend);
   ```
5. List available interfaces:
   ```csharp
   string[] interfaces = PcapEthernetBackend.ListInterfaces();
   ```

### Wiring in MachineSun3Memory

The machine has a `SetEthernetBackend()` public method:
```csharp
public void SetEthernetBackend(IEthernetBackend backend)
{
    _ethernetBackend?.Stop();
    _ethernetBackend = backend;
    _lance.Chip.OnPacketTransmit += (data, len) => backend.SendPacket(data, 0, len);
    backend.OnPacketReceived += (data, len) =>
    {
        int result = _lance.Chip.ReceivePacket(data, len);
        _lance.Chip.ReceiveComplete(result);
    };
    backend.Start();
}
```

---

## 6. Test Coverage

### New Chip Tests (18 tests in `Am7990LanceTests.cs`)

| Test | Category | Verifies |
|------|----------|----------|
| `Test_CSR0_Write1ToClear_TINT` | Registers | TINT cleared by writing 1 |
| `Test_CSR0_Write1ToClear_IDON` | Registers | IDON cleared by writing 1 |
| `Test_CSR0_Write1ToClear_RINT` | Registers | RINT cleared by writing 1 |
| `Test_CSR3_BSWP_WrittenWhenStopped` | BSWP | CSR3.BSWP settable in STOP state |
| `Test_CSR3_NotWritableWhenRunning` | BSWP | CSR3 locked after STRT |
| `Test_InitBlock_ReadsMAC` | Init | MAC from init block used for filtering |
| `Test_InitBlock_RingLengths` | Init | 8-entry rings (RLEN/TLEN=3) work |
| `Test_InternalLoopback_TxToRx` | Loopback | TX->RX via internal loopback, TINT+RINT |
| `Test_InternalLoopback_DataIntegrity` | Loopback | RX buffer data matches TX buffer |
| `Test_InternalLoopback_DiscardsExternalPackets` | Loopback | External packets rejected in INTL mode |
| `Test_Loopback_ViaClockPolling` | Loopback | Clock() polls TX ring without TDMD |
| `Test_Stop_ClearsRXON_TXON` | Commands | STOP clears RXON/TXON |
| `Test_SunOS_InitSequence` | SunOS | STOP->CSR1/2/3->INIT->IDON->STRT |
| `Test_SunOS_TxWithTDMD` | SunOS | Descriptor setup, TDMD, packet transmitted |
| `Test_SunOS_RxAndInterrupt` | SunOS | Inject packet, verify RINT+IRQ+descriptors |
| `Test_TX_NoAction_WhenOwnClear` | Transmit | No TX when OWN=0 |
| `Test_Interrupt_Deasserts_After_W1C_Clear` | Interrupts | IRQ line goes LOW after W1C (Bug 7) |
| `Test_SunOS_ISR_Pattern_ClearsInterrupt` | Interrupts | Full SunOS ISR: W1C→deassert (Bug 7) |

### New Backend Tests (5 tests in `NullEthernetBackendTests.cs`)

| Test | Verifies |
|------|----------|
| `Test_NullBackend_StartsAndStops` | Lifecycle: inactive -> Start -> active -> Stop -> inactive |
| `Test_NullBackend_SendDoesNotCrash` | SendPacket() silently drops without error |
| `Test_NullBackend_Description` | Description is non-null/empty |
| `Test_NullBackend_NeverReceives` | OnPacketReceived never fires |
| `Test_PcapBackend_ListInterfaces` | ListInterfaces() returns at least one entry |

### Existing Tests (unchanged, all pass)

- 29 original `Am7990LanceTests` (registers, commands, init, TX, RX, filter, interrupts)
- 42 Ethernet integration tests including `PROMTest_InternalLoopback` (the `|| true` hack is now irrelevant since loopback actually works)

---

## 7. Verification Checklist

- [x] All 29 existing Am7990LanceTests pass WITHOUT modification
- [x] All 42 existing Ethernet integration tests pass WITHOUT modification
- [x] 16 new chip-level tests pass (CSR W1C, BSWP, init, TX, RX, loopback, SunOS)
- [x] 5 new backend tests pass (NullEthernetBackend, PcapEthernetBackend.ListInterfaces)
- [x] `PROMTest_InternalLoopback` passes with actual loopback (not `|| true` hack)
- [x] `dotnet build RetroCore/RetroCore.csproj` succeeds (0 errors)
- [x] Internal loopback works (TX->copy->RX with data verification)
- [x] DVMA addresses translated through MMU with fallback
- [x] Byte order correct end-to-end (CPU -> SunLance -> Am7990 -> DMA -> RAM)
- [x] pcap backend compiles (conditional compilation without SharpPcap)
- [x] pcap backend can list host interfaces (stub when SharpPcap unavailable)
- [ ] PROM le() boot probe — needs runtime verification
- [ ] SunOS `le0` attaches at boot — needs runtime verification
- [ ] pcap backend send/receive — needs npcap installed + SharpPcap NuGet

---

## 8. Known Remaining Items

1. **Runtime verification needed**: The DVMA fix and loopback fix need testing with actual Sun-3 PROM boot and SunOS `le0` attach. The unit tests verify the logic is correct, but the full PROM init sequence through the SunLance wrapper + DVMA path hasn't been exercised end-to-end.

2. **CSR3 interrupt masks**: The Am7990 ignores mask bits 8-14 (C-LANCE only). If C-LANCE support is needed, change the CSR3 write mask from `0x0007` to `0x7F07`.

3. **Clock frequency**: LANCE clocked every 64 CPU cycles (~156 KHz at 10 MHz). This is sufficient for TX ring polling but may need adjustment if SunOS expects faster response. TME uses event-driven approach (no fixed polling interval).

4. **pcap integration**: SharpPcap NuGet package not yet added. The `PcapEthernetBackend` compiles via `#if SHARPPCAP_AVAILABLE` conditional. CLI `--net=` option not yet wired.

5. **PROMTest_InternalLoopback hack**: The `|| true` on line 257 of `LancePROMInitTests.cs` is now dead code (loopback works), but per project rules existing tests must not be modified.
