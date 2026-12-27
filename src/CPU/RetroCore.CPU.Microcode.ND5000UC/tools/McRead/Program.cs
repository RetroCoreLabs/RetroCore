//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// mcread — dump raw + decoded ND-5000 microwords from MICRO-5800-B30.DATA.
//
//   dotnet run --project tools\McRead -- 025703                 one word (address is OCTAL)
//   dotnet run --project tools\McRead -- 025702-025717          a range (inclusive, octal)
//   dotnet run --project tools\McRead -- --label EXPF           look a label up in the .LABE
//                                                               cross-reference (entry + refs)
//   ... [--data <path>] [--labe <path>]                         override the file locations
//
// WHY: the rendered MICRO-5800-B30.md listing MIS-RENDERS the overlapping MARG/ORCON/SARG/SCAL
// fields, and hand-reading the DATA file invites the octal-vs-hex radix trap (025522 octal is
// 0x2B52 — get it wrong and you dump a DIFFERENT routine that still looks plausible). This tool
// takes octal in, uses the same Microword decoder the CPU runs, and prints the overlay group
// from the RAW bits so there is nothing left to mis-read.

using System;
using System.IO;
using RetroCore.CPU.Microcode.ND5000UC;

internal static class Program
{
    private static int Main(string[] args)
    {
        string? dataPath = null;
        string? labePath = null;
        string? label = null;
        int rangeLo = -1, rangeHi = -1;

        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            if (a == "--data" && i + 1 < args.Length) { dataPath = args[++i]; }
            else if (a == "--labe" && i + 1 < args.Length) { labePath = args[++i]; }
            else if (a == "--label" && i + 1 < args.Length) { label = args[++i]; }
            else if (a == "--help" || a == "-h") { PrintUsage(); return 0; }
            else
            {
                // A bare argument is an OCTAL address or an inclusive OCTAL range lo-hi.
                int dash = a.IndexOf('-');
                try
                {
                    if (dash > 0)
                    {
                        rangeLo = Convert.ToInt32(a.Substring(0, dash), 8);
                        rangeHi = Convert.ToInt32(a.Substring(dash + 1), 8);
                    }
                    else
                    {
                        rangeLo = rangeHi = Convert.ToInt32(a, 8);
                    }
                }
                catch (FormatException)
                {
                    Console.Error.WriteLine($"'{a}' is not a valid OCTAL address (this tool takes octal only, on purpose).");
                    return 1;
                }
            }
        }

        dataPath ??= FindDefault("MICRO-5800-B30.DATA");
        labePath ??= FindDefault("MICRO-5800-B30.LABE");
        if (dataPath == null)
        {
            Console.Error.WriteLine("MICRO-5800-B30.DATA not found near the tool; pass --data <path>.");
            return 1;
        }

        ControlStore cs = new ControlStore();
        cs.LoadImage(dataPath);

        if (label != null)
        {
            if (labePath == null)
            {
                Console.Error.WriteLine("MICRO-5800-B30.LABE not found; pass --labe <path>.");
                return 1;
            }
            // .LABE format per line: LABEL <defaddr>* <refaddr> <refaddr>... (all octal).
            string[] lines = File.ReadAllLines(labePath);
            bool found = false;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].TrimEnd('\r');
                if (line.Length == 0) { continue; }
                if (!line.StartsWith(label, StringComparison.Ordinal)) { continue; }
                Console.WriteLine(line);
                found = true;
                // Dump the definition word (the token marked '*') so the lookup lands on code.
                string[] tok = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                for (int t = 1; t < tok.Length; t++)
                {
                    if (tok[t].EndsWith("*", StringComparison.Ordinal))
                    {
                        int def = Convert.ToInt32(tok[t].TrimEnd('*'), 8);
                        DumpWord(cs, def);
                    }
                }
            }
            if (!found) { Console.Error.WriteLine($"label '{label}' not found in {labePath}"); return 1; }
            return 0;
        }

        if (rangeLo < 0) { PrintUsage(); return 1; }
        for (int addr = rangeLo; addr <= rangeHi; addr++)
        {
            DumpWord(cs, addr);
        }
        return 0;
    }

    private static void DumpWord(ControlStore cs, int addr)
    {
        if (addr < 0 || addr >= ControlStore.WordCount)
        {
            Console.Error.WriteLine($"address 0o{Convert.ToString(addr, 8)} out of range (store is {ControlStore.WordCount} words)");
            return;
        }
        Microword w = new Microword(cs.Hi[addr], cs.Lo[addr]);

        Console.WriteLine($"@0{Convert.ToString(addr, 8)}  (dec {addr}, DATA byte offset 0x{addr * 16:X})");
        Console.WriteLine($"  raw hi={w.RawHi:X16} lo={w.RawLo:X16}");
        Console.WriteLine(
            "  " +
            $"ALU_T={Mn(MicroMnemonics.AluTrueAluValues, w.AluTrueOp)},{Mn(MicroMnemonics.AluTrueCarryValues, w.AluTrueCarry)} " +
            $"ALU_F={Mn(MicroMnemonics.AluFalseAluValues, w.AluFalseOp)},{Mn(MicroMnemonics.AluFalseCarryValues, w.AluFalseCarry)} " +
            $"C,ALU={w.CondAlu} EXUC={w.Exuc} " +
            $"Q={Mn(MicroMnemonics.QRegValues, w.QReg)} " +
            $"AAP=0x{w.AapCtrl:X2} " +
            $"TYP={Mn(MicroMnemonics.DatatypeValues, w.DataType)} " +
            $"TIMING={Mn(MicroMnemonics.TimingValues, w.Timing)}");
        Console.WriteLine(
            "  " +
            $"A={Mn(MicroMnemonics.AOpValues, w.AOp)} " +
            $"B={Mn(MicroMnemonics.BOpValues, w.BOp)} " +
            $"D={Mn(MicroMnemonics.DestValues, w.Dest)} " +
            $"ST={Mn(MicroMnemonics.StatusValues, w.Status)} " +
            $"IXADJ={w.IxcIncr} LCDECR={w.LcDecr} " +
            $"GET={Mn(MicroMnemonics.GetValues, w.Get)} " +
            $"MEMOP={Mn(MicroMnemonics.MemoryValues, w.MemOp)} EASAVE={Mn(MicroMnemonics.EaSaveValues, w.EaSave)} " +
            $"ADACT={Mn(MicroMnemonics.AdactValues, w.Adact)} AAPSYNC={w.AapSync}");
        Console.WriteLine(
            "  " +
            $"SEQ: C,SEQ={w.CondSeq} T=({w.SeqTrueType},{w.SeqTrueStack}) F=({w.SeqFalseType},{w.SeqFalseStack}) " +
            $"INVSEQ={w.InvSeq} CSAVE={w.CSave} TEST={Mn(MicroMnemonics.TestobjValues, w.TestObj)} " +
            $"TBC={Mn(MicroMnemonics.TbcValues, w.Tbc)} ADDR=0{Convert.ToString(w.AbsAddr, 8)}");
        // The OVERLAY GROUP — the fields the .md listing gets wrong. RAW values only; how they
        // read depends on the word (AB=MARG words: the AB/SCAL/ORCON bits ARE the MARG bits).
        Console.WriteLine(
            "  RAW-ONLY overlay (the .md mis-renders these): " +
            $"AA={w.Aa} AB={w.Ab} SCAL={w.Scal} ORCON=0x{w.Orcon:X2} " +
            $"MARG=0x{w.Marg:X2}({w.Marg}) SARG=0{Convert.ToString(w.Sarg, 8)}({w.Sarg}) LARG=0x{w.Larg:X8}");
    }

    /// <summary>Mnemonic for a field value, or the bare number when the table has none.</summary>
    private static string Mn(string?[] table, int v)
        => (v >= 0 && v < table.Length && table[v] != null) ? table[v]! : v.ToString();

    /// <summary>Walk up from the tool binary looking for tests\MC\<name>.</summary>
    private static string? FindDefault(string name)
    {
        DirectoryInfo? dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            string candidate = Path.Combine(dir.FullName, "tests", "MC", name);
            if (File.Exists(candidate)) { return candidate; }
            dir = dir.Parent;
        }
        return null;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("mcread <octal-addr | octal-lo-octal-hi | --label NAME> [--data <DATA>] [--labe <LABE>]");
        Console.WriteLine("Addresses are OCTAL. Overlay fields (ORCON/MARG/SARG/SCAL) print raw — never trust the .md for them.");
    }
}
