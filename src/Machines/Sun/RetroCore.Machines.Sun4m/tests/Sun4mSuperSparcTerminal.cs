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
using RetroCore.Abstractions.Input;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// A person at an SS10 or SS20 that runs its own Sun PROM, with a Sun keyboard and a terminal on ttya. The waits are in the machine's own time.
    /// </summary>
    /// <remarks>
    /// The machine has no display card, so the PROM writes to ttya, but it finds the keyboard and
    /// takes its input from there. A BREAK on ttya is heard only after the PROM's command
    /// <c>ttya io</c> has moved the input to ttya. Leaving the keyboard out would do the same, but
    /// then the PROM first runs its whole power-on self test (SPARCstation 10 Service Manual, Sun
    /// 800-6358-11, page 2-10), which needs parts of the SuperSPARC that are not built (BUGS.md).
    /// </remarks>
    internal sealed class Sun4mSuperSparcTerminal
    {
        // How often the text is looked at: 2^18 instructions, some milliseconds of machine time.
        private const long LookEvery = 0x3FFFF;

        // A terminal's BREAK key holds the line for about a quarter of a second.
        private const long BreakNanoseconds = 250_000_000;

        // How long a key is held down.
        private const long KeyHeldNanoseconds = 100_000_000;

        // The PROM's text when nobody answers its request for an address: the network start is
        // under way, and its loop has no end.
        private const string NetworkStart = "Timeout waiting for ARP/RARP packet";

        // Between two typed keys: a fast typist, and slower than one character at 9600 baud.
        private const long KeyNanoseconds = 20_000_000;

        private readonly string _name;
        private readonly StringBuilder _text = new StringBuilder();

        /// <summary>
        /// Builds the machine with its PROM from the user's ROM folder and connects the terminal.
        /// </summary>
        /// <param name="config">
        /// The machine: <c>ss10</c> or <c>ss20</c>.
        /// </param>
        /// <param name="prom">
        /// The PROM's file name.
        /// </param>
        public Sun4mSuperSparcTerminal(string config, string prom)
        {
            string path = Path.Combine(
                RetroCore.Abstractions.Paths.RetroCorePaths.ResolveUserDataRoot(),
                "Machines", "Sun4m", "ROMs", prom);
            Assert.That(File.Exists(path), Is.True, $"Sun PROM not at {path}. This boot needs the real OBP.");
            _name = config + " on " + prom;
            Machine = new Sun4mMachine(config, File.ReadAllBytes(path));
            Machine.SccConsole.OnChannelATransmit += OnByte;
        }

        /// <summary>
        /// The machine.
        /// </summary>
        public Sun4mMachine Machine { get; }

        /// <summary>
        /// What the machine sent since the last <see cref="Clear"/>, without control characters but line ends.
        /// </summary>
        public string Text => _text.ToString();

        /// <summary>
        /// Forgets the text so far, so that a wait sees new text only.
        /// </summary>
        public void Clear() => _text.Clear();

        /// <summary>
        /// Runs until the machine has sent <paramref name="wanted"/>.
        /// </summary>
        /// <param name="wanted">
        /// The text to wait for, anywhere in what came since the last <see cref="Clear"/>.
        /// </param>
        /// <param name="limitSeconds">
        /// The most machine time it may take.
        /// </param>
        public void WaitFor(string wanted, int limitSeconds)
        {
            RunUntil(() => Text.Contains(wanted, StringComparison.Ordinal), $"\"{wanted}\"", limitSeconds);
        }

        /// <summary>
        /// Runs until the text ends in the prompt <c>ok</c> or the prompt <c>&gt;</c>.
        /// </summary>
        /// <param name="limitSeconds">
        /// The most machine time it may take.
        /// </param>
        /// <returns>
        /// The prompt that came.
        /// </returns>
        public string WaitForPrompt(int limitSeconds)
        {
            RunUntil(() => LastLine() is "ok" or ">", "the prompt ok or >", limitSeconds);
            return LastLine();
        }

        /// <summary>
        /// Holds the receive line of ttya in a break, as the BREAK key does.
        /// </summary>
        public void PressBreak()
        {
            Machine.SccConsole.SetReceiveBreak(channelA: true, active: true);
            RunFor(BreakNanoseconds);
            Machine.SccConsole.SetReceiveBreak(channelA: true, active: false);
        }

        /// <summary>
        /// Types a line and the RETURN key on the terminal.
        /// </summary>
        /// <param name="line">
        /// The line.
        /// </param>
        public void TypeLine(string line)
        {
            string keys = line + "\r";
            for (int i = 0; i < keys.Length; i++)
            {
                Machine.SccConsole.QueueReceiveData(true, (byte)keys[i]);
                RunFor(KeyNanoseconds);
            }
        }

        /// <summary>
        /// Types a line and the RETURN key on the Sun keyboard.
        /// </summary>
        /// <param name="line">
        /// The line.
        /// </param>
        public void TypeLineOnKeyboard(string line)
        {
            for (int i = 0; i < line.Length; i++)
            {
                Machine.TextInput(line[i]);
                RunFor(KeyHeldNanoseconds);
            }
            Machine.KeyDown(HostKey.Return);
            RunFor(KeyHeldNanoseconds);
            Machine.KeyUp(HostKey.Return);
        }

        /// <summary>
        /// Resets the machine and waits until its PROM asks the network for an address, which it does for ever when nobody answers.
        /// </summary>
        public void StartToTheNetwork()
        {
            Clear();
            Machine.Reset();
            WaitFor(NetworkStart, limitSeconds: 60);
        }

        /// <summary>
        /// Presses L1 and A on the keyboard and expects the <c>ok</c> prompt.
        /// </summary>
        public void StopWithL1A()
        {
            Clear();
            Machine.KeyDown(HostKey.F11);
            RunFor(KeyHeldNanoseconds);
            Machine.KeyDown(HostKey.A);
            RunFor(KeyHeldNanoseconds);
            Machine.KeyUp(HostKey.A);
            Machine.KeyUp(HostKey.F11);
            ExpectOk("L1-A");
        }

        /// <summary>
        /// Moves the PROM's console to ttya, starts from the network again, sends a BREAK on ttya, and expects the <c>ok</c> prompt.
        /// </summary>
        public void StopANetworkStartWithBreak()
        {
            Clear();
            TypeLineOnKeyboard("ttya io");
            ExpectOk("ttya io");
            Clear();
            TypeLine("boot net");
            WaitFor(NetworkStart, limitSeconds: 30);
            Clear();
            PressBreak();
            ExpectOk("BREAK");
        }

        /// <summary>
        /// Waits for a prompt; from <c>&gt;</c> it goes on to <c>ok</c> with <c>n</c>, as the PROM's help text says.
        /// </summary>
        /// <param name="after">
        /// What was done, for the message.
        /// </param>
        public void ExpectOk(string after)
        {
            string prompt = WaitForPrompt(limitSeconds: 10);
            if (prompt == ">")
            {
                Assert.That(Text, Does.Contain("n (new command mode)"), "the PROM's own help text");
                Clear();
                TypeLineOnKeyboard("n");
                prompt = WaitForPrompt(limitSeconds: 10);
            }
            TestContext.Out.WriteLine($"{_name}, after {after}: {Text}");
            Assert.That(prompt, Is.EqualTo("ok"), Report($"no ok prompt after {after}"));
        }

        private void OnByte(byte value)
        {
            if ((value >= 0x20 && value < 0x7F) || value == (byte)'\n' || value == (byte)'\r')
            {
                _text.Append((char)value);
            }
        }

        private string LastLine()
        {
            string text = Text;
            return text.Substring(text.LastIndexOfAny(new[] { '\r', '\n' }) + 1).Trim();
        }

        private long Now => Machine.DeviceScheduler!.CurrentTime.Nanoseconds;

        private void RunFor(long nanoseconds)
        {
            long end = Now + nanoseconds;
            while (Now < end)
            {
                Machine.Step();
            }
        }

        private void RunUntil(Func<bool> done, string what, int limitSeconds)
        {
            long end = Now + (limitSeconds * 1_000_000_000L);
            for (long i = 1; ; i++)
            {
                if (Machine.Sparc.State.HaltedFlag != 0)
                {
                    Assert.Fail(Report($"the processor stopped before {what} came"));
                }
                Machine.Step();
                if ((i & LookEvery) != 0)
                {
                    continue;
                }
                if (done())
                {
                    return;
                }
                if (Now >= end)
                {
                    Assert.Fail(Report($"{what} did not come within {limitSeconds} seconds of machine time"));
                }
            }
        }

        private string Report(string what)
        {
            return $"{_name}: {what}; machine time {Now / 1_000_000} ms, PC 0x{Machine.Sparc.State.PC:X8}, ttya: {Text}";
        }
    }
}
