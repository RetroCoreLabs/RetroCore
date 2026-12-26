//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Accp.Devices
{
    /// <summary>
    /// Direction of a recorded <see cref="AccpLoggingStub"/> access.
    /// </summary>
    public enum AccpStubDirection
    {
        /// <summary>The firmware read from the stubbed address.</summary>
        Read,

        /// <summary>The firmware wrote to the stubbed address.</summary>
        Write
    }

    /// <summary>
    /// One recorded access to a stubbed peripheral select.
    /// </summary>
    /// <remarks>
    /// A struct rather than a class: the boot records tens of thousands of these
    /// and they live in a pre-allocated ring, so making them reference types would
    /// put the whole trace on the GC heap for no benefit.
    /// </remarks>
    public struct AccpStubAccess
    {
        /// <summary>Bus address the firmware touched.</summary>
        public uint Address;

        /// <summary>Value read or written (byte-wide; the bus splits wider accesses).</summary>
        public byte Value;

        /// <summary>Whether this was a read or a write.</summary>
        public AccpStubDirection Direction;

        /// <summary>Monotonic sequence number, so a caller can tell ordering without timestamps.</summary>
        public long Sequence;
    }

    /// <summary>
    /// Records every access to an unmodelled ACCP peripheral select and returns a
    /// configurable fixed value. This is the instrument that identifies the
    /// octobus controller (NDOBCON / OCTC) — see the ACCP firmware RE notes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The default read value is 0, and that is deliberate — do not change it to
    /// 0xFF.</b> Three separate firmware paths restart the card when status bits read
    /// high:
    /// </para>
    /// <list type="bullet">
    ///   <item><description>the IRQ3 remote master clear (a kick word matching mask
    ///   <c>0xC0FF</c>),</description></item>
    ///   <item><description>the IRQ7 / NMI path (drain <c>0x880000</c>, clear
    ///   <c>0xBB0000</c>, restart),</description></item>
    ///   <item><description>the <c>0x660000</c> bit-5 branch at firmware
    ///   <c>0x082E</c>.</description></item>
    /// </list>
    /// <para>
    /// All three end in <c>jmp 0x00000C72</c>, which re-enters init *after* the RAM
    /// walk-test — so a stub returning 0xFF makes the machine silently restart
    /// mid-test and look like a hang.
    /// </para>
    /// <para>
    /// Reads of <c>0x330000</c> / <c>0x330001</c> never happen: the firmware keeps
    /// RAM shadows of both latch bytes (<c>0x001144EE</c> / <c>0x001144EF</c>) and
    /// only ever writes them. A test that wants the latch state should read those
    /// shadows, not this stub.
    /// </para>
    /// </remarks>
    // NO [ChipRegisterMap] ON PURPOSE. A stub covers a whole 64 KB chip-select window
    // for hardware that is NOT modelled - there are no registers to name. Declaring a
    // register map here would put invented names in front of a user in `chip.ports`
    // and imply the window is understood when it is not. The [Chip] identity below is
    // still worth having: it makes the select visible in `chip.list`, which is exactly
    // the information someone needs when the firmware touches an address nobody has
    // carved yet.
    [Chip(0,
        Name = "ACCP-STUB",
        Description = "Unmodelled chip-select window — serves a constant, logs every access to a ring for later analysis",
        Manufacturer = "Norsk Data",
        PartNumber = "ND-324716",
        Year = 1986)]
    public sealed class AccpLoggingStub : IMemoryDevice
    {
        private readonly uint _start;
        private readonly uint _end;
        private readonly string _name;

        // Pre-allocated ring. The boot performs a bounded number of peripheral
        // accesses, but a runaway firmware loop must not be able to grow this
        // without limit, so the ring overwrites rather than resizing.
        private readonly AccpStubAccess[] _log;
        private int _writeIndex;
        private long _sequence;
        private bool _wrapped;

        private byte _readValue;
        private ushort _memoryType;

        // Sparse per-address read overrides. Almost every stubbed address returns the
        // blanket _readValue, but a few must return something specific or the
        // firmware deadlocks — see SetAddressValue.
        private uint[] _overrideAddresses = System.Array.Empty<uint>();
        private byte[] _overrideValues = System.Array.Empty<byte>();
        private int _overrideCount;

        /// <summary>Default depth of the access ring.</summary>
        public const int DefaultLogDepth = 8192;

        /// <summary>
        /// Creates a stub covering <paramref name="start"/>..<paramref name="end"/>.
        /// </summary>
        /// <param name="name">Human-readable select name, e.g. "OBCON-33".</param>
        /// <param name="start">First bus address (inclusive).</param>
        /// <param name="end">Last bus address (inclusive).</param>
        /// <param name="readValue">Value returned for every read. Leave at 0 — see the remarks on this type.</param>
        /// <param name="logDepth">Ring depth in entries.</param>
        public AccpLoggingStub(string name, uint start, uint end, byte readValue = 0x00, int logDepth = DefaultLogDepth)
        {
            if (logDepth <= 0) throw new ArgumentOutOfRangeException(nameof(logDepth), "log depth must be positive");
            _name = name ?? throw new ArgumentNullException(nameof(name));
            _start = start;
            _end = end;
            _readValue = readValue;
            _log = new AccpStubAccess[logDepth];
        }

        /// <summary>Gets or sets the value returned by every read from this select.</summary>
        public byte ReadValue { get => _readValue; set => _readValue = value; }

        /// <summary>Gets the number of accesses recorded, counting those overwritten by ring wrap.</summary>
        public long AccessCount => _sequence;

        /// <summary>Gets whether the ring has wrapped and therefore lost the oldest entries.</summary>
        public bool Wrapped => _wrapped;

        /// <summary>Gets the display name of this stubbed select.</summary>
        public string Name => _name;

        /// <summary>Gets the chip-type tag used by diagnostics.</summary>
        public string ChipType => "AccpLoggingStub";

        /// <summary>Gets or sets whether the stub answers. Always true in practice.</summary>
        public bool IsEnabled { get; set; } = true;

        /// <summary>Gets the first bus address this stub answers for.</summary>
        public uint StartAddress => _start;

        /// <summary>Gets the last bus address this stub answers for.</summary>
        public uint EndAddress => _end;

        /// <summary>Gets the size in bytes of the stubbed window.</summary>
        public uint Size => _end - _start + 1;

        /// <summary>Gets or sets the memory-type tag carried by this device.</summary>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// Makes one specific address inside this stub's window return a fixed value,
        /// overriding <see cref="ReadValue"/>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This exists because <b>two ACCP firmware polls have no timeout at all</b>.
        /// <c>OctobusTransmitWord</c> @0x7890 spins on <c>0x770007</c> bit 3
        /// (transmit ready) and <c>OctobusReceiveWord</c> @0x786C spins on
        /// <c>0x660001</c> bit 2 (receive available); both are bare <c>beq.b -10</c>
        /// loops. A stub that never raises the bit the firmware is waiting for makes
        /// the card hang — exactly as the real card would with a dead octobus. The
        /// familiar "K I C K   T I M E O U T" message comes from a *caller*, not from
        /// these primitives, so it will never appear to rescue you.
        /// </para>
        /// <para>
        /// Setting the same address twice replaces the previous value.
        /// </para>
        /// </remarks>
        /// <param name="address">Absolute bus address inside this stub's window.</param>
        /// <param name="value">Value reads of that address should return.</param>
        public void SetAddressValue(uint address, byte value)
        {
            for (int i = 0; i < _overrideCount; i++)
            {
                if (_overrideAddresses[i] == address)
                {
                    _overrideValues[i] = value;
                    return;
                }
            }

            if (_overrideCount == _overrideAddresses.Length)
            {
                int grown = _overrideCount == 0 ? 4 : _overrideCount * 2;
                uint[] newAddresses = new uint[grown];
                byte[] newValues = new byte[grown];
                Array.Copy(_overrideAddresses, newAddresses, _overrideCount);
                Array.Copy(_overrideValues, newValues, _overrideCount);
                _overrideAddresses = newAddresses;
                _overrideValues = newValues;
            }

            _overrideAddresses[_overrideCount] = address;
            _overrideValues[_overrideCount] = value;
            _overrideCount++;
        }

        /// <summary>Clears the recorded access ring. Does not change <see cref="ReadValue"/> or any address overrides.</summary>
        public void Reset()
        {
            _writeIndex = 0;
            _sequence = 0;
            _wrapped = false;
        }

        /// <summary>Determines whether <paramref name="address"/> falls inside this stub's window.</summary>
        /// <param name="address">Bus address to test.</param>
        /// <returns><see langword="true"/> when the address is within the window.</returns>
        public bool IsMappedAddress(uint address) => address >= _start && address <= _end;

        /// <summary>Records the read and returns the configured fixed value.</summary>
        /// <param name="address">Bus address being read.</param>
        /// <returns>The value of <see cref="ReadValue"/>.</returns>
        public byte ReadByte(uint address)
        {
            byte value = PeekByte(address);
            Record(address, value, AccpStubDirection.Read);
            return value;
        }

        /// <summary>
        /// Returns what a read would yield without recording the access.
        /// </summary>
        /// <param name="address">Bus address being inspected.</param>
        /// <returns>The value this stub serves for that address.</returns>
        /// <remarks>
        /// <b>Recording IS a side effect here.</b> The ring this stub keeps is the raw
        /// material for the <c>0x220000</c> command-port census, which reasons about
        /// exact access counts and their monotonic sequence numbers. A debugger read
        /// that quietly appended an entry would corrupt that data, and it would do so
        /// invisibly — the census would still look plausible. Peek therefore serves the
        /// value and touches nothing.
        /// </remarks>
        public byte PeekByte(uint address)
        {
            byte value = _readValue;
            for (int i = 0; i < _overrideCount; i++)
            {
                if (_overrideAddresses[i] == address)
                {
                    value = _overrideValues[i];
                    break;
                }
            }

            return value;
        }

        /// <summary>Records the write and discards the value.</summary>
        /// <param name="address">Bus address being written.</param>
        /// <param name="value">Value the firmware wrote.</param>
        public void WriteByte(uint address, byte value)
        {
            Record(address, value, AccpStubDirection.Write);
        }

        /// <summary>
        /// Copies the recorded accesses, oldest first, into a newly allocated array.
        /// </summary>
        /// <remarks>
        /// Allocating is fine here: this is a diagnostic call made by tests after the
        /// run, never on the emulation hot path.
        /// </remarks>
        /// <returns>The recorded accesses in chronological order.</returns>
        public AccpStubAccess[] Snapshot()
        {
            int count = _wrapped ? _log.Length : _writeIndex;
            AccpStubAccess[] result = new AccpStubAccess[count];
            if (count == 0) return result;

            if (!_wrapped)
            {
                Array.Copy(_log, 0, result, 0, count);
                return result;
            }

            // Ring has wrapped: oldest entry sits at _writeIndex.
            int tail = _log.Length - _writeIndex;
            Array.Copy(_log, _writeIndex, result, 0, tail);
            Array.Copy(_log, 0, result, tail, _writeIndex);
            return result;
        }

        private void Record(uint address, byte value, AccpStubDirection direction)
        {
            _log[_writeIndex].Address = address;
            _log[_writeIndex].Value = value;
            _log[_writeIndex].Direction = direction;
            _log[_writeIndex].Sequence = _sequence;

            _sequence++;
            _writeIndex++;
            if (_writeIndex >= _log.Length)
            {
                _writeIndex = 0;
                _wrapped = true;
            }
        }
    }
}
