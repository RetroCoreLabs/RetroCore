//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Abstractions;
using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Commands.Console.Host;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Commands.Scripting.Interpreter;

namespace RetroCore.Cli.IntegrationTests;

/// <summary>
/// Builds the full CLI stack the way a real host would — same module graph
/// as ConsoleCliDemo, just with recording sinks and scripted prompters so
/// tests can drive it automatically.
/// </summary>
internal sealed class IntegrationHarness
{
    public RecordingContext Context { get; }
    public RecordingSink Sink => Context.Sink;
    public ScriptedPrompter Prompter { get; }
    public StubInteractiveHelp InteractiveHelp { get; }
    public CommandRegistry Registry { get; }
    public CommandDispatcher Dispatcher { get; }
    public ScriptHost ScriptHost { get; }
    public ConsoleCliHost ReplHost { get; }
    public DemoModule DemoModule { get; }
    public MachineOnlyModule MachineOnlyModule { get; }
    public CapabilityGatedModule CapGatedModule { get; }

    public IntegrationHarness(bool attachInteractiveHelp = false)
    {
        Context = new RecordingContext();
        Prompter = new ScriptedPrompter();
        InteractiveHelp = new StubInteractiveHelp { IsAvailable = attachInteractiveHelp };

        Registry = new CommandRegistry();
        DemoModule = new DemoModule();
        MachineOnlyModule = new MachineOnlyModule();
        CapGatedModule = new CapabilityGatedModule();
        Registry.AddModule(DemoModule);
        Registry.AddModule(MachineOnlyModule);
        Registry.AddModule(CapGatedModule);
        Registry.AddModule(new SwitcherModule(Context));

        Dispatcher = new CommandDispatcher(Registry);
        ScriptHost = new ScriptHost(Dispatcher, Prompter);
        ReplHost = new ConsoleCliHost(Dispatcher, Context) { Prompt = "> " };

        // Built-ins wired the same way Program.cs wires them.
        Registry.AddModule(new CoreCommandModule(
            Registry,
            exitRequested: () => ReplHost.Exit = true,
            interactiveHelp: attachInteractiveHelp ? InteractiveHelp : null));
        Registry.AddModule(new ScriptCommandModule(ScriptHost));
        Registry.AddModule(new DiagnosticsCommandModule(Registry));

        Registry.BindContext(Context);
    }

    /// <summary>Dispatch one line of text and return the result.</summary>
    public ICommandResult Dispatch(string line) => Dispatcher.InvokeText(line, Context);

    /// <summary>Run script text through the script host.</summary>
    public bool RunScriptText(string source) => ScriptHost.ExecuteText(source, Context);

    /// <summary>Run a script from a file through the script host.</summary>
    public bool RunScriptFile(string path) => ScriptHost.ExecuteFile(path, Context);
}
