//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Generic interactive console runner for RetroCoreLabs emulated machines.
// Phase 5: wired to the Cli framework via CliIntegrationBootstrap. Loads the
// selected machine (direct DLL, catalogue id, or interactive picker), wires
// stdin/stdout through IConsoleHost, and drives the execution loop until
// the machine terminates or the user hits Ctrl-C.
//
// Usage:
//   machinerun [<dll>|<id>] [--dll PATH] [--id ID]
//              [--machines-path DIR]... [--script PATH]
//              [--cli] [-- <machine-specific args>]
//   machinerun --dll PATH --print-path <selector>
//
// Examples:
//   machinerun Machines.CpmZ80.dll                       — back-compat: positional DLL
//   machinerun --id tiki100                              — launch by catalogue id
//   machinerun --machines-path ./Machines                — list/pick from a custom dir
//   machinerun --id cpm80 --cli                          — attach then drop into REPL
//   machinerun cpmz80 -- --dir disks --disk 0=boot.dsk   — forward args to IConfigurableMachine
//   machinerun --dll AppleII.dll --print-path home       — print machine home folder, exit
//   machinerun --dll CpmZ80.dll --print-path Disks       — print Media\Disks folder, exit

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Commands.Console.Host;
using RetroCore.Commands.Console.Spectre;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;

RunnerArgs parsed = RunnerArgs.Parse(args);
if (parsed.ShowHelp)
{
    PrintUsage();
    return 0;
}

// ── --print-path early-exit ──────────────────────────────────────────────
// Handle BEFORE the Cli bootstrap so launcher scripts capture only the
// resolved path on stdout. Loads the machine DLL, reads its [Machine]
// attribute, resolves via RetroCorePaths, prints, and returns.
if (parsed.PrintPath != null)
{
    return PrintMediaPath(parsed.Dll, parsed.PrintPath);
}

// ── Bootstrap the Cli stack ──────────────────────────────────────────────
ConsoleCliHost? replHost = null;
SpectreOutputSink sink = new SpectreOutputSink();
SpectreCommandPrompter prompter = new SpectreCommandPrompter();

CliBootstrapResult boot = CliIntegrationBootstrap.Create(new CliBootstrapOptions
{
    OutputSink = sink,
    Prompter = prompter,
    MachinesPaths = parsed.MachinesPaths,
    ExitRequested = () => { if (replHost != null) replHost.Exit = true; },
});

replHost = new ConsoleCliHost(boot.Dispatcher, boot.Context) { Prompt = "cli> " };

// ── Resolve the machine to launch ────────────────────────────────────────
string startCommand = BuildStartCommand(parsed, boot.Catalogue);
if (startCommand == string.Empty)
{
    // User cancelled the picker.
    Console.WriteLine("[machinerun] No machine selected.");
    return 0;
}

ICommandResult startResult = boot.Dispatcher.InvokeText(startCommand, boot.Context);
if (!startResult.Success || !boot.Session.IsAttached)
{
    Console.Error.WriteLine("[machinerun] Failed to attach machine.");
    if (!string.IsNullOrEmpty(startResult.ErrorMessage))
    {
        Console.Error.WriteLine("  " + startResult.ErrorMessage);
    }
    return 3;
}

MachineBase machine = (MachineBase)boot.Session.Current!;
Type selectedType = machine.GetType();
Console.WriteLine("[machinerun] Attached: " + selectedType.Name);

// ── Wire IConsoleHost for machine-I/O mode ───────────────────────────────
// Port-based: subscribe to PrimaryConsole.OnByteOutput for stdout, push
// stdin bytes via TryWriteByte from a background thread. The machine's
// own BDOS / monitor handles blocking-read spin-yield (we opt in via
// EnableBlockingConsoleInput). Same wiring drives every IConsoleHost
// machine — CPM80, CpmZ80, M68000.
System.Threading.CancellationTokenSource? stdinCts = null;
if (machine is IConsoleHost host)
{
    host.EnableBlockingConsoleInput();
    host.PrimaryConsole.OnByteOutput += b =>
    {
        if (b == 0x1A) return;   // CP/M end-of-text pad — suppress
        Console.Write((char)b);
    };

    stdinCts = new System.Threading.CancellationTokenSource();
    bool stdinRedirected = Console.IsInputRedirected;
    Thread stdinPump = new Thread(() =>
    {
        if (stdinRedirected)
        {
            System.IO.TextReader stdin = Console.In;
            while (!stdinCts.IsCancellationRequested)
            {
                int next = stdin.Read();
                if (next < 0)
                {
                    host.PrimaryConsole.TryWriteByte(0x04); // EOT on EOF
                    return;
                }
                host.PrimaryConsole.TryWriteByte((byte)next);
            }
        }
        else
        {
            while (!stdinCts.IsCancellationRequested)
            {
                if (!Console.KeyAvailable) { Thread.Sleep(10); continue; }
                ConsoleKeyInfo key = Console.ReadKey(intercept: true);
                byte b = key.Key switch
                {
                    ConsoleKey.Enter => (byte)0x0D,
                    ConsoleKey.Backspace => (byte)0x08,
                    ConsoleKey.Escape => (byte)0x1B,
                    ConsoleKey.Tab => (byte)0x09,
                    _ => (byte)key.KeyChar,
                };
                host.PrimaryConsole.TryWriteByte(b);
            }
        }
    })
    { IsBackground = true, Name = "MachineRunner stdin" };
    stdinPump.Start();
}
else if (!parsed.CliMode)
{
    Console.WriteLine("[machinerun] Note: machine does not implement IConsoleHost — stdin/stdout not wired.");
}

// ── Startup script (if any) ──────────────────────────────────────────────
string? scriptPath = parsed.ScriptPath ?? boot.Session.CurrentEntry?.DefaultStartupScript;
if (!string.IsNullOrEmpty(scriptPath))
{
    string resolvedScript = Path.IsPathRooted(scriptPath)
        ? scriptPath
        : Path.Combine(Path.GetDirectoryName(boot.Session.CurrentEntry?.AssemblyPath ?? string.Empty) ?? Directory.GetCurrentDirectory(), scriptPath);
    if (File.Exists(resolvedScript))
    {
        Console.WriteLine("[machinerun] Running startup script: " + resolvedScript);
        boot.ScriptHost.ExecuteFile(resolvedScript, boot.Context);
    }
    else
    {
        Console.Error.WriteLine("[machinerun] Startup script not found: " + resolvedScript);
    }
}

// ── Main loop ────────────────────────────────────────────────────────────
if (parsed.CliMode)
{
    Console.WriteLine("[machinerun] CLI mode. Type 'help' for commands, 'exit' to quit.");
    replHost.Run();
    return 0;
}

Console.WriteLine("[machinerun] Running " + selectedType.Name + ". Press Ctrl-C to stop.");
Console.WriteLine();

const int ChunkSize = 500_000;
long totalRetired = 0;
bool userQuit = false;

Console.CancelKeyPress += (sender, e) =>
{
    e.Cancel = true;
    userQuit = true;
    machine.Stop();
};

PropertyInfo? terminatedProp = selectedType.GetProperty("Terminated", BindingFlags.Public | BindingFlags.Instance);

while (!userQuit)
{
    long retired = machine.Run(ChunkSize);
    totalRetired += retired;
    if (machine.RunState == MachineRunState.Halted) break;
    if (terminatedProp != null && terminatedProp.PropertyType == typeof(bool) && (bool)(terminatedProp.GetValue(machine) ?? false)) break;
}

Console.WriteLine();
Console.WriteLine("[machinerun] Stopped after " + totalRetired.ToString("N0") + " instructions.");
if (machine is IConsoleHost shutdownHost) shutdownHost.ShutdownConsole();
stdinCts?.Cancel();
return 0;


// ── Helpers ──────────────────────────────────────────────────────────────

static void PrintUsage()
{
    Console.Error.WriteLine("Usage: machinerun [<dll>|<id>] [OPTIONS] [-- <machine-args>]");
    Console.Error.WriteLine();
    Console.Error.WriteLine("Positional:");
    Console.Error.WriteLine("  <dll>  or  <id>                 First arg ending in .dll is a direct DLL path;");
    Console.Error.WriteLine("                                   anything else is treated as a catalogue id.");
    Console.Error.WriteLine();
    Console.Error.WriteLine("Options:");
    Console.Error.WriteLine("  --dll <path>                     Explicit machine DLL path.");
    Console.Error.WriteLine("  --id <id>                        Explicit catalogue id (see 'machine.list').");
    Console.Error.WriteLine("  --machines-path <dir>            Extra directory scanned for machine DLLs. Repeatable.");
    Console.Error.WriteLine("  --script <path>                  Run this script after attach, before the main loop.");
    Console.Error.WriteLine("  --cli                            After attach, drop into the Cli REPL instead of the machine-I/O loop.");
    Console.Error.WriteLine("  --print-path <selector>          Resolve a RetroCorePaths location for the machine DLL,");
    Console.Error.WriteLine("                                   print to stdout, exit. Selectors: home, media, or any");
    Console.Error.WriteLine("                                   MachineMediaType name (Disks, Tapes, HardDisks, ...).");
    Console.Error.WriteLine("                                   Requires --dll. Suppresses all other stdout output");
    Console.Error.WriteLine("                                   so launcher scripts can capture it via for /f / $().");
    Console.Error.WriteLine("  --help  /  -h                    Print this help.");
    Console.Error.WriteLine("  --                               Everything after this goes to IConfigurableMachine.ConfigureFromArgs.");
    Console.Error.WriteLine();
    Console.Error.WriteLine("When neither <dll>, --dll, nor --id is supplied, the runner prints a numbered picker from the catalogue.");
}

static int PrintMediaPath(string? dllPath, string selector)
{
    if (string.IsNullOrEmpty(dllPath))
    {
        Console.Error.WriteLine("[machinerun] --print-path requires --dll <path>.");
        return 2;
    }
    string fullDll = Path.GetFullPath(dllPath);
    if (!File.Exists(fullDll))
    {
        Console.Error.WriteLine("[machinerun] DLL not found: " + fullDll);
        return 2;
    }

    Assembly asm;
    try { asm = Assembly.LoadFrom(fullDll); }
    catch (Exception ex)
    {
        Console.Error.WriteLine("[machinerun] Failed to load DLL: " + ex.Message);
        return 2;
    }

    Type? machineType = FindMachineType(asm);
    if (machineType == null)
    {
        Console.Error.WriteLine("[machinerun] No MachineBase subclass found in " + fullDll);
        return 2;
    }

    string path;
    if (string.Equals(selector, "home", StringComparison.OrdinalIgnoreCase))
    {
        path = RetroCorePaths.GetMachineHome(machineType);
    }
    else if (string.Equals(selector, "media", StringComparison.OrdinalIgnoreCase))
    {
        path = RetroCorePaths.GetMachineMediaRoot(machineType);
    }
    else if (Enum.TryParse<MachineMediaType>(selector, ignoreCase: true, out MachineMediaType media))
    {
        path = RetroCorePaths.GetMediaPath(machineType, media);
    }
    else
    {
        Console.Error.WriteLine("[machinerun] Unknown --print-path selector: " + selector);
        Console.Error.WriteLine("  Allowed: home, media, " + string.Join(", ", Enum.GetNames<MachineMediaType>()));
        return 2;
    }

    Console.WriteLine(path);
    return 0;
}

static Type? FindMachineType(Assembly asm)
{
    Type[] types;
    try { types = asm.GetTypes(); }
    catch (ReflectionTypeLoadException ex)
    {
        Type?[] partial = ex.Types;
        List<Type> okTypes = new List<Type>(partial.Length);
        for (int i = 0; i < partial.Length; i++)
        {
            if (partial[i] != null) okTypes.Add(partial[i]!);
        }
        types = okTypes.ToArray();
    }
    for (int i = 0; i < types.Length; i++)
    {
        Type t = types[i];
        if (typeof(MachineBase).IsAssignableFrom(t) && !t.IsAbstract && t != typeof(MachineBase))
        {
            return t;
        }
    }
    return null;
}

static string BuildStartCommand(RunnerArgs parsed, IMachineCatalogue catalogue)
{
    string argsTail = string.IsNullOrEmpty(parsed.MachineArgs) ? string.Empty : " --args \"" + parsed.MachineArgs + "\"";

    if (!string.IsNullOrEmpty(parsed.Dll))
    {
        return "machine.start --dll \"" + parsed.Dll + "\"" + argsTail;
    }
    if (!string.IsNullOrEmpty(parsed.Id))
    {
        return "machine.start " + parsed.Id + argsTail;
    }

    if (parsed.Positional != null)
    {
        if (parsed.Positional.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            return "machine.start --dll \"" + parsed.Positional + "\"" + argsTail;
        }
        return "machine.start " + parsed.Positional + argsTail;
    }

    // No explicit machine — interactive picker.
    string? picked = InteractivePicker.Pick(catalogue);
    if (picked == null) return string.Empty;
    return "machine.start " + picked + argsTail;
}


internal static class InteractivePicker
{
    public static string? Pick(IMachineCatalogue catalogue)
    {
        IReadOnlyList<MachineCatalogueEntry> entries = catalogue.Entries;
        if (entries.Count == 0)
        {
            Console.Error.WriteLine("[machinerun] No machines in the catalogue.");
            Console.Error.WriteLine("  Pass --machines-path <dir>, or place machine DLLs under <exe-dir>/Machines/.");
            return null;
        }

        Console.WriteLine();
        Console.WriteLine("Available machines:");
        for (int i = 0; i < entries.Count; i++)
        {
            MachineCatalogueEntry e = entries[i];
            string family = string.IsNullOrEmpty(e.Family) ? string.Empty : " (" + e.Family + ")";
            Console.WriteLine("  " + (i + 1).ToString() + ". " + e.DisplayName + family + "  [" + e.Id + "]");
        }
        Console.WriteLine("  q. quit");
        Console.Write("Select: ");

        string? input = Console.ReadLine();
        if (string.IsNullOrWhiteSpace(input)) return null;
        string trimmed = input.Trim();
        if (string.Equals(trimmed, "q", StringComparison.OrdinalIgnoreCase)) return null;
        if (!int.TryParse(trimmed, out int n)) return null;
        if (n < 1 || n > entries.Count) return null;
        return entries[n - 1].Id;
    }
}


internal sealed class RunnerArgs
{
    public string? Positional { get; private set; }
    public string? Dll { get; private set; }
    public string? Id { get; private set; }
    public List<string> MachinesPaths { get; } = new List<string>();
    public string? ScriptPath { get; private set; }
    public bool CliMode { get; private set; }
    public bool ShowHelp { get; private set; }
    public string MachineArgs { get; private set; } = string.Empty;

    /// <summary>Selector argument for the <c>--print-path</c> early-exit query (<c>home</c>, <c>media</c>, or any <see cref="MachineMediaType"/> name). Null when the flag is absent.</summary>
    public string? PrintPath { get; private set; }

    public static RunnerArgs Parse(string[] args)
    {
        RunnerArgs r = new RunnerArgs();
        if (args.Length == 0)
        {
            // Run with no args → invoke the interactive picker path.
            return r;
        }

        int i = 0;
        // First non-option token (if any) becomes the positional arg.
        if (i < args.Length && !args[i].StartsWith("-", StringComparison.Ordinal) && args[i] != "--")
        {
            r.Positional = args[i];
            i++;
        }

        List<string> tailArgs = new List<string>();
        bool inTail = false;

        for (; i < args.Length; i++)
        {
            string a = args[i];
            if (inTail)
            {
                tailArgs.Add(a);
                continue;
            }
            if (a == "--") { inTail = true; continue; }
            if (a == "--help" || a == "-h") { r.ShowHelp = true; continue; }
            if (a == "--cli") { r.CliMode = true; continue; }
            if (a == "--dll" && i + 1 < args.Length) { r.Dll = args[++i]; continue; }
            if (a == "--id" && i + 1 < args.Length) { r.Id = args[++i]; continue; }
            if (a == "--script" && i + 1 < args.Length) { r.ScriptPath = args[++i]; continue; }
            if (a == "--machines-path" && i + 1 < args.Length) { r.MachinesPaths.Add(args[++i]); continue; }
            if (a == "--print-path" && i + 1 < args.Length) { r.PrintPath = args[++i]; continue; }
            // Unknown flag — stop parsing options and pass the rest to the machine.
            tailArgs.Add(a);
            inTail = true;
        }

        if (tailArgs.Count > 0)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int t = 0; t < tailArgs.Count; t++)
            {
                if (t > 0) sb.Append(' ');
                sb.Append(tailArgs[t]);
            }
            r.MachineArgs = sb.ToString();
        }
        return r;
    }
}
