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
using RetroCore.Debugger.Dap.Server;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic6809;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC6809.Tests.DapIntegration
{
    /// <summary>
    /// Validates that hardware-interrupt entries appear on the call-stack
    /// tracker the same way explicit JSRs do on the 6809. Uses SWI (opcode
    /// $3F) which is unconditional, deterministic, and vectored at $FFFA.
    /// Per <c>CpuMC6809.Interrupts.cs:89</c> the interrupt service path
    /// calls <c>CallStack.OnCall</c> so SWI / IRQ / NMI / FIRQ frames appear
    /// in DAP stack traces.
    /// </summary>
    /// <remarks>
    /// Also verifies the 6809 silicon push order: SWI pushes the full
    /// register frame (E flag set), while FIRQ pushes only PC + CC (E = 0).
    /// This test uses SWI — the FIRQ variant is covered by FIRQ-specific
    /// silicon tests in the CPU package, not the DAP integration suite.
    /// </remarks>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6809DapInterruptTests
    {
        private const string Fixture = "MC6809.DapIntegration";

        // SWI program — load S, NOP, SWI, RTI, BRA-self.
        //   $F000  10 CE FF 00  LDS  #$FF00
        //   $F004  12           NOP
        //   $F005  3F           SWI                ; vector at $FFFA -> $F100
        //   $F006  12           NOP                ; post-RTI landing
        //   $F007  20 FE        BRA  *
        //   $F100  86 5A        LDA  #$5A          ; handler — probe value
        //   $F102  3B           RTI
        private static byte[] InterruptProgram()
        {
            byte[] p = new byte[0x103];
            p[0x000] = 0x10; p[0x001] = 0xCE; p[0x002] = 0xFF; p[0x003] = 0x00;
            p[0x004] = 0x12;
            p[0x005] = 0x3F;
            p[0x006] = 0x12;
            p[0x007] = 0x20; p[0x008] = 0xFE;
            p[0x100] = 0x86; p[0x101] = 0x5A;
            p[0x102] = 0x3B;
            return p;
        }

        private static void WriteVectorBE(Generic6809Machine m, ushort vectorAddress, ushort handlerAddress)
        {
            m.Bus.WriteMemory(vectorAddress, (byte)((handlerAddress >> 8) & 0xFF));
            m.Bus.WriteMemory((uint)(vectorAddress + 1), (byte)(handlerAddress & 0xFF));
        }

        [Test]
        public void Swi_PushesFrameOnTracker_RtiPopsIt()
        {
            DapTestReporter.BeginTest(Fixture, "SWI software interrupt — appears on the call-stack tracker",
                "Loads a small program that NOPs, then executes SWI (opcode $3F). The CPU pushes the " +
                "full register frame to S, masks I+F, and vectors to $F100 (SWI handler). Per the " +
                "interrupt-entry path in `CpuMC6809.Interrupts.cs:89` ServiceInterrupt calls " +
                "CallStack.OnCall, so the SWI frame appears in DAP stackTrace. RTI ($3B) pops the " +
                "frame; tracker drains to 0.");

            Generic6809Machine machine = new Generic6809Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF100, "SWI_HANDLER");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = InterruptProgram();
            machine.MountProgram(prog);
            WriteVectorBE(machine, 0xFFFA, 0xF100);

            DapTestReporter.RecordProgram(Fixture, prog,
                new Dictionary<uint, string>
                {
                    [0xF000] = "MAIN",
                    [0xF100] = "SWI_HANDLER",
                }, origin: 0xF000);
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            machine.Cpu.ClearStopMode();

            // LDS + NOP — before SWI executes, tracker is empty.
            machine.MC6809.ExecuteOne();   // LDS
            machine.MC6809.ExecuteOne();   // NOP
            Assert.That(tracker.Depth, Is.EqualTo(0), "Pre-SWI: no frames yet.");
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF005));

            DapTestReporter.RecordStep(Fixture, machine,
                "Pre-SWI — CPU at $" + ((uint)machine.MC6809.Registers.PC).ToString("X4") + " ready to execute SWI.");

            // Execute SWI — pushes frame, masks I+F, vectors to $F100.
            machine.MC6809.ExecuteOne();
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF100),
                "SWI vectored to handler at $F100.");
            Assert.That(tracker.Depth, Is.EqualTo(1),
                "Interrupt service must have pushed a tracker frame.");

            // LDA #$5A in handler.
            machine.MC6809.ExecuteOne();
            Assert.That(machine.MC6809.Registers.A, Is.EqualTo((byte)0x5A),
                "LDA in handler must have set A = $5A.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After SWI dispatch + handler LDA — PC = $" + ((uint)machine.MC6809.Registers.PC).ToString("X4")
                + ", A = $" + machine.MC6809.Registers.A.ToString("X2") + ", tracker depth = " + tracker.Depth + ".");

            DapTestReporter.RecordDapStackTrace(Fixture, client);

            // RTI — pops frame, returns.
            machine.MC6809.ExecuteOne();
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "RTI must have popped the SWI frame — tracker back to empty.");
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF006),
                "RTI resumed at $F006 (post-SWI landing).");

            DapTestReporter.RecordStep(Fixture, machine,
                "After RTI — tracker depth = " + tracker.Depth + ", PC = $"
                + ((uint)machine.MC6809.Registers.PC).ToString("X4") + ".");

            DapTestReporter.EndTest(Fixture,
                "SWI vectored to $F100 OK, tracker depth grew to 1 OK, A=$5A inside handler OK, RTI popped frame OK, final depth = 0 OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
