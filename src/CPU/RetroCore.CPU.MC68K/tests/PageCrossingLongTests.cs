//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Cpu;
using RetroCore.SystemBus;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// A long access through an address translator is split into bus cycles the way the CPU's
    /// data bus splits it, and every cycle is translated on its own, so a long that straddles a
    /// page boundary reaches both physical pages.
    /// </summary>
    /// <remarks>
    /// Found on the Sun-2: SunOS 4.0.3 pushed its saved status register with MOVE.L across the
    /// 0x3800 page boundary of the kernel stack, the second word went to the wrong physical page,
    /// and splx() then loaded a status register with the supervisor bit clear.
    /// </remarks>
    [TestFixture]
    public class PageCrossingLongTests
    {
        /// <summary>2 KB pages, the Sun-2 page size.</summary>
        private const uint PageSize = 0x800;

        /// <summary>Physical page the logical page 0x3000-0x37FF maps to.</summary>
        private const uint LowPagePhysical = 0x6000;

        /// <summary>Physical page the logical page 0x3800-0x3FFF maps to (below the first one).</summary>
        private const uint HighPagePhysical = 0x1000;

        /// <summary>
        /// Maps logical 0x3000-0x37FF to physical 0x6000 and logical 0x3800-0x3FFF to physical
        /// 0x1000; everything else is mapped one to one. Counts the translations it does.
        /// </summary>
        private sealed class TwoPageTranslator : IAddressTranslator
        {
            public int Translations;

            public bool Translate(uint virtualAddr, AccessKind kind, int sideChannel,
                out uint physicalAddr, out int space, out TranslationFault fault)
            {
                Translations++;
                space = 0;
                fault = TranslationFault.None;
                uint page = virtualAddr & ~(PageSize - 1);
                uint offset = virtualAddr & (PageSize - 1);
                if (page == 0x3000) physicalAddr = LowPagePhysical + offset;
                else if (page == 0x3800) physicalAddr = HighPagePhysical + offset;
                else physicalAddr = virtualAddr;
                return true;
            }

            public bool TranslateAtContext(uint virtualAddr, AccessKind kind, int sideChannel, int contextOverride,
                out uint physicalAddr, out int space, out TranslationFault fault)
                => Translate(virtualAddr, kind, sideChannel, out physicalAddr, out space, out fault);

            public bool TestAddress(uint virtualAddr, AccessKind kind, int sideChannel,
                out uint physicalAddr, out int space, out TranslationFault fault)
                => Translate(virtualAddr, kind, sideChannel, out physicalAddr, out space, out fault);

            public void Flush(FlushScope scope, int context, uint virtualAddr)
            {
            }

            public void Reset()
            {
            }

            public event MemoryAccessedHandler? VirtualMemoryAccessed
            {
                add { }
                remove { }
            }
        }

        private byte[] _ram = null!;
        private TwoPageTranslator _translator = null!;

        /// <summary>A CPU state in supervisor mode with the translator and a 32 KB physical RAM.</summary>
        private CpuState CreateState(bool is020)
        {
            _ram = new byte[0x8000];
            SystemBus.SystemBus bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MC68000)
                .Memory()
                    .Space(0, "RAM")
                    .Ram(0, (uint)_ram.Length - 1, _ram, "RAM")
                .Build();

            // The bus takes its byte order from the CPU built on it (big-endian for the 68K).
            _ = new MC68KCpu(bus, is020 ? CpuLevel.M68020 : CpuLevel.M68010);
            _translator = new TwoPageTranslator();

            CpuState state = default;
            state.AddressMask = 0x00FFFFFF;
            state.SupervisorFlag = 1;
            state.Is020Plus = is020 ? 1 : 0;
            state.Translator = _translator;
            state.PhysicalBus = bus;
            return state;
        }

        [Test]
        public void M68010_LongWriteAcrossPageBoundary_PutsEachWordInItsOwnPhysicalPage()
        {
            CpuState state = CreateState(is020: false);

            // What splx() saw: the long 0x000C2000 pushed to 0x37FE.
            MemoryAccess.WriteLong(ref state, 0x37FE, 0x000C2000);

            Assert.Multiple(() =>
            {
                Assert.That(_ram[LowPagePhysical + 0x7FE], Is.EqualTo(0x00), "high word, first byte, in the page of 0x37FE");
                Assert.That(_ram[LowPagePhysical + 0x7FF], Is.EqualTo(0x0C), "high word, second byte");
                Assert.That(_ram[HighPagePhysical + 0x000], Is.EqualTo(0x20), "low word goes to the page of 0x3800");
                Assert.That(_ram[HighPagePhysical + 0x001], Is.EqualTo(0x00), "low word, second byte");
                Assert.That(MemoryAccess.ReadWord(ref state, 0x3800), Is.EqualTo((ushort)0x2000), "the word splx() reads back");
                Assert.That(MemoryAccess.ReadLong(ref state, 0x37FE), Is.EqualTo(0x000C2000u), "the long reads back whole");
            });
        }

        [Test]
        public void M68010_EveryLong_IsTwoTranslatedWordCycles()
        {
            CpuState state = CreateState(is020: false);
            MemoryAccess.WriteLong(ref state, 0x3100, 0x11223344);
            Assert.That(_translator.Translations, Is.EqualTo(2), "a 68010 long is two word bus cycles");
        }

        [Test]
        public void M68020_AlignedLong_IsOneCycle()
        {
            CpuState state = CreateState(is020: true);
            MemoryAccess.WriteLong(ref state, 0x3100, 0x11223344);
            Assert.That(_translator.Translations, Is.EqualTo(1), "an aligned 68020 long is one bus cycle");
            Assert.That(MemoryAccess.ReadLong(ref state, 0x3100), Is.EqualTo(0x11223344u));
        }

        [Test]
        public void M68020_OddLongAcrossPageBoundary_ReachesBothPages()
        {
            CpuState state = CreateState(is020: true);

            // 0x37FD-0x3800: three bytes in the low page, one in the high page.
            MemoryAccess.WriteLong(ref state, 0x37FD, 0xA1B2C3D4);

            Assert.Multiple(() =>
            {
                Assert.That(_ram[LowPagePhysical + 0x7FD], Is.EqualTo(0xA1));
                Assert.That(_ram[LowPagePhysical + 0x7FE], Is.EqualTo(0xB2));
                Assert.That(_ram[LowPagePhysical + 0x7FF], Is.EqualTo(0xC3));
                Assert.That(_ram[HighPagePhysical + 0x000], Is.EqualTo(0xD4));
                Assert.That(MemoryAccess.ReadLong(ref state, 0x37FD), Is.EqualTo(0xA1B2C3D4u));
            });
        }
    }
}
