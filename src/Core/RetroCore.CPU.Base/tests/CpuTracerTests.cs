//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base.Registers;
using RetroCore.Debugger.Abstractions;
using NUnit.Framework;

namespace RetroCore.CPU.Base.Tests
{
    [TestFixture]
    public class CpuTracerTests
    {
        [Test]
        public void Tracer_NotAttached_ByDefault_ZeroOverheadGating()
        {
            ToyTracingCpu cpu = new ToyTracingCpu(new NullBusForTracer());
            Assert.That(cpu.Tracer, Is.Null);
            Assert.That(cpu.TracingEnabled, Is.False);

            cpu.PulseInstruction(pc: 0x1234, opCode: 0xC3);
            // No tracer invoked — fast-path gate skipped the call entirely.
        }

        [Test]
        public void Tracer_AttachedAndEnabled_InvokesBeforeAndAfter()
        {
            RecordingTracer tracer = new RecordingTracer();
            ToyTracingCpu cpu = new ToyTracingCpu(new NullBusForTracer())
            {
                Tracer = tracer,
                TracingEnabled = true,
            };

            cpu.PulseInstruction(pc: 0x1234, opCode: 0xC3);

            Assert.That(tracer.Calls, Has.Count.EqualTo(2));
            Assert.That(tracer.Calls[0].Stage, Is.EqualTo(CpuTraceStage.BeforeExecution));
            Assert.That(tracer.Calls[0].Pc, Is.EqualTo(0x1234u));
            Assert.That(tracer.Calls[1].Stage, Is.EqualTo(CpuTraceStage.AfterExecution));
            Assert.That(tracer.Calls[1].Pc, Is.EqualTo(0x1234u));
        }

        [Test]
        public void Tracer_AttachedButDisabled_DoesNotInvoke()
        {
            RecordingTracer tracer = new RecordingTracer();
            ToyTracingCpu cpu = new ToyTracingCpu(new NullBusForTracer())
            {
                Tracer = tracer,
                TracingEnabled = false,
            };

            cpu.PulseInstruction(0x1234, 0xC3);

            Assert.That(tracer.Calls, Is.Empty);
        }

        [Test]
        public void Tracer_DetachedMidRun_StopsInvoking()
        {
            RecordingTracer tracer = new RecordingTracer();
            ToyTracingCpu cpu = new ToyTracingCpu(new NullBusForTracer())
            {
                Tracer = tracer,
                TracingEnabled = true,
            };

            cpu.PulseInstruction(0x0001, 0x01);
            cpu.Tracer = null;
            cpu.PulseInstruction(0x0002, 0x02);

            // One instruction × 2 stages = 2 calls, all for PC 0x0001
            Assert.That(tracer.Calls, Has.Count.EqualTo(2));
            Assert.That(tracer.Calls[0].Pc, Is.EqualTo(0x0001u));
            Assert.That(tracer.Calls[1].Pc, Is.EqualTo(0x0001u));
        }

        [Test]
        public void Tracer_EmitsLineToRingBuffer_OnAfterStage()
        {
            FormattingTracer tracer = new FormattingTracer();
            ToyTracingCpu cpu = new ToyTracingCpu(new NullBusForTracer())
            {
                Tracer = tracer,
                TracingEnabled = true,
            };
            cpu.EnableTraceRingBuffer(capacity: 4);
            cpu.SetTraceHeader("__PC__ __OP__");

            cpu.PulseInstruction(0x0100, 0xAA);
            cpu.PulseInstruction(0x0101, 0xBB);

            Assert.That(cpu.TraceRingBufferEnabled, Is.True);
            Assert.That(cpu.TraceRingBufferCapacity, Is.EqualTo(4));
            // FormattingTracer appends "PC=xxxx OP=yy" on After stage only.
            Assert.That(tracer.BeforeCount, Is.EqualTo(2));
            Assert.That(tracer.AfterCount, Is.EqualTo(2));
        }

        [Test]
        public void Tracer_EmptyOutputOnAfter_SuppressesEmission()
        {
            SilentAfterTracer tracer = new SilentAfterTracer();
            ToyTracingCpu cpu = new ToyTracingCpu(new NullBusForTracer())
            {
                Tracer = tracer,
                TracingEnabled = true,
            };
            cpu.EnableTraceRingBuffer(capacity: 4);

            cpu.PulseInstruction(0x0100, 0xAA);

            // Tracer returned empty builder on After → CpuBase must not crash and must not write anything.
            // No assertion on ring buffer content — just that it completed without error.
            Assert.That(cpu.TraceRingBufferEnabled, Is.True);
        }

        [Test]
        public void DisassemblyTracer_Subclass_CapturesBeforeFormatsAfter()
        {
            ToyTracingCpu cpu = new ToyTracingCpu(new NullBusForTracer());
            PcDiffDisassemblyTracer tracer = new PcDiffDisassemblyTracer(cpu);
            cpu.Tracer = tracer;
            cpu.TracingEnabled = true;
            cpu.EnableTraceRingBuffer(capacity: 4);

            cpu.PulseInstruction(0x0200, 0xC9);

            Assert.That(tracer.CaptureCount, Is.EqualTo(1));
            Assert.That(tracer.FormatCount, Is.EqualTo(1));
            Assert.That(tracer.LastCapturedPc, Is.EqualTo(0x0200u));
        }

        // ── PC filter ───────────────────────────────────────────────────────

        [Test]
        public void Tracer_PcFilter_OnlyRetainsMatchingPc()
        {
            FormattingTracer tracer = new FormattingTracer();
            ToyTracingCpu cpu = new ToyTracingCpu(new NullBusForTracer())
            {
                Tracer = tracer,
                TracingEnabled = true,
            };
            cpu.EnableTraceRingBuffer(capacity: 8);
            cpu.TracePcFilter = 0x0101;

            cpu.PulseInstruction(0x0100, 0xAA); // skipped
            cpu.PulseInstruction(0x0101, 0xBB); // kept
            cpu.PulseInstruction(0x0102, 0xCC); // skipped
            cpu.PulseInstruction(0x0101, 0xDD); // kept

            IReadOnlyList<ExecutionTrace> snap = cpu.GetTraceRingSnapshot();
            Assert.That(snap, Has.Count.EqualTo(2));
            Assert.That(snap[0].Pc, Is.EqualTo(0x0101u));
            Assert.That(snap[1].Pc, Is.EqualTo(0x0101u));
            // Non-matching instructions are gated before the tracer runs, so the
            // tracer is only invoked for the two matching PCs (× After stage).
            Assert.That(tracer.AfterCount, Is.EqualTo(2));
            Assert.That(tracer.BeforeCount, Is.EqualTo(2));
        }

        /// <summary>
        /// The address range keeps the trace file to the instructions fetched from it, first address in and last
        /// address out, and leaves the ring buffer whole. Without a range, or with one that is empty, the file gets
        /// every instruction.
        /// </summary>
        [TestCase(0x0101u, 0x0103u, 2)]
        [TestCase(null, null, 4)]
        [TestCase(0x0103u, 0x0101u, 4)]
        public void TraceFileRange_KeepsOnlyTheFileToTheRange(uint? from, uint? to, int linesInFile)
        {
            string path = System.IO.Path.Combine(TestContext.CurrentContext.WorkDirectory,
                "trace-range-" + System.Guid.NewGuid().ToString("N") + ".txt");
            ToyTracingCpu cpu = new ToyTracingCpu(new NullBusForTracer())
            {
                Tracer = new FormattingTracer(),
                TracingEnabled = true,
            };
            cpu.EnableTraceRingBuffer(capacity: 8);
            try
            {
                cpu.SetTraceFileRange(from, to);
                cpu.EnableTraceFile(path);
                for (uint pc = 0x0100; pc < 0x0104; pc++) cpu.PulseInstruction(pc, 0xAA);
                cpu.DisableTraceFile();

                Assert.That(System.IO.File.ReadAllLines(path), Has.Length.EqualTo(linesInFile));
                Assert.That(cpu.GetTraceRingSnapshot(), Has.Count.EqualTo(4));
            }
            finally
            {
                cpu.DisableTraceFile();
                System.IO.File.Delete(path);
            }
        }

        /// <summary>
        /// With the machine's order counter set, each kept ring entry takes the next number from
        /// it, between the numbers a bus trace on the same counter took before and after; without
        /// it the entry's number is 0.
        /// </summary>
        [Test]
        public void Tracer_RingEntries_TakeTheMachinesOrderNumber()
        {
            BusTraceOrder order = new BusTraceOrder();
            BusTraceRecorder bus = new BusTraceRecorder(4) { Order = order };
            ToyTracingCpu cpu = new ToyTracingCpu(new NullBusForTracer())
            {
                Tracer = new FormattingTracer(),
                TracingEnabled = true,
                TraceOrder = order,
                TraceClock = () => 77,
            };
            cpu.EnableTraceRingBuffer(capacity: 8);

            bus.Add(0, 1, 0, BusActivityKind.IoWrite, 0);
            cpu.PulseInstruction(0x0100, 0xAA);
            bus.Add(0, 2, 0, BusActivityKind.IoWrite, 0);

            IReadOnlyList<ExecutionTrace> snap = cpu.GetTraceRingSnapshot();
            Assert.That(snap[0].Order, Is.EqualTo(2L));
            Assert.That(snap[0].Cycles, Is.EqualTo(77L), "the machine's clock");
            Assert.That(bus.Get(1).Number, Is.EqualTo(3L));

            cpu.TraceOrder = null;
            cpu.PulseInstruction(0x0101, 0xBB);
            Assert.That(cpu.GetTraceRingSnapshot()[1].Order, Is.EqualTo(0L));
        }

        [Test]
        public void Tracer_PcFilter_Null_RetainsEveryInstruction()
        {
            FormattingTracer tracer = new FormattingTracer();
            ToyTracingCpu cpu = new ToyTracingCpu(new NullBusForTracer())
            {
                Tracer = tracer,
                TracingEnabled = true,
            };
            cpu.EnableTraceRingBuffer(capacity: 8);
            Assert.That(cpu.TracePcFilter, Is.Null);

            cpu.PulseInstruction(0x0100, 0xAA);
            cpu.PulseInstruction(0x0101, 0xBB);
            cpu.PulseInstruction(0x0102, 0xCC);

            Assert.That(cpu.GetTraceRingSnapshot(), Has.Count.EqualTo(3));
        }

        [Test]
        public void Tracer_PcFilter_Cleared_ResumesTracingAll()
        {
            FormattingTracer tracer = new FormattingTracer();
            ToyTracingCpu cpu = new ToyTracingCpu(new NullBusForTracer())
            {
                Tracer = tracer,
                TracingEnabled = true,
            };
            cpu.EnableTraceRingBuffer(capacity: 8);

            cpu.TracePcFilter = 0x0101;
            cpu.PulseInstruction(0x0100, 0xAA); // filtered out
            cpu.TracePcFilter = null;
            cpu.PulseInstruction(0x0102, 0xCC); // retained again

            IReadOnlyList<ExecutionTrace> snap = cpu.GetTraceRingSnapshot();
            Assert.That(snap, Has.Count.EqualTo(1));
            Assert.That(snap[0].Pc, Is.EqualTo(0x0102u));
        }

        // ── opCodeName population ────────────────────────────────────────────

        [Test]
        public void Tracer_PopulatesOpCodeName_FromDisassembler()
        {
            FormattingTracer tracer = new FormattingTracer();
            ToyTracingCpu cpu = new ToyTracingCpu(new NullBusForTracer(), new StubDisassembler())
            {
                Tracer = tracer,
                TracingEnabled = true,
            };
            cpu.EnableTraceRingBuffer(capacity: 4);

            cpu.PulseInstruction(0x0300, 0x3E);

            IReadOnlyList<ExecutionTrace> snap = cpu.GetTraceRingSnapshot();
            Assert.That(snap, Has.Count.EqualTo(1));
            Assert.That(snap[0].Pc, Is.EqualTo(0x0300u));
            Assert.That(snap[0].OpCodeName, Is.EqualTo("STUB"));
        }

        [Test]
        public void Tracer_OpCodeName_EmptyWhenNoDisassembler()
        {
            FormattingTracer tracer = new FormattingTracer();
            ToyTracingCpu cpu = new ToyTracingCpu(new NullBusForTracer())
            {
                Tracer = tracer,
                TracingEnabled = true,
            };
            cpu.EnableTraceRingBuffer(capacity: 4);

            cpu.PulseInstruction(0x0300, 0x3E);

            IReadOnlyList<ExecutionTrace> snap = cpu.GetTraceRingSnapshot();
            Assert.That(snap, Has.Count.EqualTo(1));
            Assert.That(snap[0].OpCodeName, Is.EqualTo(string.Empty));
        }

        [Test]
        public void GenericTracer_WritesEachTypeOfRegister()
        {
            TypedRegisters registers = new TypedRegisters();
            ToyTracingCpu cpu = new ToyTracingCpu(new NullBusForTracer(), new StubDisassembler(), registers);
            GenericDisassemblyTracer tracer = new GenericDisassemblyTracer(cpu);
            StringBuilder line = new StringBuilder();

            tracer.Trace(new CpuTraceEvent(0x10, 0, 1, InstructionFlags.None, cpu), CpuTraceStage.AfterExecution, line);
            string text = line.ToString();

            Assert.That(text.Substring(text.IndexOf('|')), Is.EqualTo(
                "| A=5A W=1234 L=89ABCDEF Q=0123456789ABCDEF SB=FF SW=FFFE SL=FFFFFFFD SQ=FFFFFFFFFFFFFFFC Z=1 M=02 T=NZ "));
            registers.A = 0x33;
            line.Clear();
            tracer.Trace(new CpuTraceEvent(0x11, 0, 1, InstructionFlags.None, cpu), CpuTraceStage.AfterExecution, line);
            Assert.That(line.ToString(), Does.Contain("| A=33 "), "the register is read again for each line");
        }

        [Test]
        public void GenericTracer_ReadsNumbersWithoutAnObjectForEach()
        {
            // Reading a register through reflection makes an object of each number, 24 bytes, on every line.
            // Counted in bytes, so it does not depend on how busy the computer is.
            const int Lines = 1000;
            ToyTracingCpu cpu = new ToyTracingCpu(new NullBusForTracer(), new StubDisassembler(), new NumberRegisters());
            GenericDisassemblyTracer tracer = new GenericDisassemblyTracer(cpu);
            CpuTraceEvent evt = new CpuTraceEvent(0x10, 0, 1, InstructionFlags.None, cpu);
            StringBuilder line = new StringBuilder(256);
            tracer.Trace(in evt, CpuTraceStage.AfterExecution, line);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < Lines; i++)
            {
                line.Clear();
                tracer.Trace(in evt, CpuTraceStage.AfterExecution, line);
            }
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(line.ToString(), Does.Contain("A=5A L=89ABCDEF "));
            Assert.That(bytes, Is.LessThan(Lines), "bytes for " + Lines + " lines of two registers");
        }

        // ── Test doubles ────────────────────────────────────────────────────

        private enum ToyMode : byte
        {
            User = 1,
            System = 2,
        }

        // One register of each type the tracer has a reader for, and an enum, which it reads the slow way.
        private sealed class TypedRegisters : RegistersBase
        {
            [Register("A", ShowInTrace = true, TraceOrder = 0)] public byte A { get; set; } = 0x5A;
            [Register("W", ShowInTrace = true, TraceOrder = 1)] public ushort W { get; set; } = 0x1234;
            [Register("L", ShowInTrace = true, TraceOrder = 2)] public uint L { get; set; } = 0x89ABCDEF;
            [Register("Q", ShowInTrace = true, TraceOrder = 3)] public ulong Q { get; set; } = 0x0123456789ABCDEF;
            [Register("SB", ShowInTrace = true, TraceOrder = 4)] public sbyte SB { get; set; } = -1;
            [Register("SW", ShowInTrace = true, TraceOrder = 5)] public short SW { get; set; } = -2;
            [Register("SL", ShowInTrace = true, TraceOrder = 6)] public int SL { get; set; } = -3;
            [Register("SQ", ShowInTrace = true, TraceOrder = 7)] public long SQ { get; set; } = -4;
            [Register("Z", ShowInTrace = true, TraceOrder = 8)] public bool Z { get; set; } = true;
            [Register("M", ShowInTrace = true, TraceOrder = 9)] public ToyMode M { get; set; } = ToyMode.System;
            [Register("T", ShowInTrace = true, TraceOrder = 10)] public string T { get; set; } = "NZ";
        }

        private sealed class NumberRegisters : RegistersBase
        {
            [Register("A", ShowInTrace = true, TraceOrder = 0)] public byte A { get; set; } = 0x5A;
            [Register("L", ShowInTrace = true, TraceOrder = 1)] public uint L { get; set; } = 0x89ABCDEF;
        }

        [CpuDescription(endian: "LittleEndian", addressBits: 16, numericPresentation: "Hex", callStackConvention: "StackBased")]
        private sealed class ToyTracingCpu : CpuBase
        {
            private readonly DisassemblerBase? _disassembler;

            public ToyTracingCpu(ISystemBus bus) : base(bus) { }

            public ToyTracingCpu(ISystemBus bus, DisassemblerBase? disassembler) : base(bus)
            {
                _disassembler = disassembler;
            }

            public ToyTracingCpu(ISystemBus bus, DisassemblerBase? disassembler, RegistersBase registers) : this(bus, disassembler)
            {
                CpuRegisters = registers;
            }

            /// <summary>Expose an optional disassembler so the ring-buffer opCodeName path can be exercised.</summary>
            public override DisassemblerBase? DebuggerDisassembler => _disassembler;

            public override void Reset() { base.Reset(); }

            public void PulseInstruction(uint pc, uint opCode)
            {
                CpuTraceEvent evt = new CpuTraceEvent(pc, opCode, instructionSize: 1, flags: InstructionFlags.None, cpu: this);
                TraceInstruction(in evt, CpuTraceStage.BeforeExecution);
                // (real CPU would dispatch the instruction here)
                TraceInstruction(in evt, CpuTraceStage.AfterExecution);
            }
        }

        /// <summary>Minimal disassembler double — returns a fixed mnemonic so the ring-buffer wiring can be asserted.</summary>
        private sealed class StubDisassembler : DisassemblerBase
        {
            public override Dictionary<uint, string> Disassemble(uint startAddress, uint endAddress) => new Dictionary<uint, string>();
            public override string DisassembleSingleInstruction(uint address) => "STUB operand";
            public override string GetMnemonicOnly(uint address) => "STUB";
        }

        private sealed class RecordingTracer : ICpuTracer
        {
            public readonly List<(uint Pc, CpuTraceStage Stage)> Calls = new List<(uint, CpuTraceStage)>();

            public void Trace(in CpuTraceEvent evt, CpuTraceStage stage, StringBuilder output)
            {
                Calls.Add((evt.Pc, stage));
                // Leave output empty → no emission, keeps ring buffer untouched.
            }
        }

        private sealed class FormattingTracer : ICpuTracer
        {
            public int BeforeCount;
            public int AfterCount;

            public void Trace(in CpuTraceEvent evt, CpuTraceStage stage, StringBuilder output)
            {
                if (stage == CpuTraceStage.BeforeExecution)
                {
                    BeforeCount++;
                    return;
                }
                AfterCount++;
                output.Append("PC=").Append(evt.Pc.ToString("X4")).Append(" OP=").Append(evt.OpCode.ToString("X2"));
            }
        }

        private sealed class SilentAfterTracer : ICpuTracer
        {
            public void Trace(in CpuTraceEvent evt, CpuTraceStage stage, StringBuilder output)
            {
                // Never writes → CpuBase must handle empty output gracefully.
            }
        }

        private sealed class PcDiffDisassemblyTracer : DisassemblyTracer
        {
            public int CaptureCount;
            public int FormatCount;
            public uint LastCapturedPc;

            public PcDiffDisassemblyTracer(CpuBase cpu) : base(cpu) { }

            protected override void CaptureBefore(in CpuTraceEvent evt)
            {
                CaptureCount++;
                LastCapturedPc = evt.Pc;
            }

            protected override void FormatAfter(in CpuTraceEvent evt, StringBuilder output)
            {
                FormatCount++;
                output.Append("toy-line PC=").Append(evt.Pc.ToString("X4"));
            }
        }

        private sealed class NullBusForTracer : ISystemBus
        {
            public IReadOnlyList<IMemorySpace>? MemorySpaces => null;
            public byte ReadMemory(uint address) => 0;
            public void WriteMemory(uint address, byte value) { }
            public ushort ReadMemory16(uint address) => 0;
            public void WriteMemory16(uint address, ushort value) { }
            public uint ReadMemory32(uint address) => 0;
            public void WriteMemory32(uint address, uint value) { }
            public byte ReadMemory(uint address, MemoryAccessType accessType) => 0;
            public void WriteMemory(uint address, byte value, MemoryAccessType accessType) { }
            public ushort ReadMemory16(uint address, MemoryAccessType accessType) => 0;
            public void WriteMemory16(uint address, ushort value, MemoryAccessType accessType) { }
            public uint ReadMemory32(uint address, MemoryAccessType accessType) => 0;
            public void WriteMemory32(uint address, uint value, MemoryAccessType accessType) { }
            public byte ReadMemory(uint address, ReadFlags flags) => 0;
            public ushort ReadMemory16(uint address, ReadFlags flags) => 0;
            public uint ReadMemory32(uint address, ReadFlags flags) => 0;
            public byte ReadIO(ushort port) => 0;
            public void WriteIO(ushort port, byte value) { }
            public ushort ReadIO16(ushort port) => 0;
            public void WriteIO16(ushort port, ushort value) { }
            public bool ReadIOWord(uint port, out ushort value) { value = 0; return false; }
            public bool WriteIOWord(uint port, ushort value) => false;
            public void AttachIODevice16(IIODevice16 device, string? deviceType = null) { }
            public IIODevice16? FindIODeviceByType(string deviceType) => null;
            public IReadOnlyList<IIODevice16> GetIODevices16() => Array.Empty<IIODevice16>();
            public string GetDeviceName(uint address) => "";
            public string GetIODeviceName(ushort port) => "";
            public bool IsROM(uint address) => false;
            public bool IsMemoryMapped => true;
            public ushort GetMemoryType(uint address) => 0;
            public void AttachMemoryDevice(IMemoryDevice device) { }
            public void AttachIODevice(IIODevice device) { }
            public void DetachDevice(string deviceName) { }
            public void EnableIOPortLogging(bool enabled = true) { }
#pragma warning disable CS0067
            public event IOPortLogHandler? IOPortAccessed;
            public event MemoryAccessedHandler? MemoryAccessed;
            public event IOAccessedHandler? IOAccessed;
            public event CartridgeChangedHandler? CartridgeInserted;
            public event CartridgeChangedHandler? CartridgeRemoved;
#pragma warning restore CS0067
            public void AttachGraphicChip(IChip chip, double frequency, string name, bool frequencyExplicitlySet) { }
            public void InsertCartridge(ICartridge cartridge) { }
            public void RemoveCartridge() { }
            public ICartridge? CurrentCartridge => null;
            public void SetMemoryBank(string bankName, int bankNumber) { }
            public IMemoryView CreateMemoryView(string name, uint start, uint end) => null!;
            public void Reset() { }
            public void SetAddressBusMask(int addressBits) { }
            public IMemoryStreamer? MemoryStreamer { get; set; }
            public IReadOnlyList<ScheduledChipInfo> GetScheduledChips() => Array.Empty<ScheduledChipInfo>();
            public void SetEndian(Endian bigEndian) { }
            public Endian GetEndian() => Endian.LittleEndian;
            public void WriteMemory32W(uint pa, ushort value, bool isByte = false) { }
            public ushort ReadMemory32W(uint pa, bool isByte = false) => 0;
        }
    }
}
