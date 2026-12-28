//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define  _LOG_TIME_
using System;
using System.Diagnostics;
using System.IO;

namespace RetroCore.Common
{
    /// <summary>
    /// This class contains the logic for Debug logging from the different modules
    /// </summary>
    public static class Logger
    {

        /// <summary>Delegate type used by the event-based log destinations.</summary>
        /// <param name="message">The complete log payload.</param>
        public delegate void LogMessage(CoreLogMessage message);

        /// <summary>
        /// Hook this to collect logs from source code debug-logs
        /// </summary>
        public static event LogMessage? OnLogDebugMessage;

        /// <summary>
        /// Hook this to collect logs from Debugger
        /// </summary>
        public static event LogMessage? OnLogDebugger;


        /// <summary>
        /// Log level for DEBUG messages
        /// </summary>
        public enum LogLevel
        {
            /// <summary>
            /// Logs that contain execution code from the running CPU. This is the lowest level of log we can get to.
            /// These messages are disabled by default and should never be enabled in a production environment.
            /// </summary>
            Opcodes,

            /// <summary>
            /// Logs that contain certain CPU activities
            /// </summary>
            CPU,

            /// <summary>
            /// Logs that contain execution code from the HW Devices
            /// These messages are disabled by default and should never be enabled in a production environment.
            /// </summary>
            Device,

            /// <summary>
            /// Logs that contain execution code from the Machine
            /// These messages are disabled by default and should never be enabled in a production environment.
            /// </summary>
            Machine,

            /// <summary>
            /// Logs that contain the most detailed messages.
            /// These messages are disabled by default and should never be enabled in a production environment.
            /// </summary>
            Trace,

            /// <summary>
            /// Logs that are used for interactive investigation during development.
            /// These logs should primarily contain information useful for debugging and have no long-term value.
            /// </summary>
            Debug,

            /// <summary>
            /// Logs that track the general flow of the application.
            /// These logs should have long-term value.
            /// </summary>
            Information,

            /// <summary>
            /// Logs that highlight an abnormal or unexpected event in the application flow, but do not otherwise cause the application execution to stop.
            /// </summary>
            Warning,

            /// <summary>
            /// Logs that highlight an abnormal or unexpected event in the application flow, but do not otherwise cause the application execution to stop.
            /// </summary>
            Error,

            /// <summary>
            /// Logs that describe an unrecoverable application or system crash, or a catastrophic failure that requires immediate attention.
            /// </summary>
            Fatal,
        }

        /// <summary>
        /// Where log output is sent. A set of flags: several destinations can be on at once.
        /// </summary>
        /// <remarks>
        /// Before November 2026 this was a single choice, so opening a log window (Event) switched
        /// file logging off. Now each destination is turned on and off on its own.
        /// </remarks>
        [Flags]
        public enum LogDestination
        {
            /// <summary>
            /// No logging output.
            /// </summary>
            Disabled = 0,

            /// <summary>
            /// Write to the process standard output stream.
            /// </summary>
            Console = 1 << 0,

            /// <summary>
            /// Write through <see cref="System.Diagnostics.Trace"/> (view with DebugView).
            /// </summary>
            Trace = 1 << 1,

            /// <summary>
            /// Invoke <see cref="OnLogDebugMessage"/> / <see cref="OnLogDebugger"/> subscribers (a log window).
            /// </summary>
            Event = 1 << 2,

            /// <summary>
            /// Append to a file: the path set by <see cref="SetLogFile"/>, or file-trace.txt in the
            /// Logs folder of RetroCore's hidden data folder.
            /// </summary>
            File = 1 << 3,

            /// <summary>
            /// Publish to a NATS server through the sink set by <see cref="SetNatsSink"/>.
            /// </summary>
            /// <remarks>
            /// The NATS client lives in its own package so this package keeps its small dependency
            /// list. With no sink set, lines for this destination are dropped.
            /// </remarks>
            Nats = 1 << 4,
        }

        /// <summary>
        /// A receiver for finished log lines, used for destinations whose code lives outside this
        /// package (NATS).
        /// </summary>
        public interface ILogLineSink
        {
            /// <summary>
            /// Take one log line. Called on the thread that logged, so it must return at once.
            /// </summary>
            /// <param name="level">
            /// The line's level.
            /// </param>
            /// <param name="text">
            /// The line, with its time stamp.
            /// </param>
            void WriteLine(LogLevel level, string text);
        }

        /// <summary>
        /// Output destinations for Debug-Logs from the source code
        /// </summary>
        internal static LogDestination Destination { get; set; } = LogDestination.Disabled;

        /// <summary>
        /// Output destinations for debugger
        /// </summary>
        internal static LogDestination DbgDestination { get; set; } = LogDestination.Console;

        internal static LogLevel Level { get; set; } = LogLevel.Debug;

        internal static LogLevel DbgLevel { get; set; } = LogLevel.Information;

        internal static string LogID { get; set; } = "";

        // The NATS sender, set by the host; null drops NATS lines.
        private static ILogLineSink? s_natsSink;

        /// <summary>Set the short identifier that is prefixed to every log line (useful when multiple emulator instances share the same output).</summary>
        public static void SetLogID(string id)
        {
            LogID = id;
        }

        /// <summary>Set the output destinations for debugger (<see cref="Dbg"/>) messages.</summary>
        public static void SetDebuggerDestination(LogDestination dst)
        {
            DbgDestination = dst;
        }

        /// <summary>Get the current debugger-message output destinations.</summary>
        public static LogDestination GetDebuggerDestination()
        {
            return DbgDestination;
        }


        /// <summary>
        /// Set the output destinations for source code (<see cref="Log"/>) messages, replacing
        /// the ones that were on. When the File destination goes off, the log file is closed, so
        /// it can be opened, copied or deleted; the next line logged to the file opens it again
        /// for appending.
        /// </summary>
        /// <param name="dst">
        /// One destination, or several combined with <c>|</c>.
        /// </param>
        public static void SetDestination(LogDestination dst)
        {
            Destination = dst;
            CloseLogFileWhenFileIsOff();
        }

        /// <summary>Get the current source-code log output destinations.</summary>
        public static LogDestination GetDestination()
        {
            return Destination;
        }

        /// <summary>
        /// Turn one or more destinations on, leaving the others as they are.
        /// </summary>
        /// <param name="dst">
        /// The destinations to add.
        /// </param>
        public static void EnableDestination(LogDestination dst)
        {
            Destination |= dst;
        }

        /// <summary>
        /// Turn one or more destinations off, leaving the others as they are.
        /// </summary>
        /// <param name="dst">
        /// The destinations to remove.
        /// </param>
        public static void DisableDestination(LogDestination dst)
        {
            Destination &= ~dst;
            CloseLogFileWhenFileIsOff();
        }

        /// <summary>
        /// Tell whether every destination in <paramref name="dst"/> is on.
        /// </summary>
        /// <param name="dst">
        /// The destinations to test.
        /// </param>
        /// <returns>
        /// True when all of them are on.
        /// </returns>
        public static bool IsDestinationEnabled(LogDestination dst)
        {
            return dst != LogDestination.Disabled && (Destination & dst) == dst;
        }

        /// <summary>
        /// Set the file the File destination writes to.
        /// </summary>
        /// <param name="path">
        /// The file path, or null or empty for file-trace.txt in the Logs folder of the hidden data folder.
        /// </param>
        /// <exception cref="IOException">
        /// Thrown when the file at <paramref name="path"/> cannot be opened; the file in use before
        /// the call stays in use.
        /// </exception>
        public static void SetLogFile(string? path)
        {
            if (!TrySetLogFile(path, out string? error))
                throw new IOException(error);
        }

        /// <summary>
        /// Set the file the File destination writes to, opening it now so a bad path is refused here.
        /// </summary>
        /// <remarks>
        /// A path that cannot be opened (a bad name, a missing drive, no write access) used to be
        /// accepted and only failed on the first log line, on whatever thread logged it, and that
        /// exception ended the application. The file is now opened when it is set, and a failure
        /// leaves the file in use before the call untouched.
        /// </remarks>
        /// <param name="path">
        /// The file path, or null or empty for file-trace.txt in the Logs folder of the hidden data folder.
        /// </param>
        /// <param name="error">
        /// Why the file could not be opened, or null on success.
        /// </param>
        /// <returns>
        /// True when the file is set.
        /// </returns>
        public static bool TrySetLogFile(string? path, out string? error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(path))
            {
                lock (s_fileGate)
                {
                    CloseLogFileLocked();
                    s_logFilName = null;
                    s_fileError = null;
                }
                return true;
            }

            FileStream opened;
            try
            {
                opened = OpenLogFile(path);
            }
            catch (Exception ex) when (IsFileProblem(ex))
            {
                error = "Cannot open log file '" + path + "': " + ex.Message;
                return false;
            }

            lock (s_fileGate)
            {
                CloseLogFileLocked();
                s_logFilName = path;
                s_logFile = opened;
                s_fileError = null;
            }
            return true;
        }

        /// <summary>
        /// Why file logging was last switched off, or null when it has not failed.
        /// </summary>
        /// <returns>
        /// The error text, or null.
        /// </returns>
        public static string? GetLogFileError()
        {
            lock (s_fileGate)
            {
                return s_fileError;
            }
        }

        /// <summary>
        /// Get the file the File destination writes to.
        /// </summary>
        /// <returns>
        /// The full path of the log file.
        /// </returns>
        public static string GetLogFile()
        {
            lock (s_fileGate)
            {
                return s_logFilName ?? DefaultLogFile();
            }
        }

        /// <summary>
        /// Set the receiver for the Nats destination.
        /// </summary>
        /// <param name="sink">
        /// The NATS sender, or null to drop NATS lines.
        /// </param>
        public static void SetNatsSink(ILogLineSink? sink)
        {
            s_natsSink = sink;
        }

        /// <summary>
        /// Get the receiver for the Nats destination.
        /// </summary>
        /// <returns>
        /// The NATS sender, or null when none is set.
        /// </returns>
        public static ILogLineSink? GetNatsSink()
        {
            return s_natsSink;
        }

        /// <summary>
        /// Read a list of destinations, such as <c>console,file,nats</c>.
        /// </summary>
        /// <param name="text">
        /// Names separated by commas, plus signs or spaces: console, trace, window (or event),
        /// file, nats, and off (or none, disabled) for no destination.
        /// </param>
        /// <param name="destinations">
        /// The destinations named.
        /// </param>
        /// <returns>
        /// False when a name is not known; <paramref name="destinations"/> is then Disabled.
        /// </returns>
        public static bool TryParseDestinations(string? text, out LogDestination destinations)
        {
            destinations = LogDestination.Disabled;
            if (string.IsNullOrWhiteSpace(text)) return false;

            string[] parts = text.Split(new[] { ',', '+', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries);
            LogDestination result = LogDestination.Disabled;
            for (int i = 0; i < parts.Length; i++)
            {
                switch (parts[i].Trim().ToLowerInvariant())
                {
                    case "console": result |= LogDestination.Console; break;
                    case "trace": result |= LogDestination.Trace; break;
                    case "window":
                    case "event": result |= LogDestination.Event; break;
                    case "file": result |= LogDestination.File; break;
                    case "nats": result |= LogDestination.Nats; break;
                    case "off":
                    case "none":
                    case "disabled": break;
                    default: return false;
                }
            }

            destinations = result;
            return true;
        }

        /// <summary>
        /// Write a set of destinations in the form <see cref="TryParseDestinations"/> reads.
        /// </summary>
        /// <param name="destinations">
        /// The destinations.
        /// </param>
        /// <returns>
        /// For example <c>console,file</c>, or <c>off</c> for none.
        /// </returns>
        public static string FormatDestinations(LogDestination destinations)
        {
            if (destinations == LogDestination.Disabled) return "off";

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            AppendName(sb, destinations, LogDestination.Console, "console");
            AppendName(sb, destinations, LogDestination.Trace, "trace");
            AppendName(sb, destinations, LogDestination.Event, "window");
            AppendName(sb, destinations, LogDestination.File, "file");
            AppendName(sb, destinations, LogDestination.Nats, "nats");
            return sb.ToString();
        }

        /// <summary>Set the minimum level below which debugger messages are discarded.</summary>
        public static void SetDebuggerLevel(LogLevel lvl)
        {
            DbgLevel = lvl;
        }

        /// <summary>Set the minimum level below which source-code log messages are discarded.</summary>
        public static void SetLogLevel(LogLevel lvl)
        {
            Level = lvl;
        }

        /// <summary>Get the currently configured minimum source-code log level.</summary>
        public static LogLevel GetLogLevel()
        {
            return Level;
        }


        /// <summary>Convenience: set level + destinations in one call.</summary>
        public static void EnableLogger(LogLevel lvl = LogLevel.Warning, LogDestination dst = LogDestination.Trace)
        {
            Level = lvl;
            Destination = dst;
            CloseLogFileWhenFileIsOff();
        }

        /// <summary>Convenience: set debugger level + debugger destinations in one call.</summary>
        public static void EnableDebugLogger(LogLevel lvl = LogLevel.Debug, LogDestination dst = LogDestination.Console)
        {
            DbgLevel = lvl;
            DbgDestination = dst;
        }

        /// <summary>Logs <paramref name="message"/> at <paramref name="level"/> without appending a newline.</summary>
        /// <param name="message">Text to write to the log destination.</param>
        /// <param name="level">Severity level for the message; messages below the global level are discarded.</param>
        public static void LogC(string message, LogLevel level)
        {
            Log(message, level, noLineEnding: true);
        }

        /// <summary>
        /// Write message to every log destination that is on, if level is high enough
        /// </summary>
        /// <param name="message">The text to log.</param>
        /// <param name="log_level">Severity level; messages below the configured minimum are discarded.</param>
        /// <param name="address">Optional memory address that the log entry refers to (used by CPU/opcode tracing).</param>
        /// <param name="noLineEnding">When true, do not append a newline (useful for building a line incrementally).</param>
        public static void Log(string message, LogLevel log_level, uint address = 0x00, bool noLineEnding = false)
        {

            if ((int)log_level < (int)Level) return; // Dont log if not wanted

            LogDestination dst = Destination;
            if (dst == LogDestination.Disabled) return;

            // The event channel carries its own time stamp; every other destination gets it in
            // the text.
            if ((dst & LogDestination.Event) != 0)
            {
                if (OnLogDebugMessage != null)
                {
                    CoreLogMessage msg = new CoreLogMessage(message, log_level, address);
                    msg.noLineEnding = noLineEnding;
                    OnLogDebugMessage(msg);
                }
            }

            if ((dst & ~LogDestination.Event) == 0) return;

            string text = message;
#if _LOG_TIME_
            // IF ADD DATE
            string ms = DateTime.Now.Millisecond.ToString().PadLeft(3, '0');
            string dtString = $"[{DateTime.Now.ToLongTimeString()}.{ms}] ";
            if (!String.IsNullOrEmpty(LogID))
            {
                dtString = $"[ID:{LogID}] " + dtString;
            }

            text = dtString + message;
#endif

            if ((dst & LogDestination.Console) != 0)
            {
                if (noLineEnding)
                    Console.Write(text);
                else
                    Console.WriteLine(text);
            }

            if ((dst & LogDestination.Trace) != 0)
            {
                // View Trace using DebugView - https://docs.microsoft.com/en-us/sysinternals/downloads/debugview
                if (noLineEnding)
                    Trace.Write(text);
                else
                    Trace.WriteLine(text);
            }

            if ((dst & LogDestination.File) != 0)
            {
                FileLog($"{log_level}; {text}");
            }

            if ((dst & LogDestination.Nats) != 0)
            {
                // Same line shape the legacy NATS logger published: "level; message".
                s_natsSink?.WriteLine(log_level, $"{log_level}; {text}");
            }
        }

        /// <summary>
        /// Add a destination's name to a comma-separated list when it is in the set.
        /// </summary>
        private static void AppendName(System.Text.StringBuilder sb, LogDestination set, LogDestination one, string name)
        {
            if ((set & one) == 0) return;
            if (sb.Length > 0) sb.Append(',');
            sb.Append(name);
        }

        // Guards the log file: Log is called from the emulation thread and the UI thread.
        private static readonly object s_fileGate = new object();
        static string? s_logFilName = null;
        static FileStream? s_logFile = null;
        // Why file logging was last switched off, or null.
        static string? s_fileError = null;

        /// <summary>
        /// The log file used when none is set: file-trace.txt in the Logs folder of RetroCore's hidden
        /// data folder (<c>%LOCALAPPDATA%\RetroCore\Logs</c> on Windows, house UI guide section 17).
        /// Until 2026-12-04 it was <c>%LOCALAPPDATA%\trace</c>.
        /// </summary>
        private static string DefaultLogFile()
        {
            string path = RetroCore.Abstractions.Paths.RetroCorePaths.GetLogsRoot();
            return Path.Combine(path, "file-trace.txt");
        }

        /// <summary>
        /// Close the log file when the File destination is off. A file the logger no longer
        /// writes to must not stay held: the user opens, copies or deletes it then.
        /// </summary>
        private static void CloseLogFileWhenFileIsOff()
        {
            if ((Destination & LogDestination.File) != 0) return;
            lock (s_fileGate)
            {
                CloseLogFileLocked();
            }
        }

        /// <summary>
        /// Close the open log file. Called with <see cref="s_fileGate"/> held.
        /// </summary>
        private static void CloseLogFileLocked()
        {
            if (s_logFile != null)
            {
                s_logFile.Dispose();
                s_logFile = null;
            }
        }

        /// <summary>
        /// Open a log file for appending, creating its folder when needed.
        /// </summary>
        private static FileStream OpenLogFile(string name)
        {
            string? folder = Path.GetDirectoryName(name);
            if (!string.IsNullOrEmpty(folder) && !Directory.Exists(folder))
                Directory.CreateDirectory(folder);

            return new FileStream(name, FileMode.Append, FileAccess.Write, FileShare.Read);
        }

        /// <summary>
        /// True for the exceptions opening or writing a file can raise for a bad path or a bad disk.
        /// </summary>
        private static bool IsFileProblem(Exception ex)
        {
            return ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException
                || ex is NotSupportedException || ex is System.Security.SecurityException;
        }

        private static void FileLog(string message)
        {
            string? failure = null;
            lock (s_fileGate)
            {
                try
                {
                    s_logFile ??= OpenLogFile(s_logFilName ?? DefaultLogFile());

                    byte[] bytes = System.Text.Encoding.UTF8.GetBytes(message + "\r\n");
                    s_logFile.Write(bytes);
                    s_logFile.Flush();
                }
                catch (Exception ex) when (IsFileProblem(ex))
                {
                    // The file cannot be written (the disk filled up, the drive went away, the
                    // default folder cannot be made). This runs on whichever thread logged, often
                    // the emulation thread, where an exception ends the application. File logging
                    // is switched off and the reason kept, and the reason is logged below to the
                    // destinations that still work.
                    CloseLogFileLocked();
                    failure = "File logging switched off: cannot write '" + (s_logFilName ?? DefaultLogFile()) + "': " + ex.Message;
                    s_fileError = failure;
                    Destination &= ~LogDestination.File;
                }
            }

            if (failure != null)
            {
                Console.Error.WriteLine(failure);
                Log(failure, LogLevel.Error);
            }
        }

        /// <summary>Write a single character to the debugger output (no newline).</summary>
        public static void DbgC(char c)
        {

            Dbg($"{c}", noLineEnding: true);
        }

        /// <summary>Write a message to the debugger output without appending a newline.</summary>
        public static void DbgC(string message)
        {
            Dbg(message, noLineEnding: true);

        }

        /// <summary>Clear the debugger console (no-op unless the Console destination is on).</summary>
        public static void DbgClearScreen()
        {
            if ((DbgDestination & LogDestination.Console) != 0)
            {
                Console.Clear();
            }
        }
        /// <summary>Writes <paramref name="message"/> through the debugger output channel.</summary>
        /// <remarks>Default destination is the console; remote-debugger / GUI hosts route the message through an event so the host process can display it instead.</remarks>
        /// <param name="message">The text to emit to the debugger UI.</param>
        /// <param name="lvl">Severity level for the message; messages below <see cref="DbgLevel"/> are discarded.</param>
        /// <param name="noLineEnding">When <see langword="true"/>, do not append a newline.</param>
        public static void Dbg(string message = "", LogLevel lvl = LogLevel.Information, bool noLineEnding = false)
        {
            if ((int)lvl < (int)DbgLevel) return; // Dont log if not wanted

            LogDestination dst = DbgDestination;

            if ((dst & LogDestination.Console) != 0)
            {
                if (noLineEnding)
                    Console.Write(message);
                else
                    Console.WriteLine(message);
            }

            if ((dst & LogDestination.Trace) != 0)
            {
                if (noLineEnding)
                    Trace.Write(message);
                else
                    Trace.WriteLine(message);
            }

            if ((dst & LogDestination.Event) != 0)
            {
                if (OnLogDebugger != null)
                {
                    CoreLogMessage msg = new CoreLogMessage(message, lvl)
                    {
                        noLineEnding = noLineEnding
                    };
                    OnLogDebugger(msg);
                }
            }

            // If the log has the File destination on, also send console text to File
            if ((Destination & LogDestination.File) != 0)
            {
                FileLog($"Console; {message}");
            }

            // If the log has the NATS destination on, also send console text to NATS
            if ((Destination & LogDestination.Nats) != 0)
            {
                s_natsSink?.WriteLine(lvl, $"Console; {message}");
            }
        }


        /// <summary>True when <paramref name="level"/> would produce output given the current destinations + level filter.</summary>
        public static bool IsLogEnabled(LogLevel level)
        {
            if (Destination == LogDestination.Disabled) return false;
            if ((int)level < (int)Level) return false;
            return true;
        }

        /// <summary>Complete debug-message envelope passed to the host through the log event channel.</summary>
        /// <remarks>Used when log output is routed through an event handler (e.g. remote debugger or GUI host) instead of <c>Debug.Trace</c> / <see cref="Dbg"/>.</remarks>
        public class CoreLogMessage
        {

            /// <summary>
            /// The message to be logged
            /// </summary>
            public string LogMessage { get; set; }

            /// <summary>
            /// What level is the message at
            /// </summary>
            public LogLevel LogLevel { get; set; }


            /// <summary>
            /// Memory address, used by code logging to show memory address
            /// </summary>
            public uint Address { get; set; }

            /// <summary>
            /// DateTime when the message is generated
            /// </summary>
            public DateTime LogTimeStamp { get; set; }

            /// <summary>
            /// Set to true if the message has been handled, and such no other handlers should be needed
            /// </summary>
            public bool Handled { get; set; }

            /// <summary>
            /// Set to true if this is a WRITE not a WRITELINE (aka, dont write a new CRLF, wait for the next message)
            /// </summary>
            public bool noLineEnding { get; internal set; }

            /// <summary>Construct a log-message payload.</summary>
            /// <param name="message">The message text.</param>
            /// <param name="level">Severity at which the message was emitted.</param>
            /// <param name="address">Optional memory address context (0 if not applicable).</param>
            public CoreLogMessage(string message, LogLevel level = LogLevel.Debug, uint address = 0x00)
            {
                LogMessage = message;
                LogLevel = level;
                Address = address;
                LogTimeStamp = DateTime.Now;
            }

            /// <summary>Format the message for display including level, optional address, and timestamp.</summary>
            public override string ToString()
            {
                if (Address != 0x00)
                {
                    return $"{LogMessage}  - {LogLevel}  @{Numeric.Num2Str(Address)}   #{LogTimeStamp.ToLongTimeString()}";
                }
                else
                {
                    return $"{LogMessage}  - {LogLevel}  #{LogTimeStamp.ToLongTimeString()}";
                }
            }
        }

    }
}
