//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;
using System.Runtime.CompilerServices;
using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// The registers, with two faces: instructions work on the public <see cref="State"/>
    /// struct, and a debugger, trace or front panel reads the <see cref="RegisterAttribute"/>
    /// properties, each a pass-through to one field of that struct.
    /// </summary>
    /// <remarks>
    /// <para><b>Program counter and flags for the shared debugger.</b> <see cref="PC"/> is the
    /// PSW instruction address (bits 40-63). <see cref="FLAGS"/> is the condition code and the
    /// program mask packed as one byte, the condition code in bits 5-4 and the mask in bits
    /// 3-0, so a trace shows both in one column. The whole PSW is <see cref="Psw"/>.</para>
    /// </remarks>
    [RegisterGroup("Core", "== Program Status Word ==", 1)]
    [RegisterGroup("General", "== General Registers ==", 2)]
    [RegisterGroup("Floating", "== Floating-Point Registers ==", 3)]
    [RegisterGroup("Control", "== Control Registers ==", 4)]
    public sealed class S370Registers : RegistersBase
    {
        /// <summary>
        /// The hot-path state. A FIELD, so <c>State.GPR1 = x</c> changes it in place (a property
        /// would hand back a copy and the write would be lost).
        /// </summary>
        public CpuStateS370 State;

        /// <summary>
        /// The general registers written through <see cref="SetGeneral"/> since the CPU last
        /// cleared this, in the layout of control register 9 bits 16-31 (register 0 is
        /// <c>0x8000</c>, register 15 is <c>0x0001</c>). The CPU clears it when an instruction
        /// starts with program-event recording on and reads it when the instruction ends
        /// (GA22-7000-4 pages 40 and 43); otherwise nobody reads it.
        /// </summary>
        public uint AlteredGenerals;

        /// <summary>
        /// The unassigned bit positions of an EC-mode PSW besides those in the system mask:
        /// bits 16-17 and 24-39 (GA22-7000-4 page 34).
        /// </summary>
        public const ulong EcUnassignedMask = (3UL << 46) | (0xFFFFUL << 24);

        /// <summary>
        /// The unassigned bits of the system mask in EC mode: bits 0, 2, 3 and 4.
        /// </summary>
        public const int EcUnassignedSystemMask = 0xB8;

        /// <summary>
        /// Instruction address (PSW bits 40-63), the address of the next instruction.
        /// </summary>
        [Register("IA", Group = "Core", DisplayOrder = 0, Description = "Instruction address (PSW bits 40-63)", IsPC = true, IsAddressRegister = true, BitWidth = 24)]
        public override uint PC
        {
            get => State.InstructionAddress;
            set => State.InstructionAddress = value & 0x00FFFFFFu;
        }

        /// <summary>
        /// Condition code (bits 5-4) and program mask (bits 3-0) as one value.
        /// </summary>
        [Register("CCPM", Group = "Core", DisplayOrder = 1, Description = "Condition code (bits 5-4) and program mask (bits 3-0)", IsFlagsRegister = true, BitWidth = 6, ShowInTrace = true, TraceOrder = 0)]
        public override uint FLAGS
        {
            get => (uint)(((State.ConditionCode & 3) << 4) | (State.ProgramMask & 0xF));
            set
            {
                State.ConditionCode = (int)((value >> 4) & 3);
                State.ProgramMask = (int)(value & 0xF);
            }
        }

        /// <summary>
        /// True when PSW bit 12 selects the extended-control (EC) format, that is when the model
        /// has the extended-control facility. Set once by the CPU from its model. On a
        /// System/360, bit 12 is the USASCII-8 bit and the format stays BC.
        /// </summary>
        public bool ExtendedControlInstalled;

        /// <summary>
        /// The whole 64-bit PSW, packed from and unpacked into the separate fields of
        /// <see cref="State"/>. BC-mode layout: GA22-6821-8 Figure 14, page 15, and GA22-7000-4
        /// page 32. EC-mode layout (bit 12 one on a model with the extended-control facility):
        /// GA22-7000-4 page 33 - system mask in bits 0-7, key 8-11, bit 12, M W P 13-15,
        /// condition code 18-19, program mask 20-23, instruction address 40-63; there is no
        /// interruption code and no instruction-length code in the EC PSW.
        /// </summary>
        [Register("PSW", Group = "Core", DisplayOrder = 2, Description = "Program status word (BC or EC layout by bit 12)", BitWidth = 64)]
        public ulong Psw
        {
            get
            {
                if (State.PswBit12 && ExtendedControlInstalled)
                {
                    ulong ec = ((ulong)(uint)(State.SystemMask & 0xFF) << 56)
                        | ((ulong)(uint)(State.ProtectionKey & 0xF) << 52)
                        | (1UL << 51)
                        | (State.MachineCheckMask ? 1UL << 50 : 0)
                        | (State.WaitState ? 1UL << 49 : 0)
                        | (State.ProblemState ? 1UL << 48 : 0)
                        | ((ulong)(uint)(State.ConditionCode & 3) << 44)
                        | ((ulong)(uint)(State.ProgramMask & 0xF) << 40)
                        | (State.InstructionAddress & 0x00FFFFFFu);
                    return ec | State.PswUnassignedBits;
                }

                ulong high = ((ulong)(uint)(State.SystemMask & 0xFF) << 24)
                    | ((ulong)(uint)(State.ProtectionKey & 0xF) << 20)
                    | (State.PswBit12 ? 1UL << 19 : 0)
                    | (State.MachineCheckMask ? 1UL << 18 : 0)
                    | (State.WaitState ? 1UL << 17 : 0)
                    | (State.ProblemState ? 1UL << 16 : 0)
                    | (ulong)(uint)(State.InterruptionCode & 0xFFFF);
                ulong low = ((ulong)(uint)(State.InstructionLengthCode & 3) << 30)
                    | ((ulong)(uint)(State.ConditionCode & 3) << 28)
                    | ((ulong)(uint)(State.ProgramMask & 0xF) << 24)
                    | (State.InstructionAddress & 0x00FFFFFFu);
                return (high << 32) | low;
            }

            set
            {
                uint high = (uint)(value >> 32);
                uint low = (uint)value;
                State.SystemMask = (int)(high >> 24);
                State.ProtectionKey = (int)((high >> 20) & 0xF);
                State.PswBit12 = (high & (1u << 19)) != 0;
                State.MachineCheckMask = (high & (1u << 18)) != 0;
                State.WaitState = (high & (1u << 17)) != 0;
                State.ProblemState = (high & (1u << 16)) != 0;
                State.InstructionAddress = low & 0x00FFFFFFu;
                if (State.PswBit12 && ExtendedControlInstalled)
                {
                    // EC mode: bits 16-17 and 24-39 are unassigned (kept for the validity
                    // check), condition code in 18-19, program mask in 20-23.
                    State.PswUnassignedBits = value & EcUnassignedMask;
                    State.ConditionCode = (int)((high >> 12) & 3);
                    State.ProgramMask = (int)((high >> 8) & 0xF);
                    return;
                }

                State.PswUnassignedBits = 0;
                State.InterruptionCode = (int)(high & 0xFFFF);
                State.InstructionLengthCode = (int)(low >> 30);
                State.ConditionCode = (int)((low >> 28) & 3);
                State.ProgramMask = (int)((low >> 24) & 0xF);
            }
        }

        /// <summary>
        /// PSW bits 0-7: system mask.
        /// </summary>
        [Register("SYSMASK", Group = "Core", DisplayOrder = 3, Description = "System mask (PSW bits 0-7)", BitWidth = 8)]
        public byte SystemMask { get => (byte)State.SystemMask; set => State.SystemMask = value; }

        /// <summary>
        /// PSW bits 8-11: protection key.
        /// </summary>
        [Register("KEY", Group = "Core", DisplayOrder = 4, Description = "Protection key (PSW bits 8-11)", BitWidth = 4)]
        public byte ProtectionKey { get => (byte)State.ProtectionKey; set => State.ProtectionKey = value & 0xF; }

        /// <summary>
        /// PSW bit 12: ASCII bit (System/360) or extended-control-mode bit (System/370).
        /// </summary>
        [Register("AEC", Group = "Core", DisplayOrder = 5, Description = "PSW bit 12: ASCII (System/360) or extended control (System/370)", BitWidth = 1)]
        public bool PswBit12 { get => State.PswBit12; set => State.PswBit12 = value; }

        /// <summary>
        /// PSW bit 13: machine-check mask.
        /// </summary>
        [Register("M", Group = "Core", DisplayOrder = 6, Description = "Machine-check mask (PSW bit 13)", BitWidth = 1)]
        public bool MachineCheckMask { get => State.MachineCheckMask; set => State.MachineCheckMask = value; }

        /// <summary>
        /// PSW bit 14: wait state.
        /// </summary>
        [Register("W", Group = "Core", DisplayOrder = 7, Description = "Wait state (PSW bit 14)", BitWidth = 1)]
        public bool WaitState { get => State.WaitState; set => State.WaitState = value; }

        /// <summary>
        /// PSW bit 15: problem state.
        /// </summary>
        [Register("P", Group = "Core", DisplayOrder = 8, Description = "Problem state (PSW bit 15)", BitWidth = 1)]
        public bool ProblemState { get => State.ProblemState; set => State.ProblemState = value; }

        /// <summary>
        /// PSW bits 16-31: interruption code.
        /// </summary>
        [Register("INTCODE", Group = "Core", DisplayOrder = 9, Description = "Interruption code (PSW bits 16-31)", BitWidth = 16)]
        public ushort InterruptionCode { get => (ushort)State.InterruptionCode; set => State.InterruptionCode = value; }

        /// <summary>
        /// PSW bits 32-33: instruction-length code.
        /// </summary>
        [Register("ILC", Group = "Core", DisplayOrder = 10, Description = "Instruction-length code (PSW bits 32-33)", BitWidth = 2)]
        public byte InstructionLengthCode { get => (byte)State.InstructionLengthCode; set => State.InstructionLengthCode = value & 3; }

        /// <summary>
        /// Condition code alone (PSW bits 34-35).
        /// </summary>
        public int ConditionCode { get => State.ConditionCode; set => State.ConditionCode = value & 3; }

        /// <summary>
        /// Program mask alone (PSW bits 36-39).
        /// </summary>
        public int ProgramMask { get => State.ProgramMask; set => State.ProgramMask = value & 0xF; }

        /// <summary>
        /// Instructions completed since reset.
        /// </summary>
        public long TotalInstructionsExecuted { get => State.TotalInstructionsExecuted; set => State.TotalInstructionsExecuted = value; }

        /// <summary>
        /// General register 0.
        /// </summary>
        [Register("R0", Group = "General", DisplayOrder = 0, BitWidth = 32, Description = "General register 0.", ShowInTrace = true, TraceOrder = 1)]
        public uint R0 { get => State.GPR0; set => State.GPR0 = value; }
        /// <summary>
        /// General register 1.
        /// </summary>
        [Register("R1", Group = "General", DisplayOrder = 1, BitWidth = 32, Description = "General register 1.", ShowInTrace = true, TraceOrder = 2)]
        public uint R1 { get => State.GPR1; set => State.GPR1 = value; }
        /// <summary>
        /// General register 2.
        /// </summary>
        [Register("R2", Group = "General", DisplayOrder = 2, BitWidth = 32, Description = "General register 2.", ShowInTrace = true, TraceOrder = 3)]
        public uint R2 { get => State.GPR2; set => State.GPR2 = value; }
        /// <summary>
        /// General register 3.
        /// </summary>
        [Register("R3", Group = "General", DisplayOrder = 3, BitWidth = 32, Description = "General register 3.", ShowInTrace = true, TraceOrder = 4)]
        public uint R3 { get => State.GPR3; set => State.GPR3 = value; }
        /// <summary>
        /// General register 4.
        /// </summary>
        [Register("R4", Group = "General", DisplayOrder = 4, BitWidth = 32, Description = "General register 4.", ShowInTrace = true, TraceOrder = 5)]
        public uint R4 { get => State.GPR4; set => State.GPR4 = value; }
        /// <summary>
        /// General register 5.
        /// </summary>
        [Register("R5", Group = "General", DisplayOrder = 5, BitWidth = 32, Description = "General register 5.", ShowInTrace = true, TraceOrder = 6)]
        public uint R5 { get => State.GPR5; set => State.GPR5 = value; }
        /// <summary>
        /// General register 6.
        /// </summary>
        [Register("R6", Group = "General", DisplayOrder = 6, BitWidth = 32, Description = "General register 6.", ShowInTrace = true, TraceOrder = 7)]
        public uint R6 { get => State.GPR6; set => State.GPR6 = value; }
        /// <summary>
        /// General register 7.
        /// </summary>
        [Register("R7", Group = "General", DisplayOrder = 7, BitWidth = 32, Description = "General register 7.", ShowInTrace = true, TraceOrder = 8)]
        public uint R7 { get => State.GPR7; set => State.GPR7 = value; }
        /// <summary>
        /// General register 8.
        /// </summary>
        [Register("R8", Group = "General", DisplayOrder = 8, BitWidth = 32, Description = "General register 8.", ShowInTrace = true, TraceOrder = 9)]
        public uint R8 { get => State.GPR8; set => State.GPR8 = value; }
        /// <summary>
        /// General register 9.
        /// </summary>
        [Register("R9", Group = "General", DisplayOrder = 9, BitWidth = 32, Description = "General register 9.", ShowInTrace = true, TraceOrder = 10)]
        public uint R9 { get => State.GPR9; set => State.GPR9 = value; }
        /// <summary>
        /// General register 10.
        /// </summary>
        [Register("R10", Group = "General", DisplayOrder = 10, BitWidth = 32, Description = "General register 10.", ShowInTrace = true, TraceOrder = 11)]
        public uint R10 { get => State.GPR10; set => State.GPR10 = value; }
        /// <summary>
        /// General register 11.
        /// </summary>
        [Register("R11", Group = "General", DisplayOrder = 11, BitWidth = 32, Description = "General register 11.", ShowInTrace = true, TraceOrder = 12)]
        public uint R11 { get => State.GPR11; set => State.GPR11 = value; }
        /// <summary>
        /// General register 12.
        /// </summary>
        [Register("R12", Group = "General", DisplayOrder = 12, BitWidth = 32, Description = "General register 12.", ShowInTrace = true, TraceOrder = 13)]
        public uint R12 { get => State.GPR12; set => State.GPR12 = value; }
        /// <summary>
        /// General register 13.
        /// </summary>
        [Register("R13", Group = "General", DisplayOrder = 13, BitWidth = 32, Description = "General register 13.", ShowInTrace = true, TraceOrder = 14)]
        public uint R13 { get => State.GPR13; set => State.GPR13 = value; }
        /// <summary>
        /// General register 14.
        /// </summary>
        [Register("R14", Group = "General", DisplayOrder = 14, BitWidth = 32, Description = "General register 14.", ShowInTrace = true, TraceOrder = 15)]
        public uint R14 { get => State.GPR14; set => State.GPR14 = value; }
        /// <summary>
        /// General register 15.
        /// </summary>
        [Register("R15", Group = "General", DisplayOrder = 15, BitWidth = 32, Description = "General register 15.", ShowInTrace = true, TraceOrder = 16)]
        public uint R15 { get => State.GPR15; set => State.GPR15 = value; }
        /// <summary>
        /// Floating-point register 0, raw hexadecimal floating-point bits.
        /// </summary>
        [Register("F0", Group = "Floating", DisplayOrder = 0, BitWidth = 64, Description = "Floating-point register 0, raw hexadecimal floating-point bits.")]
        public ulong F0 { get => State.FPR0; set => State.FPR0 = value; }
        /// <summary>
        /// Floating-point register 2, raw hexadecimal floating-point bits.
        /// </summary>
        [Register("F2", Group = "Floating", DisplayOrder = 1, BitWidth = 64, Description = "Floating-point register 2, raw hexadecimal floating-point bits.")]
        public ulong F2 { get => State.FPR2; set => State.FPR2 = value; }
        /// <summary>
        /// Floating-point register 4, raw hexadecimal floating-point bits.
        /// </summary>
        [Register("F4", Group = "Floating", DisplayOrder = 2, BitWidth = 64, Description = "Floating-point register 4, raw hexadecimal floating-point bits.")]
        public ulong F4 { get => State.FPR4; set => State.FPR4 = value; }
        /// <summary>
        /// Floating-point register 6, raw hexadecimal floating-point bits.
        /// </summary>
        [Register("F6", Group = "Floating", DisplayOrder = 3, BitWidth = 64, Description = "Floating-point register 6, raw hexadecimal floating-point bits.")]
        public ulong F6 { get => State.FPR6; set => State.FPR6 = value; }
        /// <summary>
        /// Floating-point-control register: IEEE masks, flags, data-exception code and BFP
        /// rounding mode (binary floating-point group only).
        /// </summary>
        [Register("FPC", Group = "Floating", DisplayOrder = 4, BitWidth = 32, Description = "Floating-point-control register: IEEE masks, flags, data-exception code, rounding mode.")]
        public uint FPC { get => State.FPC; set => State.FPC = value; }
        /// <summary>
        /// Floating-point register 1, an additional floating-point (AFP) register: exists only with the binary floating-point group.
        /// </summary>
        [Register("F1", Group = "Floating", DisplayOrder = 5, BitWidth = 64, Description = "Floating-point register 1 (AFP register, binary floating-point group only).")]
        public ulong F1 { get => State.FPR1; set => State.FPR1 = value; }
        /// <summary>
        /// Floating-point register 3, an additional floating-point (AFP) register: exists only with the binary floating-point group.
        /// </summary>
        [Register("F3", Group = "Floating", DisplayOrder = 6, BitWidth = 64, Description = "Floating-point register 3 (AFP register, binary floating-point group only).")]
        public ulong F3 { get => State.FPR3; set => State.FPR3 = value; }
        /// <summary>
        /// Floating-point register 5, an additional floating-point (AFP) register: exists only with the binary floating-point group.
        /// </summary>
        [Register("F5", Group = "Floating", DisplayOrder = 7, BitWidth = 64, Description = "Floating-point register 5 (AFP register, binary floating-point group only).")]
        public ulong F5 { get => State.FPR5; set => State.FPR5 = value; }
        /// <summary>
        /// Floating-point register 7, an additional floating-point (AFP) register: exists only with the binary floating-point group.
        /// </summary>
        [Register("F7", Group = "Floating", DisplayOrder = 8, BitWidth = 64, Description = "Floating-point register 7 (AFP register, binary floating-point group only).")]
        public ulong F7 { get => State.FPR7; set => State.FPR7 = value; }
        /// <summary>
        /// Floating-point register 8, an additional floating-point (AFP) register: exists only with the binary floating-point group.
        /// </summary>
        [Register("F8", Group = "Floating", DisplayOrder = 9, BitWidth = 64, Description = "Floating-point register 8 (AFP register, binary floating-point group only).")]
        public ulong F8 { get => State.FPR8; set => State.FPR8 = value; }
        /// <summary>
        /// Floating-point register 9, an additional floating-point (AFP) register: exists only with the binary floating-point group.
        /// </summary>
        [Register("F9", Group = "Floating", DisplayOrder = 10, BitWidth = 64, Description = "Floating-point register 9 (AFP register, binary floating-point group only).")]
        public ulong F9 { get => State.FPR9; set => State.FPR9 = value; }
        /// <summary>
        /// Floating-point register 10, an additional floating-point (AFP) register: exists only with the binary floating-point group.
        /// </summary>
        [Register("F10", Group = "Floating", DisplayOrder = 11, BitWidth = 64, Description = "Floating-point register 10 (AFP register, binary floating-point group only).")]
        public ulong F10 { get => State.FPR10; set => State.FPR10 = value; }
        /// <summary>
        /// Floating-point register 11, an additional floating-point (AFP) register: exists only with the binary floating-point group.
        /// </summary>
        [Register("F11", Group = "Floating", DisplayOrder = 12, BitWidth = 64, Description = "Floating-point register 11 (AFP register, binary floating-point group only).")]
        public ulong F11 { get => State.FPR11; set => State.FPR11 = value; }
        /// <summary>
        /// Floating-point register 12, an additional floating-point (AFP) register: exists only with the binary floating-point group.
        /// </summary>
        [Register("F12", Group = "Floating", DisplayOrder = 13, BitWidth = 64, Description = "Floating-point register 12 (AFP register, binary floating-point group only).")]
        public ulong F12 { get => State.FPR12; set => State.FPR12 = value; }
        /// <summary>
        /// Floating-point register 13, an additional floating-point (AFP) register: exists only with the binary floating-point group.
        /// </summary>
        [Register("F13", Group = "Floating", DisplayOrder = 14, BitWidth = 64, Description = "Floating-point register 13 (AFP register, binary floating-point group only).")]
        public ulong F13 { get => State.FPR13; set => State.FPR13 = value; }
        /// <summary>
        /// Floating-point register 14, an additional floating-point (AFP) register: exists only with the binary floating-point group.
        /// </summary>
        [Register("F14", Group = "Floating", DisplayOrder = 15, BitWidth = 64, Description = "Floating-point register 14 (AFP register, binary floating-point group only).")]
        public ulong F14 { get => State.FPR14; set => State.FPR14 = value; }
        /// <summary>
        /// Floating-point register 15, an additional floating-point (AFP) register: exists only with the binary floating-point group.
        /// </summary>
        [Register("F15", Group = "Floating", DisplayOrder = 16, BitWidth = 64, Description = "Floating-point register 15 (AFP register, binary floating-point group only).")]
        public ulong F15 { get => State.FPR15; set => State.FPR15 = value; }
        /// <summary>
        /// Control register 0 (System/370 only).
        /// </summary>
        [Register("CR0", Group = "Control", DisplayOrder = 0, BitWidth = 32, Description = "Control register 0 (System/370 only).")]
        public uint CR0 { get => State.CR0; set => State.CR0 = value; }
        /// <summary>
        /// Control register 1 (System/370 only).
        /// </summary>
        [Register("CR1", Group = "Control", DisplayOrder = 1, BitWidth = 32, Description = "Control register 1 (System/370 only).")]
        public uint CR1 { get => State.CR1; set => State.CR1 = value; }
        /// <summary>
        /// Control register 2 (System/370 only).
        /// </summary>
        [Register("CR2", Group = "Control", DisplayOrder = 2, BitWidth = 32, Description = "Control register 2 (System/370 only).")]
        public uint CR2 { get => State.CR2; set => State.CR2 = value; }
        /// <summary>
        /// Control register 3 (System/370 only).
        /// </summary>
        [Register("CR3", Group = "Control", DisplayOrder = 3, BitWidth = 32, Description = "Control register 3 (System/370 only).")]
        public uint CR3 { get => State.CR3; set => State.CR3 = value; }
        /// <summary>
        /// Control register 4 (System/370 only).
        /// </summary>
        [Register("CR4", Group = "Control", DisplayOrder = 4, BitWidth = 32, Description = "Control register 4 (System/370 only).")]
        public uint CR4 { get => State.CR4; set => State.CR4 = value; }
        /// <summary>
        /// Control register 5 (System/370 only).
        /// </summary>
        [Register("CR5", Group = "Control", DisplayOrder = 5, BitWidth = 32, Description = "Control register 5 (System/370 only).")]
        public uint CR5 { get => State.CR5; set => State.CR5 = value; }
        /// <summary>
        /// Control register 6 (System/370 only).
        /// </summary>
        [Register("CR6", Group = "Control", DisplayOrder = 6, BitWidth = 32, Description = "Control register 6 (System/370 only).")]
        public uint CR6 { get => State.CR6; set => State.CR6 = value; }
        /// <summary>
        /// Control register 7 (System/370 only).
        /// </summary>
        [Register("CR7", Group = "Control", DisplayOrder = 7, BitWidth = 32, Description = "Control register 7 (System/370 only).")]
        public uint CR7 { get => State.CR7; set => State.CR7 = value; }
        /// <summary>
        /// Control register 8 (System/370 only).
        /// </summary>
        [Register("CR8", Group = "Control", DisplayOrder = 8, BitWidth = 32, Description = "Control register 8 (System/370 only).")]
        public uint CR8 { get => State.CR8; set => State.CR8 = value; }
        /// <summary>
        /// Control register 9 (System/370 only).
        /// </summary>
        [Register("CR9", Group = "Control", DisplayOrder = 9, BitWidth = 32, Description = "Control register 9 (System/370 only).")]
        public uint CR9 { get => State.CR9; set => State.CR9 = value; }
        /// <summary>
        /// Control register 10 (System/370 only).
        /// </summary>
        [Register("CR10", Group = "Control", DisplayOrder = 10, BitWidth = 32, Description = "Control register 10 (System/370 only).")]
        public uint CR10 { get => State.CR10; set => State.CR10 = value; }
        /// <summary>
        /// Control register 11 (System/370 only).
        /// </summary>
        [Register("CR11", Group = "Control", DisplayOrder = 11, BitWidth = 32, Description = "Control register 11 (System/370 only).")]
        public uint CR11 { get => State.CR11; set => State.CR11 = value; }
        /// <summary>
        /// Control register 12 (System/370 only).
        /// </summary>
        [Register("CR12", Group = "Control", DisplayOrder = 12, BitWidth = 32, Description = "Control register 12 (System/370 only).")]
        public uint CR12 { get => State.CR12; set => State.CR12 = value; }
        /// <summary>
        /// Control register 13 (System/370 only).
        /// </summary>
        [Register("CR13", Group = "Control", DisplayOrder = 13, BitWidth = 32, Description = "Control register 13 (System/370 only).")]
        public uint CR13 { get => State.CR13; set => State.CR13 = value; }
        /// <summary>
        /// Control register 14 (System/370 only).
        /// </summary>
        [Register("CR14", Group = "Control", DisplayOrder = 14, BitWidth = 32, Description = "Control register 14 (System/370 only).")]
        public uint CR14 { get => State.CR14; set => State.CR14 = value; }
        /// <summary>
        /// Control register 15 (System/370 only).
        /// </summary>
        [Register("CR15", Group = "Control", DisplayOrder = 15, BitWidth = 32, Description = "Control register 15 (System/370 only).")]
        public uint CR15 { get => State.CR15; set => State.CR15 = value; }

        /// <summary>
        /// Show the condition code and program mask as text.
        /// </summary>
        /// <returns>
        /// For example <c>CC=2 PM=0000</c>: the mask bits in PSW order, fixed-point overflow,
        /// decimal overflow, exponent underflow, significance.
        /// </returns>
        public override string GetFlagsAsString()
        {
            int pm = State.ProgramMask;
            return "CC=" + State.ConditionCode.ToString(CultureInfo.InvariantCulture)
                + " PM=" + ((pm >> 3) & 1).ToString(CultureInfo.InvariantCulture)
                + ((pm >> 2) & 1).ToString(CultureInfo.InvariantCulture)
                + ((pm >> 1) & 1).ToString(CultureInfo.InvariantCulture)
                + (pm & 1).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Read general register <paramref name="number"/>.
        /// </summary>
        /// <param name="number">
        /// Register number, 0-15.
        /// </param>
        /// <returns>
        /// Its 32 bits.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint GetGeneral(int number) => Unsafe.Add(ref State.GPR0, number & 15);

        /// <summary>
        /// Write general register <paramref name="number"/>.
        /// </summary>
        /// <param name="number">
        /// Register number, 0-15.
        /// </param>
        /// <param name="value">
        /// Its new 32 bits.
        /// </param>
        /// <remarks>
        /// Every write is noted in <see cref="AlteredGenerals"/>, with no test, for the
        /// general-register-alteration event of program-event recording: "The contents of a
        /// general register are considered to have been altered whenever a new value is placed
        /// into the register. Recognition of the event is not contingent on the new value being
        /// different from the previous one" (GA22-7000-4 page 43).
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void SetGeneral(int number, uint value)
        {
            Unsafe.Add(ref State.GPR0, number & 15) = value;
            AlteredGenerals |= 0x8000u >> (number & 15);
        }

        /// <summary>
        /// Read the hidden high 32 bits (bits 0-31 of a 64-bit register) of general register
        /// <paramref name="number"/>; see <see cref="CpuStateS370.GPRH0"/>.
        /// </summary>
        /// <param name="number">Register number, 0-15.</param>
        /// <returns>The hidden high 32 bits.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint GetGeneralHigh(int number) => Unsafe.Add(ref State.GPRH0, number & 15);

        /// <summary>
        /// Write the hidden high 32 bits of general register <paramref name="number"/>; see
        /// <see cref="CpuStateS370.GPRH0"/>. Not a general-register alteration for program-event
        /// recording: System/370 register bits 32-63 are not changed.
        /// </summary>
        /// <param name="number">Register number, 0-15.</param>
        /// <param name="value">Its new high 32 bits.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void SetGeneralHigh(int number, uint value) => Unsafe.Add(ref State.GPRH0, number & 15) = value;

        /// <summary>
        /// Read control register <paramref name="number"/>.
        /// </summary>
        /// <param name="number">
        /// Register number, 0-15.
        /// </param>
        /// <returns>
        /// Its 32 bits.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint GetControl(int number) => Unsafe.Add(ref State.CR0, number & 15);

        /// <summary>
        /// Write control register <paramref name="number"/>.
        /// </summary>
        /// <param name="number">
        /// Register number, 0-15.
        /// </param>
        /// <param name="value">
        /// Its new 32 bits.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void SetControl(int number, uint value) => Unsafe.Add(ref State.CR0, number & 15) = value;

        /// <summary>
        /// Read the raw bits of floating-point register <paramref name="number"/>.
        /// </summary>
        /// <param name="number">
        /// Register number 0-15. The caller has already rejected numbers the configuration does
        /// not allow (0, 2, 4, 6 only, unless the binary floating-point group adds the twelve
        /// AFP registers).
        /// </param>
        /// <returns>
        /// Its 64 bits.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ulong GetFloating(int number) => Unsafe.Add(ref State.FPR0, number & 15);

        /// <summary>
        /// Write the raw bits of floating-point register <paramref name="number"/>.
        /// </summary>
        /// <param name="number">
        /// Register number 0-15, already checked by the caller.
        /// </param>
        /// <param name="value">
        /// Its new 64 bits.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void SetFloating(int number, ulong value) => Unsafe.Add(ref State.FPR0, number & 15) = value;
    }
}
