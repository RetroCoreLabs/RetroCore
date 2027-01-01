//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Persistence;

namespace RetroCore.Machines.BBCMicro
{
    /// <summary>
    /// The start-up settings of the Master 128 that a user can choose in the settings window or on the command
    /// line, and their places in the battery memory of the machine (<see cref="BbcMasterCmosRtc"/>).
    /// </summary>
    /// <remarks>
    /// <para>The defaults are RetroCore's, chosen so that a game disk and a printer work at once. A Master as Acorn
    /// delivered it has other ones (Acorn Application Note 203, "Master Series Configuration Guidelines"):</para>
    /// Each setting, with the value of RetroCore and then the one Acorn delivered:
    ///  - disk-system: DFS; ADFS
    ///  - start-from-disk: off; off
    ///  - capitals: on, SHIFT gives small letters (SHCAPS); on (CAPS)
    ///  - bell: loud; quiet
    ///  - screen-mode: 7; 7
    ///  - interlace: on; off
    ///  - second-processor: on; off
    ///  - printer: parallel; none
    ///  - serial-speed: 1200; 1200
    ///  - serial-format: 8 bits, no parity, 1 stop bit; 8 bits, no parity, 2 stop bits
    /// <para>Everything else in the memory starts as Acorn delivered it.</para>
    /// <para><b>The places</b></para>
    /// <para>The bytes are numbered from 0, register $0E of the clock chip (Advanced Reference
    /// Manual for the BBC Master, pages 33 to 36). The bits are those *CONFIGURE of the operating system 3.20
    /// writes.</para>
    /// <para><b>The user's own *CONFIGURE</b></para>
    /// <para>The battery memory is what the machine reads. A setting is written
    /// into it only when its value is another one than the last time; that last value is saved with the memory.
    /// So a change made with *CONFIGURE stays, start after start, until the user picks another value for that same
    /// setting, and the other settings are not touched then. A memory with no last values saved in it counts as
    /// one that was given the defaults.</para>
    /// <para>The operating system reads the memory after power on and CTRL-BREAK.</para>
    /// </remarks>
    public sealed class BbcMasterStartSettings : IBatteryBackedMemory
    {
        // ── Constants ──

        /// <summary>
        /// The option for the disk system at the start.
        /// </summary>
        public const string DiskSystem = "disk-system";

        /// <summary>
        /// The values of <see cref="DiskSystem"/>.
        /// </summary>
        public const string DiskSystemValues = "dfs|adfs";

        /// <summary>
        /// The option for running the start file of a disk (BOOT, NOBOOT).
        /// </summary>
        public const string StartFromDisk = "start-from-disk";

        /// <summary>
        /// The option for the state of CAPS LOCK at the start.
        /// </summary>
        public const string Capitals = "capitals";

        /// <summary>
        /// The values of <see cref="Capitals"/>: SHCAPS, CAPS and NOCAPS.
        /// </summary>
        public const string CapitalsValues = "shift-small|on|off";

        /// <summary>
        /// The option for the volume of the bell.
        /// </summary>
        public const string Bell = "bell";

        /// <summary>
        /// The values of <see cref="Bell"/>.
        /// </summary>
        public const string BellValues = "loud|quiet";

        /// <summary>
        /// The option for the screen mode at the start.
        /// </summary>
        public const string ScreenMode = "screen-mode";

        /// <summary>
        /// The values of <see cref="ScreenMode"/>.
        /// </summary>
        public const string ScreenModeValues = "0|1|2|3|4|5|6|7|128|129|130|131|132|133|134|135";

        /// <summary>
        /// The option for the interlaced picture.
        /// </summary>
        public const string Interlace = "interlace";

        /// <summary>
        /// The option for the use of a second processor.
        /// </summary>
        public const string SecondProcessor = "second-processor";

        /// <summary>
        /// The option for the printer at the start.
        /// </summary>
        public const string Printer = "printer";

        /// <summary>
        /// The values of <see cref="Printer"/>, PRINT 0 to 4.
        /// </summary>
        public const string PrinterValues = "none|parallel|serial|user|network";

        /// <summary>
        /// The option for the speed of the serial port.
        /// </summary>
        public const string SerialSpeed = "serial-speed";

        /// <summary>
        /// The values of <see cref="SerialSpeed"/>, BAUD 1 to 8.
        /// </summary>
        public const string SerialSpeedValues = "75|150|300|1200|2400|4800|9600|19200";

        /// <summary>
        /// The option for the data format of the serial port.
        /// </summary>
        public const string SerialFormat = "serial-format";

        /// <summary>
        /// The values of <see cref="SerialFormat"/>, DATA 0 to 7: data bits, parity, stop bits.
        /// </summary>
        public const string SerialFormatValues = "7e2|7o2|7e1|7o1|8n2|8n1|8e1|8o1";

        /// <summary>
        /// The values of a setting that is on or off.
        /// </summary>
        public const string OnOffValues = "on|off";

        // ── Fields ──

        // The number of a setting here is its place among the last values in the saved file: a new setting goes at
        // the end, and so does a new value of a setting.
        private static readonly Place[] Places =
        {
            // FILE: the ROM number of the filing system. DFS is in ROM 9, ADFS in ROM 13.
            new Place(DiskSystem, DiskSystemValues, "dfs", 5, 0x0F, 9, 13),
            new Place(StartFromDisk, OnOffValues, "off", 16, 0x10, 0x10, 0x00),
            new Place(Capitals, CapitalsValues, "shift-small", 11, 0x38, 0x08, 0x20, 0x10),
            new Place(Bell, BellValues, "loud", 16, 0x02, 0x02, 0x00),
            // Bit 3 is the shadow memory, modes 128 to 135.
            new Place(ScreenMode, ScreenModeValues, "7", 10, 0x0F, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15),
            // The second number of TV: 0 is on.
            new Place(Interlace, OnOffValues, "on", 10, 0x10, 0x00, 0x10),
            new Place(SecondProcessor, OnOffValues, "on", 15, 0x01, 0x01, 0x00),
            new Place(Printer, PrinterValues, "parallel", 15, 0xE0, 0 << 5, 1 << 5, 2 << 5, 3 << 5, 4 << 5),
            // The memory holds the number of BAUD less one.
            new Place(SerialSpeed, SerialSpeedValues, "1200", 15, 0x1C, 0 << 2, 1 << 2, 2 << 2, 3 << 2, 4 << 2, 5 << 2, 6 << 2, 7 << 2),
            new Place(SerialFormat, SerialFormatValues, "8n1", 16, 0xE0, 0 << 5, 1 << 5, 2 << 5, 3 << 5, 4 << 5, 5 << 5, 6 << 5, 7 << 5),
        };

        private readonly BbcMasterCmosRtc _memory;

        // For each setting the value that was written into the memory last, as its number in Place.Values.
        private readonly byte[] _last = new byte[Places.Length];

        // A last value changed since the memory was saved.
        private bool _lastChanged;

        // ── Constructors ──

        /// <summary>
        /// Puts RetroCore's defaults into the battery memory of a new machine.
        /// </summary>
        /// <param name="memory">
        /// The clock chip with the battery memory.
        /// </param>
        public BbcMasterStartSettings(BbcMasterCmosRtc memory)
        {
            _memory = memory ?? throw new ArgumentNullException(nameof(memory));
            for (int i = 0; i < Places.Length; i++) Put(i, Places[i].Default);
            // What a new machine starts with is no change to save.
            ClearNvramDirty();
        }

        // ── Properties ──

        /// <inheritdoc/>
        public string NvramId => _memory.NvramId;

        /// <inheritdoc/>
        /// <remarks>
        /// The battery memory, and after it the last values once one of them is not a default.
        /// </remarks>
        public int NvramSize => _memory.NvramSize + (LastAreDefaults() ? 0 : _last.Length);

        /// <inheritdoc/>
        public bool NvramDirty => _lastChanged || _memory.NvramDirty;

        // ── Public methods ──

        /// <summary>
        /// Takes the settings out of the options given to the machine and writes those with a new value into the
        /// battery memory. A setting that is not among the options stays as it is.
        /// </summary>
        /// <param name="args">
        /// The <c>--name=value</c> options; the ones of other settings are passed over.
        /// </param>
        /// <exception cref="ArgumentException">
        /// A setting has a value it does not know. Nothing is written then.
        /// </exception>
        public void Configure(string[] args)
        {
            ArgumentNullException.ThrowIfNull(args);
            Span<int> given = stackalloc int[Places.Length];
            given.Fill(-1);
            for (int a = 0; a < args.Length; a++)
            {
                for (int i = 0; i < Places.Length; i++)
                {
                    if (!TryRead(args[a], Places[i].Name, out string value)) continue;
                    given[i] = Places[i].Find(value);
                    if (given[i] < 0)
                    {
                        throw new ArgumentException("Option '" + Places[i].Name + "': '" + value + "' is not one of "
                            + string.Join("|", Places[i].Values) + ".", nameof(args));
                    }
                }
            }

            for (int i = 0; i < given.Length; i++)
            {
                if (given[i] < 0 || given[i] == _last[i]) continue;
                Put(i, given[i]);
                _lastChanged = true;
            }
        }

        /// <inheritdoc/>
        public byte[] GetNvramSnapshot()
        {
            byte[] memory = _memory.GetNvramSnapshot();
            if (LastAreDefaults()) return memory;
            byte[] all = new byte[memory.Length + _last.Length];
            memory.CopyTo(all, 0);
            _last.CopyTo(all, memory.Length);
            return all;
        }

        /// <inheritdoc/>
        public void LoadNvramSnapshot(ReadOnlySpan<byte> data)
        {
            _memory.LoadNvramSnapshot(data);
            for (int i = 0; i < _last.Length; i++)
            {
                int at = _memory.NvramSize + i;
                bool known = at < data.Length && data[at] < Places[i].Values.Length;
                _last[i] = known ? data[at] : (byte)Places[i].Default;
            }
        }

        /// <inheritdoc/>
        public void ClearNvramDirty()
        {
            _lastChanged = false;
            _memory.ClearNvramDirty();
        }

        // ── Private methods ──

        private void Put(int setting, int value)
        {
            Place place = Places[setting];
            _memory.SetSettingBits(place.Byte, place.Mask, place.Bits[value]);
            _last[setting] = (byte)value;
        }

        private bool LastAreDefaults()
        {
            for (int i = 0; i < _last.Length; i++)
            {
                if (_last[i] != Places[i].Default) return false;
            }
            return true;
        }

        // The value of "--name=value", when the option is the one asked for.
        private static bool TryRead(string? arg, string name, out string value)
        {
            value = string.Empty;
            if (arg == null || arg.Length < name.Length + 3 || arg[name.Length + 2] != '='
                || !arg.StartsWith("--", StringComparison.Ordinal)
                || string.Compare(arg, 2, name, 0, name.Length, StringComparison.OrdinalIgnoreCase) != 0)
            {
                return false;
            }
            value = arg.Substring(name.Length + 3).Trim();
            return true;
        }

        // Where one setting is in the memory: the bits of Mask in Byte, and what they are for each value.
        private sealed class Place
        {
            public Place(string name, string values, string defaultValue, int number, byte mask, params byte[] bits)
            {
                Name = name;
                Values = values.Split('|');
                Default = Find(defaultValue);
                Byte = number;
                Mask = mask;
                Bits = bits;
            }

            public string Name { get; }

            public string[] Values { get; }

            public int Default { get; }

            public int Byte { get; }

            public byte Mask { get; }

            public byte[] Bits { get; }

            public int Find(string value)
            {
                for (int i = 0; i < Values.Length; i++)
                {
                    if (string.Equals(Values[i], value, StringComparison.OrdinalIgnoreCase)) return i;
                }
                return -1;
            }
        }
    }
}
