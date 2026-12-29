//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Sun;
using RetroCore.Machines.Base;
using RetroCore.SystemBus;

namespace RetroCore.Machines.Sun4m
{
    /// <summary>
    /// A DVMA word read by an SBus master, through the machine's IOMMU.
    /// </summary>
    /// <param name="dvma">
    /// The DVMA address.
    /// </param>
    /// <param name="value">
    /// The word read.
    /// </param>
    /// <returns>
    /// False when the IOMMU refused the access.
    /// </returns>
    public delegate bool SbusDvmaWordRead(uint dvma, out uint value);

    /// <summary>
    /// A DVMA word write by an SBus master, through the machine's IOMMU.
    /// </summary>
    /// <param name="dvma">
    /// The DVMA address.
    /// </param>
    /// <param name="value">
    /// The word to write.
    /// </param>
    /// <returns>
    /// False when the IOMMU refused the access.
    /// </returns>
    public delegate bool SbusDvmaWordWrite(uint dvma, uint value);

    /// <summary>
    /// The machine's emulated time, for a card whose registers count in real time.
    /// </summary>
    /// <returns>
    /// Emulated nanoseconds since power-on.
    /// </returns>
    public delegate long SbusEmulatedTime();

    /// <summary>
    /// Plugs a model's on-board cards, before the bus is built.
    /// </summary>
    /// <param name="sbus">
    /// The SBus.
    /// </param>
    internal delegate void PlugSbusCards(Sun4mSbus sbus);

    /// <summary>
    /// The SBus of a Sun-4m desktop: its slots and its seven interrupt levels.
    /// </summary>
    /// <remarks>
    /// <para><b>Slots</b></para>
    /// PA[30:28] is the slave select of a slot: 011 is slot 0 and 111 slot 4, each slot a 256 MB
    /// window (microSPARC-II User's Manual Table 15; the LX has its DBRI in slot 2 at
    /// 0x50000000 and its GX in slot 3 at 0x60000000). Slot 4 carries the board's own 89C100 and
    /// 89C105 (<see cref="Sun4mDma2"/>, <see cref="Sun4mSlavio"/>); a card (<see cref="ISbusCard"/>)
    /// is plugged into one of the others, and installs itself in its slot the way a Dragon
    /// cartridge installs itself in the cartridge port. That is the microSPARC boards' layout; the
    /// SS10 and SS20 put their slots elsewhere (<see cref="Sun4mSbusLayout"/>).
    /// <para><b>Interrupt levels</b></para>
    /// SBus levels 1 to 7 are open-drain lines that every slot can pull, and each reaches the
    /// 89C105 interrupt controller as master source bits 7 to 13 (<see cref="Sun4mSlavio"/>). A
    /// level is asserted while any source pulls it: one source letting go does not clear another's
    /// request.
    /// </remarks>
    public sealed class Sun4mSbus
    {
        /// <summary>
        /// The ROM entries of the screen cards.
        /// </summary>
        internal const string CgThreePromSlot = "cgthree-prom";

        /// <inheritdoc cref="CgThreePromSlot"/>
        internal const string TurboGxPlusPromSlot = "turbogx-prom";

        private readonly SlavioIntCtl _intCtl;
        private readonly Sun4mSbusLayout _layout;
        private readonly Sun4mSbusSlot[] _slots;
        // Per level (index 1 to 7): one bit per slot that pulls it.
        private readonly int[] _levelPullers = new int[LevelCount + 1];
        private SbusDvmaWordRead? _dvmaRead;
        private SbusDvmaWordWrite? _dvmaWrite;
        private SbusEmulatedTime? _time;
        private SunSbusScreenCard[] _standardCards = Array.Empty<SunSbusScreenCard>();
        private int _firstSlotNumber;
        private IDisplayChip? _boardScreen;
        private string _boardScreenName = string.Empty;
        private Sun4mScreenBoard? _screenBoard;
        private SunSbusScreenSlots? _screens;

        /// <summary>
        /// The number of SBus slots, 0 to 4.
        /// </summary>
        public const int SlotCount = 5;

        /// <summary>
        /// The slot that holds the board's own 89C100 and 89C105.
        /// </summary>
        public const int OnBoardSlot = 4;

        /// <summary>
        /// The number of SBus interrupt levels, 1 to 7.
        /// </summary>
        public const int LevelCount = 7;

        /// <summary>
        /// The physical address of slot 0 (PA[30:28] = 011).
        /// </summary>
        public const uint Slot0Base = 0x3000_0000u;

        /// <summary>
        /// The size of one slot's window.
        /// </summary>
        public const uint SlotWindow = 0x1000_0000u;

        // Level n is 89C105 master source bit LevelSourceBitBase + n: bits 7 to 13 are levels 1 to 7.
        private const int LevelSourceBitBase = Sun4mSlavio.IrqSbusLevel2 - 2;

        /// <summary>
        /// Builds a microSPARC board's SBus with every slot empty.
        /// </summary>
        /// <param name="slavio">
        /// The 89C105 whose interrupt controller the levels reach.
        /// </param>
        public Sun4mSbus(Sun4mSlavio slavio)
            : this(slavio, Sun4mSbusLayout.MicroSparc)
        {
        }

        /// <summary>
        /// Builds an SBus with the given slot layout and every slot empty.
        /// </summary>
        /// <param name="slavio">
        /// The SLAVIO part whose interrupt controller the levels reach.
        /// </param>
        /// <param name="layout">
        /// Where the slots are.
        /// </param>
        public Sun4mSbus(Sun4mSlavio slavio, Sun4mSbusLayout layout)
        {
            _intCtl = slavio.IntCtl;
            _layout = layout;
            _slots = new Sun4mSbusSlot[layout.SlotCount];
            for (int i = 0; i < layout.SlotCount; i++)
            {
                _slots[i] = new Sun4mSbusSlot(this, i, layout.SlotBase(i));
            }
        }

        /// <summary>
        /// Gets where the slots are.
        /// </summary>
        public Sun4mSbusLayout Layout => _layout;

        /// <summary>
        /// The physical address of a slot's window.
        /// </summary>
        /// <param name="slot">
        /// The slot number, 0 to 4.
        /// </param>
        /// <returns>
        /// The first address of the slot.
        /// </returns>
        public static uint SlotBase(int slot) => Slot0Base + (uint)slot * SlotWindow;

        /// <summary>
        /// One slot.
        /// </summary>
        /// <param name="slot">
        /// The slot number, 0 to 4.
        /// </param>
        /// <returns>
        /// The slot.
        /// </returns>
        public Sun4mSbusSlot Slot(int slot) => _slots[slot];

        /// <summary>
        /// The on-board DBRI with its codec, or null on a board without one.
        /// </summary>
        public Sun4mDbriCard? Dbri
        {
            get
            {
                for (int i = 0; i < _slots.Length; i++)
                {
                    if (_slots[i].Card is Sun4mDbriCard dbri)
                    {
                        return dbri;
                    }
                }
                return null;
            }
        }

        /// <summary>
        /// The slots for screen cards, and the cards in them; null until <see cref="FitScreenCards"/>.
        /// </summary>
        public SunSbusScreenSlots? Screens => _screens;

        /// <summary>
        /// Says which slots take screen cards, from slot 0 up, before the machine is built.
        /// </summary>
        /// <param name="firstNumber">
        /// The boot PROM's number for slot 0: 1 on the SPARCstation 5, whose PROM counts the local
        /// graphics space below it as slot 0, and 0 on the others.
        /// </param>
        /// <param name="standard">
        /// The card a new machine has in each slot.
        /// </param>
        /// <param name="boardScreen">
        /// The screen on the board, or null.
        /// </param>
        /// <param name="boardScreenName">
        /// The name of that screen for its tab.
        /// </param>
        public void DeclareScreenSlots(int firstNumber, SunSbusScreenCard[] standard, IDisplayChip? boardScreen = null, string boardScreenName = "")
        {
            _firstSlotNumber = firstNumber;
            _standardCards = standard;
            _boardScreen = boardScreen;
            _boardScreenName = boardScreenName;
        }

        /// <summary>
        /// Puts the standard screen cards in their slots, on a bus that is built. Call it after
        /// <see cref="Connect"/> and before <see cref="Schedule"/>.
        /// </summary>
        /// <param name="bus">
        /// The machine's bus.
        /// </param>
        /// <param name="space">
        /// The CPU's physical space that holds the slots.
        /// </param>
        public void FitScreenCards(RetroCore.SystemBus.SystemBus bus, int space)
        {
            _screenBoard = new Sun4mScreenBoard(bus, space, this, _firstSlotNumber);
            SunSbusScreenSlot[] slots = new SunSbusScreenSlot[_standardCards.Length];
            for (int i = 0; i < slots.Length; i++)
            {
                slots[i] = new SunSbusScreenSlot(_firstSlotNumber + i, _layout.SlotBase(i), _standardCards[i]);
            }
            _screens = new SunSbusScreenSlots(_screenBoard, slots, _boardScreen, _boardScreenName);
        }

        /// <summary>
        /// Gives the screen cards their FCode PROMs from the machine's ROMs folder.
        /// </summary>
        /// <param name="mediaFolder">
        /// The machine's media folder, which holds the ROMs folder.
        /// </param>
        public void FindCardProms(string mediaFolder)
        {
            if (_screenBoard == null || string.IsNullOrWhiteSpace(mediaFolder)) return;
            _screenBoard.MediaFolder = mediaFolder;
            _screens!.FitProms();
        }

        /// <summary>
        /// Pulls or releases an interrupt level for one slot.
        /// </summary>
        /// <param name="slot">
        /// The slot whose device drives the line.
        /// </param>
        /// <param name="level">
        /// The SBus level, 1 to 7.
        /// </param>
        /// <param name="asserted">
        /// True while the device pulls the line.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// The level is not 1 to 7.
        /// </exception>
        public void SetLevel(int slot, int level, bool asserted)
        {
            if (level < 1 || level > LevelCount)
            {
                throw new ArgumentOutOfRangeException(nameof(level), level, "an SBus interrupt level is 1 to 7");
            }
            int bit = 1 << slot;
            int pullers = asserted ? _levelPullers[level] | bit : _levelPullers[level] & ~bit;
            _levelPullers[level] = pullers;
            _intCtl.SetIrq(LevelSourceBitBase + level, pullers != 0);
        }

        /// <summary>
        /// Gives the cards their DVMA path and the machine's emulated time.
        /// </summary>
        /// <param name="read">
        /// A DVMA word read through the IOMMU, or null when no card on this board is a bus master.
        /// </param>
        /// <param name="write">
        /// A DVMA word write through the IOMMU, or null when no card on this board is a bus master.
        /// </param>
        /// <param name="time">
        /// The machine's emulated time.
        /// </param>
        public void Connect(SbusDvmaWordRead? read, SbusDvmaWordWrite? write, SbusEmulatedTime time)
        {
            _dvmaRead = read;
            _dvmaWrite = write;
            _time = time;
        }

        /// <summary>
        /// Installs every card in its slot's window.
        /// </summary>
        /// <param name="space0">
        /// The CPU's view of the physical space the slots are in: space 0 on the microSPARC
        /// boards, space 0xE on the SS10 and SS20.
        /// </param>
        public void Install(SpaceMemoryBuilder space0)
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                _slots[i].Install(space0);
            }
        }

        /// <summary>
        /// Schedules every card at its own clock.
        /// </summary>
        /// <param name="machine">
        /// The machine whose device scheduler runs the cards.
        /// </param>
        public void Schedule(MachineBase machine)
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                _slots[i].Card?.Schedule(machine);
            }
            if (_screens != null && _screens.Count != 0)
            {
                machine.RegisterDeviceByFrequency(_screens, SunSbusScreenSlots.RefreshHz, "Screen cards (66 Hz vertical sync)");
            }
        }

        /// <summary>
        /// The SBus reset: every card is reset and every level released.
        /// </summary>
        public void Reset()
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                _slots[i].Card?.Reset();
            }
            _screens?.Reset();
            for (int level = 1; level <= LevelCount; level++)
            {
                if (_levelPullers[level] != 0)
                {
                    _levelPullers[level] = 0;
                    _intCtl.SetIrq(LevelSourceBitBase + level, false);
                }
            }
        }

        internal bool DvmaReadWord(Sun4mSbusSlot master, uint dvma, out uint value)
        {
            SbusDvmaWordRead? read = _dvmaRead;
            if (read == null)
            {
                throw new InvalidOperationException($"SBus: {master.Describe()} reads DVMA 0x{dvma:X8}, but the machine gave the SBus no DVMA path.");
            }
            return read(dvma, out value);
        }

        internal bool DvmaWriteWord(Sun4mSbusSlot master, uint dvma, uint value)
        {
            SbusDvmaWordWrite? write = _dvmaWrite;
            if (write == null)
            {
                throw new InvalidOperationException($"SBus: {master.Describe()} writes DVMA 0x{dvma:X8}, but the machine gave the SBus no DVMA path.");
            }
            return write(dvma, value);
        }

        internal long ReadEmulatedNanoseconds()
        {
            SbusEmulatedTime? time = _time;
            if (time == null)
            {
                throw new InvalidOperationException("SBus: a screen card asks for the time, but the machine gave the SBus no time source.");
            }
            return time();
        }

        internal long ReadEmulatedNanoseconds(Sun4mSbusSlot reader)
        {
            SbusEmulatedTime? time = _time;
            if (time == null)
            {
                throw new InvalidOperationException($"SBus: {reader.Describe()} asks for the time, but the machine gave the SBus no time source.");
            }
            return time();
        }
    }
}
