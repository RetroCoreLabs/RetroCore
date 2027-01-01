// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// Exception vector numbers for the MC68000 family.
    /// </summary>
    public enum TrapVector : byte
    {
        /// <summary>
        /// Vector 0: initial Supervisor Stack Pointer, loaded from <c>0x000000</c> on reset.
        /// </summary>
        ResetSSP = 0,

        /// <summary>
        /// Vector 1: initial Program Counter, loaded from <c>0x000004</c> on reset.
        /// </summary>
        ResetPC = 1,

        /// <summary>
        /// Vector 2: bus error (no device responded to a memory access).
        /// </summary>
        BusError = 2,

        /// <summary>
        /// Vector 3: address error (word/long access to an odd address on the 68000/68010).
        /// </summary>
        AddressError = 3,

        /// <summary>
        /// Vector 4: illegal (undefined) instruction.
        /// </summary>
        IllegalInstruction = 4,

        /// <summary>
        /// Vector 5: integer divide by zero.
        /// </summary>
        DivideByZero = 5,

        /// <summary>
        /// Vector 6: CHK/CHK2 bounds-check failure.
        /// </summary>
        ChkInstruction = 6,

        /// <summary>
        /// Vector 7: TRAPV taken because the overflow flag is set.
        /// </summary>
        TrapVInstruction = 7,

        /// <summary>
        /// Vector 8: privilege violation (supervisor instruction executed in user mode).
        /// </summary>
        PrivilegeViolation = 8,

        /// <summary>
        /// Vector 9: trace (single-step) exception.
        /// </summary>
        Trace = 9,

        /// <summary>
        /// Vector 10: Line-A (1010) emulator trap for unimplemented A-line opcodes.
        /// </summary>
        LineA = 10,

        /// <summary>
        /// Vector 11: Line-F (1111) emulator trap, typically used for coprocessor/FPU opcodes.
        /// </summary>
        LineF = 11,

        /// <summary>
        /// Vector 14: stack frame format error (invalid format word during RTE).
        /// </summary>
        FormatError = 14,

        /// <summary>
        /// Vector 15: uninitialized interrupt vector.
        /// </summary>
        UninitializedInterrupt = 15,

        /// <summary>
        /// Vector 24: spurious interrupt (no valid vector supplied during interrupt acknowledge).
        /// </summary>
        SpuriousInterrupt = 24,

        /// <summary>
        /// Vector 25: autovectored interrupt at priority level 1.
        /// </summary>
        InterruptAutovector1 = 25,

        /// <summary>
        /// Vector 26: autovectored interrupt at priority level 2.
        /// </summary>
        InterruptAutovector2 = 26,

        /// <summary>
        /// Vector 27: autovectored interrupt at priority level 3.
        /// </summary>
        InterruptAutovector3 = 27,

        /// <summary>
        /// Vector 28: autovectored interrupt at priority level 4.
        /// </summary>
        InterruptAutovector4 = 28,

        /// <summary>
        /// Vector 29: autovectored interrupt at priority level 5.
        /// </summary>
        InterruptAutovector5 = 29,

        /// <summary>
        /// Vector 30: autovectored interrupt at priority level 6.
        /// </summary>
        InterruptAutovector6 = 30,

        /// <summary>
        /// Vector 31: autovectored interrupt at priority level 7 (non-maskable).
        /// </summary>
        InterruptAutovector7 = 31,

        /// <summary>
        /// Vector 32: first TRAP #n software trap (TRAP #0).
        /// </summary>
        Trap0 = 32,

        /// <summary>
        /// Vector 47: last TRAP #n software trap (TRAP #15).
        /// </summary>
        Trap15 = 47,

        /// <summary>
        /// Vector 48: FPU Branch/Set on Unordered condition.
        /// </summary>
        FpuBSUN = 48,                // FPU Branch/Set on Unordered

        /// <summary>
        /// Vector 49: FPU inexact result.
        /// </summary>
        FpuInexact = 49,             // FPU Inexact Result

        /// <summary>
        /// Vector 50: FPU divide by zero.
        /// </summary>
        FpuDivideByZero = 50,        // FPU Divide by Zero

        /// <summary>
        /// Vector 51: FPU underflow.
        /// </summary>
        FpuUnderflow = 51,           // FPU Underflow

        /// <summary>
        /// Vector 52: FPU operand error (invalid operation).
        /// </summary>
        FpuOperandError = 52,        // FPU Operand Error (invalid operation)

        /// <summary>
        /// Vector 53: FPU overflow.
        /// </summary>
        FpuOverflow = 53,            // FPU Overflow

        /// <summary>
        /// Vector 54: FPU signaling NaN.
        /// </summary>
        FpuSignalingNaN = 54,        // FPU Signaling NaN

        /// <summary>
        /// Vector 55: a floating point data type the unit inside a 68040 or 68060 does not take (a number that is
        /// not normalized, packed decimal). An instruction the unit does not have takes vector 11.
        /// </summary>
        FpuUnimplemented = 55,

        /// <summary>
        /// Vector 56: a value in TC, CRP or SRP the MMU of a 68030 cannot work with.
        /// </summary>
        MmuConfiguration = 56,

        /// <summary>
        /// Vector 61: 68060 unimplemented integer instruction (MOVEP, CAS2, CHK2/CMP2).
        /// </summary>
        UnimplementedInteger = 61,   // 68060: removed integer instruction (MOVEP, CAS2, CHK2/CMP2)
    }

    /// <summary>
    /// Thrown when an instruction has to stop in the middle of an address calculation or a memory
    /// access: a bus error, an address error, or an addressing mode the instruction does not have.
    /// Every other trap (TRAP, CHK, divide by zero, privilege violation, line A and line F) is asked
    /// for with <see cref="CpuState.PendingTrap"/>: throwing costs the host thousands of
    /// instructions, and an operating system takes such traps all the time.
    /// </summary>
    public class Cpu68KTrapException : Exception
    {
        /// <summary>
        /// Gets the exception vector that identifies the trap condition.
        /// </summary>
        public TrapVector Vector { get; }

        /// <summary>
        /// Gets the memory address being accessed when the fault occurred (bus/address errors).
        /// </summary>
        public uint AccessAddress { get; }

        /// <summary>
        /// Gets the Program Counter of the instruction that faulted.
        /// </summary>
        public uint FaultPC { get; }

        /// <summary>
        /// Gets the Program Counter of the instruction executed immediately before the fault.
        /// </summary>
        public uint PreviousPC { get; }

        /// <summary>
        /// Gets a value indicating whether the faulting access was a read (<see langword="true"/>) or a write (<see langword="false"/>).
        /// </summary>
        public bool IsRead { get; }

        /// <summary>
        /// Gets the 68K function code (FC2-FC0) presented on the bus during the faulting access.
        /// </summary>
        public int FunctionCode { get; }

        /// <summary>
        /// Initializes a new instance of the <see cref="Cpu68KTrapException"/> class.
        /// </summary>
        /// <param name="vector">
        /// The exception vector identifying the trap condition.
        /// </param>
        /// <param name="pc">
        /// The Program Counter of the faulting instruction.
        /// </param>
        /// <param name="ppc">
        /// The Program Counter of the instruction executed before the fault.
        /// </param>
        /// <param name="address">
        /// The memory address being accessed when the fault occurred; defaults to <c>0</c>.
        /// </param>
        /// <param name="isRead">
        /// <see langword="true"/> if the faulting access was a read; otherwise <see langword="false"/>.
        /// </param>
        /// <param name="functionCode">
        /// The 68K function code (FC2-FC0) on the bus during the faulting access.
        /// </param>
        public Cpu68KTrapException(TrapVector vector, uint pc, uint ppc, uint address = 0, bool isRead = true, int functionCode = 0)
            : base($"68K Trap #{(byte)vector} ({vector}) at PC=${pc:X8}, address=${address:X8}")
        {
            Vector = vector;
            FaultPC = pc;
            PreviousPC = ppc;
            AccessAddress = address;
            IsRead = isRead;
            FunctionCode = functionCode;
        }
    }
}
