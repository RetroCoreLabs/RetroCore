//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using RetroCore.Buses.NDBus;
using RetroCore.Commands.Abstractions;
using RetroCore.CPU.ND500;

namespace RetroCore.Machines.ND100
{
    /// <content>
    /// The ND-500 and ND-5000 processors: the choices of <c>device.add ND5000</c> and
    /// <c>device.add ND500</c>, and <c>nd100.nd500.status</c>.
    /// </content>
    public sealed partial class ND100CommandModule
    {
        /// <summary>Size of the ND-5000's control store image in bytes.</summary>
        private const long Nd5000MicrocodeBytes = 262_144;

        /// <summary>Size of the ND-500's control store image in bytes: 8192 words of 18 bytes.</summary>
        private const long Nd500MicrocodeBytes = 147_456;

        /// <summary>The processors asked for with a card.</summary>
        private struct Nd500ProcessorChoice
        {
            /// <summary>How many processors; 0 is the card alone.</summary>
            public int Count;

            /// <summary>Control store image for a processor that runs the real microcode, or null for one that runs programs directly.</summary>
            public string? MicrocodeFile;

            /// <summary>Also put in the real control processor card.</summary>
            public bool RealControlProcessor;

            /// <summary>Tells why this choice cannot be made for a card, before anything is put in.</summary>
            /// <param name="deviceType">The card type, in capitals.</param>
            /// <returns>The reason, or null when the choice is good.</returns>
            /// <remarks>
            /// The size of the microcode file is looked at here: with an empty or wrong store SINTRAN
            /// starts, and says much later that "ND-500" is no such file name.
            /// </remarks>
            public readonly string? RefusalFor(string deviceType)
            {
                bool octobus = deviceType is "ND5000" or "3096" or "3109";
                bool interface3022 = deviceType is "ND500" or "3022";
                if (!octobus && !interface3022)
                {
                    return Count > 0 || MicrocodeFile != null || RealControlProcessor
                        ? "--cpus, --microcode and --accp belong to the ND5000 and ND500 cards"
                        : null;
                }

                if (interface3022 && Count > 1) return "The ND500 card has one processor. ND5000 takes up to four";
                if (interface3022 && RealControlProcessor) return "--accp belongs to the ND5000 card";
                if (RealControlProcessor && MicrocodeFile == null) return "--accp needs --microcode=<file>";
                if (MicrocodeFile == null) return null;
                if (Count != 1) return "--microcode needs --cpus=1";

                long wanted = octobus ? Nd5000MicrocodeBytes : Nd500MicrocodeBytes;
                long size = new FileInfo(MicrocodeFile).Length;
                return size == wanted
                    ? null
                    : string.Create(CultureInfo.InvariantCulture, $"{MicrocodeFile} is {size} bytes; the microcode of the {(octobus ? "ND-5000" : "ND-500")} is {wanted}");
            }
        }

        /// <summary>Puts the processors behind a card that was just added.</summary>
        private static void AttachProcessors(ND100Machine machine, NDBusDeviceBase card, Nd500ProcessorChoice choice, ICommandContext ctx)
        {
            if (card is NDBusOctobus octobus)
            {
                if (choice.MicrocodeFile != null)
                {
                    Nd5000MicrocodeCpuAttachment micro = machine.AddNd5000MicrocodeProcessor(octobus, choice.MicrocodeFile, choice.RealControlProcessor);
                    ctx.Output.WriteLine("ND-5000 processor 1 at Octobus station " + Octal(micro.StationNumber) + ", running the microcode in " + choice.MicrocodeFile);
                    if (choice.RealControlProcessor) ctx.Output.WriteLine("Real control processor card at Octobus station 20B");
                    return;
                }

                for (int i = 0; i < choice.Count; i++)
                {
                    Nd5000CpuAttachment added = machine.AddNd5000Processor(octobus);
                    ctx.Output.WriteLine("ND-5000 processor " + added.CpuNumber.ToString(CultureInfo.InvariantCulture) + " at Octobus station " + Octal(added.StationNumber));
                }

                return;
            }

            if (card is not NDBusND500IF interface3022) return;
            if (choice.MicrocodeFile != null)
            {
                machine.AddNd500MicrocodeProcessor(interface3022, choice.MicrocodeFile);
                ctx.Output.WriteLine("ND-500 processor running the microcode in " + choice.MicrocodeFile);
                return;
            }

            machine.AttachNd500Cpu(interface3022);
            ctx.Output.WriteLine("ND-500 processor on the interface card");
        }

        private static string Octal(int number) => Convert.ToString(number, 8) + "B";

        /// <summary>Tells what each ND-500 or ND-5000 processor is doing.</summary>
        /// <param name="ctx">Context.</param>
        /// <remarks>
        /// When the ND-500 monitor stands at "Loading Swapper", the console cannot tell a processor
        /// that runs in a circle from one that was never started. So the program counter is read
        /// twice, a quarter of a second apart: one that moves is running, and the fault is in what it
        /// runs; one that stands still waits for somebody to start it. Not on the machine's thread:
        /// the ND-100 must go on in between.
        /// </remarks>
        [Command("nd100.nd500.status", Description = "What each ND-500 or ND-5000 processor is doing: running or waiting, its process, and the last commands to its control processor.")]
        public void Nd500Status(ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            List<Nd5000CpuAttachment> processors = new List<Nd5000CpuAttachment>();
            for (int number = 1; number <= 4; number++)
            {
                if (machine.Nd5000Cpus.TryGetValue(number, out Nd5000CpuAttachment? found)) processors.Add(found);
            }

            bool any = processors.Count > 0;
            uint[] before = new uint[processors.Count];
            for (int i = 0; i < processors.Count; i++) before[i] = processors[i].Cpu.Registers.PC;
            CpuND500? older = machine.Nd500Cpu?.Cpu;
            uint olderBefore = older?.Registers.PC ?? 0;
            if (any || older != null) Thread.Sleep(250);

            for (int i = 0; i < processors.Count; i++)
            {
                Nd5000CpuAttachment one = processors[i];
                WriteProcessor(ctx, "ND-5000 processor " + one.CpuNumber.ToString(CultureInfo.InvariantCulture) + " (station " + Octal(one.StationNumber) + ")", one.Cpu, before[i]);

                OctobusND5000Station station = one.Station;
                string process = station.CurrentProcess == int.MinValue ? "never set"
                    : station.CurrentProcess < 0 ? "none"
                    : station.CurrentProcess.ToString(CultureInfo.InvariantCulture);
                ctx.Output.WriteLine("  process: " + process);
                if (one.Bridge != null)
                {
                    ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                        $"  processes taken off: {one.Bridge.Preempts}, put back: {one.Bridge.PreemptResumes}, messages that waited: {one.Bridge.DeferredMessages}, test-and-set on shared memory: {Interlocked.Read(ref one.Cpu.TestAndSetExchanges)}"));
                }

                ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"  control processor: {station.AccpCommandLog.Count} commands, {station.AccpUnansweredCount} without an answer, {(station.AccpIdle ? "idle" : "not idle")}"));
                if (!string.IsNullOrEmpty(station.AccpLogAt244B)) ctx.Output.WriteLine("  at terminate (244B): " + station.AccpLogAt244B);

                // The parameter pointer check is the one command a fixed answer cannot pass; what
                // follows it ("Error when loading Control Store") is only its result.
                if (!string.IsNullOrEmpty(station.LastVparpDebug)) ctx.Output.WriteLine("  " + station.LastVparpDebug);

                int count = station.AccpCommandLog.Count;
                int from = Math.Max(0, count - 6);
                if (count > 0) ctx.Output.WriteLine("  last commands: " + string.Join(" | ", station.AccpCommandLog.GetRange(from, count - from)));
            }

            if (older != null)
            {
                any = true;
                WriteProcessor(ctx, "ND-500 processor", older, olderBefore);
            }

            // The microcode processor of the older machine lives in its interface card, not in the
            // machine's own list. It works while SINTRAN writes to the card, so between two such
            // moments it always stands in its idle loop.
            CpuND500UCAdapter? inCard = machine.FindNd500IfCard()?.MicrowordAdapter;
            if (inCard != null)
            {
                any = true;
                string state = !inCard.ControlStoreLoaded ? "no microcode in it" : inCard.EngineIdle ? "waiting in its idle loop" : "not in its idle loop";
                ctx.Output.WriteLine("ND-500 processor, running its microcode: " + state + ", microcode address " + Octal(inCard.Cpu.State.Mpc));
            }

            IReadOnlyDictionary<int, Nd5000MicrocodeCpuAttachment> micro = machine.Nd5000MicrocodeCpus;
            for (int number = 1; number <= 4; number++)
            {
                if (!micro.TryGetValue(number, out Nd5000MicrocodeCpuAttachment? found)) continue;
                any = true;
                ctx.Output.WriteLine("ND-5000 processor " + number.ToString(CultureInfo.InvariantCulture) + " (station " + Octal(found.StationNumber) + "), running its microcode");
            }

            if (!any) ctx.Output.WriteError("No ND-500 or ND-5000 processor in this ND-100. Put one in with 'device.add ND5000 0 --cpus=1'");
        }

        private static void WriteProcessor(ICommandContext ctx, string title, CpuND500 cpu, uint pcBefore)
        {
            uint pc = cpu.Registers.PC;
            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{title}: {(pc != pcBefore ? "RUNNING" : "not moving")}, PC {pcBefore:X8}h then {pc:X8}h, {Interlocked.Read(ref cpu.RunThreadCycles)} cycles so far"));
        }
    }
}
