//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Common;

namespace RetroCore.Logging.Nats
{
    /// <summary>
    /// Sets where the emulator log goes, in one call every host uses: the console command
    /// <c>log.dest</c>, the desktop app's start flags and saved settings, and its log window.
    /// </summary>
    /// <remarks>
    /// The log window's own channel (the Event destination) is never switched off here: it belongs
    /// to the window, which turns it on when it opens and off when it closes.
    /// </remarks>
    public static class LogOutputs
    {
        /// <summary>
        /// Send the log to exactly the places in <paramref name="wanted"/>, starting or stopping the
        /// NATS sender to match.
        /// </summary>
        /// <param name="wanted">
        /// The destinations: console, trace, file and NATS, in any combination.
        /// </param>
        /// <param name="file">
        /// The log file, or null to keep the current one.
        /// </param>
        /// <param name="natsServer">
        /// The NATS server URL, or null to keep the current one (first time: the default).
        /// </param>
        /// <param name="natsSubject">
        /// The NATS topic, or null to keep the current one (first time: the default).
        /// </param>
        public static void Apply(Logger.LogDestination wanted, string? file, string? natsServer, string? natsSubject)
        {
            if (file != null) Logger.SetLogFile(file);

            NatsLogSink? current = Logger.GetNatsSink() as NatsLogSink;
            NatsLogSink.Configure(
                (wanted & Logger.LogDestination.Nats) != 0,
                natsServer ?? current?.Server,
                natsSubject ?? current?.Subject);

            Logger.LogDestination window = Logger.GetDestination() & Logger.LogDestination.Event;
            Logger.SetDestination(wanted | window);
        }

        /// <summary>
        /// The destinations that are on, leaving out the log window's own channel.
        /// </summary>
        /// <returns>
        /// Console, trace, file and NATS, as they are now.
        /// </returns>
        public static Logger.LogDestination Current()
        {
            return Logger.GetDestination() & ~Logger.LogDestination.Event;
        }
    }
}
