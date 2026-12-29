//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Commands.Registry;

namespace RetroCore.Commands.BuiltIn.Modules
{
    /// <summary>
    /// CLI-framework introspection — lists the modules and commands the
    /// dispatcher currently has registered. Renamed from the legacy
    /// <c>"debug"</c> module name to <c>"diag"</c> so the name <c>debug</c>
    /// can be used by the DAP-routed debugger module (target-program
    /// debugging is a different thing from CLI-registry introspection —
    /// the two modules had a misleading name collision). The original
    /// paths <c>debug.modules</c> / <c>debug.commands</c> remain callable
    /// as aliases for backward compatibility.
    /// </summary>
    [CommandModule(Name = "diag", Category = CommandCategories.Program, Description = "CLI framework introspection — list registered modules and active commands.")]
    public sealed class DiagnosticsCommandModule
    {
        private readonly CommandRegistry _registry;

        /// <summary>Construct the module.</summary>
        /// <param name="registry">Live registry to inspect.</param>
        public DiagnosticsCommandModule(CommandRegistry registry)
        {
            _registry = registry ?? throw new System.ArgumentNullException(nameof(registry));
        }

        /// <summary>Parameterless constructor for reflection discovery in tests.</summary>
        public DiagnosticsCommandModule() { _registry = new CommandRegistry(); }

        /// <summary>List every registered module with its activation state.</summary>
        [Command("diag.modules", Description = "List every registered module with activation state.", Aliases = new[] { "debug.modules" })]
        public void Modules(ICommandContext ctx)
        {
            TableModel table = new TableModel("Name", "Active", "Commands", "Description");
            System.Collections.Generic.IReadOnlyList<ModuleEntry> all = _registry.AllModules;
            for (int i = 0; i < all.Count; i++)
            {
                ModuleEntry m = all[i];
                table.AddRow(
                    m.Name,
                    m.Active ? "yes" : "no",
                    m.Commands.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    m.Description);
            }
            ctx.Output.WriteTable(table);
        }

        /// <summary>List every currently-active command.</summary>
        [Command("diag.commands", Description = "List every active command path.", Aliases = new[] { "debug.commands" })]
        public void Commands(ICommandContext ctx)
        {
            TableModel table = new TableModel("Path", "Module", "Description");
            System.Collections.Generic.IReadOnlyList<ICommandDescriptor> active = _registry.GetActiveCommands();
            for (int i = 0; i < active.Count; i++)
            {
                ICommandDescriptor c = active[i];
                if (c.Hidden) continue;
                table.AddRow(c.Path, c.ModuleName, c.Description);
            }
            ctx.Output.WriteTable(table);
        }
    }
}
