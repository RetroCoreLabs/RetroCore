//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.Sun3.Devices
{
    /// <summary>
    /// The registers of <see cref="Sun3InterruptRegister"/>: there is one.
    /// </summary>
    public enum Sun3InterruptRegisterMap
    {
        /// <summary>
        /// The interrupt register.
        /// </summary>
        [Description("Interrupt register -- master enable, soft interrupts 1-3, video and clock enables")]
        [ChipRegisterBits(typeof(Sun3InterruptBits), Access = RegisterAccess.ReadWrite)]
        Interrupt = 0,
    }

    /// <summary>
    /// The bits of the Sun-3 interrupt register (Sun-3 Architecture Manual 2.0, interrupt register;
    /// SunOS <c>sun3/interreg.h</c>). Bit 6 has no use.
    /// </summary>
    [Flags]
    public enum Sun3InterruptBits : byte
    {
        /// <summary>
        /// EN.INT: lets interrupt requests reach the processor.
        /// </summary>
        [Description("EN.INT: master enable; while it is 0 no interrupt request of any level reaches the processor")]
        InterruptsEnable = 1 << 0,

        /// <summary>
        /// EN.INT1: asks for a level 1 interrupt.
        /// </summary>
        [Description("EN.INT1: software interrupt request at level 1")]
        SoftInt1 = 1 << 1,

        /// <summary>
        /// EN.INT2: asks for a level 2 interrupt.
        /// </summary>
        [Description("EN.INT2: software interrupt request at level 2")]
        SoftInt2 = 1 << 2,

        /// <summary>
        /// EN.INT3: asks for a level 3 interrupt.
        /// </summary>
        [Description("EN.INT3: software interrupt request at level 3")]
        SoftInt3 = 1 << 3,

        /// <summary>
        /// EN.INT4: lets the video interrupt through, at level 4.
        /// </summary>
        [Description("EN.INT4: enables the video interrupt at level 4")]
        VideoEnable = 1 << 4,

        /// <summary>
        /// EN.INT5: lets the clock interrupt through, at level 5.
        /// </summary>
        [Description("EN.INT5: enables the clock interrupt at level 5; writing 0 takes the request away")]
        ClockEnable5 = 1 << 5,

        /// <summary>
        /// EN.INT7: lets the clock interrupt through, at level 7.
        /// </summary>
        [Description("EN.INT7: enables the clock interrupt at level 7; writing 0 takes the request away")]
        ClockEnable7 = 1 << 7,
    }

    /// <summary>
    /// The Sun-3 interrupt register with the logic behind it that turns all interrupt requests of
    /// the board into the interrupt level of the 68020.
    /// </summary>
    /// <remarks>
    /// <para><b>The parts</b></para>
    /// On the Sun-3/60 (schematic, sheet 3) this is three chips:
    ///  - U304, an eight bit latch the CPU writes. RESET clears it, so nothing interrupts at start.
    ///  - a buffer the CPU reads the latch back through, all eight bits.
    ///  - U307, a PAL that takes the latch and every request line and gives IPL2-0. It has no clock.
    /// <para><b>The levels</b></para>
    /// Sun-3 Architecture Manual 2.0, interrupt register:
    ///  - 7: memory error, and the clock when EN.INT7 is set.
    ///  - 6: the two serial chips.
    ///  - 5: the clock, when EN.INT5 is set.
    ///  - 4: video, when EN.INT4 is set.
    ///  - 3: Ethernet, or the software bit.
    ///  - 2: SCSI, or the software bit.
    ///  - 1: the software bit.
    /// EN.INT gates all of them, level 7 too.
    /// <para><b>The clock request stays</b></para>
    /// The manual says of the clock levels that the request stays until software turns the enable
    /// bit off for a moment. So the two clock requests are latches here: the clock line sets a
    /// latch while its enable bit is 1, and only a 0 in the enable bit clears it.
    /// The PAL has no clock input, so a line that is already up when its bit is turned on sets the
    /// latch as well. The equations of the PAL are not published; this is a choice.
    /// <para><b>The two video requests</b></para>
    /// The manual gives the same rule for level 4: the start of the vertical retrace sets the request
    /// while EN.INT4 is 1, and a 0 in EN.INT4 clears it. That is the screen on the board,
    /// <see cref="SetVideoRetrace"/>; on the 3/60 it joins the line of the P4 slot in U805 (schematic
    /// 501-1205, sheets 8A and 10). The screens in the P4 slot hold their own request until the
    /// driver clears it on the card (SunOS <c>sundev/p4reg.h</c>, the interrupt clear bit). Their line
    /// is passed on as it is, behind EN.INT4; that is a choice.
    /// </remarks>
    [Chip(0,
        Name = "Sun-3 INTREG",
        Description = "Sun-3 interrupt register (OBIO 0x0A0000) -- gates soft, video and clock interrupts to the 68020",
        Manufacturer = "Sun Microsystems",
        PartNumber = "Sun-3 Interrupt register")]
    [ChipRegisterMap(typeof(Sun3InterruptRegisterMap))]
    public sealed class Sun3InterruptRegister : ChipBase, IMemoryDevice
    {
        private byte _register;

        // The request lines of the board, as the devices drive them.
        private bool _scsi;
        private bool _lance;
        private bool _sccConsole;
        private bool _sccKeyboard;
        private bool _video;
        private bool _memoryError;
        private bool _clock;

        // The two clock requests that stand until their enable bit is written 0.
        private bool _clockRequest5;
        private bool _clockRequest7;

        // The request of the screen on the board, which stands until EN.INT4 is written 0.
        private bool _videoRequest;

        private int _lastIpl;

        /// <summary>
        /// The address of the register in the on-board I/O space (Architecture Manual 2.0, map of
        /// the I/O devices).
        /// </summary>
        public const uint OBIO_BASE = 0x000A_0000u;

        /// <summary>
        /// The register is one byte.
        /// </summary>
        public const uint SIZE = 1;

        /// <summary>
        /// EN.INT, the master enable.
        /// </summary>
        public const byte IREG_INTS_ENAB = 0x01;

        /// <summary>
        /// EN.INT1, the software interrupt at level 1.
        /// </summary>
        public const byte IREG_SOFT_INT_1 = 0x02;

        /// <summary>
        /// EN.INT2, the software interrupt at level 2.
        /// </summary>
        public const byte IREG_SOFT_INT_2 = 0x04;

        /// <summary>
        /// EN.INT3, the software interrupt at level 3.
        /// </summary>
        public const byte IREG_SOFT_INT_3 = 0x08;

        /// <summary>
        /// EN.INT4, the enable of the video interrupt.
        /// </summary>
        public const byte IREG_VIDEO_ENAB = 0x10;

        /// <summary>
        /// EN.INT5, the enable of the clock interrupt at level 5.
        /// </summary>
        public const byte IREG_CLOCK_ENAB_5 = 0x20;

        /// <summary>
        /// EN.INT7, the enable of the clock interrupt at level 7.
        /// </summary>
        public const byte IREG_CLOCK_ENAB_7 = 0x80;

        /// <summary>
        /// The bit that enables all interrupts: the same bit as <see cref="IREG_INTS_ENAB"/>.
        /// </summary>
        public const byte IREG_ALL_ENAB = IREG_INTS_ENAB;

        /// <summary>
        /// The level of the SCSI interrupt.
        /// </summary>
        public const int IplScsi = 2;

        /// <summary>
        /// The level of the Ethernet interrupt.
        /// </summary>
        public const int IplLance = 3;

        /// <summary>
        /// The level of the serial chips.
        /// </summary>
        public const int IplScc = 6;

        /// <summary>
        /// The level of the video interrupt.
        /// </summary>
        public const int IplVideo = 4;

        /// <summary>
        /// The level of the memory error interrupt.
        /// </summary>
        public const int IplMemoryError = 7;

        /// <summary>
        /// Receives the new interrupt level of the processor.
        /// </summary>
        /// <param name="highestIpl">
        /// The highest level that asks for an interrupt, 0 when none does.
        /// </param>
        public delegate void IplChangedHandler(int highestIpl);

        /// <summary>
        /// Receives every access of the CPU to the register.
        /// </summary>
        /// <param name="value">
        /// The byte read or written.
        /// </param>
        /// <param name="isWrite">
        /// True for a write.
        /// </param>
        public delegate void IregAccessHandler(byte value, bool isWrite);

        /// <summary>
        /// The level on the IPL pins changed, or the same level asks again after
        /// <see cref="NotifyCpuAcknowledged"/>.
        /// </summary>
        public event IplChangedHandler? OnIplChanged;

        /// <summary>
        /// The CPU read or wrote the register.
        /// </summary>
        public event IregAccessHandler? OnRegisterAccess;

        /// <summary>
        /// Creates the register as it is after a reset: all bits 0.
        /// </summary>
        public Sun3InterruptRegister()
        {
            Name = "Sun-3 INTREG";
        }

        /// <summary>
        /// The register as the CPU would read it.
        /// </summary>
        public byte Register => _register;

        /// <summary>
        /// True while EN.INT is 1.
        /// </summary>
        public bool MasterEnabled => (_register & IREG_INTS_ENAB) != 0;

        /// <summary>
        /// The level last given to the processor.
        /// </summary>
        public int LastIplDriven => _lastIpl;

        /// <inheritdoc/>
        public uint StartAddress => OBIO_BASE;

        /// <inheritdoc/>
        public uint EndAddress => OBIO_BASE + SIZE - 1;

        /// <inheritdoc/>
        public uint Size => SIZE;

        /// <summary>
        /// The space number a bus with several address spaces files the register under.
        /// </summary>
        public ushort MemoryType { get; set; }

        /// <summary>
        /// Clears the register and the clock requests, as the RESET line does. The lines of the
        /// devices stay as they are. No event is raised: the processor is reset by the same line.
        /// </summary>
        public override void Reset()
        {
            _register = 0;
            _clockRequest5 = false;
            _clockRequest7 = false;
            _videoRequest = false;
            _lastIpl = 0;
        }

        /// <summary>
        /// Tells the register that the processor took an interrupt, so that a request that still
        /// stands is reported once more.
        /// </summary>
        /// <remarks>
        /// The IPL pins are levels: the processor sees a request that stays for as long as it
        /// stays. The CPU class forgets its pending level when it takes it, so it has to be told
        /// again. Level 7 is different in the processor itself: it is taken on the change to 7
        /// (MC68020 User's Manual, interrupt exceptions), so the machine does not call this for it.
        /// </remarks>
        /// <param name="acknowledgedLevel">
        /// The level the processor took. Every level is looked at again, whatever this is.
        /// </param>
        public void NotifyCpuAcknowledged(int acknowledgedLevel)
        {
            _lastIpl = 0;
            UpdateLevel();
        }

        /// <summary>
        /// Sets the interrupt line of the SCSI interface.
        /// </summary>
        /// <param name="asserted">
        /// True while the interface asks for an interrupt.
        /// </param>
        public void SetScsiPending(bool asserted)
        {
            _scsi = asserted;
            UpdateLevel();
        }

        /// <summary>
        /// Sets the interrupt line of the serial chip of the two serial ports.
        /// </summary>
        /// <param name="asserted">
        /// True while the chip asks for an interrupt.
        /// </param>
        public void SetSccConsolePending(bool asserted)
        {
            _sccConsole = asserted;
            UpdateLevel();
        }

        /// <summary>
        /// Sets the interrupt line of the serial chip of the keyboard and mouse. It is tied to the
        /// line of the other serial chip.
        /// </summary>
        /// <param name="asserted">
        /// True while the chip asks for an interrupt.
        /// </param>
        public void SetSccKeyboardPending(bool asserted)
        {
            _sccKeyboard = asserted;
            UpdateLevel();
        }

        /// <summary>
        /// Sets the interrupt line of the Ethernet interface.
        /// </summary>
        /// <param name="asserted">
        /// True while the interface asks for an interrupt.
        /// </param>
        public void SetLancePending(bool asserted)
        {
            _lance = asserted;
            UpdateLevel();
        }

        /// <summary>
        /// Sets the interrupt line the screens share.
        /// </summary>
        /// <param name="asserted">
        /// True while a screen asks for an interrupt.
        /// </param>
        public void SetVideoPending(bool asserted)
        {
            _video = asserted;
            UpdateLevel();
        }

        /// <summary>
        /// The vertical retrace of the screen on the board. Its start asks for the video interrupt while
        /// EN.INT4 is 1 (Architecture Manual 2.0, interrupt register).
        /// </summary>
        /// <param name="isActive">
        /// True at the start of the retrace.
        /// </param>
        public void SetVideoRetrace(bool isActive)
        {
            if (!isActive || (_register & IREG_VIDEO_ENAB) == 0) return;
            _videoRequest = true;
            UpdateLevel();
        }

        /// <summary>
        /// Sets the interrupt line of the memory error register.
        /// </summary>
        /// <param name="asserted">
        /// True while a memory error is waiting.
        /// </param>
        public void SetMemoryErrorPending(bool asserted)
        {
            _memoryError = asserted;
            UpdateLevel();
        }

        /// <summary>
        /// Sets the interrupt line of the clock chip.
        /// </summary>
        /// <param name="asserted">
        /// True while the clock chip holds its interrupt output active.
        /// </param>
        public void SetClockPending(bool asserted)
        {
            _clock = asserted;
            UpdateClockRequests();
            UpdateLevel();
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address == OBIO_BASE;

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            OnRegisterAccess?.Invoke(_register, false);
            return _register;
        }

        /// <inheritdoc/>
        public override byte PeekByte(uint address) => _register;

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            _register = value;
            if ((value & IREG_VIDEO_ENAB) == 0) _videoRequest = false;
            OnRegisterAccess?.Invoke(value, true);
            UpdateClockRequests();
            UpdateLevel();
        }

        // Each clock request is a latch: a 0 in the enable bit clears it, the clock line sets it.
        private void UpdateClockRequests()
        {
            _clockRequest5 = (_register & IREG_CLOCK_ENAB_5) != 0 && (_clockRequest5 || _clock);
            _clockRequest7 = (_register & IREG_CLOCK_ENAB_7) != 0 && (_clockRequest7 || _clock);
        }

        // What the PAL does all the time: the highest request that is let through goes on IPL2-0.
        private int HighestRequest()
        {
            byte register = _register;
            if ((register & IREG_INTS_ENAB) == 0) return 0;
            if (_memoryError || _clockRequest7) return IplMemoryError;
            if (_sccConsole || _sccKeyboard) return IplScc;
            if (_clockRequest5) return 5;
            if ((_video || _videoRequest) && (register & IREG_VIDEO_ENAB) != 0) return IplVideo;
            if (_lance || (register & IREG_SOFT_INT_3) != 0) return IplLance;
            if (_scsi || (register & IREG_SOFT_INT_2) != 0) return IplScsi;
            return (register & IREG_SOFT_INT_1) != 0 ? 1 : 0;
        }

        private void UpdateLevel()
        {
            int level = HighestRequest();
            if (level == _lastIpl) return;
            _lastIpl = level;
            OnIplChanged?.Invoke(level);
        }
    }
}
