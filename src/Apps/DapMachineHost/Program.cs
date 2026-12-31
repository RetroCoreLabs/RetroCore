//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Threading;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Console.Output;
using RetroCore.Commands.Console.Prompter;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Hosting.Machines.Display;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Machines.Base;
using RetroCore.Machines.Generic68K;
using RetroCore.CPU.MC68K;

namespace RetroCore.Tools.DapMachineHost
{
    /// <summary>
    /// Headless DAP target for end-to-end testing — same DAP / machine
    /// surface as <c>retrocore-cli</c>, no SDL window. Drivable from any
    /// DAP client (VS Code, the in-repo <c>DapClient</c>, a Python
    /// script using <c>debugpy</c>, a future MCP-DAP bridge).
    /// </summary>
    /// <remarks>
    /// <para>Flags:</para>
    /// <list type="bullet">
    /// <item><term><c>--machine ID</c></term><description>Catalogue id (see <c>machine.list</c>). One of <c>--machine</c> / <c>--dll</c> required unless <c>--no-machine</c>.</description></item>
    /// <item><term><c>--dll PATH</c></term><description>Path to a machine DLL — bypasses the catalogue.</description></item>
    /// <item><term><c>--dap[=PORT]</c></term><description>Bind a DAP TCP listener at startup (default port 4711). Combined with <c>--wait</c>, holds the machine at entry until the IDE issues continue.</description></item>
    /// <item><term><c>--wait</c></term><description>Hold the CPU paused on attach (mirrors nd100x's <c>stopAtEntry</c>). Requires a machine.</description></item>
    /// <item><term><c>--eval CMD</c></term><description>Run a single CLI command and exit. Multiple <c>--eval</c> flags chain.</description></item>
    /// <item><term><c>--script FILE</c></term><description>Read commands from <paramref name="file"/> (one per line, <c>;</c>/<c>#</c> comments, blank lines skipped), then enter the REPL.</description></item>
    /// <item><term><c>--no-banner</c></term><description>Suppress the startup banner — useful when stdout is being parsed by a driver.</description></item>
    /// <item><term><c>--machines-path DIR</c></term><description>Extra directory to scan for <c>[Machine]</c>-decorated DLLs. May be passed multiple times.</description></item>
    /// </list>
    /// <para>Default mode: bootstrap, run any <c>--eval</c>/<c>--script</c>
    /// commands, then enter a stdin-driven REPL with a worker thread
    /// ticking the attached machine while <c>IMachineRunControl.IsAutoRunning</c>
    /// is <see langword="true"/>. <c>Ctrl+C</c> performs a graceful shutdown.</para>
    /// </remarks>
    public static class Program
    {
        /// <summary>Entry point.</summary>
        public static int Main(string[] args)
        {
            HostArgs parsed;
            try { parsed = HostArgs.Parse(args); }
            catch (ArgumentException ex)
            {
                Console.Error.WriteLine("dapmachine: " + ex.Message);
                Console.Error.WriteLine("Run with --help for usage.");
                return 2;
            }

            if (parsed.ShowHelp)
            {
                PrintUsage();
                return 0;
            }

            if (!parsed.NoBanner)
            {
                Console.WriteLine("DapMachineHost — headless DAP target for end-to-end testing.");
                Console.WriteLine("Press Ctrl+C to exit.");
                Console.WriteLine();
            }

            // ── Bootstrap the CLI stack ──────────────────────────────────
            HeadlessRunControl runControl = new HeadlessRunControl();
            DapDebugSession dapSession = new DapDebugSession();
            bool exitRequested = false;

            // Prompter: interactive when running a REPL, non-interactive in
            // --eval / --script-then-exit modes. We're always interactive
            // unless the caller wants a one-shot.
            ICommandPrompter prompter = parsed.IsOneShot
                ? new NonInteractivePrompter()
                : (ICommandPrompter)new ConsoleCommandPrompter();

            // The machine runs on a thread of its own (dapmachine.cpu, below) and commands are typed on this
            // one: a command that needs the machine takes its turn between two slices.
            MachineGate gate = new MachineGate();

            CliBootstrapResult boot = CliIntegrationBootstrap.Create(new CliBootstrapOptions
            {
                IsOnMachineThread = gate.IsHeldByCaller,
                RunOnMachineThread = gate.Run,
                OutputSink = new PlainConsoleOutputSink(),
                Prompter = prompter,
                DisplaySurface = new NullDisplaySurface(),
                ExitRequested = () => exitRequested = true,
                MachinesPaths = parsed.MachinesPaths,
                ExtraServices = new object[] { runControl, dapSession },
            });

            // DAP run-control wiring: when the IDE issues continue/pause,
            // toggle the headless auto-tick. Symmetric to retrocore-cli.
            // Its requests take turns with the machine, as typed commands do.
            dapSession.MachineHost = new GateDapHost(gate, runControl);
            dapSession.RunRequested += () => runControl.SetAutoRun(true);
            dapSession.PauseRequested += () => runControl.SetAutoRun(false);

            // --dap: bind the listener at startup. --wait sets WaitForClient
            // so a subsequent --machine attach holds at entry.
            if (parsed.DapEnabled)
            {
                try
                {
                    System.Net.IPAddress bindAddress;
                    string bindLabel;
                    switch (parsed.DapBindSpec.ToLowerInvariant())
                    {
                        case "loopback":
                        case "localhost":
                        case "127.0.0.1":
                            bindAddress = System.Net.IPAddress.Loopback;
                            bindLabel = "localhost";
                            break;
                        case "any":
                        case "0.0.0.0":
                        case "*":
                            bindAddress = System.Net.IPAddress.Any;
                            bindLabel = "0.0.0.0 (all interfaces)";
                            break;
                        default:
                            if (!System.Net.IPAddress.TryParse(parsed.DapBindSpec, out System.Net.IPAddress? parsedIp))
                            {
                                Console.Error.WriteLine($"[dap] --dap-bind expects 'loopback', 'any', or a valid IP — got '{parsed.DapBindSpec}'.");
                                return 4;
                            }
                            bindAddress = parsedIp!;
                            bindLabel = parsedIp.ToString();
                            break;
                    }
                    DapAutoStartHelper.Start(dapSession, parsed.DapPort, parsed.WaitForClient, bindAddress);
                    Console.WriteLine($"[dap] listening on {bindLabel}:{dapSession.TcpPort}"
                        + (parsed.WaitForClient ? "  (will hold at entry until first continue)" : ""));
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("[dap] autostart failed: " + ex.Message);
                    return 3;
                }
            }

            // --machine / --dll: auto-create the machine. machine.create
            // (not machine.start) so DAP can hold at entry when --wait is
            // in effect. HeadlessRunControl defaults to AutoRun=true so
            // the CPU starts ticking the moment the machine attaches
            // (unless DapDebugSession.WaitForClient flips it to false via
            // PauseRequested first).
            if (!string.IsNullOrEmpty(parsed.MachineId) || !string.IsNullOrEmpty(parsed.MachineDll))
            {
                string cmd = !string.IsNullOrEmpty(parsed.MachineId)
                    ? "machine.create " + parsed.MachineId
                    : "machine.create --dll " + parsed.MachineDll;
                ICommandResult r = boot.Dispatcher.InvokeText(cmd, boot.Context);
                if (!r.Success)
                {
                    Console.Error.WriteLine("[host] auto-create failed: " + (r.ErrorMessage ?? "(no message)"));
                    return 4;
                }

                // --cpu-level: only meaningful for Generic68KMachine. The
                // catalogue's reflective instantiation always picks the
                // parameterless ctor (= plain M68000), so to honour a higher
                // family level we drop the just-created instance and re-attach
                // a freshly-constructed Generic68KMachine(level). This is the
                // one path in DapMachineHost that pokes into MachineSession's
                // private state via reflection — accepted because the user has
                // explicitly opted in with --cpu-level and the alternative is
                // teaching the catalogue about per-machine ctor args, which is
                // a much larger refactor.
                if (!string.IsNullOrEmpty(parsed.CpuLevel) && boot.Session.Current is Generic68KMachine)
                {
                    if (!Enum.TryParse<CpuLevel>(parsed.CpuLevel, ignoreCase: true, out CpuLevel level))
                    {
                        Console.Error.WriteLine("[host] --cpu-level '" + parsed.CpuLevel
                            + "' could not be parsed as CpuLevel (this should have been caught at arg-parse time).");
                        return 4;
                    }

                    Generic68KMachine replacement = new Generic68KMachine(level);
                    System.Reflection.FieldInfo? curField = boot.Session.GetType().GetField(
                        "_current",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    if (curField == null)
                    {
                        Console.Error.WriteLine("[host] cannot rewire Generic68K for --cpu-level: MachineSession._current not found.");
                        return 4;
                    }
                    curField.SetValue(boot.Session, replacement);
                    Console.WriteLine("[host] Generic68K CPU level set to " + level + ".");
                }

                // Apply --load and --symbols against the freshly-created machine.
                // Done here so the machine's reset (issued at the end of this
                // block) re-reads any vectors we just wrote into low memory.
                if (parsed.LoadFiles.Count > 0 || parsed.SymbolFiles.Count > 0)
                {
                    if (boot.Session.Current is not MachineBase loadedMachine)
                    {
                        Console.Error.WriteLine("[host] cannot apply --load/--symbols: no machine attached after machine.create.");
                        return 5;
                    }

                    foreach ((string path, uint address) in parsed.LoadFiles)
                    {
                        try
                        {
                            byte[] bytes = File.ReadAllBytes(path);
                            for (int b = 0; b < bytes.Length; b++)
                                loadedMachine.Bus.WriteMemory((uint)(address + b), bytes[b]);
                            Console.WriteLine("[host] loaded " + bytes.Length + " bytes from '" + path
                                + "' at $" + address.ToString("X8"));
                        }
                        catch (Exception ex)
                        {
                            Console.Error.WriteLine("[host] --load '" + path + "' failed: " + ex.Message);
                            return 5;
                        }
                    }

                    if (parsed.SymbolFiles.Count > 0)
                    {
                        RetroCore.Debugger.Symbols.MutableSymbolProvider sp =
                            new RetroCore.Debugger.Symbols.MutableSymbolProvider();
                        int totalEntries = 0;
                        foreach (string path in parsed.SymbolFiles)
                        {
                            try
                            {
                                int n = LoadSymbolFile(path, sp);
                                totalEntries += n;
                                Console.WriteLine("[host] loaded " + n + " symbol(s) from '" + path + "'");
                            }
                            catch (Exception ex)
                            {
                                Console.Error.WriteLine("[host] --symbols '" + path + "' failed: " + ex.Message);
                                return 5;
                            }
                        }
                        if (totalEntries > 0)
                            loadedMachine.Cpu.SymbolProvider = sp;
                    }

                    // If we wrote anything into RAM (most likely including the
                    // reset vectors on a 68K), re-issue machine.reset so the
                    // CPU re-loads SSP+PC from the freshly-written vectors.
                    if (parsed.LoadFiles.Count > 0)
                    {
                        ICommandResult resetResult = boot.Dispatcher.InvokeText("machine.reset", boot.Context);
                        if (!resetResult.Success)
                            Console.Error.WriteLine("[host] post-load machine.reset failed: "
                                + (resetResult.ErrorMessage ?? "(no message)"));
                    }
                }
            }

            // ── CPU worker thread ────────────────────────────────────────
            // ~17 000 instructions per frame at 60 Hz ≈ 1 MHz target —
            // matches the retrocore-cli cadence. Real machines self-pace
            // through their audio/video chips; this matters most for
            // CPU-only headless runs (CP/M, Generic8080).
            const int InstructionsPerFrame = 17_000;
            const int FrameDelayMs = 16;
            using CancellationTokenSource cts = new CancellationTokenSource();
            Thread cpuThread = new Thread(() =>
            {
                while (!cts.IsCancellationRequested)
                {
                    if (runControl.IsAutoRunning
                        && boot.Session.IsAttached
                        && boot.Session.Current is MachineBase mb
                        && mb.RunState != MachineRunState.Halted)
                    {
                        try { gate.RunSlice(() => mb.Run(InstructionsPerFrame)); }
                        catch { /* swallow — keep the REPL alive */ }
                    }
                    else
                    {
                        // Idle — yield rather than busy-spin.
                        Thread.Sleep(FrameDelayMs);
                    }
                }
            }) { IsBackground = true, Name = "dapmachine.cpu" };
            cpuThread.Start();

            // ── Run --eval / --script then enter REPL ────────────────────
            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true;
                exitRequested = true;
            };

            int exitCode = 0;
            try
            {
                if (parsed.ScriptPath != null)
                {
                    exitCode = RunScript(parsed.ScriptPath, boot);
                }
                if (exitCode == 0 && parsed.EvalCommands.Count > 0)
                {
                    for (int i = 0; i < parsed.EvalCommands.Count; i++)
                    {
                        ICommandResult r = boot.Dispatcher.InvokeText(parsed.EvalCommands[i], boot.Context);
                        if (!r.Success)
                        {
                            Console.Error.WriteLine("[eval] " + (r.ErrorMessage ?? "(no message)"));
                            exitCode = 5;
                            break;
                        }
                    }
                }

                // Enter REPL unless --eval ran AND no --script AND no --dap
                // (in --eval-only mode we want fire-and-exit).
                bool stayResident = parsed.DapEnabled
                    || parsed.ScriptPath != null
                    || parsed.EvalCommands.Count == 0;

                if (stayResident && exitCode == 0)
                {
                    RunRepl(boot, ref exitRequested);
                }
            }
            finally
            {
                cts.Cancel();
                cpuThread.Join(TimeSpan.FromSeconds(2));
                try { dapSession.StopTransports(); } catch { /* best-effort */ }
                try { dapSession.Detach(); } catch { /* best-effort */ }
                dapSession.Dispose();
            }
            return exitCode;
        }

        private static int RunScript(string path, CliBootstrapResult boot)
        {
            if (!File.Exists(path))
            {
                Console.Error.WriteLine("[script] file not found: " + path);
                return 6;
            }
            string[] lines = File.ReadAllLines(path);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) continue;
                if (line[0] == '#' || line[0] == ';') continue;
                Console.WriteLine("> " + line);
                ICommandResult r = boot.Dispatcher.InvokeText(line, boot.Context);
                if (!r.Success)
                {
                    Console.Error.WriteLine("[script:" + (i + 1) + "] " + (r.ErrorMessage ?? "(no message)"));
                    return 7;
                }
            }
            return 0;
        }

        private static void RunRepl(CliBootstrapResult boot, ref bool exitRequested)
        {
            while (!exitRequested)
            {
                Console.Write("cli> ");
                string? line = Console.ReadLine();
                if (line == null) break;       // stdin closed
                if (string.IsNullOrWhiteSpace(line)) continue;
                ICommandResult r = boot.Dispatcher.InvokeText(line, boot.Context);
                if (!r.Success && !string.IsNullOrEmpty(r.ErrorMessage))
                {
                    Console.Error.WriteLine(r.ErrorMessage);
                }
            }
        }

        private static void PrintUsage()
        {
            Console.WriteLine("dapmachine — headless DAP target for end-to-end testing");
            Console.WriteLine();
            Console.WriteLine("Usage: dapmachine [options]");
            Console.WriteLine();
            Console.WriteLine("Options:");
            Console.WriteLine("  --machine <id>          Auto-create a machine from the catalogue.");
            Console.WriteLine("  --dll <path>            Auto-create a machine from a DLL (bypasses catalogue).");
            Console.WriteLine("  --dap[=PORT]            Bind a DAP TCP listener (default port 4711).");
            Console.WriteLine("  --dap-bind <address>    Where the listener is reached: loopback (default, this");
            Console.WriteLine("                          computer only), any (the whole network), or an IP address.");
            Console.WriteLine("  --wait                  Hold the machine at entry until DAP `continue`.");
            Console.WriteLine("                          Requires a machine; pairs with --dap.");
            Console.WriteLine("  --eval <cmd>            Run one CLI command. Repeatable. With --script,");
            Console.WriteLine("                          evals run after the script.");
            Console.WriteLine("  --script <file>         Run commands from a file, then enter the REPL.");
            Console.WriteLine("  --machines-path <dir>   Extra catalogue scan directory. Repeatable.");
            Console.WriteLine("  --load <path>[@ADDR]    Write a binary blob into RAM at hex address ADDR.");
            Console.WriteLine("                          Default ADDR=0. Repeatable. After loading, the");
            Console.WriteLine("                          machine is reset so it re-reads any vectors written.");
            Console.WriteLine("  --symbols <path>        Load a text symbol map. Format: 'HEXADDR NAME' per");
            Console.WriteLine("                          line, # comments, blanks skipped. Repeatable —");
            Console.WriteLine("                          accumulates into a single MutableSymbolProvider.");
            Console.WriteLine("  --cpu-level <level>     Generic68K only — re-attach with the given 68K family");
            Console.WriteLine("                          level. One of: M68000, M68010, M68020, M68030, M68040,");
            Console.WriteLine("                          M68060 (case-insensitive). Ignored on other machines.");
            Console.WriteLine("  --no-banner             Suppress the startup banner.");
            Console.WriteLine("  --help, -h              Show this help and exit.");
            Console.WriteLine();
            Console.WriteLine("Examples:");
            Console.WriteLine("  # Headless CP/M runner with DAP server on default port:");
            Console.WriteLine("  dapmachine --machine cpm80 --dap");
            Console.WriteLine();
            Console.WriteLine("  # Pause at entry; let VS Code attach and step from the very first instruction:");
            Console.WriteLine("  dapmachine --machine generic8080 --dap=4712 --wait");
            Console.WriteLine();
            Console.WriteLine("  # One-shot — list catalogue, exit:");
            Console.WriteLine("  dapmachine --eval \"machine.list\"");
            Console.WriteLine();
            Console.WriteLine("  # 68K manual test: load program at $1000, vectors at $0, symbols, wait for DAP:");
            Console.WriteLine("  dapmachine --machine generic68k --load program.bin@0x1000 \\");
            Console.WriteLine("             --load vectors.bin@0x0 --symbols program.sym --dap --wait");
        }

        /// <summary>
        /// Parse a plain-text symbol file into <paramref name="sp"/>.
        /// Format: one entry per line, whitespace-separated <c>ADDR NAME</c>.
        /// <c>ADDR</c> accepts <c>0x</c>, <c>$</c>, or bare hex. Lines starting
        /// with <c>#</c> are comments; blank lines are skipped. Returns the
        /// number of symbols added.
        /// </summary>
        private static int LoadSymbolFile(string path,
            RetroCore.Debugger.Symbols.MutableSymbolProvider sp)
        {
            int added = 0;
            string[] lines = File.ReadAllLines(path);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0 || line[0] == '#') continue;

                // Tokenise on whitespace into [addr, name, ...].
                int firstWs = -1;
                for (int k = 0; k < line.Length; k++)
                {
                    if (line[k] == ' ' || line[k] == '\t') { firstWs = k; break; }
                }
                if (firstWs < 0)
                    throw new InvalidDataException(path + ":" + (i + 1)
                        + " expected '<addr> <name>' — got '" + line + "'.");

                string addrText = line.Substring(0, firstWs);
                string name = line.Substring(firstWs + 1).Trim();
                if (name.Length == 0)
                    throw new InvalidDataException(path + ":" + (i + 1) + " missing symbol name.");

                if (addrText.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                    addrText = addrText.Substring(2);
                else if (addrText.StartsWith("$", StringComparison.Ordinal))
                    addrText = addrText.Substring(1);

                if (!uint.TryParse(addrText, System.Globalization.NumberStyles.HexNumber,
                        System.Globalization.CultureInfo.InvariantCulture, out uint address))
                    throw new InvalidDataException(path + ":" + (i + 1)
                        + " unparseable hex address '" + lines[i].Trim().Split()[0] + "'.");

                sp.Add(address, name);
                added++;
            }
            return added;
        }
    }
}
