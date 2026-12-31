//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Machines.Base.Expansion;
using RetroCore.SystemBus;
using RetroCore.Testing;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// The VIC-II and the expansion port use the bus of the C64 by themselves. The bus window, the trace and the
    /// breakpoints of the debugger see those accesses under the name of the chip, also when they are switched on and off
    /// while the machine runs, and the machine does the same with and without them.
    /// </summary>
    [TestFixture]
    public sealed class C64ChipAccessTests
    {
        private const int Vic = 2;
        private const int Expansion = 1;
        private const uint Screen = 0x0400;

        [Test]
        public void TheBusKnowsItsChips()
        {
            using C64Machine machine = C64TestSupport.BuildBootMachine();
            Assert.That(machine.Bus.ChipsOnBus, Is.EqualTo(new[] { "Expansion", "VIC-II" }));
        }

        [Test]
        public void TheWindow_SeesEveryScreenByteTheVicReads()
        {
            using C64Machine machine = Ready();
            MemoryBusActivitySource window = new MemoryBusActivitySource("Memory", machine.Bus, 0x10000);
            for (int opened = 0; opened < 2; opened++)
            {
                window.Attach(new BusActivityMap(0x10000));
                Samples seen = new Samples();
                for (int i = 0; i < 40; i++)
                {
                    machine.Run(500);
                    window.Pump(seen);
                }
                Assert.That(window.Dropped, Is.Zero);
                window.Detach();

                HashSet<uint> cells = new HashSet<uint>();
                foreach (BusActivitySample sample in seen.List)
                {
                    if (sample.Chip == 0 || sample.Position < Screen || sample.Position >= Screen + 1000) continue;
                    Assert.That(sample.Chip, Is.EqualTo(Vic));
                    Assert.That(sample.Kind, Is.EqualTo(BusActivityKind.Read));
                    cells.Add((uint)sample.Position);
                }
                Assert.That(cells, Has.Count.EqualTo(1000), "one picture has all the characters");
                BusActivitySample first = seen.List.Find(sample => sample.Chip == Vic);
                Assert.That(window.DescribeSample(first), Does.StartWith("VIC-II read 0x"));

                machine.Run(500);
                int before = seen.List.Count;
                window.Pump(seen);
                Assert.That(seen.List, Has.Count.EqualTo(before), "a closed window sees nothing");
            }
        }

        [Test]
        public void TheTrace_NamesTheChip_AndCanLeaveItOut()
        {
            using C64Machine machine = Ready();
            MemoryBusTrace trace = (MemoryBusTrace)((SystemBus.SystemBus)machine.Bus).GetBusTrace("Memory", null);
            Assert.That(trace.TrySetFilter("by:SID", out string error), Is.False);
            Assert.That(error, Does.Contain("VIC-II"));

            Assert.That(Chips(machine, trace, "by:VIC-II"), Is.EqualTo(new[] { Vic }));
            Assert.That(trace.DescribeRecord(trace.Recorder.Get(0)), Does.Match("^VIC-II read  [0-9A-F]{4}h = [0-9A-F]{2}h$"));
            Assert.That(Chips(machine, trace, "by:cpu"), Is.EqualTo(new[] { 0 }));
            Assert.That(Chips(machine, trace, "kind:dma"), Is.EqualTo(new[] { Vic }));
            Assert.That(Chips(machine, trace, ""), Is.EquivalentTo(new[] { 0, Vic }));
        }

        [Test]
        public void ABreakpoint_StopsForTheOneItIsMeantFor()
        {
            using C64Machine machine = Ready();
            using Debugging debug = new Debugging(machine);

            // The VIC reads the screen all the time, the program at the prompt does not read this cell.
            Assert.That(debug.Stops("phys:0x40A", DapDataAccessType.Read), Is.Null, "the processor alone counts");
            Assert.That(debug.Stops("VIC-II/phys:0x40A", DapDataAccessType.Read), Does.EndWith(" by VIC-II"));
            Assert.That(debug.Stops("vic-ii/phys:0x40A", DapDataAccessType.ReadWrite), Does.EndWith(" by VIC-II"));
            Assert.That(debug.Stops("any/phys:0x40A", DapDataAccessType.Read), Does.EndWith(" by VIC-II"));
            Assert.That(debug.Stops("VIC-II/phys:0x40A", DapDataAccessType.Write), Is.Null, "it never writes");
            Assert.That(debug.Stops("Expansion/phys:0x40A", DapDataAccessType.Read), Is.Null);

            // $A2 is the lowest byte of the clock the KERNAL counts in its interrupt.
            Assert.That(debug.Stops("phys:0xA2", DapDataAccessType.Write), Does.Match("write 0x[0-9A-F]{2}$"));
            Assert.That(debug.Stops("any/phys:0xA2", DapDataAccessType.Write), Does.Match("write 0x[0-9A-F]{2}$"));
            Assert.That(debug.Stops("VIC-II/phys:0xA2", DapDataAccessType.Write), Is.Null);

            Assert.That(debug.Refusal("VIC-II/0x40A"), Does.Contain("phys:"));
            Assert.That(debug.Refusal("SID/phys:0x40A"), Does.EndWith("Expansion, VIC-II"));
        }

        [Test]
        public void TheExpansionPort_IsNamed_InItsReadsAndWrites()
        {
            using C64Machine machine = Ready();
            FakeCommodoreExpansionDevice device = new FakeCommodoreExpansionDevice();
            machine.AttachExpansionDevice(device);
            ICommodoreExpansionPort port = device.Port!;
            List<string> told = new List<string>();
            MemoryAccessedHandler listener = (address, _, value, isWrite, by, type) =>
                told.Add($"{machine.Bus.AccessingChip} {(isWrite ? 'W' : 'R')} {address:X4} {value:X2} {by} {type}");
            void Work()
            {
                port.WriteDmaRam(0xC000, 0x11);
                port.WriteDmaRam(0xD000, 0x22);
                port.WriteDmaBanked(0xC001, 0x33);
                _ = port.ReadDmaRam(0xD000);
                _ = port.ReadDmaBanked(0xC001);
            }

            Work();
            Assert.That(told, Is.Empty);
            machine.Bus.MemoryAccessed += listener;
            Work();
            machine.Bus.MemoryAccessed -= listener;
            Work();
            Assert.That(told, Is.EqualTo(new[]
            {
                $"{Expansion} W C000 11 ram Write, DMA", $"{Expansion} W D000 22 ram Write, DMA", $"{Expansion} W C001 33 ram Write, DMA",
                $"{Expansion} R D000 22 ram Read, DMA", $"{Expansion} R C001 33 ram Read, DMA",
            }));
            Assert.That(machine.Bus.AccessingChip, Is.Zero);
        }

        [Test]
        public void ALookAtThePicture_IsNoAccess()
        {
            using C64Machine machine = Ready();
            int told = 0;
            MemoryAccessedHandler listener = (_, _, _, _, _, _) => told++;
            machine.Bus.MemoryAccessed += listener;
            _ = machine.ReadScreenText();
            _ = C64OpenBus.Byte(machine);
            machine.Bus.MemoryAccessed -= listener;
            Assert.That(told, Is.Zero);
        }

        [Test]
        public void WatchingTheChips_ChangesNothingInTheMachine()
        {
            using C64Machine quiet = Ready();
            using C64Machine watched = Ready();
            int told = 0;
            MemoryAccessedHandler listener = (_, _, _, _, _, _) => told++;
            for (int i = 0; i < 20; i++)
            {
                if (i % 2 == 0) watched.Bus.MemoryAccessed += listener;
                else watched.Bus.MemoryAccessed -= listener;
                quiet.Run(5000);
                watched.Run(5000);
                Assert.That(watched.Cpu.TotalCycles, Is.EqualTo(quiet.Cpu.TotalCycles));
                Assert.That(watched.Cpu.CpuRegisters!.PC, Is.EqualTo(quiet.Cpu.CpuRegisters!.PC));
            }
            Assert.That(told, Is.Not.Zero);
            for (uint address = 0; address < 0x10000; address++) Assert.That(watched.Peek(address), Is.EqualTo(quiet.Peek(address)));
        }

        private static C64Machine Ready()
        {
            C64Machine machine = C64TestSupport.BuildBootMachine();
            machine.Run(1_200_000);
            return machine;
        }

        // The chips in the records of one stretch, in the order they came.
        private static List<int> Chips(C64Machine machine, MemoryBusTrace trace, string filter)
        {
            Assert.That(trace.TrySetFilter(filter, out string error), Is.True, error);
            trace.Recorder.Clear();
            trace.SetTracing(true);
            machine.Run(500);
            trace.SetTracing(false);
            List<int> chips = new List<int>();
            for (int i = 0; i < trace.Recorder.Count; i++)
            {
                int chip = trace.Recorder.Get(i).Chip;
                if (!chips.Contains(chip)) chips.Add(chip);
            }
            return chips;
        }

        private sealed class Samples : IBusActivityRecentSink
        {
            public List<BusActivitySample> List { get; } = new List<BusActivitySample>();

            public void Add(BusActivitySample sample) => List.Add(sample);
        }

        private sealed class Debugging : IDisposable
        {
            private const int TwoPictures = 20_000;

            private readonly C64Machine _machine;
            private readonly DapDebugSession _session = new DapDebugSession();
            private readonly InProcessTransport _transport;
            private readonly DapClient _client;
            private string? _said;

            public Debugging(C64Machine machine)
            {
                _machine = machine;
                _session.Attach(machine);
                _transport = new InProcessTransport(_session);
                _client = new DapClient(_transport);
                _transport.Open();
                _client.Stopped += body => _said = body.Description;
            }

            // What the stop said, or null when the machine ran on.
            public string? Stops(string dataId, DapDataAccessType type)
            {
                Breakpoint answer = _client.SetDataBreakpoints(new DataBreakpoint { DataId = dataId, AccessType = type }).Breakpoints[0];
                Assert.That(answer.Verified, Is.True, answer.Message);
                _said = null;
                _machine.Run(TwoPictures);
                bool stopped = _machine.Cpu.StopMode == StopMode.PAUSED;
                Assert.That(_said != null, Is.EqualTo(stopped));
                _client.SetDataBreakpoints();
                _machine.Cpu.ClearStopMode();
                return _said;
            }

            public string? Refusal(string dataId)
            {
                Breakpoint answer = _client.SetDataBreakpoints(new DataBreakpoint { DataId = dataId, AccessType = DapDataAccessType.Read }).Breakpoints[0];
                return answer.Verified ? null : answer.Message;
            }

            public void Dispose()
            {
                _client.Dispose();
                _transport.Dispose();
                _session.Dispose();
            }
        }
    }
}
