//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using RetroCore.Commands.Abstractions;
using RetroCore.Common;

namespace RetroCore.Commands.BuiltIn.Modules
{
    /// <summary>
    /// The <c>licences</c> command: the licences and copyright notices of the work of others in this program.
    /// </summary>
    [CommandModule(Name = "licences", Category = CommandCategories.Program, Description = "The licences of the work of others in this program.")]
    public sealed class LicenceCommandModule
    {
        /// <summary>
        /// Lists the parts of the program that carry notices, or shows the notices of one.
        /// </summary>
        /// <param name="part">The part, or the first one with this text in its name.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("licences",
            Aliases = new[] { "licenses" },
            Description = "Show the licences and copyright notices of the work of others in this program.",
            DetailedHelp =
                "licences          the parts of the program that hold work of others\n" +
                "licences scsi     the notices of the first part with 'scsi' in its name")]
        public void Licences(
            [Arg(Name = "part", Description = "The part of the program, or some of its name.", Required = false)] string? part,
            ICommandContext ctx)
        {
            ThirdPartyNotice[] notices = ThirdPartyNotices.FindAll();
            string wanted = part == null ? string.Empty : part.Trim();
            if (wanted.Length == 0)
            {
                ctx.Output.WriteLine("RetroCore is under the MIT licence. These parts hold work of others, with licences of their own:");
                for (int i = 0; i < notices.Length; i++) ctx.Output.WriteLine("  " + notices[i].Title);
                ctx.Output.WriteLine("'licences <part>' shows the text.");
                return;
            }

            ThirdPartyNotice? found = Find(notices, wanted);
            if (found == null)
            {
                ctx.Output.WriteError("No part with '" + wanted + "' in its name holds work of others. 'licences' lists them.");
                return;
            }

            ctx.Output.WriteLine(found.Text.Replace("\r\n", "\n"));
        }

        // The whole name goes before a part of a name: "RetroCore" is in every one of them.
        private static ThirdPartyNotice? Find(ThirdPartyNotice[] notices, string wanted)
        {
            for (int i = 0; i < notices.Length; i++)
            {
                if (string.Equals(notices[i].Title, wanted, StringComparison.OrdinalIgnoreCase)) return notices[i];
            }

            for (int i = 0; i < notices.Length; i++)
            {
                if (notices[i].Title.Contains(wanted, StringComparison.OrdinalIgnoreCase)) return notices[i];
            }

            return null;
        }
    }
}
