//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Memory;
using RetroCore.Chips.Sun;
using RetroCore.CPU.SPARC;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// Everything the bus of the SPARCstation LX and Classic tells its listeners, in order, while a program makes every
    /// width of load and store. The numbers were taken before the MMU and the caches were made faster.
    /// </summary>
    [TestFixture]
    public class Sun4mMicroSparcTraceTests
    {
        private const ulong HashStart = 14695981039346656037;

        [TestCase("lx")]
        [TestCase("classic")]
        public void TheBusTellsTheSame_AndTheProgramEndsTheSame(string model)
        {
            const ulong expectedTold = 0x4781_EED4_6F0D_B70C, expectedState = 0x8787_7B2F_2DEB_AE6D;
            Sun4mMicroSparcMachine machine = NewMachine(model);
            ulong told = HashStart;
            machine.Bus.MemoryAccessed += (address, space, value, isWrite, _, _) =>
                told = Mix(Mix(Mix(told, address), (ulong)(uint)space), ((ulong)value << 1) | (isWrite ? 1ul : 0));

            machine.Run(300_000);

            Assert.That(State(machine), Is.EqualTo(expectedState), "0x" + State(machine).ToString("X16"));
            Assert.That(told, Is.EqualTo(expectedTold), "0x" + told.ToString("X16"));

            Sun4mMicroSparcMachine unheard = NewMachine(model);
            unheard.Run(300_000);
            Assert.That(State(unheard), Is.EqualTo(expectedState), "the same with nobody listening");
        }

        // Registers, clocks, the MMU's fault registers and record of requests, and memory.
        private static ulong State(Sun4mMicroSparcMachine machine)
        {
            SPARCCpu cpu = machine.Sparc;
            ulong hash = Mix(Mix(Mix(HashStart, (ulong)cpu.TotalCycles), (ulong)machine.DeviceScheduler!.CurrentTick), cpu.State.PC);
            for (int i = 0; i < 32; i++) hash = Mix(hash, cpu.ReadIntegerRegister(i));
            for (int back = 0; back < 8; back++)
            {
                Assert.That(machine.Mmu.RecentRequest(back, out MicroSparcMmu.RequestRecord request), Is.True);
                hash = Mix(Mix(hash, request.FetchAddress), (ulong)request.FetchFlags);
                hash = Mix(Mix(hash, request.DataAccesses), (ulong)request.DataFlags);
                if (request.DataAccesses != 0) hash = Mix(Mix(hash, request.DataAddress), (ulong)request.DataKind);
            }
            hash = Mix(Mix(hash, machine.Mmu.FaultStatus), machine.Mmu.FaultAddress);
            for (uint address = 0; address < 0x2_0000; address++) hash = Mix(hash, machine.Bus.ReadMemory(address, ReadFlags.Debugger));
            return hash;
        }

        private static ulong Mix(ulong hash, ulong value) => (hash ^ value) * 1099511628211;

        // Page tables at 0x101000 (SPARC Version 8 manual, Figures H-7 and H-8): the first 256 KB at its own address,
        // page 8 not cacheable. The MMU and both caches are on.
        private static Sun4mMicroSparcMachine NewMachine(string model)
        {
            byte[] prom = new byte[256 * 1024];
            Sun4mMicroSparcMachine machine = model == "lx" ? new Sun4mLxMachine(prom) : new Sun4mClassicMachine(prom);
            void Word(uint address, uint value) => machine.Bus.WriteMemory32(address, value);
            Word(0x10_1000, 0x0001_0201);
            Word(0x10_2000, 0x0001_0301);
            Word(0x10_3000, 0x0001_0401);
            for (uint page = 0; page < 64; page++) Word(0x10_4000 + (4 * page), (page << 8) | (page == 8 ? 0x0Eu : 0x8Eu));
            List<uint> program = Program();
            for (int i = 0; i < program.Count; i++) Word(4 * (uint)i, program[i]);
            machine.Sparc.State.AsiWrite!(0x100, 0x04, 4, 0x10_1000 >> 4);
            machine.Sparc.State.AsiWrite!(0, 0x04, 4, 0x0301);   // IE, DE and E
            Assert.That(machine.Sparc.TryGotoAddress(0, out string? problem), Is.True, problem);
            return machine;
        }

        // %g1 = 0x10000 and %l1 walks through 32 KB, so the data cache misses; %l0 is the page that is not cacheable.
        // Encodings: SPARC Version 8 manual, appendix B.
        private static List<uint> Program()
        {
            const int g1 = 1, g2 = 2, g3 = 3, g4 = 4, g5 = 5, g6 = 6, l0 = 16, l1 = 17, l2 = 18, l3 = 19;
            List<uint> code = new List<uint>
            {
                Sethi(g1, 0x1_0000), Sethi(l0, 0x8000), Alu(0x00, l1, 0, 0), Sethi(l2, 0x7C00),
                (2u << 30) | ((uint)l3 << 25) | ((uint)g1 << 14) | l1,                                           // add
                Memory(0x04, g4, l3, 0), Memory(0x00, g2, l3, 4), Memory(0x05, g4, l3, 9), Memory(0x01, g3, l3, 9),   // st ld stb ldub
                Memory(0x06, g4, l3, 14), Memory(0x02, g5, l3, 14), Memory(0x07, g2, l3, 16), Memory(0x03, g6, l3, 24), // sth lduh std ldd
                Memory(0x0D, g5, l3, 33), Memory(0x0F, g4, l3, 36), Memory(0x09, g5, l3, 33), Memory(0x0A, g5, l3, 14), // ldstub swap ldsb ldsh
                Memory(0x04, g4, l0, 8), Memory(0x00, g5, l0, 8), Memory(0x05, g4, l0, 3), Memory(0x02, g5, l0, 2),
                Memory(0x04, l1, 0, 0x7F0),                                                                       // into the page of the code
                Alu(0x00, g4, g4, 0x123), Alu(0x00, l1, l1, 40),
                (2u << 30) | ((uint)l1 << 25) | (1u << 19) | ((uint)l1 << 14) | l2,                               // and
            };
            code.Add(0x1080_0000u | ((uint)(4 - code.Count) & 0x3F_FFFF));   // ba to the add
            code.Add(0x0100_0000u);
            return code;
        }

        private static uint Sethi(int rd, uint value) => ((uint)rd << 25) | (4u << 22) | (value >> 10);

        private static uint Alu(int op3, int rd, int rs1, int immediate)
            => (2u << 30) | ((uint)rd << 25) | ((uint)op3 << 19) | ((uint)rs1 << 14) | (1u << 13) | (uint)immediate;

        private static uint Memory(int op3, int rd, int rs1, int offset)
            => (3u << 30) | ((uint)rd << 25) | ((uint)op3 << 19) | ((uint)rs1 << 14) | (1u << 13) | (uint)offset;
    }
}
