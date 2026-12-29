//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.CPU.ND100;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100;

namespace RetroCore.Machines.ND100.Tests.ND110
{
    /// <summary>
    /// Hand-verified tests for the INTEGER 48-bit floating point (the ND standard format), which is a
    /// 1:1 port of the nd100x reference (src/cpu/float.c). There is NO 48-bit microcode oracle, so
    /// correctness is checked against exact, hand-computed known values and the NLZ&lt;-&gt;DNZ round trip.
    ///
    /// 48-bit format: T = sign(bit15) + 15-bit exponent biased 16384; A = high 16 mantissa bits;
    /// D = low 16 mantissa bits; mantissa normalized to [0.5,1) with the MSB (bit 31) explicit.
    /// Examples (exact): +1.0 = T040001 A100000 D0; +2.0 = T040002 A100000 D0;
    /// +3.0 = T040002 A140000 D0; +4.0 = T040003 A100000 D0; +6.0 = T040003 A140000 D0.
    /// </summary>
    internal class ND110_FloatingPoint48
    {
        ND100Machine machine;
        CpuND100 cpu;
        Registers regs;

        [SetUp]
        public void Setup()
        {
            // The default ND-110-1 fixture is 48-bit FPP - exactly what we want here.
            machine = new ND100Machine(MachineEnvironment.Test, "ND-110-1");
            cpu = (CpuND100)machine.cpu;
            regs = (Registers)cpu.CpuRegisters;
            Assert.That(regs.fppType, Is.EqualTo(CpuND100.FPPType.FPP48), "this fixture requires 48-bit FPP");
        }

        private static ushort O(string oct) => (ushort)Numeric.ParseIntValue(oct);

        private void WriteMem(uint address, ushort value) => cpu.WritePhysicalMemory(address, value);

        /// <summary>Runs one instruction at <paramref name="address"/> on the local 48-bit CPU.</summary>
        private void Step(ushort address)
        {
            regs.currentRegisters.P = address;
            machine.Run(address, 1, IsStepping: true);
        }

        // -------------------------------------------------------------------------------------------
        //  NLZ (integer -> 48-bit float): exact known values + the manual's mode/sign examples.
        // -------------------------------------------------------------------------------------------

        [Test]
        public void NLZ48_KnownValues()
        {
            ushort nlz = O("151420"); // NLZ scaling +16
            (short v, string t, string a, string d)[] cases =
            {
                (1,  "040001", "100000", "000000"), // +1.0
                (2,  "040002", "100000", "000000"), // +2.0
                (3,  "040002", "140000", "000000"), // +3.0 (0.75 * 2^2)
                (-1, "140001", "100000", "000000"), // -1.0
                (-3, "140002", "140000", "000000"), // -3.0
                (0,  "000000", "000000", "000000"), // +0 -> floating zero (T also cleared)
            };
            foreach (var (v, t, a, d) in cases)
            {
                regs.currentRegisters.T = 0x1234; // NLZ must overwrite T in 48-bit mode
                regs.currentRegisters.A = (ushort)v;
                regs.currentRegisters.D = 0x5678;
                WriteMem(0x600, nlz);
                Step(0x600);
                Assert.That((ushort)regs.currentRegisters.T, Is.EqualTo(O(t)), $"NLZ({v}) T");
                Assert.That((ushort)regs.currentRegisters.A, Is.EqualTo(O(a)), $"NLZ({v}) A");
                Assert.That((ushort)regs.currentRegisters.D, Is.EqualTo(O(d)), $"NLZ({v}) D");
            }
        }

        // -------------------------------------------------------------------------------------------
        //  NLZ -> DNZ round trip: for scaling +16 / -16 the pair is the identity on integers.
        // -------------------------------------------------------------------------------------------

        [Test]
        public void NLZ48_DNZ48_RoundTrip()
        {
            ushort nlz = O("151420"); // +16
            ushort dnz = O("152360"); // -16
            short[] values = { 0, 1, 2, 3, 7, 8, 100, 1000, 12345, 32767, -1, -2, -7, -100, -12345, -32767 };
            foreach (short v in values)
            {
                regs.currentRegisters.T = 0;
                regs.currentRegisters.A = (ushort)v;
                regs.currentRegisters.D = 0;
                WriteMem(0x600, nlz);
                Step(0x600);          // A,T,D now hold the float for v

                WriteMem(0x601, dnz);
                Step(0x601);          // back to integer
                Assert.That((short)regs.currentRegisters.A, Is.EqualTo(v), $"NLZ->DNZ round trip for {v}");
            }
        }

        [Test]
        public void DNZ48_Underflow_ReturnsZero()
        {
            // A tiny 48-bit float (|x| < 2^-16) must DNZ(-16) to 0 (the shift-by->=32 underflow guard).
            // Build 2^-20: mantissa 0.5 (A=100000), exponent -19 -> T = 16384 - 19 = 16365 = 037755.
            ushort dnz = O("152360"); // -16
            regs.currentRegisters.T = (ushort)(16384 - 19);
            regs.currentRegisters.A = O("100000");
            regs.currentRegisters.D = 0;
            WriteMem(0x600, dnz);
            Step(0x600);
            Assert.That((ushort)regs.currentRegisters.A, Is.EqualTo(0), "DNZ underflow -> 0");
        }

        // -------------------------------------------------------------------------------------------
        //  Arithmetic: exact hand-computed known values. Opcode *1 => operand at ea = P + 1 (3 words).
        // -------------------------------------------------------------------------------------------

        private void ArithKnown(ushort opcode, string rt, string ra, string rd,
                                string mt, string ma, string md,
                                string et, string ea, string ed, string what)
        {
            regs.currentRegisters.T = O(rt);
            regs.currentRegisters.A = O(ra);
            regs.currentRegisters.D = O(rd);
            WriteMem(0x600, opcode);
            WriteMem(0x601, O(mt));
            WriteMem(0x602, O(ma));
            WriteMem(0x603, O(md));
            Step(0x600);
            Assert.That((ushort)regs.currentRegisters.T, Is.EqualTo(O(et)), $"{what} T");
            Assert.That((ushort)regs.currentRegisters.A, Is.EqualTo(O(ea)), $"{what} A");
            Assert.That((ushort)regs.currentRegisters.D, Is.EqualTo(O(ed)), $"{what} D");
        }

        [Test]
        public void FAD48_1_plus_3_is_4()
        {
            // 1.0 + 3.0 = 4.0
            ArithKnown(O("100001"), "040001", "100000", "000000",
                                    "040002", "140000", "000000",
                                    "040003", "100000", "000000", "FAD 1+3");
        }

        [Test]
        public void FSB48_4_minus_1_is_3()
        {
            // 4.0 - 1.0 = 3.0
            ArithKnown(O("104001"), "040003", "100000", "000000",
                                    "040001", "100000", "000000",
                                    "040002", "140000", "000000", "FSB 4-1");
        }

        [Test]
        public void FMU48_3_times_2_is_6()
        {
            // 3.0 * 2.0 = 6.0
            ArithKnown(O("110001"), "040002", "140000", "000000",
                                    "040002", "100000", "000000",
                                    "040003", "140000", "000000", "FMU 3*2");
        }

        [Test]
        public void FDV48_6_div_2_is_3()
        {
            // 6.0 / 2.0 = 3.0
            ArithKnown(O("114001"), "040003", "140000", "000000",
                                    "040002", "100000", "000000",
                                    "040002", "140000", "000000", "FDV 6/2");
        }

        [Test]
        public void FDV48_DivideByZero_SetsZ()
        {
            // 6.0 / 0.0 : divide-by-zero sets Z and returns the ND largest-magnitude pattern.
            regs.currentRegisters.STS.Z = false;
            regs.currentRegisters.T = O("040003");
            regs.currentRegisters.A = O("140000");
            regs.currentRegisters.D = O("000000");
            WriteMem(0x600, O("114001"));
            WriteMem(0x601, 0);
            WriteMem(0x602, 0);
            WriteMem(0x603, 0);
            Step(0x600);
            Assert.That(regs.currentRegisters.STS.Z, Is.True, "FDV by zero sets Z");
        }
    }
}
