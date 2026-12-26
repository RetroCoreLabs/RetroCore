//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Memory;
using RetroCore.Common;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Test386
{
    /// <summary>
    /// Runs the test386.asm CPU test ROM on the 80486 core with nothing but memory around it.
    /// </summary>
    /// <remarks>
    /// <para>test386.asm (github.com/barotto/test386.asm, GPL-3) tests "an 80386 or later" CPU:
    /// real mode, protected mode, paging and page faults, privilege changes, virtual-8086 mode,
    /// and in the 128 KB build task switching. Its README: the ROM sits at F0000 with a copy at
    /// FFFF0000 (64 KB build), or at E0000 and FFFE0000 (128 KB build); it writes each test's
    /// number to the POST port and, on an error, halts with that number showing; 0xFF means
    /// every test passed; test 0xEE prints arithmetic results that must match
    /// test386-EE-reference.txt line for line.</para>
    /// <para>The ROMs are not checked in. Build them with tests/Test386/build-test386.ps1, which
    /// puts them in %LOCALAPPDATA%\RetroCore\test386. Without them these tests fail and say
    /// so.</para>
    /// <para>Plan item 5c (src/docs/pcat386-boot-plan.md). Added 2026-11-10 at Ronny's
    /// request, to find the CPU's faults with a test suite rather than one operating-system
    /// crash at a time.</para>
    /// </remarks>
    [TestFixture]
    public class Test386RomTests
    {
        private const ushort PostPort = 0x190;
        private const ushort OutPort = 0xE9;

        // A full run takes well under this; a CPU stuck in a loop stops here.
        private const long MaxInstructions = 400_000_000;

        private const int TrailLength = 400;

        // An instruction run this many times in a row at the same CS:EIP ends the run: the
        // ROM is caught in a fault loop and will never post again.
        private const long RepeatLimit = 10000;

        private static readonly string RomFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RetroCore", "test386");

        [Test]
        public void Rom64K_RunsEveryTestToPost0xFF()
        {
            RunResult result = Run("test386.bin", 0xF0000u);

            AssertCompleted(result);
        }

        [Test]
        public void Rom128K_RunsEveryTestIncludingTaskSwitchingToPost0xFF()
        {
            RunResult result = Run("test386-128.bin", 0xE0000u);

            AssertCompleted(result);
        }

        [Test]
        public void Rom64K_ArithmeticResults_MatchTheReference()
        {
            RunResult result = Run("test386.bin", 0xF0000u);

            string referencePath = Path.Combine(RomFolder, "test386-EE-reference.txt");
            Assert.That(File.Exists(referencePath), Is.True, "missing " + referencePath + ": run tests/Test386/build-test386.ps1");
            string[] expected = File.ReadAllLines(referencePath);
            string[] actual = result.Output.Replace("\r", string.Empty).Split('\n');

            int compared = Math.Min(expected.Length, actual.Length);
            int mismatches = 0;
            StringBuilder report = new StringBuilder();
            for (int i = 0; i < compared; i++)
            {
                if (!string.Equals(expected[i], actual[i], StringComparison.Ordinal))
                {
                    mismatches++;
                    if (mismatches <= 40)
                    {
                        report.Append("line ").Append(i + 1).Append('\n')
                            .Append("  expected: ").Append(expected[i]).Append('\n')
                            .Append("  actual:   ").Append(actual[i]).Append('\n');
                    }
                }
            }

            Assert.That(mismatches, Is.EqualTo(0), mismatches + " lines differ from the reference (first 40 shown):\n" + report);
            Assert.That(actual.Length, Is.GreaterThanOrEqualTo(expected.Length), "the output stops early at line " + actual.Length + " of " + expected.Length + "; last POST " + result.LastPost.ToString("X2"));
        }

        private static void AssertCompleted(RunResult result)
        {
            Assert.That(result.StrayAccesses, Is.Empty, "accesses outside RAM and the ROM: " + string.Join(", ", result.StrayAccesses));
            Assert.That(result.LastPost, Is.EqualTo(0xFF),
                "stopped in test " + result.LastPost.ToString("X2") + " (" + result.StopReason + ") at CS:EIP "
                + result.Cs.ToString("X4") + ":" + result.Eip.ToString("X8")
                + "; POST codes seen: " + result.PostTrail
                + "; last instructions (CS:EIP, oldest first): " + result.Trail
                + "; last CPU log lines: " + result.CpuLog);
        }

        private static RunResult Run(string romName, uint romBase)
        {
            string romPath = Path.Combine(RomFolder, romName);
            Assert.That(File.Exists(romPath), Is.True, "missing " + romPath + ": run tests/Test386/build-test386.ps1");
            byte[] rom = File.ReadAllBytes(romPath);

            Test386Bus bus = new Test386Bus(rom, romBase);
            Cpu8086 cpu = new Cpu8086(bus, CpuLevel.Intel80486);
            cpu.Reset();

            ref CpuState8086 s = ref cpu.Registers.State;
            string stopReason = "ran out of its instruction budget";

            // The CPU logs each fault it delivers; the last lines say which exception sent the
            // ROM to its error routine. The logger is global, so its settings go back afterwards.
            CpuLogTail logTail = new CpuLogTail();
            Logger.LogLevel savedLevel = Logger.GetLogLevel();
            Logger.LogDestination savedDestination = Logger.GetDestination();
            Logger.SetLogLevel(Logger.LogLevel.CPU);
            Logger.SetDestination(Logger.LogDestination.Event);
            Logger.OnLogDebugMessage += logTail.Add;
            try
            {
                RunLoop(cpu, ref s, ref stopReason, out string trailText);
                return new RunResult
                {
                    Trail = trailText,
                    LastPost = bus.LastPost,
                    PostTrail = bus.PostTrail.ToString(),
                    Output = bus.Output.ToString(),
                    StrayAccesses = bus.StrayAccesses,
                    StopReason = stopReason,
                    Cs = s.CS,
                    Eip = s.EIP,
                    CpuLog = logTail.ToString(),
                };
            }
            finally
            {
                Logger.OnLogDebugMessage -= logTail.Add;
                Logger.SetDestination(savedDestination);
                Logger.SetLogLevel(savedLevel);
            }
        }

        private static void RunLoop(Cpu8086 cpu, ref CpuState8086 s, ref string stopReason, out string trailText)
        {
            // The last instructions run, as CS:EIP, so a failure shows how the ROM reached its
            // error routine; look each EIP up in the .lst file next to the ROM. An address equal
            // to the one before it is not recorded again, so an instruction that faults back
            // onto itself (a HLT in ring 3 inside the error routine) does not push the path
            // that led there out of the trail.
            ushort[] trailCs = new ushort[TrailLength];
            uint[] trailEip = new uint[TrailLength];
            long executed = 0;
            long repeats = 0;
            for (long i = 0; i < MaxInstructions; i++)
            {
                int last = (int)((executed + TrailLength - 1) % TrailLength);
                // A REP string instruction runs one repetition per ExecuteOne call and stays on
                // the same CS:EIP until it is done (CpuState8086.RepContinuing); those calls are
                // one instruction, not an instruction faulting back onto itself.
                if (s.RepContinuing)
                {
                    // Not recorded and not counted as a repeat.
                }
                else if (executed > 0 && trailCs[last] == s.CS && trailEip[last] == s.EIP)
                {
                    repeats++;
                    if (repeats >= RepeatLimit)
                    {
                        stopReason = "stuck on one instruction";
                        break;
                    }
                }
                else
                {
                    repeats = 0;
                    trailCs[executed % TrailLength] = s.CS;
                    trailEip[executed % TrailLength] = s.EIP;
                    executed++;
                }
                cpu.ExecuteOne();
                if (s.Shutdown)
                {
                    stopReason = "CPU shutdown (triple fault)";
                    break;
                }
                if (s.Halted && !s.IF)
                {
                    stopReason = "HLT with interrupts off";
                    break;
                }
            }

            StringBuilder trail = new StringBuilder();
            long first = executed > TrailLength ? executed - TrailLength : 0;
            for (long i = first; i < executed; i++)
            {
                int k = (int)(i % TrailLength);
                trail.Append(trailCs[k].ToString("X4")).Append(':').Append(trailEip[k].ToString("X8")).Append(' ');
            }

            trailText = trail.ToString();
        }

        private sealed class RunResult
        {
            public byte LastPost;
            public string PostTrail = string.Empty;
            public string Output = string.Empty;
            public List<string> StrayAccesses = new List<string>();
            public string StopReason = string.Empty;
            public string Trail = string.Empty;
            public ushort Cs;
            public uint Eip;
            public string CpuLog = string.Empty;
        }

        /// <summary>
        /// The last CPU log lines, kept in a small ring.
        /// </summary>
        private sealed class CpuLogTail
        {
            private const int Length = 8;

            private readonly string[] _lines = new string[Length];
            private int _count;

            public void Add(Logger.CoreLogMessage message)
            {
                _lines[_count % Length] = message.LogMessage;
                _count++;
            }

            public override string ToString()
            {
                StringBuilder text = new StringBuilder();
                int first = _count > Length ? _count - Length : 0;
                for (int i = first; i < _count; i++)
                {
                    text.Append(_lines[i % Length]).Append(" | ");
                }
                return text.ToString();
            }
        }

        /// <summary>
        /// 1 MB of RAM, the ROM read-only at its base and again at the top of the 4 GB address
        /// space, the POST port and the text output port; nothing else.
        /// </summary>
        /// <remarks>
        /// An access anywhere else reads FF and is recorded, rather than wrapped into RAM as the
        /// general test bus does, so a wrong address shows up instead of hitting some RAM byte.
        /// </remarks>
        private sealed class Test386Bus : ISystemBus
        {
            private const uint RamSize = 0x100000;

            private readonly byte[] _ram = new byte[RamSize];
            private readonly byte[] _rom;
            private readonly uint _romBase;
            private readonly uint _romHighBase;
            private Endian _endian = Endian.LittleEndian;

            public Test386Bus(byte[] rom, uint romBase)
            {
                _rom = rom;
                _romBase = romBase;
                _romHighBase = (uint)(0x1_0000_0000L - rom.Length);
            }

#pragma warning disable CS0067
            public event IOPortLogHandler? IOPortAccessed;
            public event MemoryAccessedHandler? MemoryAccessed;
            public event IOAccessedHandler? IOAccessed;
            public event CartridgeChangedHandler? CartridgeInserted;
            public event CartridgeChangedHandler? CartridgeRemoved;
#pragma warning restore CS0067

            public byte LastPost { get; private set; }

            public StringBuilder PostTrail { get; } = new StringBuilder();

            public StringBuilder Output { get; } = new StringBuilder();

            public List<string> StrayAccesses { get; } = new List<string>();

            public IReadOnlyList<IMemorySpace>? MemorySpaces => null;

            public bool IsMemoryMapped => true;

            public IMemoryStreamer? MemoryStreamer { get; set; }

            public ICartridge? CurrentCartridge => null;

            public byte ReadMemory(uint address)
            {
                if (address >= _romHighBase)
                {
                    return _rom[address - _romHighBase];
                }
                if (address >= _romBase && address < _romBase + _rom.Length)
                {
                    return _rom[address - _romBase];
                }
                if (address < RamSize)
                {
                    return _ram[address];
                }
                Stray("read", address);
                return 0xFF;
            }

            public void WriteMemory(uint address, byte value)
            {
                if (address >= _romBase && address < _romBase + _rom.Length)
                {
                    return;   // ROM: the write goes nowhere
                }
                if (address < RamSize)
                {
                    _ram[address] = value;
                    return;
                }
                Stray("write", address);
            }

            public ushort ReadMemory16(uint address) => (ushort)(ReadMemory(address) | (ReadMemory(address + 1) << 8));

            public void WriteMemory16(uint address, ushort value)
            {
                WriteMemory(address, (byte)value);
                WriteMemory(address + 1, (byte)(value >> 8));
            }

            public uint ReadMemory32(uint address) => (uint)(ReadMemory16(address) | (ReadMemory16(address + 2) << 16));

            public void WriteMemory32(uint address, uint value)
            {
                WriteMemory16(address, (ushort)value);
                WriteMemory16(address + 2, (ushort)(value >> 16));
            }

            public byte ReadMemory(uint address, MemoryAccessType accessType) => ReadMemory(address);
            public void WriteMemory(uint address, byte value, MemoryAccessType accessType) => WriteMemory(address, value);
            public ushort ReadMemory16(uint address, MemoryAccessType accessType) => ReadMemory16(address);
            public void WriteMemory16(uint address, ushort value, MemoryAccessType accessType) => WriteMemory16(address, value);
            public uint ReadMemory32(uint address, MemoryAccessType accessType) => ReadMemory32(address);
            public void WriteMemory32(uint address, uint value, MemoryAccessType accessType) => WriteMemory32(address, value);
            public byte ReadMemory(uint address, ReadFlags flags) => ReadMemory(address);
            public ushort ReadMemory16(uint address, ReadFlags flags) => ReadMemory16(address);
            public uint ReadMemory32(uint address, ReadFlags flags) => ReadMemory32(address);

            public byte ReadIO(ushort port) => 0xFF;

            public void WriteIO(ushort port, byte value)
            {
                if (port == PostPort)
                {
                    LastPost = value;
                    PostTrail.Append(value.ToString("X2")).Append(' ');
                }
                else if (port == OutPort)
                {
                    Output.Append((char)value);
                }
            }

            public ushort ReadIO16(ushort port) => 0xFFFF;

            public void WriteIO16(ushort port, ushort value)
            {
                WriteIO(port, (byte)value);
                WriteIO((ushort)(port + 1), (byte)(value >> 8));
            }

            public bool ReadIOWord(uint port, out ushort value)
            {
                value = 0;
                return false;
            }

            public bool WriteIOWord(uint port, ushort value) => false;
            public void AttachIODevice16(IIODevice16 device, string? deviceType = null) { }
            public IIODevice16? FindIODeviceByType(string deviceType) => null;
            public IReadOnlyList<IIODevice16> GetIODevices16() => Array.Empty<IIODevice16>();
            public string GetDeviceName(uint address) => "test386";
            public string GetIODeviceName(ushort port) => string.Empty;
            public bool IsROM(uint address) => address >= _romHighBase || (address >= _romBase && address < _romBase + _rom.Length);
            public ushort GetMemoryType(uint address) => 0;
            public void AttachMemoryDevice(IMemoryDevice device) { }
            public void AttachIODevice(IIODevice device) { }
            public void DetachDevice(string deviceName) { }
            public void EnableIOPortLogging(bool enabled = true) { }
            public void AttachGraphicChip(IChip chip, double frequency, string name, bool frequencyExplicitlySet) { }
            public void InsertCartridge(ICartridge cartridge) { }
            public void RemoveCartridge() { }
            public void SetMemoryBank(string bankName, int bankNumber) { }
            public IMemoryView CreateMemoryView(string name, uint start, uint end) => null!;
            public void Reset() { }
            public void SetAddressBusMask(int addressBits) { }
            public IReadOnlyList<ScheduledChipInfo> GetScheduledChips() => Array.Empty<ScheduledChipInfo>();
            public void SetEndian(Endian endian) { _endian = endian; }
            public Endian GetEndian() => _endian;
            public void WriteMemory32W(uint pa, ushort value, bool isByte = false) => WriteMemory16(pa, value);
            public ushort ReadMemory32W(uint pa, bool isByte = false) => ReadMemory16(pa);

            private void Stray(string kind, uint address)
            {
                if (StrayAccesses.Count < 20)
                {
                    StrayAccesses.Add(kind + " " + address.ToString("X8"));
                }
            }
        }
    }
}
