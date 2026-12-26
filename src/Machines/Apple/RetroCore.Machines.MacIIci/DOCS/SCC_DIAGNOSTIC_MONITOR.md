# Mac IIci ROM — SCC Serial Diagnostic Monitor

**ROM:** `368CADFE - Mac IIci.ROM` (512 KB, base `0x40000000`)  
**Scope:** POST fault-recovery monitor (Phase 5), ROM+`0x429AC`..`0x43066`  
**Status:** Active analysis pass (2026-05-19)  
**Official symbols:** `MacIIciROM.lst.txt` — Apple **Universal Test Manager** (`U_*` prefix). See `ROM_SYMBOL_MAP.md`.

---

## Summary

When `POST_DispatchTests` matches an `0xFDxx` fault descriptor, the ROM enters a **textual `*`-prefixed command interpreter** on SCC Channel A (modem port). This is the same family of built-in diagnostics used by Apple service tools (TechStep) and modern [Reconnaissance](https://recon-68k.github.io/) over serial.

The monitor is **not** a separate binary protocol on the wire for basic commands: RX is 7-bit ASCII, commands are `*<letter> [<hex args>]`, and responses are printable text/hex via SCC TX.

**Protocol type:** Textual star-commands with hex numeric arguments (hybrid only in the sense that some commands interpret parsed longwords as addresses). No packet checksum/framing was found in the command parser path analyzed.

---

## Entry and stall

| Step | ROM offset | Ghidra / lst name | Notes |
|------|------------|-------------------|-------|
| Test Manager | `0x42790` | **U_TESTMANAGER** | Main TM procedure (lst) |
| TM restart | `0x42922` | **U_TMRESTART** | Re-entry (lst) |
| TM entry | `0x4295A` | **U_TMENTRY0** / **U_TMENTRY1** | Trampolines (lst) |
| Fault block entry | `0x429AC` | **U_TMMonitorEntry** | From `GETHARDWAREINFO` `0xFDxx` path |
| Load chip ptrs | `0x42E48` | **SETUPBASES** | A3 = SCC base from USP shadow (lst) |
| SCC init | `0x42E76` | **U_InitSCC_FromTable** | Register-pair table |
| RX poll | `0x42F6A` | **U_PollSCC_RxByte** | RR0 bit 0 (RxReady) |
| Main loop | `0x42AA0` | **U_TMCommandLoop** | **Emulator stall @ +4** |

**Stall mechanism (CONFIDENCE: HIGH):** At `ROM+0x42AA4`, if D7 bit 16 is clear (no byte received), branch to `ROM+0x42B28` → poll trampoline → `SCC_Poll_ChA_RR0_RxByte` forever. With no serial peer, Z8530 RR0 RxReady stays 0.

**Upstream cause:** Emulator enters this path because Phase 2.5/4 chip-presence POST failed, not because SCC emulation is wrong. See `BIOS_POST_Walkthrough.md` Phase 2.5.

---

## ID banner

| Address | Label | Content |
|---------|-------|---------|
| `0x40042F0C` | `SCC_Monitor_IdBanner` | `*APPLE*032111167889*\r\n` (model/status banner) |

Printed once from the state machine via `SCC_ChA_TxString_A1` before the `*` prompt is sent.

Correlates with Reconnaissance **ID** utility and Adrian Black's built-in diagnostics videos.

---

## D7 flag bits (monitor)

| Bit | Meaning | CONFIDENCE |
|-----|---------|------------|
| 16 (`0x10000`) | SCC RX byte ready for processing | HIGH |
| 17 (`0x20000`) | SCC initialized (`SCC_Init_FromRegisterPairTable` done) | HIGH |
| 19 (`0x80000`) | Saw `*` prefix; next byte is command letter | HIGH |
| 20 (`0x100000`) | Echo hex nibbles during arg parse | HIGH |
| 22 (`0x400000`) | Use VIA1 T2 timeout while waiting for RX | HIGH |
| 23 (`0x800000`) | Emit CR/LF after command (`SCC_StarCmd_PostExec_OutputCRLF`) | MEDIUM |

---

## Command parser

### `SCC_Monitor_ParseReceivedByte` @ `ROM+0x429C0`

1. `D0.w < 0` → no byte; return to state machine.
2. `D0.b &= 0x7F` (7-bit ASCII).
3. If `D0.b == '*'`, set D7 bit 19; return.
4. If D7 bit 19 set: clear it, scan `SCC_StarCmd_DispatchTable` for command letter (`cmp.b` low byte of table word).
5. On match: high byte of table word → **hex argument count**; `SCC_StarCmd_ParseHexArgs`; then `jmp (A5,D0.w)` PC-relative to handler.
6. On miss: echo byte via `SCC_ChA_TxByte_D0` and return.

### `SCC_StarCmd_ParseHexArgs` @ `ROM+0x42FB8`

- Reads `D2.w` pairs of hex digits into `D1` (and further longwords per count).
- Polls `SCC_Poll_ChA_RR0_RxByte` in a loop.
- If D7 bit 20 set, echoes each nibble (high/low) as ASCII hex.
- Returns through handler tail.

### `SCC_StarCmd_PostExec_OutputCRLF` @ `ROM+0x43002`

- If D7 bit 23 set, sends CR (`0x0D`) and LF (`0x0A`) via `SCC_ChA_TxByte_D0`.
- Returns via `JMP (A5)`.

---

## Dispatch table @ `ROM+0x42A14`

Format: 4 bytes/entry, terminated by `0x00000000`.

| Word0 | Cmd | Args (hex longwords) | Handler | Notes |
|-------|-----|----------------------|---------|-------|
| *(prefix)* | `*` | — | `0x40042A74` | **`SCC_StarCmd_Asterisk`** — re-TX `0x2A` (prompt char) via `U_WRXBYTE_ChA` path; not a table row (parser sets D7 bit 19 on `*`) |
| `0x0053` | `S` | 0 | `0x40042B2C` | `SCC_StarCmd_S_ResumeMonitor` — clear flags, resume loop |
| `0x044C` | `L` | 4 | `0x40042B3C` | Tentative: logic-board query (Recon **Query Logic Board**) |
| `0x0242` | `B` | 2 | `0x40042B56` | Uses D1; D7 bit 21; **Tentative** bus/address test |
| `0x0044` | `D` | 0 | `0x40042B74` | **U_CmdD_DumpMem** — embedded `HDSD` strings; hex dump |
| `0x0043` | `C` | 0 | `0x40042B98` | **Tentative** continue/check variant |
| `0x0447` | `G` | 4 | `0x40042BBE` | **U_CmdG_Go** — run at parsed address |
| `0x0430`..`0x0437` | `0`..`7` | 4 or 0 | `0x40042BD8`.. | Digit commands — POST test indices (**Tentative**) |
| `0x0041` | `A` | 0 | `0x40042C52` | **Tentative** |
| `0x0048` | `H` | 0 | `0x40042C5A` | Help (**Tentative**) |
| `0x0052` | `R` | 0 | `0x40042C62` | **Tentative** run/reset |
| `0x004D` | `M` | 0 | `0x40042C82` | Memory sizing / map (**Tentative**) |
| `0x0045` | `E` | 0 | `0x40042CA2` | **Tentative** |
| `0x0049` | `I` | 0 | `0x40042CAA` | **`SCC_StarCmd_I_ContinueNormalBoot` → `POST_NormalBootEntry`** |
| `0x0250` | `P` | 2 | `0x40042CAE` | **Tentative** fill pattern |
| `0x0454` | `T` | 4 | `0x40042CBA` | **Tentative** memory test |
| `0x044E` | `N` | 4 | `0x40042D68` | **U_CmdN_NuBusScan** |

Handlers are reached via `jmp (A5,D0w)` where `A5` points at the entry's offset word — handlers are embedded in the same code region as the table (not a separate function table in low RAM).

---

## SCC init register table @ `ROM+0x42EBC`

| Bytes | Interpretation |
|-------|----------------|
| `09 C0` | WR9 + software reset |
| `0F 00` | WR9 + reset |
| `04 4C` | WR4 — async, 1 stop, **no parity** (typical 8N1) |
| `0B 50` | WR11 |
| `0E 00` | WR14 |
| `0C 0A` | WR12 |
| `0D 00` | WR13 |
| `0E 01` | WR14 |
| `0A 00` | WR10 |
| `03 C1` | WR3 |
| `05 EA` | WR5 |
| `01 00` | WR1 |
| `FF` | End of table |

(CONFIDENCE: HIGH for table walk in `SCC_Init_FromRegisterPairTable`; individual WR bit meanings per Z8530 datasheet.)

---

## Correlation: Reconnaissance / TechStep

| Observation | Evidence |
|-------------|----------|
| Textual `*`-prefix CLI | Parser @ `0x429C0` |
| ID banner | `*APPLE*…*` string @ `0x42F0C` |
| Dump / fill / go / NuBus utilities | Command letters `D`, `G`, `N`, `T`, `P` in table |
| Continue normal boot | `*I` → `POST_NormalBootEntry` |
| Reconnaissance IIci support | Listed as "Coming Soon" — this ROM is the reference for that port |

No TechStep-specific packet header (length/CRC) was found on the analyzed RX path.

---

## Flow diagram

```mermaid
flowchart TD
    POST[POST_DispatchTests FDxx fault] --> ENTRY[SCC_MonitorBlock_Entry]
    ENTRY --> INIT[SCC_Init_FromRegisterPairTable]
    INIT --> LOOP[SCC_SerialMonitor_StateMachine]
    LOOP -->|D7.16 clear| POLL[SCC_Poll_ChA_RR0_RxByte]
    POLL --> LOOP
    LOOP -->|D7.16 set| PARSE[SCC_Monitor_ParseReceivedByte]
    PARSE -->|'*'| LOOP
    PARSE -->|cmd| ARGS[SCC_StarCmd_ParseHexArgs]
    ARGS --> HANDLER[Command handler]
    HANDLER --> CRLF[SCC_StarCmd_PostExec_OutputCRLF]
    CRLF --> LOOP
    HANDLER -->|*I| BOOT[POST_NormalBootEntry]
```

---

## Open items

See `UNRESOLVED_ANALYSIS.md` for per-handler disassembly (many land mid-instruction until Ghidra function boundaries are rebuilt) and D7 bit 21/22 set paths.
