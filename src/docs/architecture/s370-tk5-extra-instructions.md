# System/370: the extra instructions MVS 3.8J turnkey 5 (TK5) switches on

Status 2026-12-02. Package: `src/CPU/RetroCore.CPU.S370`.

## What TK5 turns on

Read from the TK5 distribution's own configuration files (`tk5.cnf`, `conf/tk5_updates/02`
and `03`):

- `CPUMODEL 3033`, `ARCHLVL S/370`.
- `DIAG8CMD ENABLE ECHO`: DIAGNOSE X'008' passes a command string to the host.
- Facilities switched on in S/370 mode, in names of the emulator TK5 was built for:
  "370 extension" (342 later IBM instructions), the message-security assists (MSA, MSA
  extensions 1-4, the crypto instructions), "TCPIP extension" and "TCPIP problem state"
  (opcode X'75', a host-socket instruction that is not IBM's).
- Optional, commented out by default: two more crypto/extension settings.

## The split (Ronny, 2026-12-02)

- **#1 (built):** instructions IBM itself defined later (ESA/390, z/Architecture), as
  OFF-by-default settings. Source: z/Architecture Principles of Operation SA22-7832-13,
  saved with `SOURCE.txt` under `%USERPROFILE%\OneDrive\Documents\RetroCore\Machines\S370\Downloads\ibm.com\SA22-7832-13\`.
  The ESA/390 manual SA22-7201 was NOT found online; every page number below is from
  SA22-7832-13.
- **#2:** what only the emulator TK5 was built for has: X'75' host TCP/IP and DIAGNOSE 8 host
  commands (both built, OFF by default, below), and the crypto assists (not built).

## #1 builds these

Settings on `S370Facility`, switched on with `S370ModelProfile.With(...)`:
`InstructionExtension`, `HexFloatExtension`, `BinaryFloatingPoint`, and
`TurnkeyInstructionExtensions` = all three. Off, every code is an operation exception as on a
real System/370.

Mapping chosen by this core (IBM defines no System/370 mode for these): System/370 runs them
as the 24-bit addressing mode, and a 32-bit register is bits 32-63 of a z register.

### Pass 1 - running now (134 instructions)

| Group | Instructions | Pages |
|---|---|---|
| Immediate 16-bit | LHI AHI MHI CHI TMLH TMLL IILH IILL NILH NILL OILH OILL LLILH LLILL | 7-29 .. 7-416 |
| Immediate 32-bit | IILF LLILF NILF OILF XILF MSFI SLFI AFI ALFI CFI CLFI | 7-29 .. 7-311 |
| Relative branch | BRC BRCL BRAS BRASL BRCT BRXH BRXLE | 7-45 .. 7-48 |
| Compare and branch | CRJ CLRJ CIJ CLIJ CRB CLRB CIB CLIB | 7-137, 7-155 |
| Relative long | LARL LRL STRL LHRL LLHRL STHRL CRL CLRL CHRL CLHRL EXRL PFDRL | 7-259 .. 7-370 |
| 20-bit displacement | LY STY LT LB LHY LLC LLH LRV LRVH STRV STRVH AY SY ALY SLY ALC SLB CY CLY NY OY XY MSY MFY ML DL AHY SHY CHY MHY PFD | ch. 7 |
| Register forms | MS MSR LBR LHR LLCR LLHR LRVR MLR DLR ALCR SLBR LOCR | ch. 7 |
| Distinct operands | ARK SRK ALRK SLRK NRK ORK XRK AHIK ALHSIK RLL SLLK SRLK SRAK SLAK | ch. 7 |
| On condition, interlocked | LOC STOC LAA LAAL LAN LAO LAX | 7-270 .. 7-397 |
| Storage immediate | ASI ALSI AGSI ALGSI MVHHI MVHI MVGHI CHHSI CLHHSI CHSI CLFHSI CGHSI CLGHSI | ch. 7 |
| Strings | MVST CLST SRST CKSM TRTR | 7-305, 7-167, 7-377, 7-49, 7-415 |

Choices written into the code: the CPU-determined amount for MVST/CLST/SRST/CKSM is 256 bytes
(the manual allows it); PFD/PFDRL do nothing (no cache, no exception, as the manual says);
with the general group on, 84/85 are BRXH/BRXLE, so WRD/RDD (System/370 direct control) are
gone on such a CPU.

### Later passes (197 rows; all of them run now)

- General (41): CFC, CUSE, CMPSC, TRE, CU12/CU21/CU14/CU24/CU41/CU42, UPT, MVCLE, CLCLE,
  MVCLU, CLCLU, PKA, UNPKA, PKU, UNPKU, TROO/TROT/TRTO/TRTT, TRTE, TRTRE, SRSTU, CVBY, CVDY, TP,
  LPD; CSST function codes other than 1.
- Hex floating point: none left. All 56 rows run (2026-12-02): SQER/SQDR/SQE/SQD/SQXR,
  multiply and add/subtract, MEER/MEE, MY*/MAY*, extended loads, lengthen, LEXR, CXR,
  FIER/FIDR/FIXR, CEFR/CDFR/CXFR, CFER/CFDR/CFXR, LPDFR/LNDFR/LCDFR/CPSDR, LZER/LZDR/LZXR.
  Register choice: only 0, 2, 4, 6 exist, so any other number is a data exception with DXC 1
  (AFP-register control taken as zero). THDR/THDER (convert BFP to HFP) are rows of the binary
  group, not this one. With the binary group also on, the 12 AFP registers exist and
  `HfpRegister` accepts them.
- Binary floating point: none left. All 100 rows run (2026-12-02): the whole BFP set plus
  SFPC/EFPC/LFPC/STFPC/SRNM/SRNMB/LFAS/SFASR and THDR/THDER/TBDR/TBEDR, IEEE rounding as exact
  integer work in `S370BinaryFloat` (no host `float`/`double`). Choices: the CPU acts as if the
  AFP-register control were one when this group is on (16 floating-point registers, never DXC
  2); the floating-point extension facility counts as installed (M3/M4 modifiers, rounding
  mode 7, convert to/from logical); DFP is not installed, so the FPC DFP rounding bits must
  be zero. SFASR takes FPC flag bits 0-4 as the signaling flags (page 9-48), LFAS bits 0-5.

## Decided 2026-12-02 and built: the mode and trap rows

Ronny: "check with the oracle". IBM defines no System/370 mode for these, so each does what the
reference implementation (the emulator TK5 was built for) does in System/370 mode. Its source
was read as a specification only. In System/370 mode it is always in the 24-bit addressing
mode and never changes it.

| Instruction | What the reference does in System/370 mode | IBM page (other modes) |
|---|---|---|
| BSM 0B | R1 not 0: bit 0 of R1 set to 0, rest kept. R2 not 0: branch to R2, 24 bits. No mode change, bit 0 of R2 ignored. CC kept. | SA22-7832-13 7-44 |
| BASSM 0C | R1 = next instruction address, bits 0-7 zero. R2 not 0: branch to R2, 24 bits. CC kept. | 7-43 |
| TAM 010B | CC 0 always (24-bit mode). | 10-140 |
| SAM24 010C | Nothing. | reference behaviour, no IBM 370-mode definition |
| SAM31 010D | Nothing, no exception (the mode stays 24-bit). | reference behaviour, no IBM 370-mode definition |
| EPSW B98D | R1 = PSW bits 0-31 as it would be stored now (BC or EC layout; BC carries the real ILC 2). R2 not 0: R2 = bits 32-63, NOT masked (the ESA/390 zeroing of bits 1-31 is not done). | 10-23 for the general rule |
| CRT B972, CLRT B973 | Signed / unsigned register compare; M3 bit for the result (8 equal, 4 low, 2 high) set = data exception, code FF. CC kept. | 7-137, 7-155 |
| CIT EC..72, CLFIT EC..73 | Same against the sign-extended / zero-extended 16-bit immediate. | 7-137, 7-155 |
| CSST C8.2 function code 1 | 64-bit compare and swap on 32-bit registers: compares (hidden high half of R3, R3) with the doubleword. Equal: store 8 bytes of the replacement, CC 0. Not equal: load both halves into the hidden high half and R3, CC 1. Doubleword boundary required. | 7-71; hidden high half = reference behaviour |

Data-exception code: stored as a fullword at real 144 (X'90') in EC mode only. In BC mode
nothing is stored, because 144-147 is not a defined field there.

Hidden high halves: the reference keeps 64-bit registers even in System/370 mode. The high
half is zero after clear reset, set only by CSST function code 1 on a mismatch, and zeroed by
LLILF, LLILH and LLILL; no other 37X instruction writes it. The core keeps the same 16 hidden
high halves (`S370Registers.GetGeneralHigh`) so a CSST retry loop works as it does there.

84/85: the reference always maps them to BRXH/BRXLE in System/370 mode. Here the general-group
setting decides: off = WRITE DIRECT / READ DIRECT, on = BRXH / BRXLE.

## The emulator-only extras (built 2026-12-02, OFF by default, clean room)

### X'75' host TCP/IP

Not IBM. Privileged unless the problem-state setting is on. Registers on entry:

- R0 = 0: first call of a program; set to 1 on return.
- R3 = 0: start a conversation (slot returned in R14), copy R1 bytes of input from the operand
  (base B2 advanced, R1 counted down, pieces of up to 256 bytes), then on a second call run
  function R7 bits 24-31 with R8 and R9. R3 = 1: copy the output (length R1, return code in R4)
  to the operand and end the conversation (R14 = 0). R15 = 0 when done, -1 for a slot that
  holds nothing.
- Functions: 1 INITAPI, 2 GETERRORS, 3 GETERROR, 4 GETHOSTBYNAME, 5 SOCKET, 6 BIND, 7 CONNECT,
  8 LISTEN, 9 ACCEPT, 10 SEND, 11 RECV, 12 CLOSE, 13 EBCDIC to ASCII, 14 ASCII to EBCDIC,
  15 IOCTL, 16 GETSOCKNAME, 17 SELECT, 18 GETHOSTBYADDR, 19 GETPEERNAME. Socket numbers from 1,
  socket in R7 bits 0-15 where the function needs it. Error numbers are BSD numbers.
- Return code -2 = "must wait" on a blocking socket; -1 with error 35 on a non-blocking one.
- Code page: IBM 1047 (the reference's tables for this instruction are exactly 1047).

How the machine thread never blocks: host sockets are always non-blocking. When the guest's
socket is blocking and the work is not done (a send not fully taken, a name lookup still
running, a connect in progress), the instruction does not complete: its address is set back
to itself and it runs again on the next step. Interruptions are taken between tries, as for
an interruptible instruction. Host code: `S370HostTcpIp` (own class); the machine disposes it.

### DIAGNOSE 8 host command

Not IBM. Effective address 8. R1 = real address of the command (EBCDIC), R2 = flags in bits
0-7 and length in bits 24-31. Specification exception: a reserved flag bit (X'1F'), length over
256, or response wanted (flag X'40') with R1/R2 next to each other or either 15. Length 0 stops
the CPU, CC 0. The command runs only if its first word is in the allowed list (setting
`diagnose8-command`, empty by default); otherwise the answer is a refusal text. With the
response flag: answer stored at the real address in R1+1, room in R2+1; fits = R2+1 holds the
length, CC 0; too long = R2+1 holds how much did not fit, CC 1. Then R2 = 0. The reference's
ECHO option is not built. Other DIAGNOSE codes are a specification exception.

The host side: the machine implements the shared `IHostCommandMachine`
(Emulation.Abstractions), and both hosts (retrocore-cli and the window app) connect it to their
command stack when they attach to the machine.

### Crypto assists

Not now (Ronny, 2026-12-02).

## Settings (`Machines.S370`, all OFF by default)

`extension-general`, `extension-hexfloat`, `extension-binaryfloat`, `extension-all` (true/false),
`host-tcpip` (off/supervisor/problem), `diagnose8` (true/false), `diagnose8-command` (one name per
entry). Example: `machine.start s370-generic --args "--extension-all=true --host-tcpip=problem"`.
