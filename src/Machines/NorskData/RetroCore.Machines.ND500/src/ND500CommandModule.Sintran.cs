//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION
using System;
using System.Globalization;
using System.Text;
using RetroCore.Commands.Abstractions;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Sintran;
using RetroCore.CPU.ND500.Sintran.FileSystem;

namespace RetroCore.Machines.ND500
{
    /// <content>
    /// The emulated SINTRAN of the stand-alone ND-500, which answers the monitor calls of a
    /// program itself: <c>nd500.mon.*</c>, <c>nd500.file.*</c> and <c>nd500.user.*</c>.
    /// </content>
    public sealed partial class ND500CommandModule
    {
        // Behind an ND-100 the real SINTRAN answers the monitor calls, and these tables are not used.
        private static SintranEmulation? EmulatedSintran(ICommandContext ctx)
        {
            if (ctx.Host is INd500ProcessorHost { ProcessorsBelongToGuestSystem: true })
            {
                ctx.Output.WriteError("SINTRAN on the ND-100 answers this processor's monitor calls. This command is for the stand-alone ND-500 machine.");
                return null;
            }

            SintranEmulation? sintran = Processor(ctx, null)?.SintranEmulation;
            if (sintran == null) ctx.Output.WriteError("The emulated SINTRAN is not there");
            return sintran;
        }

        /// <summary>Shows or sets how much is logged about monitor calls.</summary>
        /// <param name="level">Level.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd500.mon.log", Description = "Show or set how much the stand-alone ND-500 logs about monitor calls: off, error, warn, info, debug or trace.", RequiresMachineThread = true)]
        public void MonLog(
            [Arg(Name = "level", Description = "off, error, warn, info, debug or trace. Shows the level when not given.", Required = false)] string? level,
            ICommandContext ctx)
        {
            if (EmulatedSintran(ctx) == null) return;
            if (!string.IsNullOrWhiteSpace(level))
            {
                if (!Enum.TryParse(level, ignoreCase: true, out MonLogLevel wanted) || !Enum.IsDefined(wanted) || char.IsAsciiDigit(level[0]))
                {
                    ctx.Output.WriteError("The level is off, error, warn, info, debug or trace, not '" + level + "'");
                    return;
                }

                SintranEmulation.LogLevel = wanted;
            }

            ctx.Output.WriteLine("Monitor call log: " + SintranEmulation.LogLevel.ToString().ToLowerInvariant());
        }

        /// <summary>Tells how many monitor calls work.</summary>
        /// <param name="ctx">Context.</param>
        [Command("nd500.mon.status", Description = "How many monitor calls the stand-alone ND-500's emulated SINTRAN has, and what happens at one it does not have.", RequiresMachineThread = true)]
        public void MonStatus(ICommandContext ctx)
        {
            SintranEmulation? sintran = EmulatedSintran(ctx);
            if (sintran == null) return;
            WriteText(ctx, sintran.GetStatusSummary());
            ctx.Output.WriteLine("Log: " + SintranEmulation.LogLevel.ToString().ToLowerInvariant());
            ctx.Output.WriteLine("At a call that is not there: " + BehaviorText(SintranEmulation.UnimplBehavior));
            ctx.Output.WriteLine("At a call that is not finished: " + BehaviorText(SintranEmulation.InProgressBehavior));
        }

        /// <summary>Lists monitor calls.</summary>
        /// <param name="which">Which ones.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd500.mon.list", Description = "The monitor calls of the stand-alone ND-500's emulated SINTRAN: validated, inprogress, notimpl or all.", RequiresMachineThread = true)]
        public void MonList(
            [Arg(Name = "which", Description = "validated, inprogress, notimpl or all. All when not given.", Required = false)] string? which,
            ICommandContext ctx)
        {
            SintranEmulation? sintran = EmulatedSintran(ctx);
            if (sintran == null) return;
            string wanted = string.IsNullOrWhiteSpace(which) ? "all" : which.ToLowerInvariant();
            if (wanted is not ("validated" or "inprogress" or "notimpl" or "all"))
            {
                ctx.Output.WriteError("Choose validated, inprogress, notimpl or all, not '" + which + "'");
                return;
            }

            if (wanted is "validated" or "all") WriteText(ctx, sintran.GetListByStatus(MonImplStatus.Validated));
            if (wanted is "inprogress" or "all") WriteText(ctx, sintran.GetListByStatus(MonImplStatus.InProgress));
            if (wanted is "notimpl" or "all") WriteText(ctx, sintran.GetListByStatus(MonImplStatus.NotImplemented));
        }

        /// <summary>Tells about one monitor call.</summary>
        /// <param name="call">Number or name.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd500.mon.info", Description = "One monitor call: its name, what it does and its parameters. nd500.mon.info 143B, nd500.mon.info 99, or by name.", RequiresMachineThread = true)]
        public void MonInfo(
            [Arg(Name = "call", Description = "The number, octal with B behind it as ND writes them or else decimal, or the name.")] string call,
            ICommandContext ctx)
        {
            SintranEmulation? sintran = EmulatedSintran(ctx);
            if (sintran == null) return;
            MonitorFunction? found = null;
            if (TryMonNumber(call, out int number)) found = sintran.GetMonitorFunction(number);
            found ??= sintran.GetMonitorFunctionByName(call);
            if (found == null)
            {
                ctx.Output.WriteError("There is no monitor call " + call);
                return;
            }

            WriteText(ctx, found.GetInfoString());
        }

        private static bool TryMonNumber(string text, out int number)
        {
            number = 0;
            if (!text.EndsWith("B", StringComparison.OrdinalIgnoreCase))
            {
                return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out number);
            }

            // No monitor call has more than three octal digits (MON 777B is the last).
            if (text.Length < 2 || text.Length > 5) return false;
            for (int i = 0; i < text.Length - 1; i++)
            {
                if (text[i] < '0' || text[i] > '7') return false;
                number = number * 8 + (text[i] - '0');
            }

            return true;
        }

        /// <summary>Chooses what happens at a monitor call that is not there.</summary>
        /// <param name="what">halt, break or continue.</param>
        /// <param name="inProgress">For calls that are not finished.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd500.mon.break", Description = "Show or choose what the stand-alone ND-500 does at a monitor call its emulated SINTRAN does not have: halt, break (stop for the debugger) or continue. --in-progress: for calls that are not finished.", RequiresMachineThread = true)]
        public void MonBreak(
            [Arg(Name = "what", Description = "halt, break or continue. Shows the choice when not given.", Required = false)] string? what,
            [Opt(Name = "in-progress", Description = "For calls that are there but not finished.")] bool inProgress,
            ICommandContext ctx)
        {
            if (EmulatedSintran(ctx) == null) return;
            if (!string.IsNullOrWhiteSpace(what))
            {
                MonUnimplBehavior wanted;
                switch (what.ToLowerInvariant())
                {
                    case "halt": wanted = MonUnimplBehavior.Halt; break;
                    case "break": wanted = MonUnimplBehavior.Break; break;
                    case "continue": wanted = MonUnimplBehavior.Continue; break;
                    default:
                        ctx.Output.WriteError("Choose halt, break or continue, not '" + what + "'");
                        return;
                }

                if (inProgress) SintranEmulation.InProgressBehavior = wanted;
                else SintranEmulation.UnimplBehavior = wanted;
            }

            ctx.Output.WriteLine(inProgress
                ? "At a call that is not finished: " + BehaviorText(SintranEmulation.InProgressBehavior)
                : "At a call that is not there: " + BehaviorText(SintranEmulation.UnimplBehavior));
        }

        private static string BehaviorText(MonUnimplBehavior behavior) => behavior.ToString().ToLowerInvariant();

        /// <summary>Lists the open files.</summary>
        /// <param name="ctx">Context.</param>
        [Command("nd500.file.list", Description = "The files a program on the stand-alone ND-500 has open: number, access, position, size and the file on this computer.", RequiresMachineThread = true)]
        public void FileList(ICommandContext ctx)
        {
            SintranEmulation? sintran = EmulatedSintran(ctx);
            if (sintran == null) return;
            int open = 0;
            for (int number = DeviceClassification.FileNumberMin; number <= DeviceClassification.FileNumberMax; number++)
            {
                OpenFileEntry? entry = sintran.OpenFileTable.Get(number);
                if (entry == null || !entry.InUse) continue;
                open++;
                ctx.Output.WriteLine("  " + FileNumber(number) + "  " + AccessText(entry.AccessMode) + ", at byte " + Count(entry.CurrentPosition) + " of " + Count(entry.ObjectEntry?.BytesInFile ?? 0)
                    + (entry.IsScratch ? ", scratch" : string.Empty) + ", " + (entry.HostPath ?? "no file"));
            }

            ctx.Output.WriteLine(open == 0 ? "No files are open" : Count(open) + (open == 1 ? " file open" : " files open"));
        }

        // File numbers are written in octal with a B in every ND manual: 100B is the first.
        private static string FileNumber(int number) => Convert.ToString(number, 8) + "B";

        /// <summary>Shows one open file.</summary>
        /// <param name="number">File number.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd500.file.show", Description = "One open file of the stand-alone ND-500: its name, size, access, open counts and dates. nd500.file.show 100B", RequiresMachineThread = true)]
        public void FileShow(
            [Arg(Name = "number", Description = "File number, 100B to 177B, or 64 to 127 decimal.")] string number,
            ICommandContext ctx)
        {
            SintranEmulation? sintran = EmulatedSintran(ctx);
            if (sintran == null) return;
            if (!TryMonNumber(number, out int file) || !DeviceClassification.IsValidFileNumber(file))
            {
                ctx.Output.WriteError("A file number is 100B to 177B, or 64 to 127 decimal, not '" + number + "'");
                return;
            }

            OpenFileEntry? entry = sintran.OpenFileTable.Get(file);
            if (entry == null || !entry.InUse)
            {
                ctx.Output.WriteError("File " + FileNumber(file) + " is not open");
                return;
            }

            ctx.Output.WriteLine("File " + FileNumber(file) + ": " + (entry.HostPath ?? "no file"));
            ctx.Output.WriteLine("  Access:   " + AccessText(entry.AccessMode) + (entry.IsScratch ? ", scratch: deleted when it is closed" : string.Empty));
            ctx.Output.WriteLine("  Position: byte " + Count(entry.CurrentPosition));
            ObjectEntry? about = entry.ObjectEntry;
            if (about == null) return;
            ctx.Output.WriteLine("  Name:     " + NameText(about.ObjectName, 16) + ":" + NameText(about.Type, 4));
            ctx.Output.WriteLine("  Size:     " + Count(about.BytesInFile) + " bytes, " + Count(about.PagesInFile) + " pages");
            ctx.Output.WriteLine("  Opened:   " + Count(about.TotalOpenCount) + " times, now by " + Count(about.CurrentOpenCount));
            ctx.Output.WriteLine("  Header:   " + Word((ushort)about.Header) + HeaderText(about.Header));
            ctx.Output.WriteLine("  Access bits " + Word(about.AccessBits) + ", file type " + Word((ushort)about.FileType) + ", device " + Count(about.DeviceNumber) + ", object " + Count(about.ObjectIndex));
            ctx.Output.WriteLine("  Created:  " + DateText(about.DateCreated));
            ctx.Output.WriteLine("  Read:     " + DateText(about.DateRead));
            ctx.Output.WriteLine("  Written:  " + DateText(about.DateWritten));
        }

        private static string HeaderText(ObjectEntryHeader header)
        {
            StringBuilder text = new StringBuilder();
            if ((header & ObjectEntryHeader.Used) != 0) text.Append(", used");
            if ((header & ObjectEntryHeader.WriteOpen) != 0) text.Append(", open for writing");
            if ((header & ObjectEntryHeader.Reserved) != 0) text.Append(", reserved");
            if ((header & ObjectEntryHeader.Modified) != 0) text.Append(", modified");
            return text.ToString();
        }

        private static string AccessText(FileAccessMode mode) => mode switch
        {
            FileAccessMode.SequentialRead => "sequential read",
            FileAccessMode.SequentialWrite => "sequential write",
            FileAccessMode.RandomRead => "random read",
            FileAccessMode.RandomReadWrite => "random read and write",
            FileAccessMode.SequentialReadWrite => "sequential read and write",
            FileAccessMode.SequentialWriteAppend => "sequential append",
            FileAccessMode.RandomReadWriteCommon => "random read and write, common",
            FileAccessMode.RandomReadCommon => "random read, common",
            FileAccessMode.RandomReadWriteContiguous => "random read and write, contiguous",
            FileAccessMode.RandomReadWriteAppend => "random read and write, append",
            _ => "access mode " + ((int)mode).ToString(CultureInfo.InvariantCulture),
        };

        // A name shorter than its field ends with an apostrophe.
        private static string NameText(string? name, int longest)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;
            int end = name.IndexOf('\'');
            if (end < 0) end = name.Length;
            return name.Substring(0, Math.Min(end, longest)).TrimEnd('\0');
        }

        // SINTRAN's date word: 6 bits year from 1950, 4 month, 5 day, 5 hour, 6 minute, 6 second.
        private static string DateText(uint date)
        {
            if (date == 0) return "not set";
            uint month = (date >> 22) & 0x0F;
            uint day = (date >> 17) & 0x1F;
            uint hour = (date >> 12) & 0x1F;
            uint minute = (date >> 6) & 0x3F;
            uint second = date & 0x3F;
            if (month < 1 || month > 12 || day < 1 || hour > 23 || minute > 59 || second > 59) return Address(date) + ", which is not a date";
            return string.Create(CultureInfo.InvariantCulture, $"{((date >> 26) & 0x3F) + 1950:D4}-{month:D2}-{day:D2} {hour:D2}:{minute:D2}:{second:D2}");
        }

        /// <summary>Shows the current user.</summary>
        /// <param name="ctx">Context.</param>
        [Command("nd500.user.show", Description = "The SINTRAN user whose files a program on the stand-alone ND-500 opens when the file name does not say (USER), and the folder they lie in.", RequiresMachineThread = true)]
        public void UserShow(ICommandContext ctx)
        {
            SintranEmulation? sintran = EmulatedSintran(ctx);
            if (sintran == null) return;
            ctx.Output.WriteLine("User " + sintran.CurrentUser + ", files in " + System.IO.Path.Combine(sintran.FileBaseDirectory ?? ".", sintran.CurrentUser));
        }

        /// <summary>Chooses the current user.</summary>
        /// <param name="name">User name.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd500.user.set", Description = "Choose the SINTRAN user of the stand-alone ND-500: nd500.user.set SYSTEM", RequiresMachineThread = true)]
        public void UserSet(
            [Arg(Name = "name", Description = "User name.")] string name,
            ICommandContext ctx)
        {
            SintranEmulation? sintran = EmulatedSintran(ctx);
            if (sintran == null) return;
            string wanted = name.Trim().ToUpperInvariant();
            if (wanted.Length == 0)
            {
                ctx.Output.WriteError("Give a user name");
                return;
            }

            sintran.CurrentUser = wanted;
            UserShow(ctx);
        }

        /// <summary>Starts a SINTRAN command line.</summary>
        /// <param name="port">TCP port.</param>
        /// <param name="root">Folder.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd500.shell.serve", Description = "Start a SINTRAN command line on the stand-alone ND-500, to list files and run programs by name. It is on the machine's console, or with --port on that TCP port for a telnet client. EXIT ends it.", RequiresMachineThread = true)]
        public void ShellServe(
            [Opt(Name = "port", Description = "TCP port, 1 to 65535 decimal. The machine's console when not given.")] string? port,
            [Opt(Name = "root", Description = "Folder with one folder for each SINTRAN user, where programs and files are looked up.")] string? root,
            ICommandContext ctx)
        {
            if (EmulatedSintran(ctx) == null || ctx.Host is not ND500Machine machine) return;
            int number = 0;
            if (!string.IsNullOrWhiteSpace(port)
                && (!int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out number) || number < 1 || number > 65535))
            {
                ctx.Output.WriteError("--port is a number from 1 to 65535, not '" + port + "'");
                return;
            }

            if (!string.IsNullOrWhiteSpace(root))
            {
                if (!System.IO.Directory.Exists(root))
                {
                    ctx.Output.WriteError("Folder not found: " + root);
                    return;
                }

                machine.SintranRoot = root;
            }

            if (!machine.StartShellSession(number, out string reason))
            {
                ctx.Output.WriteError(reason);
                return;
            }

            ctx.Output.WriteLine(number == 0
                ? "SINTRAN command line on the machine's console. EXIT ends it."
                : "SINTRAN command line on port " + Count(number) + ": telnet localhost " + Count(number) + ". EXIT ends it.");
        }

        // Text of several lines, without the empty line at its end.
        private static void WriteText(ICommandContext ctx, string text)
        {
            string[] lines = text.Split('\n');
            int count = lines.Length;
            while (count > 0 && string.IsNullOrWhiteSpace(lines[count - 1])) count--;
            for (int i = 0; i < count; i++) ctx.Output.WriteLine(lines[i].TrimEnd('\r'));
        }
    }
}
#endif
