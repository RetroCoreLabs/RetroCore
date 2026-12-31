//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.CPU.Base;
using RetroCore.CPU.ND100;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Debugger.Abstractions;
using RetroCore.Machines.ND100;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// Break points of the ND-100 on a physical address, on one program level and in one ring.
    /// </summary>
    /// <remarks>
    /// Virtual page 1 (words 0400 to 07FF) is physical page 40 (words 10000 and on) through page table 1, which level 0
    /// uses for instructions and data. The program at 0410 is SAA 0, AAA 1, AAA 0, JMP to the AAA 1.
    /// </remarks>
    [TestFixture]
    public sealed class ND100BoundBreakpointTests
    {
        private const ushort Start = 0x0410;
        private const ushort Middle = 0x0412;
        private const uint PhysicalMiddle = 0x10012;
        private const uint VirtualPage = 1;
        private const ushort PhysicalPage = 0x40;
        // Page table entry: write (bit 15), read (14) and fetch (13) permitted, ring 1 (9).
        private const ushort EntryHighWord = 1 << 15 | 1 << 14 | 1 << 13 | 1 << 9;

        private static readonly ushort[] s_program = { 0xF100, 0xF501, 0xF500, 0xA8FE };

        private readonly List<StoppedEventBody> _stops = new List<StoppedEventBody>();
        private ND100Machine _machine = null!;
        private CpuND100 _cpu = null!;
        private Registers _regs = null!;
        private DapDebugSession _session = null!;
        private InProcessTransport _transport = null!;
        private DapClient _client = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            _cpu = (CpuND100)_machine.cpu;
            _regs = (Registers)_cpu.CpuRegisters;
            for (int i = 0; i < s_program.Length; i++)
            {
                DebugMemoryReference place = default;
                place.Space = DebugAddressSpace.Physical;
                place.Pil = -1;
                place.Address = 0x10010u + (uint)i;
                byte[] word = { (byte)(s_program[i] >> 8), (byte)s_program[i] };
                Assert.That(((IMachineDebugMemory)_machine).WriteDebugMemory(place, word, out _), Is.True);
            }
            int entry = _regs.pagingTables.GetPTShadowAddress(1, VirtualPage, true, CpuND100.PageTableMode.Sixteen);
            _regs.pagingTables.shadowRam[entry] = EntryHighWord;
            _regs.pagingTables.shadowRam[entry + 1] = PhysicalPage;
            SetRing(1);
            _regs.SEXI = true;
            _regs.PONI = true;
            _regs.runState = Registers.STATE.RUN;

            _session = new DapDebugSession();
            _session.Attach(_machine);
            _transport = new InProcessTransport(_session);
            _client = new DapClient(_transport);
            _stops.Clear();
            _client.Stopped += _stops.Add;
            _transport.Open();
        }

        [TearDown]
        public void TearDown()
        {
            _client.Dispose();
            _transport.Dispose();
            _session.Dispose();
        }

        // Paging control register of level 0: ring, 16 page tables (bit 2), data and instruction table 1.
        private void SetRing(int ring) => _regs.PCR[0] = (ushort)(ring | 1 << 2 | 1 << 7 | 1 << 11);

        /// <summary>
        /// One break point, and whether it stops the program in front of the third instruction.
        /// </summary>
        /// <param name="reference">
        /// What the client sends.
        /// </param>
        /// <param name="stops">
        /// Whether it stops.
        /// </param>
        /// <param name="told">
        /// The whole address in the answer.
        /// </param>
        [TestCase("phys:0x10012", true, "phys:0x10012")]
        [TestCase("phys:0x412", false, "phys:0x412")]
        [TestCase("0x412", true, "0x412")]
        [TestCase("ispace:0x412", true, "ispace:0x412")]
        [TestCase("0x10012", false, null)]
        [TestCase("0x412@0", true, "0x412@0")]
        [TestCase("0x412@3", false, "0x412@3")]
        [TestCase("0x412#level:0", true, "0x412@0")]
        [TestCase("0x412#level:3", false, "0x412@3")]
        [TestCase("0x412#ring:1", true, "0x412#ring:1")]
        [TestCase("0x412#ring:2", false, "0x412#ring:2")]
        [TestCase("phys:0x10012@0#ring:1", true, "phys:0x10012@0#ring:1")]
        [TestCase("phys:0x10012@3", false, "phys:0x10012@3")]
        public void AnInstructionBreakpoint_StopsOnlyWhereItSays(string reference, bool stops, string? told)
        {
            Breakpoint answer = _client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = reference }).Breakpoints[0];
            Assert.That(answer.Verified, Is.True, answer.Message);
            if (told != null) Assert.That(answer.InstructionReference, Is.EqualTo(told));

            Assert.That(RunFromStart(), Is.EqualTo(stops));
            if (stops) Assert.That(_stops[0].HitBreakpointIds, Is.EqualTo(new[] { answer.Id }));
        }

        /// <summary>
        /// The ring is read when the instruction comes, not when the break point is set.
        /// </summary>
        [Test]
        public void ARingBreakpoint_StopsAfterTheLevelChangedToThatRing()
        {
            Breakpoint answer = _client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = "0x412", Program = "ring:2" }).Breakpoints[0];
            Assert.That(answer.Program, Is.EqualTo("ring:2"));
            Assert.That(RunFromStart(), Is.False);

            SetRing(2);
            Assert.That(RunFromStart(), Is.True);
        }

        [TestCase("dspace:0x412", "never comes from the data space")]
        [TestCase("0x412@3#level:2", "level")]
        [TestCase("0x412#ring:4", "3")]
        [TestCase("0x412#level:16", "15")]
        [TestCase("0x412#nokind:1", "nokind")]
        [TestCase("phys:0x1000000", "0x1000000")]
        public void WhatTheProcessorCannotDo_IsRefused(string reference, string why)
        {
            Breakpoint answer = _client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = reference }).Breakpoints[0];
            Assert.That(answer.Verified, Is.False);
            Assert.That(answer.Message, Does.Contain(why));
        }

        /// <summary>
        /// The processor tells its level and its ring.
        /// </summary>
        [Test]
        public void ListProcessors_TellsTheLevelAndTheRing()
        {
            ProcessorInfo processor = ((ListProcessorsResponseBody)_client.SendRequest(DapCommands.ListProcessors, new ListProcessorsRequest()).Body!).Processors[0];
            Assert.That(processor.Programs, Has.Count.EqualTo(2));
            Assert.That(processor.Programs[0].Kind, Is.EqualTo("level"));
            Assert.That(processor.Programs[0].Current, Is.EqualTo("level:0"));
            Assert.That(processor.Programs[1].Current, Is.EqualTo("ring:1"));
            Assert.That(processor.InstructionAddressSpaces, Does.Contain(DapDataAddressSpace.Physical));
        }

        private bool RunFromStart()
        {
            _cpu.ClearStopMode();
            _stops.Clear();
            _regs.currentRegisters.P = Start;
            _machine.Run(40);
            if (_cpu.StopMode == StopMode.NONE)
            {
                Assert.That(_regs.currentRegisters.P, Is.InRange((ushort)(Start + 1), (ushort)(Start + 3)), "the program runs");
                return false;
            }
            Assert.That(_regs.currentRegisters.P, Is.EqualTo(Middle));
            Assert.That(_stops, Has.Count.EqualTo(1));
            return true;
        }
    }
}
