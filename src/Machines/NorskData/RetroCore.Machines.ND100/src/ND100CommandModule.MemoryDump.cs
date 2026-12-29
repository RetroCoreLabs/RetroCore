//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.CPU.ND100;

namespace RetroCore.Machines.ND100
{
    /// <content>
    /// The old ND-100 debugger's <c>Opcodes</c>. (Its memory dumps <c>M</c>, <c>M!</c> and
    /// <c>MP</c> are <c>mem.dump</c> now, a command for every machine.)
    /// </content>
    public sealed partial class ND100CommandModule
    {
        /// <summary>
        /// Dump all CPU opcodes
        /// </summary>
        /// <param name="ctx">Context.</param>
        [Command("cpu.opcodes", Category = CommandCategories.Debugger, Description = "List every instruction code the ND-100 CPU knows.", RequiresMachineThread = true)]
        public void DumpOpcodes(ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            List<string> result = ((CpuND100)machine.cpu).DumpOpCodes();
            if (result == null)
            {
                ctx.Output.WriteLine("No data");
                return;
            }

            for (int i = 0; i < result.Count; i++)
            {
                ctx.Output.WriteLine(result[i]);
            }
        }
    }
}
