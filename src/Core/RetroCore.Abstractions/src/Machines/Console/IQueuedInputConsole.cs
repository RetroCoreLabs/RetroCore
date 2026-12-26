//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Machines.Console
{
    /// <summary>
    /// A console port that queues the bytes written to it and hands them to its chip only when
    /// the machine thread asks.
    /// </summary>
    /// <remarks>
    /// <para>A machine is one thread. Transports (a COM port reader, a socket, an SSH session)
    /// and UI paste run on other threads and call <see cref="IMachineConsole.TryWriteByte"/>
    /// from there. A port that implements this interface never lets those calls reach the chip:
    /// it parks the bytes in a single-producer, single-consumer ring and delivers them from
    /// <see cref="DeliverQueuedInput"/>, which the machine thread calls before each run slice
    /// (see <c>MachineBase.DrainConsoleInput</c>). The chip stays single-threaded.</para>
    ///
    /// <para>One producer per port: two transports writing the same port at once is not
    /// supported, the same rule the ring itself has.</para>
    /// </remarks>
    public interface IQueuedInputConsole
    {
        /// <summary>
        /// Moves queued bytes into the chip. Call on the machine thread only.
        /// </summary>
        /// <returns>
        /// The number of bytes delivered this call.
        /// </returns>
        int DeliverQueuedInput();
    }
}
