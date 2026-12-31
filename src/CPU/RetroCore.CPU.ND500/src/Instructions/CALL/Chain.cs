//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// CHAIN - Load Address of Multilevel Chain
        ///
        /// Format: Wn CHAIN &lt;address/aa/W&gt;, &lt;offset/r/W&gt;, &lt;no. of levels/r/W&gt;
        ///
        /// Assembly:
        ///   Wn CHAIN (load address of multilevel chain to register)  Hex 0xFD6C+(n-1)
        ///
        /// Operation:
        ///   &lt;address&gt; → Wn
        ///   for i in (1..&lt;no. of levels&gt;) do
        ///     while ((Wn)+&lt;offset&gt;) ≠ 0
        ///       ((Wn) + &lt;offset&gt;) → Wn
        ///   enddo
        ///
        /// Description:
        ///   Follow a link chain &lt;no. of levels&gt; steps and load the specified register
        ///   with the base address of the next data element.
        ///
        ///   This instruction is used by language processors (Pascal, Algol, etc.) for
        ///   accessing variables declared in an outer procedure's scope. It traverses
        ///   the static link chain in stack frames to find the appropriate scope.
        ///
        ///   - &lt;offset&gt; is usually the B-relative address of the static link
        ///   - &lt;address&gt; is usually the current B register value
        ///   - &lt;no. of levels&gt; is the difference between current static level
        ///     and the level where the variable was declared
        ///
        ///   Special cases:
        ///   - If next link in chain is zero: operation terminates, Wn contains
        ///     last element (pointing to zero), K flag is set (no IOV trap, see below)
        ///   - If &lt;no. of levels&gt; is negative: IOV trap
        ///   - If &lt;no. of levels&gt; is zero: equivalent to LADDR instruction
        ///
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Illegal operand value (IOV)
        ///
        /// Data status bits:
        ///   Last address.signbit → S
        ///   K flag set if zero link encountered
        ///
        /// Reference: ND-500 Reference Manual, §15.7
        /// Documentation: nd500x/docs/instructions/asm/chain.md
        /// </summary>
        void Chain()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 3)
            {
                // DEBUG: Logger.Log($"ND-500: CHAIN expects 3 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read operands:
            // Operand 0: Starting address. Per the manual (§15.7) this operand is typed
            //   <address/aa/W> - an ADDRESS operand, exactly like LADDR's operand. CHAIN's operation
            //   is "<address> -> Wn" then follow the chain, so operand 0 contributes its EFFECTIVE
            //   ADDRESS, NOT the memory value stored at it. This used to call ReadOperandValue, which
            //   read the value AT the address (0) instead of the address itself, so I1 came out 0
            //   while the microword (correct) loaded the EA, e.g. B+100 = 0x2064. Mirror Laddr.cs,
            //   which resolves the same address operand via Operands[0].EffectiveAddress.
            // Operand 1: Offset to static link field (usually B-relative) - a VALUE (<offset/r/W>).
            // Operand 2: Number of levels to traverse - a VALUE (<no. of levels/r/W>).
            //   A CONSTANT operand carries its value, not an address: "chain $12288,$0,$0"
            //   must start at 0x3000, and a constant has no effective address, so the field
            //   read zero. Same split as the C reference Chain.c.
            uint address = fi.Operands[0].Mode == AddressingMode.CONSTANT
                    || fi.Operands[0].Mode == AddressingMode.CONSTANT_SHORT
                ? (uint)fi.Operands[0].ConstantValue
                : fi.Operands[0].EffectiveAddress;
            uint offset = (uint)ReadOperandValue(fi.Operands[1], DataType.W, 4);
            int levels = (int)ReadOperandValue(fi.Operands[2], DataType.W, 4);

            // ABORT GUARD for the operand reads themselves - both of the ReadOperandValue calls
            // above can take an addressing trap, and both of their results feed a branch where a
            // faulted-to-0 value means something specific: levels == 0 is the manual's LADDR
            // equivalent (it writes the target register and returns as if successful), and an
            // offset of 0 would walk the wrong field of every frame. Catch it before either.
            if (cpu.InstructionAborted)
            {
                cpu.CountAbortGuard(AbortGuardSite.Chain);
                return;
            }

            // Check for negative levels. Manual section 15.7 calls this an ILLEGAL OPERAND VALUE
            // condition - IOV (ST bit 16, IGNORABLE), NOT IOS (bit 34, illegal operand SPECIFIER).
            // The specifier is perfectly legal; its value is not. Raising IOS here made LED die in
            // a non-ignorable trap it never asked for.
            if (levels < 0)
            {
                // DEBUG: Logger.Log($"ND-500: CHAIN illegal operand value - negative levels {levels} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                // fi.StartAddress, not regs.PC: PC has already been advanced past this instruction,
                // so regs.PC would blame the NEXT one as the trapping P.
                // The rest is as with 0 levels: the register gets the start address, and the status follows it
                // (005354B-005356B, 005350B; ND-5000: 010424B-010427B, 010441B).
                WriteIntegerRegister(fi.TargetRegister, address);
                SetStatusOfChain(address);
                regs.ST.K = IsZeroLink(address);
                cpu.TrapIllegalOperandValue(fi.StartAddress, $"CHAIN: negative level count {levels}");
                return;
            }

            // Z and S follow the address in the register, C and O are reset. The manual (15.7) names only S; both
            // microprograms save the whole status (005350B, 010441B). They are written where
            // the instruction ends, never before a link read that can fault.
            // Store starting address in target register
            uint currentAddr = address;

            // Special case: levels == 0 is equivalent to LADDR (just load address)
            if (levels == 0)
            {
                WriteIntegerRegister(fi.TargetRegister, currentAddr);
                SetStatusOfChain(currentAddr);
                regs.ST.K = IsZeroLink(currentAddr); // on when the start address itself is 0 (005356B)
                // DEBUG: Logger.Log($"ND-500: CHAIN with levels=0 (LADDR equivalent) loaded 0x{currentAddr:X8} to R{fi.TargetRegister} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // A start address of 0 is an empty list: K is set and no link is read (005341B-005343B; ND-5000: 010433B-010435B).
            if (IsZeroLink(currentAddr))
            {
                regs.ST.K = true;
                WriteIntegerRegister(fi.TargetRegister, currentAddr);
                SetStatusOfChain(currentAddr);
                return;
            }

            // Traverse the static link chain
            for (int i = 0; i < levels; i++)
            {
                // Read the next link: memory[currentAddr + offset]
                uint nextLink = ReadMemory(currentAddr + offset, 4);

                // ABORT GUARD - inside the loop, immediately after the read and BEFORE the
                // zero-link test, because on this instruction 0 is the manual's own sentinel.
                //
                // A fault does not unwind (CpuND500.Trap.cs:430; CpuND500.Memory.cs:173 returns 0
                // for an aborted read), so a page fault on the link read is indistinguishable from
                // a genuine end-of-chain unless it is caught here. Left unguarded the fault is
                // silently reclassified into a completely different architectural event: K is set,
                // the register is written with the current address, and an ILLEGAL OPERAND VALUE
                // trap is raised per 15.7 - a page fault reported as a program error.
                //
                // This matters here more than anywhere else in the family. CHAIN is the static-link
                // walker language processors use for outer-scope variable access (see the operation
                // note above), so it walks stack frames by construction - and stack frames are
                // precisely the pages measured faulting under this workload. A wrongly-reported IOV
                // reads as a bug in the guest program, not in the emulator, which is the kind of
                // mistake that survives for weeks.
                //
                // Nothing above in this iteration has been committed, and the register write plus
                // the S/K flag updates all happen after the loop or inside the branch below, so
                // returning here leaves the instruction cleanly retryable.
                if (cpu.InstructionAborted)
                {
                    cpu.CountAbortGuard(AbortGuardSite.Chain);
                    return;
                }

                // Check for zero link (end of chain before expected level)
                if (IsZeroLink(nextLink))
                {
                    // DEBUG: Logger.Log($"ND-500: CHAIN encountered zero link at level {i + 1}/{levels} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                    // Manual section 15.7: "If the next link in the chain is zero, the operation is
                    // terminated, Wn will contain the last element in the link (pointing to a zero
                    // location) and the K flag is set. This will also cause an ILLEGAL OPERAND VALUE
                    // trap condition."
                    // The last sentence is not what the machines do. The ND-5000 (words 010435B, 010440B)
                    // and the ND-500 (its microprogram run on the LINKER's own CHAIN instructions) set K,
                    // write the register and leave IOV off; only a negative level count sets it. The
                    // microprogram goes before the manual's text (owner's decision, 2026-11-23).
                    // Programs that walk a possibly-empty list with a huge level count (LED and the
                    // LINKER do exactly this) go on with K set.
                    // Set K flag to indicate zero link encountered
                    regs.ST.K = true;
                    // Store current address (pointing to zero location) in target register
                    WriteIntegerRegister(fi.TargetRegister, currentAddr);
                    // S reflects the sign bit of the address actually loaded, exactly as on the
                    // normal completion path below.
                    SetStatusOfChain(currentAddr);
                    return;
                }

                // Follow the link
                currentAddr = nextLink;

                // DEBUG: Logger.Log($"ND-500: CHAIN level {i + 1}/{levels}: followed link to 0x{currentAddr:X8}", Logger.LogLevel.Machine);
            }

            // Store final address in target register
            WriteIntegerRegister(fi.TargetRegister, currentAddr);

            // Set S flag based on sign bit of final address
            SetStatusOfChain(currentAddr);

            // Clear K flag (successful traversal, no zero links)
            regs.ST.K = false;

            // DEBUG: Logger.Log($"ND-500: CHAIN completed: traversed {levels} levels, final address=0x{currentAddr:X8} in R{fi.TargetRegister} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
        }

        /// <summary>
        /// Sets the data status bits CHAIN leaves for the address it loaded: Z and S follow it, and C and O are off.
        /// </summary>
        /// <param name="address">
        /// The address in the register.
        /// </param>
        private void SetStatusOfChain(uint address)
        {
            regs.ST.S = (address & 0x80000000) != 0;
            regs.ST.Z = address == 0;
            regs.ST.C = false;
            regs.ST.O = false;
        }

        /// <summary>
        /// Tells if a link ends the chain.
        /// </summary>
        /// <remarks>
        /// The ND-500 looks at the address inside the segment only: the mask of 005335B is 777777777B, so address 0 of any segment
        /// ends the chain (005341B, 005344B). The ND-5000 looks at the whole word (010413B, 010433B).
        /// </remarks>
        /// <param name="link">
        /// The start address or a link that was read.
        /// </param>
        /// <returns>
        /// True when the chain ends here.
        /// </returns>
        private bool IsZeroLink(uint link)
        {
            const uint AddressInSegment = 0x07FFFFFF;
            return cpu.Generation == Servicer.Nd500Generation.ND500 ? (link & AddressInSegment) == 0 : link == 0;
        }
    }
}
