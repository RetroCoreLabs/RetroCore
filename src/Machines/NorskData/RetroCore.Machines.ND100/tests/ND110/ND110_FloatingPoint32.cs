//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define _REMOTE_DEBUGGER_

#if _REMOTE_DEBUGGER_
using Emulated.Debugger;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.CPU.ND100.OldFramework.Machine;
using RetroCore.CPU.ND100;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100;

namespace RetroCore.Machines.ND100.Tests.ND110
{
    /// <summary>
    /// Cross-validates RetroCore's INTEGER 32-bit floating point (NLZ, DNZ, FAD, FSB, FMU, FDV)
    /// against the LIVE ND-110 RASK microcode oracle on localhost:9000, which is a genuine 32-bit-FPP
    /// machine (NLZ 007514 / DNZ 007520 leave T untouched — ND-100 manual §3.1.2.6).
    ///
    /// The machine is reconfigured to <see cref="CpuND100.FPPType.FPP32"/> so the LOCAL CPU and the
    /// oracle run the same float mode. <see cref="UnitTestHelperND100.SyncStepCpu"/> runs ONE
    /// instruction on both and compares every architectural register — a pass means RetroCore's
    /// integer result is bit-exact with the microcode.
    ///
    /// The 32-bit packed format (confirmed against the oracle): sign in A bit 15; 9-bit exponent
    /// biased 257 in A bits 14..6; hidden-bit 23-bit mantissa (top 6 bits in A[5:0], low 16 in D).
    /// </summary>
    internal class ND110_FloatingPoint32
    {
        ND100Machine machine;
        ND100Memory mem;
        CpuND100 cpu;
        Registers regs;
        UnitTestHelperND100 unitTestHelper;

        [SetUp]
        public void Setup()
        {
            machine = new ND100Machine(MachineEnvironment.Test, "ND-110-1");

            // The oracle is a 32-bit-FPP machine; put the local CPU in the same mode so the two are
            // comparable (the default ND-110-1 fixture is 48-bit).
            machine.SetCpuConfigValue("fpp", "FPP32");
            machine.ApplyCpuConfig();

            mem = machine.mem;
            cpu = (CpuND100)machine.cpu;
            regs = (Registers)cpu.CpuRegisters;

            unitTestHelper = new UnitTestHelperND100();
            unitTestHelper.ClearRemoteMemory();
        }

        // -------------------------------------------------------------------------------------------
        //  Test-side helpers (host double is fine here: it only builds a valid input BIT PATTERN — the
        //  CPU and oracle never see a host double).
        // -------------------------------------------------------------------------------------------

        /// <summary>Build the native 32-bit ND float (A high word, D low word) for a value.</summary>
        private static void Pack32(double v, out ushort A, out ushort D)
        {
            if (v == 0.0) { A = 0; D = 0; return; }
            int sign = 0;
            if (v < 0) { sign = 0x8000; v = -v; }

            int e = 0;
            while (v >= 1.0) { v *= 0.5; e++; }
            while (v < 0.5) { v *= 2.0; e--; }

            // mantissa in [0.5,1) -> 23-bit integer in [2^22, 2^23)
            long m23 = (long)System.Math.Round(v * 8388608.0);
            if (m23 >= 8388608) { m23 >>= 1; e++; }
            if (m23 < 4194304) { m23 <<= 1; e--; } // guard (rounding down out of range)

            int eb = e + 257;
            A = (ushort)(sign | ((eb & 0x1FF) << 6) | (int)((m23 >> 16) & 0x3F));
            D = (ushort)(m23 & 0xFFFF);
        }

        /// <summary>Writes a word to BOTH the local CPU physical memory and the oracle's memory.</summary>
        private void WriteBoth(uint address, ushort value)
        {
            cpu.WritePhysicalMemory(address, value);
            unitTestHelper.WriteRemoteMemory(address, value, false, 0, true);
        }

        /// <summary>
        /// Sets up P + opcode, runs one step on the oracle (from the pre-execution registers) and one
        /// step on the local CPU, then asserts the architecturally-specified FP outputs match: the
        /// floating accumulator words (T,A,D) and the Z error indicator.
        ///
        /// We intentionally compare only the manual's "Affected" set (NLZ -> T,A,D; DNZ -> A,T,D,Z;
        /// FAD/FSB/FMU -> T,A,D; FDV -> T,A,D,Z) and NOT the M (Multishift) / carry / rounding side
        /// bits: those are internal shift-ALU artifacts the microcode leaves behind, not part of the
        /// defined FP result, and the ND-100 manuals do not list them as affected by these ops.
        /// </summary>
        private void RunAndCompare(ushort address, ushort opcode, string what, bool resultDefinedOnError = true)
        {
            regs.currentRegisters.P = address;
            regs.currentRegisters.STS.Z = false; // clean pre-state so a prior op's Z does not leak
            WriteBoth(address, opcode);

            // Oracle first: StepRemoteOnly syncs the PRE-execution local registers to the oracle, then
            // steps the oracle once. (cpu.regs is still the pre-state here — local has not run yet.)
            bool ok = unitTestHelper.StepRemoteOnly(cpu, out ushort oA, out ushort oT, out ushort oD, out ushort oSTS, out ushort oP);
            Assert.That(ok, Is.True, $"{what}: oracle step failed (is the ND-110 oracle up on :9000?)");

            // Now run the local CPU one step from the same pre-state.
            machine.Run((uint)address, 1, IsStepping: true);

            ushort lA = (ushort)regs.currentRegisters.A;
            ushort lT = (ushort)regs.currentRegisters.T;
            ushort lD = (ushort)regs.currentRegisters.D;
            bool lZ = regs.currentRegisters.STS.Z;
            bool oZ = (oSTS & (1 << 3)) != 0;

            string ctx = $"{what}: oracle[T={Numeric.Num2Str(oT)} A={Numeric.Num2Str(oA)} D={Numeric.Num2Str(oD)} Z={(oZ ? 1 : 0)}] " +
                         $"local[T={Numeric.Num2Str(lT)} A={Numeric.Num2Str(lA)} D={Numeric.Num2Str(lD)} Z={(lZ ? 1 : 0)}]";

            // Overflow on DNZ leaves the A register holding a microcode-internal intermediate that the
            // ND-100 manual defines as invalid ("overflow -> Z set", the integer result is meaningless).
            // In that case only the Z indicator is meaningful, so compare Z alone.
            if (!resultDefinedOnError && oZ)
            {
                Assert.That(lZ, Is.EqualTo(oZ), "Z " + ctx);
                return;
            }

            Assert.That(lA, Is.EqualTo(oA), "A " + ctx);
            Assert.That(lD, Is.EqualTo(oD), "D " + ctx);
            Assert.That(lT, Is.EqualTo(oT), "T " + ctx);
            Assert.That(lZ, Is.EqualTo(oZ), "Z " + ctx);
        }

        // -------------------------------------------------------------------------------------------
        //  NLZ — integer -> 32-bit float (T untouched)
        // -------------------------------------------------------------------------------------------

        [Test]
        public void NLZ32_Sweep()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort nlz = (ushort)Numeric.ParseIntValue("151420"); // NLZ scaling +16 (020 oct)

            // normal, zero, negative, boundary
            short[] values = { 0, 1, 2, 3, 7, 8, 100, 1000, 16384, 32767, -1, -2, -7, -100, -16384, -32767 };
            foreach (short v in values)
            {
                regs.currentRegisters.T = 0x1234; // sentinel: NLZ must NOT change T in 32-bit mode
                regs.currentRegisters.A = (ushort)v;
                regs.currentRegisters.D = 0x5678;
                RunAndCompare(address, nlz, $"NLZ({v})");
            }
        }

        // -------------------------------------------------------------------------------------------
        //  DNZ — 32-bit float -> integer (T untouched)
        // -------------------------------------------------------------------------------------------

        [Test]
        public void DNZ32_Sweep()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort dnz = (ushort)Numeric.ParseIntValue("152360"); // DNZ scaling -16 (0360 oct)

            // Build the floats via the oracle-consistent packer. Include normal, zero, negative,
            // fractional (truncation), underflow (tiny), and overflow (large) cases.
            double[] values = { 0.0, 0.5, 1.0, 1.5, 2.0, 3.0, 7.0, 7.9, 100.0, -1.0, -2.5, -100.0,
                                1e-3, 1e-5, 5e-6, 3000.0, 10000.0, 40000.0 };
            foreach (double v in values)
            {
                Pack32(v, out ushort A, out ushort D);
                regs.currentRegisters.T = 0x1234; // sentinel
                regs.currentRegisters.A = A;
                regs.currentRegisters.D = D;
                // DNZ result is invalid on overflow (Z), so only Z is compared in that case.
                RunAndCompare(address, dnz, $"DNZ({v}) [A={Numeric.Num2Str(A)} D={Numeric.Num2Str(D)}]", resultDefinedOnError: false);
            }
        }

        // -------------------------------------------------------------------------------------------
        //  Arithmetic — reg (A,D) OP mem (ea, ea+1). Opcode *1 => ea = P + 1.
        // -------------------------------------------------------------------------------------------

        private void ArithCase(ushort address, ushort opcode, string mnem, double regVal, double memVal)
        {
            Pack32(regVal, out ushort ra, out ushort rd);
            Pack32(memVal, out ushort ma, out ushort md);

            regs.currentRegisters.A = ra;
            regs.currentRegisters.D = rd;
            regs.currentRegisters.T = 0; // 32-bit ignores T; keep both sides equal

            // Operand at ea = address + 1 (two words for 32-bit)
            WriteBoth(address + 1u, ma);
            WriteBoth(address + 2u, md);

            RunAndCompare(address, opcode, $"{mnem}({regVal},{memVal})");
        }

        [Test]
        public void FAD32_Cases()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort fad = (ushort)Numeric.ParseIntValue("100001"); // FAD *1
            (double a, double b)[] cases =
            {
                (1.0, 3.0), (0.5, 0.25), (100.0, 0.5), (2.0, -1.0), (-2.0, -3.0),
                (0.0, 5.0), (5.0, 0.0), (7.5, -7.5), (1000.0, 0.001), (-4.0, 4.0),
                // opposite-sign add == subtract, with multi-bit cancellation
                (2.0, -1.5), (16.0, -15.0), (4.0, -2.5),
            };
            foreach (var (a, b) in cases) ArithCase(address, fad, "FAD", a, b);
        }

        [Test]
        public void FSB32_Cases()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort fsb = (ushort)Numeric.ParseIntValue("104001"); // FSB *1
            (double a, double b)[] cases =
            {
                (3.0, 1.0), (1.0, 3.0), (0.5, 0.25), (2.0, -1.0), (-2.0, -3.0),
                (0.0, 5.0), (5.0, 0.0), (7.5, 7.5), (100.0, 0.5), (-4.0, -4.0),
                // multi-bit cancellation (renormalize by >= 2 bits) - exercises the CoreSub32 exponent rule
                (2.0, 1.5), (2.0, 1.75), (8.0, 7.0), (16.0, 15.0), (4.0, 2.5), (2.0, 1.9375),
            };
            foreach (var (a, b) in cases) ArithCase(address, fsb, "FSB", a, b);
        }

        [Test]
        public void FMU32_Cases()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort fmu = (ushort)Numeric.ParseIntValue("110001"); // FMU *1
            (double a, double b)[] cases =
            {
                (2.0, 3.0), (0.5, 0.5), (100.0, 0.01), (2.0, -1.5), (-2.0, -3.0),
                (0.0, 5.0), (5.0, 0.0), (7.0, 8.0), (1.5, 1.5), (-4.0, 0.25),
            };
            foreach (var (a, b) in cases) ArithCase(address, fmu, "FMU", a, b);
        }

        [Test]
        public void FDV32_Cases()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort fdv = (ushort)Numeric.ParseIntValue("114001"); // FDV *1
            (double a, double b)[] cases =
            {
                (6.0, 2.0), (1.0, 4.0), (100.0, 5.0), (2.0, -1.0), (-9.0, -3.0),
                (0.0, 5.0), (7.0, 8.0), (1.0, 3.0), (-4.0, 0.25), (10.0, 4.0),
            };
            foreach (var (a, b) in cases) ArithCase(address, fdv, "FDV", a, b);
        }

        [Test]
        public void FDV32_DivideByZero()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort fdv = (ushort)Numeric.ParseIntValue("114001"); // FDV *1
            ArithCase(address, fdv, "FDV_by_zero", 5.0, 0.0);
        }
    }
}
#endif
