//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.MOS.Rtc.MSM58321
{
    /// <summary>
    /// Supplies the wall-clock instant the RTC reports. Injectable so unit tests can pin a
    /// fixed moment (the chip defaults to <see cref="DateTime.Now"/> so a running machine shows
    /// the real time).
    /// </summary>
    /// <returns>The current local date and time.</returns>
    public delegate DateTime Msm58321TimeProvider();

    /// <summary>
    /// Raised whenever the RTC drives its 4-bit data bus (D0-D3). The machine wires this to
    /// <c>MOS6522VIA.SetPortAInput</c> so a guest read of VIA1 port A returns the RTC nibble.
    /// </summary>
    /// <param name="nibble">The 4-bit value the RTC is presenting on D0-D3 (or <c>0x0F</c> when released).</param>
    public delegate void Msm58321DataOut(byte nibble);

    /// <summary>
    /// OKI MSM58321RS real-time clock / calendar, as fitted to the Commodore LCD prototype (1985).
    /// </summary>
    /// <remarks>
    /// <para><b>Wiring on the Commodore LCD.</b> The chip has no address bus — it is driven entirely
    /// over VIA1 port A, a 4-bit bidirectional data bus plus three level-sensitive strobes:
    ///  - PA0-3 = D0-D3 (the bidirectional nibble bus),
    ///  - PA4 = READ strobe, PA5 = WRITE strobe, PA6 = ADDRESS-WRITE strobe,
    ///  - CS1 is tied permanently HIGH, CS2 = VIA0 port A bit 1,
    ///  - the BUSY output is wired to VIA1 PA7 (we always report "not busy" so reads never stall).
    /// The CPU first pulses ADDRESS-WRITE with a register index on D0-3 to select one of 16 nibble
    /// registers, then pulses READ (the chip drives the register's nibble back onto D0-3) or WRITE
    /// (the chip latches D0-3 into the selected register).</para>
    ///
    /// <para><b>16 nibble registers</b> (4-bit BCD digit pairs):
    /// 0=S1 1=S10 2=MI1 3=MI10 4=H1 5=H10 6=W 7=D1 8=D10 9=MO1 10=MO10 11=Y1 12=Y10 13=RESET 14=REF0 15=REF1.
    /// On output, REGISTER_RESET(13) reads 0 and REGISTER_W(6) reads <c>reg[W]-1</c> (the weekday is
    /// stored 1-based but read 0-based, with 0 = Sunday). Hours are reported in 24-hour mode: H10 carries
    /// the hour-tens digit OR'd with the 24-hour flag (bit 3); the Commodore LCD KERNAL does the
    /// 12-hour AM/PM conversion in software for its picker clock. The year is offset from 1984
    /// (the Commodore LCD's epoch — <c>set_year0(1984)</c>), matching the prototype firmware.</para>
    ///
    /// <para><b>Live host clock.</b> Unlike a real chip (whose registers you write to set the time),
    /// the time registers here are refreshed from an injectable <see cref="Msm58321TimeProvider"/> so
    /// the picker always shows the wall clock. Guest writes to the time digits are accepted into the
    /// register array but are overwritten by the next snapshot — exactly so the frozen
    /// "12:59:59 AM SUNDAY / DECEMBER 31,2083" default the KERNAL writes cannot stick. To keep a single
    /// multi-register read burst self-consistent (seconds must not roll between reading S1 and Y10), the
    /// snapshot is cached and only refreshed when it is older than <see cref="SnapshotHoldMs"/> of real
    /// wall time — far longer than a read burst, far shorter than a visible clock tick.</para>
    ///
    /// <para><b>Clean-room.</b> Register layout and the input/output strobe behaviour are implemented
    /// from the OKI MSM58321 datasheet; MAME's <c>msm58321.cpp</c> and the Commodore LCD machine
    /// driver <c>clcd.cpp</c> were consulted as behavioural specifications only — no code was copied.</para>
    /// </remarks>
    [Chip(32_768,
        Name = "MSM58321 RTC",
        Description = "OKI MSM58321RS real-time clock/calendar — 16 nibble BCD registers, driven over VIA1 port A on the Commodore LCD.",
        Manufacturer = "OKI",
        PartNumber = "MSM58321RS",
        Year = 1985)]
    public sealed class MSM58321 : ChipBase
    {
        // ── Constants ──────────────────────────────────────────────────────
        // Register indices (datasheet order). 13/14/15 are control/reference, not time digits.
        private const int RegS1 = 0;     // seconds units
        private const int RegS10 = 1;    // seconds tens
        private const int RegMi1 = 2;    // minutes units
        private const int RegMi10 = 3;   // minutes tens
        private const int RegH1 = 4;     // hours units
        private const int RegH10 = 5;    // hours tens (+ PM / 24h flags)
        private const int RegW = 6;      // weekday (stored 1-based, read 0-based)
        private const int RegD1 = 7;     // day-of-month units
        private const int RegD10 = 8;    // day-of-month tens
        private const int RegMo1 = 9;    // month units
        private const int RegMo10 = 10;  // month tens
        private const int RegY1 = 11;    // year units
        private const int RegY10 = 12;   // year tens
        private const int RegReset = 13; // reset register (reads 0)
        private const int RegRef0 = 14;  // reference register 0
        private const int RegRef1 = 15;  // reference register 1

        private const int RegisterCount = 16;

        // H10 flag bits (datasheet): bit 2 = PM (12-hour mode), bit 3 = 24-hour-mode select.
        private const int H10Pm = 4;
        private const int H10_24 = 8;

        // VIA1 port-A bit assignments (the Commodore LCD wiring — see clcd.cpp via1_pa_w).
        private const int BitReadStrobe = 0x10;     // PA4
        private const int BitWriteStrobe = 0x20;    // PA5
        private const int BitAddressWrite = 0x40;   // PA6

        // The Commodore LCD's RTC epoch — years are reported relative to 1984 (clcd.cpp set_year0).
        private const int YearEpoch = 1984;

        // Released bus level: when the chip is not selected-for-read it floats its open-drain
        // data lines, which the VIA pulls up to all-ones (0x0F on the 4-bit bus).
        private const byte BusReleased = 0x0F;

        /// <summary>
        /// How long (in real wall-clock milliseconds) a single time snapshot is reused before being
        /// refreshed. Must comfortably exceed one full multi-register read burst (sub-millisecond) so
        /// the seconds value cannot roll mid-burst, while staying short enough that the on-screen clock
        /// still appears to tick. 100 ms is a safe middle ground.
        /// </summary>
        public const long SnapshotHoldMs = 100;

        // ── Fields ─────────────────────────────────────────────────────────
        // The 16 four-bit registers. Only the low nibble of each is meaningful.
        private readonly byte[] _reg = new byte[RegisterCount];

        // Wall-clock source (injectable for deterministic tests; defaults to DateTime.Now).
        private Msm58321TimeProvider _timeProvider;

        // Chip-select / strobe state.
        private bool _cs1;              // tied HIGH on the Commodore LCD
        private bool _cs2;              // driven by VIA0 PA1
        private bool _read;            // last READ strobe level
        private bool _write;           // last WRITE strobe level
        private bool _addressWrite;    // last ADDRESS-WRITE strobe level
        private byte _dataIn;          // last D0-3 written by the CPU
        private int _address = 0x0F;   // currently selected register index

        // Cached snapshot bookkeeping (keeps one read burst self-consistent — see SnapshotHoldMs).
        private long _lastSnapshotMs = long.MinValue;

        // The last nibble we drove onto the bus (so OnDataOut only fires on a real change, like the chip).
        private byte _dataOut = BusReleased;

        // ── Delegates / events ─────────────────────────────────────────────
        /// <summary>
        /// Fires whenever the RTC changes the nibble it presents on D0-3. The machine subscribes and
        /// forwards the value to <c>MOS6522VIA.SetPortAInput</c> so the guest can read the clock.
        /// </summary>
        public Msm58321DataOut? OnDataOut;

        // ── Constructors ───────────────────────────────────────────────────
        /// <summary>
        /// Construct the MSM58321 RTC. CS1 comes up HIGH (tied high on the Commodore LCD board).
        /// </summary>
        /// <param name="timeProvider">Wall-clock source; defaults to <see cref="DateTime.Now"/> when null.</param>
        /// <param name="name">Diagnostic name shown in logs / UI.</param>
        public MSM58321(Msm58321TimeProvider? timeProvider = null, string name = "MSM58321-RTC")
        {
            Name = name;
            _timeProvider = timeProvider ?? (() => DateTime.Now);
            _cs1 = true;       // CS1 tied high
            Reset();
        }

        // ── Properties ─────────────────────────────────────────────────────
        /// <summary>The currently selected register index (0-15). Diagnostic / test use.</summary>
        public int SelectedAddress => _address;

        /// <summary>
        /// Replace the wall-clock source (test use only — pin a fixed instant for deterministic
        /// register read-back). Forces the next read to re-snapshot.
        /// </summary>
        /// <param name="provider">New time source; ignored when null.</param>
        public void SetTimeProvider(Msm58321TimeProvider provider)
        {
            if (provider == null) return;
            _timeProvider = provider;
            _lastSnapshotMs = long.MinValue;   // force a fresh snapshot on the next read
        }

        /// <summary>DIAG: number of register reads driven onto the bus while selected (CS1&amp;CS2&amp;READ).</summary>
        public long DbgReadCount;

        /// <summary>DIAG: number of CS2 rising edges seen.</summary>
        public long DbgCs2Asserts;

        /// <summary>DIAG: rolling log of the most recent reads as "addr:value" — proves the read sequence.</summary>
        public System.Text.StringBuilder? DbgReadLog;

        // ── Public methods ─────────────────────────────────────────────────
        /// <inheritdoc/>
        public override void Reset()
        {
            // CS1 stays tied high through a reset; clear the rest of the strobe/latch state.
            _cs2 = false;
            _read = false;
            _write = false;
            _addressWrite = false;
            _dataIn = 0;
            _address = 0x0F;
            _lastSnapshotMs = long.MinValue;
            for (int i = 0; i < _reg.Length; i++) _reg[i] = 0;
            // Come up presenting the released (pulled-up) bus level.
            _dataOut = BusReleased;
            OnDataOut?.Invoke(BusReleased);
        }

        /// <summary>
        /// Handle a CPU write to VIA1 port A. Decodes the data nibble and the READ / WRITE /
        /// ADDRESS-WRITE strobes (all level-sensitive) and re-evaluates the chip's input latch and
        /// output bus, exactly as the real chip does when any of those pins change.
        /// </summary>
        /// <param name="portA">The full 8-bit value the CPU drove onto VIA1 port A.</param>
        public void OnViaPortAWrite(byte portA)
        {
            _dataIn = (byte)(portA & 0x0F);
            _read = (portA & BitReadStrobe) != 0;
            _write = (portA & BitWriteStrobe) != 0;
            _addressWrite = (portA & BitAddressWrite) != 0;

            // The CPU presents all bits in one parallel write, so latch the input first (address /
            // register write) and then drive the output bus (read) — mirroring the datasheet order.
            UpdateInput();
            UpdateOutput();
        }

        /// <summary>
        /// Set the CS2 chip-select line (driven by VIA0 port A bit 1). CS1 is tied high, so CS2 alone
        /// gates whether the chip responds.
        /// </summary>
        /// <param name="state">True when CS2 is asserted (chip selected).</param>
        public void SetChipSelect2(bool state)
        {
            if (_cs2 == state) return;
            _cs2 = state;
            if (state) DbgCs2Asserts++;
            // A change in selection re-evaluates both halves (a deselect releases the bus).
            UpdateInput();
            UpdateOutput();
        }

        // ── Private methods ────────────────────────────────────────────────
        // Latch an address (ADDRESS-WRITE high) or a register value (WRITE high) while selected.
        // Time-digit writes are accepted but will be overwritten by the next live snapshot, so the
        // KERNAL's "set the clock to its 2083 default" cannot freeze the displayed time.
        private void UpdateInput()
        {
            if (!(_cs1 && _cs2)) return;

            if (_addressWrite)
                _address = _dataIn & 0x0F;

            if (_write)
            {
                // RESET / reference registers have no storable digit; ignore writes to them.
                if (_address != RegReset && _address != RegRef0 && _address != RegRef1)
                    _reg[_address] = (byte)(_dataIn & 0x0F);
            }
        }

        // Drive the selected register's nibble onto D0-3 while selected-for-read; release otherwise.
        private void UpdateOutput()
        {
            byte data = BusReleased;

            if (_cs1 && _cs2 && _read)
            {
                // Refresh the time registers from the live host clock before reading them out.
                SnapshotTimeIfStale();
                DbgReadCount++;

                switch (_address)
                {
                    case RegReset:
                        data = 0;                                   // RESET register always reads 0
                        break;
                    case RegW:
                        data = (byte)((_reg[RegW] - 1) & 0x0F);     // weekday stored 1-based, read 0-based
                        break;
                    default:
                        data = (byte)(_reg[_address] & 0x0F);
                        break;
                }
            }

            if (_cs1 && _cs2 && _read)
                DbgReadLog?.Append($"{_address:X}:{data:X} ");

            // Only notify on a real change — matches the chip's per-line output handlers.
            if (data != _dataOut)
            {
                _dataOut = data;
                OnDataOut?.Invoke(data);
            }
        }

        // Snapshot the wall clock into the BCD time registers, but reuse a recent snapshot so a single
        // multi-register read burst stays self-consistent (see SnapshotHoldMs).
        private void SnapshotTimeIfStale()
        {
            long nowMs = Environment.TickCount64;
            // long.MinValue sentinel forces the first snapshot; afterwards honour the hold window.
            if (_lastSnapshotMs != long.MinValue && (nowMs - _lastSnapshotMs) < SnapshotHoldMs)
                return;
            _lastSnapshotMs = nowMs;
            LoadTime(_timeProvider());
        }

        // Fill the time registers (0-12) from a DateTime using the Commodore LCD encoding: BCD digit
        // pairs, 24-hour hours (H10 carries the 24-hour flag bit), weekday stored 1-based, year from 1984.
        private void LoadTime(DateTime now)
        {
            _reg[RegS1] = (byte)(now.Second % 10);
            _reg[RegS10] = (byte)(now.Second / 10);

            _reg[RegMi1] = (byte)(now.Minute % 10);
            _reg[RegMi10] = (byte)(now.Minute / 10);

            // 24-hour mode (clcd.cpp set_default_24h(true)): H1 = hour units, H10 = hour tens | 24h flag.
            // The KERNAL converts to 12-hour AM/PM in software for the picker clock.
            _reg[RegH1] = (byte)(now.Hour % 10);
            _reg[RegH10] = (byte)((now.Hour / 10) | H10_24);

            // Weekday: .NET DayOfWeek has Sunday = 0; the chip stores it 1-based and subtracts 1 on read,
            // so store dayOfWeek + 1 and the read returns the original 0-based value (0 = Sunday).
            _reg[RegW] = (byte)(((int)now.DayOfWeek + 1) & 0x0F);

            // NOTE — Commodore LCD day/month register convention. Although the OKI datasheet names
            // registers 7/8 "day" (D1/D10) and 9/10 "month" (MO1/MO10), the Commodore LCD firmware
            // uses them the OTHER way round: its built-in COMMAND/menu app reads (and sets) the chip
            // with MONTH in registers 7/8 and DAY in registers 9/10, then renders "MONTH DD,YYYY".
            // The chip is just storage and the firmware is the authority, so we store to match what
            // the real machine reads back — otherwise the picker prints the month and day swapped
            // (verified: providing month=11/day=7 the datasheet way rendered "JULY 11").
            _reg[RegD1] = (byte)(now.Month % 10);     // reg 7  → firmware reads as MONTH units
            _reg[RegD10] = (byte)(now.Month / 10);    // reg 8  → firmware reads as MONTH tens

            _reg[RegMo1] = (byte)(now.Day % 10);      // reg 9  → firmware reads as DAY units
            _reg[RegMo10] = (byte)(now.Day / 10);     // reg 10 → firmware reads as DAY tens

            int yearOffset = now.Year - YearEpoch;
            if (yearOffset < 0) yearOffset = 0;        // clamp pre-epoch dates (the chip is a 2-digit field)
            _reg[RegY1] = (byte)(yearOffset % 10);
            _reg[RegY10] = (byte)((yearOffset / 10) % 10);
        }

        // ── Test / diagnostic helpers ──────────────────────────────────────
        /// <summary>
        /// Debug-safe peek at a register's raw nibble (no snapshot, no bus side effects). For tests and
        /// the chip inspector — the value is the last stored nibble, not the live-read transform.
        /// </summary>
        /// <param name="register">Register index 0-15.</param>
        /// <returns>The stored 4-bit value.</returns>
        public byte PeekRegister(int register) => (byte)(_reg[register & 0x0F] & 0x0F);

        /// <summary>
        /// Force a fresh snapshot of the time provider into the registers right now (ignores the hold
        /// window). For deterministic tests that want to read back a known instant.
        /// </summary>
        public void ForceSnapshot()
        {
            _lastSnapshotMs = Environment.TickCount64;
            LoadTime(_timeProvider());
        }
    }
}
