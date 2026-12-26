//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Cpu;
using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests
{
    /// <summary>
    /// Verifies the Option-E MMU plug-in routing added to
    /// <see cref="MemoryAccess"/>: when <c>CpuState.Translator</c> is non-null
    /// and <c>PhysicalBus</c> is set, every load / store / instruction-fetch
    /// goes through the translator with the SPARC ASI as the side channel,
    /// and faults route into a Data Access Exception trap.
    /// </summary>
    /// <remarks>
    /// Default-null Translator must not change behaviour — the 940 existing
    /// SPARC tests exercise the flat-bus path and stay green.
    /// </remarks>
    [TestFixture]
    public class MmuPluginRoutingTests
    {
        /// <summary>Stub translator that records every Translate call and returns a fixed PA + space.</summary>
        private sealed class RecordingTranslator : IAddressTranslator
        {
            public sealed record Call(uint Va, AccessKind Kind, int Asi);

            public readonly List<Call> Calls = new();
            public uint PhysicalAddressBase;
#pragma warning disable CS0649 // Space is settable from outside; stub default of 0 is intentional.
            public int Space;
#pragma warning restore CS0649
            public TranslationFault FaultToReturn = TranslationFault.None;
            public bool ReturnFault;

#pragma warning disable CS0067 // Translator does not raise virtual watchpoints in this stub
            public event MemoryAccessedHandler? VirtualMemoryAccessed;
#pragma warning restore CS0067

            public bool Translate(uint virtualAddr, AccessKind kind, int sideChannel,
                out uint physicalAddr, out int space, out TranslationFault fault)
            {
                Calls.Add(new Call(virtualAddr, kind, sideChannel));
                if (ReturnFault)
                {
                    physicalAddr = 0;
                    space = 0;
                    fault = FaultToReturn;
                    return false;
                }
                physicalAddr = PhysicalAddressBase + virtualAddr;
                space = Space;
                fault = TranslationFault.None;
                return true;
            }

            public bool TranslateAtContext(uint virtualAddr, AccessKind kind, int sideChannel, int contextOverride,
                out uint physicalAddr, out int space, out TranslationFault fault)
                => Translate(virtualAddr, kind, sideChannel, out physicalAddr, out space, out fault);

            public bool TestAddress(uint virtualAddr, AccessKind kind, int sideChannel,
                out uint physicalAddr, out int space, out TranslationFault fault)
                => Translate(virtualAddr, kind, sideChannel, out physicalAddr, out space, out fault);

            public void Flush(FlushScope scope, int context, uint virtualAddr) { }
            public void Reset() => Calls.Clear();
        }

        // ── Default-null path: zero regression on the flat-bus surface ──

        [Test]
        public void NullTranslator_FlatBusPath_ReadsAndWritesGoStraightToBus()
        {
            TestBus bus = new TestBus(0x10000);
            SPARCCpu cpu = new SPARCCpu(bus, CpuLevel.MB86900);

            bus.WriteMemory(0x100, 0x42);
            Assert.That(cpu.State.Translator, Is.Null, "default-null Translator");
            Assert.That(cpu.State.PhysicalBus, Is.Null, "default-null PhysicalBus");

            // ReadByte goes through cpu.Bus.ReadMemory directly — no translator route.
            byte b = MemoryAccess.ReadByte(ref cpu.State, 0x100);
            Assert.That(b, Is.EqualTo((byte)0x42));
        }

        // ── Translator-routed path ──────────────────────────────────────

        [Test]
        public void Translator_RoutesReadByte_ToPhysicalBus_UsingAsi()
        {
            RetroCore.SystemBus.SystemBus physical =
                new RetroCore.SystemBus.MachineBuilder()
                    .Memory().Space(0, "OBMEM").Ram(0x0000, 0xFFFF, "phys RAM")
                    .Build();
            physical.WritePhysical(0x200, 0, 0x99);

            TestBus virtBus = new TestBus(0x10000);
            SPARCCpu cpu = new SPARCCpu(virtBus, CpuLevel.MB86900);
            RecordingTranslator t = new RecordingTranslator { PhysicalAddressBase = 0x100 };
            cpu.State.Translator = t;
            cpu.State.PhysicalBus = physical;

            // VA 0x100 → PA 0x200 (PhysicalAddressBase + VA).
            byte b = MemoryAccess.ReadByte(ref cpu.State, 0x100);

            Assert.That(b, Is.EqualTo((byte)0x99), "read must come from PhysicalBus at the translated PA");
            Assert.That(t.Calls, Has.Count.EqualTo(1));
            Assert.That(t.Calls[0].Va, Is.EqualTo(0x100u));
            Assert.That(t.Calls[0].Kind, Is.EqualTo(AccessKind.Read));
            Assert.That(t.Calls[0].Asi, Is.EqualTo(0x0B),
                "supervisor-data ASI must be the side-channel value at the translator");
        }

        [Test]
        public void Translator_RoutesWriteWord_ToPhysicalBus()
        {
            RetroCore.SystemBus.SystemBus physical =
                new RetroCore.SystemBus.MachineBuilder()
                    .Memory().Space(0, "OBMEM").Ram(0x0000, 0xFFFF, "phys RAM")
                    .Build();

            TestBus virtBus = new TestBus(0x10000);
            SPARCCpu cpu = new SPARCCpu(virtBus, CpuLevel.MB86900);
            RecordingTranslator t = new RecordingTranslator { PhysicalAddressBase = 0x100 };
            cpu.State.Translator = t;
            cpu.State.PhysicalBus = physical;

            MemoryAccess.WriteWord(ref cpu.State, 0x100, 0xDEAD_BEEF);

            Assert.That(physical.ReadPhysical32(0x200, 0), Is.EqualTo(0xDEAD_BEEFu));
            Assert.That(t.Calls[0].Kind, Is.EqualTo(AccessKind.Write));
        }

        [Test]
        public void Translator_RoutesInstructionFetch_WithInstructionAsi()
        {
            RetroCore.SystemBus.SystemBus physical =
                new RetroCore.SystemBus.MachineBuilder()
                    .Memory().Space(0, "OBMEM").Ram(0x0000, 0xFFFF, "phys RAM")
                    .Build();
            // SPARC NOP — sethi 0, %g0 — at PA 0x300 (PhysicalBase 0x100 + VA 0x200).
            physical.WritePhysical32(0x300, 0, 0x0100_0000);

            TestBus virtBus = new TestBus(0x10000);
            SPARCCpu cpu = new SPARCCpu(virtBus, CpuLevel.MB86900);
            RecordingTranslator t = new RecordingTranslator { PhysicalAddressBase = 0x100 };
            cpu.State.Translator = t;
            cpu.State.PhysicalBus = physical;
            cpu.State.PC = 0x200;

            uint opcode = MemoryAccess.FetchInstruction(ref cpu.State);

            Assert.That(opcode, Is.EqualTo(0x0100_0000u), "fetched word must come from physical bus");
            Assert.That(t.Calls, Has.Count.EqualTo(1));
            Assert.That(t.Calls[0].Kind, Is.EqualTo(AccessKind.InstructionFetch));
            Assert.That(t.Calls[0].Asi, Is.EqualTo(0x09),
                "supervisor-instruction ASI must surface as the translator side-channel");
        }

        [Test]
        public void TranslatorFault_OnDataRead_TriggersTrap_AndReturnsZero()
        {
            RetroCore.SystemBus.SystemBus physical =
                new RetroCore.SystemBus.MachineBuilder()
                    .Memory().Space(0, "OBMEM").Ram(0x0000, 0xFFFF, "phys RAM")
                    .Build();

            TestBus virtBus = new TestBus(0x10000);
            SPARCCpu cpu = new SPARCCpu(virtBus, CpuLevel.MB86900);
            RecordingTranslator t = new RecordingTranslator
            {
                ReturnFault = true,
                FaultToReturn = TranslationFault.PageFault,
            };
            cpu.State.Translator = t;
            cpu.State.PhysicalBus = physical;
            cpu.State.PSR |= CpuState.PSR_ET;   // traps enabled
            cpu.State.PC = 0x4000;
            cpu.State.NPC = 0x4004;

            byte b = MemoryAccess.ReadByte(ref cpu.State, 0x100);

            Assert.That(b, Is.EqualTo((byte)0), "faulted read must return zero sentinel");
            Assert.That(cpu.State.PSR & CpuState.PSR_ET, Is.EqualTo(0u),
                "Data Access Exception trap must clear ET (traps now disabled)");
            // TBR's TT field must be TT_DATA_ACCESS_EXCEPTION (0x09).
            uint tt = (cpu.State.TBR >> 4) & 0xFF;
            Assert.That(tt, Is.EqualTo((uint)0x09));
        }

        [Test]
        public void Translator_DefaultRamRouted_RetiresOneInstruction_NonRegression()
        {
            // End-to-end smoke: a one-to-one identity translator wired against
            // a flat RAM bus. The CPU should execute a NOP cleanly without
            // hitting the fault path. Proves the new routing doesn't break
            // a real ExecuteOne cycle.
            RetroCore.SystemBus.SystemBus physical =
                new RetroCore.SystemBus.MachineBuilder()
                    .Memory().Space(0, "OBMEM").Ram(0x0000, 0xFFFF, "phys RAM")
                    .Build();
            physical.WritePhysical32(0x1000, 0, 0x0100_0000); // SPARC NOP
            physical.WritePhysical32(0x1004, 0, 0x0100_0000);

            TestBus virtBus = new TestBus(0x10000);
            SPARCCpu cpu = new SPARCCpu(virtBus, CpuLevel.MB86900);
            RecordingTranslator t = new RecordingTranslator { PhysicalAddressBase = 0 };
            cpu.State.Translator = t;
            cpu.State.PhysicalBus = physical;
            cpu.State.PC = 0x1000;
            cpu.State.NPC = 0x1004;
            cpu.State.PSR |= CpuState.PSR_ET;

            cpu.ExecuteOne();

            Assert.That(cpu.State.PC, Is.EqualTo(0x1004u), "PC must advance past the NOP");
            // At least one translator hit recorded (the instruction fetch).
            Assert.That(t.Calls, Is.Not.Empty);
        }

        // ── Cold-path debugger read/write (ReadByteForDebugger / WriteByteForDebugger) ──
        // These mirror the execution data path's ASI selection but go through the COLD verb
        // (TranslateAtContext) and must NOT trap, NOT mutate live CPU state, and return the
        // 0xFF sentinel on a fault — the contract on CpuBase.ReadByteForDebugger.

        [Test]
        public void ReadByteForDebugger_Translator_RoutesToPhysicalBus_WithSupervisorDataAsi()
        {
            RetroCore.SystemBus.SystemBus physical =
                new RetroCore.SystemBus.MachineBuilder()
                    .Memory().Space(0, "OBMEM").Ram(0x0000, 0xFFFF, "phys RAM")
                    .Build();
            physical.WritePhysical(0x200, 0, 0x99);

            TestBus virtBus = new TestBus(0x10000);
            SPARCCpu cpu = new SPARCCpu(virtBus, CpuLevel.MB86900);
            RecordingTranslator t = new RecordingTranslator { PhysicalAddressBase = 0x100 };
            cpu.State.Translator = t;
            cpu.State.PhysicalBus = physical;

            // VA 0x100 → PA 0x200 (PhysicalAddressBase + VA).
            byte b = cpu.ReadByteForDebugger(0x100);

            Assert.That(b, Is.EqualTo((byte)0x99), "debugger read must come from PhysicalBus at the translated PA");
            Assert.That(t.Calls, Has.Count.EqualTo(1));
            Assert.That(t.Calls[0].Kind, Is.EqualTo(AccessKind.Read));
            Assert.That(t.Calls[0].Asi, Is.EqualTo(0x0B),
                "supervisor-data ASI (PSR.S set after reset) must be the side-channel at the translator");
        }

        [Test]
        public void ReadByteForDebugger_Translator_PeeksAndNeverReachesTheUnmappedHandler()
        {
            // A debugger look must be a peek (BUGS.md "SPARC debugger reads through the MMU"):
            // an address nobody claims must give the space's default byte, not call the
            // space's unmapped handler, which on the Sun-4 machines latches a fault or throws.
            RetroCore.SystemBus.SystemBus physical =
                new RetroCore.SystemBus.MachineBuilder()
                    .Memory().Space(0, "OBMEM").Ram(0x0000, 0x0FFF, "phys RAM")
                    .Build();
            int handlerCalls = 0;
            physical.SetSpaceUnmappedAccessHandler(0, (uint pa, int sp, bool isRead) =>
            {
                handlerCalls++;
                throw new System.InvalidOperationException("bus error");
            }, defaultByte: 0xEE);

            SPARCCpu cpu = new SPARCCpu(new TestBus(0x10000), CpuLevel.MB86900);
            cpu.State.Translator = new RecordingTranslator { PhysicalAddressBase = 0 };
            cpu.State.PhysicalBus = physical;

            Assert.That(cpu.ReadByteForDebugger(0x8000), Is.EqualTo((byte)0xEE));
            Assert.That(handlerCalls, Is.EqualTo(0));
        }

        [Test]
        public void ReadByteForDebugger_NullTranslator_ReadsFlatBus()
        {
            TestBus bus = new TestBus(0x10000);
            SPARCCpu cpu = new SPARCCpu(bus, CpuLevel.MB86900);
            bus.WriteMemory(0x100, 0x42);

            Assert.That(cpu.State.Translator, Is.Null);
            // No translator → flat-bus read, byte-for-byte the CpuBase default.
            Assert.That(cpu.ReadByteForDebugger(0x100), Is.EqualTo((byte)0x42));
        }

        [Test]
        public void ReadByteForDebugger_OnFault_ReturnsFF_AndNeverTraps()
        {
            RetroCore.SystemBus.SystemBus physical =
                new RetroCore.SystemBus.MachineBuilder()
                    .Memory().Space(0, "OBMEM").Ram(0x0000, 0xFFFF, "phys RAM")
                    .Build();

            TestBus virtBus = new TestBus(0x10000);
            SPARCCpu cpu = new SPARCCpu(virtBus, CpuLevel.MB86900);
            RecordingTranslator t = new RecordingTranslator
            {
                ReturnFault = true,
                FaultToReturn = TranslationFault.PageFault,
            };
            cpu.State.Translator = t;
            cpu.State.PhysicalBus = physical;
            cpu.State.PSR |= CpuState.PSR_ET; // traps enabled — must stay enabled (no trap taken)
            uint tbrBefore = cpu.State.TBR;

            byte b = cpu.ReadByteForDebugger(0x100);

            Assert.That(b, Is.EqualTo((byte)0xFF), "faulted debugger read must return the 0xFF sentinel");
            // DECISIVE cold-path proof: unlike MemoryAccess.ReadByte (which raises a Data Access
            // Exception, clearing ET and writing TBR), the cold debugger read perturbs nothing.
            Assert.That(cpu.State.PSR & CpuState.PSR_ET, Is.EqualTo(CpuState.PSR_ET),
                "cold debugger read must NOT take a trap (ET must remain set)");
            Assert.That(cpu.State.TBR, Is.EqualTo(tbrBefore), "cold debugger read must NOT touch TBR");
        }

        [Test]
        public void ReadByteForDebugger_DoesNotMutateActiveAsi()
        {
            RetroCore.SystemBus.SystemBus physical =
                new RetroCore.SystemBus.MachineBuilder()
                    .Memory().Space(0, "OBMEM").Ram(0x0000, 0xFFFF, "phys RAM")
                    .Build();
            physical.WritePhysical(0x200, 0, 0x5A);

            TestBus virtBus = new TestBus(0x10000);
            SPARCCpu cpu = new SPARCCpu(virtBus, CpuLevel.MB86900);
            RecordingTranslator t = new RecordingTranslator { PhysicalAddressBase = 0x100 };
            cpu.State.Translator = t;
            cpu.State.PhysicalBus = physical;
            cpu.State.ActiveASI = 0x55; // sentinel — the cold read must leave this untouched

            cpu.ReadByteForDebugger(0x100);

            Assert.That(cpu.State.ActiveASI, Is.EqualTo(0x55),
                "cold debugger read must compute its ASI locally and never write CpuState.ActiveASI");
        }

        [Test]
        public void WriteByteForDebugger_Translator_RoutesToPhysicalBus()
        {
            RetroCore.SystemBus.SystemBus physical =
                new RetroCore.SystemBus.MachineBuilder()
                    .Memory().Space(0, "OBMEM").Ram(0x0000, 0xFFFF, "phys RAM")
                    .Build();

            TestBus virtBus = new TestBus(0x10000);
            SPARCCpu cpu = new SPARCCpu(virtBus, CpuLevel.MB86900);
            RecordingTranslator t = new RecordingTranslator { PhysicalAddressBase = 0x100 };
            cpu.State.Translator = t;
            cpu.State.PhysicalBus = physical;

            cpu.WriteByteForDebugger(0x100, 0x7E); // VA 0x100 → PA 0x200

            Assert.That(physical.ReadPhysical(0x200, 0), Is.EqualTo((byte)0x7E),
                "debugger write must land on PhysicalBus at the translated PA");
            Assert.That(t.Calls[0].Kind, Is.EqualTo(AccessKind.Write));
        }
    }
}
