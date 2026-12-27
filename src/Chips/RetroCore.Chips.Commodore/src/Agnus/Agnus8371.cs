//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Agnus
{
    /// <summary>
    /// Puts a word on the register bus.
    /// </summary>
    /// <param name="offset">
    /// Register offset from <c>$DFF000</c>.
    /// </param>
    /// <param name="value">
    /// The word.
    /// </param>
    public delegate void RegisterWriter(int offset, ushort value);

    /// <summary>
    /// Tells that a blit is over (the INT3 pin).
    /// </summary>
    public delegate void BlitterFinished();

    /// <summary>
    /// Tells that the beam reached a sync point.
    /// </summary>
    public delegate void BeamSync();

    /// <summary>
    /// Agnus 8371, the PAL "Fat Agnus" of the original chip set: beam counters, the memory slots of
    /// each line, copper, blitter and bitplane fetch.
    /// </summary>
    /// <remarks>
    /// One <see cref="Tick"/> is one colour clock, which is one memory slot. The slot goes to the
    /// first user that wants it: refresh, bitplanes, copper, blitter. What is left is for the
    /// processor, which asks with <see cref="TryTakeSlot"/>. Sources: Amiga Hardware Reference
    /// Manual, chapters 2, 3 and 6, figure 6-9.
    /// </remarks>
    [Chip(3546895,
        Name = "Agnus 8371",
        Description = "Amiga beam counters, DMA, copper and blitter, original chip set, PAL",
        Manufacturer = "Commodore",
        PartNumber = "8371",
        Year = 1987)]
    public sealed class Agnus8371 : ChipBase, IAmigaRegisterTarget
    {
        private const int DmaEnable = 0x200;
        private const int DmaBitplanes = 0x100;
        private const int DmaCopper = 0x080;
        private const int DmaBlitter = 0x040;
        private const int DmaSprites = 0x020;
        private const int DmaDisk = 0x010;
        private const int BlitterFirst = 0x400;

        // Slots of the four memory refresh cycles (figure 6-9). The first carries the strobe that
        // tells the other chips which kind of line it is.
        private const int FirstRefreshSlot = 3;
        private const int LastRefreshSlot = 9;

        // After this many lost slots in a row the blitter lets the processor in (chapter 6).
        private const int PatienceSlots = 3;

        private readonly RegisterWriter _write;
        private readonly Copper _copper;
        private readonly Blitter _blitter;
        private readonly BitplaneFetch _bitplanes;
        private readonly DiskSlots _disk;
        private readonly SoundSlots _sound;
        private readonly SpriteFetch _sprites;

        private int _dmaControl;
        private bool _slotTaken;
        private int _processorLost;

        /// <summary>
        /// Raised when a blit is over.
        /// </summary>
        public event BlitterFinished? OnBlitterFinished;

        /// <summary>
        /// Raised once in each picture, at its start.
        /// </summary>
        public event BeamSync? OnVerticalSync;

        /// <summary>
        /// Raised once in each line, when the line number changes.
        /// </summary>
        public event BeamSync? OnHorizontalSync;

        /// <summary>
        /// Creates the chip.
        /// </summary>
        /// <param name="chipRam">
        /// The chip memory, shared with the processor. A power of two in size, at most 512 KB: this
        /// chip's pointers have 19 bits.
        /// </param>
        /// <param name="registerBus">
        /// The path to the registers of the other chips.
        /// </param>
        public Agnus8371(byte[] chipRam, RegisterWriter registerBus)
        {
            Name = "Agnus 8371";
            _write = registerBus ?? throw new System.ArgumentNullException(nameof(registerBus));
            ChipMemory memory = new ChipMemory(chipRam, 0x7FFFF);
            Beam = new AmigaBeam();
            _blitter = new Blitter(memory);
            _blitter.OnFinished += () => OnBlitterFinished?.Invoke();
            _copper = new Copper(memory, _write, Beam, _blitter);
            _bitplanes = new BitplaneFetch(memory, _write, Beam);
            _disk = new DiskSlots(memory, Beam);
            _sound = new SoundSlots(memory, _write, Beam);
            _sprites = new SpriteFetch(memory, _write, Beam);
            Reset();
        }

        /// <summary>
        /// The beam position.
        /// </summary>
        public AmigaBeam Beam { get; }

        /// <summary>
        /// Connects the lines on which Paula asks for disk and sound words.
        /// </summary>
        /// <param name="paula">
        /// The chip that asks.
        /// </param>
        public void ConnectPaula(IPaulaDma paula)
        {
            _disk.Paula = paula;
            _sound.Paula = paula;
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _dmaControl = 0;
            _slotTaken = false;
            _processorLost = 0;
            Beam.Reset();
            _copper.Reset();
            _blitter.Reset();
            _bitplanes.Reset();
            _disk.Reset();
            _sound.Reset();
            _sprites.Reset();
        }

        /// <summary>
        /// One colour clock: moves the beam and gives the slot away.
        /// </summary>
        public override void Tick()
        {
            Beam.Advance();
            _blitter.NewClock();
            if (Beam.LineStarted) StartLine();
            _slotTaken = TakeSlot();
        }

        /// <summary>
        /// The processor wants the memory slot of this colour clock.
        /// </summary>
        /// <returns>
        /// True when it got the slot; false when a chip has it and the processor must ask again in the
        /// next colour clock.
        /// </returns>
        public bool TryTakeSlot()
        {
            if (_slotTaken)
            {
                _processorLost++;
                return false;
            }
            _slotTaken = true;
            _processorLost = 0;
            return true;
        }

        /// <inheritdoc/>
        public void WriteRegister(int offset, ushort value)
        {
            switch (offset)
            {
                case AmigaRegister.DMACON:
                    // Bit 15 says whether the ones set or clear. Bits 14 and 13 are the blitter's flags.
                    if ((value & 0x8000) != 0) _dmaControl |= value & 0x7FF;
                    else _dmaControl &= ~(value & 0x7FF);
                    return;
                case AmigaRegister.VPOSW:
                    Beam.LongFrame = (value & 0x8000) != 0;
                    Beam.Line = (Beam.Line & 0xFF) | ((value & 1) << 8);
                    return;
                case AmigaRegister.VHPOSW:
                    Beam.Line = (Beam.Line & 0x100) | (value >> 8);
                    Beam.Horizontal = value & 0xFF;
                    return;
                case AmigaRegister.BPLCON0:
                    Beam.Interlace = (value & 4) != 0;
                    break;
            }
            if (_copper.WriteRegister(offset, value)) return;
            if (_blitter.WriteRegister(offset, value)) return;
            if (_disk.WriteRegister(offset, value)) return;
            if (_sound.WriteRegister(offset, value)) return;
            if (_sprites.WriteRegister(offset, value)) return;
            _bitplanes.WriteRegister(offset, value);
        }

        /// <inheritdoc/>
        public bool ReadRegister(int offset, bool peek, out ushort value)
        {
            switch (offset)
            {
                case AmigaRegister.DMACONR:
                    value = (ushort)(_dmaControl | (_blitter.Busy ? 0x4000 : 0) | (_blitter.Zero ? 0x2000 : 0));
                    return true;
                case AmigaRegister.VPOSR:
                    // Bits 14-8 are the chip's number: 0 for the first PAL chips.
                    value = (ushort)((Beam.LongFrame ? 0x8000 : 0) | ((Beam.Line >> 8) & 1));
                    return true;
                case AmigaRegister.VHPOSR:
                    value = (ushort)(((Beam.Line & 0xFF) << 8) | Beam.Horizontal);
                    return true;
                case AmigaRegister.COPJMP1:
                case AmigaRegister.COPJMP2:
                    // A strobe: using the address is enough, reading does it too.
                    if (!peek) _copper.Restart(offset == AmigaRegister.COPJMP1 ? 1 : 2);
                    value = 0xFFFF;
                    return true;
                default:
                    value = 0;
                    return false;
            }
        }

        private void StartLine()
        {
            _bitplanes.LineStarted();
            OnHorizontalSync?.Invoke();
            if (!Beam.FrameStarted) return;
            _copper.Restart(1);
            OnVerticalSync?.Invoke();
        }

        private bool DmaOn(int channel) => (_dmaControl & DmaEnable) != 0 && (_dmaControl & channel) != 0;

        // Highest first. Disk and sound slots lie before the first slot a bitplane can have. Bitplanes
        // that start early take the slots of the last sprites.
        private bool TakeSlot()
        {
            int slot = Beam.Horizontal;
            bool bitplane = _bitplanes.Clock(DmaOn(DmaBitplanes));
            if (slot >= FirstRefreshSlot && slot <= LastRefreshSlot && (slot & 1) != 0)
            {
                if (slot == FirstRefreshSlot) _write(Beam.Line <= AmigaBeam.LastBlankLine ? AmigaRegister.STRVBL : AmigaRegister.STRHOR, 0);
                return true;
            }
            if (_disk.Clock(DmaOn(DmaDisk))) return true;
            if (_sound.Clock()) return true;
            // Before the bitplane has its say: a sprite compares its lines also when it gets no slot. In the
            // last slot of a fetch both ask on the real chip and their addresses mix (not in the Commodore
            // manuals); that is not built, here the bitplane has the slot alone.
            if (slot >= SpriteFetch.FirstSlot && slot <= SpriteFetch.LastSlot && (slot & 1) != 0
                && _sprites.Clock(DmaOn(DmaSprites), bitplane || _bitplanes.KeepsSpritesOut(DmaOn(DmaBitplanes)))) return true;
            if (bitplane) return true;
            if ((slot & 1) == 0 && DmaOn(DmaCopper) && _copper.TakeTurn()) return true;
            if (!DmaOn(DmaBlitter)) return false;
            if (_processorLost >= PatienceSlots && (_dmaControl & BlitterFirst) == 0) return false;
            return _blitter.Advance();
        }
    }
}
