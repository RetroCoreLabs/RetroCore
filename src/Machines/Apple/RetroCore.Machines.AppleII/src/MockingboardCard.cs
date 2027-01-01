//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.GeneralInstruments;
using RetroCore.Chips.MOS.VIA.MOS6522;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// The Mockingboard A of Sweet Micro Systems: two sound chips of three voices each, one for the left and one
    /// for the right loudspeaker, each behind its own 6522.
    /// </summary>
    /// <remarks>
    /// <para>The first 6522 is at <c>$Cn00</c> and the second at <c>$Cn80</c> (Mockingboard manual, program
    /// "Primary Routines"). Address line A7 chooses between them and A4 to A6 are not looked at (drawing of a
    /// Mockingboard, revision 1 of 13 January 2004, by B. Garber). Each 6522 has the eight data lines of its sound
    /// chip on port A, and on port B the lines BC1 (bit 0), BDIR (bit 1) and /RESET (bit 2). The sound chips run at
    /// the clock of the CPU.</para>
    /// <para>Both 6522s pull the IRQ line: the manual's speech program serves the speech chip of the second one from
    /// the vector at <c>$03FE</c>. The two sockets for a speech chip (SSI-263) are empty.</para>
    /// </remarks>
    public sealed class MockingboardCard : IAppleIICard
    {
        private const byte RegisterMask = 0x0F;
        private const byte SecondVia = 0x80;

        private readonly Voice _left;
        private readonly Voice _right;
        private AppleIISlot? _slot;

        /// <summary>
        /// Makes the card.
        /// </summary>
        public MockingboardCard()
        {
            _left = new Voice(this, "Mockingboard left", pan: -1f);
            _right = new Voice(this, "Mockingboard right", pan: 1f);
        }

        /// <inheritdoc/>
        public string Name => "Mockingboard A";

        /// <summary>
        /// None: the 6522s are where other cards have it.
        /// </summary>
        public byte[]? SlotRom => null;

        /// <inheritdoc/>
        public byte[]? ExpansionRom => null;

        /// <summary>
        /// The sound chip of the left loudspeaker.
        /// </summary>
        public AY38910 LeftSound => _left.Sound;

        /// <summary>
        /// The sound chip of the right loudspeaker.
        /// </summary>
        public AY38910 RightSound => _right.Sound;

        /// <inheritdoc/>
        public void PlugIn(AppleIISlot slot)
        {
            _slot = slot;
            _left.Connect(slot);
            _right.Connect(slot);
        }

        /// <inheritdoc/>
        public void PullOut()
        {
            if (_slot == null) return;
            _left.Disconnect(_slot);
            _right.Disconnect(_slot);
            _slot.SetIrq(false);
            _slot = null;
        }

        /// <inheritdoc/>
        public byte ReadIo(byte reg, byte openBus) => openBus;

        /// <inheritdoc/>
        public byte PeekIo(byte reg) => 0;

        /// <inheritdoc/>
        public void WriteIo(byte reg, byte value) { }

        /// <inheritdoc/>
        public byte ReadSlotPage(byte offset, byte openBus) => At(offset).Via.ReadByte((uint)(offset & RegisterMask));

        /// <inheritdoc/>
        public byte PeekSlotPage(byte offset, byte openBus) => At(offset).Via.PeekByte((uint)(offset & RegisterMask));

        /// <inheritdoc/>
        public void WriteSlotPage(byte offset, byte value) => At(offset).Write((uint)(offset & RegisterMask), value);

        /// <inheritdoc/>
        public void PowerOn()
        {
            _left.Sound.Reset();
            _right.Sound.Reset();
        }

        /// <summary>
        /// The RESET line goes to the 6522s only, so a tone that plays goes on (the drawing). A program stops it
        /// with bit 2 of port B.
        /// </summary>
        public void Reset()
        {
            _left.Reset();
            _right.Reset();
        }

        private Voice At(byte offset) => (offset & SecondVia) == 0 ? _left : _right;

        private void UpdateIrq() => _slot?.SetIrq(_left.AsksForInterrupt || _right.AsksForInterrupt);

        // A 6522 and the sound chip behind it.
        private sealed class Voice
        {
            private const byte Bc1 = 0x01;
            private const byte Bdir = 0x02;
            private const byte NotReset = 0x04;
            private const uint Latch = 0;         // the two registers of the sound chip as the shared chip has them
            private const uint Data = 1;
            private const uint PortA = 1;         // a register of the 6522

            private readonly string _name;

            // The lines of port B. The 6522 and the /RESET pin of the sound chip pull a line up that nothing drives.
            private byte _lines = 0xFF;

            public Voice(MockingboardCard card, string name, float pan)
            {
                _name = name;
                Via = new MOS6522VIA(name + " 6522");
                Via.SetPortAInput(0xFF);
                Via.SetPortBInput(0xFF);
                Sound = new AY38910(0, name + " AY-3-8913", (float)(2 * AppleIIClock.CpuHz), chipType: AY38910ChipType.AY38913);
                Sound.SoundState.Pan = pan;
                Via.OnPortBOutput += (data, mask) => SetLines((byte)(data | ~mask));
                Via.OnPortBDirection += (data, mask) => SetLines((byte)(data | ~mask));
                Via.OnInterruptChanged += asserted =>
                {
                    AsksForInterrupt = asserted;
                    card.UpdateIrq();
                };
            }

            public MOS6522VIA Via { get; }

            public AY38910 Sound { get; }

            public bool AsksForInterrupt { get; private set; }

            public void Connect(AppleIISlot slot)
            {
                slot.Schedule(Via, AppleIIClock.CpuHz, Via.Name);
                slot.Schedule(Sound, AppleIIClock.CpuHz, Sound.Name);   // Phi1 of the slot is the clock of the chip (drawing of the card, B. Garber, 2004)
                slot.AddSound(Sound);
            }

            public void Disconnect(AppleIISlot slot)
            {
                slot.Unschedule(Via);
                slot.Unschedule(Sound);
                slot.RemoveSound(Sound);
            }

            public void Reset()
            {
                Via.Reset();
                SetLines(0xFF);     // both ports are inputs now
            }

            public void Write(uint register, byte value)
            {
                Via.WriteByte(register, value);
                // The sound chip takes port A as long as BDIR is high, so a byte that comes late counts too.
                if (register != 0 && (_lines & Bdir) != 0) TakeByte();
            }

            private void SetLines(byte lines)
            {
                _lines = lines;
                if ((lines & NotReset) == 0)
                {
                    Sound.Reset();
                }
                // BC1 alone: the sound chip puts the register on the lines.
                bool reads = (lines & (NotReset | Bdir | Bc1)) == (NotReset | Bc1);
                Via.SetPortAInput(reads ? Sound.Read(Data) : (byte)0xFF);
                if ((lines & Bdir) != 0) TakeByte();
            }

            private void TakeByte()
            {
                if ((_lines & NotReset) == 0) return;
                Sound.Write((_lines & Bc1) != 0 ? Latch : Data, Via.PeekByte(PortA));
            }
        }
    }
}
