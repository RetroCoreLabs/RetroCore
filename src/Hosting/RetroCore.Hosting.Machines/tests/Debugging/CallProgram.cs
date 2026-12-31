//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions;
using RetroCore.SystemBus;
using RetroCore.CPU.Base;
using RetroCore.CPU.Intelx86;
using RetroCore.CPU.ND100;
using RetroCore.CPU.SPARC;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Machines.Base;
using RetroCore.Machines.Generic6502;
using RetroCore.Machines.Generic6809;
using RetroCore.Machines.Generic68K;
using RetroCore.Machines.Generic8080;
using RetroCore.Machines.GenericZ80;
using RetroCore.Machines.ND100;

namespace RetroCore.Hosting.Machines.Tests.Debugging
{
    /// <summary>
    /// The same little program on one CPU: a loop that calls a subroutine, which calls itself twice more.
    /// </summary>
    /// <remarks>
    /// Every call of the subroutine to itself comes back to one address, <see cref="AfterInnerCall"/>, so
    /// a step over that call must tell the call it began at from those further in.
    /// </remarks>
    public sealed class CallProgram
    {
        /// <summary>Makes the machine with the program in it, ready to run from <see cref="Loop"/>.</summary>
        public delegate MachineBase MachineMaker();

        private readonly string _name;

        private CallProgram(string name, MachineMaker make, uint loop, uint call, uint afterCall, uint subroutine, uint innerCall, uint afterInnerCall)
        {
            _name = name;
            Make = make;
            Loop = loop;
            Call = call;
            AfterCall = afterCall;
            Subroutine = subroutine;
            InnerCall = innerCall;
            AfterInnerCall = afterInnerCall;
        }

        /// <summary>Makes the machine.</summary>
        public MachineMaker Make { get; }

        /// <summary>The first instruction of the loop: the counter gets 3.</summary>
        public uint Loop { get; }

        /// <summary>The call in the loop.</summary>
        public uint Call { get; }

        /// <summary>The instruction after it.</summary>
        public uint AfterCall { get; }

        /// <summary>The first instruction of the subroutine: the counter goes down.</summary>
        public uint Subroutine { get; }

        /// <summary>The subroutine's call of itself, passed over when the counter is 0.</summary>
        public uint InnerCall { get; }

        /// <summary>The instruction after it, where every inner call comes back.</summary>
        public uint AfterInnerCall { get; }

        /// <summary>The program for every CPU.</summary>
        public static CallProgram[] All { get; } =
        {
            Mos6502(), Z80(), I8080(), Mc6809(), Mc68000(), X86(), Nd100(), Sparc(),
        };

        /// <inheritdoc/>
        public override string ToString() => _name;

        private static CallProgram Mos6502()
        {
            const ushort At = 0xF000;
            return new CallProgram("6502", Make, At + 3, At + 5, At + 8, At + 0x10, At + 0x13, At + 0x16);

            static MachineBase Make()
            {
                Generic6502Machine machine = new Generic6502Machine();
                machine.MountProgram(new byte[]
                {
                    0xA2, 0xFF, 0x9A,           // LDX #$FF ; TXS
                    0xA2, 0x03,                 // LDX #3
                    0x20, 0x10, 0xF0,           // JSR sub
                    0xE6, 0x10,                 // INC $10
                    0x4C, 0x03, 0xF0,           // JMP loop
                    0xEA, 0xEA, 0xEA,
                    0xCA,                       // sub: DEX
                    0xF0, 0x03,                 // BEQ back
                    0x20, 0x10, 0xF0,           // JSR sub
                    0xE6, 0x11,                 // back: INC $11
                    0x60,                       // RTS
                }, At);
                return machine;
            }
        }

        // The same bytes on both: the program uses only what the Z80 took over from the 8080.
        private static byte[] ProgramFor8080() => new byte[]
        {
            0x31, 0x00, 0xF0,                   // LXI SP,F000
            0x06, 0x03,                         // MVI B,3
            0xCD, 0x10, 0x00,                   // CALL sub
            0x0C,                               // INR C
            0xC3, 0x03, 0x00,                   // JMP loop
            0x00, 0x00, 0x00, 0x00,
            0x05,                               // sub: DCR B
            0xCA, 0x17, 0x00,                   // JZ back
            0xCD, 0x10, 0x00,                   // CALL sub
            0x14,                               // back: INR D
            0xC9,                               // RET
        };

        private static CallProgram Z80()
        {
            return new CallProgram("Z80", Make, 3, 5, 8, 0x10, 0x14, 0x17);

            static MachineBase Make()
            {
                GenericZ80Machine machine = new GenericZ80Machine();
                machine.MountProgram(ProgramFor8080());
                return machine;
            }
        }

        private static CallProgram I8080()
        {
            return new CallProgram("8080", Make, 3, 5, 8, 0x10, 0x14, 0x17);

            static MachineBase Make()
            {
                Generic8080Machine machine = new Generic8080Machine();
                Poke(machine, 0, ProgramFor8080());
                machine.Cpu.CpuRegisters!.PC = 0;
                return machine;
            }
        }

        private static CallProgram Mc6809()
        {
            const ushort At = 0xF000;
            return new CallProgram("6809", Make, At + 4, At + 6, At + 9, At + 0x10, At + 0x13, At + 0x16);

            static MachineBase Make()
            {
                Generic6809Machine machine = new Generic6809Machine();
                machine.MountProgram(new byte[]
                {
                    0x10, 0xCE, 0x70, 0x00,     // LDS #$7000
                    0x86, 0x03,                 // LDA #3
                    0xBD, 0xF0, 0x10,           // JSR sub
                    0x5C,                       // INCB
                    0x7E, 0xF0, 0x04,           // JMP loop
                    0x12, 0x12, 0x12,
                    0x4A,                       // sub: DECA
                    0x27, 0x03,                 // BEQ back
                    0xBD, 0xF0, 0x10,           // JSR sub
                    0x5C,                       // back: INCB
                    0x39,                       // RTS
                }, At);
                return machine;
            }
        }

        private static CallProgram Mc68000()
        {
            const uint At = 0x1000;
            return new CallProgram("68000", Make, At + 4, At + 6, At + 0x0A, At + 0x20, At + 0x24, At + 0x28);

            static MachineBase Make()
            {
                Generic68KMachine machine = new Generic68KMachine();
                byte[] program = new byte[0x2C];
                Words(program, 0x00, 0x4FF8, 0x7000);   // LEA $7000.W,A7
                Words(program, 0x04, 0x7003);           // MOVEQ #3,D0
                Words(program, 0x06, 0x4EB8, 0x1020);   // JSR sub
                Words(program, 0x0A, 0x5281);           // ADDQ.L #1,D1
                Words(program, 0x0C, 0x4EF8, 0x1004);   // JMP loop
                Words(program, 0x20, 0x5340);           // sub: SUBQ.W #1,D0
                Words(program, 0x22, 0x6704);           // BEQ back
                Words(program, 0x24, 0x4EB8, 0x1020);   // JSR sub
                Words(program, 0x28, 0x5282);           // back: ADDQ.L #1,D2
                Words(program, 0x2A, 0x4E75);           // RTS
                machine.MountProgram(program, At);
                return machine;
            }
        }

        private static CallProgram X86()
        {
            const uint At = 0x1000;
            return new CallProgram("8086", Make, At + 3, At + 6, At + 9, At + 0x20, At + 0x23, At + 0x26);

            static MachineBase Make()
            {
                X86Machine machine = new X86Machine();
                byte[] program = new byte[0x28];
                Bytes(program, 0x00, 0xBC, 0x00, 0x70);     // MOV SP,7000
                Bytes(program, 0x03, 0xB9, 0x03, 0x00);     // MOV CX,3
                Bytes(program, 0x06, 0xE8, 0x17, 0x00);     // CALL sub
                Bytes(program, 0x09, 0x40);                 // INC AX
                Bytes(program, 0x0A, 0xEB, 0xF7);           // JMP loop
                Bytes(program, 0x20, 0x49);                 // sub: DEC CX
                Bytes(program, 0x21, 0x74, 0x03);           // JZ back
                Bytes(program, 0x23, 0xE8, 0xFA, 0xFF);     // CALL sub
                Bytes(program, 0x26, 0x43);                 // back: INC BX
                Bytes(program, 0x27, 0xC3);                 // RET
                Poke(machine, At, program);
                machine.Reset();
                ref CpuState8086 s = ref machine.Processor.Registers.State;
                s.CS = 0;
                s.CsBase = 0;
                s.SS = 0;
                s.DS = 0;
                s.EIP = At;
                return machine;
            }
        }

        private static CallProgram Nd100()
        {
            const ushort At = 0x0600;
            return new CallProgram("ND-100", Make, At + 1, At + 3, At + 4, At + 0x10, At + 0x14, At + 0x15);

            // The ND-100 has no stack for return addresses: the subroutine keeps L where X points.
            static MachineBase Make()
            {
                ND100Machine machine = new ND100Machine(MachineEnvironment.Test);
                CpuND100 cpu = (CpuND100)machine.cpu!;
                ushort[] main = { 0x581E, 0xF1FD, 0x081D, 0xB80D, 0xF601, 0xA8FC };
                //                LDX st  SAA -3  STA cnt JPL sub AAT 1   JMP loop
                ushort[] sub = { 0xCC65, 0x0C00, 0xF701, 0x400C, 0xB8FC, 0xF7FF, 0x4C00, 0xCC6C, 0xCC62 };
                //               COPY    STA ,X  AAX 1   MIN cnt JPL sub AAX -1  LDA ,X  COPY    EXIT
                for (int i = 0; i < main.Length; i++) Put(cpu, At + i, main[i]);
                for (int i = 0; i < sub.Length; i++) Put(cpu, At + 0x10 + i, sub[i]);
                Put(cpu, At + 0x1E, 0x0700);
                Registers registers = (Registers)cpu.CpuRegisters!;
                registers.currentRegisters.P = At;
                registers.runState = Registers.STATE.RUN;
                return machine;
            }

            static void Put(CpuND100 cpu, int address, ushort word)
                => cpu.WriteVirtualMemory((ushort)address, word, CpuND100.PageTable.StandardPageTable);
        }

        private static CallProgram Sparc()
        {
            const uint At = 0x1000;
            // A call comes back behind its delay slot.
            return new CallProgram("SPARC", Make, At, At + 4, At + 0x0C, At + 0x40, At + 0x50, At + 0x58);

            static MachineBase Make()
            {
                SparcMachine machine = new SparcMachine();
                uint[] main = { 0x8210_2003, 0x4000_000F, 0x0100_0000, 0x8600_E001, 0x10BF_FFFC, 0x0100_0000 };
                //              mov 3,%g1    call sub     nop          inc %g3      ba loop      nop
                uint[] sub = { 0x9DE3_BFA0, 0x82A0_6001, 0x0280_0004, 0x0100_0000, 0x7FFF_FFFC, 0x0100_0000, 0x8400_A001, 0x81C7_E008, 0x81E8_0000 };
                //             save         deccc %g1    be back      nop          call sub     nop          inc %g2      ret          restore
                for (int i = 0; i < main.Length; i++) machine.Bus.WriteMemory32(At + (uint)(4 * i), main[i]);
                for (int i = 0; i < sub.Length; i++) machine.Bus.WriteMemory32(At + 0x40 + (uint)(4 * i), sub[i]);
                machine.Reset();
                machine.Processor.State.WIM = 0;
                machine.Processor.State.PC = At;
                machine.Processor.State.NPC = At + 4;
                return machine;
            }
        }

        private static void Poke(MachineBase machine, uint address, byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++) machine.Bus.WriteMemory(address + (uint)i, bytes[i]);
        }

        private static void Bytes(byte[] program, int at, params byte[] bytes) => bytes.CopyTo(program, at);

        private static void Words(byte[] program, int at, params ushort[] words)
        {
            for (int i = 0; i < words.Length; i++)
            {
                program[at + (2 * i)] = (byte)(words[i] >> 8);
                program[at + (2 * i) + 1] = (byte)words[i];
            }
        }

        // 1 MB of RAM and an 8086.
        private sealed class X86Machine : MachineBase
        {
            public X86Machine() : this(new MachineBuilder().WithCpuType(CpuArchitecture.X86)
                .Memory().Ram(0, 0xFFFFF, "RAM").Build())
            {
            }

            private X86Machine(SystemBus.SystemBus bus) : base(bus, new Cpu8086(bus))
            {
                EnableDeviceScheduler(4_772_727);
            }

            public Cpu8086 Processor => (Cpu8086)Cpu;

            public override long Run(int maxInstructions) => RunScheduled(new Step(this), maxInstructions);

            public override void Reset() => Processor.Reset();

            private readonly struct Step : IScheduledCpuStep
            {
                private readonly X86Machine _machine;
                public Step(X86Machine machine) => _machine = machine;
                public void Execute() => _machine.DeviceScheduler!.ProcessTicks(_machine.Processor.ExecuteOne());
            }
        }

        // 1 MB of RAM and a SPARC.
        private sealed class SparcMachine : MachineBase
        {
            public SparcMachine() : this(new MachineBuilder().WithCpuType(CpuArchitecture.SPARC)
                .Memory().Ram(0, 0xFFFFF, "RAM").Build())
            {
            }

            private SparcMachine(SystemBus.SystemBus bus) : base(bus, new SPARCCpu(bus, CPU.SPARC.CpuLevel.CY7C601))
            {
                EnableDeviceScheduler(40_000_000);
            }

            public SPARCCpu Processor => (SPARCCpu)Cpu;

            public override long Run(int maxInstructions) => RunScheduled(new Step(this), maxInstructions);

            public override void Reset() => Processor.Reset();

            private readonly struct Step : IScheduledCpuStep
            {
                private readonly SparcMachine _machine;
                public Step(SparcMachine machine) => _machine = machine;
                public void Execute() => _machine.DeviceScheduler!.ProcessTicks(_machine.Processor.ExecuteOne());
            }
        }
    }
}
