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
        /// CALL - Call subroutine absolute
        /// 
        /// Format: CALL &lt;&lt;subr. addr.&gt;&gt;, &lt;no of arg/s/BY&gt;, &lt;arg1/aa/W&gt;, ..., &lt;argn/aa/W&gt;
        /// 
        /// Assembly:
        ///   CALL (call subroutine absolute) Hex 0x00C3
        /// 
        /// Operation:
        ///   Calculate the effective addresses of the arguments and prepare for 
        ///   the entry point at &lt;&lt;subr. addr.&gt;&gt;. Jump to the subroutine entry 
        ///   point found at that address.
        /// 
        /// Description:
        ///   Call the subroutine specified by &lt;&lt;subr. addr.&gt;&gt;. The subroutine 
        ///   address is a direct operand in the four bytes following the instruction 
        ///   code. It must refer to an entry point instruction, otherwise an 
        ///   instruction sequence error trap condition occurs.
        ///   
        ///   The &lt;no of arg&gt; operand must be a constant byte integer. The effective 
        ///   addresses of the arguments in the instruction are calculated and stored 
        ///   for use by the entry point instruction. The arguments are always 
        ///   interpreted as word integer.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Call trap (CT)
        ///   - Illegal operand specifier (IOS)
        ///   - Instruction sequence error (ISE)
        /// 
        /// Data status bits: Unaffected
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 13.8
        /// </summary>
        void Call()
        {
            var fi = regs.fetchedInstruction;

            // CALL has 2 fixed operands + variable argument operands
            // The disassembler/decoder handles the variable part dynamically
            if (fi.OperandCount < 2)
            {
                // DEBUG: Logger.Log($"ND-500: CALL expects at least 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read subroutine address (operand 0 - direct 4-byte operand)
            uint subroutineAddr = (uint)ReadOperandValue(fi.Operands[0], DataType.W, 4);

            // Read argument count (operand 1 - direct 1-byte operand)
            uint argCount = (uint)ReadOperandValue(fi.Operands[1], DataType.BY, 1);

            // ABORT if either operand read page-faulted: the handler PC is already installed, so we
            // must not go on to compute argument EAs, set regs.L, and jump. The CALL re-executes
            // after pagein. Mirrors nd500x CALL/Call.c:67. See CpuND500.Trap.cs InstructionAborted.
            if (cpu.InstructionAborted)
                return;

            // STEP 1: Calculate effective addresses of all arguments
            // Arguments start at operand index 2
            uint actualArgCount = (uint)(fi.OperandCount - 2);

            // Verify argument count matches
            if (actualArgCount != argCount)
            {
                // DEBUG: Logger.Log($"ND-500: CALL arg count mismatch: declared={argCount}, actual={actualArgCount}", Logger.LogLevel.Machine);
                // Continue with actual count (more robust)
                argCount = actualArgCount;
            }

            // Calculate effective address for each argument
            // CRITICAL: Recompute effective addresses NOW at execution time, not at decode time.
            // For LOCAL_IND mode (@b.N), the indirection reads memory that may have been
            // written to by previous instructions. If we used the EA computed at decode time
            // (e.g., during trace generation), the memory would have had stale/zero values.
            for (uint i = 0; i < argCount && i < 256; i++)
            {
                var argOperand = fi.Operands[2 + i];

                // ND-05.009.4 EN ND-500 Reference Manual, section 13.8 "Call subroutine
                // absolute" (page 227ff, line 7730/7734) states the same rule as CALLG's
                // section 13.7 (page 227, line 7690): "<argn> operands of type register
                // or constant will cause an illegal operand specifier trap condition, as
                // neither registers nor constants have an address in data memory. The
                // arguments may not be prefixed by the operand specifier prefix ALT."
                // See also section 8.13 "Register addressing" (page 120, line 3708).
                // IOS is status bit 34 (page 71-72, line 2118), defined page 75 line 2215,
                // and is NON-IGNORABLE (line 2126).
                if ((argOperand.Prefix & OperandPrefix.ALT) != 0)
                {
                    // ALT prefix on an argument operand is illegal per line 7690.
                    // TrapIllegalOperand() raises TrapCondition.IOS (bit 34) and throws
                    // immediately (non-ignorable); slots before this one keep the
                    // addresses already computed above.
                    cpu.TrapIllegalOperand(regs.PC, $"CALL argument {i} has illegal ALT prefix");
                }
                else if (!argOperand.NeedsMemoryRead)
                {
                    // CALL arguments must be memory operands - constants and registers
                    // have no data-memory address, so this is an Illegal Operand
                    // Specifier trap, not a fabricated address of 0.
                    cpu.TrapIllegalOperand(regs.PC, $"CALL argument {i} is not a memory operand (mode={argOperand.Mode})");
                }
                else
                {
                    // RECOMPUTE effective address at execution time using current register/memory state
                    cpu.PendingCallArgAddresses[i] = cpu.ComputeEffectiveAddress(argOperand);
                }
            }

            // STEP 2: Store call information in CPU-internal state
            // Calculate return address: address after this CALL instruction
            uint returnAddress = fi.StartAddress + fi.TotalLength;
            cpu.PendingCallArgCount = argCount;
            cpu.PendingCallReturnAddress = returnAddress;
            // THE ANCHOR TO RESTART AT if a fault lands between here and the ENT*.
            // Must be set AFTER the line above: the property's setter drops the anchor
            // whenever the return address goes to zero, so an anchor written first would be
// thrown away again. See CpuND500.PendingCallAnchor for the microcode citation.
            cpu.CallStarted(fi.StartAddress, regs.L);

            // STEP 3: Save return address in L register
            // IMPORTANT: This must happen BEFORE handling MON calls, because even MON calls
            // should update L to the return address (matching the C emulator behavior)
            regs.L = returnAddress;

            // STEP 4: Check for indirect segment and resolve target address
            // This centralized function handles both direct and indirect calls
            bool isIndirect = cpu.CheckAndHandleIndirectCall(subroutineAddr, out uint resolvedAddress, out bool callFailed);

            // A direct call to address 0 is a real call (see CheckAndHandleIndirectCall);
            // only the failure output stops here.
            if (callFailed)
            {
                // Call failed (trap already triggered): no entry instruction is waited for
                cpu.PendingCallReturnAddress = 0;
                cpu.PendingCallArgCount = 0;
                return;
            }

            // For SINTRAN calls (segment 31), the call was already executed in HandleIndirectSegmentCall
            // and resolvedAddress is the return address (same as PendingCallReturnAddress)
            // No jump or entry point validation needed
            uint targetSegment = (subroutineAddr >> 27) & 0x1F;
            if (isIndirect && targetSegment == 31)
            {
                // SINTRAN call already executed - L is already set, PC should continue normally
                // DEBUG: Logger.Log($"ND-500: CALL SINTRAN MON call completed, continuing at 0x{resolvedAddress:X8}", Logger.LogLevel.Machine);

                // SYNC nd500x f7b7176 (2026-07-23): same fix as Callg.cs. The MON call was
                // serviced by the emulator/sink, so no entry-point ENTS ran to consume the
                // pending-call state; clear it here so the NEXT real ENTS does not write a
                // stale return address + arg count (and stale arg EAs) into its frame and
                // corrupt the frame chain. (The nd500x commit only touched Callg.c, but the
                // CALL MON-serviced path has the identical latent stale-state bug.)
                cpu.PendingCallReturnAddress = 0;
                cpu.PendingCallArgCount = 0;
                return;
            }

            // STEP 5: Validate that target points to an entry point instruction
            // Supported entry opcodes (all fixed from 0x00xx to 0xxx format):
            //   ENTM (0xDF), ENTD (0x9C), ENTS (0xB8), ENTSN (0xBA)
            //   ENTF (0xDD), ENTFN (0xDE), ENTT (0xBC), ENTB (0xBD)
            // NOTE: Use FetchVirtualMemory (instruction fetch) not ReadVirtualMemory (data read)
            // because we're reading an instruction opcode, not data
            byte entryOpcode = (byte)cpu.FetchVirtualMemory(resolvedAddress);
            // ABORT if the entry-point fetch (or the indirect-call resolution above) page-faulted:
            // the handler PC is installed and entryOpcode is garbage. Do not raise a false ISE and
            // do not overwrite the handler PC with resolvedAddress. Mirrors nd500x CALL/Call.c:183.
            if (cpu.InstructionAborted)
                return;
            if (entryOpcode != 0xDF && entryOpcode != 0x9C && entryOpcode != 0xB8 && entryOpcode != 0xBA &&
                entryOpcode != 0xDD && entryOpcode != 0xDE && entryOpcode != 0xBC && entryOpcode != 0xBD)
            {
                cpu.TrapInstructionSequenceError(regs.PC, $"CALL target 0x{resolvedAddress:X8} is not an entry point (opcode=0x{entryOpcode:X2})");
                return;
            }

            // STEP 6: Jump to subroutine (direct) or entry point (indirect)
            // Note: L was already set in STEP 3 above
            regs.P = resolvedAddress;

            // DEBUG: Logger.Log($"ND-500: CALL {(isIndirect ? "indirect" : "direct")} to 0x{resolvedAddress:X8} with {argCount} arguments, return=0x{regs.L:X8}", Logger.LogLevel.Machine);
        }
    }
}
