//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.SystemBus
{
    /// <summary>
    /// Named delegate for lambda-based port read handlers.
    /// Purpose-built delegate (not <see cref="Func{T, TResult}"/>) so reviewers can find callers by type rather than by lambda shape.
    /// </summary>
    /// <param name="port">Port number the CPU is reading from.</param>
    /// <returns>Byte value the handler wants the CPU to see.</returns>
    public delegate byte LambdaIOReadHandler(uint port);

    /// <summary>
    /// Named delegate for lambda-based port write handlers.
    /// </summary>
    /// <param name="port">Port number the CPU is writing to.</param>
    /// <param name="value">Byte value the CPU is writing.</param>
    public delegate void LambdaIOWriteHandler(uint port, byte value);

    /// <summary>
    /// <see cref="IIODevice"/> implementation that dispatches reads and writes
    /// through supplied delegates. Convenient for small port-level fixups
    /// (motherboard latches, debug output ports, ROM-enable toggles) without
    /// needing a full chip class.
    ///
    /// <para>Machines compose I/O by attaching a <see cref="LambdaIOHandler"/>
    /// to the bus via <c>AttachIODevice</c>. This keeps the bus free of
    /// machine-specific logic — the handler is the extension point.</para>
    /// </summary>
    public class LambdaIOHandler : IIODevice, IChip
    {
        private readonly uint _startPort;
        private readonly uint _endPort;
        private readonly LambdaIOReadHandler _readHandler;
        private readonly LambdaIOWriteHandler _writeHandler;
        private readonly LambdaIOReadHandler _peekHandler;
        private readonly string _name;

        /// <summary>Construct a handler that claims ports <paramref name="startPort"/>..<paramref name="endPort"/> (inclusive).</summary>
        /// <param name="startPort">First port.</param>
        /// <param name="endPort">Last port.</param>
        /// <param name="readHandler">Gives the byte for a read by the CPU.</param>
        /// <param name="writeHandler">Takes a byte the CPU writes.</param>
        /// <param name="name">Name of the handler.</param>
        /// <param name="peekHandler">Gives the byte for a look by the debugger, without changing anything. Leave it
        /// out only when <paramref name="readHandler"/> itself changes nothing: it is then used for both.</param>
        public LambdaIOHandler(uint startPort, uint endPort, LambdaIOReadHandler readHandler, LambdaIOWriteHandler writeHandler, string name,
            LambdaIOReadHandler? peekHandler = null)
        {
            _startPort = startPort;
            _endPort = endPort;
            _readHandler = readHandler ?? throw new ArgumentNullException(nameof(readHandler));
            _writeHandler = writeHandler ?? throw new ArgumentNullException(nameof(writeHandler));
            _name = name ?? throw new ArgumentNullException(nameof(name));
            _peekHandler = peekHandler ?? readHandler;
        }

        /// <inheritdoc/>
        public uint StartPort => _startPort;

        /// <inheritdoc/>
        public uint EndPort => _endPort;

        /// <inheritdoc/>
        public string Name => _name;

        /// <inheritdoc/>
        public string ChipType => "LambdaIOHandler";

        /// <inheritdoc/>
        public bool IsEnabled { get; set; } = true;

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port >= _startPort && port <= _endPort;

        /// <inheritdoc/>
        public byte ReadPort(uint port) => _readHandler(port);

        /// <inheritdoc/>
        public byte PeekPort(uint port) => _peekHandler(port);

        /// <inheritdoc/>
        public void WritePort(uint port, byte value) => _writeHandler(port, value);

        /// <inheritdoc/>
        public void Reset()
        {
            // Pure dispatcher — no state to reset. Handlers capture their own state if they need any.
        }
    }
}
