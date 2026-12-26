# Apple 342S0440-B ADB Transceiver — Firmware Protocol Reference

Reverse-engineered from the **verified** PIC1654S firmware ROM `342s0440-b.bin`
(1024 bytes = **512 12-bit instructions**, CRC32 `cffb33eb`) and its annotated
disassembly `342s0440-b.s` (the macseadb88 / Tashtari disassembly). This is the
transceiver used by the **Mac II family** (II / IIx / IIcx / IIci / SE30) and the
Mac SE. MAME (`apple/adbmodem.cpp`) runs this exact firmware on a real PIC1654S
(LLE); this document captures the protocol so we can either LLE it or build a
faithful HLE.

> Status of the source: the `.s` is a raw disassembly ("recognition of labels and
> registers is not always good"); the analysis below is a hand trace. Items marked
> **[inferred]** are not yet 100 % certain and should be confirmed against a MAME
> single-step or the running firmware.

---

## 1. The part

- **CPU:** PIC1654S — 12-bit core, ~33 instructions, **512-word** program ROM, small
  data register file, 2-level call stack, TMR0/OPTION/WDT.
- **Clock:** oscillator **÷8** to the instruction cycle (NOT ÷4 — the PIC1654S
  overrides the 16C5x ÷4; MAME's `pic1654s_device` does the same). At 3.6864 MHz →
  **460.8 kHz** instruction rate. (Confirmed by the macseadb88 README and the
  RetroCore PIC core build.)

## 2. Pin map (host side = VIA1, bus side = ADB)

| Pin | Dir | Meaning |
|-----|-----|---------|
| RA0 | in  | VIA1 **PB4** — newaction bit 0 |
| RA1 | in  | VIA1 **PB5** — newaction bit 1 |
| RA2 | out | **ADB line out** (drives the open-collector ADB data line) |
| RA3 | in  | **ADB line in** (samples the ADB data line) |
| RB0 | in  | from VIA **[inferred — a VIA handshake/status line; sampled in `function_071`]** |
| RB1 | in  | from VIA **[inferred — see RB0]** |
| RB2 | out | VIA **CB1** — shift-register CLOCK (the modem is the SR clock master) |
| RB3 | i/o | VIA **CB2** — shift-register DATA (driven on TX, sampled on RX) |
| RB4 | out | **IRQ** → VIA1 **PB3** (active low at the VIA: PB3 reads 1 when no IRQ) |

Matches MAME `adbmodem.cpp` `porta_r = (m_via_state & 3) | (m_adb_in << 3)`,
`portb_w`: RB2→`write_via_clock` (CB1), RB3→`write_via_data` (CB2), RB4 (inverted,
`BIT(data,4)^1`)→IRQ.

## 3. Data RAM map (recovered)

| Reg | Use |
|-----|-----|
| 0x08 | current newaction (2 bits) |
| 0x09 | previous newaction (for change detection in the main loop) |
| 0x0a | command byte from host / saved command |
| 0x0b | byte counter for an ADB transfer |
| 0x0c | response/buffer byte count |
| 0x0d | the byte currently being shifted in/out (the SR working byte) |
| 0x0f | phase/flags: bits0-1 = newaction, bits2-3 = phase, bit4/bit5 = ADB result flags |
| 0x10 | general delay/sample counter |
| 0x11 | bit counter (loaded with 8 for a byte transfer) |
| 0x13 | **PORTB output shadow** (bit2=CB1, bit3=CB2, bit4=IRQ) |
| 0x14 | saved command/response |
| 0x15, 0x16 | timeout down-counters (reloaded 0x54 / 0x73) while newaction unchanged |
| 0x17 | handshake flags (bit0/1/2/3 used across the command/response sequence) |
| 0x18..0xFF | ADB packet buffer (TX to / RX from the ADB bus) |

## 4. Main loop & newaction detection (`function_002`, 0x00E)

```
reset (0x000): PORTA=0xFB, PORTB=0xFF, clear STATUS, clear RAM, 0x09=0x03, 0x13=0xFF
main loop (0x00E):
  W = PORTA;  W ^= 0x09 (prev newaction);  W &= 0x03
  if (Z)  -> function_005  (newaction UNCHANGED -> timeout/housekeeping)
  else:                    (newaction CHANGED -> act)
    0x08 = PORTA & 0x03            ; latch new newaction
    0x16 = 0x73; 0x15 = 0x54       ; reload timeout counters
    0x13 |= 0x1C                   ; pre-set CB1, CB2, IRQ in the PORTB shadow
    0x0f = (0x0f & 0xFC) | 0x08    ; index = (phase<<2) | newaction
    PCL += (0x0f & 0x0F)           ; >>> COMPUTED-GOTO JUMP TABLE <<<
```

**The transceiver reacts to newaction EDGES (changes), not levels.** (So our HLE's
"early-return on unchanged newaction" was not wrong by itself — the firmware also
branches to housekeeping on unchanged. The real gap is what the handlers DO on a
change.)

### Jump table (0x023–0x032), index = `(phase<<2) | newaction`

| idx | phase | na | target | role (traced) |
|-----|-------|----|--------|---------------|
| 0 | 0 | 0 | function_060 | shift IN command / reset path |
| 1 | 0 | 1 | function_054 | clear IRQ, flags=1, drain |
| 2 | 0 | 2 | function_055 | clear IRQ bit, drain |
| 3 | 0 | 3 | function_003 | just drive PORTB (idle ack) |
| 4 | 1 | 0 | function_060 | (as idx 0) |
| 5 | 1 | 1 | function_054 | (as idx 1) |
| 6 | 1 | 2 | function_055 | (as idx 2) |
| 7 | 1 | 3 | function_003 | (idle ack) |
| 8 | 2 | 0 | function_057 | start ADB transaction |
| 9 | 2 | 1 | function_052 | shift IN a data byte to buffer |
| 10| 2 | 2 | function_052 | shift IN a data byte to buffer |
| 11| 2 | 3 | function_057 | start ADB transaction |
| 12| 3 | 0 | function_060 | shift IN |
| 13| 3 | 1 | function_053 | finalize command -> ADB |
| 14| 3 | 2 | function_055 | drain |
| 15| 3 | 3 | (0x032: special — checks 0x17.3, latches 0x14, sets 0x17.0) |

After a handler, control returns via `function_003` (writes `0x13`→PORTB) and
`function_004` (PORTA=0xFB; saves 0x08→0x09 as the new "previous"; back to main loop).

> Phase semantics **[inferred]**: phase 0/1 = idle/awaiting-command, phase 2 = data
> transfer, phase 3 = command-complete/response — consistent with Apple's ADB
> Manager command/data/poll cadence. Confirm with a MAME trace of the ROM ADB-init.

## 5. Byte transfer over the VIA shift register

The modem is the **shift clock master** — it toggles CB1 and the VIA shifts on those
edges. 8 bits, MSB first.

**Shift OUT to host (`function_009`/`function_010`, 0x065):** for each of 8 bits —
CB1 low (`movwf PORTB & ~RB2`), put data bit 7 of `0x0d` on CB2, CB1 high (clock
edge), `rlf 0x0d`. Ends driving CB1/CB2 high.

**Shift IN from host (`function_011`/`function_012`, 0x077):** for each of 8 bits —
CB1 low, `nop`, CB1+CB2 high (clock edge), sample CB2 (RB3) into carry, `rlf 0x0d`.

**IRQ (PB3):** the `0x13` bit4 (RB4) is set/cleared around transfers and the `0x17`
flags track "byte ready / consumed". A response byte ready raises IRQ; the host
acknowledging (newaction edge) and the modem draining clears it.

## 6. Response/data engines

- **`function_052` (0x143):** shift IN one byte (`function_011`), store to the
  `0x18+` buffer via `INDF`, `incf FSR`, `incf 0x0c`, reload `0x0d=0xFF`, loop. =
  "receive data bytes from the host into the buffer."
- **`function_056` (0x15A):** if `0x0c`==0 clear IRQ; else `decf 0x0c`, read buffer
  `INDF`→`0x0d`, shift OUT (`function_009`), `incf FSR`, loop. = "send buffered
  bytes to the host."
- **`function_060/061` (0x18B/0x191):** shift IN the command byte, latch it
  (`0x0a`), derive the next `0x0f` phase from the command bits, set flag `0x17.3`,
  branch to the ADB transaction or back to the loop.

## 7. ADB-bus side (PORTA RA2 out / RA3 in, pulse-width coded)

- **`function_021–028` (0x094):** bit-bang an ADB byte out — pull RA2 (ADB line)
  low for a timed interval (`function_016/017/018` delay loops), release, per bit;
  `rlf INDF` walks the buffer.
- **`function_029` (0x0C5):** receive ONE ADB bit by **measuring the low-pulse
  width** — a `btfsc/btfss PORTA,RA3` ladder counts sample periods; `retlw 0` for a
  long low (a `0` cell) and `retlw 1` for a short low (a `1` cell), standard ADB
  self-clocked encoding.
- **`function_069` (0x1D4):** assemble a full ADB packet — 8× (`function_029` +
  `rlf INDF`) per byte into the `0x18+` buffer until `FSR` wraps.
- **`function_063/064-068` (0x1A0):** drive the ADB command onto the bus, time
  the Tlt/stop-to-start, detect **SRQ** (service request) by sampling RA3, then
  receive the device response. `function_072` (0x1FF) `goto vector_reset` restarts.

## 8. HLE implementation plan (host-side faithful, ADB-bus short-circuited)

The boot's ADB-init only observes the **host side** (newaction + shift register +
PB3). So:

1. **Reproduce §4–§6 faithfully** in `AppleADBModem`:
   - newaction edge detection + the 16-entry phase/newaction transition table,
   - `ShiftByteToHost(b)` / `ShiftByteFromHost()` driving VIA1 **CB1** 8× with CB2
     bits (via the VIA's external-clock SR path) — **wire the modem→VIA1 CB1 path
     (currently TODO)**,
   - the `0x17`-flag IRQ (PB3) assert/clear sequence.
2. **Short-circuit §7:** where the firmware bit-bangs the ADB bus, call the existing
   `ADBBus.Talk/Listen` at packet level and feed result bytes back through
   `ShiftByteToHost`. (Faithful where the ROM can see it — the VIA — pragmatic where
   it can't — the bus.)
3. **Tick** the modem from the `DeviceScheduler` at ~the firmware cadence so the
   ROM's polls/timeouts (the `0x15/0x16` counters mirror real time) interlock.
4. **Validate:** `RealRom_Capture_Via1AcrWrites` must reach **ACR=0x0C** + PC hits
   in `[0xA600,0xA700)`; `RealRom_Capture_VblInterruptKillsBoot` must show T2 no
   longer free-running; Apple ADB unit tests stay green.

**Main risk = timing fidelity** (the ROM has ADB timeouts; an HLE that handshakes at
the wrong cadence may not interlock). The LLE PIC1654S core (built in parallel) is
the guaranteed-correct fallback — drop in this same `.bin` and run it.

## 9. Function index (address → role)

| addr | name | role |
|------|------|------|
| 0x000 | vector_reset | init ports/RAM |
| 0x00E | function_002 | main loop / newaction edge + jump table |
| 0x037 | function_003 | write 0x13 → PORTB |
| 0x039 | function_004 | PORTA=0xFB, save newaction, loop |
| 0x03E | function_005 | timeout housekeeping (newaction unchanged) |
| 0x065 | function_009/010 | **shift byte OUT** (CB1/CB2) |
| 0x077 | function_011/012 | **shift byte IN** (CB1/CB2) |
| 0x086 | function_013/014 | fill buffer 0x18+ with 0xFF |
| 0x090 | function_018/019 | W-cycle delay |
| 0x094 | function_021–028 | ADB-bus byte SEND |
| 0x0C5 | function_029 | ADB-bus bit RECEIVE (pulse width) |
| 0x137 | function_050/051 | post-RX index/flags |
| 0x143 | function_052 | RX data byte → buffer |
| 0x14B | function_053 | finalize command → ADB |
| 0x151 | function_054/055/056 | drain / send buffered bytes to host |
| 0x164 | function_057 | start ADB transaction |
| 0x18B | function_060/061 | RX command, set phase, → ADB |
| 0x1A0 | function_063 | ADB command on bus + receive response |
| 0x1D4 | function_069 | assemble ADB response packet |
| 0x1FF | function_072 | goto reset |
