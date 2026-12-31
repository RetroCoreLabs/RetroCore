//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;

namespace RetroCore.Tools.DapMachineHost
{
    /// <summary>Parsed command-line arguments for <see cref="Program"/>.</summary>
    internal sealed class HostArgs
    {
        public string? MachineId { get; init; }
        public string? MachineDll { get; init; }
        public bool DapEnabled { get; init; }
        public int DapPort { get; init; } = DapAutoStartHelperPort;
        public string DapBindSpec { get; init; } = "loopback";
        public bool WaitForClient { get; init; }
        public IReadOnlyList<string> EvalCommands { get; init; } = Array.Empty<string>();
        public string? ScriptPath { get; init; }
        public bool NoBanner { get; init; }
        public bool ShowHelp { get; init; }
        public IReadOnlyList<string> MachinesPaths { get; init; } = Array.Empty<string>();
        /// <summary>
        /// Binary blobs to write into RAM after the machine is created.
        /// Each entry is a <c>(path, address)</c> pair. <c>address</c> is the
        /// explicit byte address from the <c>--load PATH@0xADDR</c>
        /// form; when omitted, address defaults to 0 (i.e. the file is
        /// written at the very bottom of memory — useful when the binary
        /// itself contains the reset vectors).
        /// </summary>
        public IReadOnlyList<(string Path, uint Address)> LoadFiles { get; init; } = Array.Empty<(string, uint)>();
        /// <summary>
        /// Text symbol files to install as the CPU's <see cref="CPU.Base.CpuBase.SymbolProvider"/>.
        /// One entry per line, whitespace-separated <c>HEXADDR NAME</c>
        /// (with or without <c>0x</c>/<c>$</c> prefix). Lines starting
        /// with <c>#</c> are comments. Multiple <c>--symbols</c> flags
        /// accumulate into a single <c>MutableSymbolProvider</c>.
        /// </summary>
        public IReadOnlyList<string> SymbolFiles { get; init; } = Array.Empty<string>();

        /// <summary>
        /// Optional 68K family level (one of <c>M68000</c>, <c>M68010</c>,
        /// <c>M68020</c>, <c>M68030</c>, <c>M68040</c>, <c>M68060</c>;
        /// case-insensitive). Only honoured when the attached machine is a
        /// <c>Generic68KMachine</c>; ignored otherwise. <see langword="null"/>
        /// preserves the machine's default ctor (which on Generic68K means
        /// plain M68000).
        /// </summary>
        public string? CpuLevel { get; init; }

        /// <summary>
        /// <see langword="true"/> when the host should run-and-exit
        /// rather than enter the REPL (used to pick a non-interactive
        /// prompter). One-shot means: only <c>--eval</c> commands were
        /// requested, with no <c>--dap</c> server and no <c>--script</c>.
        /// </summary>
        public bool IsOneShot => EvalCommands.Count > 0 && !DapEnabled && ScriptPath == null;

        // Default DAP TCP port — duplicates the constant in
        // DapAutoStartHelper to avoid a load-order pin during arg parsing.
        // Kept in sync with that source by §Quick start in DAP-MCP.md.
        private const int DapAutoStartHelperPort = 4711;

        /// <summary>Parse <paramref name="args"/>. Throws <see cref="ArgumentException"/> on a malformed flag.</summary>
        public static HostArgs Parse(string[] args)
        {
            string? machineId = null;
            string? machineDll = null;
            bool dapEnabled = false;
            int dapPort = DapAutoStartHelperPort;
            string dapBindSpec = "loopback";
            bool wait = false;
            List<string> evals = new List<string>();
            string? scriptPath = null;
            bool noBanner = false;
            bool showHelp = false;
            List<string> machinesPaths = new List<string>();
            List<(string Path, uint Address)> loadFiles = new List<(string, uint)>();
            List<string> symbolFiles = new List<string>();
            string? cpuLevel = null;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                switch (a)
                {
                    case "--help":
                    case "-h":
                    case "/?":
                        showHelp = true;
                        break;

                    case "--machine":
                        machineId = RequireValue(args, ref i, "--machine");
                        break;

                    case "--dll":
                        machineDll = RequireValue(args, ref i, "--dll");
                        break;

                    case "--dap":
                        dapEnabled = true;
                        break;

                    case "--dap-bind":
                        dapBindSpec = RequireValue(args, ref i, "--dap-bind");
                        break;

                    case "--dap-bind-localhost":
                        dapBindSpec = "loopback";
                        break;

                    case "--wait":
                        wait = true;
                        break;

                    case "--eval":
                        evals.Add(RequireValue(args, ref i, "--eval"));
                        break;

                    case "--script":
                        scriptPath = RequireValue(args, ref i, "--script");
                        break;

                    case "--machines-path":
                        machinesPaths.Add(RequireValue(args, ref i, "--machines-path"));
                        break;

                    case "--no-banner":
                        noBanner = true;
                        break;

                    case "--load":
                        loadFiles.Add(ParseLoadSpec(RequireValue(args, ref i, "--load")));
                        break;

                    case "--symbols":
                        symbolFiles.Add(RequireValue(args, ref i, "--symbols"));
                        break;

                    case "--cpu-level":
                        {
                            string raw = RequireValue(args, ref i, "--cpu-level");
                            cpuLevel = NormaliseCpuLevel(raw);
                            break;
                        }

                    default:
                        if (a.StartsWith("--dap=", StringComparison.Ordinal))
                        {
                            dapEnabled = true;
                            string portStr = a.Substring("--dap=".Length);
                            if (!int.TryParse(portStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out dapPort))
                                throw new ArgumentException($"--dap=<port> expects an integer; got '{portStr}'.");
                        }
                        else
                        {
                            throw new ArgumentException($"unknown flag '{a}'.");
                        }
                        break;
                }
            }

            // Validate flag combinations the user is likely to get wrong.
            if (wait && !dapEnabled)
                throw new ArgumentException("--wait requires --dap (otherwise nothing releases the pause).");
            if (machineId != null && machineDll != null)
                throw new ArgumentException("--machine and --dll are mutually exclusive.");
            if (wait && machineId == null && machineDll == null)
                throw new ArgumentException("--wait requires --machine or --dll (nothing to hold at entry without a machine).");

            return new HostArgs
            {
                MachineId = machineId,
                MachineDll = machineDll,
                DapEnabled = dapEnabled,
                DapPort = dapPort,
                DapBindSpec = dapBindSpec,
                WaitForClient = wait,
                EvalCommands = evals,
                ScriptPath = scriptPath,
                NoBanner = noBanner,
                ShowHelp = showHelp,
                MachinesPaths = machinesPaths,
                LoadFiles = loadFiles,
                SymbolFiles = symbolFiles,
                CpuLevel = cpuLevel,
            };
        }

        /// <summary>
        /// Validate a <c>--cpu-level</c> value and return the canonical
        /// (case-corrected) enum name. Accepts <c>M68000</c>, <c>M68010</c>,
        /// <c>M68020</c>, <c>M68030</c>, <c>M68040</c>, <c>M68060</c>
        /// (case-insensitive). Throws <see cref="ArgumentException"/> on any
        /// other input so the user gets a clear message at startup rather
        /// than a silent fall-through to the default M68000.
        /// </summary>
        private static string NormaliseCpuLevel(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                throw new ArgumentException("--cpu-level requires a value (M68000 / M68010 / M68020 / M68030 / M68040 / M68060).");
            string upper = raw.Trim().ToUpperInvariant();
            switch (upper)
            {
                case "M68000":
                case "M68010":
                case "M68020":
                case "M68030":
                case "M68040":
                case "M68060":
                    return upper;
                default:
                    throw new ArgumentException("--cpu-level '" + raw
                        + "' is not a recognised 68K family level. Accepted: M68000, M68010, M68020, M68030, M68040, M68060.");
            }
        }

        private static string RequireValue(string[] args, ref int i, string flag)
        {
            if (i + 1 >= args.Length)
                throw new ArgumentException(flag + " requires an argument.");
            i++;
            return args[i];
        }

        /// <summary>
        /// Parse <c>--load PATH[@HEXADDR]</c> into a (path, address) pair.
        /// Accepted address forms: <c>@0x1000</c>, <c>@$1000</c>, <c>@1000</c>
        /// (always interpreted as hexadecimal). Missing <c>@…</c> means the
        /// file is written at byte 0 of the bus — appropriate when the
        /// binary contains a full vector table + program image.
        /// </summary>
        private static (string Path, uint Address) ParseLoadSpec(string spec)
        {
            int at = spec.LastIndexOf('@');
            if (at < 0) return (spec, 0u);

            string path = spec.Substring(0, at);
            string addrText = spec.Substring(at + 1);
            if (addrText.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                addrText = addrText.Substring(2);
            else if (addrText.StartsWith("$", StringComparison.Ordinal))
                addrText = addrText.Substring(1);
            if (!uint.TryParse(addrText, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint address))
                throw new ArgumentException("--load address '" + spec.Substring(at + 1)
                    + "' must be a hexadecimal number (0x.../$.../bare hex).");
            return (path, address);
        }
    }
}
