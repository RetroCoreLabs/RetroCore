//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using System.Text;

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// The addresses of the last microwords, oldest first.
    /// </summary>
    internal struct MicrowordPath
    {
        /// <summary>
        /// The most addresses a path holds.
        /// </summary>
        internal const int Size = 40;

        /// <summary>
        /// How many of <see cref="Address"/> are in use.
        /// </summary>
        internal int Count;

        /// <summary>
        /// The addresses.
        /// </summary>
        internal Addresses Address;

        /// <summary>
        /// Makes the text: octal numbers with a space between.
        /// </summary>
        /// <returns>
        /// The text.
        /// </returns>
        internal readonly string Text()
        {
            StringBuilder text = new StringBuilder();
            for (int i = 0; i < Count; i++)
            {
                if (i != 0)
                {
                    text.Append(' ');
                }

                text.Append(Convert.ToString(Address[i], 8));
            }

            return text.ToString();
        }

        /// <summary>
        /// The storage of the addresses.
        /// </summary>
        [InlineArray(Size)]
        internal struct Addresses
        {
            private ushort _first;
        }
    }

    /// <summary>
    /// P changed.
    /// </summary>
    internal struct ProgramCounterChange : ITraceRow
    {
        internal uint From;
        internal uint To;
        internal ushort Address;

        /// <inheritdoc/>
        public readonly string Text()
        {
            return $"P 0x{From:X8} -> 0x{To:X8} (seen entering CS {Convert.ToString(Address, 8)}B)";
        }
    }

    /// <summary>
    /// A word with AD,PC moved NPC to P.
    /// </summary>
    internal struct ProgramCounterMove : ITraceRow
    {
        internal uint From;
        internal uint To;
        internal ushort Address;

        /// <inheritdoc/>
        public readonly string Text()
        {
            return $"AD,PC at CS {Convert.ToString(Address, 8)}B: P 0x{From:X8} -> 0x{To:X8}";
        }
    }

    /// <summary>
    /// The registers at a word that saves or loads the registers of a process.
    /// </summary>
    internal struct ContextRow : ITraceRow
    {
        internal ushort Address;
        internal uint P;
        internal uint B;
        internal uint SavedP;
        internal uint Am36;
        internal uint Am37;
        internal uint Am20;
        internal uint Am22;
        internal uint Al23;
        internal uint Am23;
        internal uint Am25;
        internal uint Instruction;
        internal long Tick;
        internal bool HasPath;
        internal MicrowordPath Path;

        /// <inheritdoc/>
        public readonly string Text()
        {
            return $"CS {Convert.ToString(Address, 8)}B: P=0x{P:X8} B=0x{B:X8} SP=0x{SavedP:X8} "
                + $"AM#36=0x{Am36:X8} AM#37=0x{Am37:X8} "
                + $"AM#20=0x{Am20:X8} AM#22=0x{Am22:X8} "
                + $"AL#23={Al23} AM#23=0x{Am23:X8} AM#25=0x{Am25:X8} "
                + $"instr=0x{Instruction:X8} tick={Tick}"
                + (HasPath ? $" path=[{Path.Text()}]" : "");
        }
    }

    /// <summary>
    /// The registers at the word that tests bit 15 of the capability of a segment.
    /// </summary>
    internal struct CapabilityGateRow : ITraceRow
    {
        internal uint CapabilityAddress;
        internal uint Capability;
        internal uint CapabilityBase;
        internal uint Ilc;
        internal uint Domr;
        internal uint P;
        internal long Tick;

        /// <inheritdoc/>
        public readonly string Text()
        {
            return $"CS 012252B: capAddr(AM#31)=0x{CapabilityAddress:X8} cap(AM#34)=0x{Capability:X4} "
                + $"bit15={((Capability & 0x8000) != 0 ? "SET" : "clear")} "
                + $"capBase(AM#35)=0x{CapabilityBase:X8} ilc=0x{Ilc:X8} "
                + $"IDOMR=0x{Domr:X2} P=0x{P:X8} tick={Tick}";
        }
    }

    /// <summary>
    /// The registers at the words that decide where a stopped CALL starts again.
    /// </summary>
    internal struct CallRestartRow : ITraceRow
    {
        internal ushort Address;
        internal uint Am37;
        internal uint Am36;
        internal uint P;
        internal uint Instruction;
        internal long Tick;

        /// <inheritdoc/>
        public readonly string Text()
        {
            return $"CS {Convert.ToString(Address, 8)}B: AM#37=0x{Am37:X8} "
                + $"AM#36=0x{Am36:X8} P=0x{P:X8} "
                + $"instr=0x{Instruction:X8} tick={Tick}";
        }
    }

    /// <summary>
    /// What the old fetch unit holds for reading the arguments of a CALL again.
    /// </summary>
    internal struct ReparseState
    {
        internal bool Pending;
        internal uint Anchor;
        internal uint ArgumentsStart;
        internal bool Mode;
        internal int WalkCursor;
        internal int WalkCount;
        internal uint LastStart;

        /// <summary>
        /// Makes the text.
        /// </summary>
        /// <returns>
        /// The text.
        /// </returns>
        internal readonly string Text()
        {
            return $"pending={Pending} anchor={Anchor:X} argsStart={ArgumentsStart:X} "
                + $"mode={Mode} walk={WalkCursor}/{WalkCount} lastStartDp={LastStart:X}";
        }
    }

    /// <summary>
    /// A CALL wrote its return address to L.
    /// </summary>
    internal struct ReturnAddressRow : ITraceRow
    {
        internal uint P;
        internal ReparseState Reparse;
        internal long Tick;

        /// <inheritdoc/>
        public readonly string Text()
        {
            return $"L:=P at 002345B: P=0x{P:X8} anchor=0x{Reparse.Anchor:X8} "
                + (P == Reparse.Anchor ? "SHORT-BY-ONE " : "ok ")
                + $"[{Reparse.Text()}] tick={Tick}";
        }
    }

    /// <summary>
    /// The old fetch unit starts to read the arguments of a CALL again.
    /// </summary>
    internal struct ReparseRow : ITraceRow
    {
        internal ushort Address;
        internal ReparseState Reparse;
        internal uint P;
        internal ushort Entry;
        internal long Tick;

        /// <inheritdoc/>
        public readonly string Text()
        {
            return $"RE-PARSE entered at CS {Convert.ToString(Address, 8)}B: "
                + $"DP=anchor=0x{Reparse.Anchor:X8} argsStart=0x{Reparse.ArgumentsStart:X8} P was 0x{P:X8} "
                + $"walk={Reparse.WalkCursor}/{Reparse.WalkCount} entry={Convert.ToString(Entry, 8)}B tick={Tick}";
        }
    }

    /// <summary>
    /// The old fetch unit got or dropped an address where the arguments of a CALL can be read again.
    /// </summary>
    internal struct PendingRow : ITraceRow
    {
        internal int Process;           // the process whose state came back, or -1: a CALL was decoded
        internal bool Old;
        internal bool New;
        internal uint Anchor;
        internal uint P;
        internal long Tick;

        /// <inheritdoc/>
        public readonly string Text()
        {
            string site = Process < 0 ? "CallArgs-decode" : $"RestoreReparseState(proc {Process})";
            return $"{site}: pending {Old} -> {New} anchor=0x{Anchor:X8} P=0x{P:X8} tick={Tick}";
        }
    }

    /// <summary>
    /// Memory management refused an access.
    /// </summary>
    internal struct FaultRow : ITraceRow
    {
        internal bool InstructionSide;
        internal uint LogicalAddress;
        internal uint Cseg;
        internal uint Domr;
        internal uint Adom;
        internal uint Procc;
        internal uint Status;
        internal ushort Address;
        internal uint Instruction;
        internal int Opcode;
        internal uint B;
        internal MicrowordPath Path;

        /// <inheritdoc/>
        public readonly string Text()
        {
            return $"{(InstructionSide ? "IMM" : "DMM")} LADDR=0x{LogicalAddress:X8} "
                + $"CSEG=0x{Cseg:X} DOMR=0x{Domr:X} ADOM=0x{Adom:X} "
                + $"PROCC=0x{Procc:X} STS=0x{Status:X} "
                + $"CS={Convert.ToString(Address, 8)}B P=0x{Instruction:X8} "
                + $"opcode={Convert.ToString(Opcode, 8)}B B=0x{B:X8}"
                + $" path=[{Path.Text()}]";
        }
    }

    /// <summary>
    /// What happened to an entry of the translation buffer.
    /// </summary>
    internal enum TranslationEvent : byte
    {
        /// <summary>
        /// The microprogram showed an address, to find the entry.
        /// </summary>
        Probe,

        /// <summary>
        /// An access found no right entry.
        /// </summary>
        Fault,

        /// <summary>
        /// The microprogram wrote an entry.
        /// </summary>
        Write,
    }

    /// <summary>
    /// An event at the translation buffer, with the registers that give the entry and its tag.
    /// </summary>
    internal struct TranslationRow : ITraceRow
    {
        internal TranslationEvent Event;
        internal uint LogicalAddress;
        internal int Slot;
        internal uint Tag;
        internal bool Alternative;
        internal bool HeldValid;        // Fault: the entry was in use
        internal uint HeldTag;
        internal uint Cause;
        internal int HashedSlot;        // Write: the entry the address gives
        internal bool Sequential;
        internal ushort Page;
        internal uint Value;
        internal bool WritePermit;
        internal bool ParameterPermit;
        internal uint Procc;
        internal uint Domr;
        internal uint Adom;
        internal uint Cseg;
        internal uint Stsb;

        /// <inheritdoc/>
        public readonly string Text()
        {
            string registers = $"PROCC=0x{Procc:X2} DOMR=0x{Domr:X2} ADOM=0x{Adom:X2} "
                + $"CSEG=0x{Cseg:X2} STSB=0x{Stsb:X2} part={(((Procc & MmsChannel.ProccHx8) != 0) ? 1 : 0)}";
            return Event switch
            {
                TranslationEvent.Probe => $"PROBE la=0x{LogicalAddress:X8} slot={Slot} tag=0x{Tag:X8} alt={Alternative} " + registers,
                TranslationEvent.Fault => $"FAULT la=0x{LogicalAddress:X8} slot={Slot} tag=0x{Tag:X8} "
                    + $"held={(HeldValid ? $"0x{HeldTag:X8}" : "invalid")} "
                    + $"cause=0x{Cause:X} alt={Alternative} " + registers,
                _ => $"WRITE slot={Slot} (hashed={HashedSlot} seq={Sequential}) "
                    + $"tag=0x{Tag:X8} page=0x{Page:X4} "
                    + $"val=0x{Value:X8} wp={WritePermit} pp={ParameterPermit} " + registers,
            };
        }
    }
}
