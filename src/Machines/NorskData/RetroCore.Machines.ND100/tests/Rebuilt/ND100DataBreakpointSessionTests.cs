//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Goes with DataBreakpointFormsCheck.cs: a test project takes in both with a Compile line in its project file.
using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.CPU.Base;
using RetroCore.CPU.ND100;
using RetroCore.Debugger.Abstractions;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Machines.ND100;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The debugger stops the ND-100 at a data breakpoint on a virtual and on a physical address, set before the start
    /// and set while the program goes round. The addresses are those of 16-bit words, and memory management is off, so
    /// the two are the same number.
    /// </summary>
    [TestFixture]
    public class ND100DataBreakpointSessionTests
    {
        private const ushort Program = 0x0200;
        private const ushort Data = Program + 0x10;
        private const ushort Words = Program + 0x20;
        // Many times round the program.
        private const int Enough = 2_000;

        // SBYT and LBYT: the byte at T, number X ; STA and LDA Data ; STD and LDD Words ; JMP to the start.
        private static readonly ushort[] Code =
        {
            0xC580, 0xC480,
            0x0800 | (Data - Program - 2), 0x4800 | (Data - Program - 3),
            0x2000 | (Words - Program - 4), 0x2800 | (Words - Program - 5),
            0xA800 | (0x100 - 6),
        };

        /// <summary>
        /// Every stop is behind an instruction that did it, and it is told once.
        /// </summary>
        /// <param name="address">
        /// The word: the one SBYT, LBYT, STA and LDA use, or one of the two of STD and LDD.
        /// </param>
        /// <param name="isPhysical">
        /// True for the physical form.
        /// </param>
        /// <param name="isWrite">
        /// True for a breakpoint on writes.
        /// </param>
        /// <param name="isRunning">
        /// True to set it from another thread while the program runs.
        /// </param>
        [Test]
        public void ADataBreakpoint_StopsTheMachine([Values(Data, Words, Words + 1)] int address, [Values] bool isPhysical, [Values] bool isWrite, [Values] bool isRunning)
        {
            ND100Machine machine = new ND100Machine(MachineEnvironment.Test);
            CpuND100 cpu = (CpuND100)machine.cpu;
            Registers registers = (Registers)cpu.CpuRegisters;
            for (int i = 0; i < Code.Length; i++) cpu.WriteVirtualMemory((uint)(Program + i), Code[i], CpuND100.PageTable.StandardPageTable);
            registers.currentRegisters.P = Program;
            registers.currentRegisters.T = Data;
            registers.currentRegisters.X = 1;
            registers.runState = Registers.STATE.RUN;
            using DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            using InProcessTransport transport = new InProcessTransport(session);
            using DapClient client = new DapClient(transport);
            transport.Open();
            List<string> stops = new List<string>();
            client.Stopped += body =>
            {
                if (body.Reason == DapStopReason.DataBreakpoint) stops.Add(body.Description ?? string.Empty);
            };
            DataBreakpoint breakpoint = new DataBreakpoint
            {
                DataId = (isPhysical ? "phys:0x" : "0x") + address.ToString("X"),
                AccessType = isWrite ? DapDataAccessType.Write : DapDataAccessType.Read,
            };

            if (isRunning)
            {
                machine.Run(Enough);
                Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE), "goes round");
                bool isSet = false;
                using ManualResetEventSlim running = new ManualResetEventSlim();
                System.Threading.Thread runner = new System.Threading.Thread(() =>
                {
                    bool last;
                    do
                    {
                        last = Volatile.Read(ref isSet);
                        machine.Run(Enough);
                        running.Set();
                    }
                    while (!last && cpu.StopMode == StopMode.NONE);
                });
                runner.IsBackground = true;
                runner.Start();
                running.Wait();
                bool verified = client.SetDataBreakpoints(breakpoint).Breakpoints[0].Verified;
                Volatile.Write(ref isSet, true);
                runner.Join();
                Assert.That(verified, Is.True);
            }
            else
            {
                Assert.That(client.SetDataBreakpoints(breakpoint).Breakpoints[0].Verified, Is.True);
                machine.Run(Enough);
            }

            Assert.That(cpu.StopMode & StopMode.PAUSED, Is.EqualTo(StopMode.PAUSED), "stopped");
            Assert.That(stops, Has.Count.EqualTo(1));
            Assert.That(stops[0], Does.Contain(isWrite ? "write" : "read"));
            int after = registers.currentRegisters.P - Program;
            int[] wanted = (address == Data, isWrite) switch
            {
                (true, true) => new[] { 1, 3 },
                (true, false) => new[] { 1, 2, 4 },   // SBYT reads the word it puts its byte in
                (false, true) => new[] { 5 },
                _ => new[] { 6 },
            };
            Assert.That(wanted, Does.Contain(after), "behind the instruction");
        }
    }
}
