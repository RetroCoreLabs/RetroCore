//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/mame/apple/macrtc.cpp
//   license:BSD-3-Clause, copyright-holders:R. Belmont
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Persistence;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;
using RetroCore.Common;

// References:
//   Inside Macintosh Vol III, chapter 24 — "The Clock Chip"
//   Apple custom IC datasheet — 343-0042-B (256-byte PRAM) / 343-0040 (20-byte PRAM)
//   Reference emulator model: an RTC4543-class serial RTC device (similar serial RTC family)

namespace RetroCore.Chips.Apple.RTC
{
    /// <summary>
    /// Delegate raised when a PRAM byte is updated through the serial protocol.
    /// </summary>
    /// <param name="address">Byte address within PRAM (0..255).</param>
    /// <param name="value">New byte value just written.</param>
    public delegate void MacRTCPramChanged(int address, byte value);

    /// <summary>
    /// Fires when a read command resolves a register byte that the RTC will shift back
    /// to the host. Used by diagnostics/tests to observe which register the guest read
    /// and the value returned, without scraping the device trace log.
    /// </summary>
    /// <param name="regAddr">The decoded RTC register address (0..31).</param>
    /// <param name="value">The byte the RTC will shift out for that register.</param>
    public delegate void MacRTCRegisterRead(int regAddr, byte value);

    /// <summary>
    /// Fires when the chip's one-second line changes.
    /// </summary>
    /// <param name="high">
    /// The new level of the line.
    /// </param>
    public delegate void MacRTCOneSecondLine(bool high);

    /// <summary>
    /// Apple 343-0042-B Real-Time Clock with 256-byte PRAM.
    /// Serial interface: CE, CLK, DATA pins driven by VIA port B.
    /// </summary>
    /// <remarks>
    /// The chip is a memory-mapped device only by virtue of being attached to
    /// the system bus by the host machine; direct register access is unusual
    /// for the Mac RTC because the protocol is bit-serial through the VIA's
    /// Port B. The owning machine attaches the chip via
    /// <c>bus.AttachMemoryDevice(rtc, start, end)</c>; for typical usage the
    /// pin-level methods (<see cref="SetEnable"/>, <see cref="SetClock"/>,
    /// <see cref="SetDataIn"/>, <see cref="DataOut"/>) are how the host VIA
    /// communicates with the chip.
    ///
    /// PRAM is battery-backed in real hardware. <see cref="Reset"/> deliberately
    /// preserves PRAM contents so user settings survive a power cycle. Use
    /// <see cref="GetPramSnapshot"/> / <see cref="LoadPramSnapshot"/> to
    /// persist PRAM across host sessions.
    /// </remarks>
    // Cli chip-browser decoration (retrocore-chip-cli-decoration skill): [Chip] identity only.
    // NO [ChipRegisterMap] — although MacRTC implements IMemoryDevice, the RTC's internal registers
    // (seconds counter + 20/256 bytes of PRAM) are NOT flat bus registers: the host reaches them with
    // a bit-serial CE/CLK/DATA protocol bit-banged through VIA1 Port B (an indirect, command-framed
    // interface). A flat offset→register map would mis-decode it, so they are shown as indirect
    // registers, by the number in the command byte. The serial pins (SetChipEnable / ClockBit / SetDataIn / DataOut) are the API.
    [Chip(0,
        Name = "Apple Mac RTC",
        Description = "Apple Real-Time Clock with battery-backed PRAM (343-0042-B / 343-0040)",
        Manufacturer = "Apple",
        PartNumber = "343-0042-B",
        Year = 1984)]
    [ChipIndirectRegisterMap(typeof(MacRtcRegister))]
    public class MacRTC : ChipBase, IMemoryDevice, IBatteryBackedMemory, IWakeableDevice, IIndirectRegisterFile
    {
        #region Fields

        readonly byte[] _seconds = new byte[4]; // 32-bit seconds since 1904-01-01
        readonly byte[] _pram = new byte[256];   // Parameter RAM (256 bytes for 343-0042-B)
        readonly bool _isBigPram;
        readonly string _nvramId;

        // True once the guest has written any PRAM byte through the serial protocol since the last
        // ClearNvramDirty(). Lets the persistence framework skip rewriting an unchanged PRAM file.
        bool _nvramDirty;

        byte _ceState;      // Chip enable (active low — 0 = enabled)
        byte _clkState;     // Clock line state
        byte _dataLatch;    // Data input latch (written by host)
        byte _dataOut;      // Data output bit (read by host)
        byte _dataByte;     // Shift register for serial data
        byte _bitCount;     // Number of bits shifted
        byte _dataDir;      // 0 = host→RTC, 1 = RTC→host
        byte _cmd;          // Command byte being processed
        byte _writeProtect; // Write protect flag (bit 7)
        byte _testRegister; // Test register: bits 7 and 6, the two device control bits
        byte _xpAddr;       // Extended PRAM address
        RTCState _state;    // State machine state

        int _clocksIntoSecond;  // clocks of the crystal since the last whole second
        DeviceWake? _wake;      // ends the sleep between two seconds, see ClocksUntilWork

        uint _startAddress;
        uint _endAddress;
        ushort _memoryType;

        #endregion Fields

        #region Constants

        /// <summary>
        /// The clock of the chip, a 32.768 kHz watch crystal. The machine registers the chip with its
        /// scheduler at this rate, and the seconds go up once in this many clocks.
        /// </summary>
        public const int CrystalHz = 32_768;

        // Where the one-second line goes up again; it goes down with the second.
        private const int LineRises = CrystalHz / 2;

        /// <summary>Default seconds value at construction — approximately year 2000 (3,029,529,600 since 1904-01-01).</summary>
        const uint DefaultSeconds = 0xB4929E00u;

        #endregion Constants

        #region Events

        /// <summary>
        /// Raised when a PRAM byte is modified through the serial protocol.
        /// Fires after the byte has been stored. Useful for host persistence
        /// hooks that mirror PRAM changes to disk immediately.
        /// </summary>
        public event MacRTCPramChanged? OnPramChanged;

        /// <summary>
        /// Raised when the one-second line goes up or down: "a line that can be used by the VIA to
        /// generate an interrupt once each second" (Inside Macintosh, volume III, page III-36).
        /// </summary>
        /// <remarks>
        /// The line goes down when the seconds go up. The manual gives neither the edge nor how long
        /// the line stays down; half a second is an assumption. The interrupt comes once a second
        /// whichever edge the program picks in the VIA.
        /// </remarks>
        public event MacRTCOneSecondLine? OnOneSecondLine;

        /// <summary>Raised each time a read command resolves a register byte (diagnostics/tests).</summary>
        public event MacRTCRegisterRead? OnRegisterRead;

        #endregion Events

        #region Constructor

        /// <summary>
        /// Create a Mac RTC chip. The chip does not own an address range; the
        /// host machine attaches it to the bus and calls
        /// <see cref="SetAddressRange(uint, uint)"/>.
        /// </summary>
        /// <param name="name">Diagnostic name shown in logs / UI.</param>
        /// <param name="isBigPram">True for 343-0042-B (256 bytes PRAM), false for 343-0040 (20 bytes).</param>
        /// <param name="nvramId">
        /// The name of the file the framework keeps the PRAM in (without <c>.bin</c>). Macintosh
        /// models that share a folder need one name each, because their settings differ.
        /// </param>
        public MacRTC(string name = "MacRTC", bool isBigPram = true, string nvramId = "pram")
        {
            Name = name;
            _isBigPram = isBigPram;
            _nvramId = nvramId;

            // Set a reasonable default time: seconds since 1904-01-01
            // Approximate year 2000 = 3,029,529,600 seconds = 0xB492_9E00
            SetSeconds(DefaultSeconds);

            // Initialise PRAM with Apple defaults so the boot ROM doesn't
            // treat an all-zero PRAM as "battery dead" and enter a retry
            // loop. The signature 0xA5 0x5A at bytes 0x00-0x01 is what the
            // Mac OS Memory Manager and the IIci POST validate; without it
            // the ROM repeatedly reads PRAM looking for a stable signature.
            //
            // Layout per Inside Macintosh: "The Operating System Utilities"
            // chapter (PRAM section) and Apple Technical Note FL14 (PRAM):
            //   0x00-0x01  signature bytes (0xA5 0x5A on a Mac IIci)
            //   0x08       display mode (0x01 = 4-bit/256-color)
            //   0x10       boot device SCSI ID (0)
            //   0x30-0x33  default time (seconds since 1904)
            //   0x40       misc flags
            //   0x77       startup-disk index
            //   0x8A       memory mode (0x05 = 32-bit addressing on)
            //   0xFE-0xFF  16-bit checksum over bytes 0x00-0xFD
            InitDefaultPram();
        }

        /// <summary>
        /// Pre-populate the PRAM with Apple-standard defaults + valid
        /// checksum so the IIci/Mac II POST sees a "good" battery-backed
        /// PRAM image instead of treating it as "dead battery".
        /// </summary>
        private void InitDefaultPram()
        {
            for (int i = 0; i < _pram.Length; i++) _pram[i] = 0;

            _pram[0x00] = 0xA5; // signature byte 1
            _pram[0x01] = 0x5A; // signature byte 2
            _pram[0x08] = 0x01; // display mode
            _pram[0x10] = 0x00; // boot device SCSI ID
            _pram[0x30] = (byte)(DefaultSeconds & 0xFF);
            _pram[0x31] = (byte)((DefaultSeconds >> 8) & 0xFF);
            _pram[0x32] = (byte)((DefaultSeconds >> 16) & 0xFF);
            _pram[0x33] = (byte)((DefaultSeconds >> 24) & 0xFF);
            _pram[0x40] = 0x01; // misc flags
            _pram[0x77] = 0x01; // startup disk
            _pram[0x8A] = 0x05; // 32-bit addressing enabled (Mac IIci is 32-bit clean)

            // 16-bit checksum over bytes 0x00-0xFD, stored big-endian at 0xFE-0xFF
            ushort sum = 0;
            for (int i = 0; i < 0xFE; i++) sum += _pram[i];
            _pram[0xFE] = (byte)(sum >> 8);
            _pram[0xFF] = (byte)(sum & 0xFF);
        }

        #endregion Constructor

        #region Properties

        /// <summary>Current seconds value (32-bit, since 1904-01-01).</summary>
        /// <remarks>
        /// Returns the internal counter (advanced by <see cref="Clock()"/>).
        /// When <see cref="UseHostClock"/> is true, register reads will
        /// override this with the live host-time conversion at read time;
        /// the internal counter is left untouched (still advances via
        /// <see cref="Clock()"/>, just isn't what the host sees).
        /// </remarks>
        public uint Seconds
        {
            get { return (uint)(_seconds[0] | (_seconds[1] << 8) | (_seconds[2] << 16) | (_seconds[3] << 24)); }
        }

        /// <summary>
        /// When true, register reads of the seconds counter return the live
        /// host wall-clock time (converted to seconds since 1904-01-01,
        /// the Mac epoch) instead of the internal advancing counter.
        /// </summary>
        /// <remarks>
        /// <para>Use case: avoid the "wrong date" effect on cold boot when
        /// the emulator is launched from real wall time — Mac OS treats a
        /// seconds value of 0 as "battery dead, reset to default" and will
        /// pop the "please set the date" dialog; passing the real host
        /// time through makes the desktop come up with today's date.</para>
        ///
        /// <para>Default: <b>true</b> — the host's wall-clock time is what
        /// a Mac user almost always wants. The deterministic
        /// <see cref="DefaultSeconds"/>-plus-tick-advance behaviour is
        /// still available by setting this to false (e.g. for replay-style
        /// tests that need a stable clock).</para>
        ///
        /// <para>If the BIOS/Mac OS ever WRITES the seconds counter back
        /// (e.g. user sets the date via the control panel), the write goes
        /// into the internal counter as usual — the host-clock pass-through
        /// only affects READS. After a host-clock-read session ends, the
        /// internal counter still reflects the original starting point plus
        /// any tick-advance.</para>
        /// </remarks>
        public bool UseHostClock { get; set; } = true;

        /// <summary>
        /// Number of seconds between the Mac epoch (1904-01-01 00:00:00 GMT)
        /// and the Unix epoch (1970-01-01 00:00:00 GMT) — 66 years including
        /// 17 leap days = (66 * 365 + 17) * 86400 = 2,082,844,800.
        /// </summary>
        const long MacEpochOffsetFromUnix = 2_082_844_800L;

        /// <inheritdoc/>
        /// <remarks>
        /// The register number is the one in bits 2-6 of the command byte. The serial line between the chip and the
        /// VIA is not used, so a command on its way is not disturbed.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            if (registerIndex < 0 || registerIndex > 31) return 0;
            if (registerIndex < 8) return SecondsByte(registerIndex & 3);
            if (registerIndex == (int)MacRtcRegister.Test) return _testRegister;
            if (registerIndex == (int)MacRtcRegister.WriteProtect) return _writeProtect;
            return registerIndex < 12 || registerIndex > 15 ? _pram[registerIndex] : (byte)0;
        }

        /// <summary>
        /// Compute the current seconds-since-Mac-epoch from the host clock.
        /// Used when <see cref="UseHostClock"/> is true.
        /// </summary>
        private static uint GetHostSecondsMacEpoch()
        {
            long unixSeconds = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            // Mac epoch is 1904-01-01; Unix epoch is 1970-01-01.
            return (uint)(unixSeconds + MacEpochOffsetFromUnix);
        }

        /// <summary>Whether write protection is enabled.</summary>
        public bool WriteProtected => (_writeProtect & 0x80) != 0;

        /// <summary>True when the chip is currently selected (CE pin active-low asserted).</summary>
        public bool Enabled => _ceState == 0;

        /// <summary>
        /// Current data output bit (RTC → host direction) latched onto the
        /// serial DATA line on the falling edge of CLK while sending a byte.
        /// </summary>
        public bool DataOut => _dataOut != 0;

        /// <summary>True when the chip is wired with the 256-byte PRAM (343-0042-B).</summary>
        public bool IsBigPram => _isBigPram;

        /// <summary>Total PRAM size in bytes (256 for 343-0042-B; the 343-0040 still occupies the same array but only the lower 20 entries are addressable through the protocol).</summary>
        public int PramSize => _pram.Length;

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        #endregion Properties

        #region Public methods — Address / IMemoryDevice

        /// <summary>
        /// Configure the address window owned by this chip on the system bus.
        /// Called by the host machine when attaching the chip; the chip otherwise
        /// reports an empty range.
        /// </summary>
        /// <param name="startAddress">First address (inclusive).</param>
        /// <param name="endAddress">Last address (inclusive).</param>
        public void SetAddressRange(uint startAddress, uint endAddress)
        {
            _startAddress = startAddress;
            _endAddress = endAddress;
            OnAddressesChanged();
        }

        /// <summary>
        /// Memory-mapped read. The Mac RTC has no parallel data bus; reads return
        /// the current serial data-out bit in bit 0 for hosts that prefer to
        /// poll through the bus rather than via VIA wiring.
        /// </summary>
        public byte ReadByte(uint address)
        {
            return (byte)(_dataOut & 0x01);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <summary>
        /// Memory-mapped write. The Mac RTC has no parallel data bus; writes are
        /// interpreted as a single bit on the serial DATA-in pin (bit 0).
        /// </summary>
        public void WriteByte(uint address, byte value)
        {
            _dataLatch = (byte)(value & 0x01);
        }

        #endregion Public methods — Address / IMemoryDevice

        #region Public methods — Direct PRAM access (debug / persistence)

        /// <summary>Read a PRAM byte directly (for testing/debugging).</summary>
        public byte ReadPRAM(int address)
        {
            if (address < 0 || address >= 256) return 0;
            return _pram[address];
        }

        /// <summary>Write a PRAM byte directly (for testing/debugging).</summary>
        public void WritePRAM(int address, byte value)
        {
            if (address >= 0 && address < 256)
                _pram[address] = value;
        }

        /// <summary>
        /// Capture a snapshot of the full 256-byte PRAM image. Hosts persist this
        /// to disk to emulate the battery backup of the real hardware.
        /// </summary>
        /// <returns>A new array containing the current PRAM contents.</returns>
        public byte[] GetPramSnapshot()
        {
            byte[] snap = new byte[_pram.Length];
            Buffer.BlockCopy(_pram, 0, snap, 0, _pram.Length);
            return snap;
        }

        /// <summary>
        /// Load a PRAM image previously captured with <see cref="GetPramSnapshot"/>.
        /// Bytes beyond the chip's PRAM size are ignored; if the input is shorter
        /// than the PRAM, the remaining bytes are left untouched.
        /// </summary>
        /// <param name="snapshot">PRAM bytes to restore.</param>
        public void LoadPramSnapshot(ReadOnlySpan<byte> snapshot)
        {
            int n = snapshot.Length < _pram.Length ? snapshot.Length : _pram.Length;
            for (int i = 0; i < n; i++)
                _pram[i] = snapshot[i];
        }

        #endregion Public methods — Direct PRAM access

        #region IBatteryBackedMemory — generic persistence surface

        /// <inheritdoc/>
        /// <remarks>The name given to the constructor; the framework saves the PRAM to <c>Nvram/NAME.bin</c>.</remarks>
        public string NvramId => _nvramId;

        /// <inheritdoc/>
        public int NvramSize => _pram.Length;

        /// <inheritdoc/>
        /// <remarks>Set by <see cref="WritePram"/> on any guest PRAM write; cleared after a save.</remarks>
        public bool NvramDirty => _nvramDirty;

        /// <inheritdoc/>
        public byte[] GetNvramSnapshot() => GetPramSnapshot();

        /// <inheritdoc/>
        /// <remarks>Restoring the saved coin-cell image is not a guest write, so it does NOT set dirty.</remarks>
        public void LoadNvramSnapshot(ReadOnlySpan<byte> data) => LoadPramSnapshot(data);

        /// <inheritdoc/>
        public void ClearNvramDirty() => _nvramDirty = false;

        #endregion IBatteryBackedMemory — generic persistence surface

        /// <summary>
        /// Single chokepoint for every guest PRAM write (classic groups 8-11 / 16-31 and extended
        /// XPRAM): store the byte, mark the NVRAM dirty for persistence, and notify listeners. Loads
        /// via <see cref="LoadPramSnapshot"/> deliberately bypass this so they don't mark the image
        /// dirty.
        /// </summary>
        /// <param name="address">PRAM byte address (0..255).</param>
        /// <param name="value">The byte the guest wrote.</param>
        private void WritePram(int address, byte value)
        {
            _pram[address] = value;
            _nvramDirty = true;
            OnPramChanged?.Invoke(address, value);
        }

        #region Public methods — Serial / pin interface

        /// <summary>
        /// Set the chip enable line. Active LOW: 0 = enabled, 1 = disabled.
        /// Asserting CE (0→1 or 1→0 transition) aborts any in-progress transaction.
        /// </summary>
        public void SetCE(int state)
        {
            if (state != 0 && _ceState == 0)
            {
                // CE going high (disabled) — abort
                _dataByte = 0;
                _bitCount = 0;
                _dataDir = 0;
                _dataOut = 0;
                _state = RTCState.Normal;
            }
            else if (state == 0 && _ceState != 0)
            {
                // CE going low (enabled) — abort and prepare
                _dataByte = 0;
                _bitCount = 0;
                _dataDir = 0;
                _dataOut = 0;
                _state = RTCState.Normal;
            }

            _ceState = (byte)(state != 0 ? 1 : 0);
        }

        /// <summary>
        /// Set the clock line. A bit from the host is taken when the line goes to 1, a bit for the
        /// host is put out when the line goes to 0.
        /// </summary>
        /// <param name="state">
        /// The level of the line: 0 is low, anything else is high.
        /// </param>
        /// <remarks>
        /// Inside Macintosh, volume III, page III-37. Sending: "set the rTCClk bit to 0, then set the
        /// rTCData bit to the value of the first (high-order) bit of your data byte. Then raise the
        /// data-clock bit": the data line is right when the clock goes up, and still holds the bit
        /// before it, or anything at all, when the clock goes down. Receiving, after the last bit of
        /// the command is clocked out: "lower the data-clock bit and read the first (high-order) bit".
        /// </remarks>
        public void SetCLK(int state)
        {
            byte level = (byte)(state != 0 ? 1 : 0);
            if (level == _clkState)
                return;
            _clkState = level;

            // The chip listens and answers only while the enable line is low.
            if (_ceState != 0)
                return;

            if (level != 0 && _dataDir == 0)
                TakeBit(_dataLatch & 0x01);
            else if (level == 0 && _dataDir != 0)
                PutOutBit();
        }

        /// <summary>
        /// Read the data output bit (RTC→host direction).
        /// </summary>
        public int ReadData()
        {
            return _dataOut;
        }

        /// <summary>
        /// Write the data input bit (host→RTC direction).
        /// </summary>
        public void WriteData(int state)
        {
            _dataLatch = (byte)(state != 0 ? 1 : 0);
        }

        /// <summary>
        /// Pin-level convenience: drive the chip-enable input (true = enabled,
        /// matching the conventional logic-high "asserted" sense even though
        /// the underlying pin is active-low).
        /// </summary>
        public void SetEnable(bool enabled) => SetCE(enabled ? 0 : 1);

        /// <summary>Pin-level convenience: drive the serial CLK input.</summary>
        public void SetClock(bool high) => SetCLK(high ? 1 : 0);

        /// <summary>Pin-level convenience: drive the serial DATA-in input.</summary>
        public void SetDataIn(bool high) => WriteData(high ? 1 : 0);

        /// <summary>
        /// One clock of the crystal.
        /// </summary>
        public void Clock()
        {
            AdvanceClocks(1);
        }

        /// <inheritdoc/>
        public override void Clock(in SchedulerTick tick)
        {
            AdvanceClocks(tick.Clocks);
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
        }

        /// <summary>
        /// Answers how many clocks can pass before the one-second line changes.
        /// </summary>
        /// <remarks>
        /// All other clocks only count, and nothing a program can read moves with the count. So only a
        /// reset, which starts the count again, has to wake the chip.
        /// </remarks>
        /// <returns>
        /// The clocks to skip.
        /// </returns>
        public long ClocksUntilWork()
        {
            int next = _clocksIntoSecond < LineRises ? LineRises : CrystalHz;
            return next - _clocksIntoSecond - 1;
        }

        /// <inheritdoc/>
        public override void Tick()
        {
            Clock();
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            // PRAM is battery-backed in real hardware — Reset MUST NOT clear it
            // or the user's preferences would vanish on every power-on. Same for
            // the running seconds counter.
            _wake?.Invoke();
            _ceState = 1; // CE disabled (active low)
            _clkState = 0;
            _bitCount = 0;
            _dataDir = 0;
            _dataOut = 0;
            _dataByte = 0;
            _cmd = 0;
            _writeProtect = 0;
            _testRegister = 0;
            _xpAddr = 0;
            _state = RTCState.Normal;
            _clocksIntoSecond = 0;
        }

        #endregion Public methods — Serial / pin interface

        #region Private methods

        // One byte of the seconds, 0 the lowest.
        // When UseHostClock is enabled, compute live host
        // time (in Mac epoch seconds) at read time and
        // return the requested byte from it. Leaves the
        // internal counter alone — see UseHostClock docs.
        private byte SecondsByte(int number)
        {
            if (UseHostClock) return (byte)((GetHostSecondsMacEpoch() >> (number * 8)) & 0xFF);
            return _seconds[number];
        }

        /// <summary>Set the 32-bit seconds counter.</summary>
        private void SetSeconds(uint value)
        {
            _seconds[0] = (byte)(value & 0xFF);
            _seconds[1] = (byte)((value >> 8) & 0xFF);
            _seconds[2] = (byte)((value >> 16) & 0xFF);
            _seconds[3] = (byte)((value >> 24) & 0xFF);
        }

        // Clocks of the crystal, one or, after a sleep, many.
        private void AdvanceClocks(long clocks)
        {
            while (clocks > 0)
            {
                // The clocks that only count are taken in one step, the one after them by itself.
                long quiet = Math.Min(clocks, ClocksUntilWork());
                _clocksIntoSecond += (int)quiet;
                clocks -= quiet;
                if (clocks == 0) return;
                clocks--;
                _clocksIntoSecond++;
                if (_clocksIntoSecond == LineRises)
                {
                    OnOneSecondLine?.Invoke(true);
                }
                else
                {
                    _clocksIntoSecond = 0;
                    AdvanceSeconds();
                    OnOneSecondLine?.Invoke(false);
                }
            }
        }

        /// <summary>Increment the seconds counter by 1.</summary>
        private void AdvanceSeconds()
        {
            uint s = Seconds + 1;
            SetSeconds(s);
        }

        /// <summary>
        /// Fires for each command/data byte the host sends to the RTC.
        /// Used by external tracers (see <c>RealRom_TraceRtc_5MInstr</c>).
        /// </summary>
        public event System.Action<byte>? OnByteReceived;

        /// <summary>
        /// Fires when the RTC begins shifting out a byte to the host
        /// (after a read command). Carries the byte value about to be shifted.
        /// </summary>
        public event System.Action<byte>? OnByteSent;

        /// <summary>
        /// Takes one bit of a command or data byte from the host, the highest first.
        /// </summary>
        /// <param name="data">
        /// The bit, 0 or 1.
        /// </param>
        private void TakeBit(int data)
        {
            _dataByte = (byte)((_dataByte << 1) | (data != 0 ? 1 : 0));
            _bitCount++;

            if (_bitCount == 8)
            {
                OnByteReceived?.Invoke(_dataByte);
                ExecuteCommand(_dataByte);
                if (_dataDir != 0)
                    OnByteSent?.Invoke(_dataByte);
            }
        }

        /// <summary>
        /// Puts the next bit of the answer on the data line, the highest first.
        /// </summary>
        private void PutOutBit()
        {
            _bitCount--;
            _dataOut = (byte)((_dataByte >> _bitCount) & 0x01);
        }

        /// <summary>
        /// Execute a command byte. Called after 8 bits have been received.
        /// Handles the RTC state machine for reads, writes, and extended PRAM.
        /// </summary>
        private void ExecuteCommand(int data)
        {
            if (_state == RTCState.XPCommand)
            {
                // Extended PRAM: second byte contains address within sector
                _xpAddr = (byte)(((_cmd & 7) << 5) | ((data & 0x7C) >> 2));
                if ((_cmd & 0x80) != 0)
                {
                    // Read extended PRAM
                    _dataDir = 1;
                    _dataByte = _pram[_xpAddr];
                    _bitCount = 8;
                    _state = RTCState.Normal;
                }
                else
                {
                    // Write extended PRAM — wait for data byte
                    _state = RTCState.XPWrite;
                    _dataByte = 0;
                    _bitCount = 0;
                }
            }
            else if (_state == RTCState.XPWrite)
            {
                if (!WriteProtected)
                {
                    WritePram(_xpAddr, (byte)data);
                }
                _state = RTCState.Normal;
            }
            else if (_state == RTCState.Write)
            {
                _state = RTCState.Normal;

                int regAddr = (_cmd >> 2) & 0x1F;
                if (WriteProtected && regAddr != 13)
                    return;

                switch (regAddr)
                {
                    case 0:
                    case 1:
                    case 2:
                    case 3:
                    case 4:
                    case 5:
                    case 6:
                    case 7:
                        _seconds[regAddr & 3] = (byte)data;
                        break;

                    case 8:
                    case 9:
                    case 10:
                    case 11:
                        WritePram(regAddr, (byte)data);
                        break;

                    case 12: // Test register
                        // "The two highest-order bits (bits 7 and 6) of the test register are used as
                        // device control bits during testing" (Inside Macintosh, volume III, page III-37).
                        // The page says that setting them "will interfere with normal clock counting"
                        // and not how, so the bits are kept and the clock here counts on.
                        _testRegister = (byte)(data & 0xC0);
                        break;

                    case 13: // Write protect
                        _writeProtect = (byte)(data & 0x80);
                        break;

                    case 16:
                    case 17:
                    case 18:
                    case 19:
                    case 20:
                    case 21:
                    case 22:
                    case 23:
                    case 24:
                    case 25:
                    case 26:
                    case 27:
                    case 28:
                    case 29:
                    case 30:
                    case 31:
                        WritePram(regAddr, (byte)data);
                        break;
                }
            }
            else // Normal state — first command byte
            {
                _cmd = (byte)_dataByte;

                if ((_cmd & 0x78) == 0x38) // Extended command (0111_0xxx)
                {
                    _state = RTCState.XPCommand;
                    _dataByte = 0;
                    _bitCount = 0;
                }
                else if ((_cmd & 0x80) != 0)
                {
                    // Read command
                    _state = RTCState.Normal;
                    _dataDir = 1;

                    int regAddr = (_cmd >> 2) & 0x1F;
                    switch (regAddr)
                    {
                        case 0:
                        case 1:
                        case 2:
                        case 3:
                        case 4:
                        case 5:
                        case 6:
                        case 7:
                            _dataByte = SecondsByte(regAddr & 3);
                            break;

                        case 8:
                        case 9:
                        case 10:
                        case 11:
                            _dataByte = _pram[regAddr];
                            break;

                        case 16:
                        case 17:
                        case 18:
                        case 19:
                        case 20:
                        case 21:
                        case 22:
                        case 23:
                        case 24:
                        case 25:
                        case 26:
                        case 27:
                        case 28:
                        case 29:
                        case 30:
                        case 31:
                            _dataByte = _pram[regAddr];
                            break;

                        default:
                            _dataByte = 0;
                            break;
                    }

                    _bitCount = 8;
                    Logger.Log($"{Name}: read reg 0x{regAddr:X2} -> 0x{_dataByte:X2}", Logger.LogLevel.Device);
                    OnRegisterRead?.Invoke(regAddr, _dataByte);
                }
                else
                {
                    // Write command — wait for data byte
                    _state = RTCState.Write;
                    _dataByte = 0;
                    _bitCount = 0;
                }
            }
        }

        #endregion Private methods

        #region Nested types

        /// <summary>RTC command processing state machine states.</summary>
        enum RTCState
        {
            /// <summary>Waiting for command byte.</summary>
            Normal = 0,

            /// <summary>Waiting for data byte (register write).</summary>
            Write = 1,

            /// <summary>Extended PRAM: waiting for address byte.</summary>
            XPCommand = 2,

            /// <summary>Extended PRAM: waiting for data byte (write).</summary>
            XPWrite = 3
        }

        #endregion Nested types
    }
}
