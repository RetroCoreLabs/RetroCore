//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Machines.Console
{
    /// <summary>
    /// What a block-terminal client of the shared serial server asked for, read from its telnet
    /// terminal type, and the telnet bytes the server and the client have exchanged so far.
    /// </summary>
    /// <remarks>
    /// The server asks for the terminal type itself (to tell a 3270 client from a plain telnet
    /// client) before it knows which terminal the client goes to. The endpoint's protocol code then
    /// starts the same negotiation again, checks that it would have sent exactly
    /// <see cref="SentToClient"/>, and reads <see cref="ReceivedFromClient"/> as if it had arrived
    /// for it, so the negotiation is written once, in the device package.
    /// </remarks>
    public sealed class BlockTerminalRequest
    {
        private readonly byte[] _sent;
        private readonly byte[] _received;

        /// <summary>Makes a request.</summary>
        /// <param name="terminalType">The terminal type as the client sent it, such as <c>IBM-3278-2@0C0</c>.</param>
        /// <param name="baseType">The terminal type without the selector, such as <c>IBM-3278-2</c>.</param>
        /// <param name="model">The display model asked for (from the type, or the server's default when the type names none).</param>
        /// <param name="extended">True when the type ends in <c>-E</c> (extended attributes).</param>
        /// <param name="selector">What followed <c>@</c>: a device address or a group name; empty when nothing did.</param>
        /// <param name="sentToClient">The telnet bytes the server has sent the client.</param>
        /// <param name="receivedFromClient">Every byte the client has sent so far.</param>
        /// <exception cref="ArgumentNullException">Thrown when a text or byte argument is null.</exception>
        public BlockTerminalRequest(string terminalType, string baseType, int model, bool extended, string selector,
            byte[] sentToClient, byte[] receivedFromClient)
        {
            TerminalType = terminalType ?? throw new ArgumentNullException(nameof(terminalType));
            BaseType = baseType ?? throw new ArgumentNullException(nameof(baseType));
            Selector = selector ?? throw new ArgumentNullException(nameof(selector));
            _sent = sentToClient ?? throw new ArgumentNullException(nameof(sentToClient));
            _received = receivedFromClient ?? throw new ArgumentNullException(nameof(receivedFromClient));
            Model = model;
            Extended = extended;
        }

        /// <summary>Gets the terminal type as the client sent it.</summary>
        public string TerminalType { get; }

        /// <summary>Gets the terminal type without the <c>@</c> selector.</summary>
        public string BaseType { get; }

        /// <summary>Gets the display model asked for.</summary>
        public int Model { get; }

        /// <summary>Gets a value indicating whether the type ends in <c>-E</c>.</summary>
        public bool Extended { get; }

        /// <summary>Gets the device address or group name after <c>@</c>, or an empty string.</summary>
        public string Selector { get; }

        /// <summary>Gets the telnet bytes the server has sent the client.</summary>
        public ReadOnlySpan<byte> SentToClient => _sent;

        /// <summary>Gets every byte the client has sent so far.</summary>
        public ReadOnlySpan<byte> ReceivedFromClient => _received;
    }
}
