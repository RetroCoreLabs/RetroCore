//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using RetroCore.Debugger.Abstractions;
using RetroCore.Machines.Base;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// A Motorola S-record file and an Intel HEX file go into every machine the app offers, with the program
    /// counter at the start the file names.
    /// </summary>
    /// <remarks>
    /// The machines are found as the app finds them. Each is built and not run. The program goes to the first of a
    /// few usual addresses where the machine has memory. A machine that has none there in the state it is
    /// switched on in must say so and must leave memory alone; those machines are named in the test.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public sealed class EveryMachineProgramFileTests
    {
        private static readonly byte[] Program = { 0x12, 0x34, 0x56, 0x78, 0x9A, 0xBC, 0xDE, 0xF0 };
        private static readonly uint[] Addresses = { 0x2000, 0x4000, 0x0400, 0x8000, 0x5900, 0x110100, 0xC01000, 0x80001000 };

        // These have no RAM a program can reach until their start-up program has set up the memory: the Suns their
        // page tables, the 486 board its chipset, and the Amiga 1200, 3000 and 4000 have their Kickstart ROM over the RAM.
        private static readonly string[] NeedStartUp =
        {
            "Amiga1200Machine", "Amiga3000Machine", "Amiga4000Machine", "PcAt486Cs4031Machine", "Sun2Machine", "Sun2Model50Machine", "Sun3Machine",
            "Sun4cIPCMachine", "Sun4cIPXMachine", "Sun4cMachine", "Sun4cSS1Machine", "Sun4cSS1PlusMachine",
        };

        [Test]
        public void SRecordAndIntelHex_GoIntoEveryMachine()
        {
            string folder = Path.Combine(Path.GetTempPath(), "RetroCoreProgramFiles-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            StringBuilder report = new StringBuilder();
            List<string> without = new List<string>();
            int loaded = 0;
            try
            {
                List<Type> types = EveryMachineStorageSlotGateTests.FindMachineTypes();
                Assert.That(types.Count, Is.GreaterThan(20), "the machine DLLs were not found next to the test");
                for (int i = 0; i < types.Count; i++)
                {
                    // A machine each: a load changes the machine the next one would meet.
                    bool hex = LoadIntoNew(types[i], folder, ".hex", report);
                    bool record = LoadIntoNew(types[i], folder, ".s19", report);
                    if (!hex || !record) without.Add(types[i].Name);
                    else loaded++;
                }
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
            TestContext.Out.WriteLine(report.ToString());
            TestContext.Out.WriteLine("loaded " + loaded + ", without: " + string.Join(", ", without));
            Assert.That(without, Is.EquivalentTo(NeedStartUp));
        }

        /// <summary>
        /// The Amiga 1200 takes the program once its Kickstart ROM is switched away from address 0.
        /// </summary>
        [Test]
        public void Amiga1200_TakesTheProgram_WhenItsRamIsThere()
        {
            RetroCore.Machines.Amiga.Amiga1200Machine machine = new RetroCore.Machines.Amiga.Amiga1200Machine();
            string path = Path.Combine(Path.GetTempPath(), "RetroCoreProgramFile-" + Guid.NewGuid().ToString("N") + ".s19");
            try
            {
                File.WriteAllText(path, SRecord(0x2000));
                Assert.That(ProgramFileLoader.TryLoad(machine, path, autoRun: false, out string problem), Is.False);
                Assert.That(problem, Does.Contain("start-up program"));

                machine.Bus.SetOverlayEnabled("Kickstart at 0", false);
                Assert.That(ProgramFileLoader.TryLoad(machine, path, autoRun: false, out problem), Is.True, problem);
                Assert.That(Read(machine, 0x2000), Is.EqualTo(Program));
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>
        /// An Intel HEX file for the 8086 names its start as segment and offset, and both registers get it.
        /// </summary>
        [Test]
        public void PcXt_TakesTheCodeSegmentFromTheFile()
        {
            RetroCore.Machines.PCXT.PcXtMachine machine = new RetroCore.Machines.PCXT.PcXtMachine();
            string path = Path.Combine(Path.GetTempPath(), "RetroCoreProgramFile-" + Guid.NewGuid().ToString("N") + ".hex");
            try
            {
                StringBuilder text = new StringBuilder();
                HexLine(text, 0, 2, 0x12, 0x00);
                HexLine(text, 0x0010, 0, Program);
                HexLine(text, 0, 3, 0x12, 0x00, 0x00, 0x14);
                HexLine(text, 0, 1);
                File.WriteAllText(path, text.ToString());

                Assert.That(ProgramFileLoader.TryLoad(machine, path, autoRun: false, out string problem), Is.True, problem);
                Assert.That(Read(machine, 0x12010), Is.EqualTo(Program));
                RetroCore.CPU.Intelx86.Cpu8086 cpu = (RetroCore.CPU.Intelx86.Cpu8086)machine.Cpu!;
                Assert.That(cpu.CpuRegisters!.PC, Is.EqualTo(0x0014u), "IP; with the address below, CS is 1200");
                Assert.That(cpu.BreakpointAddress, Is.EqualTo(0x12014u));
            }
            finally
            {
                File.Delete(path);
                (machine as IDisposable)?.Dispose();
            }
        }

        private static bool LoadIntoNew(Type type, string folder, string ending, StringBuilder report)
        {
            MachineBase machine = (MachineBase)Activator.CreateInstance(type)!;
            try
            {
                return LoadSomewhere(machine, folder, ending, report);
            }
            finally
            {
                (machine as IDisposable)?.Dispose();
            }
        }

        // False when the machine refused all the addresses.
        private static bool LoadSomewhere(MachineBase machine, string folder, string ending, StringBuilder report)
        {
            string name = machine.GetType().Name;
            string problem = string.Empty;
            for (int i = 0; i < Addresses.Length; i++)
            {
                uint address = Addresses[i];
                string path = Path.Combine(folder, "p" + ending);
                File.WriteAllText(path, ending == ".hex" ? IntelHex(address) : SRecord(address));
                byte[] before = Read(machine, address);
                Assert.That(ProgramFileLoader.Knows(machine, path), Is.True, name + ending);
                if (ProgramFileLoader.TryLoad(machine, path, autoRun: false, out problem))
                {
                    Assert.That(Read(machine, address), Is.EqualTo(Program), name + ending);
                    // The start is the program counter itself, also on the ND-100, whose program counter counts words.
                    Assert.That(machine.Cpu!.BreakpointAddress, Is.EqualTo(address), name + ending + ": program counter");
                    report.AppendLine(name + ending + " at " + address.ToString("X"));
                    return true;
                }
                Assert.That(problem, Is.Not.Empty, name + ending);
                Assert.That(Read(machine, address), Is.EqualTo(before), name + ending + ": a refused load leaves memory alone");
            }
            report.AppendLine(name + ending + " REFUSED: " + problem);
            return false;
        }

        private static byte[] Read(MachineBase machine, uint address)
        {
            if (machine is IMachineDebugMemory own)
            {
                DebugMemoryReference place = new DebugMemoryReference { Pil = -1, Address = address / (uint)own.BytesPerAddress };
                return own.ReadDebugMemory(place, Program.Length, out _);
            }
            byte[] bytes = new byte[Program.Length];
            for (int i = 0; i < bytes.Length; i++) bytes[i] = machine.Cpu!.ReadByteForDebugger(address + (uint)i);
            return bytes;
        }

        // The eight bytes, then the start. Below 1 MB as the 8086 tools wrote it: segment and offset.
        private static string IntelHex(uint address)
        {
            StringBuilder text = new StringBuilder();
            if (address > 0xFFFF) HexLine(text, 0, 4, (byte)(address >> 24), (byte)(address >> 16));
            HexLine(text, (ushort)address, 0, Program);
            if (address > 0xFFFFF) HexLine(text, 0, 5, (byte)(address >> 24), (byte)(address >> 16), (byte)(address >> 8), (byte)address);
            else HexLine(text, 0, 3, 0, 0, (byte)(address >> 8), (byte)address);
            HexLine(text, 0, 1);
            return text.ToString();
        }

        private static void HexLine(StringBuilder text, ushort address, byte type, params byte[] data)
        {
            int sum = data.Length + (address >> 8) + (address & 0xFF) + type;
            text.Append(':').Append(data.Length.ToString("X2")).Append(address.ToString("X4")).Append(type.ToString("X2"));
            for (int i = 0; i < data.Length; i++)
            {
                text.Append(data[i].ToString("X2"));
                sum += data[i];
            }
            text.Append(((byte)-sum).ToString("X2")).Append('\n');
        }

        private static string SRecord(uint address)
        {
            StringBuilder text = new StringBuilder();
            RecordLine(text, '3', address, Program);
            RecordLine(text, '7', address);
            return text.ToString();
        }

        private static void RecordLine(StringBuilder text, char type, uint address, params byte[] data)
        {
            int count = data.Length + 5;
            int sum = count + (int)(address >> 24) + (int)((address >> 16) & 0xFF) + (int)((address >> 8) & 0xFF) + (int)(address & 0xFF);
            text.Append('S').Append(type).Append(count.ToString("X2")).Append(address.ToString("X8"));
            for (int i = 0; i < data.Length; i++)
            {
                text.Append(data[i].ToString("X2"));
                sum += data[i];
            }
            text.Append(((byte)~sum).ToString("X2")).Append('\n');
        }
    }
}
