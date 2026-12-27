//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using RetroCore.Machines.ND500.Shell;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Shell
{
    /// <summary>
    /// The telnet front end for the ND-500 shell, driven over a REAL loopback socket.
    /// </summary>
    /// <remarks>
    /// These lock in the line discipline ported from nd500x <c>src/frontend/nd500x/nd500x_telnet.c</c>
    /// - negotiation, server-side echo, backspace, the ESC user-break, CR/LF pairing and the
    /// LF-&gt;CRLF dedup. They are behaviour tests against the socket, not unit tests of internals,
    /// because that is the only way to prove a telnet client actually sees the right bytes.
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    [Category("Shell")]
    public class TestNd500TelnetTerminal
    {
        // Telnet constants, repeated here so the test states the expected wire bytes itself
        // rather than trusting the implementation's own names.
        private const byte IAC = 255;
        private const byte WILL = 251;
        private const byte DONT = 254;
        private const byte OPT_ECHO = 1;
        private const byte OPT_SGA = 3;
        private const byte OPT_LINEMODE = 34;

        /// <summary>Generous enough for a loaded CI box, short enough that a hang still fails.</summary>
        private const int TimeoutMs = 5000;

        private Nd500TelnetTerminal _term;
        private TcpClient _client;
        private NetworkStream _stream;

        [SetUp]
        public void Setup()
        {
            _term = new Nd500TelnetTerminal();
            // Port 0 -> the OS picks a free port, so tests never collide with a real service
            // or with each other when run in parallel.
            Assert.That(_term.Start(0), Is.True, "the terminal must bind an ephemeral port");
            Assert.That(_term.LocalPort, Is.GreaterThan(0));
        }

        [TearDown]
        public void TearDown()
        {
            try { _stream?.Dispose(); } catch (Exception) { }
            try { _client?.Close(); } catch (Exception) { }
            _term?.Dispose();   // Dispose == Stop; the analyzer requires the IDisposable form here
            _term = null;
            _client = null;
            _stream = null;
        }

        /// <summary>Connect a client and consume the negotiation the server sends on accept.</summary>
        private void Connect()
        {
            _client = new TcpClient("127.0.0.1", _term.LocalPort);
            _client.ReceiveTimeout = TimeoutMs;
            _stream = _client.GetStream();
            Assert.That(_term.WaitForClient(), Is.True, "the terminal must observe the client");
            ReadExactly(9);   // the 3 negotiation triplets
        }

        /// <summary>Read exactly <paramref name="count"/> bytes or fail the test.</summary>
        private byte[] ReadExactly(int count)
        {
            byte[] buf = new byte[count];
            int got = 0;
            while (got < count)
            {
                int n = _stream.Read(buf, got, count - got);
                if (n <= 0) Assert.Fail($"socket closed after {got} of {count} bytes");
                got += n;
            }
            return buf;
        }

        /// <summary>Send raw bytes from the "client".</summary>
        private void Send(params byte[] bytes)
        {
            _stream.Write(bytes, 0, bytes.Length);
            _stream.Flush();
        }

        /// <summary>Send ASCII text from the "client".</summary>
        private void SendText(string s)
        {
            byte[] b = Encoding.ASCII.GetBytes(s);
            Send(b);
        }

        // =============================================================== negotiation ===

        [Test]
        [Description("On accept the server sends IAC WILL ECHO / IAC WILL SGA / IAC DONT LINEMODE, which puts the client in character-at-a-time mode with SERVER echo")]
        public void Connect_SendsCharacterModeNegotiation()
        {
            _client = new TcpClient("127.0.0.1", _term.LocalPort);
            _client.ReceiveTimeout = TimeoutMs;
            _stream = _client.GetStream();
            Assert.That(_term.WaitForClient(), Is.True);

            byte[] nego = ReadExactly(9);

            Assert.That(nego, Is.EqualTo(new byte[]
            {
                IAC, WILL, OPT_ECHO,
                IAC, WILL, OPT_SGA,
                IAC, DONT, OPT_LINEMODE,
            }), "without this the client keeps local echo and every keystroke appears twice");

            Assert.That(_term.IsConnected, Is.True);
        }

        // ====================================================================== echo ===

        [Test]
        [Description("Typed printable characters are echoed by the server, and CR returns the line")]
        public void Typing_EchoesAndReturnsLineOnCarriageReturn()
        {
            Connect();

            bool done = false;
            string line = null;
            Thread t = new Thread(() => { line = _term.ReadLine(); done = true; }) { IsBackground = true };
            t.Start();

            SendText("LIST-FILES");
            byte[] echo = ReadExactly(10);
            Assert.That(Encoding.ASCII.GetString(echo), Is.EqualTo("LIST-FILES"),
                "the server echoes each printable character");

            SendText("\r");
            byte[] crlf = ReadExactly(2);
            Assert.That(crlf, Is.EqualTo(new byte[] { (byte)'\r', (byte)'\n' }),
                "Enter emits CR LF to the client");

            Assert.That(t.Join(TimeoutMs), Is.True, "ReadLine must return once Enter arrives");
            Assert.That(done, Is.True);
            Assert.That(line, Is.EqualTo("LIST-FILES"));
        }

        [Test]
        [Description("CR LF from the client is ONE Enter, not two - the LF is swallowed, so the next line is not spuriously empty")]
        public void CarriageReturnLineFeed_CountsAsOneEnter()
        {
            Connect();

            // First line, terminated with a full CR LF pair.
            Thread t1 = new Thread(() => { _term.ReadLine(); }) { IsBackground = true };
            t1.Start();
            SendText("A\r\n");
            Assert.That(t1.Join(TimeoutMs), Is.True);
            ReadExactly(3);   // echo "A" + CR LF

            // Second line: if the LF had been treated as its own Enter, this ReadLine would have
            // returned an empty line immediately, before "B" was ever sent.
            string line = null;
            Thread t2 = new Thread(() => { line = _term.ReadLine(); }) { IsBackground = true };
            t2.Start();
            Assert.That(t2.Join(300), Is.False,
                "the swallowed LF must NOT satisfy the next ReadLine on its own");

            SendText("B\r");
            Assert.That(t2.Join(TimeoutMs), Is.True);
            Assert.That(line, Is.EqualTo("B"), "the LF of the previous CR LF must not start a new line");
        }

        [Test]
        [Description("A bare Enter returns an EMPTY line - a fresh prompt, NOT end of session")]
        public void BareEnter_ReturnsEmptyLineNotEndOfSession()
        {
            Connect();

            string line = null;
            Thread r = new Thread(() => { line = _term.ReadLine(); }) { IsBackground = true };
            r.Start();
            SendText("\r");
            Assert.That(r.Join(TimeoutMs), Is.True);
            ReadExactly(2);   // the CR LF echoed for the Enter

            Assert.That(line, Is.Not.Null, "an empty line is NOT the end-of-session signal");
            Assert.That(line, Is.EqualTo(string.Empty));
        }

        // ================================================================= backspace ===

        [Test]
        [Description("Backspace and DEL erase the last character and emit the destructive-backspace sequence")]
        public void Backspace_ErasesCharacterAndEmitsBackSpaceSpaceBackSpace()
        {
            Connect();

            string line = null;
            Thread t = new Thread(() => { line = _term.ReadLine(); }) { IsBackground = true };
            t.Start();

            SendText("AB");
            ReadExactly(2);

            Send(8);          // backspace
            byte[] erase = ReadExactly(3);
            Assert.That(erase, Is.EqualTo(new byte[] { 8, (byte)' ', 8 }),
                "the erase must be BS SPACE BS so the glyph is actually removed");

            Send(127);        // DEL erases the same way
            byte[] erase2 = ReadExactly(3);
            Assert.That(erase2, Is.EqualTo(new byte[] { 8, (byte)' ', 8 }));

            SendText("C\r");
            ReadExactly(1);   // echo "C"
            ReadExactly(2);   // CR LF

            Assert.That(t.Join(TimeoutMs), Is.True);
            Assert.That(line, Is.EqualTo("C"), "both erased characters must be gone from the line");
        }

        [Test]
        [Description("Backspace on an EMPTY line erases nothing and emits nothing - it must not run off the start")]
        public void Backspace_OnEmptyLine_DoesNothing()
        {
            Connect();

            string line = null;
            Thread t = new Thread(() => { line = _term.ReadLine(); }) { IsBackground = true };
            t.Start();

            Send(8);
            SendText("X\r");

            byte[] seen = ReadExactly(3);   // echo "X" + CR LF, with NO erase sequence before it
            Assert.That(seen, Is.EqualTo(new byte[] { (byte)'X', (byte)'\r', (byte)'\n' }),
                "a backspace at column 0 must emit nothing at all");

            Assert.That(t.Join(TimeoutMs), Is.True);
            Assert.That(line, Is.EqualTo("X"));
        }

        // ======================================================= ESC user-break =======

        [Test]
        [Description("A lone ESC aborts the typed line the way SINTRAN's command processor does: ABORTED, and an empty line back")]
        public void LoneEscape_AbortsTheLine()
        {
            Connect();

            string line = null;
            Thread t = new Thread(() => { line = _term.ReadLine(); }) { IsBackground = true };
            t.Start();

            SendText("DELETE-FIL");
            ReadExactly(10);

            Send(27);         // lone ESC

            byte[] aborted = ReadExactly(11);
            Assert.That(Encoding.ASCII.GetString(aborted), Is.EqualTo("\r\nABORTED\r\n"));

            Assert.That(t.Join(TimeoutMs), Is.True, "ESC must complete the ReadLine, not hang it");
            Assert.That(line, Is.EqualTo(string.Empty),
                "the typed text is discarded and the shell gets a fresh prompt");
            Assert.That(line, Is.Not.Null, "ESC is NOT end of session");
        }

        [Test]
        [Description("An arrow key (ESC [ A) is a CSI sequence, NOT an abort - it is drained and ignored")]
        public void ArrowKey_IsIgnoredNotTreatedAsAbort()
        {
            Connect();

            string line = null;
            Thread t = new Thread(() => { line = _term.ReadLine(); }) { IsBackground = true };
            t.Start();

            SendText("AB");
            ReadExactly(2);

            // The whole sequence arrives in one push, as a real terminal sends it.
            Send(27, (byte)'[', (byte)'A');

            SendText("C\r");
            byte[] tail = ReadExactly(3);   // echo "C" + CR LF - and NOTHING for the arrow
            Assert.That(tail, Is.EqualTo(new byte[] { (byte)'C', (byte)'\r', (byte)'\n' }),
                "the arrow key must produce no output at all");

            Assert.That(t.Join(TimeoutMs), Is.True);
            Assert.That(line, Is.EqualTo("ABC"), "the arrow key must not disturb the typed line");
        }

        // ============================================================ IAC handling ====

        [Test]
        [Description("An escaped IAC IAC in the client stream delivers ONE literal 0xFF byte, and option negotiation from the client is swallowed")]
        public void IacSequences_AreStrippedAndEscapedIacIsLiteral()
        {
            Connect();

            string line = null;
            Thread t = new Thread(() => { line = _term.ReadLine(); }) { IsBackground = true };
            t.Start();

            // Client answers our negotiation - must be swallowed, never reach the line.
            Send(IAC, 253 /* DO */, OPT_ECHO);
            // A subnegotiation block - also swallowed, including its embedded IAC SE.
            Send(IAC, 250 /* SB */, 24, (byte)'x', IAC, 240 /* SE */);

            SendText("Z\r");
            byte[] tail = ReadExactly(3);
            Assert.That(tail, Is.EqualTo(new byte[] { (byte)'Z', (byte)'\r', (byte)'\n' }),
                "negotiation and subnegotiation must produce no echo");

            Assert.That(t.Join(TimeoutMs), Is.True);
            Assert.That(line, Is.EqualTo("Z"), "only the real payload character reaches the line");
        }

        // ================================================== IConsoleIO byte surface ===

        [Test]
        [Description("WriteChar drops NUL padding and expands a bare LF to CR LF without doubling an explicit CR")]
        public void WriteChar_DropsNulAndExpandsBareLineFeed()
        {
            Connect();

            _term.WriteChar(0x00);          // padding: must vanish
            _term.WriteChar('A');
            _term.WriteChar('\n');          // bare LF -> CR LF

            byte[] seen = ReadExactly(3);
            Assert.That(seen, Is.EqualTo(new byte[] { (byte)'A', (byte)'\r', (byte)'\n' }));

            // An explicit CR LF must NOT become CR CR LF.
            _term.WriteChar('\r');
            _term.WriteChar('\n');
            byte[] pair = ReadExactly(2);
            Assert.That(pair, Is.EqualTo(new byte[] { (byte)'\r', (byte)'\n' }),
                "a CR already written must suppress the synthesised one");
        }

        [Test]
        [Description("ReadChar BLOCKS until a byte arrives - returning -1 on an idle ring would truncate every DVINST line read at its first character")]
        public void ReadChar_BlocksInsteadOfReportingFalseEof()
        {
            Connect();

            int got = int.MinValue;
            Thread t = new Thread(() => { got = _term.ReadChar(); }) { IsBackground = true };
            t.Start();

            // Nothing sent yet: the reader must still be blocked, NOT returned -1.
            Assert.That(t.Join(300), Is.False,
                "ReadChar must not report EOF while the client is connected and simply idle");

            SendText("Q");
            Assert.That(t.Join(TimeoutMs), Is.True);
            Assert.That(got, Is.EqualTo((int)'Q'));
        }

        [Test]
        [Description("MON 313B IBRISZ: InputUntilBreak reports 0 until a CR is queued, then the count before it - it is NOT the same as InputRemaining")]
        public void InputCounters_ReportBufferAndBreakSeparately()
        {
            Connect();

            SendText("ABC");
            // Wait for the bytes to land in the ring.
            SpinUntil(() => _term.InputRemaining == 3);

            Assert.That(_term.InputRemaining, Is.EqualTo(3));
            Assert.That(_term.InputUntilBreak, Is.EqualTo(0),
                "with no CR queued the manual requires 0, not the buffer count");

            SendText("\r");
            SpinUntil(() => _term.InputRemaining == 4);

            Assert.That(_term.InputRemaining, Is.EqualTo(4));
            Assert.That(_term.InputUntilBreak, Is.EqualTo(3), "three characters precede the break");
        }

        /// <summary>Spin briefly until a condition holds, so tests do not race the reader thread.</summary>
        /// <param name="condition">Condition to await.</param>
        private static void SpinUntil(Func<bool> condition)
        {
            int waited = 0;
            while (!condition() && waited < TimeoutMs)
            {
                Thread.Sleep(5);
                waited += 5;
            }
        }

        // =================================================================== session ===

        [Test]
        [Description("A client disconnecting reports end of session - ReadLine returns null, which the shell treats exactly like EXIT")]
        public void ClientDisconnect_EndsTheSession()
        {
            Connect();

            string line = "not-set";
            Thread t = new Thread(() => { line = _term.ReadLine(); }) { IsBackground = true };
            t.Start();

            _stream.Dispose();
            _client.Close();

            Assert.That(t.Join(TimeoutMs), Is.True, "the blocked ReadLine must unwind on disconnect");
            Assert.That(line, Is.Null, "null is the end-of-session signal the shell expects");
        }

        // ============================================ end-to-end: the REAL shell REPL ===

        [Test]
        [Description("End to end: the actual Nd500Shell REPL runs over the socket - prompt out, command in, EXIT ends the session")]
        public void RealShell_RunsOverTheTelnetConnection()
        {
            Connect();

            // The real REPL, not a stand-in. Root is irrelevant here: HELP and EXIT touch no files.
            Nd500Shell shell = new Nd500Shell(_term, TestContext.CurrentContext.TestDirectory);
            Thread repl = new Thread(shell.Run) { IsBackground = true, Name = "test.shell" };
            repl.Start();

            // The shell writes its prompt before blocking on input.
            byte[] prompt = ReadExactly(1);
            Assert.That((char)prompt[0], Is.EqualTo('@'), "the shell prompts over the socket");

            // HELP must reach the shell and its output must come back over the socket.
            SendText("HELP\r");
            string help = ReadUntilContains("Commands may be abbreviated", 4000);
            Assert.That(help, Does.Contain("HELP"), "the command list is delivered to the client");

            // EXIT ends the session, so the REPL thread finishes on its own.
            SendText("EXIT\r");
            Assert.That(repl.Join(TimeoutMs), Is.True, "EXIT must end the REPL");
        }

        /// <summary>
        /// Read from the socket until the accumulated text contains <paramref name="marker"/>.
        /// </summary>
        /// <param name="marker">Text that signals the end of the interesting output.</param>
        /// <param name="timeoutMs">How long to keep reading before failing.</param>
        /// <returns>Everything read.</returns>
        private string ReadUntilContains(string marker, int timeoutMs)
        {
            StringBuilder sb = new StringBuilder();
            byte[] buf = new byte[512];
            int waited = 0;
            _client.ReceiveTimeout = 250;
            while (waited < timeoutMs)
            {
                int n;
                try
                {
                    n = _stream.Read(buf, 0, buf.Length);
                }
                catch (System.IO.IOException)
                {
                    waited += 250;   // read timeout: keep waiting for the writer
                    continue;
                }
                if (n <= 0) break;
                sb.Append(Encoding.ASCII.GetString(buf, 0, n));
                if (sb.ToString().Contains(marker)) return sb.ToString();
            }
            Assert.Fail($"never saw '{marker}'; got: {sb}");
            return sb.ToString();
        }

        [Test]
        [Description("Regression: Stop() after the client already disconnected must not throw - the accept loop has closed that socket, and Shutdown on a disposed Socket raises ObjectDisposedException, not SocketException")]
        public void Stop_AfterClientDisconnected_DoesNotThrow()
        {
            Connect();

            // Let the client go first, so the accept loop closes and forgets the socket.
            _stream.Dispose();
            _client.Close();
            SpinUntil(() => !_term.IsConnected);

            // This threw ObjectDisposedException out of Dispose() before the fix, which failed
            // teardown for any test whose session had already ended.
            Assert.DoesNotThrow(() => _term.Stop(),
                "shutting down after a finished session must be silent");

            // Idempotent: stopping twice is also fine.
            Assert.DoesNotThrow(() => _term.Stop());
        }

        [Test]
        [Description("Stop() releases a blocked reader so shutdown cannot hang the emulator")]
        public void Stop_UnblocksAWaitingReader()
        {
            Connect();

            string line = "not-set";
            Thread t = new Thread(() => { line = _term.ReadLine(); }) { IsBackground = true };
            t.Start();

            _term.Stop();

            Assert.That(t.Join(TimeoutMs), Is.True, "Stop must wake blocked readers");
            Assert.That(line, Is.Null);
        }
    }
}
