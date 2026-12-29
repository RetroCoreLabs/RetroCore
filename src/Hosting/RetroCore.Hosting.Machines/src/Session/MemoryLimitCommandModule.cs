//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using RetroCore.Commands.Abstractions;
using RetroCore.Common.Memory;

namespace RetroCore.Hosting.Machines.Session
{
    /// <summary>
    /// The <c>memory.limit</c> command: shows or sets how much memory RetroCore may use before the
    /// running machine is paused (<see cref="MemoryLimitGuard"/>).
    /// </summary>
    [CommandModule(Name = ModuleName, Category = CommandCategories.Program, Description = "Memory limit: the running machine is paused when RetroCore uses this much memory.")]
    public sealed class MemoryLimitCommandModule
    {
        private readonly MemoryLimitMonitor _monitor;

        /// <summary>
        /// The module's name; the bootstrap skips it in the reflection scan because it registers
        /// it itself, with the guard's check.
        /// </summary>
        public const string ModuleName = "memory.limit";

        /// <summary>
        /// Initializes a new instance of the <see cref="MemoryLimitCommandModule"/> class.
        /// </summary>
        /// <param name="monitor">The shared memory check.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="monitor"/> is null.</exception>
        public MemoryLimitCommandModule(MemoryLimitMonitor monitor)
        {
            _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        }

        /// <summary>
        /// Shows or sets the memory limit of this run.
        /// </summary>
        /// <param name="megabytes">The limit in megabytes, or empty to show it.</param>
        /// <param name="ctx">Context.</param>
        [Command("memory.limit", Description = "Show or set the memory limit in megabytes: 'memory.limit 8192' sets 8 GB for this run (default 4096). At 75 % there is a warning; at the limit the running machine is paused, nothing is lost and 'machine.run' carries on. Put the line in the machine's startup script to keep it.")]
        public void Limit(
            [Arg(Name = "megabytes", Description = "The limit in megabytes, such as 8192. Empty shows the limit and what is in use.", Required = false)] string? megabytes,
            ICommandContext ctx)
        {
            if (!string.IsNullOrWhiteSpace(megabytes))
            {
                if (!MemoryLimitMonitor.TryParseLimit(megabytes.Trim(), out int wanted))
                {
                    ctx.Output.WriteError("memory.limit: '" + megabytes + "' is not a whole number of megabytes from 1 to " + MemoryLimitMonitor.MaxLimitMegabytes + ".");
                    return;
                }
                _monitor.LimitMegabytes = wanted;
            }
            ctx.Output.WriteLine("memory.limit: " + _monitor.LimitMegabytes + " MB, " + MemoryLimitMonitor.Describe(_monitor.UsedBytes) + " in use.");
        }
    }
}
