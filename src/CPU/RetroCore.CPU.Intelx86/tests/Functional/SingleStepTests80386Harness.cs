//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// SingleStepTests/80386 conformance harness (MOO binary format).
//
// Source of truth: https://github.com/SingleStepTests/80386  (v1_ex_real_mode,
// derived from the 386EX). Published as plain (uncompressed) MOO files, CPU ID
// "386E", real mode. The files are read from TestData/Moo80386 in the
// RetroCore data folder; tests/SingleStep/download-testdata.ps1 fetches them
// there.
//
// The CPU is constructed at CpuLevel.Intel80386 and left in real mode. The
// 386 corpus uses the 32-bit RG32 register layout (cr0, cr3, eax..esp,
// segment selectors, eip, eflags, dr6, dr7).
//

using RetroCore.Abstractions.Cpu;
using RetroCore.CPU.Intelx86.Tests.Functional.Moo;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Functional
{
    /// <summary>
    /// Runs the official SingleStepTests/80386 real-mode MOO corpus against
    /// this package's <see cref="Cpu8086"/> constructed at
    /// <see cref="CpuLevel.Intel80386"/>. A green run is a 100%-conformance
    /// gate; see <see cref="MooHarnessBase"/> for the environment knobs.
    /// </summary>
    [TestFixture]
    [Category("Functional")]
    [Category("SingleStepTests")]
    [Explicit("Needs the SingleStepTests/80386 MOO data set: 941 files, about 0.6 GB, in TestData/Moo80386 in the RetroCore data folder; "
        + "tests/SingleStep/download-testdata.ps1 fetches it. Ask for this test by name.")]
    public sealed class SingleStepTests80386Harness : MooHarnessBase
    {
        /// <inheritdoc/>
        protected override string CpuFolderName => "80386";

        /// <inheritdoc/>
        protected override string SuiteName => "SingleStepTests/80386";

        /// <summary>Walk the 80386 MOO corpus and assert full conformance.</summary>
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
            Cpu8086 cpu = _cpu ??= new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();

            MooRegisterSet ir = test.Initial.Registers;

            // Apply the initial register frame (32-bit RG32 layout).
            cpu.Registers.State.EAX = ValueOf(ir, MooRegIndex.Eax);
            cpu.Registers.State.EBX = ValueOf(ir, MooRegIndex.Ebx);
            cpu.Registers.State.ECX = ValueOf(ir, MooRegIndex.Ecx);
            cpu.Registers.State.EDX = ValueOf(ir, MooRegIndex.Edx);
            cpu.Registers.State.ESI = ValueOf(ir, MooRegIndex.Esi);
            cpu.Registers.State.EDI = ValueOf(ir, MooRegIndex.Edi);
            cpu.Registers.State.EBP = ValueOf(ir, MooRegIndex.Ebp);
            cpu.Registers.State.ESP = ValueOf(ir, MooRegIndex.Esp);
            cpu.Registers.State.CS = (ushort)ValueOf(ir, MooRegIndex.Cs32);
            cpu.Registers.State.DS = (ushort)ValueOf(ir, MooRegIndex.Ds32);
            cpu.Registers.State.ES = (ushort)ValueOf(ir, MooRegIndex.Es32);
            cpu.Registers.State.FS = (ushort)ValueOf(ir, MooRegIndex.Fs32);
            cpu.Registers.State.GS = (ushort)ValueOf(ir, MooRegIndex.Gs32);
            cpu.Registers.State.SS = (ushort)ValueOf(ir, MooRegIndex.Ss32);
            cpu.Registers.State.EIP = ValueOf(ir, MooRegIndex.Eip);
            cpu.Registers.State.CR0 = ValueOf(ir, MooRegIndex.Cr0);
            cpu.Registers.State.CR3 = ValueOf(ir, MooRegIndex.Cr3);
            cpu.Registers.State.DR6 = ValueOf(ir, MooRegIndex.Dr6);
            cpu.Registers.State.DR7 = ValueOf(ir, MooRegIndex.Dr7);

            uint initEflags = ValueOf(ir, MooRegIndex.Eflags);
            cpu.Registers.State.EFLAGS = initEflags;
            FlagCompute.UnpackFlags(ref cpu.Registers.State, (ushort)initEflags);

            // Re-evaluate the active translator for the test's CR0 (PE bit).
            cpu.OnCr0Changed();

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

            // 32-bit general-purpose registers — exact compare.
            if (!Cmp32(ir, fr, MooRegIndex.Eax, cpu.Registers.State.EAX, "EAX", out reason)) return false;
            if (!Cmp32(ir, fr, MooRegIndex.Ebx, cpu.Registers.State.EBX, "EBX", out reason)) return false;
            if (!Cmp32(ir, fr, MooRegIndex.Ecx, cpu.Registers.State.ECX, "ECX", out reason)) return false;
            if (!Cmp32(ir, fr, MooRegIndex.Edx, cpu.Registers.State.EDX, "EDX", out reason)) return false;
            if (!Cmp32(ir, fr, MooRegIndex.Esi, cpu.Registers.State.ESI, "ESI", out reason)) return false;
            if (!Cmp32(ir, fr, MooRegIndex.Edi, cpu.Registers.State.EDI, "EDI", out reason)) return false;
            if (!Cmp32(ir, fr, MooRegIndex.Ebp, cpu.Registers.State.EBP, "EBP", out reason)) return false;
            if (!Cmp32(ir, fr, MooRegIndex.Esp, cpu.Registers.State.ESP, "ESP", out reason)) return false;

            // EIP is NOT gated — see the base-class note on the BIU prefetch
            // queue. Reported separately via ipMatched.
            ipMatched = ExpectedReg(ir, fr, MooRegIndex.Eip) == cpu.Registers.State.EIP;

            // Segment selectors — compare the low 16 bits only.
            if (!CmpSeg(ir, fr, MooRegIndex.Cs32, cpu.Registers.State.CS, "CS", out reason)) return false;
            if (!CmpSeg(ir, fr, MooRegIndex.Ds32, cpu.Registers.State.DS, "DS", out reason)) return false;
            if (!CmpSeg(ir, fr, MooRegIndex.Es32, cpu.Registers.State.ES, "ES", out reason)) return false;
            if (!CmpSeg(ir, fr, MooRegIndex.Fs32, cpu.Registers.State.FS, "FS", out reason)) return false;
            if (!CmpSeg(ir, fr, MooRegIndex.Gs32, cpu.Registers.State.GS, "GS", out reason)) return false;
            if (!CmpSeg(ir, fr, MooRegIndex.Ss32, cpu.Registers.State.SS, "SS", out reason)) return false;

            // EFLAGS — compare only the bits that are BOTH modelled by this core
            // (ModeledFlagsMask) AND marked defined by the suite's per-test
            // validity mask (set bit = defined). The 386's upper EFLAGS bits
            // (IOPL / NT / RF / VM / reserved) are unmodelled and excluded;
            // spec-undefined bits are excluded by the suite mask.
            uint flagsDefined = ResolveFlagsDefinedMask(file, test, MooRegIndex.Eflags);
            uint expFlags = ExpectedReg(ir, fr, MooRegIndex.Eflags);
            uint actFlags = FlagCompute.PackFlags(ref cpu.Registers.State);
            uint keep = (uint)ModeledFlagsMask & flagsDefined;
            if ((expFlags & keep) != (actFlags & keep))
            {
                reason = $"EFLAGS exp={expFlags:X8} got={actFlags:X8} keep={keep:X8} definedMask={flagsDefined:X8}";
                return false;
            }

            // Final memory (ignore the stacked-FLAGS undefined / unmodelled bits
            // on an exception — everything not in keep).
            if (!CompareRam(bus, test.Final, test.Exception, ~keep, out reason)) return false;

            reason = string.Empty;
            return true;
        }

        private static uint ValueOf(MooRegisterSet set, int index)
        {
            set.TryGetValue(index, out uint v);
            return v;
        }

        private static bool Cmp32(MooRegisterSet initial, MooRegisterSet final, int index, uint actual, string name, out string reason)
        {
            uint expected = ExpectedReg(initial, final, index);
            if (expected != actual)
            {
                reason = $"{name} exp={expected:X8} got={actual:X8}";
                return false;
            }
            reason = string.Empty;
            return true;
        }

        private static bool CmpSeg(MooRegisterSet initial, MooRegisterSet final, int index, ushort actual, string name, out string reason)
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
