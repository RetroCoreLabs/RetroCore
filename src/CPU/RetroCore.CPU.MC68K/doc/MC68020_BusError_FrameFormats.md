# MC68020 Bus Error Exception Stack Frame Formats

Source: Motorola, "MC68020 32-Bit Microprocessor User's Manual", 1984 (http://bitsavers.org/components/motorola/68000/MC68020_Users_Manual_1984.pdf)

This document covers **only the MC68020** as documented in the 1984 User's Manual. The MC68030 is NOT covered in that manual and is therefore NOT documented here.

> **Note:** format $B is described here as the 1984 manual has it: 44 words, with the stage B address at +$20. The M68020 User's Manual of 1992 (page 6-28, table 6-5) gives 46 words (92 bytes), with the stage B address at +$24 and the data input buffer at +$2C. The emulator builds the frame of 1992 (`src/ExceptionHandling.cs`).

---

## 1. Overview

The MC68020 generates **six** different exception stack frames. Two of these are specifically for bus cycle faults:

| Format Code | Binary | Frame Type | Size |
|-------------|--------|------------|------|
| $0 | 0000 | Normal Four Word | 4 words (8 bytes) |
| $1 | 0001 | Throwaway Four Word | 4 words (8 bytes) |
| $2 | 0010 | Normal Six Word (Instruction Exception) | 6 words (12 bytes) |
| $9 | 1001 | Coprocessor Mid-Instruction | 10 words (20 bytes) |
| **$A** | **1010** | **Short Bus Cycle Fault** | **16 words (32 bytes)** |
| **$B** | **1011** | **Long Bus Cycle Fault** | **44 words (88 bytes)** |

Format codes $3-$7, $8 (MC68010 only), and $C-$F are undefined/reserved on the MC68020.

---

## 2. When Each Bus Fault Frame Is Used

The MC68020 selects between the two bus fault frame formats based on the processor's internal state at the time of the fault:

- **Format $A (Short)**: Created when the processor detects a bus cycle fault AND recognizes that it is **at an instruction boundary**. The processor can save a reduced amount of state. The PC value is the address of the **next instruction to be executed**.

- **Format $B (Long)**: Created when the processor detects a bus cycle fault AND recognizes that it is **NOT on an instruction boundary** (i.e., mid-instruction). The processor must save its entire internal state to allow resumption of the faulted instruction. The PC value is the address of the instruction that **was executing** when the fault occurred (which may not be the instruction that generated the faulted bus cycle, due to overlapped execution).

---

## 3. Common Exception Stack Frame Header

All exception stack frames share this common header (3 words / 6 bytes + format/vector word):

```
        15                              0
   SP   +-------------------------------+
        |        Status Register         |   +$00  (1 word)
        +-------------------------------+
        |                               |
        |        Program Counter         |   +$02  (1 long word = 2 words)
        |                               |
        +-------------------------------+
        | Format |    Vector Offset      |   +$06  (1 word: bits 15-12 = format, bits 11-0 = vector offset)
        +-------------------------------+
```

- **Status Register** (+$00, 1 word): Copy of the SR made at the start of exception processing, before the S bit is set and T bits are cleared.
- **Program Counter** (+$02, 1 long word): Meaning depends on the frame format (see above).
- **Format** (+$06, bits 15-12): 4-bit frame format identifier ($A or $B for bus faults).
- **Vector Offset** (+$06, bits 11-0): The vector number multiplied by 4. For bus error this is $008 (vector 2).

---

## 4. Special Status Word (SSW)

The SSW appears at offset **+$0A** in both the short and long bus cycle fault frames. It defines the nature of the fault.

### 4.1 SSW Bit Layout

```
  Bit:  15   14   13   12   11   10    9    8    7    6    5    4    3    2    1    0
      +----+----+----+----+----+----+----+----+----+----+----+----+----+----+----+----+
      | FC | FB | RC | RB |  0 |  0 |  0 | DF | RM | RW |  SIZ  |  0 | FC2  FC1  FC0|
      +----+----+----+----+----+----+----+----+----+----+----+----+----+----+----+----+
```

### 4.2 SSW Bit Definitions

| Bit(s) | Name | Description |
|--------|------|-------------|
| 15 | **FC** | **Fault on Stage C** of the instruction pipe. Set if a prefetch for pipe stage C was aborted by bus error or address error. |
| 14 | **FB** | **Fault on Stage B** of the instruction pipe. Set if a prefetch for pipe stage B was aborted by bus error or address error. |
| 13 | **RC** | **Rerun flag for Stage C**. 1 = Rerun the faulted bus cycle for stage C on RTE. 0 = Do not rerun (software has repaired the stage C image in the frame). When SSW is initially written during exception processing, RC is set if FC is set or if a prefetch for stage C is pending. |
| 12 | **RB** | **Rerun flag for Stage B**. 1 = Rerun the faulted bus cycle for stage B on RTE. 0 = Do not rerun (software has repaired the stage B image in the frame). When SSW is initially written during exception processing, RB is set if FB is set or if a prefetch for stage B is pending. |
| 11-9 | - | Reserved. Always 0. |
| 8 | **DF** | **Data Fault / Rerun flag**. 1 = A data cycle fault occurred AND on RTE the processor should rerun the faulted data access. 0 = No data fault occurred, or software has completed the faulted data cycle. |
| 7 | **RM** | **Read-Modify-Write**. 1 = The faulted data cycle was part of a read-modify-write operation (TAS, CAS, CAS2). |
| 6 | **RW** | **Read/Write**. 1 = Read cycle. 0 = Write cycle. Indicates the direction of the faulted data cycle. |
| 5-4 | **SIZ** | **Size code** for the faulted data cycle. Encodes the transfer size of the bus cycle that faulted. |
| 3 | - | Reserved. Always 0. |
| 2-0 | **FC2-FC0** | **Function code (address space)** for the faulted data cycle. Encodes the address space (user data, user program, supervisor data, supervisor program, CPU space). |

### 4.3 SIZ Field Encoding

The SIZ field (bits 5-4) uses the same encoding as the external SIZ0/SIZ1 bus pins:

| SIZ1 (bit 5) | SIZ0 (bit 4) | Transfer Size |
|---------------|---------------|---------------|
| 0 | 1 | Byte (1 byte) |
| 1 | 0 | Word (2 bytes) |
| 1 | 1 | 3 bytes |
| 0 | 0 | Long word (4 bytes) |

### 4.4 FC2-FC0 Function Code Encoding

| FC2 | FC1 | FC0 | Address Space |
|-----|-----|-----|---------------|
| 0 | 0 | 0 | (Undefined, reserved) |
| 0 | 0 | 1 | User Data |
| 0 | 1 | 0 | User Program |
| 0 | 1 | 1 | (Undefined, reserved) |
| 1 | 0 | 0 | (Undefined, reserved) |
| 1 | 0 | 1 | Supervisor Data |
| 1 | 1 | 0 | Supervisor Program |
| 1 | 1 | 1 | CPU Space |

### 4.5 Instruction Stream Fault Address Space

The address space for instruction stream faults (FC, FB) is NOT explicitly in the SSW. It is implicitly the **program space** for the privilege level indicated by the S bit of the **Status Register** in the stack frame:
- S=0 -> User Program (FC = $2)
- S=1 -> Supervisor Program (FC = $6)

### 4.6 Simultaneous Faults

Data and instruction stream faults may be pending simultaneously. The fault handler must be prepared to handle **any combination** of the FC, FB, and DF bits.

---

## 5. Format $A -- Short Bus Cycle Fault Stack Frame (16 Words / 32 Bytes)

Created when bus fault occurs at an instruction boundary.

```
        15                              0
   SP   +-------------------------------+
        |        Status Register         |   +$00   (word)
        +-------------------------------+
        |                               |
        |        Program Counter         |   +$02   (long)
        |                               |
        +-------------------------------+
        | 1010  |    Vector Offset       |   +$06   (word)  Format = $A
        +-------------------------------+
        |      Internal Register         |   +$08   (word)
        +-------------------------------+
        |     Special Status Word        |   +$0A   (word)  -- SSW as defined above
        +-------------------------------+
        |   Instruction Pipe Stage C     |   +$0C   (word)  -- image of pipe stage C
        +-------------------------------+
        |   Instruction Pipe Stage B     |   +$0E   (word)  -- image of pipe stage B
        +-------------------------------+
        |                               |
        |   Data Cycle Fault Address     |   +$10   (long)  -- address of faulted data bus cycle
        |                               |
        +-------------------------------+
        |      Internal Register         |   +$14   (word)
        +-------------------------------+
        |      Internal Register         |   +$16   (word)
        +-------------------------------+
        |                               |
        |      Data Output Buffer        |   +$18   (long)  -- data being written when fault occurred
        |                               |
        +-------------------------------+
        |      Internal Register         |   +$1C   (word)
        +-------------------------------+
        |      Internal Register         |   +$1E   (word)
        +-------------------------------+

Total: 16 words = 32 bytes (SP decremented by 32)
```

### 5.1 Field Details (Format $A)

| Offset | Size | Field | Description |
|--------|------|-------|-------------|
| +$00 | word | Status Register | SR at time of exception |
| +$02 | long | Program Counter | Address of next instruction to execute |
| +$06 | word | Format/Vector | Format $A (bits 15-12 = 1010), Vector offset $008 for bus error |
| +$08 | word | Internal Register | Opaque processor internal state. Must not be modified. |
| +$0A | word | Special Status Word | Fault description (see Section 4) |
| +$0C | word | Pipe Stage C | Image of instruction pipe stage C. If FC=1 in SSW, this stage faulted and the image is invalid. Software can write the correct instruction word here and clear RC to avoid rerun. |
| +$0E | word | Pipe Stage B | Image of instruction pipe stage B. If FB=1 in SSW, this stage faulted and the image is invalid. Software can write the correct instruction word here and clear RB to avoid rerun. |
| +$10 | long | Data Cycle Fault Address | The address that was on the bus during the faulted data cycle. Valid only when DF=1 in SSW. |
| +$14 | word | Internal Register | Opaque processor internal state. Must not be modified. |
| +$16 | word | Internal Register | Opaque processor internal state. Must not be modified. |
| +$18 | long | Data Output Buffer (DOB) | Contains the data the processor was writing. Valid for write faults (RW=0, DF=1). Byte, word, and 3-byte operands are **right-justified** within the 4-byte buffer. |
| +$1C | word | Internal Register | Opaque processor internal state. Must not be modified. |
| +$1E | word | Internal Register | Opaque processor internal state. Must not be modified. |

### 5.2 Pipe Stage Addresses (Format $A)

For the short format frame, the addresses of the pipe stages are derived from the program counter:
- **Stage B address** = Program Counter + 4
- **Stage C address** = Program Counter + 2

---

## 6. Format $B -- Long Bus Cycle Fault Stack Frame (44 Words / 88 Bytes)

> **Note:** format $B is described here as the 1984 manual has it: 44 words, with the stage B address at +$20. The M68020 User's Manual of 1992 (page 6-28, table 6-5) gives 46 words (92 bytes), with the stage B address at +$24 and the data input buffer at +$2C. The emulator builds the frame of 1992.

Created when bus fault occurs mid-instruction.

```
        15                              0
   SP   +-------------------------------+
        |        Status Register         |   +$00   (word)
        +-------------------------------+
        |                               |
        |        Program Counter         |   +$02   (long)
        |                               |
        +-------------------------------+
        | 1011  |    Vector Offset       |   +$06   (word)  Format = $B
        +-------------------------------+
        |      Internal Register         |   +$08   (word)
        +-------------------------------+
        |     Special Status Word        |   +$0A   (word)  -- SSW as defined above
        +-------------------------------+
        |   Instruction Pipe Stage C     |   +$0C   (word)
        +-------------------------------+
        |   Instruction Pipe Stage B     |   +$0E   (word)
        +-------------------------------+
        |                               |
        |   Data Cycle Fault Address     |   +$10   (long)
        |                               |
        +-------------------------------+
        |                               |
        |    Internal Registers          |   +$14   (6 words = 12 bytes)
        |        (6 words)               |
        |                               |
        |                               |
        |                               |
        +-------------------------------+         +$1E (end of 6 internal words)
        |                               |
        |      Stage B Address           |   +$20   (long)  -- address used for pipe stage B fetch
        |                               |
        +-------------------------------+
        |                               |
        |    Internal Registers          |   +$24   (2 words = 4 bytes)
        |        (2 words)               |
        +-------------------------------+         +$26 (end of 2 internal words)
        |                               |
        |      Data Output Buffer        |   +$28   (long)
        |                               |
        +-------------------------------+
        |                               |
        |      Data Input Buffer         |   +$2C   (long)  -- data read from faulted read cycle
        |                               |
        +-------------------------------+
        |                               |
        |    Internal Registers          |   +$30   (20 words = 40 bytes)
        |       (20 words)               |
        |                               |
        |       ... entire internal      |
        |           processor state ...  |
        |                               |
        |                               |
        |                               |
        |                               |
        |                               |
        +-------------------------------+         +$56 (end of 20 internal words)

Total: 44 words = 88 bytes (SP decremented by 88)
```

### 6.1 Field Details (Format $B)

| Offset | Size | Field | Description |
|--------|------|-------|-------------|
| +$00 | word | Status Register | SR at time of exception |
| +$02 | long | Program Counter | Address of instruction that was executing when the fault occurred. May NOT be the instruction that generated the faulted bus cycle (due to overlapped execution). |
| +$06 | word | Format/Vector | Format $B (bits 15-12 = 1011), Vector offset $008 for bus error |
| +$08 | word | Internal Register | Opaque. Contains version number checked by RTE for validity. |
| +$0A | word | Special Status Word | Fault description (see Section 4) |
| +$0C | word | Pipe Stage C | Image of instruction pipe stage C |
| +$0E | word | Pipe Stage B | Image of instruction pipe stage B |
| +$10 | long | Data Cycle Fault Address | Address of the faulted data bus cycle |
| +$14 | 6 words | Internal Registers | Opaque processor internal state (12 bytes) |
| +$20 | long | Stage B Address | Explicit address of the stage B instruction prefetch. Used to derive stage C address (= Stage B Address - 2). |
| +$24 | 2 words | Internal Registers | Opaque processor internal state (4 bytes) |
| +$28 | long | Data Output Buffer (DOB) | Data being written during a faulted write cycle. Byte/word/3-byte operands are **right-justified**. |
| +$2C | long | Data Input Buffer (DIB) | Software writes the correctly fetched data here for faulted read cycles. Byte/word/3-byte operands are **right-justified**. |
| +$30 | 20 words | Internal Registers | Entire remaining internal processor state (40 bytes). Opaque. |

### 6.2 Pipe Stage Addresses (Format $B)

For the long format frame, pipe stage addresses come from the explicit Stage B Address field:
- **Stage B address** = value at offset +$20
- **Stage C address** = Stage B Address - 2

---

## 7. Version Number Validation

The internal register at offset **+$08** in the bus fault frames contains a **version number** that identifies which processor generated the frame. When RTE reads a bus fault frame ($A or $B), it checks this version number to ensure it was generated by the same processor type. If the version does not match, a **Format Error exception** (vector 14, offset $038) is generated. This prevents one processor from incorrectly interpreting another processor type's opaque internal state.

---

## 8. RTE Behavior for Bus Fault Frames

When RTE encounters a Format $A or $B frame:

1. The frame is first checked for **validity**:
   - The format code must be recognized.
   - The version number at +$08 must match this processor.
2. If **invalid**: a Format Error exception is generated. A normal 4-word frame is pushed **above** the faulty frame, preserving it for inspection.
3. If **valid**: the entire frame is read into internal registers and the stack is deallocated.
4. **Once the processor begins reading a valid bus fault frame, a bus error must NOT occur or the processor enters the HALTED state.**
5. For each fault indicated in the SSW:
   - If RB=1 and FB=1: rerun the stage B prefetch.
   - If RC=1 and FC=1: rerun the stage C prefetch.
   - If DF=1: rerun the faulted data access.
6. If the rerun bits are clear, the processor assumes software has already repaired the corresponding images in the frame.

---

## 9. Software Fault Handling (Virtual Memory)

### 9.1 Completing Instruction Stream Faults

For each faulted pipe stage (FC=1 or FB=1):

1. Determine the address of the faulted word:
   - **Format $A**: Stage C = PC+2, Stage B = PC+4
   - **Format $B**: Stage B = explicit field at +$20, Stage C = Stage B Address - 2
2. Determine the address space from the S bit of the stacked SR (supervisor program or user program).
3. Fetch the instruction word from the correct address/space.
4. Write it into the pipe stage image in the frame (+$0C for C, +$0E for B).
5. **Clear the rerun bit** (RC or RB) for that stage.
6. Do NOT modify the fault bits (FC, FB).

### 9.2 Completing Data Write Faults

1. Read the DOB (Data Output Buffer) from the frame (+$18 for $A, +$28 for $B).
2. Transfer the properly-sized data to the location indicated by the **Data Cycle Fault Address** (+$10) in the address space defined by the SSW (FC2-FC0).
3. Clear the **DF** bit in the SSW.

### 9.3 Completing Data Read Faults

1. Fetch the properly-sized data from the location indicated by the **Data Cycle Fault Address** (+$10) in the address space defined by the SSW (FC2-FC0).
2. Write it into the **DIB** (Data Input Buffer) at +$2C (Format $B only; Format $A does not have a DIB field -- reads at instruction boundary use the rerun mechanism).
3. Clear the **DF** bit in the SSW.

### 9.4 Read-Modify-Write Fault Handling

For RMW faults (RM=1 in SSW), the handler must:

1. Determine which instruction caused the fault (TAS, CAS, or CAS2) by examining the opword at the stacked PC.
2. **Emulate the entire instruction**, not just the faulted bus cycle. This includes:
   - The complete read-modify-write sequence (up to 4 long word transfers for CAS2).
   - Condition code computation.
   - Register transfers (modify the saved register images).
3. Clear the DF bit.
4. This is required because the processor assumes the **entire** RMW operation is completed if DF=0 and RM=1 when it reads the frame via RTE.

---

## 10. Double Bus Faults

A **double bus fault** occurs when an address error or bus error happens during exception processing for:
- A bus error
- An address error
- A reset

When a double bus fault occurs:
1. The processor **halts** and drives the HALT pin low.
2. Only an external RESET can restart the processor.
3. A retried bus cycle does NOT count as a bus error and does NOT contribute to a double bus fault.

---

## 11. Bus Error vs Address Error

- **Bus Error**: External logic asserts BERR to abort a bus cycle. Vector 2, offset $008.
- **Address Error**: Processor internally detects an attempt to prefetch an instruction from an **odd address**. No bus cycle is executed. Vector 3, offset $00C. Uses the same stack frame formats ($A or $B) as bus error, with the vector offset field set to $00C instead of $008.

---

## 12. Delayed Bus Errors

If the aborted bus cycle is an **instruction prefetch** (not a data access), the processor **delays** taking the exception. The exception is deferred until the processor actually needs the results of the aborted prefetch for further instruction execution. If the prefetched word is never needed (e.g., a branch is taken), the bus error may never be taken.

If the aborted bus cycle is a **data space access**, exception processing begins immediately.

---

## 13. Bus Error Interaction with HALT (Retry)

When BERR and HALT are both asserted simultaneously during a bus cycle, the processor enters the **retry sequence** instead of taking a bus error exception:
- The current bus cycle is terminated.
- The processor retries the same bus cycle.
- No exception is generated.
- A retried cycle does NOT contribute to a double bus fault.
- The processor will continue to retry as long as external hardware requests it.

---

## 14. Interrupt Acknowledge Bus Errors

If BERR is asserted during an interrupt acknowledge cycle (no device responds with DSACK or AVEC), the processor treats this as a **spurious interrupt** rather than a bus error:
- The spurious interrupt vector (vector 24, offset $060) is fetched instead of the bus error vector.
- Normal interrupt exception processing continues.

---

## 15. Note on MC68030

This document covers ONLY the MC68020 as specified in the MC68020 32-Bit Microprocessor User's Manual (1984). The MC68030 has its own bus error stack frame formats with a **different SSW layout** and different internal register contents. A separate analysis of the MC68030 User's Manual would be required to document those differences.
