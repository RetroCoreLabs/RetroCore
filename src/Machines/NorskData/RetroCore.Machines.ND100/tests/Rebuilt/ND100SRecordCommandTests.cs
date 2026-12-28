//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using RetroCore.CPU.ND100;
using RetroCore.CPU.ND100.OldFramework.Machine;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The old <c>LOADS</c> on an ND-100: a Motorola S-record file into memory. The files are
    /// written by the tests; the checksum is worked out here by the rule of the format (the sum
    /// of the count, address and data bytes, all bits turned over), not by the code under test.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class ND100SRecordCommandTests
    {
        private ND100Machine _machine = null!;
        private CpuND100 _cpu = null!;
        private SetUpScriptRunner _run = null!;
        private string _file = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            _cpu = (CpuND100)_machine.cpu;
            _run = new SetUpScriptRunner(_machine);
            _file = Path.Combine(Path.GetTempPath(), "nd100-loads-" + Guid.NewGuid().ToString("N") + ".srec");
        }

        [TearDown]
        public void TearDown()
        {
            if (File.Exists(_file)) File.Delete(_file);
        }

        [Test]
        public void Loads_WritesTheDataRecords_AndSetsTheProgramCounterFromTheStartRecord()
        {
            File.WriteAllLines(_file, new[]
            {
                Record('0', 2, 0, Encoding.ASCII.GetBytes("HDR")),
                Record('1', 2, 0x0400, new byte[] { 0x11, 0x22, 0x33, 0x44 }),
                Record('1', 2, 0x0404, new byte[] { 0xA5 }),
                Record('5', 2, 2, Array.Empty<byte>()),
                Record('9', 2, 0x0200, Array.Empty<byte>()),
            });
            _cpu.CpuRegisters.PC = 7;

            _run.RunText("loads " + _file);

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines, Is.Empty, "the old command said nothing on the prompt");
            Assert.That(ReadBytes(0x0400, 5), Is.EqualTo(new byte[] { 0x11, 0x22, 0x33, 0x44, 0xA5 }));
            Assert.That(ReadBytes(0x03FF, 1)[0], Is.EqualTo(0), "the byte before is untouched");
            Assert.That(ReadBytes(0x0405, 1)[0], Is.EqualTo(0), "the byte after is untouched");
            Assert.That(_cpu.CpuRegisters.PC, Is.EqualTo(0x0200u));
        }

        [Test]
        public void Loads_TakesRecordsWithThreeAndFourAddressBytes()
        {
            File.WriteAllLines(_file, new[]
            {
                Record('2', 3, 0x010203, new byte[] { 0xDE, 0xAD }),
                Record('3', 4, 0x00012345, new byte[] { 0xBE, 0xEF, 0x01 }),
                Record('8', 3, 0x000300, Array.Empty<byte>()),
            });

            _run.RunText("nd100.load-srecord " + _file);

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(ReadBytes(0x010203, 2), Is.EqualTo(new byte[] { 0xDE, 0xAD }));
            Assert.That(ReadBytes(0x00012345, 3), Is.EqualTo(new byte[] { 0xBE, 0xEF, 0x01 }));
            Assert.That(_cpu.CpuRegisters.PC, Is.EqualTo(0x300u));
        }

        [Test]
        public void Loads_ARecordWithAWrongChecksum_IsNotWritten_AndIsSaid()
        {
            string good = Record('1', 2, 0x0400, new byte[] { 0x11, 0x22 });
            string bad = Record('1', 2, 0x0500, new byte[] { 0x33, 0x44 });
            bad = bad.Substring(0, bad.Length - 2) + (bad.EndsWith("00", StringComparison.Ordinal) ? "01" : "00");
            File.WriteAllLines(_file, new[] { good, bad });

            _run.RunText("loads " + _file);

            Assert.That(_run.Errors.Count, Is.EqualTo(1));
            Assert.That(_run.Errors[0], Does.StartWith("Checksum NOT ok for memory Address "));
            Assert.That(ReadBytes(0x0400, 2), Is.EqualTo(new byte[] { 0x11, 0x22 }));
            Assert.That(ReadBytes(0x0500, 2), Is.EqualTo(new byte[] { 0, 0 }));
        }

        [Test]
        public void Loads_WithoutAStartRecord_LeavesTheProgramCounter()
        {
            File.WriteAllLines(_file, new[] { Record('1', 2, 0x0400, new byte[] { 0x11 }) });
            _cpu.CpuRegisters.PC = 7;

            _run.RunText("loads " + _file);

            Assert.That(_cpu.CpuRegisters.PC, Is.EqualTo(7u));
            Assert.That(ReadBytes(0x0400, 1)[0], Is.EqualTo(0x11));
        }

        [Test]
        public void Loads_TheNextMemoryDumpStartsAtTheStartAddress()
        {
            File.WriteAllLines(_file, new[] { Record('9', 2, 0x0200, Array.Empty<byte>()) });
            _run.RunText("nd100 mem 3000 1");
            _run.RunText("loads " + _file);
            _run.Clear();
            _cpu.CpuRegisters.PC = 7; // the dump goes by the place LOADS left, not by where the program counter is now

            _run.RunText("nd100 mem");

            Assert.That(_run.Lines[0], Does.StartWith("[00001000] "), "0x200 is 1000 octal");
        }

        [Test]
        public void Loads_ALineThatIsNoRecord_IsAnError_AndNothingIsWritten()
        {
            File.WriteAllLines(_file, new[]
            {
                Record('1', 2, 0x0400, new byte[] { 0x11, 0x22 }),
                "S1ZZ0500GARBAGE",
            });

            _run.RunText("loads " + _file);

            Assert.That(_run.Errors.Count, Is.EqualTo(1));
            Assert.That(_run.Errors[0], Does.StartWith("LOADS: " + _file + " has a line that is not an S-record ("));
            Assert.That(_run.Errors[0], Does.EndWith("; nothing was loaded"));
            Assert.That(ReadBytes(0x0400, 2), Is.EqualTo(new byte[] { 0, 0 }));
        }

        [Test]
        public void Loads_WithoutAFileName_ShowsTheUsage_AndAMissingFileIsAnError()
        {
            _run.RunText("loads");
            Assert.That(_run.Lines, Is.EqualTo(new[] { "Usage: LOADS <filename>" }));

            _run.Clear();
            _run.RunText("loads " + _file);
            Assert.That(_run.Errors, Is.EqualTo(new[] { "File " + _file + " doesnt exist!" }));
        }

        private byte[] ReadBytes(uint address, int count)
        {
            byte[] bytes = new byte[count];
            for (int i = 0; i < count; i++)
            {
                bytes[i] = _machine.mem.Bus.ReadMemory(address + (uint)i);
            }

            return bytes;
        }

        // One S-record line: "S", the type digit, the count of the bytes that follow (address,
        // data and checksum), the address, the data, the checksum.
        private static string Record(char type, int addressBytes, uint address, byte[] data)
        {
            int count = addressBytes + data.Length + 1;
            int sum = count;
            StringBuilder line = new StringBuilder();
            line.Append('S').Append(type).Append(count.ToString("X2"));
            for (int i = addressBytes - 1; i >= 0; i--)
            {
                byte b = (byte)(address >> (8 * i));
                sum += b;
                line.Append(b.ToString("X2"));
            }

            for (int i = 0; i < data.Length; i++)
            {
                sum += data[i];
                line.Append(data[i].ToString("X2"));
            }

            line.Append(((byte)~sum).ToString("X2"));
            return line.ToString();
        }
    }
}
