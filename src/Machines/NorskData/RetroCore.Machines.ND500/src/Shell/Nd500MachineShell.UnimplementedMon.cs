//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500.Sintran;

namespace RetroCore.Machines.ND500.Shell
{
    /// <summary>
    /// MON-UNIMPLEMENTED - decide what happens when a program calls a monitor call we have not
    /// implemented yet, and show which ones it has called.
    /// </summary>
    /// <remarks>
    /// <para>
    /// SINTRAN defines 235 monitor calls and this emulator implements a large part but not all of
    /// them. When a program reaches one of the gaps there are only two sensible things to do:
    /// </para>
    /// <list type="bullet">
    /// <item><description>
    /// CONTINUE (the default) - log the call in full detail and hand the program an error, so it
    /// gets the chance to cope. Most SINTRAN programs check the K flag and carry on.
    /// </description></item>
    /// <item><description>
    /// HALT - stop the machine on the spot. This is what you want while hunting for the next thing
    /// to implement: the run stops exactly where the gap is, with the registers intact.
    /// </description></item>
    /// </list>
    /// <para>
    /// The setting is on <see cref="SintranEmulation.UnimplBehavior"/>, which is static, so it
    /// applies to every ND-500 in the process. That is deliberate - it is a debugging switch, not
    /// per-machine configuration.
    /// </para>
    /// </remarks>
    public partial class Nd500MachineShell
    {
        /// <summary>Printed when the argument is not one we know.</summary>
        public const string MsgUnimplUsage =
            "MON-UNIMPLEMENTED <CONTINUE|HALT|BREAK|REPORT|RESET> - what to do on an unimplemented MON call";

        /// <summary>
        /// MON-UNIMPLEMENTED [CONTINUE|HALT|BREAK|REPORT|RESET].
        /// </summary>
        /// <param name="args">Tokenised command line. With no argument, shows the current setting.</param>
        private void CmdMonUnimplemented(string[] args)
        {
            if (args.Length < 2)
            {
                WriteLine($"MON-UNIMPLEMENTED: {SintranEmulation.UnimplBehavior}");
                WriteLine(MsgUnimplUsage);
                return;
            }

            string what = args[1].ToUpperInvariant();

            switch (what)
            {
                case "CONTINUE":
                case "CONT":
                case "ON":
                    // "ON" reads as "keep going", which is what this does.
                    SintranEmulation.UnimplBehavior = MonUnimplBehavior.Continue;
                    WriteLine("MON-UNIMPLEMENTED: CONTINUE - the call is logged, the program gets error 201B and carries on.");
                    return;

                case "HALT":
                case "ABORT":
                case "STOP":
                    SintranEmulation.UnimplBehavior = MonUnimplBehavior.Halt;
                    WriteLine("MON-UNIMPLEMENTED: HALT - the machine stops at the first unimplemented MON call.");
                    return;

                case "BREAK":
                    SintranEmulation.UnimplBehavior = MonUnimplBehavior.Break;
                    WriteLine("MON-UNIMPLEMENTED: BREAK - logged as a break request, then carries on like CONTINUE.");
                    return;

                case "REPORT":
                    // Multi-line report - write it a line at a time so it obeys the shell's own
                    // line ending rather than leaking raw \n at a telnet client.
                    WriteReportLines(SintranEmulation.GetUnimplementedMonReport());
                    return;

                case "RESET":
                    SintranEmulation.ResetUnimplementedMonReport();
                    WriteLine("MON-UNIMPLEMENTED: hit counts cleared.");
                    return;

                default:
                    WriteLine(MsgUnimplUsage);
                    return;
            }
        }

        /// <summary>
        /// Write a multi-line block one line at a time through the shell's own WriteLine.
        /// </summary>
        /// <param name="text">Block of text with '\n' separators; trailing blank lines are dropped.</param>
        private void WriteReportLines(string text)
        {
            if (string.IsNullOrEmpty(text)) return;

            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].TrimEnd('\r');
                // The report ends with a newline, so the last slice is empty - do not print it.
                if (i == lines.Length - 1 && line.Length == 0) break;
                WriteLine(line);
            }
        }
    }
}
