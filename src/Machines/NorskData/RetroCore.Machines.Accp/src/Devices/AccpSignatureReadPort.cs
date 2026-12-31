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
    /// Serves the sixteen-word read sequence the ACCP firmware transposes into its
    /// signature matrix, and passes writes through to a logging stub.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The firmware routine at <c>0x7D26</c> reads <c>0x00220000</c> sixteen times in a
    /// tight loop and transposes the bits into the matrix at <c>0x00114550</c>. See
    /// <see cref="AccpSignatureMatrix"/> for the transpose and for how to compute a
    /// sequence that selects a given CPU model class.
    /// </para>
    /// <para><b>How the read index stays aligned: an ARM signal, not a modular counter</b></para>
    /// <para>
    /// Exactly two sites in the whole image read this address, confirmed by a byte search
    /// for every absolute-long reference to <c>0x00220000</c>:
    /// </para>
    /// <para>
    ///  - <c>0x7D52</c>, the sixteen-read burst inside the matrix builder.
    ///  - <c>0x7BD2</c> in <c>CmdPortWithLatchGate</c>, a single read into <c>D0w</c>.
    /// </para>
    /// <para>
    /// <b>The read at <c>0x7BD2</c> discards its result.</b> <c>D0</c> is never read again
    /// before the routine calls the builder at <c>0x7C28</c> - the following instructions
    /// load <c>D2</c>, <c>D3</c> and <c>D1</c> only. It is a side-effect read, so this
    /// device may serve it any value; what matters is that it must NOT consume a sequence
    /// entry.
    /// </para>
    /// <para>
    /// The arming signal is visible immediately before the call. <c>CmdPortWithLatchGate</c>
    /// writes <c>#0x0005</c> at <c>0x7C18</c>, then <c>#0x0007</c> at <c>0x7C20</c>, then
    /// calls the builder at <c>0x7C28</c>. Between that write and the first burst read the
    /// only code is the builder prologue and its clear-loop over <c>0x114550</c>, neither
    /// of which touches this port. So: <b>a write of <c>0x0007</c> arms the sequence at
    /// entry 0; reads while disarmed return <see cref="IdleReadValue"/> and do not
    /// advance.</b>
    /// </para>
    /// <para>
    /// Writes arriving <b>while armed</b> are ignored. This matters because the interrupt
    /// handlers write this port too, and the kick-service routine at <c>0x6C0</c> writes the
    /// very same <c>0x0007</c> at <c>0x788</c>. An interrupt landing between two burst reads
    /// would otherwise re-arm and restart the sequence, corrupting the matrix. An interrupt
    /// servicing a kick has nothing to say about a transfer already under way.
    /// </para>
    /// <para>
    /// <b>That routine is reached from IRQ level 2 and level 4, NOT level 3.</b> It was
    /// called <c>Irq3KickServiceAndTrace</c> in the Ghidra database and an earlier version of
    /// this comment repeated that, which was wrong. The vector table settles it: IRQ3 is
    /// <c>0x510</c> and IRQ4 is <c>0x694</c>, while this routine starts at <c>0x6C0</c> and
    /// has exactly two callers - <c>0x4F4</c> inside the IRQ2 handler and <c>0x6AA</c> inside
    /// the IRQ4 handler. The mechanism is unaffected; only the level was misattributed. Worth
    /// knowing if you ever mask an interrupt to test this.
    /// </para>
    /// <para><b>Why an earlier "reset on any write" rule failed</b></para>
    /// <para>
    /// Resetting on every write let the frequent <c>0x0005</c> writes re-phase the burst.
    /// Restricting that to writes outside a burst failed differently: the dummy read at
    /// <c>0x7BD2</c> had already advanced the index to 1, so both arming writes looked
    /// mid-burst and were ignored, and the burst ran one entry late. Matrix word 3 came out
    /// <c>0x3D4C</c> instead of <c>0x7F55</c>. Both failures came from treating a shared
    /// counter as if it tracked the burst; the arm signal is what actually does.
    /// </para>
    /// <para><b>Byte order</b></para>
    /// <para>
    /// The bus splits a word access into two byte accesses, so this device serves the
    /// high byte at an even address and the low byte at an odd one, matching the 68000's
    /// big-endian order. The index advances only after the low byte, so one word read
    /// consumes exactly one sequence entry.
    /// </para>
    /// </remarks>
    [Chip(0,
        Name = "ACCP-SIGNATURE-22",
        Description = "Signature-matrix read port at 0x220000 — serves the sixteen words the CPU-class builder transposes",
        Manufacturer = "Norsk Data",
        PartNumber = "ND-324716",
        Year = 1986)]
    [ChipRegisterMap(typeof(AccpSignaturePortRegister), RegisterWidthBytes = 2, ByteOrder = RegisterByteOrder.BigEndian)]
    public sealed class AccpSignatureReadPort : IMemoryDevice
    {
        private readonly uint _start;
        private readonly uint _end;
        private readonly AccpLoggingStub _writeLog;
        private ushort[] _sequence;
        private int _index;
        private long _totalWordReads;
        private long _alignmentResets;
        private long _midBurstWritesIgnored;
        private long _idleReadsServed;
        private long _burstsArmed;
        private bool _armed;
        private byte _pendingWriteHighByte;
        private ushort _memoryType;

        /// <summary>
        /// Word value that arms the sequence when written to this port.
        /// </summary>
        /// <remarks>
        /// Written at firmware <c>0x7C20</c>, two instructions before the call to the
        /// matrix builder at <c>0x7C28</c>.
        /// </remarks>
        public const ushort ArmCommand = 0x0007;

        /// <summary>
        /// Value served for reads that arrive while the sequence is disarmed.
        /// </summary>
        /// <remarks>
        /// The only disarmed read in the image is the dummy at <c>0x7BD2</c>, whose result
        /// is discarded, so this value cannot change firmware behaviour. All-ones is the
        /// defensible model for a bus nobody is driving.
        /// </remarks>
        public const ushort IdleReadValue = 0xFFFF;

        /// <summary>
        /// Creates the port over an address window, with a stub to record writes.
        /// </summary>
        /// <param name="start">
        /// First address of the window.
        /// </param>
        /// <param name="end">
        /// Last address of the window.
        /// </param>
        /// <param name="sequence">
        /// The sixteen words to serve, in read order.
        /// </param>
        /// <param name="writeLog">
        /// Stub that records writes so an unmodelled command still shows up in a trace.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="sequence"/> or <paramref name="writeLog"/> is null.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="sequence"/> does not have
        /// <see cref="AccpSignatureMatrix.WordCount"/> entries.
        /// </exception>
        public AccpSignatureReadPort(uint start, uint end, ushort[] sequence, AccpLoggingStub writeLog)
        {
            if (sequence == null) throw new ArgumentNullException(nameof(sequence));
            if (writeLog == null) throw new ArgumentNullException(nameof(writeLog));
            if (sequence.Length != AccpSignatureMatrix.WordCount)
                throw new ArgumentException(
                    $"The sequence needs exactly {AccpSignatureMatrix.WordCount} words; got {sequence.Length}.",
                    nameof(sequence));

            _start = start;
            _end = end;
            _sequence = sequence;
            _writeLog = writeLog;
        }

        /// <summary>
        /// Gets or sets the sixteen-word read sequence.
        /// </summary>
        /// <remarks>
        /// Assigning also resets the read index, so a test can change the sequence
        /// between runs without leaving a half-consumed burst behind.
        /// </remarks>
        /// <exception cref="ArgumentNullException">
        /// Thrown when the value is null.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when the value does not have <see cref="AccpSignatureMatrix.WordCount"/> entries.
        /// </exception>
        public ushort[] Sequence
        {
            get => _sequence;
            set
            {
                if (value == null) throw new ArgumentNullException(nameof(value));
                if (value.Length != AccpSignatureMatrix.WordCount)
                    throw new ArgumentException(
                        $"The sequence needs exactly {AccpSignatureMatrix.WordCount} words; got {value.Length}.",
                        nameof(value));
                _sequence = value;
                _index = 0;
                _armed = false;
            }
        }

        /// <summary>
        /// Gets how many entries of the current burst have been consumed.
        /// </summary>
        public int ReadIndex => _index;

        /// <summary>
        /// Gets whether a burst is currently under way.
        /// </summary>
        public bool IsArmed => _armed;

        /// <summary>
        /// Gets the total number of word reads served since construction.
        /// </summary>
        /// <remarks>
        /// Diagnostic. Counts only reads that consumed a sequence entry, so this MUST be
        /// an exact multiple of sixteen. Anything else means a burst was cut short.
        /// </remarks>
        public long TotalWordReads => _totalWordReads;

        /// <summary>
        /// Gets the number of reads served while disarmed.
        /// </summary>
        /// <remarks>
        /// These are the dummy reads at firmware <c>0x7BD2</c>. They consume nothing.
        /// </remarks>
        public long IdleReadsServed => _idleReadsServed;

        /// <summary>
        /// Gets the number of bursts armed by a write of <see cref="ArmCommand"/>.
        /// </summary>
        public long BurstsArmed => _burstsArmed;

        /// <summary>
        /// Gets the number of times a write armed the sequence.
        /// </summary>
        /// <remarks>
        /// Equal to <see cref="BurstsArmed"/>; kept as the older diagnostic name.
        /// </remarks>
        public long AlignmentResets => _alignmentResets;

        /// <summary>
        /// Gets the number of writes that arrived mid-burst and were ignored.
        /// </summary>
        /// <remarks>
        /// Non-zero is expected and correct: the interrupt handlers write this port, and
        /// <c>0x788</c> writes <see cref="ArmCommand"/> itself.
        /// </remarks>
        public long MidBurstWritesIgnored => _midBurstWritesIgnored;

        /// <summary>
        /// Gets the device name shown in a bus map.
        /// </summary>
        public string Name => "SIGNATURE-22";

        /// <summary>
        /// Gets the chip type shown in a bus map.
        /// </summary>
        public string ChipType => "AccpSignatureReadPort";

        /// <summary>
        /// Gets or sets whether this device responds.
        /// </summary>
        public bool IsEnabled { get; set; } = true;

        /// <summary>
        /// Gets the first address of the window.
        /// </summary>
        public uint StartAddress => _start;

        /// <summary>
        /// Gets the last address of the window.
        /// </summary>
        public uint EndAddress => _end;

        /// <summary>
        /// Gets the window size in bytes.
        /// </summary>
        public uint Size => _end - _start + 1;

        /// <summary>
        /// Gets or sets the memory-type tag used by the bus.
        /// </summary>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// Returns whether an address falls in this window.
        /// </summary>
        /// <param name="address">
        /// Address to test.
        /// </param>
        /// <returns>
        /// True when <paramref name="address"/> is inside the window.
        /// </returns>
        public bool IsMappedAddress(uint address) => address >= _start && address <= _end;

        /// <summary>
        /// Disarms the port and rewinds to the start of the sequence.
        /// </summary>
        public void Reset()
        {
            _index = 0;
            _armed = false;
            _pendingWriteHighByte = 0;
        }

        /// <summary>
        /// Serves one byte of the current sequence word.
        /// </summary>
        /// <param name="address">
        /// Address being read. An even address yields the high byte, an odd one the low
        /// byte and then advances the index.
        /// </param>
        /// <returns>
        /// The requested byte of the current sequence word.
        /// </returns>
        public byte ReadByte(uint address) => ReadByteImpl(address, peek: false);

        /// <summary>
        /// Returns the byte <see cref="ReadByte"/> would return, without consuming the
        /// sequence entry.
        /// </summary>
        /// <param name="address">
        /// Address being inspected.
        /// </param>
        /// <returns>
        /// The same byte a live read would produce.
        /// </returns>
        /// <remarks>
        /// <b>This override is not optional.</b> A live read of the low byte advances
        /// <c>_index</c> and can disarm the burst, so the Cli's <c>chip.read</c> /
        /// <c>chip.dump</c> would silently corrupt the signature matrix — and therefore
        /// the CPU model class the firmware derives — just by looking at the port. One
        /// stray inspection during the sixteen-word burst is exactly the failure recorded
        /// in the class remarks (matrix word 3 coming out wrong).
        /// </remarks>
        public byte PeekByte(uint address) => ReadByteImpl(address, peek: true);

        /// <summary>
        /// The single read path. <paramref name="peek"/> gates every side effect; the
        /// byte returned is identical either way.
        /// </summary>
        /// <param name="address">
        /// Address being read.
        /// </param>
        /// <param name="peek">
        /// When <see langword="true"/>, no counter moves and no entry is consumed.
        /// </param>
        /// <returns>
        /// The byte for this address.
        /// </returns>
        private byte ReadByteImpl(uint address, bool peek)
        {
            // Disarmed: serve a constant and consume nothing. The only disarmed reader in
            // the image throws its result away - see the class remarks.
            if (!_armed)
            {
                if ((address & 1) != 0 && !peek) _idleReadsServed++;
                return (address & 1) == 0 ? (byte)(IdleReadValue >> 8) : (byte)(IdleReadValue & 0xFF);
            }

            ushort word = _sequence[_index];

            if ((address & 1) == 0)
                return (byte)(word >> 8);

            if (!peek)
            {
                // Low byte completes the word, so consume this entry.
                _index++;
                _totalWordReads++;

                // The burst is exactly sixteen words; disarm so nothing after it can drift.
                if (_index >= AccpSignatureMatrix.WordCount)
                    _armed = false;
            }

            return (byte)(word & 0xFF);
        }

        /// <summary>
        /// Records a write and resets the read index.
        /// </summary>
        /// <param name="address">
        /// Address being written.
        /// </param>
        /// <param name="value">
        /// Byte being written.
        /// </param>
        /// <remarks>
        /// <para>
        /// Resetting on write is what keeps the sixteen-read burst aligned - see the
        /// class remarks.
        /// </para>
        /// <para>
        /// <b>A write CANNOT re-phase a burst that is already underway.</b> The interrupt
        /// handlers write this port (firmware <c>0x72E</c>, <c>0x78C</c>, <c>0x7AC</c>,
        /// <c>0x82A</c>), and interrupts are presented every instruction, so an interrupt
        /// landing between two reads of the burst would otherwise reset the index and
        /// corrupt the matrix. Observed exactly that: word 3 came out <c>0x7A59</c>
        /// instead of <c>0x7F55</c>, with bits 2, 3, 8 and 10 wrong - the reads that fell
        /// after an interrupt. Ignoring writes while the index is mid-sequence fixes it,
        /// and it is the right rule anyway: an interrupt writing a command word has
        /// nothing to say about a transfer already in progress.
        /// </para>
        /// </remarks>
        public void WriteByte(uint address, byte value)
        {
            if ((address & 1) == 0)
            {
                // High byte of a word write; hold it until the low byte completes the word.
                _pendingWriteHighByte = value;
            }
            else
            {
                ushort word = (ushort)((_pendingWriteHighByte << 8) | value);

                if (_armed)
                {
                    // A burst is under way - an interrupt writing a command word says
                    // nothing about it. Ignore, including a second ArmCommand.
                    _midBurstWritesIgnored++;
                }
                else if (word == ArmCommand)
                {
                    _armed = true;
                    _index = 0;
                    _burstsArmed++;
                    _alignmentResets++;
                }
            }

            _writeLog.WriteByte(address, value);
        }
    }
}
