//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Motorola.Video.MC6845;
using RetroCore.Machines.TDV2200;
using RetroCore.Machines.TdvFamily;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>
    /// The registers of the terminal's own parts as the chip tools show them.
    /// </summary>
    [TestFixture]
    public sealed class Tdv2200RegisterLookTests
    {
        /// <summary>
        /// Control port 2 cannot be read back: its port gives the status, and the value written is in the second list.
        /// </summary>
        [Test]
        public void ControlPortTwo_ShowsTheStatusAndTheValueWritten()
        {
            TdvControlPorts ports = new TdvControlPorts(8);
            ports.WritePort(0x60, 0x10);

            Assert.That(ports.PeekIndirectRegister(0, (int)TdvLatchRegister.ControlPort2), Is.EqualTo(0x10));
            Assert.That(((IIODevice)ports).PeekPort(0x60), Is.EqualTo(ports.StatusPort));
        }

        /// <summary>
        /// A look at the link data leaves the byte for the program, on both sides of the link.
        /// </summary>
        [Test]
        public void LookAtTheLinkData_LeavesTheByte()
        {
            Td720Link link = new Td720Link();
            Td720MainPorts main = new Td720MainPorts(link);
            Td720GraphicsBoard board = new Td720GraphicsBoard(new byte[0x2000], new byte[0x2000], link, 4_000_000);

            link.MainWrite(0x55);
            Assert.That(board.Ports.PeekPort((uint)Td720PortRegister.LinkData), Is.EqualTo(0x55));
            Assert.That(link.ToBoardFull, Is.True);
            Assert.That(board.Ports.ReadPort((uint)Td720PortRegister.LinkData), Is.EqualTo(0x55));
            Assert.That(link.ToBoardFull, Is.False);

            link.BoardWrite(0x66);
            byte waiting = link.MainStatus;
            Assert.That(main.PeekPort(main.StartPort + (uint)Td720MainRegister.LinkData), Is.EqualTo(0x66));
            Assert.That(link.MainStatus, Is.EqualTo(waiting));
        }

        /// <summary>
        /// A look through the board's port at the display chip's light pen register keeps the pen flag.
        /// </summary>
        [Test]
        public void LookAtTheLightPenRegister_KeepsThePenFlag()
        {
            Td720Link link = new Td720Link();
            Td720GraphicsBoard board = new Td720GraphicsBoard(new byte[0x2000], new byte[0x2000], link, 4_000_000);
            board.DisplayChip.StrobeLightPen(0x0123);
            board.Ports.WritePort((uint)Td720PortRegister.DisplayChipSelect, (byte)CrtcRegister.LightPenLow);
            byte status = board.DisplayChip.PeekByte(board.DisplayChip.StartAddress);

            Assert.That(board.Ports.PeekPort((uint)Td720PortRegister.DisplayChipData), Is.EqualTo(0x23));
            Assert.That(board.DisplayChip.PeekByte(board.DisplayChip.StartAddress), Is.EqualTo(status));
            Assert.That(board.Ports.PeekIndirectRegister(0, (int)Td720LatchRegister.DisplayChipSelect),
                Is.EqualTo((byte)CrtcRegister.LightPenLow));
        }

        /// <summary>
        /// The graphics board has a bus of its own; its chips are in the terminal's list while the board is fitted.
        /// </summary>
        [Test]
        public void ChipsOfTheGraphicsBoard_AreInTheListOfTheTerminal()
        {
            TDV2200Machine machine = new TDV2200Machine();
            Assert.That(Holds(ChipDiscovery.Collect(machine.Bus), machine.GraphicsBoard.Ports), Is.True, "the ports");
            Assert.That(Holds(ChipDiscovery.Collect(machine.Bus), machine.GraphicsBoard.DisplayChip), Is.True, "the display chip");

            machine.GraphicsFitted = false;
            machine.Reset();
            Assert.That(Holds(ChipDiscovery.Collect(machine.Bus), machine.GraphicsBoard.Ports), Is.False, "not fitted");
        }

        private static bool Holds(List<DiscoveredChip> chips, object chip)
        {
            for (int i = 0; i < chips.Count; i++)
            {
                if (ReferenceEquals(chips[i].Chip, chip)) return true;
            }

            return false;
        }
    }
}
