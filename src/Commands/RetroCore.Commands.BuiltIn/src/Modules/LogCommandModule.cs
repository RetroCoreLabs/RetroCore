//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Commands.Abstractions;
using RetroCore.Common;
using RetroCore.Logging.Nats;

namespace RetroCore.Commands.BuiltIn.Modules
{
    /// <summary>
    /// The <c>log.*</c> commands: where the emulator log goes (console, trace, file, NATS, in any
    /// mix) and how detailed it is.
    /// </summary>
    /// <remarks>
    /// A module of its own with a parameterless constructor, so every host has these commands: the
    /// desktop app, the SDL console program and any test host. They used to live in the debugger
    /// module, which a host only gets when it has a debugger connection.
    /// </remarks>
    [CommandModule(Name = "log", Category = CommandCategories.Program, Description = "Emulator log: level, and where it goes (console, trace, file, NATS).")]
    public sealed class LogCommandModule
    {
        /// <summary>
        /// Create the module.
        /// </summary>
        public LogCommandModule()
        {
        }

        /// <summary>
        /// Add the console to the log's destinations.
        /// </summary>
        /// <param name="level">
        /// Optional level, by name or number.
        /// </param>
        /// <param name="ctx">
        /// Command context.
        /// </param>
        [Command("log.on", Description = "Add the console to where the emulator log goes.")]
        public void LogOn(
            [Opt(Name = "level", Description = "Optional level: Opcodes, CPU, Device, Machine, Trace, Debug, Information, Warning, Error, Fatal (or 0-9).")] string level,
            ICommandContext ctx)
        {
            if (!string.IsNullOrWhiteSpace(level))
            {
                if (!TryParseLevel(level, out Logger.LogLevel lvl)) { ctx.Output.WriteError("Unknown level: " + level); return; }
                Logger.SetLogLevel(lvl);
            }
            Logger.EnableDestination(Logger.LogDestination.Console);
            ctx.Output.WriteLine("Log: on  (level=" + Logger.GetLogLevel() + ", dest=" + Logger.FormatDestinations(Logger.GetDestination()) + ")");
        }

        /// <summary>
        /// Stop sending the log to console, trace, file and NATS.
        /// </summary>
        /// <param name="ctx">
        /// Command context.
        /// </param>
        [Command("log.off", Description = "Stop sending the emulator log to console, trace, file and NATS. An open log window keeps its lines.")]
        public void LogOff(ICommandContext ctx)
        {
            LogOutputs.Apply(Logger.LogDestination.Disabled, null, null, null);
            ctx.Output.WriteLine("Log: off");
        }

        /// <summary>
        /// Set the log level.
        /// </summary>
        /// <param name="level">
        /// The level, by name or number.
        /// </param>
        /// <param name="ctx">
        /// Command context.
        /// </param>
        [Command("log.level", Description = "Set the emulator log level: Opcodes, CPU, Device, Machine, Trace, Debug, Information, Warning, Error, Fatal (or 0-9).")]
        public void LogLevel(
            [Arg(Name = "level", Description = "Level name or number.")] string level,
            ICommandContext ctx)
        {
            if (!TryParseLevel(level, out Logger.LogLevel lvl)) { ctx.Output.WriteError("Unknown level: " + level); return; }
            Logger.SetLogLevel(lvl);
            ctx.Output.WriteLine("Log level: " + Logger.GetLogLevel());
        }

        /// <summary>
        /// Send the log to one or more destinations.
        /// </summary>
        /// <param name="dest">
        /// A list such as <c>console,file,nats</c>, or off.
        /// </param>
        /// <param name="ctx">
        /// Command context.
        /// </param>
        [Command("log.dest", Description = "Where the emulator log goes: console, trace, file, nats, off - several separated by commas, e.g. console,file,nats.")]
        public void LogDest(
            [Arg(Name = "dest", Description = "console | trace | file | nats | off, or a comma list such as console,file.")] string dest,
            ICommandContext ctx)
        {
            if (!Logger.TryParseDestinations(dest, out Logger.LogDestination wanted))
            {
                ctx.Output.WriteError("Unknown destination: " + dest + "  (use console, trace, file, nats or off, separated by commas)");
                return;
            }

            LogOutputs.Apply(wanted, null, null, null);
            ctx.Output.WriteLine("Log dest: " + Logger.FormatDestinations(Logger.GetDestination()));
            if ((wanted & Logger.LogDestination.File) != 0) ctx.Output.WriteLine("Log file: " + Logger.GetLogFile());
            if ((wanted & Logger.LogDestination.Nats) != 0) WriteNatsStatus(ctx);
        }

        /// <summary>
        /// Set the text that stands in front of every log line, so the logs of two programs or
        /// machines can be told apart.
        /// </summary>
        /// <param name="id">
        /// The text; it is put in capitals.
        /// </param>
        /// <param name="ctx">
        /// Command context.
        /// </param>
        [Command("log.id", Description = "Set the text that stands in front of every emulator log line as [ID:text], so the logs of two machines can be told apart. Use 'off' to take it away.")]
        public void LogId(
            [Arg(Name = "id", Description = "The text, put in capitals; or 'off'.")] string id,
            ICommandContext ctx)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                ctx.Output.WriteError("Usage: log.id <text>, or log.id off");
                return;
            }

            string upper = id.Trim().ToUpperInvariant();
            if (upper == "OFF")
            {
                Logger.SetLogID(string.Empty);
                ctx.Output.WriteLine("Log ID: none");
                return;
            }

            Logger.SetLogID(upper);
            ctx.Output.WriteLine("Log ID: " + upper);
        }

        /// <summary>
        /// Set or show the file the File destination writes to.
        /// </summary>
        /// <param name="path">
        /// The log file, or empty to show the current one.
        /// </param>
        /// <param name="ctx">
        /// Command context.
        /// </param>
        [Command("log.file", Description = "Set the file the 'file' log destination writes to; no path shows the current one.")]
        public void LogFile(
            [Opt(Name = "path", Description = "The log file. Omit to show the current file.")] string path,
            ICommandContext ctx)
        {
            if (!string.IsNullOrWhiteSpace(path) && !Logger.TrySetLogFile(path, out string? error))
            {
                ctx.Output.WriteError(error ?? "Cannot open log file '" + path + "'.");
                return;
            }
            ctx.Output.WriteLine("Log file: " + Logger.GetLogFile());
            string? failure = Logger.GetLogFileError();
            if (failure != null) ctx.Output.WriteLine(failure);
        }

        /// <summary>
        /// Set the NATS server and topic, and show how sending is going.
        /// </summary>
        /// <param name="server">
        /// The server URL, or empty to keep it.
        /// </param>
        /// <param name="subject">
        /// The topic, or empty to keep it.
        /// </param>
        /// <param name="ctx">
        /// Command context.
        /// </param>
        [Command("log.nats", Description = "Set the NATS server and topic for the 'nats' log destination (turns it on), or show lines sent and dropped.")]
        public void LogNats(
            [Opt(Name = "server", Description = "NATS server URL (default nats://localhost:4222).")] string server,
            [Opt(Name = "subject", Description = "Topic each log line is published on (default LOG).")] string subject,
            ICommandContext ctx)
        {
            bool change = !string.IsNullOrWhiteSpace(server) || !string.IsNullOrWhiteSpace(subject);
            if (change)
            {
                LogOutputs.Apply(
                    LogOutputs.Current() | Logger.LogDestination.Nats,
                    null,
                    string.IsNullOrWhiteSpace(server) ? null : server,
                    string.IsNullOrWhiteSpace(subject) ? null : subject);
            }
            WriteNatsStatus(ctx);
        }

        /// <summary>
        /// Show the level, the destinations, the log file and the NATS sender.
        /// </summary>
        /// <param name="ctx">
        /// Command context.
        /// </param>
        [Command("log.status", Description = "Show the emulator log level, where it goes, the log file and NATS lines sent and dropped.")]
        public void LogStatus(ICommandContext ctx)
        {
            ctx.Output.WriteLine("Log level: " + Logger.GetLogLevel());
            ctx.Output.WriteLine("Log dest: " + Logger.FormatDestinations(Logger.GetDestination()));
            ctx.Output.WriteLine("Log file: " + Logger.GetLogFile());
            WriteNatsStatus(ctx);
        }

        /// <summary>
        /// Read a level by name (any case) or by number.
        /// </summary>
        private static bool TryParseLevel(string? text, out Logger.LogLevel level)
        {
            level = Logger.LogLevel.Information;
            if (string.IsNullOrWhiteSpace(text)) return false;
            if (!Enum.TryParse(text.Trim(), true, out Logger.LogLevel parsed)) return false;
            if (!Enum.IsDefined(parsed)) return false;
            level = parsed;
            return true;
        }

        /// <summary>
        /// Print the NATS sender's server, topic and counters.
        /// </summary>
        private static void WriteNatsStatus(ICommandContext ctx)
        {
            NatsLogSink? sink = Logger.GetNatsSink() as NatsLogSink;
            if (sink == null)
            {
                ctx.Output.WriteLine("NATS: off");
                return;
            }

            ctx.Output.WriteLine("NATS: " + sink.Server + "  topic " + sink.Subject
                + "  " + (sink.IsConnected ? "connected" : "not connected")
                + "  sent " + sink.Sent + "  dropped " + sink.Dropped);
            if (sink.LastError != null) ctx.Output.WriteLine("NATS error: " + sink.LastError);
        }
    }
}
