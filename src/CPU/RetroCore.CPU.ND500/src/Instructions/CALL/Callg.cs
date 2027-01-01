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
        /// CALLG - Call subroutine general
        ///
        /// Format: CALLG &lt;subr. addr/r/W&gt;, &lt;no of arg/s/BY&gt;, &lt;arg1/aa/W&gt;, ..., &lt;argn/aa/W&gt;
        ///
        /// Assembly:
        ///   CALLG (call subroutine general) Hex 0x00B5
        ///
        /// Operation:
        ///   Calculate the effective addresses of the arguments and prepare for
        ///   the entry point at &lt;subr. addr.&gt;. Jump to the subroutine entry
        ///   point found at that address.
        ///
        /// Description:
        ///   Similar to CALL, but the subroutine address is a GENERAL operand
        ///   (any addressing mode) instead of a direct 4-byte address.
        ///
        ///   Differences from CALL:
        ///   - CALL: Address is direct operand (4 bytes after opcode)
        ///   - CALLG: Address is general operand (can use any addressing mode)
        ///
        ///   This allows:
        ///     CALLG B.FUNC_PTR, 2, ARG1, ARG2    ; Indirect function call
        ///     CALLG I1.0, 1, ARG                 ; Function pointer from array
        ///     CALLG @B.CALLBACK, 0               ; Double-indirect call
        ///
        ///   The subroutine address must refer to an entry point instruction,
        ///   otherwise instruction sequence error occurs.
        ///
        ///   Note: Like CALL, this has variable operands. Operands 0 and 1 are
        ///   fixed (address, count), but operands 2+ are the actual arguments.
        ///
        /// IMPLEMENTATION NOTE - PROGRAM vs DATA SPACE (2025-12-31):
        ///   Entry point validation MUST read from PROGRAM space (PMON) not DATA space (DMON).
        ///   On ND-500, program and data segments are separate with different page tables.
        ///   Using ReadMemory (data space) instead of FetchMemory (program space) causes:
        ///   - Reading zeros (uninitialized data) instead of actual instruction opcodes
        ///   - Spurious ISE traps when target is a valid entry point
        ///   Regression test: TestDOMExecution_MonitorCalls.Test_NCA06_CALL_Investigation
        ///
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Call trap (CT)
        ///   - Illegal operand specifier (IOS)
        ///   - Instruction sequence error (ISE)
        ///
        /// Data status bits: Unaffected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 13.7
        /// </summary>
        void Callg()
        {
            var fi = regs.fetchedInstruction;

            // CALLG has 2 fixed operands + variable argument operands
            if (fi.OperandCount < 2)
            {
                // DEBUG: Logger.Log($"ND-500: CALLG expects at least 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read subroutine address (operand 0 - GENERAL operand, not direct!)
            uint subroutineAddr = (uint)ReadOperandValue(fi.Operands[0], DataType.W, 4);

            // Read argument count (operand 1 - direct 1-byte operand)
            uint argCount = (uint)ReadOperandValue(fi.Operands[1], DataType.BY, 1);

            // ABORT if either operand read page-faulted (the CALLG subroutine address is a GENERAL
            // operand, so operand 0 can itself be a faulting memory read). The handler PC is already
            // installed; do not compute arg EAs, set regs.L, or jump. Re-executes after pagein.
            // Mirrors nd500x CALL/Callg.c:180. See CpuND500.Trap.cs InstructionAborted.
            if (cpu.InstructionAborted)
                return;

            // Calculate effective addresses of all arguments
            uint actualArgCount = (uint)(fi.OperandCount - 2);

            // Verify argument count matches
            if (actualArgCount != argCount)
            {
                // DEBUG: Logger.Log($"ND-500: CALLG arg count mismatch: declared={argCount}, actual={actualArgCount}", Logger.LogLevel.Machine);
                argCount = actualArgCount;
            }

            // Calculate effective address for each argument
            // Arguments to CALLG are addresses pointing to parameter values
            // CRITICAL: Recompute effective addresses NOW at execution time, not at decode time.
            // For LOCAL_IND mode (@b.N), the indirection reads memory that may have been
            // written to by previous instructions. If we used the EA computed at decode time
            // (e.g., during trace generation), the memory would have had stale/zero values.
            for (uint i = 0; i < argCount && i < 256; i++)
            {
                int opIdx = 2 + (int)i;
                if (opIdx >= fi.OperandCount)
                {
                    // DEBUG: Logger.Log($"ND-500: CALLG missing operand {opIdx}, only {fi.OperandCount} decoded", Logger.LogLevel.Machine);
                    cpu.PendingCallArgAddresses[i] = 0;
                    continue;
                }

                var argOperand = fi.Operands[opIdx];
                if (argOperand == null)
                {
                    // DEBUG: Logger.Log($"ND-500: CALLG operand {opIdx} is null", Logger.LogLevel.Machine);
                    cpu.PendingCallArgAddresses[i] = 0;
                    continue;
                }

                // ND-05.009.4 EN ND-500 Reference Manual, section 13.7 "Call subroutine
                // general" (page 227, line 7690): "<argn> operands of type register or
                // constant will cause an illegal operand specifier trap condition, as
                // neither registers nor constants have an address in data memory. The
                // arguments may not be prefixed by the operand specifier prefix ALT."
                // See also section 8.13 "Register addressing" (page 120, line 3708):
                // "A register operand is not legal in the argument list of a CALL or
                // CALLG instruction...". IOS is status bit 34 (page 71-72, line 2118),
                // defined page 75 line 2215, and is NON-IGNORABLE (line 2126).
                //
                // Previously this code fabricated an address from the constant's VALUE
                // ("the constant VALUE is the ADDRESS") - that is not what real hardware
                // does; a constant or register argument has no data-memory address at
                // all, so the CPU must trap instead of inventing one.
                if ((argOperand.Prefix & OperandPrefix.ALT) != 0)
                {
                    // ALT prefix on an argument operand is illegal per line 7690.
                    // TrapIllegalOperand() raises TrapCondition.IOS (bit 34) and throws
                    // immediately (non-ignorable), so slots before this one (already
                    // written above) are preserved and later slots stay unpredictable -
                    // matching the "During" trap timing for CALLG (page 79, line 2348).
                    cpu.TrapIllegalOperand(regs.PC, $"CALLG argument {i} has illegal ALT prefix");
                }
                else if (argOperand.Mode == AddressingMode.CONSTANT ||
                         argOperand.Mode == AddressingMode.CONSTANT_SHORT ||
                         argOperand.Mode == AddressingMode.REGISTER)
                {
                    // Constant and register arguments have no data-memory address ->
                    // Illegal Operand Specifier trap (section 13.7 line 7690 / 8.13 line 3708).
                    cpu.TrapIllegalOperand(regs.PC, $"CALLG argument {i} is register or constant (mode={argOperand.Mode}), which has no data memory address");
                }
                else if (argOperand.NeedsMemoryRead)
                {
                    // RECOMPUTE effective address at execution time using current register/memory state
                    cpu.PendingCallArgAddresses[i] = cpu.ComputeEffectiveAddress(argOperand);
                }
                else
                {
                    // DEBUG: Logger.Log($"ND-500: CALLG argument {i} unexpected mode={argOperand.Mode}", Logger.LogLevel.Machine);
                    cpu.PendingCallArgAddresses[i] = 0;
                }
            }

            // Store call information in CPU-internal state
            // Calculate return address: address after this CALLG instruction
            uint returnAddress = fi.StartAddress + fi.TotalLength;
            cpu.PendingCallArgCount = argCount;
            cpu.PendingCallReturnAddress = returnAddress;
            // THE ANCHOR TO RESTART AT if a fault lands between here and the ENT*.
            // Must be set AFTER the line above: the property's setter drops the anchor
            // whenever the return address goes to zero, so an anchor written first would be
// thrown away again. See CpuND500.PendingCallAnchor for the microcode citation.
            cpu.CallStarted(fi.StartAddress, regs.L);

            // Check for indirect segment and resolve target address
            // This centralized function handles both direct and indirect calls
            // For SINTRAN segment 31, the call is executed immediately and resolvedAddress
            // is set to the return address (no jump needed)
            bool isIndirect = cpu.CheckAndHandleIndirectCall(subroutineAddr, out uint resolvedAddress, out bool callFailed);

            // A direct call to address 0 is a real call (see CheckAndHandleIndirectCall);
            // only the failure output stops here.
            if (callFailed)
            {
                // Call failed (trap already triggered) or SINTRAN halt: no entry instruction is waited for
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
                // SINTRAN call already executed - PC should continue normally
                // resolvedAddress == regs.P (the return address)
                // DEBUG: Logger.Log($"ND-500: CALLG SINTRAN MON call completed, continuing at 0x{resolvedAddress:X8}", Logger.LogLevel.Machine);

                // SYNC nd500x f7b7176 (2026-07-23): the MON call was serviced by the
                // emulator/sink, so NO entry-point ENTS ran to consume the pending-call
                // state. A normal CALL/ENTS pair clears it in ENTS (see Ents.cs); here we
                // must clear it too. Otherwise the NEXT real ENTS reads this stale return
                // address + arg count and writes them into its frame's RETA/N (and copies
                // stale arg EAs), corrupting the frame chain - observed as the stack leaking
                // (frames never fully deallocate) on the MON-heavy console-output path
                // that runs one MON per character.
                cpu.PendingCallReturnAddress = 0;
                cpu.PendingCallArgCount = 0;
                return;
            }

            // For non-SINTRAN indirect calls and direct calls, validate entry point
            // Supported entry opcodes (matching CALL instruction):
            //   ENTM (0xDF), ENTD (0x9C), ENTS (0xB8), ENTSN (0xBA)
            //   ENTF (0xDD), ENTFN (0xDE), ENTT (0xBC), ENTB (0xBD)
            // CRITICAL: Must read from PROGRAM space, not DATA space!
            // On ND-500, program and data segments are separate with different page tables.
            // ReadMemory uses data MMU (DMON), FetchMemory uses program MMU (PMON).
            byte entryOpcode = (byte)FetchMemory(resolvedAddress, 1);
            // ABORT if the entry-point fetch (or indirect-call resolution above) page-faulted: the
            // handler PC is installed and entryOpcode is garbage. Do not raise a false ISE and do
            // not overwrite the handler PC. Mirrors nd500x CALL/Callg.c:340.
            if (cpu.InstructionAborted)
                return;
            if (entryOpcode != 0xDF && entryOpcode != 0x9C && entryOpcode != 0xB8 && entryOpcode != 0xBA &&
                entryOpcode != 0xDD && entryOpcode != 0xDE && entryOpcode != 0xBC && entryOpcode != 0xBD)
            {
                cpu.TrapInstructionSequenceError(regs.PC, $"CALLG target 0x{resolvedAddress:X8} is not an entry point (opcode=0x{entryOpcode:X2})");
                return;
            }

            // Jump to subroutine (direct) or entry point (indirect)
            regs.L = returnAddress;  // Save return address in L
            regs.P = resolvedAddress;

            // DEBUG: Logger.Log($"ND-500: CALLG {(isIndirect ? "indirect" : "direct")} to 0x{resolvedAddress:X8} with {argCount} arguments, return=0x{regs.L:X8}", Logger.LogLevel.Machine);
        }
    }
}
