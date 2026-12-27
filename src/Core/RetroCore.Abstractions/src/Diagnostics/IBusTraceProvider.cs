//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>
    /// A bus that owns one trace (an <see cref="IBusTraceSource"/>) and hands it out on request.
    /// The machine's bus list asks for it when the bus is registered, so the <c>bus.*</c>
    /// commands, the MCP tools and the bus activity window all reach the same trace object, and
    /// a machine does not have to build or register the trace itself.
    /// </summary>
    /// <remarks>
    /// The trace is built on the first call and the same object is returned after that; the name
    /// and clock of the first call stay. Building it costs the bus nothing while it is off: the
    /// trace joins the bus's events only while it records (or while a window watches it).
    /// </remarks>
    public interface IBusTraceProvider
    {
        /// <summary>
        /// Gets the bus's one trace, building it on the first call.
        /// </summary>
        /// <param name="name">
        /// The bus's name as the machine registered it, for example "IDE2" or "SCSI #1".
        /// </param>
        /// <param name="clock">
        /// What stamps each record with a time (machine time, in cycles of the declared clock); null stamps 0.
        /// </param>
        /// <returns>
        /// The trace.
        /// </returns>
        IBusTraceSource GetBusTrace(string name, BusTraceClock? clock);
    }
}
