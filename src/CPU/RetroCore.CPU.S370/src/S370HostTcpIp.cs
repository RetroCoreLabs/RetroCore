//
// SPDX-License-Identifier: MIT AND BSD-2-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// The host TCP/IP instruction is ported, and changed since, from Hercules:
//   https://github.com/SDL-Hercules-390/hyperion/blob/master/tcpip.c
//   Copyright (c) 2003-2010, Jason Paul Winter, BSD-2-Clause licence
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace RetroCore.CPU.S370
{
    /// <summary>What one step of the host TCP/IP instruction asks of the CPU.</summary>
    public enum S370HostTcpIpStep
    {
        /// <summary>The step is done; the instruction completes.</summary>
        Done = 0,

        /// <summary>
        /// The host work is not finished (a name lookup, or data the host network cannot take
        /// yet): the instruction does not complete and is executed again, so interruptions can
        /// come in between and the machine thread never blocks.
        /// </summary>
        Wait = 1,

        /// <summary>A register named a slot that holds nothing: the instruction sets R15 to -1.</summary>
        Error = 2,
    }

    /// <summary>
    /// The host side of operation code 75, the host TCP/IP instruction: the emulator-only extra
    /// <see cref="S370Facility.HostTcpIp"/>. Holds the conversations, the buffers and the host
    /// sockets, and runs the socket functions on the host's network.
    /// </summary>
    /// <remarks>
    /// <para><b>Source.</b> The instruction exists on no IBM machine. It comes from the emulator
    /// MVS 3.8J turnkey 5 was built for; this class follows that emulator's published description
    /// (its README for the TCPIP instruction) and its source, named at the top of this file. The
    /// register protocol and every function code are written up in the
    /// shared doc <c>architecture/s370-tk5-extra-instructions.md</c>, section "X'75'".</para>
    /// <para><b>Protocol in short.</b> A call is a conversation: the program sets R0 = 0 and
    /// R3 = 0 with R1 = the length of its input, the instruction makes a conversation (its
    /// number into R14) with an input buffer (its slot number into R2), copies R1 bytes from
    /// the operand address into it and runs function R7 with the values R8 and R9. Then the
    /// program sets R0 = 0 and R3 = 1: the instruction gives the output length in R1, the
    /// output buffer's slot in R2 and the return code in R4, copies the output to the operand
    /// address and ends the conversation (R14 = 0). Slot numbers are what the reference calls
    /// its map of host buffers; here they index <see cref="_slots"/>.</para>
    /// <para><b>The machine thread never blocks.</b> The reference never waits in connect,
    /// accept, receive or select (it tests the socket with a zero timeout and returns -2, "must
    /// wait", or -1 with "would block" for a socket the program made non-blocking). Two of its
    /// functions do wait inside the host call: SEND (a blocking host send) and the two name
    /// lookups. Here those two wait by not completing the instruction
    /// (<see cref="S370HostTcpIpStep.Wait"/>): the CPU executes it again until the host work is
    /// done, as an interruptible instruction resumes, so the program sees the same result the
    /// waiting host call gives, interruptions are taken in between, and no host thread is held.
    /// Host sockets are always non-blocking; the program's blocking flag (function 15) only
    /// decides between -2 and -1 as the reference does.</para>
    /// <para><b>Choices this class makes</b> where the reference leaves the host to decide:</para>
    ///  - Error numbers are the reference's own list (BSD numbers: 22 invalid argument, 24 too many open files, 35-71 the socket errors). The host's socket error is turned into that list; an error outside it is passed on as the host's number.
    ///  - A socket function the host refuses with an argument the host cannot even hold (an address family or socket type .NET does not know) gives error 22, invalid argument.
    ///  - A slot that holds nothing makes the instruction set R15 to -1 (the instruction's error value) instead of reading a host address that is not there.
    ///  - A full slot table (1024 slots) reuses the last slot, as the reference does.
    ///  - Names and text are converted with IBM code page 1047 (the reference's tables are exactly that code page against ISO 8859-1; checked byte for byte).
    /// <para><b>Security.</b> Any program that may run the instruction has this host process's
    /// network access, and one program can use another's socket numbers. That is why the
    /// instruction is OFF by default and privileged unless
    /// <see cref="S370Facility.HostTcpIpProblemState"/> is on.</para>
    /// </remarks>
    public sealed class S370HostTcpIp : IDisposable
    {
        /// <summary>Slots and sockets: the reference's fixed table size (1023 sockets, socket 0 unused).</summary>
        public const int TableSize = 1024;

        /// <summary>Return code: the program must wait and call again.</summary>
        public const int MustWait = -2;

        /// <summary>Error 22: invalid argument.</summary>
        public const int ErrorInvalidArgument = 22;

        /// <summary>Error 24: too many open files (no free socket number).</summary>
        public const int ErrorTooManyOpen = 24;

        /// <summary>Error 35: the operation would block.</summary>
        public const int ErrorWouldBlock = 35;

        /// <summary>Error 37: a connect is already in progress.</summary>
        public const int ErrorAlready = 37;

        /// <summary>Error 38: not a socket.</summary>
        public const int ErrorNotSocket = 38;

        /// <summary>Error 56: the socket is connected.</summary>
        public const int ErrorIsConnected = 56;

        /// <summary>Size of a socket address in a buffer: family 2, port 2, address 4, zeros 8.</summary>
        private const int SocketAddressSize = 16;

        /// <summary>Address family number of IPv4 in a socket address (AF_INET).</summary>
        private const ushort FamilyInet = 2;

        /// <summary>
        /// IBM code page 1047 to ISO 8859-1 (the reference's EBCDIC-to-ASCII table), built from
        /// the host's code-page tables.
        /// </summary>
        private static readonly byte[] s_ebcdicToAscii = BuildTable(true);

        /// <summary>ISO 8859-1 to IBM code page 1047, the inverse.</summary>
        private static readonly byte[] s_asciiToEbcdic = BuildTable(false);

        /// <summary>Slots: a <see cref="Conversation"/> or a buffer (<see cref="byte"/> array); null = free.</summary>
        private readonly object?[] _slots = new object?[TableSize];

        /// <summary>The host sockets by the program's socket number; null = not open.</summary>
        private readonly Socket?[] _sockets = new Socket?[TableSize];

        /// <summary>The program's blocking flag per socket (true until function 15 says otherwise).</summary>
        private readonly bool[] _blocking = new bool[TableSize];

        /// <summary>A connect started on the socket and not yet seen finished.</summary>
        private readonly bool[] _connecting = new bool[TableSize];

        /// <summary>Last error per socket (function 2).</summary>
        private readonly int[] _errors = new int[TableSize];

        /// <summary>Select state per socket (function 17), made by sub-function 0.</summary>
        private readonly SelectState?[] _selects = new SelectState?[TableSize];

        /// <summary>Last error not tied to a socket (function 3).</summary>
        private int _generalError;

        /// <summary>Set by <see cref="Dispose"/>.</summary>
        private bool _disposed;

        /// <summary>Build an empty table: no conversation, no socket.</summary>
        public S370HostTcpIp()
        {
            for (int i = 0; i < TableSize; i++) _blocking[i] = true;
        }

        /// <summary>Gets the number of open sockets (for tests and the debugger).</summary>
        public int OpenSockets
        {
            get
            {
                int n = 0;
                for (int i = 0; i < TableSize; i++)
                {
                    if (_sockets[i] != null) n++;
                }

                return n;
            }
        }

        /// <summary>Convert one byte from IBM code page 1047 to ISO 8859-1.</summary>
        /// <param name="ebcdic">The EBCDIC byte.</param>
        /// <returns>The ISO 8859-1 byte.</returns>
        public static byte EbcdicToAscii(byte ebcdic) => s_ebcdicToAscii[ebcdic];

        /// <summary>Convert one byte from ISO 8859-1 to IBM code page 1047.</summary>
        /// <param name="ascii">The ISO 8859-1 byte.</param>
        /// <returns>The EBCDIC byte.</returns>
        public static byte AsciiToEbcdic(byte ascii) => s_asciiToEbcdic[ascii];

        /// <summary>
        /// The buffer in a slot, for the instruction's copy loop; null when the slot holds no buffer.
        /// </summary>
        /// <param name="slot">The slot number from R2.</param>
        /// <returns>The buffer or null.</returns>
        public byte[]? Buffer(uint slot) => slot < TableSize ? _slots[slot] as byte[] : null;

        /// <summary>
        /// The first host call of the instruction (R0 was 0). R3 = 0: a new conversation with an
        /// input buffer of R1 bytes; R14 = its number, R2 = the buffer's slot. R3 not 0: the
        /// conversation in R14 hands back its result: R1 = output length, R2 = output slot,
        /// R4 = return code.
        /// </summary>
        /// <param name="r">The registers.</param>
        /// <returns><see cref="S370HostTcpIpStep.Done"/>, or Error when R14 names no conversation.</returns>
        public S370HostTcpIpStep Begin(S370Registers r)
        {
            if (r.GetGeneral(3) == 0)
            {
                Conversation c = new Conversation();
                c.Slot = FindSlot(c);
                uint length = r.GetGeneral(1);

                // One byte more for the terminating zero the name lookup reads up to.
                c.Input = new byte[(long)length + 1];
                c.InputSlot = FindSlot(c.Input);
                r.SetGeneral(14, (uint)c.Slot);
                r.SetGeneral(2, (uint)c.InputSlot);
                return S370HostTcpIpStep.Done;
            }

            Conversation? t = ConversationAt(r.GetGeneral(14));
            if (t == null) return S370HostTcpIpStep.Error;
            r.SetGeneral(1, t.Output == null ? 0u : (uint)t.Output.Length);
            r.SetGeneral(2, (uint)t.OutputSlot);
            r.SetGeneral(4, (uint)t.ReturnCode);
            return S370HostTcpIpStep.Done;
        }

        /// <summary>
        /// The second host call (after the copy). R3 = 0: run function R7 with R8 and R9 for the
        /// conversation in R14. R3 not 0: end the conversation, free its buffers, R14 = 0.
        /// </summary>
        /// <param name="r">The registers.</param>
        /// <returns>Done, Wait (call again: the host work is not finished) or Error.</returns>
        public S370HostTcpIpStep Finish(S370Registers r)
        {
            Conversation? t = ConversationAt(r.GetGeneral(14));
            if (t == null) return S370HostTcpIpStep.Error;
            if (r.GetGeneral(3) == 0)
            {
                return Run(r.GetGeneral(7), (int)r.GetGeneral(8), (int)r.GetGeneral(9), t);
            }

            _slots[t.InputSlot] = null;
            if (t.Output != null) _slots[t.OutputSlot] = null;
            _slots[t.Slot] = null;
            r.SetGeneral(14, 0);
            return S370HostTcpIpStep.Done;
        }

        /// <summary>Close every host socket and drop every conversation.</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            for (int i = 0; i < TableSize; i++)
            {
                _sockets[i]?.Dispose();
                _sockets[i] = null;
                _slots[i] = null;
            }
        }

        /// <summary>Make one conversion table from the host's IBM code page 1047.</summary>
        /// <param name="fromEbcdic">True for EBCDIC to ISO 8859-1, false for the inverse.</param>
        /// <returns>The 256-byte table.</returns>
        private static byte[] BuildTable(bool fromEbcdic)
        {
            Encoding cp1047 = CodePagesEncodingProvider.Instance.GetEncoding(1047)
                ?? throw new InvalidOperationException("The host has no IBM code page 1047 table.");
            byte[] all = new byte[256];
            for (int i = 0; i < 256; i++) all[i] = (byte)i;
            string text = cp1047.GetString(all);
            byte[] table = new byte[256];
            for (int e = 0; e < 256; e++)
            {
                int latin1 = text[e];
                if (latin1 > 0xFF) throw new InvalidOperationException("IBM code page 1047 maps outside ISO 8859-1.");
                if (fromEbcdic) table[e] = (byte)latin1;
                else table[latin1] = (byte)e;
            }

            return table;
        }

        /// <summary>Put an object in the first free slot (the last slot when all are used, as the reference).</summary>
        /// <param name="o">The conversation or buffer.</param>
        /// <returns>The slot number.</returns>
        private int FindSlot(object o)
        {
            int i = 0;
            while (_slots[i] != null && i < TableSize - 1) i++;
            _slots[i] = o;
            return i;
        }

        /// <summary>The conversation in a slot, or null.</summary>
        /// <param name="slot">The slot number.</param>
        /// <returns>The conversation or null.</returns>
        private Conversation? ConversationAt(uint slot) => slot < TableSize ? _slots[slot] as Conversation : null;

        /// <summary>Give a conversation an output buffer in a new slot.</summary>
        /// <param name="t">The conversation.</param>
        /// <param name="output">The output bytes.</param>
        private void SetOutput(Conversation t, byte[] output)
        {
            t.Output = output;
            t.OutputSlot = FindSlot(output);
        }

        /// <summary>True (and return code -1) when a socket number names no open socket.</summary>
        /// <param name="s">The socket number.</param>
        /// <param name="t">The conversation.</param>
        /// <returns>True when it is not a socket.</returns>
        private bool NotSocket(int s, Conversation t)
        {
            if (s < 1 || s >= TableSize || _sockets[s] == null)
            {
                t.ReturnCode = -1;
                return true;
            }

            return false;
        }

        /// <summary>The first socket number not in use (1 and up), or 0 when none is free.</summary>
        /// <returns>The number or 0.</returns>
        private int FreeSocketNumber()
        {
            for (int m = 1; m < TableSize; m++)
            {
                if (_sockets[m] == null) return m;
            }

            return 0;
        }

        /// <summary>
        /// The reference's error number for a host socket error: its BSD numbers, which are the
        /// Windows socket error numbers less 10000 (for example 10035 would block = 35, 10061
        /// refused = 61). An error outside that list is passed on unchanged.
        /// </summary>
        /// <param name="error">The host error.</param>
        /// <returns>The error number for the program.</returns>
        private static int ErrorNumber(SocketError error)
        {
            int code = (int)error;
            int bsd = code - 10000;
            if (bsd == ErrorInvalidArgument || bsd == ErrorTooManyOpen || (bsd >= 35 && bsd <= 71)) return bsd;
            return code;
        }

        /// <summary>Run one socket function (the reference's function list, by R7 bits 24-31).</summary>
        /// <param name="func">R7: function in bits 24-31, a socket number in bits 0-15 for some.</param>
        /// <param name="aux1">R8.</param>
        /// <param name="aux2">R9.</param>
        /// <param name="t">The conversation.</param>
        /// <returns>Done or Wait.</returns>
        private S370HostTcpIpStep Run(uint func, int aux1, int aux2, Conversation t)
        {
            int m;
            switch (func & 0xFF)
            {
                case 1:
                    // INITAPI.
                    t.ReturnCode = 0;
                    return S370HostTcpIpStep.Done;
                case 2:
                    // GETERRORS: the socket's last error; error 38 when it is not a socket.
                    t.ReturnCode = NotSocket(aux1, t) ? ErrorNotSocket : _errors[aux1];
                    return S370HostTcpIpStep.Done;
                case 3:
                    // GETERROR: the last error not tied to a socket.
                    t.ReturnCode = _generalError;
                    return S370HostTcpIpStep.Done;
                case 4:
                    return HostByName(t);
                case 5:
                    OpenSocket(aux1, aux2, t);
                    return S370HostTcpIpStep.Done;
                case 6:
                    Bind((int)(func >> 16), aux1, aux2, t);
                    return S370HostTcpIpStep.Done;
                case 7:
                    Connect((int)(func >> 16), aux1, aux2, t);
                    return S370HostTcpIpStep.Done;
                case 8:
                    Listen(aux1, aux2, t);
                    return S370HostTcpIpStep.Done;
                case 9:
                    Accept(aux1, t);
                    return S370HostTcpIpStep.Done;
                case 10:
                    return Send(aux1, t);
                case 11:
                    Receive(aux1, aux2, t);
                    return S370HostTcpIpStep.Done;
                case 12:
                    // CLOSE: any number in range; return code 0 always.
                    if (aux1 > 0 && aux1 < TableSize)
                    {
                        _sockets[aux1]?.Dispose();
                        _sockets[aux1] = null;
                        _blocking[aux1] = true;
                        _connecting[aux1] = false;
                    }

                    t.ReturnCode = 0;
                    return S370HostTcpIpStep.Done;
                case 13:
                    Convert(t, s_ebcdicToAscii);
                    return S370HostTcpIpStep.Done;
                case 14:
                    Convert(t, s_asciiToEbcdic);
                    return S370HostTcpIpStep.Done;
                case 15:
                    m = (int)(func >> 16);
                    if (NotSocket(m, t)) return S370HostTcpIpStep.Done;
                    if (aux1 == 1)
                    {
                        // Blocking flag: R9 not zero = non-blocking.
                        _blocking[m] = aux2 == 0;
                        t.ReturnCode = 0;
                    }
                    else
                    {
                        // Bytes waiting to be read.
                        t.ReturnCode = _sockets[m]!.Available;
                    }

                    return S370HostTcpIpStep.Done;
                case 16:
                    SocketName(aux1, t, false);
                    return S370HostTcpIpStep.Done;
                case 17:
                    Select((int)(func >> 16), aux1, aux2, t);
                    return S370HostTcpIpStep.Done;
                case 18:
                    return HostByAddress(aux1, t);
                case 19:
                    SocketName(aux1, t, true);
                    return S370HostTcpIpStep.Done;
                default:
                    t.ReturnCode = 0;
                    return S370HostTcpIpStep.Done;
            }
        }

        /// <summary>
        /// Function 4, GETHOSTBYNAME: the input is an EBCDIC name ending at a blank or a zero
        /// byte; return code = its first IPv4 address, 0 when it has none (error in function 3).
        /// The lookup runs on the host's thread pool; the instruction waits for it.
        /// </summary>
        /// <param name="t">The conversation.</param>
        /// <returns>Done or Wait.</returns>
        private S370HostTcpIpStep HostByName(Conversation t)
        {
            if (t.Lookup == null)
            {
                StringBuilder name = new StringBuilder();
                byte[] input = t.Input!;
                for (int k = 0; k < input.Length && input[k] != 0; k++)
                {
                    byte a = s_ebcdicToAscii[input[k]];
                    if (a == 0x20) break;
                    name.Append((char)a);
                }

                t.Lookup = Dns.GetHostAddressesAsync(name.ToString());
            }

            if (!t.Lookup.IsCompleted) return S370HostTcpIpStep.Wait;
            Task<IPAddress[]> lookup = (Task<IPAddress[]>)t.Lookup;
            t.Lookup = null;
            t.ReturnCode = 0;
            if (!lookup.IsCompletedSuccessfully)
            {
                _generalError = LookupError(lookup.Exception);
                return S370HostTcpIpStep.Done;
            }

            IPAddress[] found = lookup.Result;
            for (int i = 0; i < found.Length; i++)
            {
                if (found[i].AddressFamily == AddressFamily.InterNetwork)
                {
                    t.ReturnCode = (int)ToUInt(found[i]);
                    break;
                }
            }

            return S370HostTcpIpStep.Done;
        }

        /// <summary>
        /// Function 18, GETHOSTBYADDR: R8 is an IPv4 address; the output is the host name in
        /// EBCDIC and the return code its length, 0 when there is none. Waits as function 4.
        /// </summary>
        /// <param name="address">The address.</param>
        /// <param name="t">The conversation.</param>
        /// <returns>Done or Wait.</returns>
        private S370HostTcpIpStep HostByAddress(int address, Conversation t)
        {
            if (t.Lookup == null) t.Lookup = Dns.GetHostEntryAsync(ToAddress((uint)address));
            if (!t.Lookup.IsCompleted) return S370HostTcpIpStep.Wait;
            Task<IPHostEntry> lookup = (Task<IPHostEntry>)t.Lookup;
            t.Lookup = null;
            t.ReturnCode = 0;
            if (!lookup.IsCompletedSuccessfully)
            {
                _generalError = LookupError(lookup.Exception);
                return S370HostTcpIpStep.Done;
            }

            string name = lookup.Result.HostName;
            if (name.Length == 0) return S370HostTcpIpStep.Done;
            byte[] output = new byte[name.Length];
            for (int k = 0; k < output.Length; k++) output[k] = s_asciiToEbcdic[(byte)name[k]];
            SetOutput(t, output);
            t.ReturnCode = output.Length;
            return S370HostTcpIpStep.Done;
        }

        /// <summary>The error number of a failed name lookup.</summary>
        /// <param name="e">The task's exception.</param>
        /// <returns>The error number.</returns>
        private static int LookupError(AggregateException? e)
        {
            Exception? inner = e?.InnerException;
            if (inner is SocketException se) return ErrorNumber(se.SocketErrorCode);
            return ErrorInvalidArgument;
        }

        /// <summary>Function 5, SOCKET: R8 = family (bits 0-15) and type (bits 16-31), R9 = protocol; return code = the socket number or -1.</summary>
        /// <param name="aux1">Family and type.</param>
        /// <param name="aux2">Protocol.</param>
        /// <param name="t">The conversation.</param>
        private void OpenSocket(int aux1, int aux2, Conversation t)
        {
            int m = FreeSocketNumber();
            if (m == 0)
            {
                _generalError = ErrorTooManyOpen;
                t.ReturnCode = -1;
                return;
            }

            try
            {
                Socket s = new Socket((AddressFamily)(aux1 >> 16), (SocketType)(aux1 & 0xFFFF), (ProtocolType)aux2);
                s.Blocking = false;
                _sockets[m] = s;
                _errors[m] = 0;
                _blocking[m] = true;
                _connecting[m] = false;
                t.ReturnCode = m;
            }
            catch (SocketException e)
            {
                _generalError = ErrorNumber(e.SocketErrorCode);
                t.ReturnCode = -1;
            }
            catch (ArgumentException)
            {
                _generalError = ErrorInvalidArgument;
                t.ReturnCode = -1;
            }
            catch (NotSupportedException)
            {
                _generalError = ErrorInvalidArgument;
                t.ReturnCode = -1;
            }
        }

        /// <summary>Function 6, BIND: socket in R7 bits 0-15, R8 = IPv4 address, R9 = family (bits 0-15) and port (bits 16-31).</summary>
        /// <param name="m">The socket number.</param>
        /// <param name="aux1">The address.</param>
        /// <param name="aux2">Family and port.</param>
        /// <param name="t">The conversation.</param>
        private void Bind(int m, int aux1, int aux2, Conversation t)
        {
            if (NotSocket(m, t)) return;
            try
            {
                _sockets[m]!.Bind(new IPEndPoint(ToAddress((uint)aux1), aux2 & 0xFFFF));
                t.ReturnCode = 0;
            }
            catch (SocketException e)
            {
                _errors[m] = ErrorNumber(e.SocketErrorCode);
                t.ReturnCode = -1;
            }
        }

        /// <summary>
        /// Function 7, CONNECT: as BIND for the registers. 0 when connected; while the connect is
        /// on its way, -2 for a blocking socket and -1 (error 35 or 37 in function 2) for a
        /// non-blocking one; -1 when it failed.
        /// </summary>
        /// <param name="m">The socket number.</param>
        /// <param name="aux1">The address.</param>
        /// <param name="aux2">Family and port.</param>
        /// <param name="t">The conversation.</param>
        private void Connect(int m, int aux1, int aux2, Conversation t)
        {
            if (NotSocket(m, t)) return;
            Socket s = _sockets[m]!;
            if (!_connecting[m])
            {
                if (s.Connected)
                {
                    _errors[m] = ErrorIsConnected;
                    t.ReturnCode = 0;
                    return;
                }

                try
                {
                    s.Connect(new IPEndPoint(ToAddress((uint)aux1), aux2 & 0xFFFF));
                    t.ReturnCode = 0;
                    return;
                }
                catch (SocketException e)
                {
                    int error = ErrorNumber(e.SocketErrorCode);
                    _errors[m] = error;
                    if (error != ErrorWouldBlock && error != 36 && error != ErrorAlready)
                    {
                        t.ReturnCode = -1;
                        return;
                    }

                    _connecting[m] = true;
                    t.ReturnCode = _blocking[m] ? MustWait : -1;
                    return;
                }
            }

            // A connect is on its way: writable = connected, error = failed (zero timeout).
            if (s.Poll(0, SelectMode.SelectError))
            {
                _connecting[m] = false;
                object? soError = s.GetSocketOption(SocketOptionLevel.Socket, SocketOptionName.Error);
                _errors[m] = soError is int code ? ErrorNumber((SocketError)code) : ErrorInvalidArgument;
                t.ReturnCode = -1;
                return;
            }

            if (s.Poll(0, SelectMode.SelectWrite))
            {
                _connecting[m] = false;
                _errors[m] = ErrorIsConnected;
                t.ReturnCode = 0;
                return;
            }

            _errors[m] = ErrorAlready;
            t.ReturnCode = _blocking[m] ? MustWait : -1;
        }

        /// <summary>Function 8, LISTEN: R8 = socket, R9 = backlog (0 = the host's maximum).</summary>
        /// <param name="m">The socket number.</param>
        /// <param name="backlog">The backlog.</param>
        /// <param name="t">The conversation.</param>
        private void Listen(int m, int backlog, Conversation t)
        {
            if (NotSocket(m, t)) return;
            try
            {
                _sockets[m]!.Listen(backlog == 0 ? (int)SocketOptionName.MaxConnections : backlog);
                t.ReturnCode = 0;
            }
            catch (SocketException e)
            {
                _errors[m] = ErrorNumber(e.SocketErrorCode);
                t.ReturnCode = -1;
            }
        }

        /// <summary>
        /// Function 9, ACCEPT: R8 = listening socket. Return code = the new socket number, output
        /// = the peer's socket address; nothing waiting: -2 (blocking) or -1 with error 35.
        /// </summary>
        /// <param name="m">The listening socket.</param>
        /// <param name="t">The conversation.</param>
        private void Accept(int m, Conversation t)
        {
            if (NotSocket(m, t)) return;
            int n = FreeSocketNumber();
            if (n == 0)
            {
                _errors[m] = ErrorTooManyOpen;
                t.ReturnCode = -1;
                return;
            }

            Socket listener = _sockets[m]!;
            if (!listener.Poll(0, SelectMode.SelectRead))
            {
                NothingWaiting(m, t);
                return;
            }

            try
            {
                Socket accepted = listener.Accept();
                accepted.Blocking = false;
                _sockets[n] = accepted;
                _errors[n] = 0;
                _blocking[n] = true;
                _connecting[n] = false;
                SetOutput(t, SocketAddress(accepted.RemoteEndPoint as IPEndPoint));
                t.ReturnCode = n;
            }
            catch (SocketException e)
            {
                _errors[m] = ErrorNumber(e.SocketErrorCode);
                t.ReturnCode = -1;
            }
        }

        /// <summary>
        /// Function 10, SEND: R8 = socket; the input buffer (its length, the trailing zero not
        /// counted) goes out; return code = bytes sent. The reference's host send blocks until
        /// the host has taken all of it; here the instruction waits for that (see the class
        /// remarks).
        /// </summary>
        /// <param name="m">The socket number.</param>
        /// <param name="t">The conversation.</param>
        /// <returns>Done or Wait.</returns>
        private S370HostTcpIpStep Send(int m, Conversation t)
        {
            if (NotSocket(m, t)) return S370HostTcpIpStep.Done;
            int length = t.Input!.Length - 1;
            try
            {
                while (t.Sent < length)
                {
                    int n = _sockets[m]!.Send(t.Input, t.Sent, length - t.Sent, SocketFlags.None, out SocketError error);
                    if (error == SocketError.WouldBlock) return S370HostTcpIpStep.Wait;
                    if (error != SocketError.Success)
                    {
                        _errors[m] = ErrorNumber(error);
                        t.Sent = 0;
                        t.ReturnCode = -1;
                        return S370HostTcpIpStep.Done;
                    }

                    t.Sent += n;
                }
            }
            catch (SocketException e)
            {
                _errors[m] = ErrorNumber(e.SocketErrorCode);
                t.Sent = 0;
                t.ReturnCode = -1;
                return S370HostTcpIpStep.Done;
            }

            t.ReturnCode = t.Sent;
            t.Sent = 0;
            return S370HostTcpIpStep.Done;
        }

        /// <summary>
        /// Function 11, RECV: R8 = socket, R9 = most bytes to take. Output = what came (0 bytes
        /// when the peer closed), return code = its length; nothing waiting: -2 or -1 with error 35.
        /// </summary>
        /// <param name="m">The socket number.</param>
        /// <param name="most">Most bytes.</param>
        /// <param name="t">The conversation.</param>
        private void Receive(int m, int most, Conversation t)
        {
            if (NotSocket(m, t)) return;
            Socket s = _sockets[m]!;
            if (!s.Poll(0, SelectMode.SelectRead))
            {
                NothingWaiting(m, t);
                return;
            }

            byte[] buffer = new byte[Math.Max(most, 0)];
            int size = s.Receive(buffer, 0, buffer.Length, SocketFlags.None, out SocketError error);
            if (error != SocketError.Success)
            {
                _errors[m] = ErrorNumber(error);
                t.ReturnCode = -1;
                return;
            }

            if (size != buffer.Length) Array.Resize(ref buffer, size);
            SetOutput(t, buffer);
            t.ReturnCode = size;
        }

        /// <summary>Nothing waiting on a socket: -2 for a blocking socket, else -1 with error 35.</summary>
        /// <param name="m">The socket number.</param>
        /// <param name="t">The conversation.</param>
        private void NothingWaiting(int m, Conversation t)
        {
            if (_blocking[m])
            {
                t.ReturnCode = MustWait;
                return;
            }

            _errors[m] = ErrorWouldBlock;
            t.ReturnCode = -1;
        }

        /// <summary>Functions 13 and 14: the input converted byte by byte into the output; return code = its length.</summary>
        /// <param name="t">The conversation.</param>
        /// <param name="table">The table.</param>
        private void Convert(Conversation t, byte[] table)
        {
            byte[] input = t.Input!;
            byte[] output = new byte[input.Length - 1];
            for (int k = 0; k < output.Length; k++) output[k] = table[input[k]];
            SetOutput(t, output);
            t.ReturnCode = output.Length;
        }

        /// <summary>Functions 16 (GETSOCKNAME) and 19 (GETPEERNAME): R8 = socket; output = the socket address, return code 0 or -1.</summary>
        /// <param name="m">The socket number.</param>
        /// <param name="t">The conversation.</param>
        /// <param name="peer">True for the peer's address.</param>
        private void SocketName(int m, Conversation t, bool peer)
        {
            if (NotSocket(m, t)) return;
            Socket s = _sockets[m]!;
            IPEndPoint? end;
            try
            {
                end = (peer ? s.RemoteEndPoint : s.LocalEndPoint) as IPEndPoint;
            }
            catch (SocketException e)
            {
                _errors[m] = ErrorNumber(e.SocketErrorCode);
                end = null;
            }

            SetOutput(t, SocketAddress(end));
            if (end == null)
            {
                if (_errors[m] == 0) _errors[m] = peer ? 57 : ErrorInvalidArgument;
                t.ReturnCode = -1;
                return;
            }

            t.ReturnCode = 0;
        }

        /// <summary>
        /// Function 17, SELECT, for the socket in R7 bits 0-15; R8 = sub-function, R9 = highest
        /// socket number + 1. 0 start; 1, 2, 3 read the read, write and exception sets from the
        /// input; 4 test them with a zero timeout (return code = ready count, -2 when none);
        /// 5, 6, 7 write the ready read, write and exception sets to the output; 8 finish. A set
        /// is 32-bit big-endian words, socket n at bit (n mod 32) of word n / 32.
        /// </summary>
        /// <param name="m">The socket the select state belongs to.</param>
        /// <param name="sub">The sub-function.</param>
        /// <param name="limit">Highest socket number + 1.</param>
        /// <param name="t">The conversation.</param>
        private void Select(int m, int sub, int limit, Conversation t)
        {
            if (NotSocket(m, t)) return;
            limit = Math.Clamp(limit, 0, TableSize);
            SelectState? st = _selects[m];
            switch (sub & 0xFF)
            {
                case 0:
                    st ??= new SelectState();
                    _selects[m] = st;
                    Array.Clear(st.In);
                    st.Length = 0;
                    st.Invalid = false;
                    t.ReturnCode = 0;
                    return;
                case 1:
                case 2:
                case 3:
                    if (st == null) break;
                    {
                        byte[] input = t.Input!;
                        int setLength = input.Length - 1;
                        st.Length = setLength;
                        int set = (sub & 0xFF) - 1;
                        for (int i = 0; i < limit; i++)
                        {
                            if (!BitSet(input, setLength, i)) continue;
                            if (_sockets[i] == null) st.Invalid = true;
                            else st.In[(set * TableSize) + i] = true;
                        }
                    }

                    t.ReturnCode = 0;
                    return;
                case 4:
                    if (st == null) break;
                    if (st.Invalid)
                    {
                        _errors[m] = ErrorNotSocket;
                        t.ReturnCode = -1;
                        return;
                    }

                    {
                        int ready = 0;
                        for (int set = 0; set < 3; set++)
                        {
                            SelectMode mode = set == 0 ? SelectMode.SelectRead : set == 1 ? SelectMode.SelectWrite : SelectMode.SelectError;
                            for (int i = 0; i < TableSize; i++)
                            {
                                int k = (set * TableSize) + i;
                                bool r = st.In[k] && _sockets[i] != null && _sockets[i]!.Poll(0, mode);
                                st.Out[k] = r;
                                if (r) ready++;
                            }
                        }

                        t.ReturnCode = ready == 0 ? MustWait : ready;
                    }

                    return;
                case 5:
                case 6:
                case 7:
                    if (st == null) break;
                    {
                        int set = (sub & 0xFF) - 5;
                        byte[] output = new byte[st.Length];
                        for (int i = 0; i < limit; i++)
                        {
                            if (_sockets[i] != null && st.Out[(set * TableSize) + i]) SetBit(output, i);
                        }

                        SetOutput(t, output);
                    }

                    t.ReturnCode = 0;
                    return;
                case 8:
                    _selects[m] = null;
                    t.ReturnCode = 0;
                    return;
            }

            // A sub-function before the start, or one the reference does not have: nothing.
            if (st == null && (sub & 0xFF) >= 1 && (sub & 0xFF) <= 7)
            {
                _errors[m] = ErrorInvalidArgument;
                t.ReturnCode = -1;
            }
        }

        /// <summary>Test socket bit n of a set of big-endian words.</summary>
        /// <param name="set">The bytes.</param>
        /// <param name="length">Bytes of the set (whole words only are read).</param>
        /// <param name="n">The socket number.</param>
        /// <returns>True when the bit is one.</returns>
        private static bool BitSet(byte[] set, int length, int n)
        {
            int word = n >> 5;
            if ((word * 4) + 4 > length) return false;
            int bit = n & 31;
            int byteIndex = (word * 4) + 3 - (bit >> 3);
            return (set[byteIndex] & (1 << (bit & 7))) != 0;
        }

        /// <summary>Set socket bit n in a set of big-endian words (bits past the set are dropped).</summary>
        /// <param name="set">The bytes.</param>
        /// <param name="n">The socket number.</param>
        private static void SetBit(byte[] set, int n)
        {
            int word = n >> 5;
            if ((word * 4) + 4 > set.Length) return;
            int bit = n & 31;
            set[(word * 4) + 3 - (bit >> 3)] |= (byte)(1 << (bit & 7));
        }

        /// <summary>A 16-byte socket address: family 2, port, IPv4 address (all big-endian), 8 zeros. Zeros when there is no end point.</summary>
        /// <param name="end">The end point or null.</param>
        /// <returns>The bytes.</returns>
        private static byte[] SocketAddress(IPEndPoint? end)
        {
            byte[] b = new byte[SocketAddressSize];
            if (end == null) return b;
            b[0] = FamilyInet >> 8;
            b[1] = FamilyInet & 0xFF;
            b[2] = (byte)(end.Port >> 8);
            b[3] = (byte)end.Port;
            if (end.Address.AddressFamily == AddressFamily.InterNetwork)
            {
                uint a = ToUInt(end.Address);
                b[4] = (byte)(a >> 24);
                b[5] = (byte)(a >> 16);
                b[6] = (byte)(a >> 8);
                b[7] = (byte)a;
            }

            return b;
        }

        /// <summary>An IPv4 address from its 32-bit value (first byte in bits 0-7).</summary>
        /// <param name="value">The value.</param>
        /// <returns>The address.</returns>
        private static IPAddress ToAddress(uint value)
        {
            byte[] b = new byte[] { (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value };
            return new IPAddress(b);
        }

        /// <summary>The 32-bit value of an IPv4 address (first byte in bits 0-7).</summary>
        /// <param name="address">The address.</param>
        /// <returns>The value.</returns>
        private static uint ToUInt(IPAddress address)
        {
            byte[] b = address.GetAddressBytes();
            return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
        }

        /// <summary>One conversation: input, output, return code, and host work still going on.</summary>
        private sealed class Conversation
        {
            /// <summary>Gets or sets the conversation's own slot (what R14 holds).</summary>
            public int Slot { get; set; }

            /// <summary>Gets or sets the input buffer (length + 1 bytes, the last one zero).</summary>
            public byte[]? Input { get; set; }

            /// <summary>Gets or sets the input buffer's slot.</summary>
            public int InputSlot { get; set; }

            /// <summary>Gets or sets the output buffer; null when the function made none.</summary>
            public byte[]? Output { get; set; }

            /// <summary>Gets or sets the output buffer's slot.</summary>
            public int OutputSlot { get; set; }

            /// <summary>Gets or sets the function's return code (R4 on the second call).</summary>
            public int ReturnCode { get; set; }

            /// <summary>Gets or sets a name lookup still running (functions 4 and 18).</summary>
            public Task? Lookup { get; set; }

            /// <summary>Gets or sets the bytes of a SEND the host has taken so far.</summary>
            public int Sent { get; set; }
        }

        /// <summary>One socket's select sets: in and out flags for read, write and exception, by socket number.</summary>
        private sealed class SelectState
        {
            /// <summary>Gets the sockets asked for, three sets of <see cref="TableSize"/>.</summary>
            public bool[] In { get; } = new bool[3 * TableSize];

            /// <summary>Gets the sockets found ready by the last test.</summary>
            public bool[] Out { get; } = new bool[3 * TableSize];

            /// <summary>Gets or sets the length of the last set read (the output sets have it too).</summary>
            public int Length { get; set; }

            /// <summary>Gets or sets a value indicating whether a set named a socket that is not open.</summary>
            public bool Invalid { get; set; }
        }
    }
}
