//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// RIOM - Read I/O Processor Memory
        ///
        /// Format: H RIOM &lt;nd100-addr&gt;, &lt;buffer&gt;, &lt;count&gt;
        ///
        /// Assembly:
        ///   H RIOM &lt;nd100_addr&gt;, &lt;nd500_buffer&gt;, &lt;count&gt;  (Hex 0xFE76)
        ///
        /// Operation: Copy &lt;count&gt; halfwords from ND-100 memory to ND-500 memory
        ///   ND-100 memory[nd100-addr..nd100-addr+count] → ND-500 memory[buffer..buffer+count]
        ///
        /// Description:
        ///   Privileged instruction that copies data from the I/O processor (ND-100) memory
        ///   to ND-500 memory through the ND-500 interface. This allows the ND-500 to access
        ///   private ND-100 memory that is not directly addressable by the ND-500.
        ///
        ///   The ND-100 memory is accessed via DMA and does not interrupt ND-100 program
        ///   execution, allowing efficient data transfer between the two processors.
        ///
        /// Dual-Processor Architecture:
        ///   ND-500 systems use a companion I/O processor (ND-100) that handles peripheral
        ///   I/O operations while the ND-500 performs computation. RIOM gives the ND-500
        ///   read access to the ND-100's memory.
        ///
        ///   NOTE: there is no "WIOM" counterpart. Earlier revisions of this comment described a
        ///   RIOM/WIOM pair, but no such instruction appears in any ND-500 manual, manual index
        ///   entry, or opcode table - that prose was invented. Do not carry it into ports or tests.
        ///
        ///   HOW THE ND-500 WRITES BACK, since there is no write instruction (three routes, none
        ///   needing an opcode):
        ///     1. Ordinary STORES into shared memory. Shared memory IS directly addressable by the
        ///        ND-500 - the qualifier in "usually PRIVATE ND-100 memory, NOT DIRECTLY ADDRESSABLE
        ///        by the ND-500" is doing real work. The MMU even has a dedicated capability slot
        ///        for it: DC_SHSEG, "Shared segment (ND-100 &lt;-&gt; ND-500)", mapped SG_RW with caching
        ///        disabled (ND500_MMU_SPECIFICATION.md:440,1218).
        ///     2. The MICROCODE writes the mailbox answer into the 5MPM message block and raises
        ///        level 12. Manual p.20: "The CPU microprogram initiates and controls the DMA access
        ///        channel to the I/O-processor memory", and message buffers "may be used by the CPU
        ///        for storing extended status information". RIOM is merely the one direction that
        ///        was also exposed as a user-visible instruction.
        ///     3. Otherwise the ND-500 traps outward via MON and lets the ND-100 - which IS the
        ///        master I/O processor - do the work. The carved swapper does exactly this (MON 377B,
        ///        15 sites).
        ///   RIOM exists because none of those covers the one remaining case: reading memory the
        ///   ND-500 cannot address at all.
        ///
        /// HOW THE REAL HARDWARE DOES IT (decoded from the ND-5000 B30 microcode, 2026-07-20):
        ///   RIOM is NOT a DMA engine with a descriptor and a word counter. It is a MICROCODED
        ///   COPY LOOP: the CPU's own microprogram issues ordinary physical memory reads, one
        ///   halfword per iteration, through its own memory port. The routine (CS 012255-012272,
        ///   labels RIOM_0..RIOM_3) is:
        ///
        ///     012255 RIOM_0:  SC2 := BM01                    ; mask, bit 1
        ///     012256          ALU,AND A,MIC,STS B,SC2        ; test MIC status bit 1
        ///     012257          C,SEQ COND,MZRO -&gt; ILLEG       ; not privileged -&gt; IIC trap
        ///     012261          ... G,OPS LADDR EA2SAVE ADACT  ; operand 2's ADDRESS -&gt; EA2
        ///     012262          ... D,LC   READ ADACT          ; operand 3 (count) -&gt; LC
        ///     012263          D,DAC,DPA := SC1               ; operand 1 VALUE -&gt; DAC phys addr reg
        ///     012266 RIOM_2:  LCDECR C,SEQ INVSEQ COND,LCZ   ; decrement, exit when zero
        ///     012270 RIOM_3:  SC1 := DATA (TYP,HW)  RD,POF   ; read halfword from ND-100
        ///     012272          &lt;SC1&gt;                 WRITE    ; write halfword to ND-500, loop
        ///
        ///   The entire ND-100 access is the single field RD,POF. The ND-5000 Microprogram Guide
        ///   (ND-05.022.1:2467) defines it as "PERFORM A PHYSICAL READ WITH MMS", and the Hardware
        ///   Description (ND-05.020.01:5777) names the bus request RPOFF, "paging off read memory -
        ///   physical address translation". So the source halfword is fetched by an ordinary memory
        ///   read with paging OFF, using a raw physical address. Note "with MMS": paging is off but
        ///   the memory management system still performs a physical translation - POF is NOT the
        ///   same as the raw RD,PHYS/WR,PHYS pair.
        ///
        ///   That is why the manual can say the transfer "does not interrupt the ND-100 program
        ///   execution" (ND-05.009.4:10842): it is DMA only from the ND-100's point of view. The
        ///   ND-100 CPU is never involved because the ND-500 reaches shared/multiport memory
        ///   through its own port (on ND-5000, the MFbus channel interface MPCC on the mother
        ///   board). The ACCP is NOT on this path - its multiport commands WMPM/RMPM/TESTMPM are
        ///   documented as illegal while the microprogram is running.
        ///
        ///   There is no descriptor, no controller command, and no interface word-counter: the
        ///   counter is the microcode's own LC register and the pointers are its own EA1/EA2.
        ///
        /// Address Spaces:
        ///   - ND-500 destination: 32-bit byte address, a LOGICAL ND-500 address (manual 16.23).
        ///   - ND-100 source: a PHYSICAL WORD address (manual 16.23: "specifies the physical ND-100
        ///     address and is usually private ND-100 memory, not directly addressable by the
        ///     ND-500"). It is NOT confined to the ND-100's 64 KW logical window, and the real
        ///     microcode applies no mask at all.
        ///   - Ceiling: this emulator validates and masks at 24 bits (0xFFFFFF). That figure is an
        ///     EMULATOR CONVENTION agreed with the nd500x C emulator so the two agree - the manual
        ///     states NO address width for the RIOM path, and no other source does either.
        ///   - The ND-100 operand is mapped by CpuND500.ND100Bridge as
        ///     byteAddress = _private + nd100Address * _nd100BytesPerUnit - _nd100WindowBase.
        ///     RESOLVED 2026-07-29, refined 2026-08-23 - this note previously read
        ///     "[OPEN 2026-07-20] whether _private should be 0 for this path is UNRESOLVED",
        ///     citing the live SINTRAN source 0x210718 landing at 0x460E30 instead of the
        ///     0x420E30 the 5MPM carve documents. That question is CLOSED and the note is kept
        ///     only so the closed path is not walked again.
        ///     Nd500CpuProcessBridge DERIVES all three values from
        ///     Nd500MicrocodeServicer.ResolvePhysicalCopyAddress rather than restating the rule,
        ///     so the block-copy engine and this instruction cannot drift apart:
        ///      - _private = 0.
        ///      - scale = Resolve(1) - Resolve(0): 2 bytes per unit on the ND500 3022, where
        ///        SINTRAN's CNVWADR emits a physical WORD address; 1 on the octobus, where it
        ///        emits a BYTE offset inside the 5MPM window.
        ///      - windowBase = Nd500AddressBase - Resolve(0): 0x420000 on ND500 (the resolver
        ///        returns an ABSOLUTE ND-100 byte address and the CPU reads through RouteToMpm,
        ///        where ND-500 address 0 IS the window start, so the base must come OFF), 0 on
        ///        the octobus (the operand is already window-relative).
        ///     Left at 0, the swapper's single RIOM mapped 0x00210718 to 0x00420E30 - 4 MB into
        ///     an 8 MB window, backed but never written - so it transferred zeros and SINTRAN
        ///     printed "Fatal error from Swapper". Correct target: 0x00000E30.
        ///     STILL TRUE, AND IT IS THE DANGEROUS PART: the field initialiser is
        ///     _private = 0x40000 with scale 2, the ND500 convention. A path that never calls
        ///     SetND100AddressMapping silently gets ND500 behaviour instead of failing, which
        ///     on an octobus transport reproduces the original fault exactly. Check that the
        ///     "ND-100 mapping set: base=... bytesPerUnit=... windowBase=..." line was logged
        ///     before concluding anything about a RIOM that read zeros.
        ///     The RIOM tests cannot detect any of this: they seed data with WriteND100Word,
        ///     which applies the same bias in both directions, so they pass either way. Do not
        ///     treat the tests as evidence that the mapping is right.
        ///
        /// Operands:
        ///   Operand 1 (ND-100 Address, Read):
        ///     - Source address in I/O processor memory (ND-100 word address)
        ///     - Usually private ND-100 memory, not directly ND-500 addressable
        ///     - Addressing modes: LOCAL, RECORD, CONSTANT, REGISTER, PRE_INDEXED, ABSOLUTE
        ///     - Data type: Word (physical ND-100 address)
        ///
        ///   Operand 2 (Buffer, Write):
        ///     - Destination buffer in ND-500 memory. The manual declares it &lt;buffer/w/H&gt; and says
        ///       "&lt;buffer&gt; is a logical ND-500 address". Its EFFECTIVE ADDRESS is the destination;
        ///       it is never dereferenced.
        ///     - Addressing modes: LOCAL, RECORD, PRE_INDEXED, ABSOLUTE (+ the indirect/post-indexed
        ///       variants). REGISTER and CONSTANT are ILLEGAL - see below.
        ///     - Data type: Halfword
        ///
        ///     WHY REGISTER AND CONSTANT ARE ILLEGAL HERE [V, settled 2026-07-20]:
        ///       The microcode fetches this operand with a LADDR request (CS 012261,
        ///       "LADDR EA2SAVE ADACT"). LADDR is value 1 of the microword MEMORY field - "perform a
        ///       LADDR request" - the same field position that otherwise holds READ / WRITE / RD,POF.
        ///       So operand 2 is resolved by a LOAD-ADDRESS request, not a data access. The manual's
        ///       rule for that request is explicit, ND-05.009.4 section 15.4 (line 9435):
        ///         "The address of the operand is loaded into the specified register.
        ///          Registers and constants have no address in memory and are illegal as operands."
        ///       A register has no address to load, so REGISTER cannot satisfy the request. This is
        ///       also an independent second confirmation for CONSTANT, which section 2215 already
        ///       forbids as a destination.
        ///       NOTE: this was NOT decided from the manual's per-instruction addressing-mode table.
        ///       That table exists (around line 14985-15046) but OCR has destroyed its column
        ///       alignment, making it unusable. Do not cite it.
        ///
        ///   Operand 3 (Count, Read):
        ///     - Number of halfwords to transfer (0-65535)
        ///     - Addressing modes: LOCAL, RECORD, CONSTANT, REGISTER, PRE_INDEXED, ABSOLUTE
        ///       (unverified - repo-authored, like every allowedModes list in both emulators)
        ///     - Data type: Halfword
        ///
        /// Trap conditions:
        ///   - Addressing traps: Invalid address, page fault, protection violation
        ///   - Illegal instruction code (IIC): Not in supervisor mode (requires PIA bit set).
        ///     Microcode equivalent: CS 012256-012257 ANDs MIC,STS with bit 1 and jumps to ILLEG.
        ///   - Illegal operand value (IOV, trap 16): "Operand values exceeding the legal range"
        ///     (ND-05.009.4:2132) - a VALUE check. Used here for the address-range guard.
        ///   - Illegal operand specifier (IOS, trap 34): raised for a REGISTER or CONSTANT buffer
        ///     operand (IMPLEMENTED - see the operand-2 specifier check in the body). Evidence: the
        ///     buffer is fetched by a LADDR request (microcode CS 012261), and manual section 15.4
        ///     states "Registers and constants have no address in memory and are illegal as operands".
        ///     Its definition (ND-05.009.4:2215) covers instructions that "do not allow register or
        ///     constant operands". Do NOT use IOV for that case - IOV is about values, IOS about
        ///     specifiers. The manual lists IOS per-instruction inconsistently (section 15.4's own
        ///     trap line omits it despite the prose forbidding registers) because IOS is raised by the
        ///     operand decode generally, so its absence from section 16.23's trap list is not evidence.
        ///
        /// Data status bits:
        ///   - UNAFFECTED. ND-05.009.4 section 16.23: "Data status bits: Unaffected".
        ///     RIOM must not touch Z/S/C/O - an earlier version set Z when count == 0.
        ///
        /// Performance:
        ///   - Execution: Variable, depends on transfer size
        ///   - Overhead: ~10 cycles
        ///   - Transfer: ~2 cycles per halfword
        ///   - Total: ~(10 + 2×count) cycles
        ///   - DMA access does not interrupt ND-100 execution
        ///
        /// Key Characteristics:
        ///   - Supervisor-only DMA transfer from I/O processor to ND-500 memory
        ///   - Accesses ND-100 private memory not directly addressable by ND-500
        ///   - Halfword (16-bit) transfers only
        ///   - IIC trap if not in supervisor mode
        ///   - IOV trap on an out-of-range address; IOS trap on an illegal REGISTER/CONSTANT buffer
        ///     specifier (both implemented - see Trap conditions)
        ///   - Does not interrupt ND-100 execution (second memory port, not bus stealing)
        ///   - Essential for inter-processor communication
        ///   - Read-only: there is no write-back counterpart instruction
        ///
        /// Common Use Cases:
        ///   - Accessing I/O processor private memory
        ///   - Inter-processor data transfer
        ///   - Reading I/O processor status/configuration
        ///   - Debugging I/O processor state
        ///   - Shared memory communication between processors
        ///   - Reading device controller buffers via ND-100
        ///
        /// Usage Examples:
        ///   Example 1: Copy one page from ND-100 memory
        ///     H RIOM 66000B:W, PG, 1024        % Copy 1024 halfwords
        ///
        ///   Example 2: Read I/O processor status
        ///     H RIOM IOP_STATUS_ADDR:W, STATUS_BUFFER, 16
        ///
        ///   Example 3: Variable-sized transfer
        ///     H RIOM SOURCE_ADDR, DEST_BUFFER, B.TRANSFER_SIZE
        ///
        ///   Example 4: live SINTRAN case - the ND-500 swapper's message intake
        ///     H RIOM SWPINFO_PTR, MSG_BUFFER, COUNT
        ///     % SWPINFO_PTR and MSG_BUFFER are ABSOLUTE operands. SINTRAN writes the physical
        ///     % ND-100 word address of SWPINFO into the first cell (answering MON 377B); the
        ///     % message is deposited AT the address of the second operand.
        ///
        /// Reference: ND-500 Reference Manual, ND-05.009.4 section 16.23 (Read I/O processor memory).
        ///   Format per the manual: H RIOM &lt;ND-100 addr/r/W&gt;,&lt;buffer/w/H&gt;,&lt;no of halfwords&gt;
        ///   - the /r/ and /w/ are the manual's operand-direction notation, so operand 1 is READ as a
        ///   Word and operand 2 is WRITTEN; "&lt;buffer&gt; is a logical ND-500 address".
        /// Documentation: nd500x/docs/instructions/asm/riom.md
        ///
        /// IMPLEMENTATION STATUS: FULLY IMPLEMENTED
        /// Uses ND100Bridge for address translation and memory access
        /// </summary>
        void Riom()
        {
            var fi = regs.fetchedInstruction;

            // Validate operand count - RIOM requires exactly 3 operands
            if (fi.OperandCount != 3)
            {
                // DEBUG: Logger.Log($"ND-500: RIOM expects 3 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Check supervisor mode - RIOM is a privileged instruction
            // PIA (Privileged Instruction Allowed) bit must be set
            if (!regs.ST.PIA)
            {
                // DEBUG: Logger.Log($"ND-500: RIOM requires supervisor mode at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                cpu.TrapIllegalInstruction(regs.PC, "RIOM requires supervisor mode (PIA bit not set)");
                return;
            }

            // Read operands:
            // Operand 0: ND-100 source address (PHYSICAL word address in I/O processor space)
            // Operand 1: ND-500 destination buffer (its EFFECTIVE ADDRESS - see below)
            // Operand 2: Count of halfwords to transfer
            //
            // (An older comment here claimed the source is "read as Halfword to avoid
            // sign-extension - ND-100 uses 16-bit address space". That was wrong on both counts and
            // was the actual bug: see the DataType.W discussion immediately below.)
            //
            // Operand 0 is a READ operand: its VALUE is the ND-100 source address, and it is a WORD.
            // Manual ND-05.009.4 section 16.23 declares it &lt;ND-100 addr/r/W&gt;. Corroborated three
            // ways: the /r/W notation; the microcode entry stub at CS 000745, which reads the
            // operand into SC1 with NO TYP,HW (i.e. full word) before loading it into the DAC
            // physical-address register at CS 012263; and the instruction metadata's own operand
            // template 0x0001FFE8, whose size field 0x08 = O_WS = word-only.
            // Live evidence (SINTRAN L swapper, 2026-07-20): SINTRAN answers the swapper's MON 377B
            // by writing 0x00210718 into the cell this operand names (ABSOLUTE mode, ea=0x080240B4).
            // 0x210718 is an ND-100 WORD address - x2 = 0x420E30, the 5MPM message buffer named in
            // the 3022 MSGHDR link field. Reading it with DataType.H truncated it to 0x0021.
            uint nd100SourceAddr = (uint)ReadOperandValue(fi.Operands[0], DataType.W, 4);

            // Operand 1 is a WRITE operand ("Operand 2 (Buffer, Write)" in the spec above): the
            // transfer destination is its EFFECTIVE ADDRESS, not its contents. Manual section 16.23
            // declares it &lt;buffer/w/H&gt; and states "&lt;buffer&gt; is a logical ND-500 address"; the
            // microcode obtains it with a LADDR (load-address) request at CS 012261. "Read the
            // value" is never the right rule here; it only looked right because the old unit tests
            // encoded the buffer as a CONSTANT whose value happened to equal its address - and
            // CONSTANT is not even a legal mode for this operand.
            // Live decode: op1 mode=ABSOLUTE ea=0x080240BC with CONTENTS 0 - dereferencing sent the
            // whole transfer to ND-500 address 0 (trap: write at 0x00000002).
            // Carved corroboration (swapper-k01-pseg.asm): the swapper NEVER stores to 0x240BC; every
            // reference is a LOAD, including `r:= $1000440274` on the line straight after
            // `h riom $1000440264,$1000440274,$1000440074+`. It reads the message OUT of that buffer,
            // which only works if RIOM filled the buffer AT that address.
            // OPERAND 2 SPECIFIER CHECK - raise IOS for a REGISTER or CONSTANT buffer.
            // The buffer is obtained by a LADDR (load-address) request: microcode RIOM_1 at
            // CS 012261 = `LADDR EA2SAVE ADACT` (LADDR is value 1 of the microword MEMORY field, the
            // same field slot that otherwise carries READ / WRITE / RD,POF - so operand 2 is resolved
            // by a load-ADDRESS request, not a data access). Manual ND-05.009.4 section 15.4 states
            // the rule for that request verbatim: "The address of the operand is loaded into the
            // specified register. Registers and constants have no address in memory and are illegal
            // as operands." A register or constant has no effective address, so
            // fi.Operands[1].EffectiveAddress would be garbage and the transfer would corrupt memory.
            // The correct trap is IOS (Illegal Operand Specifier, trap 34), NOT IOV (trap 16). IOS is
            // "illegal operand specifier" and its definition (ND-05.009.4:2215) covers instructions
            // that "do not allow register or constant operands"; IOV is "operand values exceeding the
            // legal range" (:2132) - a VALUE check, unrelated. TrapIllegalOperand() raises IOS.
            // (The manual lists IOS per-instruction inconsistently - section 15.4's own trap line
            // omits it despite the prose forbidding registers - because IOS is raised by the operand
            // decode generally, so its absence from section 16.23's trap list is not evidence.)
            // Both CONSTANT forms are address-less: CONSTANT_SHORT ($0-$63 in the address byte) and
            // CONSTANT ($value with a data part), plus REGISTER (r1-r4).
            AddressingMode bufMode = fi.Operands[1].Mode;
            if (bufMode == AddressingMode.REGISTER ||
                bufMode == AddressingMode.CONSTANT ||
                bufMode == AddressingMode.CONSTANT_SHORT)
            {
                cpu.TrapIllegalOperand(regs.PC,
                    $"RIOM buffer operand has illegal addressing mode {bufMode} (a register or " +
                    $"constant has no address in memory; ND-05.009.4 section 15.4)");
                return;
            }

            uint nd500DestAddr = fi.Operands[1].EffectiveAddress;

            // The count operand is a WORD, not a halfword - CORRECTED 2026-07-29.
            //
            // The manual's format line types operands 1 and 2 explicitly (/W and /H) and gives
            // operand 3 NO type at all: "H RIOM <ND-100 addr/r/W>,<buffer/w/H>,<no of halfwords>"
            // (ND-05.009.4 section 16.23). "no of halfwords" says what the value MEANS - it does
            // not make the value itself a halfword. See the metadata in Instructionset.Init.cs.
            //
            // Measured proof, from the live swapper's post-indexed count table (an array of 32-bit
            // words at VA 0x0802403C, index 5, entry = 0x00000046):
            //   read as H (2 bytes) -> the big-endian HIGH halfword, 0x0000  => transfers NOTHING
            //   read as W (4 bytes) -> 0x46 = 70 halfwords = 140 bytes       => correct
            // The H read is doubly wrong: before the metadata was fixed the post-index scale was
            // also 2, which landed misaligned at 0x24046 and returned the LOW halfword of a
            // DIFFERENT entry (15) - a plausible-looking count that was pure coincidence.
            uint count = (uint)ReadOperandValue(fi.Operands[2], DataType.W, 4);

            // D4 DIAGNOSTIC (2026-07-20) - THE INVESTIGATION THIS SERVED IS NOW CLOSED.
            //
            // History, kept because it records how the bug was actually caught: live SINTRAN L drove
            // the real swapper into this instruction and the transfer went to ND-500 address 0
            // (trap: write to VA 0x00000002), i.e. operand 1 evaluated to ZERO when it should yield
            // the buffer at 0x080240BC. Carved call site:
            //   `h riom $1000440264,$1000440274,$1000440074+` at PSEG 0x82EE
            // and the swapper LOADS the message back out of 0x240BC immediately afterwards (it never
            // stores there anywhere in the segment), so the buffer really is that address. SINTRAN
            // had already supplied the source pointer 0x00210718 into 0x240B4 via its MON 377B
            // answer. This capture was added to log what each operand decoded to BEFORE changing any
            // semantics, because the then-existing tests encoded the destination as a CONSTANT whose
            // value IS the address, which made the read-the-value model look defensible.
            //
            // Both questions are now settled from the manual and the microcode (see the operand
            // documentation above), so this capture no longer informs anything.
            //
            // WARNING - CLEANUP OWED: this builds an interpolated string on EVERY RIOM execution,
            // including 1024-halfword bulk transfers, which breaks the project's no-allocation rule
            // on a hot path. It should be deleted, or gated behind a debug flag like the commented-
            // out Logger.Log calls around it. Left in place only because removing it is a behaviour
            // change to cpu.LastRiomDecode, which the D4 harness may still read.
            cpu.LastRiomDecode =
                $"RIOM @PC=0x{regs.PC:X8}: src=0x{nd100SourceAddr:X8} dest=0x{nd500DestAddr:X8} count={count} " +
                $"| op0 mode={fi.Operands[0].Mode} ea=0x{fi.Operands[0].EffectiveAddress:X8}" +
                $" | op1 mode={fi.Operands[1].Mode} ea=0x{fi.Operands[1].EffectiveAddress:X8}" +
                $" | op2 mode={fi.Operands[2].Mode} ea=0x{fi.Operands[2].EffectiveAddress:X8}";

            // Validate count - must fit in 16 bits (halfword range 0-65535).
            //
            // NOTE: this branch became REACHABLE on 2026-07-29, when the count operand read was
            // widened from a halfword to a word (see above) - a word can carry more than 0xFFFF.
            // It was previously dead code. Do NOT read its existence as evidence that the hardware
            // range-checks the count: it does not (see the microcode note below). This is an
            // emulator guard against a decode gone wrong, matching the same 16-bit ceiling the
            // manual's operand description states ("Number of halfwords to transfer (0-65535)").
            //
            // The real microcode does NO count validation at all: CS 012262 loads the operand
            // straight into LC and CS 012266 loops on LCDECR / COND,LCZ. A count of 0 therefore
            // simply transfers nothing, which is why the status bits must be left alone rather than
            // signalling the empty case (see the flags note at the end of this method).
            if (count > 0xFFFF)
            {
                // DEBUG: Logger.Log($"ND-500: RIOM invalid count {count} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                cpu.TrapIllegalOperand(regs.PC, $"RIOM count {count} exceeds halfword range");
                return;
            }

            // Validate the ND-100 source against the PHYSICAL word-address space, not a 16-bit
            // logical bank. The source is a physical WORD address: the live swapper is given
            // 0x210718 by SINTRAN, which a 0xFFFF limit would reject outright (0x210718 * 2 =
            // byte 0x420E30, the 5MPM message buffer - corroborated in two NDInsight carve docs).
            //
            // The 24-bit ceiling is an EMULATOR CONVENTION, deliberately matched with the nd500x C
            // emulator so the two implementations agree. It is NOT a hardware fact: ND-05.009.4
            // section 16.23 states no address width for the RIOM path, no other manual does either,
            // and the real microcode masks nothing whatsoever. If a real width is ever established,
            // change it here AND in nd500x src/cpu/instructions/IO/Riom.c + src/cpu/cpu.c together.
            if (nd100SourceAddr > 0xFFFFFF)
            {
                // DEBUG: Logger.Log($"ND-500: RIOM invalid ND-100 address 0x{nd100SourceAddr:X8} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                cpu.TrapIllegalOperand(regs.PC, $"RIOM ND-100 word address 0x{nd100SourceAddr:X8} exceeds the 24-bit ND-100 address space");
                return;
            }

            // DEBUG: Logger.Log($"ND-500: RIOM transfer: ND-100[0x{nd100SourceAddr:X4}] → ND-500[0x{nd500DestAddr:X8}], count={count} halfwords at PC={regs.PC:X8}", Logger.LogLevel.Machine);

            // DIAGNOSTIC (2026-07-29): record what this RIOM actually did. The swapper's whole
            // start-up hinges on one RIOM (swapper-k01-pseg.asm:10577) landing on the right
            // ND-100 memory, and without this it is impossible to tell "never executed" apart
            // from "executed against the wrong address". Counters only - no behaviour change.
            cpu.RiomCount++;
            cpu.LastRiomSource = nd100SourceAddr;
            cpu.LastRiomDest = nd500DestAddr;
            cpu.LastRiomHalfwords = count;
            cpu.LastRiomMappedByte = cpu.MapND100ToPhysical(nd100SourceAddr);

            // ==============================================================================
            // THE TRANSFER LOOP  (mirrors microcode RIOM_2/RIOM_3, CS 012266-012272)
            // ==============================================================================
            //
            // Copy `count` halfwords from ND-100 memory to ND-500 memory, one halfword per
            // iteration - the same shape as the real microcoded loop, which is NOT a hardware DMA
            // engine (see the mechanism section in the doc comment above).
            //
            // Address spaces:
            //   - ND-100 source: WORD address, so +1 per halfword. The bridge multiplies by 2 to
            //     reach a byte address. Corresponds to microcode RD,POF (physical read, paging off).
            //   - ND-500 dest:   BYTE address, so +2 per halfword. Corresponds to the plain WRITE
            //     microword at CS 012272, which goes through the normal MMU-translated path.
            //
            // Note the asymmetry is real and intentional: the ND-100 side is a PHYSICAL access, the
            // ND-500 side a LOGICAL one. That is exactly what the manual says - "the &lt;ND-100 addr&gt;
            // specifies the physical ND-100 address ... &lt;buffer&gt; is a logical ND-500 address".
            //
            // Emulator implementation:
            //   - cpu.ReadND100Word() applies the _private bias and big-endian assembly.
            //   - WriteMemoryValue() applies ND-500 MMU translation, protection checks and
            //     addressing traps, so a bad destination faults here rather than silently writing.
            //   - The loop is immediate; no cycle-accurate timing is modelled.
            // ==============================================================================

            for (uint i = 0; i < count; i++)
            {
                // Calculate addresses for this transfer iteration.
                //
                // ND-100 address: word-based, 24-bit physical (NOT wrapped at 16 bits - real
                // sources such as the swapper's 0x210718 live well above 0xFFFF).
                //
                // The mask is only reachable by a transfer that CROSSES the ceiling, since the
                // pre-check above already rejects a starting address beyond it. In that crossing
                // case this silently wraps instead of trapping, which has no microcode basis (the
                // hardware masks nothing). Trapping would arguably be more faithful; left as a wrap
                // because the ceiling itself is a convention, not a hardware limit.
                // The step is 1 under the ND500 3022 WORD-address convention and 2 under the
                // octobus 5MPM BYTE-offset convention - a halfword is one word but two bytes.
                // Taken from the bridge so the unit here always agrees with the unit
                // ReadND100Word maps with. See CpuND500.ND100Bridge._nd100BytesPerUnit.
                uint nd100Addr = (nd100SourceAddr + i * cpu.ND100OperandStepPerHalfword) & 0xFFFFFF;

                // ND-500 address: byte-based, each halfword is 2 bytes
                uint nd500Addr = nd500DestAddr + (i * 2);

                // Read halfword from ND-100 memory via the bridge. Microcode equivalent: RD,POF at
                // CS 012270 ("perform a physical read WITH MMS" - paging off, but the MMS still
                // performs a physical translation; POF is not the same as the raw RD,PHYS).
                // The bridge handles:
                //   - the _private bias into the shared RAM array (see the [OPEN] note above -
                //     with _private = 0x40000 this lands 0x40000 above the carved 5MPM address)
                //   - big-endian to host byte order assembly
                //   - the physical memory access itself
                // Deliberately calls the uint overload: the ushort overloads on the bridge cannot
                // express a real physical source address and would silently truncate it.
                ushort data = cpu.ReadND100Word(nd100Addr);

                // Write halfword to ND-500 memory
                // WriteMemoryValue handles:
                //   - Virtual to physical address translation (MMU)
                //   - Protection checks
                //   - Addressing traps
                WriteDataOf(fi.Operands[1], nd500Addr, data, 2);

                // Debug trace for first and last transfers (avoid log spam for large transfers)
                if (i == 0 || i == count - 1 || count <= 4)
                {
                    // DEBUG: Debug.WriteLine($"  RIOM[{i}]: ND-100[0x{nd100Addr:X4}] = 0x{data:X4} → ND-500[0x{nd500Addr:X8}]");
                }
            }

            // Status flags: RIOM leaves them ALONE.
            // ND-05.009.4 section 16.23 states "Data status bits: Unaffected" for this instruction.
            // An earlier version set Z when count == 0 (and a unit test asserted it), which would
            // clobber a caller's condition code across a DMA transfer.
            // DEBUG: Logger.Log($"ND-500: RIOM completed: {count} halfwords transferred at PC={regs.PC:X8}", Logger.LogLevel.Machine);

            // NOTE on "DMA": the manual calls this a DMA access that "does not interrupt the ND-100
            // program execution", and that is true - but only from the ND-100's point of view. On
            // the ND-500 side there is no DMA controller: the microprogram itself issues the reads
            // one halfword at a time through its own memory port (on ND-5000, the MFbus channel
            // interface MPCC). The ND-100 CPU is uninvolved because the memory is reached through a
            // second port, not because a controller stole its bus cycles.
            //
            // In this emulator:
            //   - the transfer is immediate; no cycle counting is modelled
            //   - both processors share one host RAM array, biased by _private
            //   - the bridge provides the ND-100-side address translation
        }
    }
}
