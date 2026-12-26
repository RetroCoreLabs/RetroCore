//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Commands.Registry;

namespace RetroCore.Commands.Dispatch
{
    /// <summary>
    /// Single cross-cutting wrapper around every compiled command invocation.
    /// Enforces: module activation, machine-thread marshalling, exception
    /// containment. Replaces the middleware pipeline that
    /// <c>System.CommandLine</c> removed in 2.0 — extending cross-cutting
    /// behaviour means editing this one file.
    /// </summary>
    public static class GuardedHandler
    {
        /// <summary>
        /// Invoke <paramref name="command"/> with the pre-bound argument
        /// array, enforcing activation and machine-thread affinity.
        /// </summary>
        /// <param name="command">The compiled command.</param>
        /// <param name="args">Pre-bound argument array.</param>
        /// <param name="ctx">Invocation context.</param>
        public static ICommandResult Invoke(CompiledCommand command, object?[] args, ICommandContext ctx)
        {
            if (command == null) throw new ArgumentNullException(nameof(command));
            if (args == null) throw new ArgumentNullException(nameof(args));
            if (ctx == null) throw new ArgumentNullException(nameof(ctx));

            if (!command.Module.Active)
            {
                string reason = command.Module.InactiveReason(ctx) ?? "Module inactive";
                return CommandResult.Inactive(command.Descriptor.Path, reason);
            }

            if (command.Descriptor.RequiresMachineThread && !ctx.IsOnMachineThread)
            {
                ICommandResult[] slot = new ICommandResult[1];
                ctx.InvokeOnMachineThread(() => slot[0] = RunHandler(command, args));
                return slot[0];
            }

            return RunHandler(command, args);
        }

        private static ICommandResult RunHandler(CompiledCommand command, object?[] args)
        {
            try
            {
                object? ret = command.Invoker(command.Module.Instance, args);
                if (command.ReturnsCommandResult && ret is ICommandResult r) return r;
                if (command.ReturnsVoid) return CommandResult.Ok();
                return CommandResult.Ok(ret);
            }
            catch (Exception ex)
            {
                return CommandResult.FromException(ex);
            }
        }
    }
}
