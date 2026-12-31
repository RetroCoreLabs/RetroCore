//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Cpu;
using RetroCore.Testing;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// What <see cref="SPARCCpu.WatchLogicalAccesses"/> tells of: the data an instruction is there for, by virtual
/// address, and not the instruction itself.
/// </summary>
[TestFixture]
public sealed class LogicalAccessWatchTests
{
    private const uint Program = 0x1000;
    private const uint Data = 0x2000;
    private const int BaseRegister = 1;
    private const int ValueRegister = 4;

    private TestBus _bus = null!;
    private SPARCCpu _cpu = null!;
    private LogicalAccessNotes _notes = null!;
    private WordPath? _path;

    /// <summary>
    /// A CPU in supervisor mode on a flat bus.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        _bus = new TestBus(0x10000);
        for (uint i = 0; i < 8; i++) _bus.WriteMemory(Data + i, (byte)(0xA0 + i));
        _cpu = new SPARCCpu(_bus, CpuLevel.CY7C601);
        _cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S;
        _notes = new LogicalAccessNotes();
        _path = null;
    }

    private string RunOne(uint instruction)
    {
        _bus.WriteInstruction(Program, instruction);
        _path?.SetInstruction(Program, instruction);
        Assert.That(_cpu.TryGotoAddress(Program, out _), Is.True);
        RegisterAccess.WriteReg(ref _cpu.State, BaseRegister, Data);
        RegisterAccess.WriteReg(ref _cpu.State, ValueRegister, 0x1122_3344);
        RegisterAccess.WriteReg(ref _cpu.State, ValueRegister + 1, 0x5566_7788);
        _cpu.ExecuteOne();
        return _notes.Take();
    }

    // [%g1+0] to or from %g4.
    private static uint Memory(int op3) => (3u << 30) | ((uint)ValueRegister << 25) | ((uint)op3 << 19) | ((uint)BaseRegister << 14) | (1u << 13);

    // On a machine with a data window the CPU loads and stores without asking the memory path. While the
    // data is watched it has to ask, and afterwards the window is back.
    [Test]
    public void ADataWindow_IsNotUsedWhileTheDataIsWatched()
    {
        uint[] words = new uint[8];
        words[0] = 0x0102_0304;
        uint[] keys = new uint[128];
        keys[0] = Data | 0x0B;
        DataWindow window = new DataWindow(keys, new int[128], keys, new int[128], words) { LoadsOpen = true, StoresOpen = true };
        _path = new WordPath(words);
        _cpu.State.MemoryPath = _path;
        _cpu.State.DataWindow = window;

        _cpu.WatchLogicalAccesses(_notes.Note);
        Assert.That(RunOne(Memory(0x00)), Is.EqualTo("R2000=01 R2001=02 R2002=03 R2003=04"));
        Assert.That(RunOne(Memory(0x04)), Is.EqualTo("W2000=11 W2001=22 W2002=33 W2003=44"));
        Assert.That(window.Loads + window.Stores, Is.Zero);

        _cpu.WatchLogicalAccesses(null);
        Assert.That(RunOne(Memory(0x00)), Is.Empty);
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, ValueRegister), Is.EqualTo(0x1122_3344u));
        RunOne(Memory(0x04));
        Assert.That(window.Loads, Is.EqualTo(1));
        Assert.That(window.Stores, Is.EqualTo(1));
    }

    // Program memory from the test bus, and eight words of data.
    private sealed class WordPath : ISparcMemoryPath
    {
        private readonly uint[] _words;
        private readonly uint[] _program = new uint[0x4000];

        public WordPath(uint[] words)
        {
            _words = words;
        }

        public bool Read(uint virtualAddress, AccessKind kind, int asi, int sizeBytes, out uint value, out TranslationFault fault)
        {
            fault = TranslationFault.None;
            value = kind == AccessKind.InstructionFetch ? _program[virtualAddress >> 2] : _words[(virtualAddress >> 2) & 7];
            return true;
        }

        public bool Write(uint virtualAddress, int asi, int sizeBytes, uint value, out TranslationFault fault)
        {
            fault = TranslationFault.None;
            _words[(virtualAddress >> 2) & 7] = value;
            return true;
        }

        public void SetInstruction(uint address, uint instruction) => _program[address >> 2] = instruction;

        public void UpdateCachesForDebugger(uint virtualAddress, uint physicalAddress, int space, byte value)
        {
        }

        public bool TryReadStoredForDebugger(uint physicalAddress, int space, out byte value)
        {
            value = 0;
            return false;
        }
    }

    private static uint MemoryInSpace(int op3, int asi) => (Memory(op3) & ~(1u << 13)) | ((uint)asi << 5);

    /// <summary>
    /// One instruction, watched and then no longer watched.
    /// </summary>
    /// <param name="op3">
    /// The op3 field of the load or store.
    /// </param>
    /// <param name="accesses">
    /// What is told, in order.
    /// </param>
    [TestCase(0x00, "R2000=A0 R2001=A1 R2002=A2 R2003=A3")]   // LD
    [TestCase(0x01, "R2000=A0")]   // LDUB
    [TestCase(0x02, "R2000=A0 R2001=A1")]   // LDUH
    [TestCase(0x03, "R2000=A0 R2001=A1 R2002=A2 R2003=A3 R2004=A4 R2005=A5 R2006=A6 R2007=A7")]   // LDD
    [TestCase(0x04, "W2000=11 W2001=22 W2002=33 W2003=44")]   // ST
    [TestCase(0x05, "W2000=44")]   // STB
    [TestCase(0x06, "W2000=33 W2001=44")]   // STH
    [TestCase(0x07, "W2000=11 W2001=22 W2002=33 W2003=44 W2004=55 W2005=66 W2006=77 W2007=88")]   // STD
    [TestCase(0x0D, "R2000=A0 W2000=FF")]   // LDSTUB
    [TestCase(0x0F, "R2000=A0 R2001=A1 R2002=A2 R2003=A3 W2000=11 W2001=22 W2002=33 W2003=44")]   // SWAP
    public void OneInstruction(int op3, string accesses)
    {
        Assert.That(_cpu.WatchLogicalAccesses(_notes.Note), Is.True);

        Assert.That(RunOne(Memory(op3)), Is.EqualTo(accesses));

        _cpu.WatchLogicalAccesses(null);
        Assert.That(RunOne(Memory(op3)), Is.Empty, "nothing is told after the end");
        Assert.That(_cpu.State.MemoryPath, Is.Null, "and nothing is left in the way to memory");
        Assert.That(_cpu.State.AsiRead, Is.Null);
        Assert.That(_cpu.State.AsiWrite, Is.Null);
    }

    /// <summary>
    /// The instructions that name an address space are told for the data spaces: that is how an operating system
    /// reaches the program's memory. In any other space the number is no address of the program.
    /// </summary>
    /// <param name="asi">
    /// The address space identifier.
    /// </param>
    /// <param name="read">
    /// What a load tells.
    /// </param>
    /// <param name="write">
    /// What a store tells.
    /// </param>
    [TestCase(0x0A, "R2000=A0", "W2000=44")]   // user data
    [TestCase(0x0B, "R2000=A0", "W2000=44")]   // supervisor data
    [TestCase(0x20, "", "")]   // the machine's own
    public void AnInstructionThatNamesItsSpace(int asi, string read, string write)
    {
        _cpu.State.AsiRead = (address, space, size) => _bus.ReadMemory(address);
        _cpu.State.AsiWrite = (address, space, size, value) => _bus.WriteMemory(address, (byte)value);
        _cpu.WatchLogicalAccesses(_notes.Note);

        Assert.That(RunOne(MemoryInSpace(0x11, asi)), Is.EqualTo(read), "LDUBA");
        Assert.That(RunOne(MemoryInSpace(0x15, asi)), Is.EqualTo(write), "STBA");
        Assert.That(_bus.ReadMemory(Data), Is.EqualTo(0x44));
    }

    /// <summary>
    /// A machine with a memory path of its own keeps it, and an access that faults is not told.
    /// </summary>
    [Test]
    public void TheMachinesOwnPath_IsUsed_AndAFaultIsNotTold()
    {
        FaultingPath path = new FaultingPath(_bus);
        _cpu.State.MemoryPath = path;
        _cpu.WatchLogicalAccesses(_notes.Note);

        Assert.That(RunOne(Memory(0x01)), Is.EqualTo("R2000=A0"), "LDUB");
        path.Faults = true;
        Assert.That(RunOne(Memory(0x01)), Is.Empty, "a load that faults");
        Assert.That(RunOne(Memory(0x05)), Is.Empty, "a store that faults");

        _cpu.WatchLogicalAccesses(null);
        Assert.That(_cpu.State.MemoryPath, Is.SameAs(path));
    }

    /// <summary>
    /// The accesses the bus does not tell of are told by physical address, beside the ones by virtual address or
    /// alone, and one that faults is not told.
    /// </summary>
    [Test]
    public void WhatTheBusDoesNotTell_IsToldByPhysicalAddress()
    {
        FaultingPath path = new FaultingPath(_bus);
        _cpu.State.MemoryPath = path;
        _cpu.State.Translator = new UpBy4000();
        LogicalAccessNotes cached = new LogicalAccessNotes();
        _cpu.WatchLogicalAccesses(_notes.Note);
        _cpu.WatchCachedAccesses(cached.Note);

        Assert.That(RunOne(Memory(0x01)), Is.EqualTo("R2000=A0"), "LDUB, virtual");
        Assert.That(cached.Take(), Is.EqualTo("R6000=A0"), "LDUB, physical");
        Assert.That(RunOne(Memory(0x07)), Is.EqualTo("W2000=11 W2001=22 W2002=33 W2003=44 W2004=55 W2005=66 W2006=77 W2007=88"), "STD, virtual");
        Assert.That(cached.Take(), Is.EqualTo("W6000=11 W6001=22 W6002=33 W6003=44 W6004=55 W6005=66 W6006=77 W6007=88"), "STD, physical");

        path.Faults = true;
        RunOne(Memory(0x01));
        // The trap has switched traps off, and a second one would then halt the CPU.
        _cpu.State.PSR |= CpuState.PSR_ET;
        RunOne(Memory(0x05));
        _cpu.State.PSR |= CpuState.PSR_ET;
        Assert.That(cached.Take(), Is.Empty, "accesses that fault");
        path.Faults = false;

        _cpu.WatchLogicalAccesses(null);
        Assert.That(RunOne(Memory(0x01)), Is.Empty);
        Assert.That(cached.Take(), Is.EqualTo("R6000=A0"), "the end of one does not end the other");

        _cpu.WatchCachedAccesses(null);
        RunOne(Memory(0x01));
        Assert.That(cached.Take(), Is.Empty);
        Assert.That(_cpu.State.MemoryPath, Is.SameAs(path), "nothing is left in the way to memory");
    }

    /// <summary>
    /// A load or store in a bypass space names the physical address itself.
    /// </summary>
    [Test]
    public void ABypassSpace_IsToldByItsAddress()
    {
        _cpu.State.MemoryPath = new FaultingPath(_bus);
        _cpu.State.AsiRead = (address, _, _) => _bus.ReadMemory(address);
        _cpu.State.AsiWrite = (address, _, _, value) => _bus.WriteMemory(address, (byte)value);
        _cpu.WatchCachedAccesses(_notes.Note);

        Assert.That(RunOne(MemoryInSpace(0x11, 0x20)), Is.EqualTo("R2000=A0"), "LDUBA");
        Assert.That(RunOne(MemoryInSpace(0x15, 0x20)), Is.EqualTo("W2000=44"), "STBA");
        Assert.That(RunOne(MemoryInSpace(0x11, 0x0E)), Is.Empty, "a space that is not memory");
    }

    /// <summary>
    /// With a translator the address told is the one before it.
    /// </summary>
    [Test]
    public void WithATranslator_TheAddressIsTheVirtualOne()
    {
        RetroCore.SystemBus.SystemBus physical = new RetroCore.SystemBus.MachineBuilder().Memory().Space(0, "OBMEM").Ram(0, 0xFFFF, "RAM").Build();
        physical.WritePhysical(Data + UpBy4000.Distance, 0, 0x99);
        physical.WritePhysical32(Program + UpBy4000.Distance, 0, Memory(0x01));
        _cpu.State.PhysicalBus = physical;
        _cpu.State.Translator = new UpBy4000();
        _cpu.WatchLogicalAccesses(_notes.Note);

        Assert.That(RunOne(Memory(0x01)), Is.EqualTo("R2000=99"));
    }

    /// <summary>
    /// A debugger that moves the PC moves the next PC with it: the instruction after the one it names runs next.
    /// </summary>
    [Test]
    public void Goto_SetsBothProgramCounters()
    {
        _cpu.State.Annulled = 1;

        Assert.That(_cpu.TryGotoAddress(0x3000, out string? error), Is.True, error);

        Assert.That(_cpu.State.PC, Is.EqualTo(0x3000));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x3004));
        Assert.That(_cpu.State.Annulled, Is.Zero, "the instruction there is not skipped");
        Assert.That(_cpu.TryGotoAddress(0x3002, out error), Is.False, "instructions stand on multiples of 4");
        Assert.That(error, Is.Not.Null);
    }

    private sealed class FaultingPath : ISparcMemoryPath
    {
        private readonly TestBus _bus;

        public FaultingPath(TestBus bus)
        {
            _bus = bus;
        }

        public bool Faults { get; set; }

        public bool Read(uint virtualAddress, AccessKind kind, int asi, int sizeBytes, out uint value, out TranslationFault fault)
        {
            bool answers = !Faults || kind == AccessKind.InstructionFetch;
            value = 0;
            for (uint i = 0; i < sizeBytes && answers; i++) value = (value << 8) | _bus.ReadMemory(virtualAddress + i);
            fault = answers ? TranslationFault.None : TranslationFault.PageFault;
            return answers;
        }

        public bool Write(uint virtualAddress, int asi, int sizeBytes, uint value, out TranslationFault fault)
        {
            fault = Faults ? TranslationFault.PageFault : TranslationFault.None;
            return !Faults;
        }

        public void UpdateCachesForDebugger(uint virtualAddress, uint physicalAddress, int space, byte value)
        {
            // No cache here.
        }
    }

    private sealed class UpBy4000 : IAddressTranslator
    {
        public const uint Distance = 0x4000;

        public event RetroCore.Abstractions.Bus.MemoryAccessedHandler? VirtualMemoryAccessed
        {
            add { }
            remove { }
        }

        public bool Translate(uint virtualAddr, AccessKind kind, int sideChannel, out uint physicalAddr, out int space, out TranslationFault fault)
        {
            physicalAddr = virtualAddr + Distance;
            space = 0;
            fault = TranslationFault.None;
            return true;
        }

        public bool TranslateAtContext(uint virtualAddr, AccessKind kind, int sideChannel, int contextOverride, out uint physicalAddr, out int space, out TranslationFault fault)
            => Translate(virtualAddr, kind, sideChannel, out physicalAddr, out space, out fault);

        public bool TestAddress(uint virtualAddr, AccessKind kind, int sideChannel, out uint physicalAddr, out int space, out TranslationFault fault)
            => Translate(virtualAddr, kind, sideChannel, out physicalAddr, out space, out fault);

        public void Flush(FlushScope scope, int context, uint virtualAddr)
        {
        }

        public void Reset()
        {
        }
    }
}
