//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Machines.Console
{
    /// <summary>
    /// One block terminal of a machine (an IBM 3270 display station) that the shared serial server
    /// can hand a client to: what kind it is, where it is, which model, which group, and whether a
    /// client is on it.
    /// </summary>
    /// <remarks>
    /// <para>The shared server only finds out what the client is (its telnet terminal type) and picks
    /// the endpoint; the endpoint runs the terminal protocol (TN3270, RFC 1576) over the client's
    /// connection, so that code exists once, in the device package.</para>
    /// <para>Thread rules: <see cref="IsBusy"/> and <see cref="Holder"/> may be read from any thread.
    /// <see cref="TryConnect"/> and <see cref="ShowMessage"/> are called on the server's client
    /// thread, which then feeds the returned session what the client sends.</para>
    /// </remarks>
    public interface IBlockTerminalEndpoint
    {
        /// <summary>Gets the terminal kind, such as <c>3270</c>.</summary>
        string Kind { get; }

        /// <summary>Gets the device address, such as <c>0C0</c> (three hex digits on a System/370).</summary>
        string Address { get; }

        /// <summary>
        /// Gets the display model (2 to 5 for a 3278); a client must ask for the same model unless
        /// <see cref="TakesAnyModel"/> is true.
        /// </summary>
        int Model { get; }

        /// <summary>
        /// Gets a value indicating whether the terminal takes a client of any model and runs at the
        /// client's model while it is connected, as a local 3270 on the reference mainframe emulator
        /// does. Default false: the client must name <see cref="Model"/>.
        /// </summary>
        bool TakesAnyModel => false;

        /// <summary>
        /// Gets the group the terminal belongs to, or an empty string for none. A terminal in a group
        /// is only handed to a client that names the group (unless the server is set to hand grouped
        /// terminals to any client).
        /// </summary>
        string Group { get; }

        /// <summary>Gets a value indicating whether a client is on the terminal now.</summary>
        bool IsBusy { get; }

        /// <summary>Gets who is on the terminal, such as <c>tn3270 from 192.168.1.20</c>, or null when free.</summary>
        string? Holder { get; }

        /// <summary>
        /// Takes the terminal for a client, unless another client holds it.
        /// </summary>
        /// <param name="request">What the client asked for, and the telnet bytes exchanged so far.</param>
        /// <param name="client">The client's connection.</param>
        /// <returns>The session to feed the client's bytes to, or null when the terminal was taken just now.</returns>
        IBlockTerminalSession? TryConnect(BlockTerminalRequest request, IBlockTerminalClient client);

        /// <summary>
        /// Shows a client a message in its own terminal protocol (for example "all display stations
        /// are busy") and then ends its connection. Does not take the terminal: any endpoint of the
        /// right kind can do it.
        /// </summary>
        /// <param name="request">What the client asked for, and the telnet bytes exchanged so far.</param>
        /// <param name="client">The client's connection.</param>
        /// <param name="message">The message, in plain words.</param>
        /// <returns>The session to feed the client's bytes to until it ends.</returns>
        IBlockTerminalSession ShowMessage(BlockTerminalRequest request, IBlockTerminalClient client, string message);
    }
}
