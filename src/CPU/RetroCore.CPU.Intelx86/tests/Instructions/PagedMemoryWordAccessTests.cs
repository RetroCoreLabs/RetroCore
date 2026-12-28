//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Memory;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// A 16-bit operand in plain memory takes the board's page table, as a byte does, and every
    /// other word still goes over the bus.
    /// </summary>
    /// <remarks>
    /// Until 2026-12-27 only bytes took the table; a word on the CS4031 board went over the bus as
    /// two bytes, each through the bus, its mapper and the chip set.
    /// </remarks>
    [TestFixture]
    public class PagedMemoryWordAccessTests
    {
        private const uint CardPage = 0xA0000u;

        [Test]
        public void WordInPlainMemory_DoesNotGoOverTheBus()
        {
            // mov ax,[0200]; mov [0300],ax; push ax; pop bx
            Cpu8086 cpu = Make(out Board board, 0xA1, 0x00, 0x02, 0xA3, 0x00, 0x03, 0x50, 0x5B);
            board.Cells[0x20200] = 0x34;
            board.Cells[0x20201] = 0x12;

            Run(cpu, 4);

            Assert.That(cpu.Registers.State.BX, Is.EqualTo((ushort)0x1234));
            Assert.That(board.Cells[0x20300], Is.EqualTo((byte)0x34), "low byte first");
            Assert.That(board.Cells[0x20301], Is.EqualTo((byte)0x12));
            Assert.That(board.BusAccesses, Is.EqualTo(0), "every byte was plain memory");
        }

        [Test]
        public void WordOverTheEndOfAPage_ReachesBothPages()
        {
            // mov ax,[0FFF]; mov [1FFF],ax
            Cpu8086 cpu = Make(out Board board, 0xA1, 0xFF, 0x0F, 0xA3, 0xFF, 0x1F);
            board.Cells[0x20FFF] = 0x34;
            board.Cells[0x21000] = 0x12;

            Run(cpu, 2);

            Assert.That(board.Cells[0x21FFF], Is.EqualTo((byte)0x34));
            Assert.That(board.Cells[0x22000], Is.EqualTo((byte)0x12));
        }

        [Test]
        public void WordOnACard_GoesOverTheBus()
        {
            // mov [0000],ax; mov bx,[0000] with DS = A000
            Cpu8086 cpu = Make(out Board board, 0xA3, 0x00, 0x00, 0x8B, 0x1E, 0x00, 0x00);
            cpu.Registers.State.DS = (ushort)(CardPage >> 4);
            cpu.Registers.State.AX = 0x1234;

            Run(cpu, 2);

            Assert.That(cpu.Registers.State.BX, Is.EqualTo((ushort)0x1234));
            Assert.That(board.BusAccesses, Is.EqualTo(4), "two bytes written and two read");
        }

        [Test]
        public void WordAtTheTopOfTheFirstMegabyte_WithA20Low_TakesItsSecondByteFromAddress0()
        {
            // mov ax,[000F] with DS = FFFF: FFFFF, then 100000, which the A20 gate turns into 0
            Cpu8086 cpu = Make(out Board board, 0xA1, 0x0F, 0x00);
            cpu.Registers.State.DS = 0xFFFF;
            cpu.Registers.State.A20ClearMask = 0x00100000u;
            board.Cells[0xFFFFF] = 0x34;
            board.Cells[0x00000] = 0x12;
            board.Cells[0x100000] = 0x99;

            Run(cpu, 1);

            Assert.That(cpu.Registers.State.AX, Is.EqualTo((ushort)0x1234));
        }

        [Test]
        public void WatchedBus_SeesBothBytesOfAWord()
        {
            // mov ax,[0200]
            Cpu8086 cpu = Make(out Board board, 0xA1, 0x00, 0x02);
            int seen = 0;
            MemoryAccessedHandler watcher = (uint address, int space, byte value, bool isWrite, string region, MemoryAccessType type) =>
            {
                if (address == 0x20200 || address == 0x20201)
                {
                    seen++;
                }
            };
            board.Bus.MemoryAccessed += watcher;

            Run(cpu, 1);

            Assert.That(seen, Is.EqualTo(2));
        }

        // A 486 in real mode at 1000:0100 with DS = SS = 2000 on a board with one page table.
        private static Cpu8086 Make(out Board board, params byte[] code)
        {
            board = new Board();
            Array.Copy(code, 0, board.Cells, 0x10100, code.Length);
            Cpu8086 cpu = new Cpu8086(board.Bus, CpuLevel.Intel80486);
            cpu.AttachPagedMemoryWindow(board.Bus.OpenPagedMemoryWindow(board));
            cpu.Reset();
            cpu.Registers.State.CS = 0x1000;
            cpu.Registers.State.EIP = 0x0100;
            cpu.Registers.State.DS = 0x2000;
            cpu.Registers.State.SS = 0x2000;
            cpu.Registers.State.ESP = 0x0800;
            return cpu;
        }

        private static void Run(Cpu8086 cpu, int instructions)
        {
            for (int i = 0; i < instructions; i++)
            {
                cpu.ExecuteOne();
            }
        }

        // 2 MB of memory in 4 KB pages, all plain but the 64 KB at A0000, which are a card's.
        private sealed class Board : IPagedMemoryDevice
        {
            private const int PageCount = 512;

            public readonly byte[] Cells = new byte[PageCount << 12];
            public readonly SystemBus.SystemBus Bus = new SystemBus.SystemBus();
            public int BusAccesses;
            private bool _isEnabled = true;

            public Board()
            {
                for (int p = 0; p < PageCount; p++)
                {
                    bool card = p >= (int)(CardPage >> 12) && p < (int)(CardPage >> 12) + 16;
                    DirectReadPages[p] = card ? null : Cells;
                    DirectWritePages[p] = card ? null : Cells;
                    DirectReadPageBase[p] = p << 12;
                    DirectWritePageBase[p] = p << 12;
                }
                Bus.AttachMemoryDevice(this);
            }

            public string Name => "Board";
            public string ChipType => "Board";
            public event ChipEnabledChangedHandler? EnabledChanged;
            public bool IsEnabled
            {
                get => _isEnabled;
                set
                {
                    _isEnabled = value;
                    EnabledChanged?.Invoke();
                }
            }
            public uint StartAddress => 0;
            public uint EndAddress => (uint)Cells.Length - 1;
            public uint Size => (uint)Cells.Length;
            public ushort MemoryType { get; set; }
            public int DirectPageShift => 12;
            public uint DirectAddressMask => (uint)Cells.Length - 1;
            public uint DirectLastAddress => (uint)Cells.Length - 1;
            public byte[]?[] DirectReadPages { get; } = new byte[]?[PageCount];
            public int[] DirectReadPageBase { get; } = new int[PageCount];
            public byte[]?[] DirectWritePages { get; } = new byte[]?[PageCount];
            public int[] DirectWritePageBase { get; } = new int[PageCount];

            public bool IsMappedAddress(uint address) => address < (uint)Cells.Length;

            public byte ReadByte(uint address)
            {
                BusAccesses++;
                return Cells[address];
            }

            public void WriteByte(uint address, byte value)
            {
                BusAccesses++;
                Cells[address] = value;
            }

            public void Reset()
            {
            }
        }
    }
}
