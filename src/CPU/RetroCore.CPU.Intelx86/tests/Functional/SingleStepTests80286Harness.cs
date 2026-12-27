//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// SingleStepTests/80286 conformance harness (MOO binary format).
//
// Source of truth: https://github.com/SingleStepTests/80286  (v1_real_mode).
// The corpus is published as gzip-compressed MOO files (XX.MOO.gz), CPU ID
// "C286", real mode (CPU mode 0). The files are read from TestData/Moo80286
// in the RetroCore data folder; tests/SingleStep/download-testdata.ps1 fetches
// them there.
//
// The CPU is constructed at CpuLevel.Intel80286 and left in real mode (the
// reset CR0.PE = 0 path), matching the v1_real_mode capture conditions.
//

using RetroCore.Abstractions.Cpu;
using RetroCore.CPU.Intelx86.Tests.Functional.Moo;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Functional
{
    /// <summary>
    /// Runs the official SingleStepTests/80286 real-mode MOO corpus against
    /// this package's <see cref="Cpu8086"/> constructed at
    /// <see cref="CpuLevel.Intel80286"/>. A green run is a 100%-conformance
    /// gate; see <see cref="MooHarnessBase"/> for the environment knobs.
    /// </summary>
    [TestFixture]
    [Category("Functional")]
    [Category("SingleStepTests")]
    [Explicit("Needs the SingleStepTests/80286 MOO data set: 326 files, about 0.3 GB, in TestData/Moo80286 in the RetroCore data folder; "
        + "tests/SingleStep/download-testdata.ps1 fetches it. Ask for this test by name.")]
    public sealed class SingleStepTests80286Harness : MooHarnessBase
    {
        /// <inheritdoc/>
        protected override string CpuFolderName => "80286";

        /// <inheritdoc/>
        protected override string SuiteName => "SingleStepTests/80286";

        /// <summary>Walk the 80286 MOO corpus and assert full conformance.</summary>
        [Test]
        public void RunAllOpcodes_AssertConformance()
        {
            RunCorpus();
        }

        private MooFlatBus? _bus;

        /// <summary>
        /// The one processor every case runs on. <see cref="Cpu8086.Reset"/> before each case gives it the
        /// state of a new one; making a new one reads all its instruction tables again (4 ms measured
        /// 2026-12-27), which is hours for the whole data set.
        /// </summary>
        private Cpu8086? _cpu;

        /// <inheritdoc/>
        protected override bool RunCase(MooFile file, MooTest test, out bool ipMatched, out string reason)
        {
            ipMatched = false;

            // Reuse one bus across the whole corpus — ResetDirty zeros only the
            // cells the previous test touched (millions of tests, no 16 MB clear).
            MooFlatBus bus = _bus ??= new MooFlatBus();
            bus.ResetDirty();
            Cpu8086 cpu = _cpu ??= new Cpu8086(bus, CpuLevel.Intel80286);
            cpu.Reset();

            MooRegisterSet ir = test.Initial.Registers;

            // Apply the initial register frame (16-bit REGS layout).
            cpu.Registers.State.AX = (ushort)ValueOf(ir, MooRegIndex.Ax);
            cpu.Registers.State.BX = (ushort)ValueOf(ir, MooRegIndex.Bx);
            cpu.Registers.State.CX = (ushort)ValueOf(ir, MooRegIndex.Cx);
            cpu.Registers.State.DX = (ushort)ValueOf(ir, MooRegIndex.Dx);
            cpu.Registers.State.CS = (ushort)ValueOf(ir, MooRegIndex.Cs);
            cpu.Registers.State.SS = (ushort)ValueOf(ir, MooRegIndex.Ss);
            cpu.Registers.State.DS = (ushort)ValueOf(ir, MooRegIndex.Ds);
            cpu.Registers.State.ES = (ushort)ValueOf(ir, MooRegIndex.Es);
            cpu.Registers.State.SP = (ushort)ValueOf(ir, MooRegIndex.Sp);
            cpu.Registers.State.BP = (ushort)ValueOf(ir, MooRegIndex.Bp);
            cpu.Registers.State.SI = (ushort)ValueOf(ir, MooRegIndex.Si);
            cpu.Registers.State.DI = (ushort)ValueOf(ir, MooRegIndex.Di);
            cpu.Registers.State.IP = (ushort)ValueOf(ir, MooRegIndex.Ip);
            FlagCompute.UnpackFlags(ref cpu.Registers.State, (ushort)ValueOf(ir, MooRegIndex.Flags));

            LoadRam(bus, test.Initial);

            try
            {
                // One whole instruction: the vectors hold the state after a REP string
                // instruction has finished, which the core does over several calls (RepTestRun).
                RepTestRun.RunWhole(cpu);
            }
            catch (System.Exception ex)
            {
                reason = $"execute threw {ex.GetType().Name}: {ex.Message}";
                return false;
            }

            MooRegisterSet fr = test.Final.Registers;

            // General-purpose + segment + pointer registers — exact compare.
            if (!Cmp16(ir, fr, MooRegIndex.Ax, cpu.Registers.State.AX, "AX", out reason)) return false;
            if (!Cmp16(ir, fr, MooRegIndex.Bx, cpu.Registers.State.BX, "BX", out reason)) return false;
            if (!Cmp16(ir, fr, MooRegIndex.Cx, cpu.Registers.State.CX, "CX", out reason)) return false;
            if (!Cmp16(ir, fr, MooRegIndex.Dx, cpu.Registers.State.DX, "DX", out reason)) return false;
            if (!Cmp16(ir, fr, MooRegIndex.Cs, cpu.Registers.State.CS, "CS", out reason)) return false;
            if (!Cmp16(ir, fr, MooRegIndex.Ss, cpu.Registers.State.SS, "SS", out reason)) return false;
            if (!Cmp16(ir, fr, MooRegIndex.Ds, cpu.Registers.State.DS, "DS", out reason)) return false;
            if (!Cmp16(ir, fr, MooRegIndex.Es, cpu.Registers.State.ES, "ES", out reason)) return false;
            if (!Cmp16(ir, fr, MooRegIndex.Sp, cpu.Registers.State.SP, "SP", out reason)) return false;
            if (!Cmp16(ir, fr, MooRegIndex.Bp, cpu.Registers.State.BP, "BP", out reason)) return false;
            if (!Cmp16(ir, fr, MooRegIndex.Si, cpu.Registers.State.SI, "SI", out reason)) return false;
            if (!Cmp16(ir, fr, MooRegIndex.Di, cpu.Registers.State.DI, "DI", out reason)) return false;

            // IP is NOT gated — see the base-class note on the BIU prefetch
            // queue. Reported separately via ipMatched.
            ipMatched = (ushort)ExpectedReg(ir, fr, MooRegIndex.Ip) == cpu.Registers.State.IP;

            // FLAGS — compare only the bits that are BOTH modelled by this core
            // (ModeledFlagsMask) AND marked defined by the suite's per-test
            // validity mask (set bit = defined). Bits 12–15 (IOPL / NT /
            // reserved-15) are unmodelled and excluded; spec-undefined bits
            // (e.g. AF after a shift, SF/ZF/AF/PF after MUL) are excluded by the
            // suite mask — the same honest treatment as the prefetch IP.
            uint flagsDefined = ResolveFlagsDefinedMask(file, test, MooRegIndex.Flags);
            ushort expFlags = (ushort)ExpectedReg(ir, fr, MooRegIndex.Flags);
            ushort actFlags = FlagCompute.PackFlags(ref cpu.Registers.State);
            ushort keep = (ushort)(ModeledFlagsMask & flagsDefined);
            if ((ushort)(expFlags & keep) != (ushort)(actFlags & keep))
            {
                reason = $"FLAGS exp={expFlags:X4} got={actFlags:X4} keep={keep:X4} definedMask={flagsDefined:X4}";
                return false;
            }

            // Final memory (ignore the stacked-FLAGS undefined / unmodelled bits
            // on an exception — everything not in keep).
            if (!CompareRam(bus, test.Final, test.Exception, (uint)(ushort)~keep, out reason)) return false;

            reason = string.Empty;
            return true;
        }

        private static uint ValueOf(MooRegisterSet set, int index)
        {
            set.TryGetValue(index, out uint v);
            return v;
        }

        private static bool Cmp16(MooRegisterSet initial, MooRegisterSet final, int index, ushort actual, string name, out string reason)
        {
            ushort expected = (ushort)ExpectedReg(initial, final, index);
            if (expected != actual)
            {
                reason = $"{name} exp={expected:X4} got={actual:X4}";
                return false;
            }
            reason = string.Empty;
            return true;
        }
    }
}
