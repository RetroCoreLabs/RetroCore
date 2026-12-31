//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using RetroCore.Common;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server.Breakpoints;

namespace RetroCore.Debugger.Dap.Server
{
    // What a break point is bound to besides its address: the address space, the program level and the
    // program. The written form is [processor/][space:]address[@level][#program] (BreakpointReference); each
    // part has a field of its own in the request too. What the processor cannot do is refused with the
    // reason: a break point that never stops looks like a program that never gets there.
    public sealed partial class DapDebugSession
    {
        private const string LevelKindName = "level";
        private const int NoProgram = -1;
        private const uint BytesBelowEveryPageSize = 0x3F;
        private const ulong HighestCountedNumber = 0xFFFF;

        // The bound break points of the last stop, for the stopped event: which, where, and whether the
        // plain one at the same address stopped as well.
        private volatile int[]? _boundHits;
        private uint _boundHitAddress;
        private bool _plainHitToo;

        // Reads where an instruction break point goes, from its text and its fields.
        private bool TryReadPlace(InstructionBreakpoint wanted, out BreakpointPlace place, out string problem)
        {
            place = default;
            if (!BreakpointReference.TryParse(wanted.InstructionReference, allowRange: false, out BreakpointReference written))
            {
                problem = "Unparseable instructionReference: " + wanted.InstructionReference;
                return false;
            }
            if (!IsThisProcessor(written.Processor, wanted.Processor, out problem)) return false;
            if (written.Space.HasValue && wanted.AddressSpace.HasValue && written.Space != wanted.AddressSpace)
            {
                problem = SpacesDiffer(wanted.InstructionReference);
                return false;
            }

            DapDataAddressSpace space = written.Space ?? wanted.AddressSpace ?? DapDataAddressSpace.Virtual;
            if (space == DapDataAddressSpace.DSpace)
            {
                problem = "An instruction never comes from the data space: use a data breakpoint, or the address without 'dspace:'";
                return false;
            }
            uint address = (uint)((long)written.Address + (wanted.Offset ?? 0));
            if (space == DapDataAddressSpace.Physical && !CanFetchFrom(address, out problem)) return false;

            if (!TryReadProgramAndLevel(written.Level, wanted.Pil ?? -1, written.Program, wanted.Program, out int level, out int kind, out ulong value, out problem)) return false;
            if (level >= 0 && !HasDebugLevels())
            {
                problem = "This machine has no program levels, so a breakpoint cannot be bound to level " + level.ToString(CultureInfo.InvariantCulture);
                return false;
            }
            place = new BreakpointPlace(address, space, level, kind, value);
            return true;
        }

        private bool CanFetchFrom(uint physical, out string problem)
        {
            uint mask = _debugCpu == null ? 0 : _debugCpu.PhysicalFetchAddressMask;
            if (mask == 0)
            {
                problem = _debugCpu == null
                    ? "No machine attached, so a physical address says nothing yet"
                    : "The debugger cannot tell from which physical address this processor fetches: use the program's address";
                return false;
            }
            problem = "The physical addresses of this processor go to 0x" + mask.ToString("X") + ": 0x" + physical.ToString("X") + " is never fetched";
            return (physical & ~mask) == 0;
        }

        private static string SpacesDiffer(string? reference) => "The text and the field addressSpace name different address spaces: " + reference;

        private bool HasDebugLevels() => _machine is IMachineDataBreakpoints;

        // The level and the program, each from the text or from its field. On a processor whose programs are
        // told apart by level, "#5" and "@5" say the same and both come back as the level.
        private bool TryReadProgramAndLevel(int writtenLevel, int fieldLevel, string? writtenProgram, string? fieldProgram,
            out int level, out int kind, out ulong value, out string problem)
        {
            level = writtenLevel >= 0 ? writtenLevel : fieldLevel;
            kind = NoProgram;
            value = 0;
            problem = string.Empty;
            if (writtenLevel >= 0 && fieldLevel >= 0 && writtenLevel != fieldLevel)
            {
                problem = "The text and the field pil name different levels: " + writtenLevel.ToString(CultureInfo.InvariantCulture)
                    + " and " + fieldLevel.ToString(CultureInfo.InvariantCulture);
                return false;
            }
            if (fieldLevel < -1 || fieldLevel > 15)
            {
                problem = "A program level is 0 to 15, not " + fieldLevel.ToString(CultureInfo.InvariantCulture);
                return false;
            }

            string? text = !string.IsNullOrEmpty(writtenProgram) ? writtenProgram : fieldProgram;
            if (string.IsNullOrEmpty(text)) return true;
            if (!TryReadProgram(text, out kind, out value, out problem)) return false;
            if (!string.IsNullOrEmpty(writtenProgram) && !string.IsNullOrEmpty(fieldProgram))
            {
                if (!TryReadProgram(fieldProgram, out int otherKind, out ulong otherValue, out problem)) return false;
                if (otherKind != kind || otherValue != value)
                {
                    problem = "The text and the field program name different programs: " + writtenProgram + " and " + fieldProgram;
                    return false;
                }
            }

            if (_debugCpu!.DebuggerProgramKinds[kind].Name != LevelKindName || !HasDebugLevels()) return true;
            if (level >= 0 && (ulong)level != value)
            {
                problem = "The breakpoint names two different levels: " + level.ToString(CultureInfo.InvariantCulture) + " and " + text;
                return false;
            }
            level = (int)value;
            kind = NoProgram;
            value = 0;
            return true;
        }

        // "3", or "context:3" with the kind in front. Without a kind the usual one of the processor is meant.
        private bool TryReadProgram(string text, out int kind, out ulong value, out string problem)
        {
            kind = 0;
            value = 0;
            DebuggerProgramKind[] kinds = _debugCpu == null ? Array.Empty<DebuggerProgramKind>() : _debugCpu.DebuggerProgramKinds;
            if (kinds.Length == 0)
            {
                problem = "This processor does not tell programs apart, so a breakpoint cannot be bound to program " + text;
                return false;
            }

            int colon = text.IndexOf(':');
            if (colon >= 0)
            {
                string name = text.Substring(0, colon).Trim();
                while (kind < kinds.Length && !string.Equals(kinds[kind].Name, name, StringComparison.OrdinalIgnoreCase)) kind++;
                if (kind == kinds.Length)
                {
                    problem = "This processor has no program number called '" + name + "'. It has: " + KindNames(kinds);
                    return false;
                }
            }

            if (!NumberText.TryParse(text.AsSpan(colon + 1).Trim(), out ulong number))
            {
                problem = "Bad program: " + text + ". Expected a number, or one of these names and a number: " + KindNames(kinds);
                return false;
            }
            if (number > kinds[kind].Highest)
            {
                problem = "Bad program: " + text + ". The highest " + kinds[kind].Name + " is " + ShowProgramNumber(kinds[kind], kinds[kind].Highest);
                return false;
            }
            value = number & kinds[kind].Mask;
            problem = string.Empty;
            return true;
        }

        private static string KindNames(DebuggerProgramKind[] kinds)
        {
            string names = kinds[0].Name;
            for (int i = 1; i < kinds.Length; i++) names += ", " + kinds[i].Name;
            return names;
        }

        // A context is counted, the root of a page table is an address.
        private static string ShowProgramNumber(DebuggerProgramKind kind, ulong value)
        {
            return kind.Highest <= HighestCountedNumber ? value.ToString(CultureInfo.InvariantCulture) : "0x" + value.ToString("X");
        }

        private string? WriteProgram(int kind, ulong value)
        {
            DebuggerProgramKind[]? kinds = _debugCpu?.DebuggerProgramKinds;
            if (kinds == null || (uint)kind >= (uint)kinds.Length) return null;
            return kinds[kind].Name + ":" + ShowProgramNumber(kinds[kind], value);
        }

        // The place as a client can send it again.
        private string WriteReference(in BreakpointPlace place)
        {
            string text = OwnReferencePrefix;
            if (place.Space == DapDataAddressSpace.Physical) text += "phys:";
            else if (place.Space == DapDataAddressSpace.ISpace) text += "ispace:";
            text += "0x" + place.Address.ToString("X");
            if (place.Level >= 0) text += "@" + place.Level.ToString(CultureInfo.InvariantCulture);
            string? program = WriteProgram(place.ProgramKind, place.Program);
            return program == null ? text : text + "#" + program;
        }

        // Writes the place into an answer: the reference and each part on its own.
        private void DescribePlace(Breakpoint line, in BreakpointPlace place)
        {
            line.InstructionReference = WriteReference(in place);
            line.Offset = 0;
            line.AddressSpace = place.Space;
            line.Pil = place.Level >= 0 ? (sbyte)place.Level : null;
            line.Processor = ShownProcessorName;
            line.Program = WriteProgram(place.ProgramKind, place.Program);
        }

        // Whether the program a break point is bound to runs now. Asked only when the address fits.
        private bool ProgramRunsNow(int kind, ulong value)
        {
            return kind < 0 || (_debugCpu!.TryGetDebuggerProgram(kind, out ulong now) && now == value);
        }

        private bool LevelRunsNow(int level)
        {
            return level < 0 || (_machine is IMachineDataBreakpoints levels && levels.CurrentDebugLevel == level);
        }

        // Holds the instruction about to run against the break points that need more than its address. A few
        // at most, so they are gone through one by one; the address is translated once, and only when the
        // bits below every page size fit.
        private bool BoundBreakpointStops(BoundBreakpoint[] bound, uint pc)
        {
            _boundHits = null;
            List<int>? hits = null;
            bool asked = false;
            bool mapped = false;
            uint physical = 0;
            for (int i = 0; i < bound.Length; i++)
            {
                BoundBreakpoint candidate = bound[i];
                ref readonly BreakpointPlace place = ref candidate.Place;
                if (place.Space == DapDataAddressSpace.Physical)
                {
                    if (((place.Address ^ pc) & BytesBelowEveryPageSize) != 0) continue;
                    if (!asked)
                    {
                        mapped = _debugCpu!.TryTranslateFetchForDebugger(pc, out physical);
                        asked = true;
                    }
                    if (!mapped || physical != place.Address) continue;
                }
                else if (place.Address != pc)
                {
                    continue;
                }
                if (!LevelRunsNow(place.Level) || !ProgramRunsNow(place.ProgramKind, place.Program)) continue;

                if (!candidate.Use.Enabled) continue;
                candidate.Use.NoteReached(_debugCpu!.TotalInstructionsExecuted);
                if (candidate.Check == null || CheckStops(candidate.Check)) (hits ??= new List<int>()).Add(candidate.Entry.Id);
            }
            if (hits == null) return false;
            _boundHitAddress = pc;
            _boundHits = hits.ToArray();
            return true;
        }

        // Asks the condition, the hit count and the message of a break point.
        private bool CheckStops(DapBreakpointCheck check)
        {
            if (!check.ShouldStop(this)) return false;
            // A break point with a log message writes its line and lets the machine run on.
            // One whose condition could not be worked out stops all the same, and says why.
            if (check.LogMessage != null && check.LastProblem.Length == 0)
            {
                EmitBreakpointLog(check.LogMessage);
                return false;
            }
            _conditionProblem = check.LastProblem;
            return true;
        }

        // The numbers of the break points that made the stop at this address, or null when only the plain
        // one can have.
        private List<int>? TakeBoundHits(uint address)
        {
            int[]? stopped = _boundHits;
            if (stopped == null) return null;
            List<int>? hits = null;
            if (_boundHitAddress == address)
            {
                hits = new List<int>(stopped.Length + 1);
                if (_plainHitToo && _breakpoints.GetId(address) > 0) hits.Add(_breakpoints.GetId(address));
                hits.AddRange(stopped);
            }
            _boundHits = null;
            return hits;
        }

        // Where a break point on memory goes, from its text and its fields. The same text gives the same
        // answer, so a list can describe a break point from what was sent.
        private bool TryReadDataPlace(DataBreakpoint wanted, out DataPlace place, out string problem)
        {
            place = default;
            place.Kind = NoProgram;
            if (!BreakpointReference.TryParse(wanted.DataId, allowRange: true, out BreakpointReference written))
            {
                problem = "Bad dataId: " + wanted.DataId;
                return false;
            }
            if (TryReadChip(written.Processor, wanted.Processor, out place.Chip))
            {
                // A chip has no page table and runs no program.
                if ((written.Space ?? wanted.AddressSpace) != DapDataAddressSpace.Physical || written.Level >= 0 || wanted.Pil >= 0
                    || !string.IsNullOrEmpty(written.Program) || !string.IsNullOrEmpty(wanted.Program))
                {
                    problem = "A chip puts addresses on the bus itself: write 'phys:' and the address, without a level or a program: " + wanted.DataId;
                    return false;
                }
            }
            else if (!IsThisProcessor(written.Processor, wanted.Processor, out problem))
            {
                IReadOnlyList<string> chips = ChipsHere;
                if (chips.Count > 0) problem += ". By themselves use the bus: " + string.Join(", ", chips);
                return false;
            }
            // The field is virtual when it is left out, so only another value can speak against the text.
            if (written.Space.HasValue && wanted.AddressSpace != DapDataAddressSpace.Virtual && written.Space != wanted.AddressSpace)
            {
                problem = SpacesDiffer(wanted.DataId);
                return false;
            }
            place.NamesProcessor = place.Chip == 0 && (!string.IsNullOrEmpty(written.Processor) || !string.IsNullOrEmpty(wanted.Processor));
            place.First = written.Address;
            place.Last = written.Last;
            place.Space = written.Space ?? wanted.AddressSpace;
            if (!TryReadProgramAndLevel(written.Level, wanted.Pil, written.Program, wanted.Program, out int level, out place.Kind, out place.Program, out problem)) return false;
            place.Level = (sbyte)level;
            return true;
        }

        // In the place of the processor's name can stand a chip that reads or writes memory by itself, or "any" for
        // everything on the bus. Without a name the processor alone counts: a video chip reads memory all the time.
        private const int AnyoneOnTheBus = -1;
        private const string AnyoneName = "any";

        // The chips on the bus this session watches, see RefreshBusWatch.
        private IReadOnlyList<string> ChipsHere => (_secondaryCpu ? _debugCpu?.Bus : _machine?.Bus)?.ChipsOnBus ?? Array.Empty<string>();

        // False when the name is not of that kind; the number is then 0, the processor.
        private bool TryReadChip(string? written, string? field, out int chip)
        {
            chip = 0;
            string? name = string.IsNullOrEmpty(written) ? field : written;
            if (string.IsNullOrEmpty(name)) return false;
            // Two names that differ are refused with the processors.
            if (!string.IsNullOrEmpty(written) && !string.IsNullOrEmpty(field) && !SameName(written, field)) return false;
            if (SameName(name, AnyoneName))
            {
                chip = AnyoneOnTheBus;
                return true;
            }
            IReadOnlyList<string> chips = ChipsHere;
            for (int i = 0; i < chips.Count && chip == 0; i++)
            {
                if (SameName(name, chips[i])) chip = i + 1;
            }
            return chip != 0;
        }

        // Says in an answer what a data break point is bound to. One on a register, an I/O port or a change
        // of level has no address space and no program.
        private void DescribeDataPlace(Breakpoint line, DataBreakpoint? sent)
        {
            line.Processor = ShownProcessorName;
            if (sent == null || !IsOnMemory(sent.DataId) || !TryReadDataPlace(sent, out DataPlace place, out _)) return;
            if (place.Chip == AnyoneOnTheBus) line.Processor = AnyoneName;
            else if (place.Chip > 0) line.Processor = ChipsHere[place.Chip - 1];
            line.AddressSpace = place.Space;
            line.Pil = place.Level >= 0 ? place.Level : null;
            line.Program = WriteProgram(place.Kind, place.Program);
        }

        private static bool IsOnMemory(string? dataId)
        {
            _ = BreakpointReference.TakeProcessor(dataId, out string rest);
            return !IsRegisterWatchDataId(rest)
                && !rest.StartsWith(LevelChangeDataIdPrefix, StringComparison.OrdinalIgnoreCase)
                && !rest.StartsWith(IoDataIdPrefix, StringComparison.OrdinalIgnoreCase);
        }

        // A break point on a register, an I/O port or a change of level: the processor name comes off, and
        // anything it cannot be bound to is refused.
        private bool TryTakeOffProcessor(DataBreakpoint wanted, out DataBreakpoint plain, out string problem)
        {
            plain = wanted;
            string? name = BreakpointReference.TakeProcessor(wanted.DataId, out string rest);
            if (!IsThisProcessor(name, wanted.Processor, out problem)) return false;
            if (!string.IsNullOrEmpty(wanted.Program) || rest.Contains('#'))
            {
                problem = "Only a breakpoint on memory or on an instruction can be bound to a program: " + wanted.DataId;
                return false;
            }
            if (name == null) return true;
            plain = new DataBreakpoint
            {
                DataId = rest,
                Condition = wanted.Condition,
                HitCondition = wanted.HitCondition,
                LogMessage = wanted.LogMessage,
            };
            if (wanted.HasAccessType) plain.AccessType = wanted.AccessType;
            return true;
        }

        private struct DataPlace
        {
            public uint First;
            public uint Last;
            public DapDataAddressSpace Space;
            public sbyte Level;
            public int Kind;
            public ulong Program;
            public bool NamesProcessor;
            public int Chip;
        }
    }
}
