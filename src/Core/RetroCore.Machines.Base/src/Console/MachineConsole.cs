//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;

namespace RetroCore.Machines.Base.Console
{
    /// <summary>
    /// Concrete <see cref="IMachineConsole"/> built on two single-producer /
    /// single-consumer ring buffers — one per direction. Zero-allocation hot
    /// path: <see cref="TryWriteByte"/>, <see cref="EmitByteToHost"/>, and
    /// <see cref="TryDequeueInput"/> never allocate.
    /// </summary>
    /// <remarks>
    /// <para><b>Threading contract.</b> One producer + one consumer per
    /// direction. The chip is the consumer of the host→machine ring (calls
    /// <see cref="TryDequeueInput"/>) and the producer of the machine→host
    /// stream (raises <see cref="OnByteOutput"/> via <see cref="EmitByteToHost"/>).
    /// The host is the mirror — producer of host→machine, consumer of
    /// machine→host via the event.</para>
    ///
    /// <para>Concurrent producers on the same direction are NOT supported —
    /// renderers + transports that share a port coordinate at a higher layer
    /// (see <c>console-architecture.md</c>).</para>
    ///
    /// <para><b>Ring layout.</b> Head/tail are <i>monotonic</i> counters that
    /// wrap at <c>int.MaxValue</c>; the index into the byte buffer is
    /// <c>head AND (capacity-1)</c> (bitwise). This distinguishes empty
    /// (<c>head == tail</c>) from full (<c>head - tail == capacity</c>)
    /// without sacrificing a slot. Buffer capacity is rounded up to the next
    /// power of two so the mask works.</para>
    /// </remarks>
    public sealed class MachineConsole : IMachineConsole, IConsoleInputActivity, IConsoleOutputActivity, IConsoleDisplayName, IConsolePlace
    {
        /// <summary>Default per-direction ring buffer size (in bytes) when the caller doesn't specify.</summary>
        public const int DefaultBufferSize = 8 * 1024;

        private readonly string _name;
        private readonly ConsoleKind _kind;
        private readonly int? _baudRate;
        private readonly Encoding _encoding;

        private readonly byte[] _inputBuf;
        private readonly int _inputCapacity;
        private readonly int _inputMask;
        private int _inputHead;
        private int _inputTail;

        private readonly byte[] _outputBuf;
        private readonly int _outputCapacity;
        private readonly int _outputMask;
        private int _outputHead;
        private int _outputTail;

        /// <inheritdoc/>
        public event ConsoleByteOutput? OnByteOutput;

        /// <inheritdoc/>
        public event ConsoleByteInput? OnByteInput;

        /// <inheritdoc/>
        public event ConsoleBytesOutput? OnBytesOutput;

        /// <inheritdoc/>
        /// <remarks>
        /// Raised on both emit paths before delivery, whether or not anything receives the bytes, so
        /// a byte trace sees exactly what the chip emitted without changing who gets it.
        /// </remarks>
        public event ConsoleBytesOutput? OnBytesEmitted;

        /// <summary>
        /// Construct a console port with default 8 KB buffers, UTF-8 encoding,
        /// and the supplied <paramref name="name"/> / <paramref name="kind"/>.
        /// </summary>
        /// <param name="name">Stable identifier for the port — surfaces in <c>console.list</c>.</param>
        /// <param name="kind">Coarse classification — drives default renderer / transport choices.</param>
        /// <param name="baudRate">Optional nominal baud rate. Pass null for software-trap ports (BDOS).</param>
        /// <param name="bufferSize">Per-direction ring buffer size in bytes — rounded up to the next power of two (minimum 16).</param>
        /// <param name="encoding">Encoding the bytes on the wire use. Defaults to UTF-8.</param>
        public MachineConsole(string name, ConsoleKind kind = ConsoleKind.Teletype, int? baudRate = null, int bufferSize = DefaultBufferSize, Encoding? encoding = null)
        {
            if (name == null) throw new ArgumentNullException(nameof(name));
            if (bufferSize < 16) bufferSize = 16;
            int sized = RoundUpPow2(bufferSize);
            _name = name;
            _kind = kind;
            _baudRate = baudRate;
            _encoding = encoding ?? Encoding.UTF8;
            _inputBuf = new byte[sized];
            _outputBuf = new byte[sized];
            _inputCapacity = sized;
            _outputCapacity = sized;
            _inputMask = sized - 1;
            _outputMask = sized - 1;
        }

        /// <inheritdoc/>
        public string Name => _name;

        /// <summary>
        /// Gets or sets the name a person knows the port by on the real machine, shown as its
        /// terminal tab's title (such as <c>COM1</c>); empty (the default) lets the host build the
        /// title from <see cref="Name"/>.
        /// </summary>
        public string DisplayName { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets where the port is in the machine, such as <c>ISA slot 2</c>; empty (the
        /// default) when it is not on a card or the machine does not say.
        /// </summary>
        public string Place { get; set; } = string.Empty;

        /// <inheritdoc/>
        public ConsoleKind Kind => _kind;

        /// <inheritdoc/>
        public int? BaudRate => _baudRate;

        /// <inheritdoc/>
        public Encoding Encoding => _encoding;

        /// <inheritdoc/>
        public bool CanAcceptInput
        {
            get
            {
                int head = Volatile.Read(ref _inputHead);
                int tail = Volatile.Read(ref _inputTail);
                return (head - tail) < _inputCapacity;
            }
        }

        /// <inheritdoc/>
        public int PendingInputCount
        {
            get
            {
                int head = Volatile.Read(ref _inputHead);
                int tail = Volatile.Read(ref _inputTail);
                return head - tail;
            }
        }

        /// <inheritdoc/>
        public int PendingOutputCount
        {
            get
            {
                int head = Volatile.Read(ref _outputHead);
                int tail = Volatile.Read(ref _outputTail);
                return head - tail;
            }
        }

        /// <inheritdoc/>
        public bool TryWriteByte(byte b)
        {
            int head = Volatile.Read(ref _inputHead);
            int tail = Volatile.Read(ref _inputTail);
            if ((head - tail) >= _inputCapacity) return false;
            _inputBuf[head & _inputMask] = b;
            Volatile.Write(ref _inputHead, head + 1);
            OnByteInput?.Invoke(b);   // host → machine: announce RX for activity LEDs
            return true;
        }

        /// <inheritdoc/>
        public bool TryWriteBytes(ReadOnlySpan<byte> data)
        {
            int head = Volatile.Read(ref _inputHead);
            int tail = Volatile.Read(ref _inputTail);
            int free = _inputCapacity - (head - tail);
            if (data.Length > free) return false;
            int h = head;
            for (int i = 0; i < data.Length; i++)
            {
                _inputBuf[h & _inputMask] = data[i];
                h++;
            }
            Volatile.Write(ref _inputHead, h);

            // host → machine: announce each RX byte for activity LEDs (only on the accepted path).
            ConsoleByteInput? input = OnByteInput;
            if (input != null)
            {
                for (int i = 0; i < data.Length; i++)
                {
                    input(data[i]);
                }
            }

            return true;
        }

        /// <summary>
        /// Chip-side: try to pull the next byte the host queued for this port.
        /// Returns <c>false</c> when no byte is currently buffered. Single-consumer
        /// contract: only one thread (the emulated CPU / chip thread) calls this.
        /// </summary>
        /// <param name="b">Byte pulled from the queue on success; zero on empty.</param>
        public bool TryDequeueInput(out byte b)
        {
            int head = Volatile.Read(ref _inputHead);
            int tail = Volatile.Read(ref _inputTail);
            if (head == tail) { b = 0; return false; }
            b = _inputBuf[tail & _inputMask];
            Volatile.Write(ref _inputTail, tail + 1);
            return true;
        }

        /// <summary>
        /// For the debugger: gives the byte the next <see cref="TryDequeueInput"/> gives and leaves it there.
        /// </summary>
        /// <param name="b">The byte; zero when none is waiting.</param>
        /// <returns><c>false</c> when none is waiting.</returns>
        public bool TryPeekInput(out byte b)
        {
            int tail = Volatile.Read(ref _inputTail);
            bool any = Volatile.Read(ref _inputHead) != tail;
            b = any ? _inputBuf[tail & _inputMask] : (byte)0;
            return any;
        }

        /// <summary>
        /// Chip-side: emit a single byte to subscribers. Raises
        /// <see cref="OnByteOutput"/>. The byte is also pushed into the
        /// diagnostic output ring (drained immediately when a subscriber
        /// is attached, so <see cref="PendingOutputCount"/> reads 0 in the
        /// happy path; remains buffered when nobody is listening).
        /// </summary>
        /// <param name="b">Byte emitted by the chip.</param>
        public void EmitByteToHost(byte b)
        {
            ConsoleByteOutput? handler = OnByteOutput;
            int head = Volatile.Read(ref _outputHead);
            int tail = Volatile.Read(ref _outputTail);
            if ((head - tail) < _outputCapacity)
            {
                _outputBuf[head & _outputMask] = b;
                Volatile.Write(ref _outputHead, head + 1);
            }

            // Observation first, delivery second: a trace sees the byte even when nobody receives it.
            ConsoleBytesOutput? emitted = OnBytesEmitted;
            if (emitted != null)
            {
                Span<byte> one = stackalloc byte[1];
                one[0] = b;
                emitted(one);
            }

            if (handler != null)
            {
                handler(b);
                // Bytes delivered — keep the diagnostic ring tail in step with head
                // so PendingOutputCount reports the canonical "nothing pending".
                Volatile.Write(ref _outputTail, Volatile.Read(ref _outputHead));
            }
        }

        /// <summary>
        /// Chip-side: emit a multi-byte burst. Raises <see cref="OnBytesOutput"/>
        /// once (preferred — single dispatch for high-throughput chips like
        /// HDLC); when no subscriber is attached to that event, falls back to
        /// per-byte <see cref="OnByteOutput"/> so simple subscribers don't
        /// miss bytes.
        /// </summary>
        /// <param name="data">Bytes to emit. The span is consumed during the call.</param>
        public void EmitBytesToHost(ReadOnlySpan<byte> data)
        {
            if (data.Length == 0) return;

            // Capture both handlers up front so a subscriber unhooking mid-call
            // doesn't observe a torn view.
            ConsoleBytesOutput? bulk = OnBytesOutput;
            ConsoleByteOutput? single = OnByteOutput;

            // Bookkeeping ring — best-effort write, drop on overflow.
            int head = Volatile.Read(ref _outputHead);
            int tail = Volatile.Read(ref _outputTail);
            int free = _outputCapacity - (head - tail);
            int copied = data.Length <= free ? data.Length : free;
            int h = head;
            for (int i = 0; i < copied; i++)
            {
                _outputBuf[h & _outputMask] = data[i];
                h++;
            }
            if (copied > 0) Volatile.Write(ref _outputHead, h);

            // Observation first, delivery second (see OnBytesEmitted).
            OnBytesEmitted?.Invoke(data);

            if (bulk != null)
            {
                bulk(data);
            }
            else if (single != null)
            {
                for (int i = 0; i < data.Length; i++) single(data[i]);
            }

            if (bulk != null || single != null)
            {
                Volatile.Write(ref _outputTail, Volatile.Read(ref _outputHead));
            }
        }

        private static int RoundUpPow2(int v)
        {
            if (v <= 1) return 1;
            v--;
            v |= v >> 1;
            v |= v >> 2;
            v |= v >> 4;
            v |= v >> 8;
            v |= v >> 16;
            return v + 1;
        }
    }
}
