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
using RetroCore.CPU.ND500;

namespace RetroCore.Machines.ND500
{
    /// <summary>
    /// The commands of the ND-500 and ND-5000 processors: address translation, capabilities,
    /// domains, stack and heap.
    /// </summary>
    /// <remarks>
    /// The names stand in docs/ND100-COMMAND-STRUCTURE.md beside the old ones. Looking changes
    /// nothing in the processor. A processor behind an ND-100 has a thread of its own and goes on
    /// running while a command looks at it, so two lines of one answer can be from two moments.
    /// </remarks>
    [CommandModule(
        Name = "nd500",
        Category = CommandCategories.ThisMachine,
        Description = "Norsk Data ND-500 and ND-5000 processors: address translation, capabilities, domains, stack and heap.",
        RequireContextType = typeof(INd500ProcessorHost))]
    public sealed partial class ND500CommandModule
    {
        private const int Domains = 256;
        private const int Segments = 32;
        private const int PhysicalSegments = 8192;
        private const int PageBytes = 2048;

        private static CpuND500? Processor(ICommandContext ctx, string? cpu)
        {
            INd500ProcessorHost? host = ctx.Host as INd500ProcessorHost;
            if (host == null)
            {
                ctx.Output.WriteError("No machine with an ND-500 processor is attached.");
                return null;
            }

            if (!string.IsNullOrWhiteSpace(cpu))
            {
                if (!int.TryParse(cpu, NumberStyles.None, CultureInfo.InvariantCulture, out int number) || number < 1 || number > 4)
                {
                    ctx.Output.WriteError("--cpu is a processor number, 1 to 4");
                    return null;
                }

                CpuND500? asked = host.FindNd500Processor(number);
                if (asked == null) ctx.Output.WriteError("There is no ND-500 or ND-5000 processor " + cpu);
                return asked;
            }

            for (int number = 1; number <= 4; number++)
            {
                CpuND500? found = host.FindNd500Processor(number);
                if (found != null) return found;
            }

            ctx.Output.WriteError("There is no ND-500 or ND-5000 processor in this machine. device.add ND5000 0 --cpus=1 puts one in.");
            return null;
        }

        // The processor for a command that changes what it runs.
        private static CpuND500? OwnProcessor(ICommandContext ctx)
        {
            if (ctx.Host is INd500ProcessorHost { ProcessorsBelongToGuestSystem: true })
            {
                ctx.Output.WriteError("SINTRAN on the ND-100 decides what this processor runs. This command is for the stand-alone ND-500 machine.");
                return null;
            }

#if SINTRAN_EMULATION
            if (ctx.Host is ND500Machine { ShellSessionRunning: true })
            {
                ctx.Output.WriteError("A SINTRAN command line has the processor (nd500.shell.serve). Type EXIT there first.");
                return null;
            }
#endif

            return Processor(ctx, null);
        }

        private static bool TryNumber(string? text, string what, uint highest, ICommandContext ctx, out uint value)
        {
            if (Numeric.TryParseUInt32(text ?? string.Empty, out value) && value <= highest) return true;
            ctx.Output.WriteError(what + " is a number from 0 to " + Short(highest) + ", not '" + text + "'");
            return false;
        }

        // The domain of a command: the one named, or the one that is executing.
        private static bool TryDomain(CpuND500 cpu, string? text, ICommandContext ctx, out byte domain)
        {
            domain = (byte)cpu.regs.CED;
            if (string.IsNullOrWhiteSpace(text)) return true;
            if (!TryNumber(text, "The domain", Domains - 1, ctx, out uint value)) return false;
            domain = (byte)value;
            return true;
        }

        private static string Address(uint value) => Numeric.Num2Str(value, 4);

        private static string Word(uint value) => Numeric.Num2Str(value, 2);

        // Without leading zeroes. The shared method keeps all of them when the number is 0.
        private static string Short(uint value) => value == 0 ? "0" : Numeric.Num2Str(value, 4, trim: true);

        private static string Count(long value) => value.ToString(CultureInfo.InvariantCulture);

        private static string SourceText(CpuND500.CapabilitySource source) => source switch
        {
            CpuND500.CapabilitySource.ProcessSegment => "the operating system's table on the process segment",
            CpuND500.CapabilitySource.DomainTable => "the operating system's domain table",
            _ => "the program loader's table",
        };

        private static string ModeText(int mode) => mode switch
        {
            CpuND500.PS_AZI => "one page",
            CpuND500.PS_ASI => "one page table",
            CpuND500.PS_ADI => "two table levels",
            _ => "mode 3 (not legal)",
        };

        // W or R: can be written or only read. P: open for a caller's parameters. S: shared, not cached.
        private static string DataFlags(ushort capability)
        {
            return ((capability & 0x8000) != 0 ? "W" : "R")
                 + ((capability & 0x4000) != 0 ? "P" : "-")
                 + ((capability & 0x2000) != 0 ? "S" : "-");
        }

        private static string ProgramText(ushort capability)
        {
            if ((capability & 0x8000) == 0) return "physical segment " + Short(capability & 0x1FFFu);
            string gate = "gate to domain " + Short((uint)((capability >> 5) & 0xFF)) + ", segment " + Short(capability & 0x1Fu);
            return (capability & 0x4000) != 0 ? gate + ", on the other machine (ND-100)" : gate;
        }
    }
}
