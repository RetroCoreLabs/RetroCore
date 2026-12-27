//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// A CALLG whose target starts with an ENTS, ticked THROUGH the call boundary in the default
    /// (Macro) frame-op mode. The single-instruction corpus stops on the CALLG boundary; the live
    /// swapper does not: on ND5000UC run659 (2026-09-08) `1000012057 callg b.40,$0` retired at the
    /// entry point and the next tick continued at the sequencer target INIT_1 @003720, the
    /// microcode's inline frame-op path, whose TYP,DR operand reads resolve the type from the
    /// CURRENT instruction - CALLG, IMAP type -1 - and threw
    /// "Data type 7 memory access not implemented yet" at @003721; the station stopped the CPU.
    /// After the CALLG boundary the engine must fetch the callee's first instruction normally, so
    /// the ENTS runs through the frame-op stand-in and execution goes on past it.
    /// </summary>
    [TestFixture]
    public class CallgThenEnterTests
    {
        private const int NoopEntry = 130;      // octal 000202 - the lone G,OOPS prologue microword
        private const uint Program = 0x5000;
        private const uint Target = 0x5800;
        private const uint FrameB = 0x7000;
        private const uint FrameSp = 0x7100;
        // CALLG's operand names a DESCRIPTOR WORD holding the entry point (the swapper's `callg b.40`
        // where b.40 holds 0x08000DA8; @000650 reads the entry from the operand into SC12). Until
        // 2026-09-09 this fixture passed the ENTRY ADDRESS itself as the operand, so the CALLG
        // "jumped" to P = the ENTS's own bytes (0xB8CF0000) and the control-flow assertions held
        // vacuously - no ENTS ever ran. Lesson: an assertion "P is past the callee" is satisfied by
        // any garbage P; assert the frame.
        private const uint Descriptor = 0x6000;

        private static byte[] Abs(uint address)
            => new[] { (byte)0xC4, (byte)(address >> 24), (byte)(address >> 16), (byte)(address >> 8), (byte)address };

        [Test]
        public void Callg_ToAnEntsTarget_TicksThroughTheEnterAndOn()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            cpu.State.Mpc = NoopEntry;
            MicroSrfConstants.Seed(cpu);

            // A caller frame the stand-in can build on: B -> frame, SP field at B+8.
            cpu.Regs.B = FrameB;
            mem.Write(FrameB + 8, 4, FrameSp);
            for (uint i = 0; i < 0x200; i += 4) mem.Write(FrameSp + i, 4, 0);

            // Program: callg $Descriptor,$0 ; NOOPs.   (0xB5 = CALLG, 0o265; arg count = short constant 0)
            mem.Write(Descriptor, 4, Target);   // the descriptor word: the callee's entry point
            byte[] a = Abs(Descriptor);
            byte[] code = { 0xB5, a[0], a[1], a[2], a[3], a[4], 0x00 };
            cpu.Regs.P = Program;
            for (uint i = 0; i < code.Length; i++) mem.Write(Program + i, 1, code[i]);
            for (uint i = 0; i < 16; i++) mem.Write(Program + (uint)code.Length + i, 1, 0x03);

            // Target: ents $34 ; NOOP x 16.   (0xB8 = ENTS, 0o270; 0xCF = 4-byte constant, 0o317)
            byte[] ents = { 0xB8, 0xCF, 0x00, 0x00, 0x00, 0x1C };
            for (uint i = 0; i < ents.Length; i++) mem.Write(Target + i, 1, ents[i]);
            for (uint i = 0; i < 16; i++) mem.Write(Target + (uint)ents.Length + i, 1, 0x03);

            cpu.StepOneMacroInstruction();   // prime: fetch the CALLG

            // Tick until P has passed the ENTS and at least one NOOP at the target, or the cap.
            int ticks = 0;
            Exception? fault = null;
            try
            {
                while (ticks < 6000 && !(cpu.Regs.P > Target + (uint)ents.Length + 1 && cpu.State.Mpc == NoopEntry))
                {
                    cpu.Tick();
                    ticks++;
                }
            }
            catch (Exception ex)
            {
                fault = ex;
            }

            Assert.That(fault, Is.Null,
                $"a microword threw while ticking through CALLG -> ENTS: {fault?.GetType().Name}: {fault?.Message} at Mpc=0o{Convert.ToString(cpu.State.Mpc, 8)} P=0x{cpu.Regs.P:X8}");
            Assert.That(ticks, Is.LessThan(6000),
                $"did not get past the callee's ENTS within 6000 microwords: P=0x{cpu.Regs.P:X8} Mpc=0o{Convert.ToString(cpu.State.Mpc, 8)} stopped={cpu.State.Stopped}");
            Assert.That(cpu.Regs.L, Is.EqualTo(Program + (uint)code.Length), "L = the return address after the CALLG");
            // CONTROL FLOW: the ENTS at the target was consumed as an ordinary instruction and
            // execution went on past it (P beyond the ENTS and its operand).
            Assert.That(cpu.Regs.P, Is.GreaterThan(Target + (uint)ents.Length), $"P must be past the callee's ENTS (P=0x{cpu.Regs.P:X8})");

            // THE FRAME (added 2026-09-09). "The frame layout is the sweep's business" was wrong: the
            // sweep's vectors end ON the CALLG boundary, so no vector ever saw the ENTS after a CALLG.
            // The CALLG transfer did not arm the ENTER (PendingCallReturn stayed 0), the ENTS stand-in
            // took its "no preceding CALL" arm and built NO frame, and the callee ran on the caller's
            // B. Live cost: the octobus swapper's fn-9 pass (`1000012057 callg b.40,$0` into
            // `1000006650 ents $114`) read the caller's b.30 as its own segment id and never linked
            // descriptors 11 and 12, so `run` failed with 2067B (ND5000UC rung 12, run682/683).
            // A CALLG must leave the callee with the same frame a direct CALL leaves (Ref. Manual
            // 13.10, functional CpuND500 Callg.cs + Ents.cs): B = the caller's SP field, PREVB = the
            // caller's B, RETA = the return address, SP = new B + stack demand.
            uint returnAddress = Program + (uint)code.Length;
            Assert.That(cpu.Regs.P, Is.LessThan(Target + 0x40), $"P must be inside the callee's code, not a value read from it (P=0x{cpu.Regs.P:X8})");
            Assert.That(cpu.Regs.B, Is.EqualTo(FrameSp), $"B must be the caller's SP field (the new frame) after CALLG -> ENTS, was 0x{cpu.Regs.B:X8}");
            Assert.That(mem.Read(FrameSp + 0, 4), Is.EqualTo(FrameB), "PREVB = the caller's B");
            Assert.That(mem.Read(FrameSp + 4, 4), Is.EqualTo(returnAddress), "RETA = the return address");
            Assert.That(mem.Read(FrameSp + 8, 4), Is.EqualTo(FrameSp + 0x1C), "SP = new B + the ENTS stack demand");
        }
    }
}
