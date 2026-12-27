using System.IO;
using RetroCore.CPU.ND100;

namespace RetroCore.Machines.ND100.Tests
{
    /// <summary>
    /// Writes the ND-100's physical memory to a file, one big-endian 16-bit word per address, so two
    /// boot runs (the firmware card and the native card) can be compared word for word at the same
    /// point in the same command sequence. Used by the Ethernet II boot tests to compare the tables
    /// XROUT holds.
    /// </summary>
    internal static class Nd100PhysicalMemoryDump
    {
        /// <summary>Write physical words 0 .. <paramref name="words"/>-1 to <paramref name="path"/>.</summary>
        /// <param name="cpu">The machine's CPU (its physical memory is read without the page tables).</param>
        /// <param name="words">Number of 16-bit words to write (memory size in KB * 512).</param>
        /// <param name="path">File to write; replaced if it exists.</param>
        internal static void Write(CpuND100 cpu, uint words, string path)
        {
            byte[] buffer = new byte[words * 2];
            for (uint a = 0; a < words; a++)
            {
                int w = cpu.ReadPhysicalMemory(a);
                buffer[a * 2] = (byte)(w >> 8);
                buffer[a * 2 + 1] = (byte)w;
            }
            File.WriteAllBytes(path, buffer);
        }
    }
}
