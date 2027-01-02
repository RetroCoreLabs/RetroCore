//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.CPU.MC68K;
using RetroCore.SystemBus;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// The small <c>.Sony</c> driver that <see cref="CompactMacFloppyDriverRomPatch"/> puts into the ROM, run on
    /// the 68000 with 64K of memory. The test answers the driver's system calls and is the host.
    /// </summary>
    /// <remarks>
    /// Page numbers are those of Inside Macintosh: volume II (Device Manager, Vertical Retrace Manager, Operating
    /// System Event Manager), volume IV (Time Manager) and Devices.
    /// </remarks>
    [TestFixture]
    public class SonyDriverCodeTests
    {
        private const uint Driver = 0x2000, Stack = 0x8000, ParameterBlock = 0x3000, DeviceControlEntry = 0x3200, FirstBlock = 0x9000;
        private const uint BackAtTheCaller = 0x1F00, IoDoneRoutine = 0x1E00;
        private const uint SonyVars = 0x134, IoDoneVector = 0x8FC;
        private const int NewPtrSysClear = 0xA71E, DisposPtr = 0xA01F, AddDrive = 0xA04E, InsTime = 0xA058, VInstall = 0xA033, PostEvent = 0xA02F;
        private const uint NoQueueBit = 0x0200;
        private const short OpenError = -23, CloseError = -24;

        private byte[] _ram = null!;
        private MC68KCpu _cpu = null!;
        private Host _host = null!;
        private List<string> _calls = null!;
        private List<uint> _blocks = null!;
        private List<uint> _freed = null!;
        private List<uint> _timerTasks = null!;
        private List<uint> _retraceTasks = null!;
        private int _blocksLeft;

        /// <summary>
        /// Puts the driver at an even address, as the ROM has it, and the caller's return addresses.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _ram = new byte[0x10000];
            _host = new Host(_ram);
            _host.SetAddressRange(CompactMacFloppyDriverRomPatch.HostCallAddress, CompactMacFloppyDriverRomPatch.HostCallAddress + 3);
            SystemBus.SystemBus bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MC68000)
                .Memory()
                    .Ram(0, 0xFFFF, _ram, "RAM")
                .Build();
            bus.AttachMemoryDevice(_host);
            _cpu = new MC68KCpu(bus);
            _cpu.State.SupervisorFlag = 1;
            _calls = new List<string>();
            _blocks = new List<uint>();
            _freed = new List<uint>();
            _timerTasks = new List<uint>();
            _retraceTasks = new List<uint>();
            _blocksLeft = int.MaxValue;
            DriverFromThePatch().CopyTo(_ram, (int)Driver);
            Write32(IoDoneVector, IoDoneRoutine);
            Write32(SonyVars, 0xFFFF_FFFF);
        }

        /// <summary>
        /// Open makes the variables, a drive for each connector with one, one timer task that is not started and
        /// a retrace task, and answers noErr in D0 and ioResult (II-193: for Open D0 alone is not enough).
        /// </summary>
        /// <param name="drives">
        /// Number of drives the host has.
        /// </param>
        [TestCase(2)]
        [TestCase(1)]
        [TestCase(0)]
        public void Open_SetsUpDrivesAndTasks(int drives)
        {
            _host.Drives = drives;
            Enter(0, NoQueueBit);
            Assert.That((short)_cpu.State.D0, Is.Zero);
            Assert.That(Read16(ParameterBlock + 16), Is.Zero, "ioResult");

            uint variables = Read32(SonyVars);
            Assert.That(_blocks[0], Is.EqualTo(variables));
            Assert.That(_calls[0], Is.EqualTo("new 784"), "$310 bytes");
            Assert.That(_freed, Has.Count.EqualTo(2 - drives), "the record of a drive that is not there is given back");
            Assert.That(_host.OpenedConnectors, Is.EqualTo(new uint[] { 0, 1 }));
            for (int i = 0; i < 2; i++) Assert.That(_blocks, Does.Contain(_host.OpenedRecords[i]));
            for (int i = 1; i <= drives; i++)
                Assert.That(_calls, Does.Contain($"drive {i} driver -5 element {_host.OpenedRecords[i - 1] + 6:X}"), "the queue element is 6 bytes into the record (II-215)");

            Assert.That(_timerTasks, Has.Count.EqualTo(1));
            Assert.That(_blocks, Does.Contain(_timerTasks[0]), "a block of its own");
            Assert.That(_freed, Does.Not.Contain(_timerTasks[0]));
            Assert.That(Read16(Read32(_timerTasks[0] + 6)), Is.EqualTo(0x4E75), "tmAddr is a routine that only returns (IV-299)");

            Assert.That(_retraceTasks, Has.Count.EqualTo(1));
            uint task = _retraceTasks[0];
            Assert.That(task, Is.InRange(variables, variables + 0x310 - 14), "in the variables");
            Assert.That(Read16(task + 4), Is.EqualTo(1), "vType (II-350)");
            Assert.That(Read16(task + 10), Is.EqualTo(30), "vblCount: twice a second");
            Assert.That(Read16(task + 12), Is.Zero, "vblPhase");
        }

        /// <summary>
        /// A full heap gives openErr, no tasks, no drives, and everything back (II-193, II-201).
        /// </summary>
        /// <param name="blocks">
        /// Number of blocks the heap can give.
        /// </param>
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void Open_WithAFullHeap_GivesOpenErrAndLeavesNothing(int blocks)
        {
            _blocksLeft = blocks;
            Enter(0, NoQueueBit);
            Assert.That((short)_cpu.State.D0, Is.EqualTo(OpenError));
            Assert.That((short)Read16(ParameterBlock + 16), Is.EqualTo(OpenError));
            _blocks.Sort();
            _freed.Sort();
            Assert.That(_freed, Is.EqualTo(_blocks));
            Assert.That(_timerTasks, Is.Empty);
            Assert.That(_retraceTasks, Is.Empty);
            Assert.That(_host.Requests, Is.Empty);
            Assert.That(Read32(SonyVars), Is.EqualTo(0xFFFF_FFFFu), "SonyVars is not touched");
        }

        /// <summary>
        /// An immediate call ends with RTS and the result in D0 and ioResult; a queued one goes to IODone with the
        /// result in D0; when the host says "in progress" both return, with 0 (Devices 1-30; II-193).
        /// </summary>
        /// <param name="entry">
        /// 1 Prime, 2 Control, 3 Status.
        /// </param>
        /// <param name="request">
        /// What the host must be asked.
        /// </param>
        /// <param name="immediate">
        /// The immediate form of the call.
        /// </param>
        /// <param name="answer">
        /// The host's answer.
        /// </param>
        /// <param name="result">
        /// Expected in D0.
        /// </param>
        /// <param name="ioDone">
        /// The driver ends in IODone.
        /// </param>
        [TestCase(1, 2, true, 0, 0, false)]
        [TestCase(1, 2, true, -65, -65, false)]
        [TestCase(1, 2, true, 1, 0, false)]
        [TestCase(1, 2, false, 0, 0, true)]
        [TestCase(1, 2, false, -65, -65, true)]
        [TestCase(1, 2, false, 1, 0, false)]
        [TestCase(2, 3, true, 0, 0, false)]
        [TestCase(2, 3, true, -17, -17, false)]
        [TestCase(2, 3, false, -17, -17, true)]
        [TestCase(2, 3, false, 1, 0, false)]
        [TestCase(3, 4, true, -18, -18, false)]
        [TestCase(3, 4, false, 0, 0, true)]
        [TestCase(3, 4, false, 1, 0, false)]
        public void ACall_EndsByTheRulesOfTheDeviceManager(int entry, int request, bool immediate, int answer, int result, bool ioDone)
        {
            _host.Answer = answer;
            Write16(ParameterBlock + 16, 0x7777);
            Write16(ParameterBlock + 26, 9);
            uint endsAt = Enter(entry, immediate ? NoQueueBit : 0);
            Assert.That(endsAt, Is.EqualTo(ioDone ? IoDoneRoutine : BackAtTheCaller));
            Assert.That((short)_cpu.State.D0, Is.EqualTo((short)result));
            Assert.That(_host.Requests, Is.EqualTo(new[] { (HostFloppyRequest)request }));
            Assert.That(_host.LastBlock, Is.EqualTo(ParameterBlock));
            Assert.That(_host.LastDeviceControlEntry, Is.EqualTo(DeviceControlEntry));
            Assert.That(Read16(ParameterBlock + 16), Is.EqualTo(immediate ? (ushort)result : (ushort)0x7777), "ioResult of a queued call belongs to IODone");
        }

        /// <summary>
        /// KillIO goes back to its caller, also when the call is not immediate (II-194).
        /// </summary>
        /// <param name="immediate">
        /// The immediate form of the call.
        /// </param>
        [TestCase(true)]
        [TestCase(false)]
        public void KillIO_ReturnsToTheCaller(bool immediate)
        {
            Write16(ParameterBlock + 26, 1);
            Assert.That(Enter(2, immediate ? NoQueueBit : 0), Is.EqualTo(BackAtTheCaller));
            Assert.That((short)_cpu.State.D0, Is.Zero);
        }

        /// <summary>
        /// The periodic Control call, accRun = 65, posts an event for each drive that got a disk (II-68, II-189).
        /// </summary>
        /// <param name="disks">
        /// Number of drives with a new disk.
        /// </param>
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void TheRunCall_PostsAnEventForEachNewDisk(int disks)
        {
            PutDisksIn(disks);
            Write16(ParameterBlock + 26, 65);
            Assert.That(Enter(2, NoQueueBit), Is.EqualTo(BackAtTheCaller));
            Assert.That((short)_cpu.State.D0, Is.Zero, "the result of the Control call, not of the poll");
            ExpectEvents(disks);
        }

        /// <summary>
        /// The retrace task does the same, sets its count again (II-350), and changes no register but A0 to A3 and
        /// D0 to D3 (II-351).
        /// </summary>
        /// <param name="disks">
        /// Number of drives with a new disk.
        /// </param>
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void TheRetraceTask_PostsAnEventForEachNewDisk(int disks)
        {
            _host.Drives = 2;
            Enter(0, NoQueueBit);
            _calls.Clear();
            _host.Requests.Clear();
            PutDisksIn(disks);
            uint task = _retraceTasks[0];
            Write16(task + 10, 0);
            Run(Read32(task + 6), kept: 0b1111_0000_1111_0000);
            Assert.That(Read16(task + 10), Is.EqualTo(30));
            ExpectEvents(disks);
        }

        /// <summary>
        /// A retrace between any two instructions of a call, with a request of its own to the host, does not
        /// change the call's answer.
        /// </summary>
        [Test]
        public void ARetraceInTheMiddleOfACall_DoesNotDisturbIt()
        {
            _host.Drives = 2;
            Enter(0, NoQueueBit);
            uint task = Read32(_retraceTasks[0] + 6);
            _host.Answer = -65;
            for (int at = 0; at < 100; at++)
            {
                _host.Requests.Clear();
                PutDisksIn(1);
                PrepareEntry(1, NoQueueBit);
                bool interrupted = false;
                for (int step = 0; _cpu.State.PC != BackAtTheCaller; step++)
                {
                    if (step == at)
                    {
                        CpuState saved = _cpu.State;
                        uint stack = _cpu.State.SSP - 4;
                        Write32(stack, IoDoneRoutine);
                        _cpu.State.SSP = stack;
                        _cpu.State.PC = task;
                        while (_cpu.State.PC != IoDoneRoutine) Step();
                        _cpu.State = saved;
                        interrupted = true;
                    }
                    Step();
                }
                if (!interrupted)
                {
                    Assert.That(at, Is.GreaterThan(8), "the call was interrupted at every instruction");
                    return;
                }
                Assert.That((short)_cpu.State.D0, Is.EqualTo(-65), $"interrupted after {at} instructions");
                Assert.That(_host.Requests, Does.Contain(HostFloppyRequest.Transfer).And.Contain(HostFloppyRequest.Poll));
            }
            Assert.Fail("the call does not end");
        }

        /// <summary>
        /// The disk driver cannot be closed: closErr (II-193, II-212).
        /// </summary>
        [Test]
        public void Close_AnswersCloseErr()
        {
            Assert.That(Enter(4, NoQueueBit), Is.EqualTo(BackAtTheCaller));
            Assert.That((short)_cpu.State.D0, Is.EqualTo(CloseError));
            Assert.That(_host.Requests, Is.Empty);
        }

        /// <summary>
        /// The driver runs to its last instruction without one the 68000 does not know, and is shorter than the
        /// ROM's driver.
        /// </summary>
        [Test]
        public void TheCode_IsWhole()
        {
            uint end = Driver + (uint)DriverFromThePatch().Length;
            Dictionary<uint, string> lines = new MC68KDisassembler(_cpu).Disassemble(Driver + 24, end);
            int found = 0;
            for (uint address = Driver + 24; address < end; address += 2)
            {
                if (!lines.TryGetValue(address, out string? line)) continue;
                found++;
                // The words $Axxx are the system calls; the 68000 has no instruction there.
                if (Read16(address) >> 12 == 0xA) continue;
                Assert.That(line, Does.Not.Contain("?").And.Not.Contain("ILLEGAL").And.Not.Contain("DC.W"), $"at +${address - Driver:X}");
            }
            Assert.That(found, Is.EqualTo(lines.Count));
            Assert.That(lines[end - 2], Is.EqualTo("RTS"), "the last instruction ends where the driver ends");
            Assert.That(end - Driver, Is.LessThan(0x33A));
        }

        #region The caller

        // Header offsets at +8: Open, Prime, Control, Status, Close (II-188).
        private void PrepareEntry(int entry, uint trapBits)
        {
            Write16(ParameterBlock + 6, (ushort)(0xA000 | trapBits));
            _cpu.State.SSP = Stack;
            Write32(Stack, BackAtTheCaller);
            _cpu.State.A0 = ParameterBlock;
            _cpu.State.A1 = DeviceControlEntry;
            _cpu.State.PC = Driver + Read16(Driver + 8 + (uint)entry * 2);
        }

        // Every entry keeps all registers but D0 to D2, A0 and A1; one that ends in IODone also keeps A1 for it (II-193, II-194).
        private uint Enter(int entry, uint trapBits)
        {
            PrepareEntry(entry, trapBits);
            uint endsAt = Run(_cpu.State.PC, kept: 0b1111_1100_1111_1000);
            Assert.That(_cpu.State.A1, Is.EqualTo(DeviceControlEntry), "A1");
            Assert.That(_cpu.State.SSP, Is.EqualTo(endsAt == IoDoneRoutine ? Stack : Stack + 4), "the stack");
            return endsAt;
        }

        // kept: bits 0 to 7 are D0 to D7, bits 8 to 14 A0 to A6.
        private uint Run(uint address, int kept)
        {
            ref CpuState state = ref _cpu.State;
            state.D2 = 0xD2D2_D2D2; state.D3 = 0xD3D3_D3D3; state.D4 = 0xD4D4_D4D4; state.D5 = 0xD5D5_D5D5; state.D6 = 0xD6D6_D6D6; state.D7 = 0xD7D7_D7D7;
            state.A2 = 0xA2A2; state.A3 = 0xA3A3; state.A4 = 0xA4A4; state.A5 = 0xA5A5; state.A6 = 0xA6A6;
            uint[] before = Registers();
            if (address != state.PC)
            {
                state.SSP = Stack;
                Write32(Stack, BackAtTheCaller);
                state.PC = address;
            }
            for (int i = 0; i < 2000; i++)
            {
                if (state.PC == BackAtTheCaller || state.PC == IoDoneRoutine)
                {
                    uint[] after = Registers();
                    for (int r = 0; r < 15; r++)
                        if (((kept >> r) & 1) != 0) Assert.That(after[r], Is.EqualTo(before[r]), (r < 8 ? "D" : "A") + (r & 7));
                    return state.PC;
                }
                Step();
            }
            Assert.Fail("the driver does not come back");
            return 0;
        }

        private uint[] Registers()
        {
            ref CpuState s = ref _cpu.State;
            return new[] { s.D0, s.D1, s.D2, s.D3, s.D4, s.D5, s.D6, s.D7, s.A0, s.A1, s.A2, s.A3, s.A4, s.A5, s.A6 };
        }

        #endregion The caller

        #region The system calls

        private void Step()
        {
            ref CpuState state = ref _cpu.State;
            int opcode = (int)Read16(state.PC);
            if ((opcode & 0xF000) != 0xA000)
            {
                _cpu.ExecuteOneSafe();
                return;
            }
            state.PC += 2;
            short result = 0;
            switch (opcode)
            {
                case NewPtrSysClear:
                    _calls.Add($"new {state.D0}");
                    if (_blocksLeft-- > 0)
                    {
                        uint block = FirstBlock + (uint)_blocks.Count * 0x400;
                        Array.Clear(_ram, (int)block, (int)state.D0);
                        _blocks.Add(block);
                        state.A0 = block;
                    }
                    else
                    {
                        state.A0 = 0;
                        result = -108;   // memFullErr
                    }
                    break;
                case DisposPtr:
                    _freed.Add(state.A0);
                    state.A0 = 0xDEAD;
                    break;
                case AddDrive:
                    _calls.Add($"drive {state.D0 >> 16} driver {(short)state.D0} element {state.A0:X}");
                    state.A0 = 0xDEAD;
                    break;
                case InsTime:
                    _timerTasks.Add(state.A0);
                    break;
                case VInstall:
                    _retraceTasks.Add(state.A0);
                    break;
                case PostEvent:
                    _calls.Add($"event {state.A0} message {state.D0}");
                    state.A0 = 0xDEAD;
                    break;
                default:
                    Assert.Fail($"system call ${opcode:X4}");
                    break;
            }
            // The dispatcher tests the low word of D0 before it returns (I-90).
            state.D0 = unchecked((uint)result);
            state.NotZFlag = result;
            state.NFlag = result < 0 ? 0x80 : 0;
            state.VFlag = 0;
            state.CFlag = 0;
        }

        private void PutDisksIn(int disks)
        {
            _host.NewDisks.Clear();
            for (int i = 1; i <= disks; i++) _host.NewDisks.Enqueue((uint)i);
        }

        private void ExpectEvents(int disks)
        {
            Assert.That(_calls, Has.Count.EqualTo(disks));
            for (int i = 1; i <= disks; i++) Assert.That(_calls[i - 1], Is.EqualTo($"event 7 message {i}"), "diskEvt = 7, the message is the drive number (II-68)");
        }

        #endregion The system calls

        #region Memory

        private uint Read16(uint address) => ((uint)_ram[address] << 8) | _ram[address + 1];

        private uint Read32(uint address) => (Read16(address) << 16) | Read16(address + 2);

        private void Write16(uint address, uint value)
        {
            _ram[address] = (byte)(value >> 8);
            _ram[address + 1] = (byte)value;
        }

        private void Write32(uint address, uint value)
        {
            Write16(address, value >> 16);
            Write16(address + 2, value);
        }

        // The driver as the patch puts it into a ROM: what differs from a ROM that is zero there.
        private static byte[] DriverFromThePatch()
        {
            const int At = CompactMacFloppyDriverRomPatch.PlusSonyDriverOffset;
            byte[] rom = new byte[CompactMacFloppyDriverRomPatch.PlusRomSize];
            byte[] header = { 0x4F, 0, 0, 0, 0, 0, 0, 0, 0x00, 0x6E, 0x03, 0x3A, 0x01, 0xE2, 0x02, 0xEC, 0x00, 0x18, 5, 0x2E, 0x53, 0x6F, 0x6E, 0x79 };
            header.CopyTo(rom, At);
            Assert.That(CompactMacFloppyDriverRomPatch.FindSonyDriver(rom), Is.EqualTo(At));
            CompactMacFloppyDriverRomPatch.Apply(rom, out byte[]? patched);
            Assert.That(patched, Is.Not.Null);
            int length = 0x33A;
            while (patched![At + length - 1] == 0) length--;
            return patched.AsSpan(At, length).ToArray();
        }

        #endregion Memory

        // The host as the driver sees it: a long word that takes the address of a call record.
        private sealed class Host : ChipBase, IMemoryDevice
        {
            private readonly byte[] _ram;
            private uint _start, _end, _record;

            public readonly List<HostFloppyRequest> Requests = new List<HostFloppyRequest>();
            public readonly List<uint> OpenedConnectors = new List<uint>();
            public readonly List<uint> OpenedRecords = new List<uint>();
            public readonly Queue<uint> NewDisks = new Queue<uint>();
            public int Drives = 2;
            public int Answer;
            public uint LastBlock, LastDeviceControlEntry;

            public Host(byte[] ram)
            {
                _ram = ram;
                Name = "Host";
            }

            public uint StartAddress => _start;

            public uint EndAddress => _end;

            public uint Size => _end - _start + 1;

            public ushort MemoryType { get; set; }

            public override void Reset() => _record = 0;

            public void SetAddressRange(uint startAddress, uint endAddress)
            {
                _start = startAddress;
                _end = endAddress;
            }

            public bool IsMappedAddress(uint address) => address >= _start && address <= _end;

            public byte ReadByte(uint address) => 0;

            public override byte PeekByte(uint address) => ReadByte(address);

            public void WriteByte(uint address, byte value)
            {
                _record = (_record << 8) | value;
                if (address != _end) return;
                HostFloppyRequest request = (HostFloppyRequest)Read(HostFloppyCallRecord.Request);
                Requests.Add(request);
                uint answer = unchecked((uint)Answer);
                if (request == HostFloppyRequest.Poll) answer = NewDisks.Count == 0 ? 0 : NewDisks.Dequeue();
                else if (request == HostFloppyRequest.Open)
                {
                    uint connector = Read(HostFloppyCallRecord.Connector);
                    OpenedConnectors.Add(connector);
                    OpenedRecords.Add(Read(HostFloppyCallRecord.Block));
                    answer = connector < Drives ? connector + 1 : 0;
                }
                else
                {
                    LastBlock = Read(HostFloppyCallRecord.Block);
                    LastDeviceControlEntry = Read(HostFloppyCallRecord.DeviceControlEntry);
                }
                for (int i = 0; i < 4; i++) _ram[_record + (uint)i] = (byte)(answer >> (24 - i * 8));
            }

            private uint Read(uint field)
            {
                uint value = 0;
                for (uint i = 0; i < 4; i++) value = (value << 8) | _ram[_record + field + i];
                return value;
            }
        }
    }
}
