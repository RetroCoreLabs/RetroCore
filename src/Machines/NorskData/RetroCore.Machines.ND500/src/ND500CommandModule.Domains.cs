//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Commands.Abstractions;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Helpers;
using RetroCore.CPU.ND500.Helpers.Headers;
using RetroCore.CPU.ND500.FileLoader;

namespace RetroCore.Machines.ND500
{
    /// <content>
    /// Domains, memory, stack and heap: <c>nd500.domain.*</c>, <c>nd500.memory.map</c>,
    /// <c>nd500.stack.frame</c>, <c>nd500.heap.show</c>, and the commands that load programs.
    /// </content>
    public sealed partial class ND500CommandModule
    {
        /// <summary>Lists the loaded domains.</summary>
        /// <param name="cpu">Processor number.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd500.domain.list", Description = "The domain that is executing and the programs the emulator's own loader put in. Behind an ND-100 SINTRAN loads the programs: nd500.capability.list shows those.", RequiresMachineThread = true)]
        public void DomainList(
            [Opt(Name = "cpu", Description = "Processor number, 1 to 4. The first when not given.")] string? cpu,
            ICommandContext ctx)
        {
            CpuND500? found = Processor(ctx, cpu);
            if (found == null) return;
            ctx.Output.WriteLine("Executing domain (CED) " + Short(found.regs.CED) + ", alternative domain (CAD) " + Short(found.regs.CAD));

            CpuND500.LoadedDomainInfo[] loaded = found.GetLoadedDomains();
            int shown = 0;
            for (int i = 0; i < loaded.Length; i++)
            {
                CpuND500.LoadedDomainInfo info = loaded[i];
                if (info == null || !info.IsLoaded) continue;
                shown++;
                ctx.Output.WriteLine("  " + Short((uint)i).PadLeft(5) + "  " + info.DomainName.PadRight(16) + "  entry " + Address(info.EntryPoint) + ", " + Count(info.Segments.Count) + " segments"
                    + (i == (int)found.regs.CED ? ", executing" : i == (int)found.regs.CAD ? ", alternative" : string.Empty));
            }

            if (shown == 0) ctx.Output.WriteLine("  No program was put in by the emulator's loader");
        }

        /// <summary>Shows one loaded domain.</summary>
        /// <param name="domain">Domain.</param>
        /// <param name="cpu">Processor number.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd500.domain.show", Description = "One domain the emulator's own loader put in: its name, entry point, trap handler table and segments.", RequiresMachineThread = true)]
        public void DomainShow(
            [Arg(Name = "domain", Description = "Domain, 0 to 255 decimal. The executing one when not given.", Required = false)] string? domain,
            [Opt(Name = "cpu", Description = "Processor number, 1 to 4. The first when not given.")] string? cpu,
            ICommandContext ctx)
        {
            CpuND500? found = Processor(ctx, cpu);
            if (found == null) return;
            if (!TryDomain(found, domain, ctx, out byte number) || !TryLoaded(found, number, ctx, out CpuND500.LoadedDomainInfo info)) return;

            ctx.Output.WriteLine("Domain " + Short(number) + ": " + info.DomainName + (number == found.regs.CED ? ", executing" : string.Empty));
            ctx.Output.WriteLine("  Entry point:        " + Address(info.EntryPoint));
            ctx.Output.WriteLine("  Trap handler table: " + Address(info.TrapHandler));
            WriteSegments(info, ctx);
            for (int i = 0; i < info.MissingLinkedSegmentFiles.Count; i++)
            {
                ctx.Output.WriteLine("  Linked segment not found: " + info.MissingLinkedSegmentFiles[i]);
            }
        }

        private static bool TryLoaded(CpuND500 cpu, byte domain, ICommandContext ctx, out CpuND500.LoadedDomainInfo info)
        {
            info = cpu.GetLoadedDomains()[domain];
            if (info != null && info.IsLoaded) return true;
            ctx.Output.WriteError("The emulator's loader has put no program in domain " + Short(domain));
            return false;
        }

        private static void WriteSegments(CpuND500.LoadedDomainInfo info, ICommandContext ctx)
        {
            for (int i = 0; i < info.Segments.Count; i++)
            {
                CpuND500.LoadedDomainInfo.AllocatedSegment segment = info.Segments[i];
                uint start = (uint)segment.SegmentNumber << 27;
                ctx.Output.WriteLine("  Segment " + Short((uint)segment.SegmentNumber).PadLeft(4) + "  " + Address(start) + " - " + Address(start + segment.PageCount * PageBytes - 1)
                    + "  " + Count(segment.PageCount) + (segment.PageCount == 1 ? " page, " : " pages, ") + SegmentTypeText(segment.Type));
            }
        }

        private static string SegmentTypeText(SegmentType type) => type switch
        {
            SegmentType.ProgramOnly => "program",
            SegmentType.DataOnly => "data",
            SegmentType.ProgramAndData => "program and data",
            _ => type.ToString(),
        };

        /// <summary>Shows a domain's capabilities and trap handlers.</summary>
        /// <param name="domain">Domain.</param>
        /// <param name="cpu">Processor number.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd500.domain.table", Description = "The capabilities of a domain and, for the executing one, its trap handlers.", RequiresMachineThread = true)]
        public void DomainTable(
            [Arg(Name = "domain", Description = "Domain, 0 to 255 decimal. The executing one when not given.", Required = false)] string? domain,
            [Opt(Name = "cpu", Description = "Processor number, 1 to 4. The first when not given.")] string? cpu,
            ICommandContext ctx)
        {
            CpuND500? found = Processor(ctx, cpu);
            if (found == null) return;
            if (!TryDomain(found, domain, ctx, out byte number)) return;
            WriteCapabilities(found, number, ctx);

            // Register THA is the executing domain's; no other domain's table can be found from it.
            if (number != found.regs.CED) return;
            uint table = found.regs.THA;
            if (table == 0)
            {
                ctx.Output.WriteLine("No trap handlers: register THA is 0");
                return;
            }

            ctx.Output.WriteLine("Trap handlers, table at " + Address(table) + " (register THA)");
            int handlers = 0;
            for (uint trap = 0; trap < 64; trap++)
            {
                uint at = table + trap * 4;
                if (!found.TryInspectData32(at, out uint handler))
                {
                    ctx.Output.WriteLine("  " + Address(at) + " is not in memory");
                    return;
                }

                if (handler == 0) continue;
                handlers++;
                ctx.Output.WriteLine("  Trap " + Short(trap).PadLeft(4) + "  " + Address(handler) + "  " + TrapText((int)trap));
            }

            if (handlers == 0) ctx.Output.WriteLine("  none");
        }

        // The trap numbers of the processor (CpuND500.TrapCondition; ND-500 Reference Manual, chapter 6.5).
        private static string TrapText(int trap) => trap switch
        {
            9 => "integer overflow",
            11 => "invalid operation",
            12 => "divide by zero",
            13 => "floating underflow",
            14 => "floating overflow",
            15 => "BCD overflow",
            16 => "illegal operand value",
            17 => "single instruction",
            18 => "branch",
            19 => "call",
            20 => "break point instruction",
            21 => "address trap, fetch",
            22 => "address trap, read",
            23 => "address trap, write",
            24 => "address zero",
            25 => "descriptor range",
            26 => "illegal index",
            27 => "stack overflow",
            28 => "stack underflow",
            29 => "programmed trap",
            30 => "process switch disabled too long",
            31 => "process switch disable error",
            32 => "index scaling",
            33 => "illegal instruction code",
            34 => "illegal operand specifier",
            35 => "instruction sequence",
            36 => "protect violation",
            37 => "trap handler missing",
            38 => "page fault",
            39 => "power failure",
            40 => "processor fault",
            41 => "hardware fault",
            _ => "no such trap",
        };

        /// <summary>Shows where a domain or all programs lie in memory.</summary>
        /// <param name="domain">Domain.</param>
        /// <param name="physical">Physical memory.</param>
        /// <param name="detail">Every piece of it.</param>
        /// <param name="cpu">Processor number.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd500.memory.map", Description = "Where a domain's segments lie in memory. --physical: how much memory the emulator's own loader has given out, by domain, and with --detail every piece.", RequiresMachineThread = true)]
        public void MemoryMap(
            [Arg(Name = "domain", Description = "Domain, 0 to 255 decimal. The executing one when not given.", Required = false)] string? domain,
            [Opt(Name = "physical", Description = "Physical memory.")] bool physical,
            [Opt(Name = "detail", Description = "With --physical: every piece, in address order.")] bool detail,
            [Opt(Name = "cpu", Description = "Processor number, 1 to 4. The first when not given.")] string? cpu,
            ICommandContext ctx)
        {
            CpuND500? found = Processor(ctx, cpu);
            if (found == null) return;
            if (!physical)
            {
                if (detail)
                {
                    ctx.Output.WriteError("--detail goes with --physical");
                    return;
                }

                if (!TryDomain(found, domain, ctx, out byte number)) return;
                WriteDomainMap(found, number, ctx);
                return;
            }

            if (!string.IsNullOrWhiteSpace(domain))
            {
                ctx.Output.WriteError("--physical shows all memory, not one domain");
                return;
            }

            CpuND500.PhysicalMemoryStats stats = found.GetPhysicalMemoryStats();
            ctx.Output.WriteLine("Memory given out by the emulator's loader, in pages of " + Count(PageBytes) + " bytes");
            ctx.Output.WriteLine("  All:       " + Count(stats.TotalPages));
            ctx.Output.WriteLine("  Given out: " + Count(stats.AllocatedPages));
            ctx.Output.WriteLine("  Free:      " + Count(stats.FreePages));
            if (detail) WritePieces(found, stats.TotalPages, ctx);
            else WriteDomainUse(found, stats.AllocatedPages, ctx);
        }

        private static void WriteDomainMap(CpuND500 cpu, byte domain, ICommandContext ctx)
        {
            ctx.Output.WriteLine("Domain " + Short(domain));
            int shown = 0;
            for (uint segment = 0; segment < Segments; segment++)
            {
                ushort program = cpu.InspectCapability(domain, (int)segment, isInstruction: true, out _);
                ushort data = cpu.InspectCapability(domain, (int)segment, isInstruction: false, out _);
                if (program != 0)
                {
                    shown++;
                    ctx.Output.WriteLine("Segment " + Short(segment) + ", program: " + ProgramText(program));
                    if ((program & 0x8000) == 0) WritePageRanges(cpu, domain, segment, program: true, ctx);
                }

                if (data != 0)
                {
                    shown++;
                    ctx.Output.WriteLine("Segment " + Short(segment) + ", data: physical segment " + Short(data & 0x1FFFu) + ", " + DataFlags(data));
                    WritePageRanges(cpu, domain, segment, program: false, ctx);
                }
            }

            if (shown == 0) ctx.Output.WriteLine("  has no segments");
        }

        private static void WriteDomainUse(CpuND500 cpu, uint givenOut, ICommandContext ctx)
        {
            CpuND500.LoadedDomainInfo[] loaded = cpu.GetLoadedDomains();
            uint inDomains = 0;
            for (int i = 0; i < loaded.Length; i++)
            {
                if (loaded[i] == null || !loaded[i].IsLoaded) continue;
                uint pages = cpu.GetDomainMemoryUsage((byte)i);
                inDomains += pages;
                ctx.Output.WriteLine("  Domain " + Short((uint)i).PadLeft(5) + "  " + loaded[i].DomainName.PadRight(16) + "  " + Count(pages) + " pages");
            }

            if (givenOut > inDomains) ctx.Output.WriteLine("  In no domain: " + Count(givenOut - inDomains) + " pages");
        }

        private static void WritePieces(CpuND500 cpu, uint totalPages, ICommandContext ctx)
        {
            List<CpuND500.AllocatedRegion> pieces = cpu.GetAllAllocatedRegions();
            uint next = 0;
            for (int i = 0; i < pieces.Count; i++)
            {
                CpuND500.AllocatedRegion piece = pieces[i];
                if (piece.BasePFN > next) WritePiece(ctx, next, piece.BasePFN - next, "in no domain");
                WritePiece(ctx, piece.BasePFN, piece.PageCount, "domain " + Short(piece.DomainNumber) + ", "
                    + (piece.IsPageTable ? "page table of segment " : "segment ") + Short((uint)piece.SegmentNumber));
                next = piece.BasePFN + piece.PageCount;
            }

            if (next < totalPages) WritePiece(ctx, next, totalPages - next, "in no domain");
        }

        private static void WritePiece(ICommandContext ctx, uint page, uint pages, string what)
        {
            ctx.Output.WriteLine("  " + Address(page * PageBytes) + " - " + Address((page + pages) * PageBytes - 1) + "  " + Count(pages).PadLeft(6) + (pages == 1 ? " page   " : " pages  ") + what);
        }

        /// <summary>Shows the current stack frame.</summary>
        /// <param name="cpu">Processor number.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd500.stack.frame", Description = "The stack frame at register B: the frame before it, the return address, the next free place and the arguments.", RequiresMachineThread = true)]
        public void StackFrame(
            [Opt(Name = "cpu", Description = "Processor number, 1 to 4. The first when not given.")] string? cpu,
            ICommandContext ctx)
        {
            CpuND500? found = Processor(ctx, cpu);
            if (found == null) return;
            uint frame = found.regs.B;
            if (frame == 0)
            {
                ctx.Output.WriteLine("No stack frame: register B is 0");
                return;
            }

            // The layout is the one the call instructions build: five words, then the addresses of the arguments.
            Span<uint> words = stackalloc uint[5];
            for (uint i = 0; i < 5; i++)
            {
                if (!TryRead(found, frame + i * 4, ctx, out words[(int)i])) return;
            }

            ctx.Output.WriteLine("Stack frame at " + Address(frame) + " (register B)");
            ctx.Output.WriteLine("  PREVB, frame before:    " + Address(words[0]));
            ctx.Output.WriteLine("  RETA, return address:   " + Address(words[1]));
            ctx.Output.WriteLine("  SP, next free place:    " + Address(words[2]));
            ctx.Output.WriteLine("  AUX:                    " + Address(words[3]));
            ctx.Output.WriteLine("  N, number of arguments: " + Short(words[4]));
            uint shown = Math.Min(words[4], 32u);
            for (uint i = 0; i < shown; i++)
            {
                if (!TryRead(found, frame + 20 + i * 4, ctx, out uint argument)) return;
                ctx.Output.WriteLine("  Argument " + Count(i + 1).PadRight(2) + " at:         " + Address(argument));
            }

            if (words[4] > shown) ctx.Output.WriteLine("  and " + Short(words[4] - shown) + " more");
        }

        private static bool TryRead(CpuND500 cpu, uint address, ICommandContext ctx, out uint value)
        {
            if (cpu.TryInspectData32(address, out value)) return true;
            ctx.Output.WriteError("Address " + Address(address) + " is not in memory. nd500.mmu.translate " + Address(address) + " tells why");
            return false;
        }

        /// <summary>Shows the heap.</summary>
        /// <param name="cpu">Processor number.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd500.heap.show", Description = "The heap at register TOS: where it lies, the largest block, and the free blocks of each size.", RequiresMachineThread = true)]
        public void HeapShow(
            [Opt(Name = "cpu", Description = "Processor number, 1 to 4. The first when not given.")] string? cpu,
            ICommandContext ctx)
        {
            CpuND500? found = Processor(ctx, cpu);
            if (found == null) return;
            uint heap = found.regs.TOS;
            if (heap == 0)
            {
                ctx.Output.WriteLine("No heap: register TOS is 0");
                return;
            }

            if (!TryRead(found, heap, ctx, out uint largest) || !TryRead(found, heap + 4, ctx, out uint start) || !TryRead(found, heap + 8, ctx, out uint end)) return;
            ctx.Output.WriteLine("Heap variables at " + Address(heap) + " (register TOS)");
            ctx.Output.WriteLine("  MAXL, largest block: 2^" + Count(largest) + " words");
            ctx.Output.WriteLine("  STAH, start:         " + Address(start));
            ctx.Output.WriteLine("  ENDH, end:           " + Address(end) + (end > start ? ", " + Count(end - start) + " bytes" : string.Empty));
            if (largest > 31)
            {
                ctx.Output.WriteLine("  MAXL is above 31, so this is not a heap");
                return;
            }

            const int MostCounted = 100;
            bool any = false;
            for (uint size = 0; size <= largest; size++)
            {
                if (!TryRead(found, heap + 12 + size * 4, ctx, out uint block)) return;
                if (block == 0) continue;
                any = true;
                uint first = block;
                int blocks = 0;
                while (block != 0 && blocks < MostCounted)
                {
                    blocks++;
                    if (!TryRead(found, block, ctx, out block)) return;
                }

                ctx.Output.WriteLine("  Free, " + Count(1L << (int)size) + " words: " + (block != 0 ? "more than " : string.Empty) + Count(blocks) + (blocks == 1 ? " block" : " blocks") + ", first at " + Address(first));
            }

            if (!any) ctx.Output.WriteLine("  No free blocks");
        }

        /// <summary>Loads a domain file.</summary>
        /// <param name="file">The file.</param>
        /// <param name="domain">Domain.</param>
        /// <param name="noStart">Do not make it the executing domain.</param>
        /// <param name="verbose">Show the loader's report.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd500.domain.load", Description = "Load a program (.dom file) into the stand-alone ND-500 and make it the executing domain; machine.run then runs it. A program that is loaded already is loaded again in the same domain.", RequiresMachineThread = true)]
        public void DomainLoad(
            [Arg(Name = "file", Description = "The domain file. In quotes when its name has spaces.")] string file,
            [Opt(Name = "domain", Description = "Domain, 0 to 255 decimal. A free one when not given.")] string? domain,
            [Opt(Name = "no-start", Description = "Do not make it the executing domain.")] bool noStart,
            [Opt(Name = "verbose", Description = "Show the loader's own report.")] bool verbose,
            ICommandContext ctx)
        {
            CpuND500? found = OwnProcessor(ctx);
            if (found == null || !FileIsThere(file, ctx)) return;
            byte target = 0;
            bool named = !string.IsNullOrWhiteSpace(domain);
            if (named && !TryDomain(found, domain, ctx, out target)) return;

            try
            {
                string name = DOMLoaders.LoadDomFile(file)?.FileHeader?.DomainName ?? string.Empty;
                if (!named)
                {
                    int existing = found.FindDomainByName(name);
                    if (existing >= 0)
                    {
                        ctx.Output.WriteLine(name + " is loaded in domain " + Short((uint)existing) + " already and is loaded again");
                        found.UnloadDomain((byte)existing);
                        target = (byte)existing;
                    }
                    else
                    {
                        target = (byte)found.AllocateDomain();
                    }
                }

                // Not started by the loader: first it must be known that all its segments are there.
                string report = found.LoadDOMFile(file, target, autoStart: false, verbose: verbose);
                if (verbose) ctx.Output.WriteLine(report);
                (ctx.Host as ND500Machine)?.KeepNames(target, file);
                CpuND500.LoadedDomainInfo info = found.GetLoadedDomains()[target];
                ctx.Output.WriteLine("Loaded " + name + " into domain " + Short(target));
                WriteSegments(info, ctx);
                if (info.HasMissingLinkedSegments)
                {
                    for (int i = 0; i < info.MissingLinkedSegmentFiles.Count; i++)
                    {
                        ctx.Output.WriteLine("  Linked segment not found: " + info.MissingLinkedSegmentFiles[i]);
                    }

                    ctx.Output.WriteLine("Not started, because using a missing segment stops it with a page fault. nd500.domain.switch " + Short(target) + " starts it all the same");
                    return;
                }

                if (!noStart) SwitchTo(ctx, found, target);
            }
            catch (Exception ex)
            {
                ctx.Output.WriteError("Loading failed: " + ex.Message);
            }
        }

        private static bool FileIsThere(string file, ICommandContext ctx)
        {
            if (File.Exists(file)) return true;
            ctx.Output.WriteError("File not found: " + file);
            return false;
        }

        private static void SwitchTo(ICommandContext ctx, CpuND500 cpu, byte domain)
        {
            cpu.SwitchToDomain(domain);
            ND500Machine? machine = ctx.Host as ND500Machine;
            machine?.UseNames(domain);
            machine?.ProgramIsLoaded();
            ctx.Output.WriteLine("Executing domain " + Short(domain) + ", program counter " + Address(cpu.regs.PC));
        }

        /// <summary>Makes a loaded domain the executing one.</summary>
        /// <param name="domain">Domain.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd500.domain.switch", Description = "Make a loaded domain of the stand-alone ND-500 the executing one, at its entry point.", RequiresMachineThread = true)]
        public void DomainSwitch(
            [Arg(Name = "domain", Description = "Domain, 0 to 255 decimal.")] string domain,
            ICommandContext ctx)
        {
            CpuND500? found = OwnProcessor(ctx);
            if (found == null) return;
            if (!TryNumber(domain, "The domain", Domains - 1, ctx, out uint number) || !TryLoaded(found, (byte)number, ctx, out _)) return;
            SwitchTo(ctx, found, (byte)number);
        }

        /// <summary>Takes a loaded domain out.</summary>
        /// <param name="domain">Domain.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd500.domain.unload", Description = "Take a loaded program out of the stand-alone ND-500 and give its memory back.", RequiresMachineThread = true)]
        public void DomainUnload(
            [Arg(Name = "domain", Description = "Domain, 1 to 255 decimal.")] string domain,
            ICommandContext ctx)
        {
            CpuND500? found = OwnProcessor(ctx);
            if (found == null) return;
            if (!TryNumber(domain, "The domain", Domains - 1, ctx, out uint number) || !TryLoaded(found, (byte)number, ctx, out CpuND500.LoadedDomainInfo info)) return;
            string name = info.DomainName;
            try
            {
                found.UnloadDomain((byte)number);
                ctx.Output.WriteLine(name + " is out of domain " + Short(number));
            }
            catch (Exception ex)
            {
                ctx.Output.WriteError("Unloading failed: " + ex.Message);
            }
        }

        /// <summary>Loads a program file and a data file.</summary>
        /// <param name="program">Program segment file.</param>
        /// <param name="data">Data segment file.</param>
        /// <param name="domain">Domain.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd500.segments.load", Description = "Load a program segment file and a data segment file (.pseg, .dseg) into the stand-alone ND-500. Domain 0, the kernel, first; it sets up address translation.", RequiresMachineThread = true)]
        public void SegmentsLoad(
            [Arg(Name = "program", Description = "Program segment file.")] string program,
            [Arg(Name = "data", Description = "Data segment file.")] string data,
            [Opt(Name = "domain", Description = "Domain, 0 to 255 decimal. 0, the kernel, when not given.")] string? domain,
            ICommandContext ctx)
        {
            CpuND500? found = OwnProcessor(ctx);
            if (found == null || !FileIsThere(program, ctx) || !FileIsThere(data, ctx)) return;
            uint number = 0;
            if (!string.IsNullOrWhiteSpace(domain) && !TryNumber(domain, "The domain", Domains - 1, ctx, out number)) return;
            try
            {
                if (number == 0) found.LoadKernelSegments(program, data);
                else found.LoadUserSegments(program, data, (byte)number);
                (ctx.Host as ND500Machine)?.ProgramIsLoaded();
                ctx.Output.WriteLine("Loaded into domain " + Short(number) + ", program counter " + Address(found.regs.PC));
            }
            catch (Exception ex)
            {
                ctx.Output.WriteError("Loading failed: " + ex.Message);
            }
        }

        /// <summary>Loads an a.out file at address 0.</summary>
        /// <param name="file">The file.</param>
        /// <param name="show">Parts of the file to write to the log.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd500.aout.load", Description = "Load an ND-500 a.out file at physical address 0 of the stand-alone ND-500, with its symbols. The program counter is not changed.", RequiresMachineThread = true)]
        public void AoutLoad(
            [Arg(Name = "file", Description = "The a.out file. In quotes when its name has spaces.")] string file,
            [Opt(Name = "show", Description = "Parts to write to the log, as letters: h bytes, d symbols, r relocations, s strings.")] string? show,
            ICommandContext ctx)
        {
            CpuND500? found = OwnProcessor(ctx);
            if (found == null || !FileIsThere(file, ctx)) return;
            string parts = show ?? string.Empty;
            for (int i = 0; i < parts.Length; i++)
            {
                if ("hdrs".Contains(parts[i], StringComparison.OrdinalIgnoreCase)) continue;
                ctx.Output.WriteError("--show takes the letters h, d, r and s, not '" + parts[i] + "'");
                return;
            }

            AOUT500 loader = new AOUT500();
            bool loaded = loader.LoadAOUT(file, found.Bus, 0,
                parts.Contains('h', StringComparison.OrdinalIgnoreCase),
                parts.Contains('d', StringComparison.OrdinalIgnoreCase),
                parts.Contains('r', StringComparison.OrdinalIgnoreCase),
                parts.Contains('s', StringComparison.OrdinalIgnoreCase));
            if (!loaded)
            {
                ctx.Output.WriteError(file + " is not an ND-500 a.out file, or it could not be read. The log has the reason");
                return;
            }

            loader.RegisterSymbolsWithCpu(found);
            ctx.Output.WriteLine("Loaded at " + Address(loader.TextBaseAddress) + ", data at " + Address(loader.DataBaseAddress) + ", entry point " + Address(loader.EntryPoint) + ", " + Count(loader.LoadedSymbols.Length) + " symbols");
        }
    }
}
