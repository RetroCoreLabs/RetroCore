//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/msm58321.cpp
//   license:BSD-3-Clause, copyright-holders:Curt Coder, Sven Schnelle
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.MOS.Rtc.MSM58321
{
    /// <summary>
    /// Supplies the time the RTC starts at. Injectable so unit tests can start at a fixed moment
    /// (the chip defaults to <see cref="DateTime.Now"/>, so a machine starts at the real time).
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
    /// <para><b>The time.</b> The chip takes its start time once from an injectable
    /// <see cref="Msm58321TimeProvider"/> and from there counts the cycles of its own crystal
    /// (<see cref="CrystalHz"/>), so the clock keeps the machine's time and a run repeats exactly.
    /// Guest writes to the time digits are accepted into the register array but are overwritten by
    /// the next snapshot — exactly so the frozen "12:59:59 AM SUNDAY / DECEMBER 31,2083" default the
    /// KERNAL writes cannot stick. To keep a single multi-register read burst self-consistent
    /// (seconds must not roll between reading S1 and Y10), the snapshot is kept for
    /// <see cref="SnapshotHoldMs"/> of the chip's time — far longer than a read burst, far shorter
    /// than a visible clock tick.</para>
    ///
    /// <para><b>Clean-room.</b> Register layout and the input/output strobe behaviour are implemented
    /// from the OKI MSM58321 datasheet; MAME's <c>msm58321.cpp</c> and the Commodore LCD machine
    /// driver <c>clcd.cpp</c> were consulted as behavioural specifications only — no code was copied.</para>
    /// </remarks>
    [Chip(CrystalHz,
        Name = "MSM58321 RTC",
        Description = "OKI MSM58321RS real-time clock/calendar — 16 nibble BCD registers, driven over VIA1 port A on the Commodore LCD.",
        Manufacturer = "OKI",
        PartNumber = "MSM58321RS",
        Year = 1985)]
    [ChipIndirectRegisterMap(typeof(MSM58321Register))]
    public sealed class MSM58321 : ChipBase, IWakeableDevice, IIndirectRegisterFile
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
        /// The crystal on the chip's oscillator pins: 32.768 kHz. One chip clock is one cycle of it.
        /// </summary>
        public const int CrystalHz = 32_768;

        /// <summary>
        /// How long (in milliseconds of the chip's time) a single time snapshot is reused before being
        /// refreshed. Must comfortably exceed one full multi-register read burst (sub-millisecond) so
        /// the seconds value cannot roll mid-burst, while staying short enough that the on-screen clock
        /// still appears to tick. 100 ms is a safe middle ground.
        /// </summary>
        public const long SnapshotHoldMs = 100;

        /// <summary><see cref="SnapshotHoldMs"/> in chip clocks.</summary>
        private const long SnapshotHoldClocks = SnapshotHoldMs * CrystalHz / 1000;

        /// <summary>The value of <see cref="_snapshotClock"/> that means: no snapshot yet.</summary>
        private const long NoSnapshot = -1;

        // ── Fields ─────────────────────────────────────────────────────────
        // The 16 four-bit registers. Only the low nibble of each is meaningful.
        private readonly byte[] _reg = new byte[RegisterCount];

        // The time at chip clock 0, and the clocks counted since.
        private DateTime _startTime;
        private long _clocks;

        // Brings the chip up to the present clock; it sleeps between register reads.
        private DeviceWake? _wake;

        // Chip-select / strobe state.
        private bool _cs1;              // tied HIGH on the Commodore LCD
        private bool _cs2;              // driven by VIA0 PA1
        private bool _read;            // last READ strobe level
        private bool _write;           // last WRITE strobe level
        private bool _addressWrite;    // last ADDRESS-WRITE strobe level
        private byte _dataIn;          // last D0-3 written by the CPU
        private int _address = 0x0F;   // currently selected register index

        // Cached snapshot bookkeeping (keeps one read burst self-consistent — see SnapshotHoldMs).
        private long _snapshotClock = NoSnapshot;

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
        /// <param name="timeProvider">Gives the start time, asked once; defaults to <see cref="DateTime.Now"/> when null.</param>
        /// <param name="name">Diagnostic name shown in logs / UI.</param>
        public MSM58321(Msm58321TimeProvider? timeProvider = null, string name = "MSM58321-RTC")
        {
            Name = name;
            _startTime = timeProvider != null ? timeProvider() : DateTime.Now;
            _cs1 = true;       // CS1 tied high
            Reset();
        }

        // ── Properties ─────────────────────────────────────────────────────
        /// <summary>The currently selected register index (0-15). Diagnostic / test use.</summary>
        public int SelectedAddress => _address;

        /// <summary>
        /// Starts the clock again at the time the provider gives now (test use — a fixed instant gives
        /// the same register read-back on every run). Forces the next read to re-snapshot.
        /// </summary>
        /// <param name="provider">Gives the start time, asked once; ignored when null.</param>
        public void SetTimeProvider(Msm58321TimeProvider provider)
        {
            if (provider == null) return;
            _wake?.Invoke();                   // the clocks slept through belong to the old time
            _startTime = provider();
            _clocks = 0;
            _snapshotClock = NoSnapshot;       // force a fresh snapshot on the next read
        }

        /// <summary>DIAG: number of register reads driven onto the bus while selected (CS1&amp;CS2&amp;READ).</summary>
        public long DbgReadCount;

        /// <summary>DIAG: number of CS2 rising edges seen.</summary>
        public long DbgCs2Asserts;

        /// <summary>DIAG: rolling log of the most recent reads as "addr:value" — proves the read sequence.</summary>
        public System.Text.StringBuilder? DbgReadLog;

        // ── Public methods ─────────────────────────────────────────────────
        /// <summary>
        /// One cycle of the crystal: it only counts. A read works out the time.
        /// </summary>
        public override void Tick()
        {
            _clocks++;
        }

        /// <summary>
        /// Counts the clocks the scheduler's call stands for.
        /// </summary>
        /// <param name="tick">
        /// The scheduler tick; its clock count is how many crystal cycles have passed.
        /// </param>
        public override void Clock(in SchedulerTick tick)
        {
            _clocks += tick.Clocks;
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
        }

        /// <summary>
        /// The chip never has work of its own: its clocks are only counted, and a register read wakes
        /// it first.
        /// </summary>
        /// <returns>
        /// Always <see cref="IWakeableDevice.NoWorkUntilWoken"/>.
        /// </returns>
        public long ClocksUntilWork() => IWakeableDevice.NoWorkUntilWoken;

        /// <summary>
        /// The machine's reset: the bus side starts again. The clock runs from the battery and keeps
        /// its time.
        /// </summary>
        public override void Reset()
        {
            // CS1 stays tied high through a reset; clear the rest of the strobe/latch state.
            _cs2 = false;
            _read = false;
            _write = false;
            _addressWrite = false;
            _dataIn = 0;
            _address = 0x0F;
            _snapshotClock = NoSnapshot;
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
        // Time-digit writes are accepted but will be overwritten by the next snapshot, so the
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
                // Refresh the time registers from the running clock before reading them out.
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

        // Snapshot the running clock into the BCD time registers, but reuse a recent snapshot so a single
        // multi-register read burst stays self-consistent (see SnapshotHoldMs).
        private void SnapshotTimeIfStale()
        {
            _wake?.Invoke();
            if (_snapshotClock != NoSnapshot && _clocks - _snapshotClock < SnapshotHoldClocks) return;
            LoadSnapshot();
        }

        // Whole seconds and the remainder separately, so a long run cannot overflow the multiplication.
        private void LoadSnapshot()
        {
            _snapshotClock = _clocks;
            long ticks = _clocks / CrystalHz * TimeSpan.TicksPerSecond
                + _clocks % CrystalHz * TimeSpan.TicksPerSecond / CrystalHz;
            LoadTime(_startTime.AddTicks(ticks));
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

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            return channel == 0 && registerIndex >= 0 && registerIndex < _reg.Length ? PeekRegister(registerIndex) : (byte)0;
        }

        /// <summary>
        /// Force a fresh snapshot of the running clock into the registers right now (ignores the hold
        /// window). For tests that want to read back the time.
        /// </summary>
        public void ForceSnapshot()
        {
            _wake?.Invoke();
            LoadSnapshot();
        }
    }
}
