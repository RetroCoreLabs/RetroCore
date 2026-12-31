//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Motorola.PIA.MC6821;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// The AppleMouse II card: a 6821, a ROM of eight pages and the small processor of the mouse.
    /// </summary>
    /// <remarks>
    /// <para>Source: Apple drawing 050-0101-A, "Schematic, A// Mouse Board", and the ROM 342-0270-C.</para>
    /// <para>Port A of the 6821 is the data between the two processors. Of port B, bits 1 to 3 are the address lines A8
    /// to A10 of the ROM, so they choose the page that is at <c>$Cn00</c>; they are pulled low. Bit 5 says that a byte
    /// is there for the small processor, and bit 7 that it has taken it. Bit 6 says that the small processor has a
    /// byte ready, and bit 4 that the 6502 has taken it.</para>
    /// <para>Bit 0 is a latch that finds the picture. The ROM shows a page of zeros with two bytes <c>$01</c> in the
    /// last line and looks for them on the data bus, where the display puts what it reads.</para>
    /// </remarks>
    public sealed class MouseCard : IAppleIICard, IChipHost
    {
        /// <summary>The size of the ROM, 342-0270-C.</summary>
        public const int RomSize = 0x800;

        private const byte PictureFound = 0x01;     // low when found
        private const byte RomPage = 0x0E;
        private const byte AnswerTaken = 0x10;
        private const byte ByteSent = 0x20;
        private const byte AnswerReady = 0x40;
        private const byte ByteTaken = 0x80;

        // The latch is cleared by the read of $CFFF in front of each look, and a look is four clocks long: the three
        // bytes of the instruction, which are read from this card, and the look itself.
        private const uint LookMask = 0x0F;

        private readonly byte[] _rom;
        private readonly MC6821PIA _pia = new MC6821PIA(0, 4, "AppleMouse II 6821");
        private readonly MouseController _controller;
        private AppleIISlot? _slot;
        private int _page;
        private byte _portA;
        private bool _sent;
        private bool _taken;
        private uint _picture;      // bit 0 of the bytes the display read, the newest in bit 0

        /// <summary>Makes the card.</summary>
        /// <param name="rom">Its ROM, 342-0270-C.</param>
        /// <exception cref="ArgumentException">The ROM is not 2,048 bytes long.</exception>
        public MouseCard(byte[] rom)
        {
            if (rom.Length != RomSize) throw new ArgumentException("The ROM of the AppleMouse II has 2,048 bytes.", nameof(rom));
            _rom = rom;
            _controller = new MouseController(asserted => _slot?.SetIrq(asserted));
            _pia.OnPortWrite += WritePort;
            _pia.OnPortRead += ReadPort;
        }

        /// <inheritdoc/>
        public string Name => "AppleMouse II";

        /// <summary>None: the page changes, see <see cref="PeekSlotPage"/>.</summary>
        public byte[]? SlotRom => null;

        /// <inheritdoc/>
        public byte[]? ExpansionRom => null;

        /// <inheritdoc/>
        public void PlugIn(AppleIISlot slot)
        {
            _slot = slot;
            slot.Schedule(_controller, AppleIIClock.CpuHz / AppleIIClock.CyclesPerLine, Name);
        }

        /// <inheritdoc/>
        public void PullOut()
        {
            if (_slot == null) return;
            _slot.Unschedule(_controller);
            _slot.SetIrq(false);
            _slot = null;
        }

        /// <summary>The mouse on the table moves.</summary>
        /// <param name="deltaX">To the right.</param>
        /// <param name="deltaY">Towards the user.</param>
        /// <param name="button">True while the button is held.</param>
        public void Move(int deltaX, int deltaY, bool button) => _controller.Move(deltaX, deltaY, button);

        /// <inheritdoc/>
        public byte ReadSlotPage(byte offset, byte openBus)
        {
            SeePicture(openBus);
            return PeekSlotPage(offset, openBus);
        }

        /// <inheritdoc/>
        public byte PeekSlotPage(byte offset, byte openBus) => _rom[_page | offset];

        /// <inheritdoc/>
        public byte ReadIo(byte reg, byte openBus)
        {
            SeePicture(openBus);
            return _pia.ReadByte((uint)(reg & 3));
        }

        private void SeePicture(byte onTheBus) => _picture = (_picture << 1) | (onTheBus & 1u);

        /// <inheritdoc/>
        public byte PeekIo(byte reg) => _pia.PeekByte((uint)(reg & 3));

        /// <summary>
        /// The 6821 of the card.
        /// </summary>
        public IReadOnlyList<object> ChipsOnBoard => new object[] { _pia };

        /// <inheritdoc/>
        public void WriteIo(byte reg, byte value) => _pia.WriteByte((uint)(reg & 3), value);

        /// <summary>The RESET line goes to the 6821 and to the small processor.</summary>
        public void Reset()
        {
            _sent = _taken = false;
            _controller.Reset();
            _pia.Reset();
        }

        private void ReadPort(PortType port, ref byte value)
        {
            if (port == PortType.PORT_A)
            {
                if (_controller.HasAnswer) value = _controller.Answer;
                return;
            }
            value = (byte)(((_picture & LookMask) == 0 ? PictureFound : 0)
                | (_controller.HasAnswer && !_taken ? AnswerReady : 0)
                | (_sent ? ByteTaken : 0));
        }

        // Called with the outputs only; an input counts as 0, which is what the resistors on the card make of it.
        private void WritePort(PortType port, byte value)
        {
            if (port == PortType.PORT_A)
            {
                _portA = value;
                return;
            }
            _page = (value & RomPage) << 7;

            bool sent = (value & ByteSent) != 0;
            if (sent && !_sent) _controller.Receive(_portA);
            _sent = sent;

            bool taken = (value & AnswerTaken) != 0;
            if (_taken && !taken) _controller.TakeAnswer();
            _taken = taken;
        }
    }
}
