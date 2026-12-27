//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.CPU.ND500.Tests.Validation
{
    /// <summary>
    /// What the ND-500 Reference Manual says each instruction can trap on.
    /// </summary>
    /// <remarks>
    /// GENERATED from the manual text embedded in the nd500x instruction YAMLs
    /// (docs/instructions/yaml/*.yaml, manual_reference.content). Every entry
    /// carries ND's own "Trap conditions:" line verbatim in <see cref="TrapConditionEntry.ManualLine"/>,
    /// so the mapping below can always be checked against the source words.
    ///
    /// This is the reference the corpus measures itself against: a condition ND
    /// documents for an instruction, with no test case that provokes it, is a
    /// coverage hole - and that is exactly the shape of every wrong-trap bug
    /// found so far (a trap raised with the wrong bit, or not raised at all, in
    /// a case nothing ever exercised).
    ///
    /// Two deliberate non-mappings:
    ///
    ///   "Addressing traps" is a FAMILY, not one bit - ATF(21)/ATR(22)/ATW(23)
    ///   plus PRT(29) and PGF(38) depending on how the access failed. It is
    ///   recorded as ADDRESSING with bit -1 rather than collapsed to a guess.
    ///
    ///   Any manual phrase that does not resolve to exactly one condition is
    ///   left in <see cref="TrapConditionEntry.UnmappedText"/> for adjudication
    ///   instead of being dropped silently.
    /// </remarks>
    public static class TrapConditionSpec
    {
        /// <summary>One documented trap condition: ND's name for it and its ST bit.</summary>
        public struct DocumentedCondition
        {
            /// <summary>ND-500 condition abbreviation, e.g. "DZ", or "ADDRESSING" for the family.</summary>
            public string Name;
            /// <summary>Status bit number (ST1 0..31, ST2 32..41), or -1 for the ADDRESSING family.</summary>
            public int Bit;
            public DocumentedCondition(string name, int bit) { Name = name; Bit = bit; }
        }

        /// <summary>Everything the manual documents about one instruction's traps.</summary>
        public class TrapConditionEntry
        {
            /// <summary>Mnemonic as the instruction YAML declares it (e.g. "/" for Divide).</summary>
            public string Mnemonic;
            /// <summary>YAML file base name, i.e. ND's function name (e.g. "divide").</summary>
            public string Function;
            /// <summary>ND's "Trap conditions:" line, verbatim.</summary>
            public string ManualLine;
            /// <summary>Conditions parsed out of <see cref="ManualLine"/>.</summary>
            public DocumentedCondition[] Conditions;
            /// <summary>Manual text that did not resolve to one condition; "" when all of it did.</summary>
            public string UnmappedText;
        }

        private static readonly Dictionary<string, TrapConditionEntry> _byMnemonic =
            new Dictionary<string, TrapConditionEntry>(System.StringComparer.OrdinalIgnoreCase);

        /// <summary>Documented trap conditions keyed by mnemonic.</summary>
        public static Dictionary<string, TrapConditionEntry> ByMnemonic { get { return _byMnemonic; } }

        static TrapConditionSpec()
        {
            // acos (acos): Addressing traps, Invalid operation (IVO)
            Add("acos", "acos", "Addressing traps, Invalid operation (IVO)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IVO", 11) },
                "");
            // + (add): 
            Add("+", "add", "",
                new DocumentedCondition[] {  },
                "");
            // add2 (add2): - Addressing traps - Integer overflow (O) - Floating overflow (FO) - Floating underflow (FU)
            Add("add2", "add2", "- Addressing traps - Integer overflow (O) - Floating overflow (FO) - Floating underflow (FU)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("FO", 14), new DocumentedCondition("FU", 13), new DocumentedCondition("O", 9) },
                "");
            // addc (addc): Addressing traps, Integer overflow (0)
            Add("addc", "addc", "Addressing traps, Integer overflow (0)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("O", 9) },
                "");
            // alog (alog): Addressing traps, Invalid operation (IVO)
            Add("alog", "alog", "Addressing traps, Invalid operation (IVO)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IVO", 11) },
                "");
            // alog10 (alog10): Addressing traps, Invalid operation (IVO)
            Add("alog10", "alog10", "Addressing traps, Invalid operation (IVO)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IVO", 11) },
                "");
            // alog2 (alog2): Addressing traps, Invalid operation (IVO)
            Add("alog2", "alog2", "Addressing traps, Invalid operation (IVO)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IVO", 11) },
                "");
            // and (and): Addressing traps
            Add("and", "and", "Addressing traps",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1) },
                "");
            // asin (asin): Addressing traps, Invalid operation (IVO)
            Add("asin", "asin", "Addressing traps, Invalid operation (IVO)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IVO", 11) },
                "");
            // r:= (assignrecordregto): Addressing traps
            Add("r:=", "assignrecordregto", "Addressing traps",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1) },
                "");
            // := (assignto): Addressing traps, Illegal operand value (IOV)
            Add(":=", "assignto", "Addressing traps, Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16) },
                "");
            // r=: (assigntorecordreg): Addressing traps
            Add("r=:", "assigntorecordreg", "Addressing traps",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1) },
                "");
            // atan (atan): Addressing traps
            Add("atan", "atan", "Addressing traps",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1) },
                "");
            // atan2 (atan2): Addressing traps, Invalid operation (IVO)
            Add("atan2", "atan2", "Addressing traps, Invalid operation (IVO)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IVO", 11) },
                "");
            // axi (axi): Addressing traps, Floating overflow (FO), Floating underflow (FU), Illegal operand value (IOV)
            Add("axi", "axi", "Addressing traps, Floating overflow (FO), Floating underflow (FU), Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("FO", 14), new DocumentedCondition("FU", 13), new DocumentedCondition("IOV", 16) },
                "");
            // bladdr (bladdr): Addressing traps
            Add("bladdr", "bladdr", "Addressing traps",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1) },
                "");
            // bmove (bmove): Addressing traps
            Add("bmove", "bmove", "Addressing traps",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1) },
                "");
            // bp (bp): Breakpoint instruction trap (BPT), Illegal instruction code (IIC)
            Add("bp", "bp", "Breakpoint instruction trap (BPT), Illegal instruction code (IIC)",
                new DocumentedCondition[] { new DocumentedCondition("BPT", 20), new DocumentedCondition("IIC", 33) },
                "");
            // byconr (byconr): Addressing traps, Floating overflow (F0), Integer overflow (O)
            Add("byconr", "byconr", "Addressing traps, Floating overflow (F0), Integer overflow (O)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("FO", 14), new DocumentedCondition("O", 9) },
                "");
            // cad:= (cadset): Addressing traps, Illegal operand value (IOV)
            Add("cad:=", "cadset", "Addressing traps, Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16) },
                "");
            // call (call): Addressing traps, Call trap (CT), Illegal operand specifier (IOS), Instruction sequence error (ISE)
            Add("call", "call", "Addressing traps, Call trap (CT), Illegal operand specifier (IOS), Instruction sequence error (ISE)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOS", 34), new DocumentedCondition("CT", 19), new DocumentedCondition("ISE", 35) },
                "");
            // callg (callg): Addressing traps, Call trap (CT), Illegal operand specifier (IOS), Instruction sequence error (ISE)
            Add("callg", "callg", "Addressing traps, Call trap (CT), Illegal operand specifier (IOS), Instruction sequence error (ISE)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOS", 34), new DocumentedCondition("CT", 19), new DocumentedCondition("ISE", 35) },
                "");
            // chain (chain): Addressing traps, Illegal operand value (IOV)
            Add("chain", "chain", "Addressing traps, Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16) },
                "");
            // cind (cind): Addressing traps, Integer overflow (0), Illegal index (IX)
            Add("cind", "cind", "Addressing traps, Integer overflow (0), Illegal index (IX)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("O", 9), new DocumentedCondition("IX", 26) },
                "");
            // clebi (clebi): Addressing traps, Illegal operand value (IOV)
            Add("clebi", "clebi", "Addressing traps, Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16) },
                "");
            // clrk (clrk): None
            Add("clrk", "clrk", "None",
                new DocumentedCondition[] {  },
                "");
            // clte (clte): Addressing traps, Illegal operand value (IOV)
            Add("clte", "clte", "Addressing traps, Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16) },
                "");
            // comp2 (comp2): Addressing traps, Floating underflow (FU), Floating overflow (FO)
            Add("comp2", "comp2", "Addressing traps, Floating underflow (FU), Floating overflow (FO)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("FO", 14), new DocumentedCondition("FU", 13) },
                "");
            // cos (cos): Addressing traps, Invalid operation (IVO)
            Add("cos", "cos", "Addressing traps, Invalid operation (IVO)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IVO", 11) },
                "");
            // cpgu (cpgu): Illegal instruction code (IIC)
            Add("cpgu", "cpgu", "Illegal instruction code (IIC)",
                new DocumentedCondition[] { new DocumentedCondition("IIC", 33) },
                "");
            // cwip (cwip): Illegal instruction code (IIC)
            Add("cwip", "cwip", "Illegal instruction code (IIC)",
                new DocumentedCondition[] { new DocumentedCondition("IIC", 33) },
                "");
            // dcc (dcc): None
            Add("dcc", "dcc", "None",
                new DocumentedCondition[] {  },
                "");
            // dctsb (dctsb): Illegal instruction code (IIC)
            Add("dctsb", "dctsb", "Illegal instruction code (IIC)",
                new DocumentedCondition[] { new DocumentedCondition("IIC", 33) },
                "");
            // ddirt (ddirt): None
            Add("ddirt", "ddirt", "None",
                new DocumentedCondition[] {  },
                "");
            // decr (decr): Addressing traps, Integer overflow (0)
            Add("decr", "decr", "Addressing traps, Integer overflow (0)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("O", 9) },
                "");
            // div2 (div2): Addressing traps, Integer overflow (O), Floating overflow (FO), Floating underflow (FU), Divide by zero (DZ)
            Add("div2", "div2", "Addressing traps, Integer overflow (O), Floating overflow (FO), Floating underflow (FU), Divide by zero (DZ)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("FO", 14), new DocumentedCondition("FU", 13), new DocumentedCondition("DZ", 12), new DocumentedCondition("O", 9) },
                "");
            // div3 (div3): Addressing traps, Integer overflow (O), Floating overflow (F0), Floating underflow (FU), Divide by zero (DZ)
            Add("div3", "div3", "Addressing traps, Integer overflow (O), Floating overflow (F0), Floating underflow (FU), Divide by zero (DZ)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("FO", 14), new DocumentedCondition("FU", 13), new DocumentedCondition("DZ", 12), new DocumentedCondition("O", 9) },
                "");
            // / (divide): Addressing traps, Integer overflow (O), Floating overflow (FO), Floating underflow (FU), Divide by zero (DZ)
            Add("/", "divide", "Addressing traps, Integer overflow (O), Floating overflow (FO), Floating underflow (FU), Divide by zero (DZ)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("FO", 14), new DocumentedCondition("FU", 13), new DocumentedCondition("DZ", 12), new DocumentedCondition("O", 9) },
                "");
            // dmof (dmof): Illegal instruction code (IIC)
            Add("dmof", "dmof", "Illegal instruction code (IIC)",
                new DocumentedCondition[] { new DocumentedCondition("IIC", 33) },
                "");
            // dmon (dmon): Illegal instruction code (IIC)
            Add("dmon", "dmon", "Illegal instruction code (IIC)",
                new DocumentedCondition[] { new DocumentedCondition("IIC", 33) },
                "");
            // e1:= (e1set): Addressing traps, Illegal operand value (IOV)
            Add("e1:=", "e1set", "Addressing traps, Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16) },
                "");
            // e2:= (e2set): Addressing traps, Illegal operand value (IOV)
            Add("e2:=", "e2set", "Addressing traps, Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16) },
                "");
            // entm (entm): Addressing traps, Instruction sequence error (ISE), Stack overflow (STO)
            Add("entm", "entm", "Addressing traps, Instruction sequence error (ISE), Stack overflow (STO)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("STO", 27), new DocumentedCondition("ISE", 35) },
                "");
            // ents (ents): Addressing traps, Stack overflow (STO), Instruction sequence error (ISE)
            Add("ents", "ents", "Addressing traps, Stack overflow (STO), Instruction sequence error (ISE)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("STO", 27), new DocumentedCondition("ISE", 35) },
                "");
            // entt (entt): Addressing traps, Instruction sequence error (ISE)
            Add("entt", "entt", "Addressing traps, Instruction sequence error (ISE)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("ISE", 35) },
                "");
            // exp (exp): Addressing traps, Invalid operation (IVO)
            Add("exp", "exp", "Addressing traps, Invalid operation (IVO)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IVO", 11) },
                "");
            // fconr (fconr): Addressing traps, Floating overflow (F0), Integer overflow (O)
            Add("fconr", "fconr", "Addressing traps, Floating overflow (F0), Integer overflow (O)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("FO", 14), new DocumentedCondition("O", 9) },
                "");
            // freeb (freeb): Addressing traps
            Add("freeb", "freeb", "Addressing traps",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1) },
                "");
            // getb (getb): Addressing traps, Stack overflow (STO)
            Add("getb", "getb", "Addressing traps, Stack overflow (STO)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("STO", 27) },
                "");
            // getbf (getbf): Addressing traps, Illegal operand value (IOV)
            Add("getbf", "getbf", "Addressing traps, Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16) },
                "");
            // getbi (getbi): Addressing traps, Illegal operand value (IOV)
            Add("getbi", "getbi", "Addressing traps, Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16) },
                "");
            // go (go): Addressing traps, Branch trap (BT)
            Add("go", "go", "Addressing traps, Branch trap (BT)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("BT", 18) },
                "");
            // hconr (hconr): Addressing traps, Floating overflow (F0), Integer overflow (O)
            Add("hconr", "hconr", "Addressing traps, Floating overflow (F0), Integer overflow (O)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("FO", 14), new DocumentedCondition("O", 9) },
                "");
            // hl:= (hlset): Addressing traps, Illegal operand value (IOV)
            Add("hl:=", "hlset", "Addressing traps, Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16) },
                "");
            // if=go (ifequalgo): Addressing traps, Branch trap (BT), Illegal operand value (IOV)
            Add("if=go", "ifequalgo", "Addressing traps, Branch trap (BT), Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16), new DocumentedCondition("BT", 18) },
                "");
            // if>=go (ifgreaterequalgo): Addressing traps, Branch trap (BT), Illegal operand value (IOV)
            Add("if>=go", "ifgreaterequalgo", "Addressing traps, Branch trap (BT), Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16), new DocumentedCondition("BT", 18) },
                "");
            // if>go (ifgreaterthango): Addressing traps, Branch trap (BT), Illegal operand value (IOV)
            Add("if>go", "ifgreaterthango", "Addressing traps, Branch trap (BT), Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16), new DocumentedCondition("BT", 18) },
                "");
            // if-kgo (ifkeygo): Addressing traps, Branch trap (BT), Illegal operand value (IOV)
            Add("if-kgo", "ifkeygo", "Addressing traps, Branch trap (BT), Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16), new DocumentedCondition("BT", 18) },
                "");
            // ifkgo (ifkgo): Addressing traps, Branch trap (BT), Illegal operand value (IOV)
            Add("ifkgo", "ifkgo", "Addressing traps, Branch trap (BT), Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16), new DocumentedCondition("BT", 18) },
                "");
            // ifkret (ifkret): Addressing traps, Branch trap (BT), Illegal operand value (IOV)
            Add("ifkret", "ifkret", "Addressing traps, Branch trap (BT), Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16), new DocumentedCondition("BT", 18) },
                "");
            // if<=go (iflessequalgo): Addressing traps, Branch trap (BT), Illegal operand value (IOV)
            Add("if<=go", "iflessequalgo", "Addressing traps, Branch trap (BT), Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16), new DocumentedCondition("BT", 18) },
                "");
            // if<go (iflessthango): Addressing traps, Branch trap (BT), Illegal operand value (IOV)
            Add("if<go", "iflessthango", "Addressing traps, Branch trap (BT), Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16), new DocumentedCondition("BT", 18) },
                "");
            // if><go (ifnotequalgo): Addressing traps, Branch trap (BT), Illegal operand value (IOV)
            Add("if><go", "ifnotequalgo", "Addressing traps, Branch trap (BT), Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16), new DocumentedCondition("BT", 18) },
                "");
            // if-stgo (ifstackgo): Addressing traps, Branch trap (BT), Illegal operand value (IOV)
            Add("if-stgo", "ifstackgo", "Addressing traps, Branch trap (BT), Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16), new DocumentedCondition("BT", 18) },
                "");
            // ifstgo (ifstgo): Addressing traps, Branch trap (BT), Illegal operand value (IOV)
            Add("ifstgo", "ifstgo", "Addressing traps, Branch trap (BT), Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16), new DocumentedCondition("BT", 18) },
                "");
            // if>>=go (ifunsignedgreaterequalgo): Addressing traps, Branch trap (BT), Illegal operand value (IOV)
            Add("if>>=go", "ifunsignedgreaterequalgo", "Addressing traps, Branch trap (BT), Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16), new DocumentedCondition("BT", 18) },
                "");
            // if>>go (ifunsignedgreatergo): Addressing traps, Branch trap (BT), Illegal operand value (IOV)
            Add("if>>go", "ifunsignedgreatergo", "Addressing traps, Branch trap (BT), Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16), new DocumentedCondition("BT", 18) },
                "");
            // if<<=go (ifunsignedlessequalgo): Addressing traps, Branch trap (BT), Illegal operand value (IOV)
            Add("if<<=go", "ifunsignedlessequalgo", "Addressing traps, Branch trap (BT), Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16), new DocumentedCondition("BT", 18) },
                "");
            // if<<go (ifunsignedlessgo): Addressing traps, Branch trap (BT), Illegal operand value (IOV)
            Add("if<<go", "ifunsignedlessgo", "Addressing traps, Branch trap (BT), Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16), new DocumentedCondition("BT", 18) },
                "");
            // incr (incr): Addressing traps, Integer overflow (0)
            Add("incr", "incr", "Addressing traps, Integer overflow (0)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("O", 9) },
                "");
            // init (init): Addressing traps, Stack overflow (STO)
            Add("init", "init", "Addressing traps, Stack overflow (STO)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("STO", 27) },
                "");
            // int (int): Addressing traps
            Add("int", "int", "Addressing traps",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1) },
                "");
            // intr (intr): Addressing traps
            Add("intr", "intr", "Addressing traps",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1) },
                "");
            // inv (inv): None
            Add("inv", "inv", "None",
                new DocumentedCondition[] {  },
                "");
            // invc (invc): Integer overflow (O)
            Add("invc", "invc", "Integer overflow (O)",
                new DocumentedCondition[] { new DocumentedCondition("O", 9) },
                "");
            // ixi (ixi): Addressing traps, Illegal operand value (IOV), Integer overflow (0)
            Add("ixi", "ixi", "Addressing traps, Illegal operand value (IOV), Integer overflow (0)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("O", 9), new DocumentedCondition("IOV", 16) },
                "");
            // jumpg (jumpg): Addressing traps, Branch trap (BT), Illegal operand specifier (IOS)
            Add("jumpg", "jumpg", "Addressing traps, Branch trap (BT), Illegal operand specifier (IOS)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOS", 34), new DocumentedCondition("BT", 18) },
                "");
            // jumps (jumps): None
            Add("jumps", "jumps", "None",
                new DocumentedCondition[] {  },
                "");
            // laddr (laddr): Addressing traps
            Add("laddr", "laddr", "Addressing traps",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1) },
                "");
            // lind (lind): Addressing traps, Illegal index (IX)
            Add("lind", "lind", "Addressing traps, Illegal index (IX)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IX", 26) },
                "");
            // ll:= (llset): Addressing traps, Illegal operand value (IOV)
            Add("ll:=", "llset", "Addressing traps, Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16) },
                "");
            // l:= (lset): Addressing traps, Illegal operand value (IOV)
            Add("l:=", "lset", "Addressing traps, Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16) },
                "");
            // move (move): Addressing traps
            Add("move", "move", "Addressing traps",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1) },
                "");
            // mul2 (mul2): Addressing traps, Integer overflow (O), Floating overflow (FO), Floating underflow (FU)
            Add("mul2", "mul2", "Addressing traps, Integer overflow (O), Floating overflow (FO), Floating underflow (FU)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("FO", 14), new DocumentedCondition("FU", 13), new DocumentedCondition("O", 9) },
                "");
            // mul4 (mul4): Addressing traps, Integer overflow (0)
            Add("mul4", "mul4", "Addressing traps, Integer overflow (0)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("O", 9) },
                "");
            // mulad (mulad): Addressing traps, Integer overflow (O), Floating overflow (FO), Floating underflow (FU)
            Add("mulad", "mulad", "Addressing traps, Integer overflow (O), Floating overflow (FO), Floating underflow (FU)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("FO", 14), new DocumentedCondition("FU", 13), new DocumentedCondition("O", 9) },
                "");
            // * (multiply): Addressing traps, Integer overflow (O), Floating overflow (FO), Floating underflow (FU)
            Add("*", "multiply", "Addressing traps, Integer overflow (O), Floating overflow (FO), Floating underflow (FU)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("FO", 14), new DocumentedCondition("FU", 13), new DocumentedCondition("O", 9) },
                "");
            // neg (neg): Integer overflow (0)
            Add("neg", "neg", "Integer overflow (0)",
                new DocumentedCondition[] { new DocumentedCondition("O", 9) },
                "");
            // noop (noop): None
            Add("noop", "noop", "None",
                new DocumentedCondition[] {  },
                "");
            // ote1:= (ote1set): Addressing traps, Illegal operand value (IOV)
            Add("ote1:=", "ote1set", "Addressing traps, Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16) },
                "");
            // ote2:= (ote2set): Addressing traps, Illegal operand value (IOV)
            Add("ote2:=", "ote2set", "Addressing traps, Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16) },
                "");
            // padd (padd): Addressing traps, BCD overflow (BO), Invalid operation (IVO)
            Add("padd", "padd", "Addressing traps, BCD overflow (BO), Invalid operation (IVO)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IVO", 11), new DocumentedCondition("BO", 15) },
                "");
            // paddr (paddr): Addressing traps, BCD overflow (BO), Invalid operation (IVO)
            Add("paddr", "paddr", "Addressing traps, BCD overflow (BO), Invalid operation (IVO)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IVO", 11), new DocumentedCondition("BO", 15) },
                "");
            // pcc (pcc): None
            Add("pcc", "pcc", "None",
                new DocumentedCondition[] {  },
                "");
            // pcomp (pcomp): Addressing traps, Invalid operation (IVO)
            Add("pcomp", "pcomp", "Addressing traps, Invalid operation (IVO)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IVO", 11) },
                "");
            // pctsb (pctsb): Illegal instruction code (IIC)
            Add("pctsb", "pctsb", "Illegal instruction code (IIC)",
                new DocumentedCondition[] { new DocumentedCondition("IIC", 33) },
                "");
            // pmof (pmof): Illegal instruction code (IIC)
            Add("pmof", "pmof", "Illegal instruction code (IIC)",
                new DocumentedCondition[] { new DocumentedCondition("IIC", 33) },
                "");
            // pmon (pmon): Illegal instruction code (IIC)
            Add("pmon", "pmon", "Illegal instruction code (IIC)",
                new DocumentedCondition[] { new DocumentedCondition("IIC", 33) },
                "");
            // pmpy (pmpy): Addressing traps, BCD overflow (BO), Invalid operation (IVO)
            Add("pmpy", "pmpy", "Addressing traps, BCD overflow (BO), Invalid operation (IVO)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IVO", 11), new DocumentedCondition("BO", 15) },
                "");
            // pmpyr (pmpyr): Addressing traps, BCD overflow (BO), Invalid operation (IVO)
            Add("pmpyr", "pmpyr", "Addressing traps, BCD overflow (BO), Invalid operation (IVO)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IVO", 11), new DocumentedCondition("BO", 15) },
                "");
            // poly (poly): Addressing traps, Floating overflow (FO), Floating underflow (FU), Illegal operand specifier (IOS)
            Add("poly", "poly", "Addressing traps, Floating overflow (FO), Floating underflow (FU), Illegal operand specifier (IOS)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("FO", 14), new DocumentedCondition("FU", 13), new DocumentedCondition("IOS", 34) },
                "");
            // ppack (ppack): Addressing traps, BCD overflow (BO), Invalid operation (IVO)
            Add("ppack", "ppack", "Addressing traps, BCD overflow (BO), Invalid operation (IVO)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IVO", 11), new DocumentedCondition("BO", 15) },
                "");
            // ppackr (ppackr): Addressing traps, BCD overflow (BO), Invalid operation (IVO)
            Add("ppackr", "ppackr", "Addressing traps, BCD overflow (BO), Invalid operation (IVO)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IVO", 11), new DocumentedCondition("BO", 15) },
                "");
            // pshift (pshift): Addressing traps, BCD overflow (BO), Invalid operation (IVO)
            Add("pshift", "pshift", "Addressing traps, BCD overflow (BO), Invalid operation (IVO)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IVO", 11), new DocumentedCondition("BO", 15) },
                "");
            // pshiftr (pshiftr): Addressing traps, BCD overflow (BO), Invalid operation (IVO)
            Add("pshiftr", "pshiftr", "Addressing traps, BCD overflow (BO), Invalid operation (IVO)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IVO", 11), new DocumentedCondition("BO", 15) },
                "");
            // ps:= (psset): Addressing traps, Illegal operand value (IOV)
            Add("ps:=", "psset", "Addressing traps, Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16) },
                "");
            // psum (psum): Addressing traps, Integer overflow (O), Floating overflow (F0), Floating underflow (FU)
            Add("psum", "psum", "Addressing traps, Integer overflow (O), Floating overflow (F0), Floating underflow (FU)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("FO", 14), new DocumentedCondition("FU", 13), new DocumentedCondition("O", 9) },
                "");
            // pupack (pupack): Addressing traps, BCD overflow (BO), Invalid operation (IVO)
            Add("pupack", "pupack", "Addressing traps, BCD overflow (BO), Invalid operation (IVO)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IVO", 11), new DocumentedCondition("BO", 15) },
                "");
            // pupackr (pupackr): Addressing traps, BCD overflow (BO), Invalid operation (IVO)
            Add("pupackr", "pupackr", "Addressing traps, BCD overflow (BO), Invalid operation (IVO)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IVO", 11), new DocumentedCondition("BO", 15) },
                "");
            // putbi (putbi): Addressing traps, Illegal operand value (IOV)
            Add("putbi", "putbi", "Addressing traps, Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16) },
                "");
            // pwconv (pwconv): Addressing traps, Integer overflow (O), Invalid operation (IVO)
            Add("pwconv", "pwconv", "Addressing traps, Integer overflow (O), Invalid operation (IVO)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IVO", 11), new DocumentedCondition("O", 9) },
                "");
            // rdus (rdus): Addressing traps, Illegal operand specifier (IOS)
            Add("rdus", "rdus", "Addressing traps, Illegal operand specifier (IOS)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOS", 34) },
                "");
            // rem (rem): Addressing traps, Floating overflow (FO), Floating underflow (FU), Divide by zero (DZ)
            Add("rem", "rem", "Addressing traps, Floating overflow (FO), Floating underflow (FU), Divide by zero (DZ)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("FO", 14), new DocumentedCondition("FU", 13), new DocumentedCondition("DZ", 12) },
                "");
            // riom (riom): Addressing traps, Illegal instruction code (IIC), Illegal operand value (IOV)
            Add("riom", "riom", "Addressing traps, Illegal instruction code (IIC), Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16), new DocumentedCondition("IIC", 33) },
                "");
            // rladdr (rladdr): Addressing traps
            Add("rladdr", "rladdr", "Addressing traps",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1) },
                "");
            // rpgu (rpgu): Illegal instruction code (IIC), Illegal operand value (IOV)
            Add("rpgu", "rpgu", "Illegal instruction code (IIC), Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("IOV", 16), new DocumentedCondition("IIC", 33) },
                "");
            // rwip (rwip): Addressing traps, Illegal instruction code (IIC)
            Add("rwip", "rwip", "Addressing traps, Illegal instruction code (IIC)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IIC", 33) },
                "");
            // set1 (set1): Addressing traps
            Add("set1", "set1", "Addressing traps",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1) },
                "");
            // setbi (setbi): Addressing traps, Illegal operand value (IOV)
            Add("setbi", "setbi", "Addressing traps, Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16) },
                "");
            // sete (sete): Addressing traps, Illegal operand value (IOV)
            Add("sete", "sete", "Addressing traps, Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16) },
                "");
            // setk (setk): None
            Add("setk", "setk", "None",
                new DocumentedCondition[] {  },
                "");
            // sha (sha): Addressing traps, Illegal operand value (IOV)
            Add("sha", "sha", "Addressing traps, Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16) },
                "");
            // shl (shl): Addressing traps, Illegal operand value (IOV)
            Add("shl", "shl", "Addressing traps, Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16) },
                "");
            // shr (shr): Addressing traps, Illegal operand value (IOV)
            Add("shr", "shr", "Addressing traps, Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16) },
                "");
            // sin (sin): Addressing traps, Invalid operation (IVO)
            Add("sin", "sin", "Addressing traps, Invalid operation (IVO)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IVO", 11) },
                "");
            // solo (solo): Disable process switch timeout (DT), Disable process switch error (DE)
            Add("solo", "solo", "Disable process switch timeout (DT), Disable process switch error (DE)",
                new DocumentedCondition[] { new DocumentedCondition("DT", 30), new DocumentedCondition("DE", 31) },
                "");
            // sqrt (sqrt): Addressing traps, Invalid operation (IVO)
            Add("sqrt", "sqrt", "Addressing traps, Invalid operation (IVO)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IVO", 11) },
                "");
            // st1:= (st1set): Addressing traps, Illegal operand value (IOV)
            Add("st1:=", "st1set", "Addressing traps, Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16) },
                "");
            // stz (stz): Addressing traps
            Add("stz", "stz", "Addressing traps",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1) },
                "");
            // subc (subc): Addressing traps, Integer overflow (0)
            Add("subc", "subc", "Addressing traps, Integer overflow (0)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("O", 9) },
                "");
            // - (subtract): Addressing traps, Integer overflow (O), Floating overflow (FO), Floating underflow (FU)
            Add("-", "subtract", "Addressing traps, Integer overflow (O), Floating overflow (FO), Floating underflow (FU)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("FO", 14), new DocumentedCondition("FU", 13), new DocumentedCondition("O", 9) },
                "");
            // swap (swap): Addressing traps
            Add("swap", "swap", "Addressing traps",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1) },
                "");
            // tan (tan): Addressing traps, Invalid operation (IVO)
            Add("tan", "tan", "Addressing traps, Invalid operation (IVO)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IVO", 11) },
                "");
            // test (test): Addressing traps, Illegal operand specifier (IOS)
            Add("test", "test", "Addressing traps, Illegal operand specifier (IOS)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOS", 34) },
                "");
            // tha:= (thaset): Addressing traps, Illegal operand value (IOV)
            Add("tha:=", "thaset", "Addressing traps, Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16) },
                "");
            // tos:= (tosset): Addressing traps, Illegal operand value (IOV)
            Add("tos:=", "tosset", "Addressing traps, Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOV", 16) },
                "");
            // tset (tset): Addressing traps, Illegal operand specifier (IOS)
            Add("tset", "tset", "Addressing traps, Illegal operand specifier (IOS)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("IOS", 34) },
                "");
            // tutti (tutti): Disable process switch timeout (DT), Disable process switch error (DE)
            Add("tutti", "tutti", "Disable process switch timeout (DT), Disable process switch error (DE)",
                new DocumentedCondition[] { new DocumentedCondition("DT", 30), new DocumentedCondition("DE", 31) },
                "");
            // udiv (udiv): Addressing traps, Divide by zero (DZ)
            Add("udiv", "udiv", "Addressing traps, Divide by zero (DZ)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("DZ", 12) },
                "");
            // umul (umul): Addressing traps, Integer overflow (O)
            Add("umul", "umul", "Addressing traps, Integer overflow (O)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("O", 9) },
                "");
            // wconr (wconr): Addressing traps, Floating overflow (F0), Integer overflow (O)
            Add("wconr", "wconr", "Addressing traps, Floating overflow (F0), Integer overflow (O)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("FO", 14), new DocumentedCondition("O", 9) },
                "");
            // wpconv (wpconv): Addressing traps, BCD overflow (BO)
            Add("wpconv", "wpconv", "Addressing traps, BCD overflow (BO)",
                new DocumentedCondition[] { new DocumentedCondition("ADDRESSING", -1), new DocumentedCondition("BO", 15) },
                "");
            // zpgu (zpgu): Illegal instruction code (IIC), Illegal operand value (IOV)
            Add("zpgu", "zpgu", "Illegal instruction code (IIC), Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("IOV", 16), new DocumentedCondition("IIC", 33) },
                "");
            // zwip (zwip): Illegal instruction code (IIC), Illegal operand value (IOV)
            Add("zwip", "zwip", "Illegal instruction code (IIC), Illegal operand value (IOV)",
                new DocumentedCondition[] { new DocumentedCondition("IOV", 16), new DocumentedCondition("IIC", 33) },
                "");
        }

        private static void Add(string mnemonic, string function, string manualLine,
                                DocumentedCondition[] conditions, string unmappedText)
        {
            _byMnemonic[mnemonic] = new TrapConditionEntry
            {
                Mnemonic = mnemonic,
                Function = function,
                ManualLine = manualLine,
                Conditions = conditions,
                UnmappedText = unmappedText
            };
        }
    }
}
