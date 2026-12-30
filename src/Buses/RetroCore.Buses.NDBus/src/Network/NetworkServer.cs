//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

using static RetroCore.Buses.NDBus.Network.NetworkServer;

namespace RetroCore.Buses.NDBus.Network
{

    /// <summary>
    /// Enums for Telnet IAC's
    /// 
    /// TELNET PROTOCOL SPECIFICATION
    /// https://datatracker.ietf.org/doc/html/rfc854
    ///
    /// TELNET OPTION SPECIFICATIONS
    /// https://datatracker.ietf.org/doc/html/rfc855
    /// </summary>
    public enum TelnetOptionCode
    {
        SE = 240,
        NOP = 241,
        DataMark = 242,
        Break = 243,
        InterruptProcess = 244,
        AbortOutput = 245,
        AreYouThere = 246,
        EraseCharacter = 247,
        EraseLine = 248,
        GoAhead = 249,
        SB = 250,


        WILL = 251,
        WONT = 252,
        DO = 253,
        DONT = 254,
        IAC = 255,

        // Common Telnet Options

        /// <summary>
        /// Telnet Echo Option
        /// https://datatracker.ietf.org/doc/html/rfc857
        /// </summary>
        ECHO = 1,

        /// <summary>
        ///  Telnet Linemode Option
        /// https://datatracker.ietf.org/doc/html/rfc1184
        /// </summary>
        LINEMODE = 34,

        /// <summary>
        /// Telnet Window Size Option
        /// https://datatracker.ietf.org/doc/html/rfc1073
        /// </summary>
        NAWS = 31,

        /// <summary>
        /// Telnet Environment Option
        /// https://datatracker.ietf.org/doc/html/rfc858
        /// </summary>
        SGA = 3,

        /// <summary>
        /// Telnet Terminal-Type Option
        /// 
        /// https://www.rfc-editor.org/rfc/rfc1091
        /// </summary>
        TTYPE = 24,

        /// <summary>
        /// Telnet Environment Option
        /// https://datatracker.ietf.org/doc/html/rfc1408
        /// </summary>
        ENVIRON = 36,


        /// <summary>
        /// Telnet Environment Option
        /// https://datatracker.ietf.org/doc/html/rfc1572
        /// </summary>
        NEW_ENVIRON = 39,

        // Additional Telnet Options (Extend as needed)
        // OPTION_NAME = OPTION_CODE,
    }


    // Reference: https://docs.microsoft.com/en-us/dotnet/framework/network-programming/asynchronous-server-socket-example
    public class ConnectionState : IDisposable
    {
        // Network server connection ID
        public int ID = 0;

        /// <summary>
        /// ID that the parent has assigned to this connection
        /// </summary>
        public int DeviceIDReference = 0;


        public Socket clientSocket = null;

        /// <summary>
        /// Buffer to keep the text needed to be sent
        /// </summary>
        public string sendData = "";
        private bool disposedValue;
        private TextEncoding textEncoding;


        /// <summary>
        /// Send the data, but append \r\n
        /// </summary>
        /// <param name="text"></param>
        internal void SendDataLine(string text)
        {
            SendData(text + "\r\n");
        }

        public bool SendData(string text)
        {
            sendData += text;
            return true;
        }

        public bool SendData(byte btext)
        {
            sendData += (char)btext;
            return true;
        }

        public bool SendIAC(TelnetOptionCode optionCode)
        {
            byte option = (byte)optionCode;
            sendData += (char)option;
            return true;
        }

        public ConnectionState(int id, TextEncoding useEncoding)
        {
            ID = id;

            textEncoding = useEncoding;
            ConnectedTime = DateTime.Now;
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!disposedValue)
            {
                if (disposing)
                {
                    if (clientSocket != null)
                    {
                        try
                        {
                            clientSocket.Disconnect(false);
                            clientSocket.Close();
                        }
                        catch (Exception ex)
                        {
                            Logger.Dbg($"Unexpected in ConnectionState.Dispose: {ex.Message}");
                        }

                        clientSocket.Dispose();
                        clientSocket = null;
                    }

                }
                disposedValue = true;
            }
        }

        public void Dispose()
        {
            // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }


        /// <summary>
        /// Send data (if there is)
        /// Returns FALSE if something bad happened and connection needs to close
        /// </summary>
        /// <returns></returns>
        internal bool ExecuteTcpSend()
        {
            try
            {
                if (clientSocket == null) return false;

                if (textEncoding == TextEncoding.ASCII)
                    return ExecuteTcpSendOneBytePerChar();

                if (string.IsNullOrEmpty(sendData)) return true;
                if (!clientSocket.Connected) return false;

                byte[] sendBytes;


                switch (textEncoding)
                {
                    case TextEncoding.ASCII:
                        // Not reached since 2026-12-04: ExecuteTcpSendOneBytePerChar above sends this
                        // case. The line is kept so the old behaviour stays readable: this converter
                        // turns every character above 127 into '?' (0x3F).
                        sendBytes = Encoding.ASCII.GetBytes(sendData);
                        break;
                    case TextEncoding.UTF:
                        sendBytes = Encoding.UTF8.GetBytes(sendData);
                        break;
                    default:
                        sendBytes = Encoding.UTF8.GetBytes(sendData);
                        break;
                }


                //clientSocket.SendBufferSize = sendBytes.Length; // By this I hope to send bytes ASAP
                int len = clientSocket.Send(sendBytes);

                this.sentBytes += len;

                sendData = sendData.Substring(len);

                return true;
            }

            catch (SocketException e)
            {
                // SOmething bad happened
                // if (e.ErrorCode == SocketError.ConnectionAborted)//
                // Disconnect!

                return false;

            }
            catch (Exception)
            {
                sendData = null;
                return false;
            }
        }


        /// <summary>
        /// Bytes made from <see cref="sendData"/> that the socket has not taken yet
        /// (<see cref="ExecuteTcpSendOneBytePerChar"/>).
        /// </summary>
        private byte[] _unsentBytes = new byte[256];

        /// <summary>
        /// Index of the first byte in <see cref="_unsentBytes"/> still to send.
        /// </summary>
        private int _unsentStart;

        /// <summary>
        /// Number of bytes in <see cref="_unsentBytes"/> still to send, counted from <see cref="_unsentStart"/>.
        /// </summary>
        private int _unsentCount;

        /// <summary>
        /// Sends the send buffer with one byte per character, so all eight bits reach the client.
        /// Returns false when the connection must be closed.
        /// </summary>
        /// <remarks>
        /// 2026-12-04. Used for <see cref="TextEncoding.ASCII"/>, which is what the terminal ports use.
        /// Before, the buffer went through <c>Encoding.ASCII.GetBytes</c>, and that converter replaces
        /// every character above 127 with '?' (0x3F). An ND terminal line set to 8 bits (input control
        /// bits 11-12 = 00, ND-06.016.01) sends such bytes: NOTIS-BG starts its screen commands with
        /// 0x9B, and the terminal showed "?2;7m" in place of the command. Proved on a real socket by
        /// RetroCore.Machines.ND100.Tests TestTerminalTcpEightBit: 41 9B 80 E6 FE 7F arrived as 41 3F 3F 3F 3F 7F.
        /// Now each character 0-255 is sent as the byte with the same value. Characters below 128 give
        /// the same bytes as before.
        /// The data byte 255 is sent twice: on a telnet connection 255 means "a command follows"
        /// (IAC), and RFC 854 says a data byte 255 is sent as IAC IAC.
        /// A character above 255 cannot be one byte; it is sent as '?', as the old converter did.
        /// The old code also assumed the socket took the whole buffer or a number of bytes equal to a
        /// number of characters; with 255 doubled that is no longer the same count, so the bytes not
        /// yet taken are kept here and sent first on the next call.
        /// </remarks>
        private bool ExecuteTcpSendOneBytePerChar()
        {
            if (_unsentCount == 0)
            {
                if (string.IsNullOrEmpty(sendData)) return true;

                // Worst case every character is 255 and takes two bytes.
                int needed = sendData.Length * 2;
                if (_unsentBytes.Length < needed)
                    _unsentBytes = new byte[needed];

                int n = 0;
                for (int i = 0; i < sendData.Length; i++)
                {
                    char c = sendData[i];
                    byte b = c <= 0xFF ? (byte)c : (byte)'?';
                    _unsentBytes[n++] = b;
                    if (b == (byte)TelnetOptionCode.IAC)
                        _unsentBytes[n++] = b;
                }

                _unsentStart = 0;
                _unsentCount = n;
                sendData = "";
            }

            if (!clientSocket.Connected) return false;

            int len = clientSocket.Send(_unsentBytes, _unsentStart, _unsentCount, SocketFlags.None);

            this.sentBytes += len;
            _unsentStart += len;
            _unsentCount -= len;

            return true;
        }

        /// <summary>
        /// Where the receive side is in the telnet byte stream. It is kept between reads, because a
        /// telnet command can be cut anywhere by TCP: a read can end with the 255, with the verb of
        /// an option request, or in the middle of a subnegotiation. See <see cref="DecodeOneCharPerByte"/>.
        /// </summary>
        /// <remarks>
        /// 2026-12-11. Replaces the flag prevChunkEndedWithIac from 2026-12-04, which only knew one
        /// case: a read that ended with a single 255.
        /// </remarks>
        private TelnetReceiveState _telnetState = TelnetReceiveState.Data;

        /// <summary>
        /// The verb (WILL, WONT, DO or DONT) of the option request being received, while
        /// <see cref="_telnetState"/> is <see cref="TelnetReceiveState.Option"/>.
        /// </summary>
        private TelnetOptionCode _telnetVerb;

        /// <summary>
        /// Turns received bytes into a string with one character per data byte, so all eight bits
        /// reach the machine, and takes the telnet commands out: they are for this server, not for
        /// the machine.
        /// </summary>
        /// <remarks>
        /// 2026-12-04. Used for <see cref="TextEncoding.ASCII"/>. Before, the bytes went through
        /// <c>Encoding.ASCII.GetString</c>, which turns every byte above 127 into '?'
        /// (TestTerminalTcpEightBit: 41 9B E6 80 7F reached the machine as 41 3F 3F 3F 7F).
        ///
        /// 2026-12-11. Until now a telnet command was only handled when it was an option request at
        /// the very start of a read (processIAC); any other command was passed on to the machine as
        /// typed bytes. RetroTerm sends the keepalive "IAC NOP" (FF F1) every 240 seconds; on a
        /// 7-bit ND line FF became DEL and F1 became "q", so SINTRAN got a "q" nobody typed (byte
        /// trace on a D100 copy: FF F1 in, BEL and "q" out, and the next command was "QCHAT").
        /// TestTerminalTcpTelnetCommands shows it: FF F1 43 reached the machine as FF F1 43.
        ///
        /// Now every byte goes through the telnet rules, RFC 854 and RFC 855:
        ///  - IAC IAC (255 255) is one data byte 255.
        ///  - IAC WILL/WONT/DO/DONT + option is an option request. It is answered the same way as
        ///    one at the start of a read (<see cref="AnswerOption"/>) and not passed on.
        ///  - IAC SB ... IAC SE is a subnegotiation. All of it is skipped; inside it IAC IAC is a
        ///    value 255, not the end.
        ///  - IAC + any other command byte (NOP, data mark, break, interrupt process, abort output,
        ///    are you there, erase character, erase line, go ahead, a stray SE) is taken and not
        ///    passed on. None of them is turned into something for the machine: an ND terminal line
        ///    has no signal for them here (a telnet break is NOT made into a line break).
        /// The position in a command is kept in <see cref="_telnetState"/>, so a command cut across
        /// two or more reads is handled the same as one that arrives whole.
        /// </remarks>
        /// <param name="buf">The received bytes.</param>
        /// <param name="len">Number of bytes in <paramref name="buf"/> to decode.</param>
        /// <returns>The characters, one per data byte.</returns>
        private string DecodeOneCharPerByte(byte[] buf, int len)
        {
            StringBuilder sb = new StringBuilder(len + 1);

            for (int i = 0; i < len; i++)
            {
                byte b = buf[i];
                switch (_telnetState)
                {
                    case TelnetReceiveState.Data:
                        if (b == (byte)TelnetOptionCode.IAC)
                            _telnetState = TelnetReceiveState.Iac;
                        else
                            sb.Append((char)b);
                        break;

                    case TelnetReceiveState.Iac:
                        switch ((TelnetOptionCode)b)
                        {
                            case TelnetOptionCode.IAC:
                                // IAC IAC: one data byte 255.
                                sb.Append((char)0xFF);
                                _telnetState = TelnetReceiveState.Data;
                                break;

                            case TelnetOptionCode.WILL:
                            case TelnetOptionCode.WONT:
                            case TelnetOptionCode.DO:
                            case TelnetOptionCode.DONT:
                                _telnetVerb = (TelnetOptionCode)b;
                                _telnetState = TelnetReceiveState.Option;
                                break;

                            case TelnetOptionCode.SB:
                                _telnetState = TelnetReceiveState.Subnegotiation;
                                break;

                            default:
                                // A command of two bytes (NOP and the others): taken, nothing passed on.
                                _telnetState = TelnetReceiveState.Data;
                                break;
                        }
                        break;

                    case TelnetReceiveState.Option:
                        AnswerOption(_telnetVerb, (TelnetOptionCode)b);
                        _telnetState = TelnetReceiveState.Data;
                        break;

                    case TelnetReceiveState.Subnegotiation:
                        if (b == (byte)TelnetOptionCode.IAC)
                            _telnetState = TelnetReceiveState.SubnegotiationIac;
                        break;

                    case TelnetReceiveState.SubnegotiationIac:
                        // IAC SE ends the subnegotiation. IAC IAC is a value 255 inside it; any
                        // other byte after IAC is skipped with the rest.
                        _telnetState = b == (byte)TelnetOptionCode.SE
                            ? TelnetReceiveState.Data
                            : TelnetReceiveState.Subnegotiation;
                        break;
                }
            }

            return sb.ToString();
        }

        public string receivedText;

        public DateTime ConnectedTime { get; internal set; }
        public long sentBytes { get; internal set; }
        public long receivedBytes { get; internal set; }
        public string? DeviceInfo { get; internal set; } = null;


        private byte[] receiveBuf = new byte[1024];

        /// <summary>
        /// True when the previous received chunk ended with CR. Used to swallow the NUL of a
        /// telnet CR-NUL pair that got split across two TCP reads (see ExecuteTcpTryReceive).
        /// </summary>
        private bool prevChunkEndedWithCr = false;

        /// <summary>
        /// 
        /// </summary>
        /// <returns></returns>
        internal bool ExecuteTcpTryReceive()
        {
            if (clientSocket == null) return false;
            if (!clientSocket.Connected) return false;


            try
            {
                if (clientSocket.Poll(10, SelectMode.SelectError))
                {
                    return false;
                }

                if (clientSocket.Poll(10, SelectMode.SelectRead))
                {
                    int avail = clientSocket.Available;
                    if (avail == 0) return false; // the client has disconneced
                    if (avail > 0)
                    {
                        if (avail > receiveBuf.Length)
                            avail = receiveBuf.Length;

                        int len = clientSocket.Receive(receiveBuf, 0, avail, SocketFlags.None);

                        this.receivedBytes += len;

                        if (len == 0) return false; // the client has disconneced

                        // 2026-12-11: not for TextEncoding.ASCII (the terminal ports). There every byte
                        // goes through DecodeOneCharPerByte below, which handles a telnet command
                        // wherever it is in the read and across reads. Running this start-of-read
                        // check as well would read the tail of a command cut by the previous read
                        // as the start of a new one.
                        if ((len >= 3) && receiveBuf[0] == 0xFF && textEncoding != TextEncoding.ASCII) //IAC (Interpret As Command)
                        {
                            len = processIAC(receiveBuf, len); // returns offset into buffer where we dont see IAC commands
                        }

                        if (len > 0)
                        {
                            string received = "";
                            switch (textEncoding)
                            {
                                case TextEncoding.ASCII:
                                    // 2026-12-04: was Encoding.ASCII.GetString(receiveBuf, 0, len),
                                    // which turns every byte above 127 into '?'. See DecodeOneCharPerByte.
                                    received = DecodeOneCharPerByte(receiveBuf, len);
                                    break;
                                case TextEncoding.UTF:
                                    received = Encoding.UTF8.GetString(receiveBuf, 0, len);
                                    break;
                                default:
                                    received = Encoding.UTF8.GetString(receiveBuf, 0, len);
                                    break;
                            }

                            // Telnet NVT sends CR NUL for a bare carriage return - strip
                            // only that padding NUL. Standalone 0x00 bytes must be KEPT:
                            // Ctrl+Space sends NUL and XMSG connect-to uses it as the
                            // exit character. (This used to Replace("\0","") which ate
                            // every NUL on the wire.)
                            received = received.Replace("\r\0", "\r");

                            // The CR-NUL pair can split across two TCP reads: one chunk ends
                            // with CR, the next starts with the padding NUL. Swallow that NUL
                            // too, using the remembered trailing CR from the previous chunk.
                            if (prevChunkEndedWithCr && received.Length > 0 && received[0] == '\0')
                                received = received.Substring(1);
                            // 2026-12-11: a read that held only telnet commands (a keepalive) gives no
                            // characters and leaves the remembered CR as it was, so CR, keepalive, NUL
                            // in three reads is still a CR-NUL pair.
                            if (received.Length > 0)
                                prevChunkEndedWithCr = received[received.Length - 1] == '\r';

                            if (!string.IsNullOrEmpty(received))
                            {
                                if (receivedText == null)
                                    receivedText = received;
                                else
                                    receivedText += received;
                            }

                            return true;
                        }
                    }
                }

                return true;
            }
            catch (SocketException e)
            {
                if (e.SocketErrorCode != SocketError.WouldBlock)
                {
                    Logger.Dbg("SocketException in tryReceive " + e.ToString());
                    return true; // allow this without disconnecting (?)
                }

            }
            catch (Exception ex)
            {

                Logger.Dbg("Exception in tryReceive " + ex.ToString());
                return false;
            }

            return false;
        }


        bool HaveIac(byte[] buf)
        {
            if (buf == null) return false;
            if (buf.Length < 3) return false;


            if (buf[0] == (byte)TelnetOptionCode.IAC)
            {
                TelnetOptionCode q_option = (TelnetOptionCode)buf[1];
                TelnetOptionCode option = (TelnetOptionCode)buf[2];

                switch (q_option)
                {
                    case TelnetOptionCode.WILL:
                    case TelnetOptionCode.WONT:
                    case TelnetOptionCode.DO:
                    case TelnetOptionCode.DONT:
                        Debug.WriteLine($"Received IAC {q_option} for {option}");
                        return true;

                    default:
                        return false;

                }
            }

            return false;
        }
        private int processIAC(byte[] receiveBuf, int receivedLen)
        {
            int offset = 0;

            while (HaveIac(receiveBuf))
            {
                TelnetOptionCode q_option = (TelnetOptionCode)receiveBuf[1];
                TelnetOptionCode option = (TelnetOptionCode)receiveBuf[2];

                // Remove the 3 bytes we are now going to process
                Array.Copy(receiveBuf, 3, receiveBuf, 0, receiveBuf.Length - 3);
                receivedLen -= 3;

                AnswerOption(q_option, option);
            }

            return receivedLen;
        }

        /// <summary>
        /// Answers one telnet option request from the client.
        /// </summary>
        /// <remarks>
        /// 2026-12-11: moved out of processIAC without change, so a request found in the middle of a
        /// read (<see cref="DecodeOneCharPerByte"/>) gets the same answer as one at the start.
        /// A WONT or DONT from the client gets no answer.
        /// </remarks>
        /// <param name="q_option">The verb: WILL, WONT, DO or DONT.</param>
        /// <param name="option">The option the verb is about.</param>
        private void AnswerOption(TelnetOptionCode q_option, TelnetOptionCode option)
        {
            // Default behavior is to IGNORE EVERYTHIN the client asks for

            if (q_option == TelnetOptionCode.WILL)
            {
                // Telnet Client asks if we WILLing to do something..
                switch (option)
                {

                    case TelnetOptionCode.ECHO:
                        Send_IAC_DO(option);
                        Debug.WriteLine($"Telnet client asking for WILL {option}, sending DO");
                        break;

                    case TelnetOptionCode.LINEMODE:
                    case TelnetOptionCode.NAWS: // Negotiate About Window Size
                    case TelnetOptionCode.SGA:
                    case TelnetOptionCode.TTYPE:
                    case TelnetOptionCode.NEW_ENVIRON:
                    default:
                        Send_IAC_DONT(option);
                        Debug.WriteLine($"Telnet client asking for WILL {option}, sending DONT");
                        break;
                }
            }
            else if (q_option == TelnetOptionCode.DO)
            {
                switch (option)
                {

                    case TelnetOptionCode.LINEMODE:
                    case TelnetOptionCode.SGA:
                    case TelnetOptionCode.ECHO: // https://www.rfc-editor.org/rfc/rfc857
                        Debug.WriteLine($"Client telling me DO {option}, sending no response");
                        break;


                    case TelnetOptionCode.NAWS:
                    case TelnetOptionCode.TTYPE:
                    case TelnetOptionCode.NEW_ENVIRON:
                    default:
                        Send_IAC_WONT(option);
                        Debug.WriteLine($"Telnet client asking for DO {option}, sending WONT");
                        break;
                }
            }
        }

        internal void Flush()
        {
            ExecuteTcpSend();
        }

        internal void AttachSocket(Socket handler)
        {
            clientSocket = handler;
            clientSocket.NoDelay = true;


        }

        internal void InitIACDefault()
        {

            Send_IAC_WILL(TelnetOptionCode.SGA);
            Send_IAC_WILL(TelnetOptionCode.ECHO);
            Send_IAC_WONT(TelnetOptionCode.LINEMODE);
        }


        private void sendIAC(TelnetOptionCode option1, TelnetOptionCode option2)
        {
            byte[] b = new byte[3];
            b[0] = (byte)TelnetOptionCode.IAC;
            b[1] = (byte)option1;
            b[2] = (byte)option2;

            int len = clientSocket.Send(b);
            if (len != 3) Debug.Assert(false);
        }

        internal void Send_IAC_WILL(TelnetOptionCode option)
        {
            sendIAC(TelnetOptionCode.WILL, option);
        }


        internal void Send_IAC_WONT(TelnetOptionCode option)
        {
            sendIAC(TelnetOptionCode.WONT, option);
        }

        internal void Send_IAC_DO(TelnetOptionCode option)
        {
            sendIAC(TelnetOptionCode.DO, option);
        }


        internal void Send_IAC_DONT(TelnetOptionCode option)
        {
            sendIAC(TelnetOptionCode.DONT, option);
        }

        /// <summary>
        /// Where the receive side is in the telnet byte stream (RFC 854, RFC 855).
        /// </summary>
        private enum TelnetReceiveState
        {
            /// <summary>Plain data: the next byte is a character for the machine, or a 255.</summary>
            Data,

            /// <summary>A 255 (IAC) was read: the next byte says which command it is.</summary>
            Iac,

            /// <summary>IAC and WILL, WONT, DO or DONT were read: the next byte is the option.</summary>
            Option,

            /// <summary>Inside a subnegotiation (after IAC SB): bytes are skipped up to IAC SE.</summary>
            Subnegotiation,

            /// <summary>Inside a subnegotiation, a 255 was read: SE ends it, anything else goes on.</summary>
            SubnegotiationIac
        }
    }



    public class ConnectInfo
    {
        public ConnectInfo(int id)
        {
            ConnectionID = id;
            DeviceIDReference = -1;
            Handled = false;
            DeviceInfo = null;
        }
        public int ConnectionID { get; set; }

        public int DeviceIDReference { get; set; }
        public bool Handled { get; set; }
        public string? DeviceInfo { get; set; }
    }

    public class NetworkServer
    {


        public delegate void ReceivedString(ConnectInfo ci, string data);
        public event ReceivedString OnReceivedString;

        public delegate void Connected(ConnectInfo ci);
        public event Connected OnConnected;

        public delegate void DisConnected(ConnectInfo i);
        public event DisConnected OnDisConnected;


        const int DEFAULT_MAX_CONNECTIONS = 10;
        int maxConnections = DEFAULT_MAX_CONNECTIONS;

        Dictionary<int, ConnectionState> connectionStates = new Dictionary<int, ConnectionState>();


        IPEndPoint localEP = null;
        Socket listener = null;
        //WaitHandle waitHandle = null;


        private string _helloMessage;

        // public static ManualResetEvent acceptEvent = new ManualResetEvent(false);
        // public static ManualResetEvent listenerEvent = new ManualResetEvent(false);


        public enum TextEncoding
        {
            ASCII,
            UTF
        }
        TextEncoding textEncoding = TextEncoding.ASCII;

        /// <summary>
        /// Start a TelnetServer on the given port
        /// </summary>
        /// <param name="hostIP">Blank means listening on all IPAdresses.</param>
        /// <param name="port">What port to listen on</param>
        /// <param name="maxClients">Max connection clients</param>
        /// <param name="encoding">What text encoding should we use. ASCII or UTF</param>
        /// <returns></returns>
        public bool StartServer(string hostIP, int port, int maxClients = DEFAULT_MAX_CONNECTIONS, TextEncoding encoding = TextEncoding.ASCII)
        {

            maxConnections = maxClients;
            textEncoding = encoding;

            //IPHostEntry ipHostInfo = Dns.GetHostEntry(Dns.GetHostName());
            //for (int i=0; i < ipHostInfo.AddressList.Count(); i++)
            //{
            //    if (ipHostInfo.AddressList[i].AddressFamily == AddressFamily.InterNetwork)
            //    {
            //        if (ipHostInfo.AddressList[i].Address.CompareTo() .Equals(listenerIP))
            //        {
            //            localEP = new IPEndPoint(ipHostInfo.AddressList[i], port); 
            //        }
            //        break;
            //    }
            //}

            if (string.IsNullOrEmpty(hostIP))
            {
                localEP = new IPEndPoint(IPAddress.Any, port);
            }
            else
            {
                localEP = new IPEndPoint(IPAddress.Parse(hostIP), port);
            }

            if (localEP == null)
            {
                Logger.Dbg("Didnt find ip4 network");
                return false;
            }


            Logger.Dbg($"Network server listening on local address and port : {localEP.ToString()}");

            // False when the port could not be opened (another program has it).
            return StartListen();
        }

        bool StartListen()
        {
            try
            {
                listener = new Socket(localEP.Address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                listener.Blocking = false;
                listener.NoDelay = true;
                listener.Bind(localEP);
                listener.Listen(10);
                return true;
            }
            catch (Exception e)
            {

                Logger.Dbg($"StartListen, exception {e.ToString()}");
                StopListening();
                return false;
            }
        }

        void StopListening()
        {
            try
            {
                if (listener != null)
                {
                    listener.Close();
                    listener = null;
                }

            }
            catch (Exception ex)
            {
                Logger.Dbg($"StopListening, exception {ex.ToString()}");
            }
        }


        /// <summary>
        /// Hangs up every client and closes the port. Call it when nobody is in <see cref="ClockTick"/>.
        /// </summary>
        public void StopServer()
        {
            StopListening();
            for (int i = 0; i < maxConnections; i++)
            {
                DisconnectConnection(i);
            }
        }

        /// <summary>
        /// Scan existsing connections and look for an empty spot.
        /// Returns a new ConnectionState object if new can be created
        /// </summary>
        /// <returns></returns>
        internal ConnectionState CreateNewConnection()
        {
            ConnectionState connection;

            for (int i = 0; i < maxConnections; i++)
            {
                if (!connectionStates.TryGetValue(i, out connection))
                {
                    connection = new ConnectionState(i, textEncoding);

                    if (OnConnected != null)
                    {
                        ConnectInfo ci = new ConnectInfo(i);
                        OnConnected(ci);

                        if (ci.Handled)
                        {
                            if (ci.DeviceIDReference < 0)
                            {
                                // Couldnt allocate a new device on the receiver...
                                return null;
                            }
                            connection.DeviceIDReference = ci.DeviceIDReference;
                            connection.DeviceInfo = ci.DeviceInfo;
                        }
                    }

                    connectionStates.Add(connection.ID, connection);
                    return connection;
                }
            }

            return null;
        }

        /// <summary>
        /// Find a ConnectionState object based on connectionID
        /// </summary>
        /// <param name="connectionID"></param>
        /// <returns></returns>
        internal ConnectionState FindConnection(int connectionID)
        {
            ConnectionState connection;

            if (connectionStates.TryGetValue(connectionID, out connection))
                return connection;

            return null;
        }

        internal ConnectionState FindConnectionByRef(int refID)
        {
            foreach (ConnectionState connection in connectionStates.Values)
            {
                if (connection.DeviceIDReference == refID)
                    return connection;
            }

            return null;
        }

        /// <summary>
        /// Send char-text via a ConnectionState object based on connectionID
        /// </summary>
        /// <param name="deviceReferenceID">Number of the device the client is attached to.</param>
        /// <param name="data"></param>
        /// <returns></returns>
        public bool SendData(int deviceReferenceID, char data)
        {
            ConnectionState connection = FindConnectionByRef(deviceReferenceID);
            if (connection != null)
            {
                return connection.SendData(data.ToString());
            }

            return false;
        }

        /// <summary>
        /// Send string-text via a ConnectionState object based on connectionID
        /// </summary>
        /// <param name="deviceReferenceID">Number of the device the client is attached to.</param>
        /// <param name="data"></param>
        public void SendData(int deviceReferenceID, string data)
        {

            ConnectionState connection = FindConnectionByRef(deviceReferenceID);
            // Was "== null" until 2026-12-09: it then called SendData on null (crash) and never
            // sent anything to a real connection.
            if (connection != null)
            {
                connection.SendData(data);
            }
        }

        /// <summary>
        /// Number of bytes read so far from the client attached to a device, telnet commands included.
        /// </summary>
        /// <param name="deviceReferenceID">The device the connection is attached to.</param>
        /// <returns>The byte count, or 0 when no connection is attached to the device.</returns>
        public long GetReceivedBytes(int deviceReferenceID)
        {
            ConnectionState connection = FindConnectionByRef(deviceReferenceID);
            return connection != null ? connection.receivedBytes : 0;
        }

        /// <summary>
        /// Close the client connection that is attached to a device, as if the client had hung up:
        /// OnDisConnected is raised and the connection removed. Call it on the thread that calls
        /// <see cref="ClockTick"/>, which owns the connection list.
        /// </summary>
        /// <param name="deviceReferenceID">The device the connection is attached to.</param>
        /// <returns>True when a connection was attached to the device and is now closed.</returns>
        public bool DisconnectByRef(int deviceReferenceID)
        {
            ConnectionState connection = FindConnectionByRef(deviceReferenceID);
            if (connection == null)
                return false;

            DisconnectConnection(connection.ID);
            return true;
        }


        /// <summary>
        /// Clock ticker. Must be called quite often to make sure that data is sent/received and new connections are allowed
        /// But not to often, as this will take a few microseconds to a milisecond to process.
        /// </summary>

        public void ClockTick()
        {

            TryAccept();
            //StartListen();

            // Start stop listener ..
            //if (connectionStates.Count >= maxConnections)
            //{
            //	if (listener != null)
            //		StopListening();
            //}
            //else // restart listening ?
            //{
            //	if (listener == null)
            //	{
            //		StartListen();
            //	}
            //}

            if (connectionStates.Count > 0)
            {

                TrySend();
                TryReceive();
            }
        }

        void DisconnectConnection(int connectionID)
        {

            ConnectionState connection = FindConnection(connectionID);
            if (connection != null)
            {
                DateTime currentTime = DateTime.Now;

                // Calculate the time difference
                TimeSpan timeDifference = currentTime - connection.ConnectedTime;

                ConnectInfo ci = new ConnectInfo(connectionID);
                ci.DeviceIDReference = connection.DeviceIDReference;

                Logger.Dbg($"Disconnected client {connectionID} ({connection.DeviceInfo}) at {DateTime.Now.ToString()}. Time connected: {timeDifference.ToString()}. Sent {connection.sentBytes} bytes, Received {connection.receivedBytes}");
                OnDisConnected(ci); // Tell parent
                RemoveConnection(connection);
            }
        }


        /// <summary>
        /// Remove connection object from Dictionary
        /// </summary>
        /// <param name="connection"></param>
        private void RemoveConnection(ConnectionState connection)
        {
            int id = connection.ID;
            connectionStates.Remove(id);

            connection.Dispose();
            connection = null;
        }

        private void TrySend()
        {
            try
            {
                foreach (ConnectionState connection in connectionStates.Values)
                {
                    if (!connection.ExecuteTcpSend())
                    {
                        DisconnectConnection(connection.ID);
                        return; // must return as the Dictionary now is updated
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Dbg($"Unexpected in TrySend: {ex.Message}");
            }
        }



        private void TryReceive()
        {
            try
            {
                foreach (ConnectionState connection in connectionStates.Values)
                {
                    if (!connection.ExecuteTcpTryReceive())
                    {
                        DisconnectConnection(connection.ID);
                        return; // must return as the Dictionary now is updated
                    }
                    else
                    {
                        if (!string.IsNullOrEmpty(connection.receivedText))
                        {
                            if (OnReceivedString != null)
                            {
                                ConnectInfo ci = new ConnectInfo(connection.ID);
                                ci.DeviceIDReference = connection.DeviceIDReference;
                                OnReceivedString(ci, connection.receivedText);
                            }
                            connection.receivedText = null; // clear buffer
                        }
                    }
                }
            }
            catch (SocketException sex)
            {
                Logger.Log($"TryReceive: connection error ({sex.SocketErrorCode})", Logger.LogLevel.Warning);
            }
            catch (Exception ex)
            {
                Logger.Log($"TryReceive: unexpected error: {ex.Message}", Logger.LogLevel.Error);
            }
        }

        private void TryAccept()
        {
            try
            {
                if (listener != null)
                {
                    if (listener.Poll(10, SelectMode.SelectRead))
                    {
                        Socket handler = listener.Accept();
                        if (handler != null)
                        {
                            //IPAddress clientIpAddress = ((IPEndPoint)handler.RemoteEndPoint).Address;							

                            ConnectionState connection = CreateNewConnection();
                            if (connection != null)
                            {
                                connection.AttachSocket(handler);

                                string logMsg = $"#{connection.ID} Connected at {DateTime.Now.ToString()} from {handler.RemoteEndPoint} to {connection.DeviceInfo}";

                                Logger.Dbg(logMsg);

                                connection.SendDataLine(logMsg);
                                connection.SendData(_helloMessage + "\r\n");

                                connection.Flush(); // flush out the message as quickly as possible

                                connection.InitIACDefault();
                                //connection.Flush();
                            }
                            else
                            {
                                try
                                {
                                    handler.Send(Encoding.ASCII.GetBytes("Server full! Come back later.\r\n"));
                                    Thread.Sleep(200);
                                    handler.Disconnect(true);
                                }
                                catch (SocketException) { /* remote already closed */ }
                                finally
                                {
                                    handler.Dispose();
                                    handler = null;
                                }
                            }
                        }
                    }
                }
            }
            catch (SocketException sex)
            {
                Logger.Log($"TryAccept: connection error ({sex.SocketErrorCode})", Logger.LogLevel.Warning);
            }
            catch (Exception ex)
            {
                Logger.Log($"TryAccept: unexpected error: {ex.Message}", Logger.LogLevel.Error);
            }
        }

        public void SetHelloMessage(string helloMessage)
        {
            _helloMessage = helloMessage;
        }

        public int ClientCount()
        {
            return this.connectionStates.Count;
        }
    }
}
