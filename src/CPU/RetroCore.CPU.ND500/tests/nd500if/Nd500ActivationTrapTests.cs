//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd500ActivationTrapTests.cs
// PURPOSE: A trap that is already pending and enabled when the ND-100 makes a
//          process active is taken BEFORE that process's next instruction.
//
//   ND-500 Reference Manual ND-05.009.4, status register, PRT: "If the PRT trap
//   is enabled, the trapped process will immediately be interrupted and its trap
//   handler invoked. If the process is not in the active state, as soon as it
//   becomes active the trap will occur."
//
//   ND-500 Loader Monitor ND-60.136.04A, MON 505B GERRCOD: "When the swapper
//   process detects a fatal error (e.g., outside segment), it will cause a
//   Programmed Trap (PRT) in the user process."
//
//   Two ways a process becomes active are driven here, both through the real
//   servicer and Nd500CpuProcessBridge:
//     - 23B 3START: the status comes out of the process's context block
//     - 25B 3TRACO on the loaded, parked process: resume in place
//   plus the control: nothing pending, so the instruction at P runs normally,
//   and a pending PRT whose handler page is not in memory (nd-lang BUGS.md P13):
//   an ordinary page fault on the handler, the trap kept for the restart.
// ============================================================================

using System.Collections.Generic;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    [TestFixture]
    [Category("ND500")]
    [Category("ND500IF")]
    [Category("Trap")]
    public class Nd500ActivationTrapTests
    {
        private sealed class FakeHost : IServicerHost
        {
            /// <summary>
            /// Where SINTRAN's patched control store says the register blocks start; 0 = not loaded.
            /// </summary>
            public uint RegisterBlockStart = 0x800;

            public bool TryGetContextBlockAreaBase(out uint byteBase)
            {
                byteBase = RegisterBlockStart;
                return byteBase != 0;
            }

            public readonly Dictionary<uint, ushort> Memory = new Dictionary<uint, ushort>();

            public ushort ReadNd100Word(uint byteAddress)
                => Memory.TryGetValue(byteAddress, out ushort v) ? v : (ushort)0;

            public void WriteNd100Word(uint byteAddress, ushort value)
                => Memory[byteAddress] = value;

            public uint Nd500AddressBase => 0;
            public uint MailboxHeaderBase => 0;
            public uint CpuExtensionBlockBase => 0;

            public bool TryTakeSemaphore(uint byteAddress) => true;
            public void ReleaseSemaphore(uint byteAddress) { }

            public void AnswerWritten(uint messageByteAddress) { }
            public void ServicerLog(string message) { }
        }

        private const uint MPM_BASE = 0x00420000;
        private const uint MPM_SIZE = 0x10000;
        private const uint MSG23 = 0x2200; // 3START activation
        private const uint MSG25 = 0x2600; // 3TRACO trap-continue

        /// <summary>Context block of X5CPU 0: 0o4000 + 0o400 * (X5CPU + 1), in ND-500 bytes.</summary>
        private const uint CTX = 0x900;

        /// <summary>Programmed Trap is status bit 29 and trap number 29 (ND-05.009.4).</summary>
        private const int PRT_NUMBER = 29;
        private const uint PRT_BIT = 1u << PRT_NUMBER;

        // All three live above the 64 KB shared window, in the CPU's own memory.
        private const uint INSTR = 0x00020000;   // the instruction the process is about to run
        private const uint THA = 0x00030000;     // 64-entry handler start address vector
        private const uint HANDLER = 0x00040000; // the PRT handler; must begin with ENTT
        private const uint FRAME = THA + 256;    // where ENTT builds the trap frame

        /// <summary>
        /// <c>BY ADD2 I1,I2</c>, 4 bytes - the bytes of conformance-corpus row
        /// <c>add2_BY_documented_maxplus1</c>, also used by TestND500_IgnorableTrapDelivery.
        /// With I1 = 1 and I2 = 2 it does not overflow and leaves I1 = 3 (measured by the control
        /// test below), which is how these tests can tell whether it ran.
        /// </summary>
        private static readonly byte[] Add2 = { 0xFC, 0x17, 0xD0, 0xD1 };

        /// <summary>ENTT #0x40, #0x100 - 11 bytes, same encoding as TestND500_ChainTrapTiming.</summary>
        private static readonly byte[] Entt =
        {
            0xBC,                              // ENTT
            0xCF, 0x00, 0x00, 0x00, 0x40,      // operand 1: local data size = 0x40
            0xCF, 0x00, 0x00, 0x01, 0x00       // operand 2: total stack demand = 0x100
        };

        private FakeHost hostMem;
        private Nd500MicrocodeServicer servicer;
        private CpuND500 cpu;
        private RAM mpm;

        [SetUp]
        public void Setup()
        {
            hostMem = new FakeHost();
            servicer = new Nd500MicrocodeServicer(hostMem, Nd500Generation.ND5000);
            cpu = new CpuND500(new Registers(), TestMemory.Create(1024 * 1024));
            cpu.Generation = servicer.Generation;   // as the card does; the ND-500 has OTE1 in the block
            mpm = new RAM(MPM_BASE, MPM_SIZE, "activation-trap-mpm");
            cpu.SetMpmMemory(mpm, MPM_SIZE);
            _ = new Nd500CpuProcessBridge(cpu, servicer);

            // Translation is still off on a freshly built CPU, so these land at the physical
            // addresses named above.
            WriteBytes(INSTR, Add2);
            WriteBytes(HANDLER, Entt);
            cpu.WriteVirtualMemory32(THA + (uint)(PRT_NUMBER * 4), HANDLER);
        }

        private void WriteBytes(uint address, byte[] bytes)
        {
            for (uint i = 0; i < bytes.Length; i++)
                cpu.WriteVirtualMemory(address + i, bytes[i]);
        }

        /// <summary>Write a 32-bit big-endian value into the MPM at an ND-500 physical byte address.</summary>
        private void WriteCtx32(uint nd500Byte, uint value)
        {
            mpm.Write(MPM_BASE + nd500Byte + 0, (byte)(value >> 24));
            mpm.Write(MPM_BASE + nd500Byte + 1, (byte)(value >> 16));
            mpm.Write(MPM_BASE + nd500Byte + 2, (byte)(value >> 8));
            mpm.Write(MPM_BASE + nd500Byte + 3, (byte)value);
        }

        private void BuildMessage(uint msgBase, N5MicroFunction micfu)
        {
            hostMem.WriteNd100Word(msgBase + 0, 0xFFFF); // LINK = -1
            hostMem.WriteNd100Word(msgBase + 2, 0xFFFF);
            hostMem.WriteNd100Word(msgBase + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
            hostMem.WriteNd100Word(msgBase + (uint)(N5MessageOffsets.X5CPU * 2), 0);
            hostMem.WriteNd100Word(msgBase + (uint)(N5MessageOffsets.MICFU * 2), (ushort)micfu);
        }

        /// <summary>
        /// 23B 3START of X5CPU 0 from its context block: P = INSTR, I1 = 1, I2 = 2, the given
        /// status word, THA = the vector above. OTE1 enables PRT.
        /// </summary>
        /// <remarks>
        /// OTE1 is set in the live register because the context block has no trap-enable slot
        /// (CpuND500.StartProcessFromContextBlock reads 0x00-0x60 and leaves OTE alone).
        /// <para>
        /// DisableMMU after the start is a shortcut of this fixture, not of the machine: the
        /// context-block load switches translation on, and these tests supply no segment or page
        /// tables. With translation off the addresses above are physical. Everything the tests
        /// assert happens after this point and goes through the unchanged instruction step.
        /// </para>
        /// </remarks>
        private void StartFromContextBlock(uint st1InBlock)
        {
            WriteCtx32(CTX + 0x00, INSTR);       // P
            WriteCtx32(CTX + 0x10, 1);           // I1
            WriteCtx32(CTX + 0x14, 2);           // I2
            WriteCtx32(CTX + 0x40, st1InBlock);  // ST1
            WriteCtx32(CTX + 0x58, THA);         // THA
            cpu.regs.OTE1 = PRT_BIT;
            cpu.regs.OTE2 = 0;

            BuildMessage(MSG23, N5MicroFunction.StartProcess);
            servicer.ProcessChain(MSG23);

            Assert.That(servicer.ActiveProcessMessageAddress, Is.EqualTo(MSG23), "precondition: start taken");
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE), "precondition: armed");
            Assert.That(cpu.regs.PC, Is.EqualTo(INSTR), "precondition: P from the block");
            Assert.That(cpu.regs.ST1 & PRT_BIT, Is.EqualTo(st1InBlock & PRT_BIT),
                "precondition: status bit 29 as the block gave it");
            Assert.That(cpu.regs.OTE1, Is.EqualTo(PRT_BIT), "precondition: PRT still enabled after the start");

            cpu.DisableMMU();
        }

        /// <summary>
        /// What must be true after ONE instruction step when the pending trap was taken first.
        /// </summary>
        private void AssertHandlerEnteredBeforeTheInstruction(int steps)
        {
            var pcb = cpu.GetPCB((byte)cpu.regs.CAD);

            TestContext.Out.WriteLine(
                $"  after {steps} step(s): P=0x{cpu.regs.PC:X8} I1={cpu.regs.I1} I2={cpu.regs.I2} "
                + $"ST1=0x{cpu.regs.ST1:X8} B=0x{cpu.regs.B:X8} insideHandler={pcb.InsideTrapHandler} "
                + $"pcb.TrappingPC=0x{pcb.TrappingPC:X8} pcb.ResumePC=0x{pcb.ResumePC:X8} "
                + $"frame.arg1=0x{cpu.ReadVirtualMemory32(FRAME + 20):X8} "
                + $"frame.arg2=0x{cpu.ReadVirtualMemory32(FRAME + 24):X8}");

            Assert.Multiple(() =>
            {
                Assert.That(steps, Is.EqualTo(1), "one instruction step ran");
                Assert.That(cpu.regs.I1, Is.EqualTo(1u),
                    "I1 unchanged - the ADD2 at P must NOT have run before the handler was entered");
                Assert.That(cpu.regs.I2, Is.EqualTo(2u),
                    "I2 unchanged - the ADD2 at P must NOT have run before the handler was entered");
                Assert.That(cpu.regs.PC, Is.EqualTo(HANDLER + (uint)Entt.Length),
                    "the one step that ran was the handler's ENTT");
                Assert.That(pcb.InsideTrapHandler, Is.True, "inside the PRT handler");
                Assert.That(pcb.PendingTrapNumber, Is.EqualTo(PRT_NUMBER), "the trap taken is PRT");
                Assert.That(cpu.regs.B, Is.EqualTo(FRAME), "ENTT built the frame at THA + 256");
                Assert.That(cpu.ReadVirtualMemory32(FRAME + 20), Is.EqualTo(INSTR),
                    "frame arg1, trapping P = the instruction that was about to run");
                Assert.That(cpu.ReadVirtualMemory32(FRAME + 24), Is.EqualTo(INSTR),
                    "frame arg2, the P that RETT returns to = the instruction that was about to run");
                Assert.That(cpu.ReadVirtualMemory32(FRAME + 40), Is.EqualTo(1u),
                    "frame arg6, saved I1 = the value before the instruction");
                Assert.That(cpu.ReadVirtualMemory32(FRAME + 44), Is.EqualTo(2u),
                    "frame arg7, saved I2 = the value before the instruction");
                Assert.That(cpu.regs.ST1 & PRT_BIT, Is.Zero,
                    "the status bit that caused the trap is cleared on handler entry (ND-05.009.4 6.4)");
            });
        }

        [Test]
        public void Start_FromContextBlockWithPrtPendingAndEnabled_EntersTheHandlerBeforeTheFirstInstruction()
        {
            // SINTRAN put status bit 29 in the context block's status word; the process has PRT
            // enabled. 3START loads the block and makes the process active.
            StartFromContextBlock(st1InBlock: PRT_BIT);

            int steps = cpu.RunUntilStop(1);

            AssertHandlerEnteredBeforeTheInstruction(steps);
        }

        [Test]
        public void TrapContinue_InPlaceWithPrtPendingAndEnabled_EntersTheHandlerBeforeTheNextInstruction()
        {
            // Nothing pending at the start.
            StartFromContextBlock(st1InBlock: 0);

            // The process parks on a page fault before it has run anything, the way the measured
            // LINKER-B01 read does.
            cpu.RaiseTrap(CpuND500.TrapCondition.PGF, trapAddress: INSTR, dataAddress: 0x00345678);
            Assert.That(cpu.StopMode & StopMode.WAIT, Is.EqualTo(StopMode.WAIT), "precondition: parked");
            Assert.That(cpu.regs.PC, Is.EqualTo(INSTR), "precondition: parked on the instruction at P");
            Assert.That(cpu.regs.I1, Is.EqualTo(1u), "precondition: nothing has run");

            // THE SEAM: status bit 29 is put straight into the live status register while the
            // process is parked. A 3TRACO naming the loaded process does not reload the context
            // block, so on this path the live register IS the status the process resumes with.
            cpu.regs.ST1 |= PRT_BIT;

            BuildMessage(MSG25, N5MicroFunction.TrapContinue);
            servicer.ProcessChain(MSG25);
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE), "precondition: resumed");
            Assert.That(cpu.regs.PC, Is.EqualTo(INSTR), "precondition: resumed in place");

            int steps = cpu.RunUntilStop(1);

            AssertHandlerEnteredBeforeTheInstruction(steps);
        }

        /// <summary>Program segment 1, where the absent handler lives.</summary>
        private const uint HANDLER_ABSENT = 0x08000040;

        /// <summary>Physical segment named by segment 1's capability; its PST entry is zero.</summary>
        private const ushort PSN_ABSENT = 5;

        /// <summary>A PST that holds nothing: every entry is zero, so a walk through it faults.</summary>
        private const uint EMPTY_PST = 0x00050000;

        [Test]
        public void Start_PrtPendingWithTheHandlerPageNotInMemory_ReportsThatPageAndKeepsTheTrap()
        {
            // nd-lang BUGS.md P13 (nd500x 96850d2). ND-05.009.4 p.75: a page fault "is also
            // caused if a memory management table lookup gives zero as result"; p.68: the status
            // bit is cleared only "before the trap handler is entered"; p.51: OTE is cleared "at
            // the ENTT instruction"; p.76 (PRT): "as soon as it becomes active the trap will
            // occur". So a handler whose page is absent is an ordinary instruction-fetch page
            // fault, charged to the P the process restarts at, and PRT stays for the restart.
            StartFromContextBlock(st1InBlock: PRT_BIT);

            cpu.WriteVirtualMemory32(THA + (uint)(PRT_NUMBER * 4), HANDLER_ABSENT);
            cpu.PSTP = EMPTY_PST;
            cpu.SetProgramCapability(cpu.regs.CED, 1, PSN_ABSENT);
            cpu.EnableProgramMMU();

            int steps = cpu.RunUntilStop(1);

            var pcb = cpu.GetPCB((byte)cpu.regs.CAD);
            TestContext.Out.WriteLine(
                $"  after {steps} step(s): P=0x{cpu.regs.PC:X8} I1={cpu.regs.I1} ST1=0x{cpu.regs.ST1:X8} "
                + $"OTE1=0x{cpu.regs.OTE1:X8} stop={cpu.StopMode} insideHandler={pcb.InsideTrapHandler}");
            TestContext.Out.WriteLine($"  last page fault: {cpu.LastPageFault ?? "(none)"}");

            Assert.Multiple(() =>
            {
                Assert.That(cpu.StopMode & StopMode.WAIT, Is.EqualTo(StopMode.WAIT),
                    "parked on the page fault, for SINTRAN to bring the page in");
                Assert.That(cpu.LastPageFault, Does.Contain($"0x{HANDLER_ABSENT:X8}"),
                    "the page fault names the handler address");
                Assert.That(cpu.LastPageFault, Does.Contain($"P1=0x{INSTR:X8}"),
                    "the page fault is charged to the P the process restarts at");
                Assert.That(cpu.regs.ST1 & PRT_BIT, Is.EqualTo(PRT_BIT),
                    "PRT is still set, so the trap is taken again after the page-in");
                Assert.That(cpu.regs.OTE1, Is.EqualTo(PRT_BIT), "OTE is not cleared: no ENTT ran");
                Assert.That(pcb.InsideTrapHandler, Is.False, "the handler was not entered");
                Assert.That(cpu.regs.PC, Is.EqualTo(INSTR), "P is still the instruction about to run");
                Assert.That(cpu.regs.I1, Is.EqualTo(1u), "the ADD2 at P did not run");
            });
        }

        [Test]
        public void Start_WithNothingPending_RunsTheFirstInstruction()
        {
            // CONTROL. PRT is enabled and a handler is installed, exactly as above; only the
            // pending bit is missing. The instruction at P must run and no handler is entered.
            StartFromContextBlock(st1InBlock: 0);

            int steps = cpu.RunUntilStop(1);

            var pcb = cpu.GetPCB((byte)cpu.regs.CAD);
            TestContext.Out.WriteLine(
                $"  after {steps} step(s): P=0x{cpu.regs.PC:X8} I1={cpu.regs.I1} I2={cpu.regs.I2} "
                + $"insideHandler={pcb.InsideTrapHandler}");

            Assert.Multiple(() =>
            {
                Assert.That(steps, Is.EqualTo(1), "one instruction step ran");
                Assert.That(cpu.regs.PC, Is.EqualTo(INSTR + (uint)Add2.Length),
                    "P advanced past the ADD2 - the instruction ran");
                Assert.That(cpu.regs.I1, Is.EqualTo(3u), "the ADD2 stored 1 + 2 = 3 in I1");
                Assert.That(cpu.regs.I2, Is.EqualTo(2u), "I2 is the other operand and keeps its value");
                Assert.That(pcb.InsideTrapHandler, Is.False, "no handler was entered");
                Assert.That(cpu.regs.OTE1, Is.EqualTo(PRT_BIT), "the trap enable was not touched");
            });
        }
    }
}
