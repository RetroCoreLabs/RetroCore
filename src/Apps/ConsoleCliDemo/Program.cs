// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen

using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Commands.Console.Host;
using RetroCore.Commands.Console.Spectre;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Help;
using RetroCore.Commands.Registry;
using RetroCore.Commands.Scripting.Interpreter;
using RetroCore.Tools.ConsoleCliDemo;

// Output + prompter: Spectre rendering with auto-fallback to plain text.
var sink = new SpectreOutputSink();
var prompter = new SpectreCommandPrompter();

// Context and registry.
var ctx = new DemoContext(sink);
var registry = new CommandRegistry();

// Register demo modules up front so help's help-index sees everything.
registry.AddModule(new DemoCoreModule());
registry.AddModule(new FakeNd500Module());
registry.AddModule(new MachineSwitchModule(ctx));

// Dispatcher and script host.
var dispatcher = new CommandDispatcher(registry);
var scriptHost = new ScriptHost(dispatcher, prompter);

// REPL host — created BEFORE the core module so the exit callback can flip
// host.Exit directly. ConsoleCliHost.Run reads that flag every iteration.
var host = new ConsoleCliHost(dispatcher, ctx) { Prompt = "cli> " };

// Interactive help browser (Spectre) — plugs into the core `help` command
// through the IInteractiveHelp contract.
var helpIndex = new HelpIndex(registry);
var helpRenderer = new HelpRenderer(helpIndex);
var interactiveHelp = new InteractiveHelpBrowser(helpIndex, helpRenderer);

// Built-ins: core (help/exit/...), script, diagnostics.
registry.AddModule(new CoreCommandModule(
    registry,
    exitRequested: () => host.Exit = true,
    interactiveHelp: interactiveHelp));
registry.AddModule(new ScriptCommandModule(scriptHost));
registry.AddModule(new DiagnosticsCommandModule(registry));

registry.BindContext(ctx);

// Optional: run a startup .ini if the first arg is a file.
if (args.Length > 0 && File.Exists(args[0]))
{
    scriptHost.ExecuteFile(args[0], ctx);
    if (host.Exit) return 0;
}

Console.WriteLine("RetroCore.Cli demo — type 'help' for commands, 'exit' to quit.");
Console.WriteLine("Try: machine.select nd500   then 'help'");
host.Run();
return 0;
