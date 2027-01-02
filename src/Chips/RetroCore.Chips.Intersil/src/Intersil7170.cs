//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Intersil ICM7170 data sheet, FN3019.6, November 2003, pages 5 to 12
//   Intersil application note AN9803, May 1998 (month lengths, leap years, the year counter)
//   Intersil Component Data Catalog 1986, ICM7170, pages 9-1 to 9-8
//   Sun-3 Architecture Manual 2.0, 16 May 1985, section 5.6, page 26 (the crystal)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Intersil
{
    /// <summary>
    /// The registers of the ICM7170 (data sheet, table 3).
    /// </summary>
    public enum Icm7170Register
    {
        /// <summary>
        /// The counter of hundredths of a second. Its read stores the other counters in the latch.
        /// </summary>
        [Description("Counter, hundredths of a second (0-99); the read latches the time in all counters")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        CentiSeconds = 0x00,

        /// <summary>
        /// The counter of hours.
        /// </summary>
        [Description("Counter, hours: 0-23, or 1-12 with bit 7 = PM in 12-hour mode")]
        [ChipRegisterBits(typeof(Icm7170HoursBits), Access = RegisterAccess.ReadWrite)]
        Hours = 0x01,

        /// <summary>
        /// The counter of minutes.
        /// </summary>
        [Description("Counter, minutes (0-59)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Minutes = 0x02,

        /// <summary>
        /// The counter of seconds.
        /// </summary>
        [Description("Counter, seconds (0-59)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Seconds = 0x03,

        /// <summary>
        /// The counter of months.
        /// </summary>
        [Description("Counter, month (1-12)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Month = 0x04,

        /// <summary>
        /// The counter of days in the month.
        /// </summary>
        [Description("Counter, day of the month (1-31)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DayOfMonth = 0x05,

        /// <summary>
        /// The counter of years.
        /// </summary>
        [Description("Counter, year (0-99); on the Sun-3 counted from 1968")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Year = 0x06,

        /// <summary>
        /// The counter of days in the week.
        /// </summary>
        [Description("Counter, day of the week (0-6, 0 = Sunday)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DayOfWeek = 0x07,

        /// <summary>
        /// The alarm, hundredths of a second.
        /// </summary>
        [Description("Alarm, hundredths of a second")]
        [ChipRegisterBits(typeof(Icm7170AlarmBits), Access = RegisterAccess.ReadWrite)]
        AlarmCentiSeconds = 0x08,

        /// <summary>
        /// The alarm, hours.
        /// </summary>
        [Description("Alarm, hours")]
        [ChipRegisterBits(typeof(Icm7170AlarmHoursBits), Access = RegisterAccess.ReadWrite)]
        AlarmHours = 0x09,

        /// <summary>
        /// The alarm, minutes.
        /// </summary>
        [Description("Alarm, minutes")]
        [ChipRegisterBits(typeof(Icm7170AlarmBits), Access = RegisterAccess.ReadWrite)]
        AlarmMinutes = 0x0A,

        /// <summary>
        /// The alarm, seconds.
        /// </summary>
        [Description("Alarm, seconds")]
        [ChipRegisterBits(typeof(Icm7170AlarmBits), Access = RegisterAccess.ReadWrite)]
        AlarmSeconds = 0x0B,

        /// <summary>
        /// The alarm, month.
        /// </summary>
        [Description("Alarm, month")]
        [ChipRegisterBits(typeof(Icm7170AlarmBits), Access = RegisterAccess.ReadWrite)]
        AlarmMonth = 0x0C,

        /// <summary>
        /// The alarm, day of the month.
        /// </summary>
        [Description("Alarm, day of the month")]
        [ChipRegisterBits(typeof(Icm7170AlarmBits), Access = RegisterAccess.ReadWrite)]
        AlarmDayOfMonth = 0x0D,

        /// <summary>
        /// The alarm, year.
        /// </summary>
        [Description("Alarm, year")]
        [ChipRegisterBits(typeof(Icm7170AlarmBits), Access = RegisterAccess.ReadWrite)]
        AlarmYear = 0x0E,

        /// <summary>
        /// The alarm, day of the week.
        /// </summary>
        [Description("Alarm, day of the week")]
        [ChipRegisterBits(typeof(Icm7170AlarmBits), Access = RegisterAccess.ReadWrite)]
        AlarmDayOfWeek = 0x0F,

        /// <summary>
        /// Two registers in one place: the interrupt status to read, the interrupt mask to write.
        /// </summary>
        [Description("Interrupt status (read, the read clears it) / Interrupt mask (write)")]
        [ChipRegisterBits(typeof(Icm7170InterruptBits), Access = RegisterAccess.ReadHasSideEffects)]
        Interrupt = 0x10,

        /// <summary>
        /// The command register.
        /// </summary>
        [Description("Command: crystal, 12 or 24 hours, run, interrupt enable, test")]
        [ChipRegisterBits(typeof(Icm7170CommandBits), Access = RegisterAccess.WriteOnly)]
        Command = 0x11,
    }

    /// <summary>
    /// The bits of the interrupt status and the interrupt mask (data sheet, table 4).
    /// </summary>
    [Flags]
    public enum Icm7170InterruptBits : byte
    {
        /// <summary>
        /// The alarm.
        /// </summary>
        [Description("The time equals the alarm registers")]
        Alarm = 1 << 0,

        /// <summary>
        /// The counter of hundredths moved.
        /// </summary>
        [Description("Every 1/100 second")]
        HundredthSecond = 1 << 1,

        /// <summary>
        /// Another tenth of a second.
        /// </summary>
        [Description("Every 1/10 second")]
        TenthSecond = 1 << 2,

        /// <summary>
        /// The counter of seconds moved.
        /// </summary>
        [Description("Every second")]
        Second = 1 << 3,

        /// <summary>
        /// The counter of minutes moved.
        /// </summary>
        [Description("Every minute")]
        Minute = 1 << 4,

        /// <summary>
        /// The counter of hours moved.
        /// </summary>
        [Description("Every hour")]
        Hour = 1 << 5,

        /// <summary>
        /// The counter of days moved.
        /// </summary>
        [Description("Every day")]
        Day = 1 << 6,

        /// <summary>
        /// A bit is set both here and in the mask.
        /// </summary>
        [Description("The chip has raised its interrupt; status only, not a mask bit")]
        Pending = 1 << 7,
    }

    /// <summary>
    /// The Intersil ICM7170 real-time clock: eight counters from 1/100 second to years, an alarm, and
    /// periodic interrupts.
    /// </summary>
    /// <remarks>
    /// <para><b>The time comes from the crystal</b></para>
    /// The crystal is divided down to 100 Hz, and only those pulses move the counters. Here
    /// <see cref="Tick"/> is that crystal: the constructor says how many ticks make 1/100 second. No
    /// read and no write moves the time on.
    /// <para><b>The latch</b></para>
    /// A read of the hundredths gives that counter as it is, and stores the seven others in a latch. A
    /// read of one of those gives the latch, so the seven belong together, and a value written to a
    /// counter is seen only after the hundredths are read again (data sheet, general note 1).
    /// <para><b>The interrupts</b></para>
    /// A status bit is set whenever its counter moves, also when its mask bit is 0, and a read of the
    /// status clears them all. Bit 7 of the status is 1 while a status bit
    /// and its mask bit are both 1. The output is on while that is so and the interrupt enable in the
    /// command register is 1 (data sheet, page 8, and figure 5, which takes bit 7 from before the
    /// enable). The catalog of 1986 says that only bits with their mask set are stored; the later
    /// data sheet is the more exact one and is followed.
    /// <para><b>The alarm</b></para>
    /// The alarm bit is set once when the counters become equal to the alarm registers. Its M bit leaves
    /// a counter out. For the hundredths M means the same as 0 (data sheet, general note 6), so an alarm
    /// is never given twice in a second.
    /// <para><b>Choices, where the papers say nothing</b></para>
    /// A counter that was written past its last value counts on to the end of its bits and then goes to
    /// 0 without a carry. Writing a counter sets no periodic bit, but it can make the time equal to the
    /// alarm. The hour has five bits in both formats, because the latch has 36 and the alarm memory 51:
    /// in 12-hour mode the fifth is AM or PM, and a change of format leaves the bits as they are. The
    /// crystal is the one of 32.768 kHz, as on the Sun-3: a program that names another gets a clock that
    /// is too slow. The addresses 12 to 1F read 0xFF.
    /// <para><b>After a reset</b></para>
    /// The chip has no reset pin and its battery keeps the time while the machine is off. So
    /// <see cref="Reset"/> gives it the time of the host, running in 24-hour mode, with every interrupt
    /// off.
    /// </remarks>
    [Chip(0,
        Name = "ICM7170",
        Description = "Real-Time Clock - 18 registers, periodic + alarm interrupts",
        Manufacturer = "Intersil",
        PartNumber = "ICM7170",
        Year = 1984)]
    [ChipRegisterMap(typeof(Icm7170Register))]
    public class Intersil7170 : ChipBase, IMemoryDevice
    {
        private const int CounterCount = 8;
        private const byte NothingDrivesTheBus = 0xFF;
        private const byte MaskBits = 0x7F;
        private const byte HourPm = 0x10;
        private const byte HourLeaveOut = 0x40;
        private const byte LeaveOut = 0x80;

        private const int CrystalHertz = 32768;

        // The year the Sun-3 counts from (SunOS sun3/clock.h); like 1968, a year 0 is a leap year.
        private const int FirstYear = 1968;

        // The counters by their address: how many bits each has (data sheet, table 3).
        private static readonly byte[] CounterBits = { 0x7F, 0x1F, 0x3F, 0x3F, 0x0F, 0x1F, 0x7F, 0x07 };

        private readonly uint _start;
        private readonly uint _size;
        private readonly int _addressShift;
        private readonly int _ticksPerHundredth;

        private readonly byte[] _counters = new byte[CounterCount];
        private readonly byte[] _latch = new byte[CounterCount];

        // The alarm values in the same bits as the counters, and the M bits apart, one for each.
        private readonly byte[] _alarm = new byte[CounterCount];
        private byte _alarmLeftOut;
        private bool _alarmEqual;

        private Icm7170CommandBits _command;
        private byte _mask;
        private byte _status;
        private bool _output;

        // The divider between the crystal and the 100 Hz pulses, in ticks.
        private int _divider;
        private int _dividerLength;
        private int _testRemainder;

        /// <summary>
        /// Builds the clock with the time of the host.
        /// </summary>
        /// <param name="startAddress">
        /// The address of the first register.
        /// </param>
        /// <param name="size">
        /// The size of its window in bytes.
        /// </param>
        /// <param name="clocksPerHsec">
        /// How many calls of <see cref="Tick"/> make 1/100 second.
        /// </param>
        /// <param name="addrShift">
        /// How far the address is shifted down to get the number of the register: 0 when the registers
        /// lie next to each other, 1 when they are two bytes apart.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="clocksPerHsec"/> is less than 1.
        /// </exception>
        public Intersil7170(uint startAddress, uint size, int clocksPerHsec, int addrShift = 0)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(clocksPerHsec, 1);
            Name = "ICM7170";
            _start = startAddress;
            _size = size;
            _ticksPerHundredth = clocksPerHsec;
            _addressShift = addrShift;
            Reset();
        }

        /// <summary>
        /// Receives the interrupt output.
        /// </summary>
        /// <param name="asserted">
        /// True while the output is on, which is low on the pin.
        /// </param>
        public delegate void InterruptDelegate(bool asserted);

        /// <summary>
        /// The interrupt output changed.
        /// </summary>
        public event InterruptDelegate? OnInterrupt;

        /// <summary>
        /// True while the interrupt output is on.
        /// </summary>
        public bool InterruptPending => _output;

        /// <inheritdoc/>
        public uint StartAddress => _start;

        /// <inheritdoc/>
        public uint EndAddress => _start + _size - 1;

        /// <inheritdoc/>
        public uint Size => _size;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        private bool Is24Hours => (_command & Icm7170CommandBits.Hours24) != 0;

        /// <summary>
        /// Sets the clock to the time of the host, as a battery would have kept it: running, in 24-hour
        /// mode, with all interrupts off and the alarm registers 0.
        /// </summary>
        public override void Reset()
        {
            DateTime now = DateTime.Now;
            _counters[(int)Icm7170Register.CentiSeconds] = (byte)(now.Millisecond / 10);
            _counters[(int)Icm7170Register.Hours] = (byte)now.Hour;
            _counters[(int)Icm7170Register.Minutes] = (byte)now.Minute;
            _counters[(int)Icm7170Register.Seconds] = (byte)now.Second;
            _counters[(int)Icm7170Register.Month] = (byte)now.Month;
            _counters[(int)Icm7170Register.DayOfMonth] = (byte)now.Day;
            _counters[(int)Icm7170Register.Year] = (byte)((now.Year - FirstYear) % 100);
            _counters[(int)Icm7170Register.DayOfWeek] = (byte)now.DayOfWeek;
            Latch();

            Array.Clear(_alarm);
            _alarmLeftOut = 0;
            _alarmEqual = false;
            _mask = 0;
            _status = 0;
            _divider = 0;
            _testRemainder = 0;
            WriteCommand(Icm7170CommandBits.Run | Icm7170CommandBits.Hours24);
        }

        /// <summary>
        /// Reads a register as a program does.
        /// </summary>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <returns>
        /// The value, or 0xFF for the command register, which cannot be read, and for an address without
        /// a register.
        /// </returns>
        /// <remarks>
        /// A read of the hundredths fills the latch; a read of the status clears it, after the value was
        /// taken: the chip does that at the end of the read pulse (data sheet, page 8).
        /// </remarks>
        public byte Read(uint address)
        {
            byte value = PeekByte(address);
            uint register = RegisterOf(address);
            if (register == (uint)Icm7170Register.CentiSeconds)
            {
                Latch();
            }
            else if (register == (uint)Icm7170Register.Interrupt)
            {
                _status = 0;
                UpdateOutput();
            }

            return value;
        }

        /// <summary>
        /// What a read would give, without what it does to the latch and the status.
        /// </summary>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <returns>
        /// The value.
        /// </returns>
        public override byte PeekByte(uint address)
        {
            uint register = RegisterOf(address);
            switch (register)
            {
                case (uint)Icm7170Register.CentiSeconds:
                    return _counters[0];
                case (uint)Icm7170Register.Hours:
                    return FromHourBits(_latch[register]);
                case < CounterCount:
                    return _latch[register];
                case < 2 * CounterCount:
                    return ReadAlarm(register - CounterCount);
                case (uint)Icm7170Register.Interrupt:
                    return (_status & _mask) != 0 ? (byte)(_status | (byte)Icm7170InterruptBits.Pending) : _status;
                default:
                    return NothingDrivesTheBus;
            }
        }

        /// <summary>
        /// Writes a register; bits a register does not have are ignored.
        /// </summary>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <param name="value">
        /// The value.
        /// </param>
        public void Write(uint address, byte value)
        {
            uint register = RegisterOf(address);
            if (register < CounterCount)
            {
                _counters[register] = ToBits(register, value);
                CompareAlarm();
            }
            else if (register < 2 * CounterCount)
            {
                WriteAlarm(register - CounterCount, value);
                CompareAlarm();
            }
            else if (register == (uint)Icm7170Register.Interrupt)
            {
                _mask = (byte)(value & MaskBits);
                UpdateOutput();
            }
            else if (register == (uint)Icm7170Register.Command)
            {
                WriteCommand((Icm7170CommandBits)value);
            }
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address - _start < _size;

        /// <inheritdoc/>
        public byte ReadByte(uint address) => Read(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value) => Write(address, value);

        /// <summary>
        /// The crystal goes on by one part of 1/100 second, as the constructor was told.
        /// </summary>
        /// <remarks>
        /// The divider runs also while the counters are stopped: the run bit is a gate behind it (data
        /// sheet, "Time Synchronization"). In test mode the counter of hundredths gets the crystal itself
        /// ("Test Mode"), 32768 pulses a second.
        /// </remarks>
        public override void Tick()
        {
            if ((_command & Icm7170CommandBits.Test) != 0)
            {
                TickTestMode();
                return;
            }

            if (++_divider < _dividerLength) return;
            _divider = 0;
            if ((_command & Icm7170CommandBits.Run) != 0) CountHundredth();
        }

        /// <summary>
        /// Moves the counter of seconds on by one, with all carries after it. The chip has no such input;
        /// this is for a caller that counts the seconds itself.
        /// </summary>
        public void AdvanceSecond()
        {
            _status |= (byte)CountSecond();
            CompareAlarm();
            UpdateOutput();
        }

        private uint RegisterOf(uint address) => (address - _start) >> _addressShift;

        private void Latch() => Array.Copy(_counters, _latch, CounterCount);

        private void TickTestMode()
        {
            _testRemainder += CrystalHertz;
            int ticksPerSecond = 100 * _ticksPerHundredth;
            while (_testRemainder >= ticksPerSecond)
            {
                _testRemainder -= ticksPerSecond;
                if ((_command & Icm7170CommandBits.Run) != 0) CountHundredth();
            }
        }

        private void WriteCommand(Icm7170CommandBits command)
        {
            _command = command;

            // The divider makes 100 Hz from the crystal the program names: 1, 32, 64 or 128 times the
            // 32.768 kHz that is there (data sheet, table 2).
            int crystal = (int)(command & Icm7170CommandBits.Frequency);
            int ratio = crystal == 0 ? 1 : 16 << crystal;
            _dividerLength = _ticksPerHundredth * ratio;
            UpdateOutput();
        }

        private void CountHundredth()
        {
            Icm7170InterruptBits moved = Icm7170InterruptBits.HundredthSecond;
            bool carry = Count(Icm7170Register.CentiSeconds, 0, 99);
            if (_counters[(int)Icm7170Register.CentiSeconds] % 10 == 0) moved |= Icm7170InterruptBits.TenthSecond;
            if (carry) moved |= CountSecond();
            _status |= (byte)moved;
            CompareAlarm();
            UpdateOutput();
        }

        // A second, and the carries it gives; the answer is which counters moved.
        private Icm7170InterruptBits CountSecond()
        {
            Icm7170InterruptBits moved = Icm7170InterruptBits.Second;
            if (!Count(Icm7170Register.Seconds, 0, 59)) return moved;
            moved |= Icm7170InterruptBits.Minute;
            if (!Count(Icm7170Register.Minutes, 0, 59)) return moved;
            moved |= Icm7170InterruptBits.Hour;
            if (!CountHour()) return moved;
            moved |= Icm7170InterruptBits.Day;
            CountDay();
            return moved;
        }

        // True when the day is over.
        private bool CountHour()
        {
            if (Is24Hours) return Count(Icm7170Register.Hours, 0, 23);

            // 11 is followed by 12 of the other half of the day, 12 by 1 (data sheet, table 3).
            byte bits = _counters[(int)Icm7170Register.Hours];
            int half = bits & HourPm;
            int hour = bits & 0x0F;
            if (hour == 11)
            {
                _counters[(int)Icm7170Register.Hours] = (byte)((half ^ HourPm) | 12);
                return half != 0;
            }

            hour = hour == 12 ? 1 : (hour + 1) & 0x0F;
            _counters[(int)Icm7170Register.Hours] = (byte)(half | hour);
            return false;
        }

        private void CountDay()
        {
            Count(Icm7170Register.DayOfWeek, 0, 6);
            if (!Count(Icm7170Register.DayOfMonth, 1, DaysInMonth())) return;
            if (!Count(Icm7170Register.Month, 1, 12)) return;
            Count(Icm7170Register.Year, 0, 99);
        }

        // AN9803: a year is a leap year when its two low bits are 0.
        private int DaysInMonth()
        {
            switch (_counters[(int)Icm7170Register.Month])
            {
                case 2:
                    return (_counters[(int)Icm7170Register.Year] & 3) == 0 ? 29 : 28;
                case 4:
                case 6:
                case 9:
                case 11:
                    return 30;
                default:
                    return 31;
            }
        }

        // One step of a counter; true when it went from its last value to its first.
        private bool Count(Icm7170Register register, int first, int last)
        {
            ref byte counter = ref _counters[(int)register];
            if (counter == last)
            {
                counter = (byte)first;
                return true;
            }

            counter = (byte)((counter + 1) & CounterBits[(int)register]);
            return false;
        }

        // A value as the chip keeps it: the hour has AM or PM in bit 4 in 12-hour mode, bit 7 on the bus.
        private byte ToBits(uint counter, byte value)
        {
            if (counter == (uint)Icm7170Register.Hours && !Is24Hours)
            {
                return (byte)((value & 0x0F) | ((value & (byte)Icm7170HoursBits.Pm) != 0 ? HourPm : 0));
            }

            return (byte)(value & CounterBits[counter]);
        }

        private byte FromHourBits(byte bits)
        {
            if (Is24Hours || (bits & HourPm) == 0) return bits;
            return (byte)((bits & 0x0F) | (byte)Icm7170HoursBits.Pm);
        }

        private byte ReadAlarm(uint counter)
        {
            bool isHour = counter == (uint)Icm7170Register.Hours;
            byte value = isHour ? FromHourBits(_alarm[counter]) : _alarm[counter];
            if ((_alarmLeftOut >> (int)counter & 1) != 0) value |= isHour ? HourLeaveOut : LeaveOut;
            return value;
        }

        private void WriteAlarm(uint counter, byte value)
        {
            byte leaveOut = counter == (uint)Icm7170Register.Hours ? HourLeaveOut : LeaveOut;
            byte bit = (byte)(1 << (int)counter);
            if ((value & leaveOut) != 0) _alarmLeftOut |= bit;
            else _alarmLeftOut &= (byte)~bit;
            _alarm[counter] = ToBits(counter, value);
        }

        // The comparator: the alarm bit is set when it goes from unequal to equal.
        private void CompareAlarm()
        {
            bool equal = IsAlarmTime();
            if (equal && !_alarmEqual)
            {
                _status |= (byte)Icm7170InterruptBits.Alarm;
                UpdateOutput();
            }

            _alarmEqual = equal;
        }

        private bool IsAlarmTime()
        {
            byte leftOut = _alarmLeftOut;
            byte hundredths = (leftOut & 1) != 0 ? (byte)0 : _alarm[0];
            if (_counters[0] != hundredths) return false;
            for (int i = 1; i < CounterCount; i++)
            {
                if ((leftOut >> i & 1) == 0 && _counters[i] != _alarm[i]) return false;
            }

            return true;
        }

        private void UpdateOutput()
        {
            bool output = (_status & _mask) != 0 && (_command & Icm7170CommandBits.InterruptEnable) != 0;
            if (output == _output) return;
            _output = output;
            OnInterrupt?.Invoke(output);
        }
    }
}
