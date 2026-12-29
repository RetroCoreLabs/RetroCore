//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Atari.Rtc
{
    /// <summary>Supplies the wall-clock time the RTC reports — injectable so tests can pin a fixed instant.</summary>
    /// <returns>The current local date and time.</returns>
    public delegate DateTime RtcTimeProvider();

    /// <summary>
    /// Ricoh RP5C15 real-time clock as fitted to the Atari Mega ST (and Mega STE).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Memory-mapped at <c>$FFFC21–$FFFC3F</c> on the odd bytes only — each
    /// register is a single 4-bit BCD digit on D0-D3 (the chip has no D4-D7), so
    /// consecutive digits sit two bytes apart and the even bytes in the window are
    /// not the RTC (they read open-bus <c>$FF</c>). TOS / EmuTOS read these digits
    /// at boot to seed the GEMDOS date and time.
    /// </para>
    /// <para>
    /// The clock is read-only here: each register read returns the corresponding
    /// digit of the live host time (the chip is a window onto the host clock, like
    /// Hatari <c>rtc.c</c>), and writes to the time digits are ignored. Only the
    /// mode register's bank-select bit and the TOS-1.0x "fake AM/AMZ" minute
    /// latches (used when BANK=1) are writable. The year is reported as
    /// "years since 1980" (the GEMDOS epoch), matching the Mega ST firmware.
    /// </para>
    /// <para>
    /// The register layout and behaviour are ported from Hatari <c>rtc.c</c>
    /// (BANK=0 normal mode; BANK=1 alarm registers are faked exactly as TOS 1.0x
    /// expects). Time is taken from an injectable <see cref="RtcTimeProvider"/> so
    /// unit tests can assert against a fixed instant.
    /// </para>
    /// <para>
    /// The machine keeps no file for this chip. Its register table (Ricoh data sheet EK-086-9908,
    /// "Address mapping") has the time, the alarm, the clock output, the 12/24-hour choice and the
    /// leap-year counter, and no RAM a program could keep settings in. Of these only the time is
    /// modelled, and that is the host's; the two minute latches only answer TOS's test for the chip.
    /// </para>
    /// </remarks>
    [Chip(32_768,
        Name = "RP5C15 RTC",
        Manufacturer = "Ricoh",
        Description = "Mega ST real-time clock — 4-bit BCD date/time registers at $FFFC21-$FFFC3F (odd bytes).",
        PartNumber = "RP5C15",
        Year = 1985)]
    [ChipRegisterMap(typeof(AtariMegaStRtcRegister))]
    public sealed class AtariMegaStRtc : ChipBase, IMemoryDevice
    {
        private const uint Base = 0xFFFC21;
        private const uint End = 0xFFFC3F;

        private readonly RtcTimeProvider _timeProvider;

        // Mode register ($FFFC3B). Bit 0 = bank select (0 = clock, 1 = alarm/config).
        private byte _mode;
        private bool _bank;

        // BANK=1 "fake" minute latches that TOS 1.0x reads back (Hatari fake_am/amz).
        private byte _fakeAm;
        private byte _fakeAmz;

        private ushort _memoryType;

        /// <summary>Diagnostic count of register reads (odd-address) — proves the firmware actually reads the clock.</summary>
        public long RegisterReadCount { get; private set; }

        /// <summary>Construct the Mega ST RP5C15 RTC mapped at <c>$FFFC21–$FFFC3F</c>.</summary>
        /// <param name="timeProvider">Wall-clock source; defaults to <see cref="DateTime.Now"/> when null.</param>
        /// <param name="name">Diagnostic name shown in logs / UI.</param>
        public AtariMegaStRtc(RtcTimeProvider? timeProvider = null, string name = "RP5C15-RTC")
        {
            Name = name;
            _timeProvider = timeProvider ?? (() => DateTime.Now);
        }

        /// <inheritdoc/>
        public uint StartAddress => Base;

        /// <inheritdoc/>
        public uint EndAddress => End;

        /// <inheritdoc/>
        public uint Size => End - Base + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= Base && address <= End;

        /// <inheritdoc/>
        public override void Reset()
        {
            _mode = 0;
            _bank = false;
            _fakeAm = 0;
            _fakeAmz = 0;
            RegisterReadCount = 0;
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address) => ReadImpl(address, peek: false);

        /// <inheritdoc/>
        public byte PeekByte(uint address) => ReadImpl(address, peek: true);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            // Only odd bytes are RTC registers; even bytes in the window are not wired.
            if ((address & 1) == 0) return;

            switch (address)
            {
                case 0xFFFC25:
                    // Minutes units — writable only in BANK=1 (TOS 1.0x fake AM latch).
                    if (_bank) _fakeAm = (byte)((value & 0x0F) | 0xF0);
                    break;
                case 0xFFFC27:
                    // Minutes tens — writable only in BANK=1 (TOS 1.0x fake AMZ latch).
                    if (_bank) _fakeAmz = (byte)((value & 0x0F) | 0xF0);
                    break;
                case 0xFFFC3B:
                    // Mode register — bit 0 selects the bank.
                    _mode = value;
                    _bank = (value & 1) != 0;
                    break;
                default:
                    // Time digits + test/reset registers: the clock is host-driven,
                    // so setting the time is ignored (matches Hatari rtc.c).
                    break;
            }
        }

        /// <summary>
        /// Shared read path. Returns the BCD digit / register byte for the given
        /// odd address; even bytes and unmapped registers read open-bus <c>$FF</c>.
        /// </summary>
        /// <param name="address">Address being read.</param>
        /// <param name="peek">When true, do not advance the diagnostic read counter (debug-safe inspection).</param>
        /// <returns>The register value.</returns>
        private byte ReadImpl(uint address, bool peek)
        {
            // Even bytes in the window are not RTC registers — open bus.
            if ((address & 1) == 0) return 0xFF;

            if (!peek) RegisterReadCount++;

            DateTime now = _timeProvider();
            switch (address)
            {
                case 0xFFFC21: return (byte)(now.Second % 10);           // seconds units
                case 0xFFFC23: return (byte)(now.Second / 10);           // seconds tens
                case 0xFFFC25: return _bank ? _fakeAm : (byte)(now.Minute % 10);  // minutes units
                case 0xFFFC27: return _bank ? _fakeAmz : (byte)(now.Minute / 10); // minutes tens
                case 0xFFFC29: return (byte)(now.Hour % 10);             // hours units
                case 0xFFFC2B: return (byte)(now.Hour / 10);             // hours tens
                case 0xFFFC2D: return (byte)(int)now.DayOfWeek;          // weekday (0 = Sunday)
                case 0xFFFC2F: return (byte)(now.Day % 10);              // day units
                case 0xFFFC31: return (byte)(now.Day / 10);              // day tens
                case 0xFFFC33: return (byte)(now.Month % 10);            // month units (1-12)
                case 0xFFFC35: return (byte)(now.Month / 10);            // month tens
                case 0xFFFC37: return (byte)(YearsSince1980(now) % 10);  // year units
                case 0xFFFC39: return (byte)((YearsSince1980(now) / 10) % 10);    // year tens
                case 0xFFFC3B: return (byte)((_mode & 0x0F) | 0xF0);     // mode (high nibble reads 1)
                default: return 0xFF;                                    // test/reset + gaps: open bus
            }
        }

        /// <summary>GEMDOS-epoch year (years since 1980) for the RP5C15's two-digit year field.</summary>
        /// <param name="now">The current time.</param>
        /// <returns>Years elapsed since 1980 (0-99 wraps the 2-digit field).</returns>
        private static int YearsSince1980(DateTime now)
        {
            int y = now.Year - 1980;
            return y < 0 ? 0 : y;
        }
    }
}
