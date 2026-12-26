//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic6502;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MOS6502.Tests.DapIntegration
{
    /// <summary>
    /// Validates that hardware-interrupt entries (NMI, BRK) appear on the
    /// call-stack tracker the same way explicit JSRs do. The 6502 has three
    /// vectors: NMI ($FFFA), RESET ($FFFC), IRQ/BRK ($FFFE). BRK is the
    /// software-interrupt path and sets the B flag in the pushed status byte
    /// so the RTI handler can tell it apart from a hardware IRQ.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6502DapInterruptTests
    {
        private const string Fixture = "MOS6502.DapIntegration";

        // NMI program — NMI is non-maskable (no I-flag dependency):
        //   $F000  EA              NOP
        //   $F001  EA              NOP
        //   $F002  EA              NOP
        //   $F003  4C 03 F0        JMP  $F003       ; idle after RTI returns
        //   $F040  A9 5A           LDA  #$5A        ; NMIH
        //   $F042  40              RTI
        //
        // NMI vector at $FFFA/$FFFB patched to $F040.
        private static byte[] NmiProgram()
        {
            byte[] p = new byte[0x43];
            p[0x00] = 0xEA;
            p[0x01] = 0xEA;
            p[0x02] = 0xEA;
            p[0x03] = 0x4C; p[0x04] = 0x03; p[0x05] = 0xF0;
            p[0x40] = 0xA9; p[0x41] = 0x5A;
            p[0x42] = 0x40;
            return p;
        }

        [Test]
        public void Nmi_PushesFrameOnTracker_RtiPopsIt()
        {
            DapTestReporter.BeginTest(Fixture, "Hardware NMI — appears on the call-stack tracker",
                "Loads a tiny program that runs NOPs, then fires an NMI (non-maskable, ignores the I " +
                "flag). The CPU pushes PC + status and vectors to $F040 (NMIH). The interrupt-service " +
                "path calls `CallStack.OnCall`, so the NMI entry appears as a frame in DAP `stackTrace`. " +
                "After RTI the frame is popped — depth back to 0.");

            Generic6502Machine machine = new Generic6502Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF040, "NMIH");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = NmiProgram();
            machine.MountProgram(prog);
            machine.Bus.WriteMemory(0xFFFA, 0x40);
            machine.Bus.WriteMemory(0xFFFB, 0xF0);

            DapTestReporter.RecordProgram(Fixture, prog,
                new Dictionary<uint, string>
                {
                    [0xF000] = "MAIN",
                    [0xF040] = "NMIH",
                });
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            machine.Cpu.ClearStopMode();

            // Step a couple of NOPs.
            machine.MOS6502.ExecuteOne();
            machine.MOS6502.ExecuteOne();
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "Before the NMI fires the tracker must be empty.");

            DapTestReporter.RecordStep(Fixture, machine,
                "Pre-NMI — CPU running NOPs (PC = $" + ((uint)machine.MOS6502.Registers.PC).ToString("X4") + ")");

            // Fire NMI.
            machine.Cpu.RaiseInterrupt(IrqType.NMI);

            // 6502 services interrupt at instruction boundary — handler PC
            // is latched but no handler instruction runs yet in this
            // ExecuteOne. Then we step the LDA.
            machine.MOS6502.ExecuteOne();
            Assert.That((uint)machine.MOS6502.Registers.PC, Is.EqualTo((uint)0xF040),
                "NMI serviced — PC at handler entry $F040.");
            Assert.That(tracker.Depth, Is.EqualTo(1),
                "Interrupt service must have pushed a tracker frame.");

            machine.MOS6502.ExecuteOne();
            Assert.That(machine.MOS6502.Registers.A, Is.EqualTo((byte)0x5A),
                "LDA in handler must have set A = $5A.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After NMI fired + handler's LDA ran — PC = $" + ((uint)machine.MOS6502.Registers.PC).ToString("X4")
                + ", A = $" + machine.MOS6502.Registers.A.ToString("X2") + ", tracker depth = " + tracker.Depth
                + ". The interrupt frame is now visible to the debugger.");

            DapTestReporter.RecordDapStackTrace(Fixture, client);

            // RTI back to main. Per the 2026-05-29 fix in
            // MOS6502Instructionset.Interrupts.cs::ServiceRTI, RTI now calls
            // _cpu.CallStack?.OnReturn, balancing the interrupt-entry push.
            machine.MOS6502.ExecuteOne();
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "RTI now notifies the tracker — depth drains to zero, matching the 8080/Z80/68K/6809 behaviour.");

            DapTestReporter.EndTest(Fixture,
                "NMI vectored to $F040 OK, tracker depth grew to 1 on entry OK, A=$5A inside NMIH OK, RTI drained tracker to 0 OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }

        // BRK program — BRK is the 6502 software-trap mechanism. BRK is at
        // $F000; the IRQ/BRK vector at $FFFE/$FFFF points at the BRK handler.
        //   $F000  00              BRK              ; software interrupt
        //   $F001  EA              NOP              ; padding byte (skipped by BRK's PC+2 push)
        //   $F002  4C 02 F0        JMP  $F002       ; idle after RTI returns
        //   $F040  A9 7B           LDA  #$7B        ; BRKH
        //   $F042  40              RTI
        //
        // BRK pushes PC+1 (past the padding byte) so RTI lands at $F002.
        private static byte[] BrkProgram()
        {
            byte[] p = new byte[0x43];
            p[0x00] = 0x00;
            p[0x01] = 0xEA;
            p[0x02] = 0x4C; p[0x03] = 0x02; p[0x04] = 0xF0;
            p[0x40] = 0xA9; p[0x41] = 0x7B;
            p[0x42] = 0x40;
            return p;
        }

        [Test]
        public void Brk_PushesFrameOnTracker_RtiReturnsPastPaddingByte()
        {
            DapTestReporter.BeginTest(Fixture, "BRK software interrupt — frame appears on tracker, RTI returns past padding",
                "BRK is the 6502's only software-trap instruction. It pushes PC+1 (past the BRK opcode's " +
                "reserved padding byte) and the status register with B=1 in the pushed copy. The " +
                "interrupt-service path calls `CallStack.OnCall`, so BRK appears as a frame. RTI pops " +
                "the frame and resumes execution at $F002 (BRK is at $F000, padding at $F001, return PC = $F002).");

            Generic6502Machine machine = new Generic6502Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF040, "BRKH");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = BrkProgram();
            machine.MountProgram(prog);
            // IRQ/BRK vector at $FFFE/$FFFF.
            machine.Bus.WriteMemory(0xFFFE, 0x40);
            machine.Bus.WriteMemory(0xFFFF, 0xF0);

            machine.Cpu.ClearStopMode();

            // Execute BRK.
            machine.MOS6502.ExecuteOne();
            Assert.That((uint)machine.MOS6502.Registers.PC, Is.EqualTo((uint)0xF040),
                "BRK serviced — PC at handler entry $F040.");
            Assert.That(tracker.Depth, Is.EqualTo(1),
                "BRK must have pushed a tracker frame.");

            // LDA #$7B.
            machine.MOS6502.ExecuteOne();
            Assert.That(machine.MOS6502.Registers.A, Is.EqualTo((byte)0x7B));

            // RTI — must land at $F002 (past the padding byte).
            // Per the 2026-05-29 fix, ServiceRTI now calls OnReturn —
            // the BRK frame drains cleanly.
            machine.MOS6502.ExecuteOne();
            Assert.That((uint)machine.MOS6502.Registers.PC, Is.EqualTo((uint)0xF002),
                "RTI must resume at $F002 — BRK pushes PC+1, so RTI lands past the padding byte.");
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "RTI now notifies the tracker — BRK frame drains cleanly.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After BRK + handler + RTI — PC = $" + ((uint)machine.MOS6502.Registers.PC).ToString("X4")
                + " (past padding byte), A = $" + machine.MOS6502.Registers.A.ToString("X2")
                + ", tracker depth = " + tracker.Depth);
            DapTestReporter.EndTest(Fixture,
                "BRK pushed frame OK, A=$7B (handler ran) OK, RTI landed at $F002 (past padding) OK, tracker drained to 0 OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
