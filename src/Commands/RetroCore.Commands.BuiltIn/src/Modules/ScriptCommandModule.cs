//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Commands.Scripting.Interpreter;

namespace RetroCore.Commands.BuiltIn.Modules
{
    /// <summary>
    /// Script-management commands — run a script file, show current
    /// variables, set or unset variables from the REPL.
    /// </summary>
    [CommandModule(Name = "script", Category = CommandCategories.Program, Description = "Script management — run files, inspect variables.")]
    public sealed class ScriptCommandModule
    {
        private readonly ScriptHost _host;

        /// <summary>Construct the module.</summary>
        /// <param name="host">Shared script host.</param>
        public ScriptCommandModule(ScriptHost host)
        {
            _host = host ?? throw new System.ArgumentNullException(nameof(host));
        }

        /// <summary>Parameterless constructor for reflection discovery in tests.</summary>
        public ScriptCommandModule() { _host = null!; }

        /// <summary>Run a script file.</summary>
        /// <param name="path">Path to the script file.</param>
        /// <param name="ctx">Context.</param>
        [Command("script.run", Description = "Run a script file.")]
        public ICommandResult Run(
            [Arg(Name = "path", Description = "Path to the script file", Type = ParameterType.File)] string path,
            ICommandContext ctx)
        {
            if (_host == null) return CommandResult.Error("No ScriptHost wired in for this module instance");
            bool ok = _host.ExecuteFile(path, ctx);
            return ok ? CommandResult.Ok() : CommandResult.Error("Script failed or reported an error");
        }

        /// <summary>Show the current script variables as a table.</summary>
        [Command("script.vars", Description = "Show current script variables.")]
        public void Vars(ICommandContext ctx)
        {
            if (_host == null) { ctx.Output.WriteLine("(no ScriptHost)"); return; }
            TableModel table = new TableModel("Name", "Value");
            foreach (System.Collections.Generic.KeyValuePair<string, string> kv in _host.Variables)
            {
                table.AddRow(kv.Key, kv.Value);
            }
            ctx.Output.WriteTable(table);
        }

        /// <summary>Set a script variable.</summary>
        /// <param name="name">Variable name.</param>
        /// <param name="value">Variable value.</param>
        /// <param name="ctx">Context.</param>
        [Command("script.set", Description = "Set a script variable.")]
        public void Set(
            [Arg(Name = "name")] string name,
            [Arg(Name = "value")] string value,
            ICommandContext ctx)
        {
            if (_host == null) { ctx.Output.WriteError("No ScriptHost"); return; }
            _host.Variables[name] = value ?? string.Empty;
        }

        /// <summary>Unset a script variable.</summary>
        /// <param name="name">Variable name.</param>
        /// <param name="ctx">Context.</param>
        [Command("script.unset", Description = "Unset a script variable.")]
        public void Unset([Arg(Name = "name")] string name, ICommandContext ctx)
        {
            if (_host == null) { ctx.Output.WriteError("No ScriptHost"); return; }
            _host.Variables.Remove(name);
        }
    }
}
