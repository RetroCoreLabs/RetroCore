//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.S370.CommLines
{
    /// <summary>Something at the far end changed on its own; the line looks again.</summary>
    public delegate void LineWake();

    /// <summary>
    /// What is at the far end of a line, behind its own modem: a station of this package, or a
    /// connection over TCP. All calls come on the machine thread, in machine time.
    /// </summary>
    public interface ILineStation
    {
        /// <summary>Gets a value indicating whether the far end is there.</summary>
        bool Connected { get; }

        /// <summary>Gets a value indicating whether the far end's request to send is on: received line signal detector at this end.</summary>
        bool Carrier { get; }

        /// <summary>Gets when the far end next does something by itself; <see cref="long.MaxValue"/> for never.</summary>
        long NextChange { get; }

        /// <summary>The line hears here of changes that come from outside.</summary>
        /// <param name="wake">What to call.</param>
        void AttachWake(LineWake wake);

        /// <summary>Do what is due.</summary>
        /// <param name="time">Machine time.</param>
        void Advance(long time);

        /// <summary>Request to send at this end went on or off.</summary>
        /// <param name="on">On.</param>
        /// <param name="time">Machine time.</param>
        void LineCarrier(bool on, long time);

        /// <summary>A bit from this end.</summary>
        /// <param name="mark">True for a mark (1).</param>
        void ReceiveBit(bool mark);

        /// <summary>The next bit to this end; asked for once a bit time while <see cref="Carrier"/> is on.</summary>
        /// <returns>True for a mark.</returns>
        bool SendBit();
    }
}

namespace RetroCore.Devices.S370.CommLines
{
    /// <summary>
    /// Optional for a far end: it is told when this end's data set goes on-hook (data terminal ready
    /// off on a switched line), so the call ends at the far end too - a telnet connection is closed.
    /// The members of <see cref="ILineStation"/> are not changed, so stations without a call (the
    /// 3274, the TCP bit stream) are unchanged.
    /// </summary>
    public interface ILineHangUp
    {
        /// <summary>This end hung up.</summary>
        /// <param name="time">Machine time.</param>
        void HangUp(long time);
    }
}

namespace RetroCore.Devices.S370.CommLines
{
    /// <summary>
    /// A far end reached over TCP (<see cref="TcpLineStation"/>, <see cref="HdlcFrameStation"/>): the
    /// machine's host service starts it and closes it. It listens, or it calls the far end
    /// (<see cref="CommLineSettings.CallHost"/>) and calls again while the far end is not there.
    /// </summary>
    public interface ITcpLineEnd : System.IDisposable
    {
        /// <summary>Gets the port it listens on, or -1 (not started, or it calls).</summary>
        int Port { get; }

        /// <summary>Gets what it calls, <c>HOST:PORT</c>, or null when it listens.</summary>
        string? CallTarget { get; }

        /// <summary>Start listening, or start calling.</summary>
        /// <exception cref="System.Net.Sockets.SocketException">The address or port cannot be listened on.</exception>
        void Start();
    }
}
