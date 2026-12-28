//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;
using RetroCore.Commands.Abstractions;
using RetroCore.CPU.ND100;

namespace RetroCore.Machines.ND100
{
    /// <content>
    /// The old <c>CHARSET</c> word: the national letters of the local console.
    /// </content>
    public sealed partial class ND100CommandModule
    {
        /// <summary>
        /// Shows or selects the national 7-bit ISO 646 character set of the ND-100's local console
        /// (NS 4551 Norwegian, SEN 850200 Swedish, DIN 66003 German).
        /// </summary>
        /// <param name="variant">The variant to select; left out, the current one is shown.</param>
        /// <param name="ctx">Context.</param>
        /// <remarks>
        /// As the old command: this only affects the native local console (screen + physical
        /// keyboard). The telnet/TCP terminal path is never touched — those bytes stay raw 7-bit.
        /// </remarks>
        [Command("nd100.console.charset", Description = "Show or select the national letters of the ND-100's local console: nd100.console.charset [off|no|se|de] (full names are taken too). Terminals on TCP lines are not touched.")]
        public void Charset(
            [Arg(Name = "variant", Description = "off (none, ascii), no (norwegian, norsk, dk, danish), se (swedish, fi, finnish) or de (german). Omit to show the current one.", Required = false)] string variant,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            // No argument → report current variant + mapping table.
            if (string.IsNullOrWhiteSpace(variant))
            {
                ShowCharset(machine, ctx);
                return;
            }

            string arg = variant.Trim();
            if (!Nd100NationalCharset.TryParse(arg, out Nd100Charset chosen))
            {
                ctx.Output.WriteError("nd100.console.charset: unknown character set '" + arg + "'");
                ctx.Output.WriteError("Valid: off (none/ascii), no (norwegian/norsk/dk/danish),");
                ctx.Output.WriteError("       se (swedish/fi/finnish), de (german)");
                return;
            }

            machine.ConsoleCharset = chosen;
            ctx.Output.WriteLine("Local console character set = " + Nd100NationalCharset.Name(chosen));
            ShowCharset(machine, ctx);
        }

        // Print the active variant and, when one is selected, its full
        // ASCII-glyph → national-letter mapping table.
        private static void ShowCharset(ND100Machine machine, ICommandContext ctx)
        {
            Nd100Charset v = machine.ConsoleCharset;
            ctx.Output.WriteLine("ND-100 local console character set: " + Nd100NationalCharset.Name(v));
            ctx.Output.WriteLine("  (local screen + keyboard only — telnet/TCP stays raw 7-bit)");

            if (v == Nd100Charset.Off)
            {
                ctx.Output.WriteLine("  ASCII passthrough — '[ \\ ] ^ { | } ~ @' stay literal.");
                return;
            }

            ctx.Output.WriteLine("   7-bit  glyph  letter");
            // Walk the 7-bit range and show every position this variant remaps.
            for (int b = 0; b < 0x80; b++)
            {
                char display = Nd100NationalCharset.SevenBitToDisplay((char)b, v);
                if (display != (char)b)
                {
                    ctx.Output.WriteLine("    0x" + b.ToString("X2", CultureInfo.InvariantCulture) + "    " + (char)b + "      " + display);
                }
            }
        }
    }
}
