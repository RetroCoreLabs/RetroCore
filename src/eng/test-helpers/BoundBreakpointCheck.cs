//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Shared check for every machine with a debugger. A test project takes it in with a Compile line in its project
// file, together with LogicalAccessProgram.cs, and needs references to the DAP client and the DAP server.

#nullable enable

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.CPU.Base;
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
using RetroCore.Machines.Base;

namespace RetroCore.Testing
{
    /// <summary>
    /// Checks over a debugger session that a break point can be bound to a physical address and to one program, that
    /// the answers say so, and that what the processor cannot do is refused with the reason.
    /// </summary>
    internal sealed class BoundBreakpointCheck
    {
        private readonly MachineBase _machine;
        private readonly CpuBase _cpu;
        private readonly LogicalAccessProgram _program;
        private readonly List<StoppedEventBody> _stops = new List<StoppedEventBody>();
        private DapClient _client = null!;

        /// <summary>
        /// Makes the check.
        /// </summary>
        /// <param name="machine">
        /// The machine, with address translation set up.
        /// </param>
        /// <param name="cpu">
        /// Its processor.
        /// </param>
        /// <param name="program">
        /// The program; it is written to memory here.
        /// </param>
        public BoundBreakpointCheck(MachineBase machine, CpuBase cpu, LogicalAccessProgram program)
        {
            _machine = machine;
            _cpu = cpu;
            _program = program;
        }

        /// <summary>
        /// Gets the physical address of the program's first instruction.
        /// </summary>
        public uint PhysicalCode { get; init; }

        /// <summary>
        /// Gets whether the processor's debugger functions take physical addresses, as those of the S/370 do.
        /// </summary>
        public bool DebuggerWritesPhysical { get; init; }

        /// <summary>
        /// Gets another logical address of the program's first instruction, or 0.
        /// </summary>
        public uint SameCode { get; init; }

        /// <summary>
        /// Gets the program that runs, as a client writes it, or null for a processor that tells none apart.
        /// </summary>
        public string? ProgramNow { get; init; }

        /// <summary>
        /// Gets a program that does not run.
        /// </summary>
        public string? OtherProgram { get; init; }

        /// <summary>
        /// Gets what makes the processor change to <see cref="OtherProgram"/>, with the same memory at the same
        /// addresses.
        /// </summary>
        public System.Threading.ThreadStart? ChangeProgram { get; init; }

        /// <summary>
        /// Runs all of it.
        /// </summary>
        public void Run()
        {
            uint code = DebuggerWritesPhysical ? PhysicalCode : _program.Code;
            for (int i = 0; i < _program.Bytes.Length; i++)
            {
                _cpu.WriteByteForDebugger(code + (uint)i, _program.Bytes[i]);
            }
            using DapDebugSession session = new DapDebugSession();
            session.Attach(_machine);
            using InProcessTransport transport = new InProcessTransport(session);
            using DapClient client = new DapClient(transport);
            _client = client;
            transport.Open();
            client.Stopped += _stops.Add;

            CheckPhysical();
            if (ProgramNow == null) Refused(At(Text(_program.AfterWrite) + "#1"), "does not tell programs apart");
            else CheckProgram();
            CheckRefusals();
        }

        private static string Text(uint address) => "0x" + address.ToString("X");

        private static InstructionBreakpoint At(string reference) => new InstructionBreakpoint { InstructionReference = reference };

        private Breakpoint Set(InstructionBreakpoint wanted)
        {
            Breakpoint answer = _client.SetInstructionBreakpoints(wanted).Breakpoints[0];
            Assert.That(answer.Verified, Is.True, answer.Message);
            return answer;
        }

        private void Refused(InstructionBreakpoint wanted, string why)
        {
            Breakpoint answer = _client.SetInstructionBreakpoints(wanted).Breakpoints[0];
            Assert.That(answer.Verified, Is.False, wanted.InstructionReference);
            Assert.That(answer.Message, Does.Contain(why), wanted.InstructionReference);
        }

        // Runs from an address and says whether the break point stopped the machine, and that only it did.
        private bool Stops(uint start, uint at, int? id)
        {
            _cpu.ClearStopMode();
            Assert.That(_cpu.TryGotoAddress(start, out string? error), Is.True, error);
            _stops.Clear();
            _machine.Run(50);
            if (_cpu.StopMode == StopMode.NONE)
            {
                Assert.That(_stops, Is.Empty);
                return false;
            }
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.PAUSED));
            Assert.That(_cpu.BreakpointAddress, Is.EqualTo(at), "stopped in front of the instruction");
            Assert.That(_stops, Has.Count.EqualTo(1), "one stop, told once");
            Assert.That(_stops[0].HitBreakpointIds, Is.EqualTo(new[] { id }));
            return true;
        }

        private void CheckPhysical()
        {
            uint into = _program.AfterWrite - _program.Code;
            Breakpoint set = Set(At("phys:" + Text(PhysicalCode + into)));
            Assert.That(set.AddressSpace, Is.EqualTo(DapDataAddressSpace.Physical));
            Assert.That(set.InstructionReference, Is.EqualTo("phys:" + Text(PhysicalCode + into)));
            Assert.That(Stops(_program.Code, _program.AfterWrite, set.Id), Is.True, "the physical address");
            if (SameCode != 0) Assert.That(Stops(SameCode, SameCode + into, set.Id), Is.True, "the same memory at another logical address");

            Breakpoint again = Set(new InstructionBreakpoint { InstructionReference = Text(PhysicalCode + into), AddressSpace = DapDataAddressSpace.Physical });
            Assert.That(again.Id, Is.EqualTo(set.Id), "the field says the same as the text, so it is the same break point");

            if (PhysicalCode != _program.Code)
            {
                set = Set(At("phys:" + Text(_program.AfterWrite)));
                Assert.That(Stops(_program.Code, _program.AfterWrite, set.Id), Is.False, "the number of the logical address is another physical one");
                if (SameCode != 0)
                {
                    set = Set(At(Text(_program.AfterWrite)));
                    Assert.That(Stops(SameCode, 0, set.Id), Is.False, "a logical one is only on that address");
                }
            }

            // Two on the same instruction: both are named.
            List<Breakpoint> both = _client.SetInstructionBreakpoints(At(Text(_program.AfterWrite)), At("phys:" + Text(PhysicalCode + into))).Breakpoints;
            _cpu.ClearStopMode();
            Assert.That(_cpu.TryGotoAddress(_program.Code, out _), Is.True);
            _stops.Clear();
            _machine.Run(50);
            Assert.That(_stops, Has.Count.EqualTo(1));
            Assert.That(_stops[0].HitBreakpointIds, Is.EqualTo(new[] { both[0].Id, both[1].Id }));
            _cpu.ClearStopMode();
            _machine.Run(50);
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.NONE), "goes on over both");
        }

        private void CheckProgram()
        {
            ProcessorInfo processor = ((ListProcessorsResponseBody)_client.SendRequest(DapCommands.ListProcessors, new ListProcessorsRequest()).Body!).Processors[0];
            Assert.That(processor.Programs[0].Current, Is.EqualTo(ProgramNow), "listProcessors says what runs now");

            Breakpoint set = Set(At(Text(_program.AfterWrite) + "#" + ProgramNow));
            Assert.That(set.Program, Is.EqualTo(ProgramNow));
            Assert.That(set.InstructionReference, Is.EqualTo(Text(_program.AfterWrite) + "#" + ProgramNow));
            Assert.That(Stops(_program.Code, _program.AfterWrite, set.Id), Is.True, "in the program that runs");
            string number = ProgramNow!.Substring(ProgramNow.IndexOf(':') + 1);
            Assert.That(Set(new InstructionBreakpoint { InstructionReference = Text(_program.AfterWrite), Program = number }).Id, Is.EqualTo(set.Id), "the field without the kind");

            set = Set(At(Text(_program.AfterWrite) + "#" + OtherProgram));
            Assert.That(Stops(_program.Code, _program.AfterWrite, set.Id), Is.False, "another program");
            _client.SetInstructionBreakpoints();

            Assert.That(StopsAtData("#" + ProgramNow, null), Is.True, "data, in the program that runs");
            Assert.That(StopsAtData("#" + OtherProgram, null), Is.False, "data, another program");
            Assert.That(StopsAtData(string.Empty, OtherProgram), Is.False, "data, another program in the field");

            if (ChangeProgram == null) return;
            ChangeProgram();
            Assert.That(StopsAtData("#" + ProgramNow, null), Is.False, "data, after the change");
            Assert.That(StopsAtData("#" + OtherProgram, null), Is.True, "data, the other program runs now");
            _client.SetDataBreakpoints();
            set = Set(At(Text(_program.AfterWrite) + "#" + ProgramNow));
            Assert.That(Stops(_program.Code, _program.AfterWrite, set.Id), Is.False, "after the change");
            set = Set(At(Text(_program.AfterWrite) + "#" + OtherProgram));
            Assert.That(Stops(_program.Code, _program.AfterWrite, set.Id), Is.True, "the other program runs now");
            Assert.That(set.Program, Is.EqualTo(OtherProgram));
            _client.SetInstructionBreakpoints();
        }

        private bool StopsAtData(string text, string? field)
        {
            Breakpoint set = _client.SetDataBreakpoints(new DataBreakpoint
            {
                DataId = Text(_program.WriteAddress) + text,
                AccessType = DapDataAccessType.Write,
                Program = field,
            }).Breakpoints[0];
            Assert.That(set.Verified, Is.True, set.Message);
            Assert.That(set.Program, Is.EqualTo(field ?? text.Substring(1)));
            bool stopped = Stops(_program.Code, _program.AfterWrite, set.Id);
            _client.SetDataBreakpoints();
            return stopped;
        }

        private void CheckRefusals()
        {
            string address = Text(_program.AfterWrite);
            Refused(At("dspace:" + address), "never comes from the data space");
            Refused(At("nothere/" + address), "nothere");
            Refused(new InstructionBreakpoint { InstructionReference = "phys:" + address, AddressSpace = DapDataAddressSpace.Virtual }, "different address spaces");
            Refused(At(address + "@3"), "no program levels");
            if (ProgramNow != null) Refused(At(address + "#nokind:1"), "nokind");
            _cpu.ClearStopMode();
        }
    }
}
