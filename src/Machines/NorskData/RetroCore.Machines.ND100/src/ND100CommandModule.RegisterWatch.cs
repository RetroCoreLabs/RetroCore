//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using RetroCore.Commands.Abstractions;
using RetroCore.Common;
using RetroCore.CPU.Base;

namespace RetroCore.Machines.ND100
{
    /// <content>
    /// The old register stop commands: WatchRegister / WR, RegisterBreakpoint / RBP, REGBP and
    /// RemoveRegisterBreakpoint.
    /// </content>
    /// <remarks>
    /// <para>
    /// The stops are the register watches of the CPU base class (<see cref="CpuBase.ArmRegisterWatch"/>):
    /// the register's value is looked at before each instruction, and the machine pauses when it
    /// has changed or has come to meet the condition.
    /// </para>
    /// <para>
    /// The old program kept these stops in its break point manager. Read in the old source: they
    /// were only checked when the debugger's own register view read or set a register, and the
    /// result of the check was not used, so an old register stop never stopped a running machine.
    /// Two things the old commands took cannot be done with a value that is looked at between
    /// instructions and are said so: a stop on a register being READ is refused, and a stop on
    /// WRITE is a stop on a change of value (writing the value a register already has is not seen).
    /// </para>
    /// </remarks>
    public sealed partial class ND100CommandModule
    {
        private const string ReadNotSeen = "A register being read cannot be seen here: the value is looked at between instructions. Use WRITE or CHANGE.";

        /// <summary>
        /// WR / WatchRegister: stop when a register changes.
        /// </summary>
        /// <param name="a1">The register, or ADD, LIST, REMOVE, CLEAR.</param>
        /// <param name="a2">READ, WRITE, RW, CHANGE or CLEAR; for ADD the register; for REMOVE the id.</param>
        /// <param name="a3">A description; for ADD the condition.</param>
        /// <param name="a4">For ADD the value or mask.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd100.watch-register", Description = "Stop when a register changes or meets a condition: 'wr REG [WRITE|RW|CHANGE]', 'wr REG CLEAR', 'wr ADD REG CONDITION [VALUE]', 'wr LIST', 'wr REMOVE ID', 'wr CLEAR'.", Aliases = new[] { "watchregister", "wr" }, RequiresMachineThread = true)]
        public void WatchRegister(
            [Arg(Name = "a1", Description = "The register, or ADD, LIST, REMOVE, CLEAR.", Required = false)] string? a1,
            [Arg(Name = "a2", Description = "READ, WRITE, RW, CHANGE or CLEAR; for ADD the register; for REMOVE the id.", Required = false)] string? a2,
            [Arg(Name = "a3", Description = "A description; for ADD the condition.", Required = false)] string? a3,
            [Arg(Name = "a4", Description = "For ADD the value or mask.", Required = false)] string? a4,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            if (string.IsNullOrWhiteSpace(a1))
            {
                ctx.Output.WriteLine("Usage: WR <register> [READ|WRITE|RW|CHANGE] [description]");
                ctx.Output.WriteLine("       WR <register> CLEAR");
                ctx.Output.WriteLine("       WR ADD <reg> <condition> [value]");
                ctx.Output.WriteLine("       WR LIST | WR CLEAR | WR REMOVE <id>");
                return;
            }

            // Check for subcommand form (ADD/LIST/REMOVE/CLEAR)
            switch (a1.ToUpperInvariant())
            {
                case "ADD":
                case "LIST":
                case "L":
                case "REMOVE":
                case "REM":
                case "RM":
                case "CLEAR":
                case "C":
                    // Delegate to REGBP-style logic
                    RegisterStopCommand(machine, a1, a2, a3, a4, ctx);
                    return;
            }

            // Simple form: WR <register> [type] [description]
            string registerName = a1.ToUpperInvariant();

            // Check for CLEAR
            if (a2 != null && a2.ToUpperInvariant() == "CLEAR")
            {
                RemoveRegisterStops(machine, registerName, ctx);
                return;
            }

            bool readAsked = true; // default: RW
            if (!string.IsNullOrWhiteSpace(a2))
            {
                switch (a2.ToUpperInvariant())
                {
                    case "R":
                    case "READ":
                        ctx.Output.WriteError(ReadNotSeen);
                        return;
                    case "W":
                    case "WRITE":
                    case "CHANGE":
                        readAsked = false;
                        break;
                    case "RW":
                    case "READWRITE":
                        break;
                    default:
                        ctx.Output.WriteLine($"Unknown register access type '{a2}' \u2014 using RW");
                        break;
                }
            }

            int id = ArmRegisterStop(machine, registerName, RegisterWatchMode.AnyChange, RegisterWatchOp.Eq, 0, ulong.MaxValue, ctx);
            if (id < 0) return;

            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Register watchpoint ({(readAsked ? "RegR/W" : "RegWrite")}) on {registerName} (ID: {id})"));
            if (readAsked)
                ctx.Output.WriteLine("Stops when the value changes; a register being read is not seen.");
        }

        /// <summary>
        /// RBP / RegisterBreakpoint: the older name of WR.
        /// </summary>
        /// <param name="register">The register.</param>
        /// <param name="type">CLEAR, READ, WRITE or READWRITE.</param>
        /// <param name="description">A description.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd100.register-breakpoint", Description = "Older name of 'wr': 'rbp REG [CLEAR | WRITE | READWRITE]'.", Aliases = new[] { "registerbreakpoint", "rbp" }, RequiresMachineThread = true)]
        public void RegisterBreakpoint(
            [Arg(Name = "register", Description = "The register.", Required = false)] string? register,
            [Arg(Name = "type", Description = "CLEAR, WRITE or READWRITE.", Required = false)] string? type,
            [Arg(Name = "description", Description = "A description.", Required = false)] string? description,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            ctx.Output.WriteLine("Note: RBP is deprecated. Use 'WR' (WatchRegister) instead.");

            if (string.IsNullOrWhiteSpace(register))
            {
                ctx.Output.WriteLine("Usage: RBP <register> [CLEAR | READ|WRITE|READWRITE] [description]");
                ctx.Output.WriteLine("Examples: RBP PC WRITE, RBP A READWRITE \"A register tracker\", RBP PC CLEAR");
                return;
            }

            string registerName = register.ToUpperInvariant();

            // Check for CLEAR parameter to remove breakpoint
            if (type != null && type.ToUpperInvariant() == "CLEAR")
            {
                RemoveRegisterStops(machine, registerName, ctx);
                return;
            }

            string typeName = "RegisterReadWrite"; // default

            // Parse breakpoint type if specified
            if (!string.IsNullOrWhiteSpace(type))
            {
                switch (type.ToUpperInvariant())
                {
                    case "R":
                    case "READ":
                        ctx.Output.WriteError(ReadNotSeen);
                        return;
                    case "W":
                    case "WRITE":
                        typeName = "RegisterWrite";
                        break;
                    case "RW":
                    case "READWRITE":
                        break;
                    default:
                        ctx.Output.WriteLine($"Unknown register access type '{type}' - using READWRITE");
                        break;
                }
            }

            int id = ArmRegisterStop(machine, registerName, RegisterWatchMode.AnyChange, RegisterWatchOp.Eq, 0, ulong.MaxValue, ctx);
            if (id < 0) return;

            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Added {typeName} breakpoint to register {registerName} (ID: {id})"));
            if (typeName == "RegisterReadWrite")
                ctx.Output.WriteLine("Stops when the value changes; a register being read is not seen.");
        }

        /// <summary>
        /// REGBP: register stops with conditions.
        /// </summary>
        /// <param name="a1">ADD, LIST, REMOVE or CLEAR.</param>
        /// <param name="a2">For ADD the register; for REMOVE the id.</param>
        /// <param name="a3">For ADD the condition.</param>
        /// <param name="a4">For ADD the value or mask.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd100.regbp", Description = "Older name of the register stops with conditions: 'regbp ADD REG CONDITION [VALUE]', 'regbp LIST', 'regbp REMOVE ID', 'regbp CLEAR'.", Aliases = new[] { "regbp" }, RequiresMachineThread = true)]
        public void Regbp(
            [Arg(Name = "a1", Description = "ADD, LIST, REMOVE or CLEAR.", Required = false)] string? a1,
            [Arg(Name = "a2", Description = "For ADD the register; for REMOVE the id.", Required = false)] string? a2,
            [Arg(Name = "a3", Description = "For ADD the condition.", Required = false)] string? a3,
            [Arg(Name = "a4", Description = "For ADD the value or mask.", Required = false)] string? a4,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            ctx.Output.WriteLine("Note: REGBP is deprecated. Use 'WR' (WatchRegister) instead.");
            RegisterStopCommand(machine, a1, a2, a3, a4, ctx);
        }

        /// <summary>
        /// RemoveRegisterBreakpoint: take the stops of one register away.
        /// </summary>
        /// <param name="register">The register.</param>
        /// <param name="type">Read, write or readwrite; not used here, all stops of the register go.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd100.remove-register-breakpoint", Description = "Take away the stops on one register: 'removeregisterbreakpoint REG'.", Aliases = new[] { "removeregisterbreakpoint" }, RequiresMachineThread = true)]
        public void RemoveRegisterBreakpoint(
            [Arg(Name = "register", Description = "The register.", Required = false)] string? register,
            [Arg(Name = "type", Description = "Not used: every stop here is a stop on a change of value.", Required = false)] string? type,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            if (string.IsNullOrWhiteSpace(register))
            {
                ctx.Output.WriteLine("Usage: RemoveRegisterBreakpoint <register> [read|write|readwrite]");
                ctx.Output.WriteLine("Examples: !rbp PC write, !rbp A");
                return;
            }

            RemoveRegisterStops(machine, register.ToUpperInvariant(), ctx);
        }

        /// <summary>
        /// Register breakpoint command dispatcher
        /// REGBP ADD &lt;register&gt; &lt;condition&gt; [value/mask]
        /// REGBP LIST
        /// REGBP REMOVE &lt;id&gt;
        /// REGBP CLEAR
        /// </summary>
        private static void RegisterStopCommand(ND100Machine machine, string? sub, string? a2, string? a3, string? a4, ICommandContext ctx)
        {
            if (string.IsNullOrWhiteSpace(sub))
            {
                ShowRegisterStopHelp(ctx);
                return;
            }

            string subCommand = sub.ToUpperInvariant();

            switch (subCommand)
            {
                case "ADD":
                    RegisterStopAdd(machine, a2, a3, a4, ctx);
                    break;

                case "LIST":
                case "L":
                    RegisterStopList(machine, ctx);
                    break;

                case "REMOVE":
                case "REM":
                case "RM":
                    RegisterStopRemove(machine, a2, ctx);
                    break;

                case "CLEAR":
                case "C":
                    RegisterStopClear(machine, ctx);
                    break;

                default:
                    ctx.Output.WriteLine($"Unknown REGBP subcommand: {subCommand}");
                    ShowRegisterStopHelp(ctx);
                    break;
            }
        }

        /// <summary>
        /// Add register breakpoint with advanced conditions
        /// REGBP ADD &lt;register&gt; CHANGE                    - Break when register changes
        /// REGBP ADD &lt;register&gt; VALUE &lt;value&gt;             - Break when register equals value
        /// REGBP ADD &lt;register&gt; &lt;operator&gt; &lt;value&gt;        - Break with comparison (&gt;, &lt;, &gt;=, &lt;=, !=)
        /// REGBP ADD &lt;register&gt; BITSET &lt;mask&gt;             - Break when bits set
        /// REGBP ADD &lt;register&gt; BITCLEAR &lt;mask&gt;           - Break when bits clear
        /// REGBP ADD &lt;register&gt; WRITE                     - Break on register write
        /// </summary>
        private static void RegisterStopAdd(ND100Machine machine, string? register, string? conditionWord, string? valueWord, ICommandContext ctx)
        {
            if (string.IsNullOrWhiteSpace(register) || string.IsNullOrWhiteSpace(conditionWord))
            {
                ctx.Output.WriteLine("Usage: REGBP ADD <register> <condition> [value]");
                ShowRegisterStopHelp(ctx);
                return;
            }

            string registerName = register.ToUpperInvariant();
            string conditionType = conditionWord.ToUpperInvariant();

            RegisterWatchMode mode = RegisterWatchMode.ValueMatch;
            RegisterWatchOp op = RegisterWatchOp.Eq;
            ulong mask = ulong.MaxValue;
            uint value = 0;
            string valueKind = "value";
            string sign;

            switch (conditionType)
            {
                case "CHANGE":
                    // Break on any change (no value condition needed)
                    mode = RegisterWatchMode.AnyChange;
                    sign = "changes";
                    break;

                case "READ":
                    ctx.Output.WriteError(ReadNotSeen);
                    return;

                case "WRITE":
                    mode = RegisterWatchMode.AnyChange;
                    sign = "write";
                    break;

                case "VALUE":
                case "==":
                case "=":
                    conditionType = "VALUE";
                    sign = "==";
                    break;

                case ">":
                    op = RegisterWatchOp.Gt;
                    sign = ">";
                    break;

                case "<":
                    op = RegisterWatchOp.Lt;
                    sign = "<";
                    break;

                case ">=":
                    op = RegisterWatchOp.Ge;
                    sign = ">=";
                    break;

                case "<=":
                    op = RegisterWatchOp.Le;
                    sign = "<=";
                    break;

                case "!=":
                case "<>":
                    conditionType = "!=";
                    op = RegisterWatchOp.Ne;
                    sign = "!=";
                    break;

                case "BITSET":
                    // (register AND mask) is not zero
                    op = RegisterWatchOp.Ne;
                    valueKind = "mask";
                    sign = "&";
                    break;

                case "BITCLEAR":
                    // (register AND mask) is zero
                    op = RegisterWatchOp.Eq;
                    valueKind = "mask";
                    sign = "&";
                    break;

                default:
                    ctx.Output.WriteLine($"Unknown condition type: {conditionType}");
                    ShowRegisterStopHelp(ctx);
                    return;
            }

            string description;
            if (mode == RegisterWatchMode.AnyChange)
            {
                description = $"{registerName} {sign}";
            }
            else
            {
                if (string.IsNullOrWhiteSpace(valueWord))
                {
                    ctx.Output.WriteLine($"{conditionType} condition requires a {valueKind} parameter");
                    return;
                }

                if (!Numeric.TryParseUInt32(valueWord, out value))
                {
                    ctx.Output.WriteLine($"Invalid {valueKind}: {valueWord}");
                    return;
                }

                if (valueKind == "mask")
                {
                    mask = value;
                    description = string.Create(CultureInfo.InvariantCulture, $"{registerName} & 0x{value:X} {(op == RegisterWatchOp.Ne ? "!=" : "==")} 0");
                    value = 0;
                }
                else
                {
                    description = string.Create(CultureInfo.InvariantCulture, $"{registerName} {sign} 0x{value:X}");
                }
            }

            int id = ArmRegisterStop(machine, registerName, mode, op, value, mask, ctx);
            if (id < 0) return;

            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Added breakpoint {id:X8}: {description}"));
        }

        /// <summary>
        /// List all register breakpoints
        /// </summary>
        private static void RegisterStopList(ND100Machine machine, ICommandContext ctx)
        {
            RegisterWatch[] watches = machine.cpu.GetArmedRegisterWatches();

            ctx.Output.WriteLine("Register Breakpoints:");
            ctx.Output.WriteLine("ID       Register  Type        Condition");
            ctx.Output.WriteLine("-------- --------- ----------- ----------------------------------");

            for (int i = 0; i < watches.Length; i++)
            {
                ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{watches[i].Id:X8} {watches[i].RegisterName,-9} {"Write",-11} {DescribeRegisterStop(in watches[i])}"));
            }

            if (watches.Length == 0)
            {
                ctx.Output.WriteLine("No register breakpoints set");
            }
            else
            {
                ctx.Output.WriteLine("");
                ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Total: {watches.Length} register breakpoint(s)"));
            }
        }

        /// <summary>
        /// Remove specific register breakpoint by ID
        /// REGBP REMOVE &lt;id&gt;
        /// </summary>
        private static void RegisterStopRemove(ND100Machine machine, string? idWord, ICommandContext ctx)
        {
            if (string.IsNullOrWhiteSpace(idWord))
            {
                ctx.Output.WriteLine("Usage: REGBP REMOVE <id>");
                return;
            }

            // IDs are always in hex format (8 hex digits)
            if (!int.TryParse(idWord, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int id))
            {
                ctx.Output.WriteLine($"Invalid breakpoint ID: {idWord}");
                return;
            }

            if (machine.cpu.RemoveRegisterWatch(id))
            {
                ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Removed breakpoint {id:X8}"));
            }
            else
            {
                ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Breakpoint {id:X8} not found"));
            }
        }

        /// <summary>
        /// Clear all register breakpoints
        /// REGBP CLEAR
        /// </summary>
        private static void RegisterStopClear(ND100Machine machine, ICommandContext ctx)
        {
            int removedCount = machine.cpu.GetArmedRegisterWatches().Length;
            machine.cpu.ClearRegisterWatches();

            if (removedCount > 0)
            {
                ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Cleared {removedCount} register breakpoint(s)"));
            }
            else
            {
                ctx.Output.WriteLine("No register breakpoints to clear");
            }
        }

        // Takes every stop on one register away (the old WR <register> CLEAR and RemoveRegisterBreakpoint).
        private static void RemoveRegisterStops(ND100Machine machine, string registerName, ICommandContext ctx)
        {
            RegisterWatch[] watches = machine.cpu.GetArmedRegisterWatches();
            bool removed = false;

            // Find and remove matching register breakpoints
            for (int i = 0; i < watches.Length; i++)
            {
                if (string.Equals(watches[i].RegisterName, registerName, StringComparison.OrdinalIgnoreCase))
                {
                    machine.cpu.RemoveRegisterWatch(watches[i].Id);
                    removed = true;
                }
            }

            if (removed)
            {
                ctx.Output.WriteLine($"Removed all breakpoints from register {registerName}");
            }
            else
            {
                ctx.Output.WriteLine($"No any breakpoint found for register {registerName}");
            }
        }

        // Arms one watch on the CPU; -1 after an error line when the CPU has no such register.
        private static int ArmRegisterStop(ND100Machine machine, string registerName, RegisterWatchMode mode, RegisterWatchOp op, ulong target, ulong mask, ICommandContext ctx)
        {
            if (!machine.cpu.CpuRegisters.TryBuildLiveAccessor(registerName, out RegisterReadAccessor read, out _))
            {
                ctx.Output.WriteError($"The CPU has no register named '{registerName}'");
                return -1;
            }

            RegisterWatch watch = new RegisterWatch
            {
                Read = read,
                RegisterName = registerName,
                Mode = mode,
                Op = op,
                Target = target,
                Mask = mask,
            };
            return machine.cpu.ArmRegisterWatch(in watch);
        }

        // The condition of a watch in the words the old list used.
        private static string DescribeRegisterStop(in RegisterWatch watch)
        {
            if (watch.Mode == RegisterWatchMode.AnyChange) return "Any change";

            string sign = watch.Op switch
            {
                RegisterWatchOp.Eq => "==",
                RegisterWatchOp.Ne => "!=",
                RegisterWatchOp.Lt => "<",
                RegisterWatchOp.Gt => ">",
                RegisterWatchOp.Le => "<=",
                _ => ">=",
            };

            if (watch.Mask != ulong.MaxValue)
                return string.Create(CultureInfo.InvariantCulture, $"{watch.RegisterName} & 0x{watch.Mask:X} {sign} 0x{watch.Target:X}");

            return string.Create(CultureInfo.InvariantCulture, $"{watch.RegisterName} {sign} 0x{watch.Target:X}");
        }

        /// <summary>
        /// Show register breakpoint help
        /// </summary>
        private static void ShowRegisterStopHelp(ICommandContext ctx)
        {
            ctx.Output.WriteLine("Register Breakpoint Commands:");
            ctx.Output.WriteLine("  REGBP ADD <reg> CHANGE              - Break when register changes");
            ctx.Output.WriteLine("  REGBP ADD <reg> WRITE               - Break on register write");
            ctx.Output.WriteLine("  REGBP ADD <reg> VALUE <val>         - Break when register equals value");
            ctx.Output.WriteLine("  REGBP ADD <reg> > <val>             - Break when register > value");
            ctx.Output.WriteLine("  REGBP ADD <reg> < <val>             - Break when register < value");
            ctx.Output.WriteLine("  REGBP ADD <reg> >= <val>            - Break when register >= value");
            ctx.Output.WriteLine("  REGBP ADD <reg> <= <val>            - Break when register <= value");
            ctx.Output.WriteLine("  REGBP ADD <reg> != <val>            - Break when register != value");
            ctx.Output.WriteLine("  REGBP ADD <reg> BITSET <mask>       - Break when bits set");
            ctx.Output.WriteLine("  REGBP ADD <reg> BITCLEAR <mask>     - Break when bits clear");
            ctx.Output.WriteLine("  REGBP LIST                          - List all register breakpoints");
            ctx.Output.WriteLine("  REGBP REMOVE <id>                   - Remove specific breakpoint");
            ctx.Output.WriteLine("  REGBP CLEAR                         - Clear all register breakpoints");
            ctx.Output.WriteLine("");
            ctx.Output.WriteLine("Examples:");
            ctx.Output.WriteLine("  REGBP ADD A CHANGE                  - Break when A changes");
            ctx.Output.WriteLine("  REGBP ADD STS VALUE 0x80            - Break when STS = 0x80");
            ctx.Output.WriteLine("  REGBP ADD X > 100                   - Break when X > 100");
            ctx.Output.WriteLine("  REGBP ADD P BITSET 0x8000           - Break when P bit 15 sets");
            ctx.Output.WriteLine("  REGBP LIST                          - Show all breakpoints");
            ctx.Output.WriteLine("  REGBP REMOVE 00000001               - Remove specific breakpoint");
            ctx.Output.WriteLine("  REGBP CLEAR                         - Remove all breakpoints");
        }
    }
}
