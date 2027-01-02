//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.BBCMicro
{
    /// <summary>Named delegate raised when the ADC's End-Of-Conversion line changes (wired to the system VIA CB1 on the BBC).</summary>
    /// <param name="converting"><c>true</c> when the line goes high: a conversion has just STARTED, or the high byte was read; <c>false</c> when a conversion COMPLETES (line low — the active edge the OS's ADC interrupt waits on).</param>
    public delegate void AdcEndOfConversion(bool converting);

    /// <summary>
    /// NEC µPD7002 4-channel analogue-to-digital converter — the BBC Micro's
    /// analogue-port / joystick ADC (SHEILA &amp;C0-&amp;C2 on the Model A and B, &amp;18-&amp;1A on
    /// the Master).
    /// </summary>
    /// <remarks>
    /// <para><b>Sources.</b> BBC Microcomputer Advanced User Guide, chapter 26 (pages 429-432),
    /// and the BBC Master Reference Manual part 1, section F.4 ("Analogue to Digital
    /// conversion") and the SHEILA list in F.6, part 2 (ADVAL).</para>
    /// <para><b>The inputs.</b> "By applying a voltage of between 0 volts and Vref to the channel
    /// inputs, a 10 bit binary number will be generated which is directly proportional to the
    /// applied voltage" (AUG page 429). Each channel holds a voltage
    /// (<see cref="SetChannelMicrovolts"/>); a joystick's potentiometers sit between VREF and
    /// analogue ground on the connector (AUG figure 26.1), so <see cref="SetJoystick"/> turns a
    /// stick position into a part of Vref through the shared conversion
    /// (<see cref="AnalogInput.Microvolts"/>). Channel 0 is joystick 1 left/right "(low =
    /// right)", channel 1 its up/down "(low = down)", channels 2 and 3 joystick 2 (AUG 26.1.1).</para>
    /// <para><b>The reference.</b> "a 1.8V reference derived from three small signal diodes in
    /// series" (Master F.4-3). The AUG gives no value for the Model B; 1.8 V is used for both
    /// (Nuget/BUGS.md). A joystick reading does not depend on it, as the joystick is fed from
    /// VREF itself.</para>
    /// <para><b>A conversion.</b> A write to the first register latches the channel (bits 1-0),
    /// the flag input (bit 2) and the resolution (bit 3: 0 = 8 bits, 1 = 10 bits) and starts a
    /// conversion (AUG 26.1.2). It takes <see cref="EightBitMicroseconds"/> or
    /// <see cref="TenBitMicroseconds"/> of 1 MHz ticks, each machine's figure from its own book.
    /// The channel's voltage is taken when the conversion starts. The result is the voltage's
    /// part of Vref in 256 or 1024 steps (<see cref="AnalogInput.Digitise"/>), put in the top 8
    /// or 10 bits of the 16-bit pair, the rest 0: "Bits 3-0 are always set to low", and the bits
    /// below the resolution, which the AUG calls "inaccurate", read 0 here (Nuget/BUGS.md).</para>
    /// <para><b>Status</b> (AUG 26.1.3): bits 1-0 the channel, bit 3 the resolution, bit 4 the
    /// second bit and bit 5 the top bit of the result, bit 6 "0 = busy, 1 = not busy", bit 7 "0
    /// = conversion completed, 1 = conversion not completed". The End-Of-Conversion line (system
    /// VIA CB1) is high while converting and falls at the end. From the NEC data sheet (Linear
    /// Products data book 1986, pages 6-59 to 6-67): reading the high byte sets bit 7 and the line
    /// high again; bits 5-0 and the data stay those of the previous conversion until the new one
    /// ends; the fourth register (A1 = A0 = 1) reads the low byte.</para>
    /// </remarks>
    [Chip(1_000_000,
        Name = "uPD7002 ADC",
        Description = "BBC Micro 4-channel analogue-to-digital converter (analogue joystick port)",
        Manufacturer = "NEC",
        PartNumber = "uPD7002",
        Year = 1981)]
    [ChipRegisterMap(typeof(Upd7002Register))]
    public sealed class Upd7002Adc : ChipBase, IMemoryDevice, IWakeableDevice
    {
        // ── Fields ──

        // The voltage on each channel, in microvolts.
        private readonly long[] _channelMicrovolts = new long[Channels];

        private readonly uint _startAddress;
        private readonly uint _endAddress;
        private ushort _memoryType;

        private byte _status;
        private byte _high;
        private byte _low;

        // The channel, flag and resolution of the conversion in progress, as written (bits 3-0).
        private byte _control;

        // The 1 MHz ticks left of the conversion in progress (0 = none), and the voltage it
        // took at its start.
        private long _conversionTicks;
        private long _sampledMicrovolts;

        // Brings the converter up to the present clock; it sleeps but for the end of a conversion.
        private DeviceWake? _wake;

        // ── Constants ──

        // The registers a read or a write reaches with A1, A0.
        private const uint StatusRegister = 0;       // a write to it starts a conversion
        private const uint HighByteRegister = 1;

        // The byte written to start a conversion.
        private const byte ControlChannel = 0x03;
        private const byte ControlTenBits = 0x08;
        private const byte ControlBits = 0x0F;

        // The status register.
        private const byte StatusNotCompleted = 0x80;
        private const byte StatusNotBusy = 0x40;
        private const byte StatusResultBits = 0x3F;

        /// <summary>Number of multiplexed analogue input channels (joystick 1 X/Y, joystick 2 X/Y).</summary>
        public const int Channels = 4;

        /// <summary>
        /// The reference voltage, in microvolts: 1.8 V (Master Reference Manual F.4-3).
        /// </summary>
        public const long ReferenceMicrovolts = 1_800_000;

        /// <summary>
        /// The Model A and B's conversion times, in microseconds: "8 bit conversions typically take
        /// 4 ms to complete whereas 10 bit conversions typically take 10 ms" (AUG page 429).
        /// </summary>
        public const long ModelBEightBitMicroseconds = 4_000;

        /// <summary>
        /// The Model A and B's 10-bit conversion time, in microseconds (AUG page 429).
        /// </summary>
        public const long ModelBTenBitMicroseconds = 10_000;

        /// <summary>
        /// The Master's 8-bit conversion time, in microseconds: "8-bit conversions (performed in
        /// 8ms)" (Master Reference Manual F.4-3).
        /// </summary>
        public const long MasterEightBitMicroseconds = 8_000;

        /// <summary>
        /// The Master's 10-bit conversion time, in microseconds: "just under 10ms" (F.4-3); 10 ms
        /// here.
        /// </summary>
        public const long MasterTenBitMicroseconds = 10_000;

        // ── Events ──

        /// <summary>Raised when the End-Of-Conversion line changes (start = converting, complete = done). Wire to the system VIA CB1.</summary>
        public event AdcEndOfConversion? OnEndOfConversion;

        // ── Constructors ──

        /// <summary>
        /// Construct the µPD7002 ADC. Only A0-A1 are decoded.
        /// </summary>
        /// <param name="startAddress">Base bus address (<c>0xFEC0</c> on the Model A and B, <c>0xFE18</c> on the Master).</param>
        /// <param name="length">Bytes claimed on the bus (the chip repeats across them).</param>
        /// <param name="name">Diagnostic name for logging / UI.</param>
        /// <param name="eightBitMicroseconds">The time of an 8-bit conversion, from the machine's book.</param>
        /// <param name="tenBitMicroseconds">The time of a 10-bit conversion, from the machine's book.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when a time is not above 0.</exception>
        public Upd7002Adc(uint startAddress, uint length, string name, long eightBitMicroseconds, long tenBitMicroseconds)
        {
            if (eightBitMicroseconds <= 0) throw new ArgumentOutOfRangeException(nameof(eightBitMicroseconds));
            if (tenBitMicroseconds <= 0) throw new ArgumentOutOfRangeException(nameof(tenBitMicroseconds));
            Name = name;
            _startAddress = startAddress;
            _endAddress = startAddress + length - 1;
            EightBitMicroseconds = eightBitMicroseconds;
            TenBitMicroseconds = tenBitMicroseconds;
            // Both joysticks plugged in and centred until the host says otherwise.
            for (int channel = 0; channel < Channels; channel++)
            {
                _channelMicrovolts[channel] = ReferenceMicrovolts / 2;
            }
            Reset();
        }

        // ── Properties ──

        /// <summary>Gets the status register.</summary>
        public byte Status => _status;

        /// <summary>Gets the time of an 8-bit conversion, in microseconds.</summary>
        public long EightBitMicroseconds { get; }

        /// <summary>Gets the time of a 10-bit conversion, in microseconds.</summary>
        public long TenBitMicroseconds { get; }

        /// <summary>Gets whether a conversion is in progress.</summary>
        public bool Converting => _conversionTicks > 0;

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        // ── Public methods ──

        /// <summary>
        /// Builds the Model A / B converter at SHEILA &amp;C0, repeated across &amp;C0-&amp;DF.
        /// </summary>
        /// <returns>The converter.</returns>
        public static Upd7002Adc ForModelB()
        {
            return new Upd7002Adc(0xFEC0, 0x20, "uPD7002 ADC", ModelBEightBitMicroseconds, ModelBTenBitMicroseconds);
        }

        /// <summary>
        /// Builds the Master's converter at SHEILA &amp;18 (Master Reference Manual, F.6: "&amp;18
        /// Analogue to Digital Converter"), repeated across &amp;18-&amp;1F.
        /// </summary>
        /// <returns>The converter.</returns>
        public static Upd7002Adc ForMaster()
        {
            return new Upd7002Adc(0xFE18, 0x08, "uPD7002 ADC", MasterEightBitMicroseconds, MasterTenBitMicroseconds);
        }

        /// <summary>
        /// Sets the voltage on one channel.
        /// </summary>
        /// <param name="channel">The channel, 0 to 3.</param>
        /// <param name="microvolts">The voltage, 0 to Vref, in microvolts.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the channel or the voltage is out of range.</exception>
        public void SetChannelMicrovolts(int channel, long microvolts)
        {
            if ((uint)channel >= Channels) throw new ArgumentOutOfRangeException(nameof(channel));
            if (microvolts < 0 || microvolts > ReferenceMicrovolts) throw new ArgumentOutOfRangeException(nameof(microvolts));
            _channelMicrovolts[channel] = microvolts;
        }

        /// <summary>
        /// Gets the voltage on one channel.
        /// </summary>
        /// <param name="channel">The channel, 0 to 3.</param>
        /// <returns>The voltage in microvolts.</returns>
        public long ChannelMicrovolts(int channel)
        {
            if ((uint)channel >= Channels) throw new ArgumentOutOfRangeException(nameof(channel));
            return _channelMicrovolts[channel];
        }

        /// <summary>
        /// Puts a joystick's position on its two channels: full left and full up give Vref, full
        /// right and full down 0 V ("low = right", "low = down", AUG 26.1.1).
        /// </summary>
        /// <param name="joystick">0 = joystick 1 (channels 0 and 1), 1 = joystick 2 (channels 2 and 3).</param>
        /// <param name="state">The joystick's state; Y negative is up.</param>
        public void SetJoystick(int joystick, in ControllerPortState state)
        {
            if ((uint)joystick > 1u) throw new ArgumentOutOfRangeException(nameof(joystick));
            _channelMicrovolts[joystick * 2] = AnalogInput.Microvolts(state.X, ReferenceMicrovolts, 0);
            _channelMicrovolts[joystick * 2 + 1] = AnalogInput.Microvolts(state.Y, ReferenceMicrovolts, 0);
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _wake?.Invoke();
            _status = 0x40;          // not busy, conversion complete (power-on default)
            _high = _low = 0;
            _conversionTicks = 0;
            // Channel voltages are what is plugged in — a reset leaves them alone.
        }

        /// <inheritdoc/>
        public override void Tick() => RunClocks(1);

        /// <inheritdoc/>
        public override void Clock(in SchedulerTick tick) => RunClocks(tick.Clocks);

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
        }

        /// <summary>
        /// The converter's only work is the end of a conversion; until then it counts.
        /// </summary>
        /// <returns>
        /// The clocks before the one that ends the conversion, or
        /// <see cref="IWakeableDevice.NoWorkUntilWoken"/> when none is in progress.
        /// </returns>
        public long ClocksUntilWork()
        {
            return _conversionTicks > 0 ? _conversionTicks - 1 : IWakeableDevice.NoWorkUntilWoken;
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            // No wake: a clock slept through only counts, and changes nothing that can be read.
            byte value = PeekByte(address);
            // "Read operation of High Byte resets the EOC (STATUS and EOC pin)" (NEC data sheet, timing
            // chart, page 6-63): the completed bit goes back to 1 and the line goes high.
            if (((address - _startAddress) & 3) == HighByteRegister && (_status & StatusNotCompleted) == 0)
            {
                _status |= StatusNotCompleted;
                OnEndOfConversion?.Invoke(true);
            }
            return value;
        }

        /// <inheritdoc/>
        public override byte PeekByte(uint address)
        {
            // NEC data sheet, pages 6-65 and 6-66 (control terminal functions): A1 = 0 reads the status
            // or the high byte; with A1 = 1 "either" level of A0 reads the low byte, so the fourth
            // register is the third.
            switch ((address - _startAddress) & 3)
            {
                case StatusRegister: return _status;
                case HighByteRegister: return _high;
                default: return _low;
            }
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            _wake?.Invoke();
            // Only the first register can be written. The second and third are not selected by a write,
            // the fourth is the maker's test mode, which is not modelled.
            if (((address - _startAddress) & 3) != StatusRegister) return;

            _control = (byte)(value & ControlBits);
            _sampledMicrovolts = _channelMicrovolts[value & ControlChannel];
            _conversionTicks = (value & ControlTenBits) != 0 ? TenBitMicroseconds : EightBitMicroseconds;
            // Busy and not completed. The lower status bits and the data stay those of the previous
            // conversion until this one ends (NEC data sheet, read table note 1 and the timing chart).
            _status = (byte)(StatusNotCompleted | (_status & StatusResultBits));
            OnEndOfConversion?.Invoke(true);
        }

        // ── Private methods ──

        // Moves the conversion on. A sleep ends at the conversion's last clock, never past it.
        private void RunClocks(long clocks)
        {
            if (_conversionTicks <= 0)
                return;

            _conversionTicks -= clocks;
            if (_conversionTicks <= 0)
            {
                _conversionTicks = 0;
                CompleteConversion();
            }
        }

        // The end of a conversion: the result goes into the data registers, left-justified, and the status
        // gets its top two bits, the resolution, the flag and the channel (AUG 26.1.3 to 26.1.5). All of it
        // is in place before the line falls.
        private void CompleteConversion()
        {
            int pair = (int)((_control & ControlTenBits) != 0
                ? AnalogInput.Digitise(_sampledMicrovolts, ReferenceMicrovolts, 1024) << 6
                : AnalogInput.Digitise(_sampledMicrovolts, ReferenceMicrovolts, 256) << 8);
            _high = (byte)(pair >> 8);
            _low = (byte)pair;
            _status = (byte)(StatusNotBusy | ((_high >> 2) & 0x30) | _control);
            OnEndOfConversion?.Invoke(false);
        }
    }
}
