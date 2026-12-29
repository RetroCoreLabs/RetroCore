//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using RetroCore.Commands.Abstractions;
using RetroCore.CPU.ND500;

namespace RetroCore.Machines.ND500
{
    /// <content>Address translation: <c>nd500.mmu.*</c> and <c>nd500.capability.*</c>.</content>
    public sealed partial class ND500CommandModule
    {
        /// <summary>Shows how addresses are translated now.</summary>
        /// <param name="cpu">Processor number.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd500.mmu.show", Description = "ND-500 address translation: on or off, the registers it starts from, how an address is split, and how many segments and domains are set up.", RequiresMachineThread = true)]
        public void MmuShow(
            [Opt(Name = "cpu", Description = "Processor number, 1 to 4. The first when not given.")] string? cpu,
            ICommandContext ctx)
        {
            CpuND500? found = Processor(ctx, cpu);
            if (found == null) return;

            Registers regs = found.regs;
            ctx.Output.WriteLine("Address translation");
            ctx.Output.WriteLine("  Instructions: " + (found.IsProgramMMUEnabled() ? "on" : "off"));
            ctx.Output.WriteLine("  Data:         " + (found.IsDataMMUEnabled() ? "on" : "off"));
            ctx.Output.WriteLine("Registers");
            ctx.Output.WriteLine("  CED, executing domain:       " + Short(regs.CED));
            ctx.Output.WriteLine("  CAD, alternative domain:     " + Short(regs.CAD));
            ctx.Output.WriteLine("  PS, process segment:         " + Short(regs.PS));
            ctx.Output.WriteLine("  PSTP, segment table:         " + Address(found.PSTP)
                + (found.UsesGuestSegmentTable ? " (the operating system's table in memory)" : " (none: the program loader's table is used)"));
            ctx.Output.WriteLine("  DITBASE, domain table:       " + Address(regs.DITBASE));

            int segments = 0;
            for (int i = 0; i < PhysicalSegments; i++)
            {
                found.InspectSegmentEntry(i, out bool isZero);
                if (!isZero) segments++;
            }

            int domains = 0;
            int mapped = 0;
            CpuND500.CapabilitySource source = CpuND500.CapabilitySource.Loader;
            for (int domain = 0; domain < Domains; domain++)
            {
                int before = mapped;
                for (int segment = 0; segment < Segments; segment++)
                {
                    ushort program = found.InspectCapability((byte)domain, segment, isInstruction: true, out source);
                    ushort data = found.InspectCapability((byte)domain, segment, isInstruction: false, out _);
                    if (program != 0 || data != 0) mapped++;
                }

                if (mapped != before) domains++;
            }

            ctx.Output.WriteLine("Set up");
            ctx.Output.WriteLine("  Physical segments:           " + Count(segments) + " of " + Count(PhysicalSegments));
            ctx.Output.WriteLine("  Domains with segments:       " + Count(domains) + " of " + Count(Domains) + ", from " + SourceText(source));
            ctx.Output.WriteLine("  Segments in those domains:   " + Count(mapped));

            int second = BitsIn(found.PageTableEntries);
            int first = BitsIn(found.FirstTableEntries);
            ctx.Output.WriteLine("An address: 5 bits segment, " + Count(first) + " bits first table, " + Count(second) + " bits page table, 11 bits byte in the page");
            ctx.Output.WriteLine("  A page is " + Count(PageBytes) + " bytes. A table entry is " + Count(found.TableEntryBytes) + " bytes.");
            ctx.Output.WriteLine("  A segment is one page, or " + Count((long)found.PageTableEntries) + " pages with one page table, or "
                + Count((long)found.PageTableEntries * found.FirstTableEntries) + " pages with two table levels.");
        }

        private static int BitsIn(int entries) => System.Numerics.BitOperations.TrailingZeroCount(entries);

        /// <summary>Follows one address through the tables.</summary>
        /// <param name="address">The program's address.</param>
        /// <param name="domain">Domain.</param>
        /// <param name="program">As an instruction fetch.</param>
        /// <param name="write">As a write.</param>
        /// <param name="cpu">Processor number.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd500.mmu.translate", Description = "Follow a program's address through the ND-500 tables to the physical address, step by step. Tells where it stops when there is none. nd500.mmu.translate 0x08000000 --program", RequiresMachineThread = true)]
        public void MmuTranslate(
            [Arg(Name = "address", Description = "The program's address.")] string address,
            [Opt(Name = "domain", Description = "Domain, 0 to 255 decimal. The executing one when not given.")] string? domain,
            [Opt(Name = "program", Description = "As an instruction is fetched. Without it: as data.")] bool program,
            [Opt(Name = "write", Description = "As data is written. Without it: as it is read.")] bool write,
            [Opt(Name = "cpu", Description = "Processor number, 1 to 4. The first when not given.")] string? cpu,
            ICommandContext ctx)
        {
            CpuND500? found = Processor(ctx, cpu);
            if (found == null) return;
            if (!TryNumber(address, "The address", uint.MaxValue, ctx, out uint value)) return;
            if (!TryDomain(found, domain, ctx, out byte inDomain)) return;
            if (program && write)
            {
                ctx.Output.WriteError("--program and --write do not go together: a program segment is never written");
                return;
            }

            CpuND500.TranslationSteps steps = found.InspectTranslation(inDomain, value, program, write);
            ctx.Output.WriteLine("Address " + Address(value) + " in domain " + Short(inDomain) + ", " + (program ? "instruction" : write ? "data, write" : "data, read"));
            ctx.Output.WriteLine("  Segment " + Short((uint)steps.Segment) + ", first table entry " + Short((uint)steps.L1Index)
                + ", page table entry " + Short((uint)steps.L2Index) + ", byte " + Short((uint)steps.Offset));
            ctx.Output.WriteLine("  Capability " + Word(steps.Capability) + " in " + SourceText(steps.Source)
                + (steps.Capability == 0 ? string.Empty : program ? ": " + ProgramText(steps.Capability) : ": physical segment " + Short((uint)steps.PhysicalSegment) + ", " + DataFlags(steps.Capability)));
            if (steps.SegmentEntry.PhysicalPFN != 0 || steps.SegmentEntry.IndexMode != 0)
            {
                ctx.Output.WriteLine("  Segment entry: " + ModeText(steps.SegmentEntry.IndexMode) + ", at physical page " + Short(steps.SegmentEntry.PhysicalPFN));
            }

            if (steps.L1EntryAddress != 0) WriteStep(ctx, "First table entry", steps.L1EntryAddress, steps.L1Entry);
            if (steps.L2EntryAddress != 0) WriteStep(ctx, "Page table entry", steps.L2EntryAddress, steps.L2Entry);
            ctx.Output.WriteLine(steps.Refusal == null
                ? "  Physical address " + Address(steps.Physical)
                : "  No physical address: " + steps.Refusal);

            if (!(program ? found.IsProgramMMUEnabled() : found.IsDataMMUEnabled()))
            {
                ctx.Output.WriteLine("  Address translation is off for " + (program ? "instructions" : "data") + " now: the processor uses the address as it is.");
            }
        }

        private static void WriteStep(ICommandContext ctx, string what, uint at, CpuND500.PageTableEntry entry)
        {
            ctx.Output.WriteLine("  " + what + " at physical " + Address(at) + ": "
                + (entry.IsValid ? "physical page " + Short(entry.PhysicalPFN) + (entry.IsReadOnly ? ", read-only" : string.Empty) : "empty"));
        }

        /// <summary>Lists the pages of a domain's segments that are in memory.</summary>
        /// <param name="segment">Only this segment.</param>
        /// <param name="domain">Domain.</param>
        /// <param name="program">The program segments.</param>
        /// <param name="cpu">Processor number.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd500.mmu.pages", Description = "The pages of a domain's segments that are in physical memory, as address ranges. nd500.mmu.pages 1 --program", RequiresMachineThread = true)]
        public void MmuPages(
            [Arg(Name = "segment", Description = "Only this segment, 0 to 31 decimal. All when not given.", Required = false)] string? segment,
            [Opt(Name = "domain", Description = "Domain, 0 to 255 decimal. The executing one when not given.")] string? domain,
            [Opt(Name = "program", Description = "The program segments. Without it: the data segments.")] bool program,
            [Opt(Name = "cpu", Description = "Processor number, 1 to 4. The first when not given.")] string? cpu,
            ICommandContext ctx)
        {
            CpuND500? found = Processor(ctx, cpu);
            if (found == null) return;
            if (!TryDomain(found, domain, ctx, out byte inDomain)) return;
            uint first = 0;
            uint last = Segments - 1;
            if (!string.IsNullOrWhiteSpace(segment))
            {
                if (!TryNumber(segment, "The segment", Segments - 1, ctx, out first)) return;
                last = first;
            }

            ctx.Output.WriteLine((program ? "Program" : "Data") + " pages of domain " + Short(inDomain));
            int shown = 0;
            for (uint number = first; number <= last; number++)
            {
                ushort capability = found.InspectCapability(inDomain, (int)number, program, out _);
                if (capability == 0) continue;
                shown++;
                if (program && (capability & 0x8000) != 0)
                {
                    ctx.Output.WriteLine("Segment " + Short(number) + ": " + ProgramText(capability));
                    continue;
                }

                ctx.Output.WriteLine("Segment " + Short(number) + ": physical segment " + Short(capability & 0x1FFFu) + (program ? string.Empty : ", " + DataFlags(capability)));
                WritePageRanges(found, inDomain, number, program, ctx);
            }

            if (shown == 0) ctx.Output.WriteLine(first == last ? "The segment is not in the domain" : "The domain has no such segments");
        }

        // Neighbouring pages that also lie side by side in physical memory become one line.
        private static void WritePageRanges(CpuND500 cpu, byte domain, uint segment, bool program, ICommandContext ctx)
        {
            uint pages = (uint)(cpu.PageTableEntries * cpu.FirstTableEntries);
            uint start = segment << 27;
            uint runLogical = 0;
            uint runPhysical = 0;
            uint runPages = 0;
            bool runReadOnly = false;
            long total = 0;

            for (uint page = 0; page < pages; page++)
            {
                uint logical = start + page * PageBytes;
                CpuND500.TranslationSteps steps = cpu.InspectTranslation(domain, logical, program, isWrite: false);

                // One page, or one page table, and this address is beyond it; or a first table entry
                // that is empty. No page under that entry can be there.
                if (steps.Refusal != null && steps.L2EntryAddress == 0) page |= (uint)cpu.PageTableEntries - 1;

                bool readOnly = steps.L2EntryAddress != 0 && steps.L2Entry.IsReadOnly;
                if (steps.Refusal == null)
                {
                    total++;
                    if (runPages > 0 && steps.Physical == runPhysical + runPages * PageBytes && logical == runLogical + runPages * PageBytes && readOnly == runReadOnly)
                    {
                        runPages++;
                        continue;
                    }
                }

                if (runPages > 0) WriteRun(ctx, runLogical, runPhysical, runPages, runReadOnly);
                runPages = 0;
                if (steps.Refusal != null) continue;
                runLogical = logical;
                runPhysical = steps.Physical;
                runReadOnly = readOnly;
                runPages = 1;
            }

            if (runPages > 0) WriteRun(ctx, runLogical, runPhysical, runPages, runReadOnly);
            ctx.Output.WriteLine("  " + Count(total) + (total == 1 ? " page" : " pages") + " in memory");
        }

        private static void WriteRun(ICommandContext ctx, uint logical, uint physical, uint pages, bool readOnly)
        {
            uint length = pages * PageBytes;
            ctx.Output.WriteLine("  " + Address(logical) + " - " + Address(logical + length - 1) + "  physical " + Address(physical) + " - " + Address(physical + length - 1)
                + "  " + Count(pages) + (pages == 1 ? " page" : " pages") + (readOnly ? ", read-only" : string.Empty));
        }

        /// <summary>Shows the entries of a segment's page table.</summary>
        /// <param name="segment">Physical segment number.</param>
        /// <param name="start">First entry.</param>
        /// <param name="count">How many.</param>
        /// <param name="second">Entry of the first table to follow.</param>
        /// <param name="cpu">Processor number.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd500.mmu.table", Description = "The page table entries of a physical segment as they stand in memory. nd500.mmu.table 5 0 32. For a segment with two table levels it shows the first table; --second n shows the page table behind its entry n.", RequiresMachineThread = true)]
        public void MmuTable(
            [Arg(Name = "segment", Description = "Physical segment number.")] string segment,
            [Arg(Name = "start", Description = "First entry to show. 0 when not given.", Required = false)] string? start,
            [Arg(Name = "count", Description = "How many entries. 32 decimal when not given.", Required = false)] string? count,
            [Opt(Name = "second", Description = "Show the page table behind this entry of the first table.")] string? second,
            [Opt(Name = "cpu", Description = "Processor number, 1 to 4. The first when not given.")] string? cpu,
            ICommandContext ctx)
        {
            CpuND500? found = Processor(ctx, cpu);
            if (found == null) return;
            if (!TryNumber(segment, "The physical segment", PhysicalSegments - 1, ctx, out uint number)) return;
            CpuND500.PhysicalSegmentTableEntry entry = found.InspectSegmentEntry((int)number, out bool isZero);
            if (isZero)
            {
                ctx.Output.WriteError("There is no physical segment " + Short(number));
                return;
            }

            if (entry.IndexMode is not (CpuND500.PS_ASI or CpuND500.PS_ADI))
            {
                ctx.Output.WriteError("Physical segment " + Short(number) + " has no page table: " + ModeText(entry.IndexMode));
                return;
            }

            uint table = entry.PhysicalPFN * PageBytes;
            uint entries = (uint)(entry.IndexMode == CpuND500.PS_ADI ? found.FirstTableEntries : found.PageTableEntries);
            string what = entry.IndexMode == CpuND500.PS_ADI ? "First table" : "Page table";
            if (!string.IsNullOrWhiteSpace(second))
            {
                if (entry.IndexMode != CpuND500.PS_ADI)
                {
                    ctx.Output.WriteError("Physical segment " + Short(number) + " has one page table, so --second has nothing to follow");
                    return;
                }

                if (!TryNumber(second, "--second", entries - 1, ctx, out uint through)) return;
                CpuND500.PageTableEntry firstEntry = found.InspectPageTableEntry(table + through * (uint)found.TableEntryBytes, out _);
                if (!firstEntry.IsValid)
                {
                    ctx.Output.WriteError("Entry " + Short(through) + " of the first table is empty");
                    return;
                }

                table = firstEntry.PhysicalPFN * PageBytes;
                entries = (uint)found.PageTableEntries;
                what = "Page table behind entry " + Short(through);
            }

            uint from = 0;
            uint wanted = 32;
            if (!string.IsNullOrWhiteSpace(start) && !TryNumber(start, "The first entry", entries - 1, ctx, out from)) return;
            if (!string.IsNullOrWhiteSpace(count) && !TryNumber(count, "The count", entries, ctx, out wanted)) return;
            uint end = Math.Min(entries, from + wanted);

            ctx.Output.WriteLine(what + " of physical segment " + Short(number) + " at physical " + Address(table) + ", " + Count(entries) + " entries");
            for (uint i = from; i < end; i++)
            {
                uint at = table + i * (uint)found.TableEntryBytes;
                CpuND500.PageTableEntry shown = found.InspectPageTableEntry(at, out uint raw);
                ctx.Output.WriteLine("  " + Short(i).PadLeft(6) + "  " + (found.TableEntryBytes == 2 ? Word(raw) : Address(raw)) + "  "
                    + (shown.IsValid ? "physical page " + Short(shown.PhysicalPFN) + (shown.IsReadOnly ? ", read-only" : string.Empty) : "empty"));
            }
        }

        /// <summary>Lists the physical segments that are set up.</summary>
        /// <param name="cpu">Processor number.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd500.mmu.segments", Description = "The physical segments that are set up: how each is mapped and the first domain that uses it.", RequiresMachineThread = true)]
        public void MmuSegments(
            [Opt(Name = "cpu", Description = "Processor number, 1 to 4. The first when not given.")] string? cpu,
            ICommandContext ctx)
        {
            CpuND500? found = Processor(ctx, cpu);
            if (found == null) return;

            // The first user of each segment, from one walk over the domains.
            string?[] users = new string?[PhysicalSegments];
            for (int domain = 0; domain < Domains; domain++)
            {
                for (int segment = 0; segment < Segments; segment++)
                {
                    ushort program = found.InspectCapability((byte)domain, segment, isInstruction: true, out _);
                    ushort data = found.InspectCapability((byte)domain, segment, isInstruction: false, out _);
                    if (program != 0 && (program & 0x8000) == 0) users[program & 0x1FFF] ??= UserText(domain, segment, "program");
                    if (data != 0) users[data & 0x1FFF] ??= UserText(domain, segment, "data");
                }
            }

            int shown = 0;
            for (int i = 0; i < PhysicalSegments; i++)
            {
                CpuND500.PhysicalSegmentTableEntry entry = found.InspectSegmentEntry(i, out bool isZero);
                if (isZero) continue;
                shown++;
                ctx.Output.WriteLine(Short((uint)i).PadLeft(6) + "  physical page " + Short(entry.PhysicalPFN) + ", " + ModeText(entry.IndexMode) + ", " + (users[i] ?? "in no domain"));
            }

            ctx.Output.WriteLine(Count(shown) + " of " + Count(PhysicalSegments) + " physical segments are set up");
        }

        private static string UserText(int domain, int segment, string kind)
        {
            return "domain " + Short((uint)domain) + ", " + kind + " segment " + Short((uint)segment);
        }

        /// <summary>Shows one physical segment and every domain that uses it.</summary>
        /// <param name="segment">Physical segment number.</param>
        /// <param name="cpu">Processor number.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd500.mmu.segment", Description = "One physical segment: how it is mapped and which domains use it.", RequiresMachineThread = true)]
        public void MmuSegment(
            [Arg(Name = "segment", Description = "Physical segment number.")] string segment,
            [Opt(Name = "cpu", Description = "Processor number, 1 to 4. The first when not given.")] string? cpu,
            ICommandContext ctx)
        {
            CpuND500? found = Processor(ctx, cpu);
            if (found == null) return;
            if (!TryNumber(segment, "The physical segment", PhysicalSegments - 1, ctx, out uint number)) return;
            CpuND500.PhysicalSegmentTableEntry entry = found.InspectSegmentEntry((int)number, out bool isZero);
            if (isZero)
            {
                ctx.Output.WriteLine("Physical segment " + Short(number) + " is not set up");
            }
            else
            {
                long pages = entry.IndexMode switch
                {
                    CpuND500.PS_AZI => 1,
                    CpuND500.PS_ASI => found.PageTableEntries,
                    CpuND500.PS_ADI => (long)found.PageTableEntries * found.FirstTableEntries,
                    _ => 0,
                };
                ctx.Output.WriteLine("Physical segment " + Short(number) + ": " + ModeText(entry.IndexMode) + ", room for " + Count(pages) + (pages == 1 ? " page" : " pages"));
                ctx.Output.WriteLine("  " + (entry.IndexMode == CpuND500.PS_AZI ? "The page is" : entry.IndexMode == CpuND500.PS_ASI ? "The page table is" : "The first table is")
                    + " physical page " + Short(entry.PhysicalPFN) + ", address " + Address(entry.PhysicalPFN * PageBytes));
            }

            ctx.Output.WriteLine("Used by");
            int uses = 0;
            for (int domain = 0; domain < Domains; domain++)
            {
                for (int i = 0; i < Segments; i++)
                {
                    ushort program = found.InspectCapability((byte)domain, i, isInstruction: true, out _);
                    ushort data = found.InspectCapability((byte)domain, i, isInstruction: false, out _);
                    if (program != 0 && (program & 0x8000) == 0 && (program & 0x1FFFu) == number)
                    {
                        ctx.Output.WriteLine("  " + UserText(domain, i, "program"));
                        uses++;
                    }

                    if (data != 0 && (data & 0x1FFFu) == number)
                    {
                        ctx.Output.WriteLine("  " + UserText(domain, i, "data") + ", " + DataFlags(data));
                        uses++;
                    }
                }
            }

            if (uses == 0) ctx.Output.WriteLine("  no domain");
        }

        /// <summary>Shows what a domain may use.</summary>
        /// <param name="domain">Domain.</param>
        /// <param name="cpu">Processor number.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd500.capability.show", Description = "The capabilities of a domain: the segments it may run and the segments it may read and write.", RequiresMachineThread = true)]
        public void CapabilityShow(
            [Arg(Name = "domain", Description = "Domain, 0 to 255 decimal. The executing one when not given.", Required = false)] string? domain,
            [Opt(Name = "cpu", Description = "Processor number, 1 to 4. The first when not given.")] string? cpu,
            ICommandContext ctx)
        {
            CpuND500? found = Processor(ctx, cpu);
            if (found == null) return;
            if (!TryDomain(found, domain, ctx, out byte inDomain)) return;
            WriteCapabilities(found, inDomain, ctx);
        }

        private static void WriteCapabilities(CpuND500 cpu, byte domain, ICommandContext ctx)
        {
            cpu.InspectCapability(domain, 0, isInstruction: true, out CpuND500.CapabilitySource source);
            ctx.Output.WriteLine("Domain " + Short(domain) + ", from " + SourceText(source));
            int programs = 0;
            ctx.Output.WriteLine("Program segments");
            for (int i = 0; i < Segments; i++)
            {
                ushort capability = cpu.InspectCapability(domain, i, isInstruction: true, out _);
                if (capability == 0) continue;
                programs++;
                ctx.Output.WriteLine("  " + Short((uint)i).PadLeft(4) + "  " + Word(capability) + "  " + ProgramText(capability));
            }

            int datas = 0;
            ctx.Output.WriteLine("Data segments");
            for (int i = 0; i < Segments; i++)
            {
                ushort capability = cpu.InspectCapability(domain, i, isInstruction: false, out _);
                if (capability == 0) continue;
                datas++;
                ctx.Output.WriteLine("  " + Short((uint)i).PadLeft(4) + "  " + Word(capability) + "  " + DataFlags(capability) + "  physical segment " + Short(capability & 0x1FFFu));
            }

            ctx.Output.WriteLine(Count(programs) + " program and " + Count(datas) + " data segments. W can be written, R read only, P open for a caller's parameters, S shared");
        }

        /// <summary>Lists the domains that have segments.</summary>
        /// <param name="cpu">Processor number.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd500.capability.list", Description = "Every domain that has segments, with the capabilities of each segment.", RequiresMachineThread = true)]
        public void CapabilityList(
            [Opt(Name = "cpu", Description = "Processor number, 1 to 4. The first when not given.")] string? cpu,
            ICommandContext ctx)
        {
            CpuND500? found = Processor(ctx, cpu);
            if (found == null) return;
            int domains = 0;
            int segments = 0;
            for (int domain = 0; domain < Domains; domain++)
            {
                bool named = false;
                for (int i = 0; i < Segments; i++)
                {
                    ushort program = found.InspectCapability((byte)domain, i, isInstruction: true, out _);
                    ushort data = found.InspectCapability((byte)domain, i, isInstruction: false, out _);
                    if (program == 0 && data == 0) continue;
                    if (!named)
                    {
                        ctx.Output.WriteLine("Domain " + Short((uint)domain));
                        named = true;
                        domains++;
                    }

                    segments++;
                    ctx.Output.WriteLine("  segment " + Short((uint)i)
                        + (program == 0 ? string.Empty : ", program " + Word(program) + ": " + ProgramText(program))
                        + (data == 0 ? string.Empty : ", data " + Word(data) + ": physical segment " + Short(data & 0x1FFFu) + " " + DataFlags(data)));
                }
            }

            ctx.Output.WriteLine(Count(domains) + " domains with " + Count(segments) + " segments");
        }

        /// <summary>Switches address translation on or off.</summary>
        /// <param name="state">on or off.</param>
        /// <param name="part">program or data.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd500.mmu.set", Description = "Switch the address translation of the stand-alone ND-500 on or off, for both or only for program or data. nd500.mmu.set on data", RequiresMachineThread = true)]
        public void MmuSet(
            [Arg(Name = "state", Description = "on or off.")] string state,
            [Arg(Name = "part", Description = "program or data. Both when not given.", Required = false)] string? part,
            ICommandContext ctx)
        {
            CpuND500? found = OwnProcessor(ctx);
            if (found == null) return;
            bool on = string.Equals(state, "on", StringComparison.OrdinalIgnoreCase);
            bool both = string.IsNullOrWhiteSpace(part);
            bool program = both || string.Equals(part, "program", StringComparison.OrdinalIgnoreCase);
            bool data = both || string.Equals(part, "data", StringComparison.OrdinalIgnoreCase);
            if ((!on && !string.Equals(state, "off", StringComparison.OrdinalIgnoreCase)) || (!program && !data))
            {
                ctx.Output.WriteError("Usage: nd500.mmu.set <on or off> [program or data]");
                return;
            }

            if (program && on) found.EnableProgramMMU();
            if (program && !on) found.DisableProgramMMU();
            if (data && on) found.EnableDataMMU();
            if (data && !on) found.DisableDataMMU();
            ctx.Output.WriteLine("Address translation: instructions " + (found.IsProgramMMUEnabled() ? "on" : "off") + ", data " + (found.IsDataMMUEnabled() ? "on" : "off"));
        }

        /// <summary>Sets up three domains to try the translation with.</summary>
        /// <param name="ctx">Context.</param>
        /// <remarks>
        /// The old command went over 128 segments a domain. A domain has 32, so it stopped with an
        /// error at the 33rd and set up nothing after it. The places in memory are the old ones.
        /// </remarks>
        [Command("nd500.mmu.demo", Description = "Set up three domains on the stand-alone ND-500 to try address translation with: 32 program pages and 32 data pages each, a gate from domains 1 and 2 to domain 0, and translation on.", RequiresMachineThread = true)]
        public void MmuDemo(ICommandContext ctx)
        {
            CpuND500? found = OwnProcessor(ctx);
            if (found == null) return;

            for (uint domain = 0; domain < 3; domain++)
            {
                uint program = domain * 256;
                uint data = program + 128;
                for (uint i = 0; i < Segments; i++)
                {
                    // The entry for physical page 0 would be all zeroes, and that means "no segment".
                    if (program + i != 0) found.SetupPSTEntry(program + i, CpuND500.PS_AZI, program + i);
                    found.SetupPSTEntry(data + i, CpuND500.PS_AZI, data + i);
                    if (program + i != 0) found.SetupDomainCapability(domain, i, program + i, writable: false, isProgram: true);
                    found.SetupDomainCapability(domain, i, data + i, writable: true, isProgram: false, userAccessible: domain != 0);
                }

                // Segment 31 is the gate: out to the ND-100 from domain 0, to domain 0 from the others.
                found.CreateIndirectSegment(domain, 31, 0, 1, isOtherMachine: domain == 0);
                ctx.Output.WriteLine("Domain " + Short(domain) + ": program at physical " + Address(program * PageBytes) + ", data at " + Address(data * PageBytes) + ", 32 pages each; segment 31 is a gate");
            }

            found.EnableMMU();
            ctx.Output.WriteLine("Address translation is on. nd500.capability.list shows the domains.");
        }
    }
}
