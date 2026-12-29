//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Sintran.FileSystem;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Machines.ND500.Shell
{
    /// <summary>
    /// The ND-500 shell wired to a real CPU: it can resolve a name to a domain, load it and run it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Phase 3 of the port. <see cref="Nd500Shell"/> on its own is CPU-free and only knows how to
    /// dispatch commands; this subclass supplies the domain runner, which is what makes typing a
    /// program name - or RECOVER-DOMAIN &lt;name&gt; - actually execute something.
    /// </para>
    /// <para>
    /// It also registers the MON 317B UECOM nested-command runner, so a program that invokes
    /// another program (NC calling its CAT-500 back-end) works. The nested run is made transparent
    /// to its caller by CpuND500.SaveStateForNestedRun / RestoreStateAfterNestedRun and by pushing
    /// the file-table generation, so the child's MON 0B LEAVE closes only its own files.
    /// </para>
    /// </remarks>
    public partial class Nd500MachineShell : Nd500Shell
    {
        /// <summary>Reported when RECOVER-DOMAIN is given no name.</summary>
        public const string MsgDomainNameMissing = "DOMAIN NAME MISSING";

        /// <summary>Reported when a name abbreviates to more than one domain.</summary>
        public const string MsgAmbiguousFileName = "AMBIGUOUS FILE NAME";

        /// <summary>
        /// Reported when a domain file was FOUND but could not be loaded.
        /// </summary>
        /// <remarks>
        /// Deliberately distinct from NO SUCH COMMAND OR DOMAIN: saying "no such domain" about a
        /// file that plainly exists sends the user looking for the wrong problem. This wording is
        /// an emulator message, not one sourced from the ND manuals.
        /// </remarks>
        public const string MsgCannotLoadDomain = "CANNOT LOAD DOMAIN";

        /// <summary>Host file type of a loadable domain.</summary>
        private const string DomainType = "DOM";

        /// <summary>Default ceiling on instructions executed for one program run.</summary>
        /// <remarks>
        /// A runaway program must not hang the shell forever. Generous enough that real work
        /// finishes; when it trips, the run is reported as stopped rather than silently truncated.
        /// </remarks>
        public const long DefaultMaxStepsPerRun = 2_000_000_000L;

        /// <summary>Ceiling on instructions executed for one program run.</summary>
        /// <remarks>
        /// <para>
        /// Settable because the right ceiling depends on who is driving. For a person at a
        /// terminal the default is right: a real tool should never be cut off mid-job. For an
        /// automated run it is far too high to be a guard at all - a spinning program burns about
        /// half an hour before it trips, which is indistinguishable from a hang.
        /// </para>
        /// <para>
        /// For scale: the C emulator compiles HELLO:C in 1,237,441 instructions and links it in
        /// 5,810,117, so a test that allows tens of millions is being generous and still fails in
        /// seconds rather than hours.
        /// </para>
        /// </remarks>
        public long MaxStepsPerRun { get; set; } = DefaultMaxStepsPerRun;

        private readonly CpuND500 _cpu;

        /// <summary>
        /// Create a shell that can run domains on a CPU.
        /// </summary>
        /// <param name="terminal">Where the shell reads command lines and writes text.</param>
        /// <param name="sintranRoot">Host directory holding the SINTRAN user directories.</param>
        /// <param name="cpu">The ND-500 CPU to load and run domains on.</param>
        public Nd500MachineShell(INd500ShellTerminal terminal, string sintranRoot, CpuND500 cpu)
            : base(terminal, sintranRoot)
        {
            _cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));

            // Point the MON file layer at the SAME root the shell resolves names against.
            //
            // The shell and a RUNNING domain are two different file-name consumers: the shell uses
            // SintranRoot, while the domain's MON 50B OPEN uses SintranEmulation.FileBaseDirectory.
            // Left unset that base is "." - the process working directory - so LIST-FILES would show
            // the right files while every program that opens one looked somewhere else entirely.
            // (LED failed exactly this way: it could be started, then could not open its
            // DDBTABLES-*:VTM terminal table.)
            //
            // Done here, in the shell that OWNS the root, so it holds for every way a shell is
            // built - the telnet host, the local console and the tests alike.
            if (_cpu.SintranEmulation != null)
            {
                _cpu.SintranEmulation.FileBaseDirectory = SintranRoot;
            }

            RegisterCommand("RECOVER-DOMAIN", CmdRecoverDomain, true,
                "RECOVER-DOMAIN <name> - load and run a domain");

            // Phase 5: mode scripts and terminal-type selection. These live here rather than in the
            // CPU-free base because they reach the emulator's per-terminal state and swap the
            // console a running program reads from.
            RegisterCommand("MODE", CmdMode, true,
                "MODE <file> - run a script of commands from <file>:MODE (SINTRAN @MODE)");
            RegisterCommand("SET-TERMINAL-TYPE", CmdSetTerminalType, false,
                "SET-TERMINAL-TYPE [<term>],<type> - set type; with no type, list types from the VTM");
            RegisterCommand("GET-TERMINAL-TYPE", CmdGetTerminalType, false,
                "GET-TERMINAL-TYPE - show current terminal type");

            // What to do when a program reaches a monitor call we have not implemented. Default is
            // CONTINUE (log it, return an error, keep running); HALT stops at the first gap, which
            // is what you want when you are looking for the next thing to implement.
            RegisterCommand("MON-UNIMPLEMENTED", CmdMonUnimplemented, false,
                "MON-UNIMPLEMENTED <CONTINUE|HALT|BREAK|REPORT|RESET> - what to do on an unimplemented MON call");

            // MON 317B UECOM asks the frontend to run a nested program; without this it stays the
            // benign stub. See ExecuteNestedCommand for why the snapshot around it is required.
            if (_cpu.SintranEmulation != null)
            {
                _cpu.SintranEmulation.ExecuteCommandHook = ExecuteNestedCommand;
            }
        }

        /// <summary>The programs of this shell's processor, and of no other, run as the new user.</summary>
        protected override void OnUserChanged()
        {
            if (_cpu.SintranEmulation != null)
            {
                _cpu.SintranEmulation.CurrentUser = CurrentUser;
            }
        }

        /// <summary>
        /// Resolve a domain name to a host path, honouring SINTRAN abbreviation.
        /// </summary>
        /// <param name="user">User directory to search.</param>
        /// <param name="name">Domain name as typed, possibly abbreviated.</param>
        /// <param name="path">Receives the resolved path on a unique hit.</param>
        /// <returns>1 unique hit, 0 nothing matched, -1 ambiguous.</returns>
        /// <remarks>
        /// Mirrors nd500x's dom_host_path, including that it NEVER guesses: an abbreviation
        /// matching two domains is reported as ambiguous. An EXACT match wins outright, which is
        /// how "LED" still works when "LED-B03" also exists.
        /// </remarks>
        private int ResolveDomain(string user, string name, out string path)
        {
            path = null;

            string dir = Path.Combine(SintranRoot, user);
            if (!Directory.Exists(dir)) return 0;

            string wanted = name.ToUpperInvariant();
            // A typed ":DOM" is redundant here - the directory only holds domains - so strip it.
            int colon = wanted.IndexOf(':');
            if (colon >= 0) wanted = wanted.Substring(0, colon);

            string[] files = Directory.GetFiles(dir, "*." + DomainType);
            int matches = 0;
            string found = null;

            for (int i = 0; i < files.Length; i++)
            {
                string baseName = Path.GetFileNameWithoutExtension(files[i]).ToUpperInvariant();

                SintranNameCompare result = SintranNameMatch.Compare(wanted, baseName);
                if (result == SintranNameCompare.NoMatch) continue;

                if (result == SintranNameCompare.ExactMatch)
                {
                    // Exact wins outright and stops the scan (GOBJI @056326).
                    path = files[i];
                    return 1;
                }

                matches++;
                found = files[i];
            }

            if (matches == 0) return 0;
            if (matches > 1) return -1;

            path = found;
            return 1;
        }

        /// <summary>
        /// Run a domain by name - the SINTRAN RECOVER default for a verb that is not a command.
        /// </summary>
        /// <param name="name">Domain name as typed.</param>
        /// <param name="arguments">The rest of the command line, passed to the program.</param>
        protected override void RunDomain(string name, string arguments)
        {
            string user = string.IsNullOrEmpty(CurrentUser) ? "SYSTEM" : CurrentUser;

            // Own directory first, then SYSTEM - the SINTRAN resolution order.
            int result = ResolveDomain(user, name, out string path);
            if (result == 0 && !string.Equals(user, "SYSTEM", StringComparison.OrdinalIgnoreCase))
            {
                result = ResolveDomain("SYSTEM", name, out path);
            }

            if (result < 0) { WriteLine(MsgAmbiguousFileName); return; }
            if (result == 0) { WriteLine(MsgNoSuchCommandOrDomain); return; }

            RunDomainFile(path, arguments);
        }

        /// <summary>
        /// Load a domain file and run it to completion.
        /// </summary>
        /// <param name="path">Host path of the .DOM file.</param>
        /// <param name="arguments">Command tail handed to the program.</param>
        /// <returns>True when the program ran and stopped normally.</returns>
        private bool RunDomainFile(string path, string arguments)
        {
            int domain = _cpu.AllocateDomain();
            if (domain < 0)
            {
                WriteLine("NO FREE DOMAIN");
                return false;
            }

            try
            {
                _cpu.LoadDOMFile(path, (byte)domain, autoStart: true, verbose: false);
            }
            catch (Exception ex)
            {
                // The file exists - it just is not a loadable domain. Say that, rather than
                // claiming the name does not exist.
                Logger.Log($"ND-500 shell: loading '{path}' failed: {ex.Message}", Logger.LogLevel.Warning);
                WriteLine($"{MsgCannotLoadDomain} - {Path.GetFileName(path)}: {ex.Message}");
                _cpu.FreeDomain((byte)domain);
                return false;
            }

            // The command tail is what SETCM / the command-buffer MON calls hand to the program.
            if (_cpu.SintranEmulation != null)
            {
                _cpu.SintranEmulation.SetCommandBuffer(arguments);
            }

            bool completed = RunUntilHalt();

            _cpu.FreeDomain((byte)domain);
            return completed;
        }

        /// <summary>
        /// Step the CPU until the program halts, pumping the pending-I/O path while it waits.
        /// </summary>
        /// <returns>True when the CPU stopped on its own; false when the step ceiling tripped.</returns>
        /// <remarks>
        /// The pump matters: MON 503B DVINST YIELDS rather than blocking when a terminal read finds
        /// no input, returning a pending result and expecting the host loop to call
        /// IsIOReady/ResumeIO. Without this the program would stop dead at its first prompt.
        /// </remarks>
        private bool RunUntilHalt()
        {
            var regs = _cpu.CpuRegisters;

            // Clear any leftover halt so a previously stopped CPU can run again.
            // (Also a crash: the program that crashed is gone, this is another one.)
            _cpu.SetStopMode(_cpu.StopMode & ~(StopMode.HALT | StopMode.CRASHED));

            // Sample the PC on the way to the ceiling. ONE reading at the trip says where the
            // program happened to be, which is not the same as where it is STUCK - a spread of
            // samples separates "sitting on one instruction" from "going round a large loop",
            // and those need completely different investigations.
            const int PcSampleCount = 32;
            uint[] pcSamples = null;
            uint[] w1Samples = null;
            long sampleEvery = 0;
            int sampleNext = 0;
            if (MaxStepsPerRun > PcSampleCount)
            {
                pcSamples = new uint[PcSampleCount];

                // W1 (I1) alongside the PC. In a list or chain walk W1 holds the node pointer,
                // so the sampled values ARE the nodes being visited - which is what you diff
                // against a known-good run to find the first place the two disagree.
                w1Samples = new uint[PcSampleCount];
                sampleEvery = MaxStepsPerRun / PcSampleCount;
            }

            long steps = 0;
            while ((_cpu.StopMode & (StopMode.HALT | StopMode.CRASHED)) == 0)
            {
                if (pcSamples != null && sampleNext < PcSampleCount && steps % sampleEvery == 0)
                {
                    pcSamples[sampleNext] = regs.PC;

                    // W1/I1 is ND-500 specific, so it comes off the concrete register file -
                    // the RegistersBase view the loop uses for PC and stopMode does not have it.
                    w1Samples[sampleNext] = _cpu.regs.I1;
                    sampleNext++;
                }

                if (steps++ >= MaxStepsPerRun)
                {
                    // Say WHERE it stopped. "step limit reached" on its own tells you a program
                    // spun but not a thing about which one or where, and the PC is the first
                    // question anyone asks - it is the difference between a report you can act
                    // on and one you have to reproduce under a debugger to learn anything from.
                    // Say WHERE, and whether a monitor call is still waiting on I/O. A program
                    // parked on a console read that can never complete looks identical to a
                    // runaway loop from the outside - same "step limit" message, completely
                    // different cause - and the pending state is what separates them.
                    string io = "none";
                    if (_cpu.SintranEmulation != null && _cpu.SintranEmulation.HasPendingIO)
                    {
                        io = _cpu.SintranEmulation.PendingIOTypeValue.ToString();
                    }

                    // stopMode matters as much as the PC. This loop only exits on HALT|CRASHED,
                    // but the CPU can also settle into STOP or WAIT - and in that case it is
                    // stepped forever while retiring nothing, which reads from outside as a
                    // runaway program when it is the exact opposite.
                    WriteLine("PROGRAM STOPPED - step limit reached (" + steps.ToString() +
                        " steps) @PC:0x" + regs.PC.ToString("X8") + " pendingIO=" + io +
                        " stopMode=" + _cpu.StopMode.ToString());

                    if (pcSamples != null)
                    {
                        var sb = new System.Text.StringBuilder("  PC/W1 samples:");
                        for (int i = 0; i < sampleNext; i++)
                        {
                            sb.Append(" 0x").Append(pcSamples[i].ToString("X8"))
                              .Append('/').Append(w1Samples[i].ToString("X8"));
                        }
                        WriteLine(sb.ToString());
                    }

                    return false;
                }

                if (_cpu.SintranEmulation != null && _cpu.SintranEmulation.IsIOReady())
                {
                    _cpu.SintranEmulation.ResumeIO();
                    continue;
                }

                // (old: _cpu.ExecuteOneClockCycle(false), the old base class's per-cycle call.
                // ExecuteOne is the same step under this repository's name.)
                try
                {
                    _cpu.ExecuteOne();
                }
                catch (Exception ex) when ((_cpu.StopMode & StopMode.CRASHED) != 0)
                {
                    // The processor stops as crashed and then throws, for a trap nobody handles.
                    // The message is the whole report of it.
                    WriteLine("PROGRAM STOPPED - " + (ex is CPUException trap
                        ? trap.TrapCondition + " - " + trap.Description
                        : ex.GetType().Name + " - " + ex.Message));
                    return false;
                }
            }

            if ((_cpu.StopMode & StopMode.CRASHED) != 0)
            {
                WriteLine("PROGRAM STOPPED - " + (_cpu.LastDoubleFault ?? "CPU crashed"));
                return false;
            }

            return true;
        }

        private void CmdRecoverDomain(string[] args)
        {
            if (args.Length < 2) { WriteLine(MsgDomainNameMissing); return; }

            var tail = new System.Text.StringBuilder();
            for (int i = 2; i < args.Length; i++)
            {
                if (tail.Length > 0) tail.Append(' ');
                tail.Append(args[i]);
            }

            RunDomain(args[1], tail.ToString());
        }

        /// <summary>
        /// Run a nested program for MON 317B UECOM.
        /// </summary>
        /// <param name="command">Command text, e.g. "CAT-CAT5-B".</param>
        /// <returns>0 ran ok, negative = not a known program, positive = ran but failed.</returns>
        /// <remarks>
        /// The snapshot around the child is not optional. A nested DOM load overwrites PST entries
        /// and per-domain capabilities the CALLER still references, and those tables live outside
        /// guest RAM, so without restoring them the caller resumes translating its own addresses
        /// through the child's tables. The file generation is pushed too, so the child's MON 0B
        /// LEAVE closes only its own files and the caller's scratch and sources survive.
        /// </remarks>
        private int ExecuteNestedCommand(string command)
        {
            if (string.IsNullOrEmpty(command)) return -1;

            // Only the first word names the program; the rest is its argument tail.
            string[] tokens = Tokenise(command);
            if (tokens.Length == 0) return -1;

            string user = string.IsNullOrEmpty(CurrentUser) ? "SYSTEM" : CurrentUser;
            int resolved = ResolveDomain(user, tokens[0], out string path);
            if (resolved == 0 && !string.Equals(user, "SYSTEM", StringComparison.OrdinalIgnoreCase))
            {
                resolved = ResolveDomain("SYSTEM", tokens[0], out path);
            }

            // Not a program we know: let 317B fall back to its benign stub rather than failing the
            // caller, which is what the C contract asks for.
            if (resolved <= 0) return -1;

            var tail = new System.Text.StringBuilder();
            for (int i = 1; i < tokens.Length; i++)
            {
                if (tail.Length > 0) tail.Append(' ');
                tail.Append(tokens[i]);
            }

            Logger.Log($"ND-500 shell: nested run of '{tokens[0]}'", Logger.LogLevel.Machine);

            // The snapshot covers the registers too - see CpuND500.NestedRunState.
            CpuND500.NestedRunState snapshot = _cpu.SaveStateForNestedRun();
            _cpu.SintranEmulation?.OpenFileTable.PushGeneration();

            bool ok;
            try
            {
                ok = RunDomainFile(path, tail.ToString());
            }
            finally
            {
                _cpu.SintranEmulation?.OpenFileTable.PopGeneration();
                _cpu.RestoreStateAfterNestedRun(snapshot);
            }

            return ok ? 0 : 1;
        }
    }
}
