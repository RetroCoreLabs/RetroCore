//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base.Console;
using RetroCore.Buses.S370Channel;

namespace RetroCore.Devices.S370.Console
{
    /// <summary>The device's request key or ready key made it hold status for the program.</summary>
    /// <param name="console">The console.</param>
    /// <param name="status">The status now pending (attention, or device end after not-ready to ready).</param>
    public delegate void S370ConsoleStatusPending(S370ConsolePrinterKeyboard console, S370UnitStatus status);

    /// <summary>The program gave the audible alarm command.</summary>
    /// <param name="console">The console.</param>
    public delegate void S370ConsoleAlarm(S370ConsolePrinterKeyboard console);

    /// <summary>
    /// An IBM 3215, 3210 or 1052 console printer-keyboard on an S/370 channel.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources.</b> Commands, status and sense: IBM System/370 Model 145 Functional
    /// Characteristics, GA24-3557-3, "Programming Information for Printer-Keyboard" to "Sense
    /// Byte for Printer-Keyboard" (pages 15-19), the fullest description found; the Model 155
    /// manual GA22-6942-1 page 30-31 gives the same command list. 3215 timing: IBM 3215 Console
    /// Printer-Keyboard Component Description, GA24-3550-1, Figure 4 "Timing for Printer
    /// Operations" (page 8).</para>
    /// <para><b>Host side.</b> The printer and keyboard reach the user through
    /// <see cref="Console"/>, a byte-stream <see cref="IMachineConsole"/> (UTF-8) that the cli and
    /// the window app already attach to. Printed EBCDIC is turned into UTF-8 through code page
    /// 037; a new line is sent as CR LF. Typed bytes are kept until a whole line is typed:
    /// CR or LF stands for the END key, ESC for the CANCEL key. The REQUEST key is
    /// <see cref="PressRequestKey"/>. A line ended by END or CANCEL that no read asks for presses it
    /// for the operator (<see cref="Clock"/>), <see cref="RequestDelayNanoseconds"/> after it was ended or after the
    /// operation then running: a host terminal has no REQUEST key, and the real keyboard is locked until the
    /// operator has pressed it. The wait lets a program that is about to read (a reply to a prompt)
    /// take the line without an attention.</para>
    /// <para><b>Echo.</b> The host sees each key as it is typed, also before the program reads: a
    /// host terminal shows nothing by itself. When the read prints the line it is not shown a
    /// second time, unless the printer printed something in between. Backspace takes back the last
    /// character of the line being typed; the real keyboard has only CANCEL.</para>
    /// <para><b>Waiting read.</b> A read issued before the operator has typed a whole line waits:
    /// Execute answers <see cref="IS370SignalingDevice.NoEndYet"/>, keeps the data path, and the
    /// read ends through <see cref="IS370DeviceSignals.EndOperation"/> when END or CANCEL arrives
    /// from the host.</para>
    /// <para><b>HALT I/O.</b> Not implemented (<see cref="IS370HaltableDevice"/> is left out): the
    /// manuals read say only that "A halt I/O does not clear a device end at the PR-KB"
    /// (GA24-3557-3 page 18), nothing about stopping a read or write.</para>
    /// <para><b>Not built:</b> the alter/display key; parity and equipment checks.</para>
    /// </remarks>
    public sealed partial class S370ConsolePrinterKeyboard : IS370Device, IS370SignalingDevice, IS370ResettableDevice,
        RetroCore.Abstractions.Scheduling.IWakeableDevice
    {
        /// <summary>Where late endings and own status go; given by the channel at attach.</summary>
        private IS370DeviceSignals? _signals;

        /// <summary>The data path of a read waiting for the operator, or null.</summary>
        private IS370DataPath? _waitingRead;

        /// <summary>The host-side byte stream.</summary>
        private readonly MachineConsole _console;

        /// <summary>The model.</summary>
        private readonly S370ConsoleModel _model;

        /// <summary>Host bytes of the line being typed, UTF-8, before END or CANCEL.</summary>
        private readonly byte[] _typed = new byte[1024];

        /// <summary>Scratch for one character's UTF-8 bytes.</summary>
        private readonly byte[] _utf8 = new byte[4];

        /// <summary>Number of bytes in <see cref="_typed"/>.</summary>
        private int _typedCount;

        /// <summary>The key that ended the typed line: 0 none yet, <see cref="EndKey"/> or <see cref="CancelKey"/>.</summary>
        private int _lineEnd;

        /// <summary>Characters of the typed line the host has been shown; 0 when it must be printed by the read.</summary>
        private int _echoed;

        /// <summary>A typed line is waiting and no read has asked for it: REQUEST is to be pressed.</summary>
        private bool _requestArmed;

        /// <summary>Brings <see cref="_now"/> up to date and ends the sleep; null when not scheduled.</summary>
        private RetroCore.Abstractions.Scheduling.DeviceWake? _wake;

        /// <summary>Clocks per second the scheduler gives.</summary>
        private double _clockHz;

        /// <summary>The scheduler's host wake, rung by the thread a key arrives on; null when not scheduled.</summary>
        private RetroCore.Abstractions.Scheduling.DeviceWake? _hostWake;

        /// <summary>1 when keys arrived on a host thread and the machine thread has not taken them yet.</summary>
        private int _keysArrived;

        /// <summary>Machine time of the last <see cref="Clock"/>.</summary>
        private long _now;

        /// <summary>Machine time the last operation ends at.</summary>
        private long _operationEnd;

        /// <summary>
        /// Machine time REQUEST is pressed for the waiting line. Fixed when the line is ended: writes
        /// that come later do not move it, or a long print-out would keep the operator out until it
        /// was done. A REQUEST during an operation is held until the operation ends.
        /// </summary>
        private long _requestDue;

        /// <summary>The sense byte (GA24-3557-3 "Sense Byte for Printer-Keyboard").</summary>
        private byte _sense;

        /// <summary>Status held for the program.</summary>
        private S370UnitStatus _pending;

        /// <summary>Print position of the print head, 0 = left margin.</summary>
        private int _column;

        /// <summary>The last END came from a CR, so an LF right after it is part of the same key.</summary>
        private bool _skipLineFeed;

        /// <summary>The printer is ready (forms in, cover shut, ready key pressed).</summary>
        private bool _ready = true;

        /// <summary>Command code: write without automatic carrier return (GA24-3557-3 page 15).</summary>
        public const byte CommandWrite = 0x01;

        /// <summary>Command code: no-op (control).</summary>
        public const byte CommandNoOp = 0x03;

        /// <summary>Command code: sense.</summary>
        public const byte CommandSense = 0x04;

        /// <summary>Command code: write with automatic carrier return (ACR).</summary>
        public const byte CommandWriteAcr = 0x09;

        /// <summary>Command code: read.</summary>
        public const byte CommandRead = 0x0A;

        /// <summary>Command code: audible alarm (control).</summary>
        public const byte CommandAlarm = 0x0B;

        /// <summary>Sense bit 0: command reject, a command not defined for the printer-keyboard.</summary>
        public const byte SenseCommandReject = 0x80;

        /// <summary>Sense bit 1: intervention required, a read or write while not ready.</summary>
        public const byte SenseInterventionRequired = 0x40;

        /// <summary>Sense bit 2: bus out check (never set for a read, GA24-3557-3 page 19).</summary>
        public const byte SenseBusOutCheck = 0x20;

        /// <summary>Sense bit 3: equipment check.</summary>
        public const byte SenseEquipmentCheck = 0x10;

        /// <summary>EBCDIC NL, the new-line code (GA24-3557-3 Figure 6, row 0101 column 0001).</summary>
        public const byte EbcdicNewLine = 0x15;

        /// <summary>Print positions on the standard 13-1/8 inch platen (GA22-6942-1 page 30; GA24-3550-1 Figure 5).</summary>
        public const int StandardLineWidth = 126;

        /// <summary><see cref="_lineEnd"/>: the END key ended the line.</summary>
        private const int EndKey = 1;

        /// <summary><see cref="_lineEnd"/>: the CANCEL key ended the line.</summary>
        private const int CancelKey = 2;

        /// <summary>Nanoseconds per millisecond.</summary>
        private const long Ms = 1_000_000;

        /// <summary>Nanoseconds without an operation after which a waiting line presses REQUEST (a chosen value: 0.5 second).</summary>
        public const long RequestDelayNanoseconds = 500 * Ms;

        /// <summary>The request key or the ready key made status pending.</summary>
        public event S370ConsoleStatusPending? StatusPendingRaised;

        /// <summary>The program sounded the alarm.</summary>
        public event S370ConsoleAlarm? AlarmSounded;

        /// <summary>Make a console printer-keyboard.</summary>
        /// <param name="model">Which model.</param>
        /// <param name="name">The host console name, for example <c>console0</c>.</param>
        public S370ConsolePrinterKeyboard(S370ConsoleModel model, string name)
        {
            ArgumentNullException.ThrowIfNull(name);
            _model = model;
            _console = new MachineConsole(name, ConsoleKind.Teletype, null, MachineConsole.DefaultBufferSize, Encoding.UTF8);

            // Each typed byte may complete the line a waiting read needs. Transports hand bytes over
            // on their own threads, so the key only rings the host wake there; the read ends on the
            // machine thread, in Clock (OnKeyTyped).
            _console.OnByteInput += OnKeyTyped;
            switch (model)
            {
                case S370ConsoleModel.Ibm3215:
                    // GA24-3550-1 Figure 4: print or space 12 ms per print position; carrier
                    // return 6.67 ms per print position (12 ms per position under 7 spaces);
                    // line feed 140 ms per line.
                    PrintNanoseconds = 12 * Ms;
                    ReturnNanosecondsPerPosition = 6_670_000;
                    ShortReturnNanosecondsPerPosition = 12 * Ms;
                    LineFeedNanoseconds = 140 * Ms;
                    break;
                default:
                    // GA22-6942-1 page 30, 3210 Model 1: "about 64.5 milliseconds per character
                    // when either printing or spacing", carrier return "about 15 inches per
                    // second" = 150 positions per second at 10 per inch = 6.67 ms per position.
                    // The 1052 gets the same values: ASSUMPTION, the manual only says the 3210-1
                    // "is similar to the IBM 1052 Printer-Keyboard Model 7".
                    PrintNanoseconds = 64_500_000;
                    ReturnNanosecondsPerPosition = 6_670_000;

                    // The manual gives no slower rate for short returns on these models.
                    ShortReturnNanosecondsPerPosition = 6_670_000;

                    // CHOSEN VALUE, not from a manual: no 3210 or 1052 document read gives a
                    // line-feed time, so the 3215's 140 ms is used. Set it if a source is found.
                    LineFeedNanoseconds = 140 * Ms;
                    break;
            }
        }

        /// <summary>Gets the host-side byte stream: printed text out, typed keys in.</summary>
        public IMachineConsole Console => _console;

        /// <summary>Gets the model.</summary>
        public S370ConsoleModel Model => _model;

        /// <inheritdoc/>
        public ushort DeviceType => _model switch
        {
            S370ConsoleModel.Ibm3215 => 0x3215,
            S370ConsoleModel.Ibm3210 => 0x3210,
            _ => 0x1052,
        };

        /// <inheritdoc/>
        public S370UnitStatus PendingStatus => _pending;

        /// <inheritdoc/>
        /// <remarks>
        /// Always false: every operation gives channel end and device end together at its end
        /// (see <see cref="Execute"/>), so the "channel end accepted, device end not yet" busy
        /// case of GA24-3557-3 page 18 never arises.
        /// </remarks>
        public bool Busy => false;

        /// <summary>Gets the sense byte.</summary>
        public byte Sense => _sense;

        /// <summary>Gets a value indicating whether the printer-keyboard is ready.</summary>
        public bool Ready => _ready;

        /// <summary>Gets the print position of the print head (0 = left margin).</summary>
        public int Column => _column;

        /// <summary>Gets or sets the print positions per line; reaching it gives a new line (the end-of-line switch).</summary>
        public int LineWidth { get; set; } = StandardLineWidth;

        /// <summary>Gets or sets the machine time to print or space one position, nanoseconds.</summary>
        public long PrintNanoseconds { get; set; }

        /// <summary>Gets or sets the carrier-return time per print position, nanoseconds.</summary>
        public long ReturnNanosecondsPerPosition { get; set; }

        /// <summary>Gets or sets the carrier-return time per print position for a return of less than 7 positions, nanoseconds.</summary>
        public long ShortReturnNanosecondsPerPosition { get; set; }

        /// <summary>Gets or sets the line-feed time, nanoseconds.</summary>
        public long LineFeedNanoseconds { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether printing takes no machine time (a host choice,
        /// not a real console): the times above are kept but not used. False = real speed.
        /// </summary>
        public bool InstantPrinting { get; set; }

        /// <summary>Gets a value indicating whether a read is waiting for the operator to finish a line.</summary>
        public bool ReadWaiting => _waitingRead != null;

        /// <inheritdoc/>
        public void ClearPendingStatus() => _pending = S370UnitStatus.None;

        /// <summary>
        /// The channel signals system reset (I/O system reset, GA22-7000-4 page 195): the
        /// status the console holds is dropped, and a read waiting for the operator ends without
        /// ending status ("Data transfer and any operation using the facilities of the control
        /// unit are immediately concluded"; "Status information in the device and control unit
        /// is reset"). The Model 145 manual (GA24-3557-3) says nothing about the console at a
        /// system reset, so this is the general rule of page 195.
        /// </summary>
        /// <remarks>
        /// What the operator has typed but not yet ended with END stays in the host-side line:
        /// it is keyboard input, not status, and no manual read says a reset throws it away. The
        /// sense byte is kept for the same reason.
        /// </remarks>
        public void SystemReset()
        {
            _pending = S370UnitStatus.None;
            _waitingRead = null;
        }

        /// <inheritdoc/>
        public void Connect(IS370DeviceSignals signals)
        {
            ArgumentNullException.ThrowIfNull(signals);
            _signals = signals;
        }

        /// <summary>
        /// Machine time goes on: a typed line that no read has asked for presses REQUEST, see the class.
        /// </summary>
        /// <param name="tick">The scheduler's tick.</param>
        public void Clock(in RetroCore.Abstractions.Scheduling.SchedulerTick tick)
        {
            _now = tick.EmulatedNanoseconds;
            if (Volatile.Read(ref _keysArrived) != 0)
            {
                Interlocked.Exchange(ref _keysArrived, 0);
                TakeKeys();
            }

            if (!_requestArmed) return;
            if (_waitingRead != null || _now < _requestDue) return;
            _requestArmed = false;
            PressRequestKey();
        }

        /// <inheritdoc/>
        public void AttachWake(RetroCore.Abstractions.Scheduling.DeviceWake wake, double clockHz)
        {
            _wake = wake;
            _clockHz = clockHz;
        }

        /// <inheritdoc/>
        public void AttachHostWake(RetroCore.Abstractions.Scheduling.DeviceWake hostWake)
        {
            _hostWake = hostWake;
        }

        /// <summary>The console sleeps unless a typed line waits to press REQUEST.</summary>
        /// <returns>The clocks to skip.</returns>
        public long ClocksUntilWork()
        {
            if (!_requestArmed || _waitingRead != null) return RetroCore.Abstractions.Scheduling.IWakeableDevice.NoWorkUntilWoken;
            return RetroCore.Abstractions.Scheduling.WakeClocks.Until(_now, _requestDue, _clockHz);
        }

        /// <summary>A typed line waits for a read: REQUEST is pressed for it if no read comes.</summary>
        private void ArmRequest()
        {
            _requestArmed = true;
            _requestDue = (_now > _operationEnd ? _now : _operationEnd) + RequestDelayNanoseconds;
        }

        /// <summary>
        /// The operator presses REQUEST: "indicates to the system that the operator is ready to
        /// key information" (GA24-3550-1 page 7). Attention status is set (GA24-3557-3 page 18,
        /// "Attention (Status Bit 0)").
        /// </summary>
        /// <remarks>
        /// The manual holds attention back while another operation is in progress, until that
        /// operation's status is accepted; the channel does that holding once it is told through
        /// <see cref="IS370DeviceSignals.StatusPending"/> (GA22-7000-4 page 229).
        /// </remarks>
        public void PressRequestKey()
        {
            if (RetroCore.CPU.S370.S370Log.IsOn(RetroCore.CPU.S370.S370LogCategory.Console)) LogLine("REQUEST key: attention");
            RaisePending(S370UnitStatus.Attention);
        }

        /// <summary>Gets a value indicating whether characters of a line not yet ended are typed.</summary>
        public bool LineBegun => _typedCount > 0 && _lineEnd == 0;

        /// <summary>Gets a value indicating whether a finished line waits for a read.</summary>
        public bool LineWaiting => _lineEnd != 0;

        /// <summary>
        /// The operator presses END: "Terminates a read" (GC38-0015-2 "Console Printer-Keyboards");
        /// the same as Enter from the host.
        /// </summary>
        /// <returns>False when the host-side input is full.</returns>
        public bool PressEndKey() => _console.TryWriteByte(0x0D);

        /// <summary>
        /// The operator presses CANCEL: "Terminates a read command when the operator has made an
        /// error in data entry" (GC38-0015-2); the same as Esc from the host.
        /// </summary>
        /// <returns>False when the host-side input is full.</returns>
        public bool PressCancelKey() => _console.TryWriteByte(0x1B);

        /// <summary>
        /// The NOT READY / READY keys (or forms out, cover open). Going from not ready to ready
        /// sets device end (GA24-3557-3 page 18, "Device End", item 4).
        /// </summary>
        /// <param name="ready">The new state.</param>
        public void SetReady(bool ready)
        {
            bool wasReady = _ready;
            _ready = ready;
            if (ready && !wasReady)
            {
                RaisePending(S370UnitStatus.DeviceEnd);
            }
        }

        /// <summary>The command at initial selection; <see cref="Select"/> logs around it.</summary>
        /// <param name="command">The command code.</param>
        /// <returns>The initial status.</returns>
        /// <remarks>GA24-3557-3 pages 15-17 and "Unit Check (Status Bit 6)" items 3a and 4.</remarks>
        private S370UnitStatus SelectCore(byte command)
        {
            // ASSUMPTION: the sense byte describes the last command, so a new command other
            // than sense clears it. The manuals read do not say when the bits are reset.
            if (command != CommandSense)
            {
                _sense = 0;
            }

            switch (command)
            {
                case CommandSense:
                    // Sense runs "whether or not the PR-KB is operational" (page 16).
                    return S370UnitStatus.None;
                case CommandNoOp:
                    // "No Op is an immediate command. This command is processed whether or not
                    // the PR-KB is operational", channel end and device end "are set in a CSW
                    // stored for a start I/O" (page 16); channel end is set "At initial
                    // selection during execution of a no-op or alarm command" (page 18 item 2).
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
                case CommandAlarm:
                    // "This control command is an immediate command and functions in the same
                    // manner as a no-op, except that an alarm sounds" (page 17); it runs even
                    // when not ready. The host hears it as BEL; the 1.5 second tone does not
                    // hold the device, as for a no-op.
                    _console.EmitBytesToHost("\a"u8);
                    AlarmSounded?.Invoke(this);
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
                case CommandWrite:
                case CommandWriteAcr:
                case CommandRead:
                    if (!_ready)
                    {
                        _sense = SenseInterventionRequired;
                        return S370UnitStatus.UnitCheck;
                    }

                    return S370UnitStatus.None;
                default:
                    // "Any command code ... with a bit structure that does not conform to those
                    // listed here causes a unit check ... and a command reject" (page 15).
                    _sense = SenseCommandReject;
                    return S370UnitStatus.UnitCheck;
            }
        }

        /// <summary>The command after selection; <see cref="Execute"/> logs around it.</summary>
        /// <param name="command">The command code.</param>
        /// <param name="data">The data path.</param>
        /// <param name="nanoseconds">The time the operation takes.</param>
        /// <returns>The ending status.</returns>
        /// <remarks>
        /// Channel end and device end come together at the end of the operation. On the real
        /// attachment device end of a write with ACR or a read comes when the carrier return
        /// has BEGUN (GA24-3557-3 page 18); here the operation's time includes the whole new
        /// line, because the device has no clock of its own to make the next print wait for
        /// the carrier.
        /// </remarks>
        private S370UnitStatus ExecuteCore(byte command, IS370DataPath data, out long nanoseconds)
        {
            ArgumentNullException.ThrowIfNull(data);
            _wake?.Invoke(); // machine time first: the end of the operation is counted from now
            nanoseconds = 0;
            switch (command)
            {
                case CommandWrite:
                case CommandWriteAcr:
                    nanoseconds = Write(data, command == CommandWriteAcr);
                    _operationEnd = _now + nanoseconds;
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
                case CommandRead:
                    return Read(data, out nanoseconds);
                case CommandSense:
                    // One byte; a longer count ends after it, and the channel gives incorrect
                    // length when SLI is off (page 16 "Sense").
                    data.TryPutByte(_sense);
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
                default:
                    // No-op and alarm end at Select (immediate operations) and never reach here.
                    throw new InvalidOperationException("Command " + command.ToString("X2") + " was not accepted by Select.");
            }
        }

        /// <summary>
        /// Write: print each byte until the channel has no more. Asking once more after the
        /// count is used up is what the attachment does ("the DC requests one more share
        /// cycle", page 16), so the channel gives incorrect length unless SLI is on.
        /// </summary>
        /// <param name="data">The data path.</param>
        /// <param name="carrierReturn">Write with ACR: new line after the last byte.</param>
        /// <returns>The time taken, nanoseconds.</returns>
        private long Write(IS370DataPath data, bool carrierReturn)
        {
            long time = 0;
            if (_echoed > 0)
            {
                // The line being typed is on the host's screen: the print starts under it, and the
                // read prints the whole line again.
                _console.EmitBytesToHost("\r\n"u8);
                _echoed = 0;
            }

            // The printed text for the console log line (S370ConsolePrinterKeyboard.Logging.cs);
            // null, and nothing kept, while the console log part is off.
            StringBuilder? printed = RetroCore.CPU.S370.S370Log.IsOn(RetroCore.CPU.S370.S370LogCategory.Console) ? new StringBuilder() : null;
            while (data.TryTakeByte(out byte b))
            {
                if (b == EbcdicNewLine)
                {
                    time += NewLine();
                    printed?.Append('|');
                }
                else
                {
                    char c = S370Ebcdic037.ToUnicode(b);
                    time += PrintCharacter(c);
                    printed?.Append(c);
                }
            }

            _printedForLog = printed?.ToString();

            if (carrierReturn)
            {
                // "a N/L (new line) character is automatically generated and sent to the
                // printer" after the last character (page 16 "Write with ACR").
                time += NewLine();
            }

            return time;
        }

        /// <summary>
        /// Read: the typed line goes to storage in EBCDIC, each key printed as it is typed. END
        /// ends the read with a new line and sends no byte for itself; CANCEL sends nothing,
        /// prints an asterisk, returns the carrier and gives unit exception (page 16 "Read").
        /// </summary>
        /// <param name="data">The data path.</param>
        /// <param name="nanoseconds">The time taken: the printing of the keyed characters and the new line.</param>
        /// <returns>The ending status.</returns>
        private S370UnitStatus Read(IS370DataPath data, out long nanoseconds)
        {
            nanoseconds = 0;
            if (TakeTypedLine())
            {
                return FinishRead(data, out nanoseconds);
            }

            // The proceed light is on and the operator has not finished typing: the read waits
            // and ends from OnKeyTyped.
            if (_signals == null)
            {
                throw new InvalidOperationException("The console is not attached to a channel (Connect was not called).");
            }

            _waitingRead = data;
            nanoseconds = IS370SignalingDevice.NoEndYet;
            return S370UnitStatus.None;
        }

        /// <summary>
        /// A host byte arrived, on the thread of whatever handed it over (a transport's reader, the
        /// machine thread for an auto-reply). On a scheduled console it only notes the key and rings
        /// the host wake: the machine thread wakes the console at its next tick and
        /// <see cref="Clock"/> takes the keys. A console with no scheduler (driven by hand, one
        /// thread) takes them at once.
        /// </summary>
        /// <param name="b">The byte (already queued in the console).</param>
        private void OnKeyTyped(byte b)
        {
            RetroCore.Abstractions.Scheduling.DeviceWake? hostWake = _hostWake;
            if (hostWake != null)
            {
                Volatile.Write(ref _keysArrived, 1);
                hostWake();
                return;
            }

            _wake?.Invoke(); // machine time first: the wait for a read is counted from now
            TakeKeys();
        }

        /// <summary>Keys arrived: end a waiting read when they complete the line, or arm REQUEST. Machine thread.</summary>
        private void TakeKeys()
        {
            bool lineWaiting = TakeTypedLine();
            if (_waitingRead == null)
            {
                if (lineWaiting && !_requestArmed) ArmRequest();
                return;
            }

            if (!lineWaiting) return;

            IS370DataPath data = _waitingRead;
            _waitingRead = null;

            // The printing time of the keyed characters is not added: the operator's typing took
            // longer than the printer, and the channel ends the operation at its next tick.
            S370UnitStatus ending = FinishRead(data, out _);
            _signals!.EndOperation(ending);
        }

        /// <summary>Move the finished typed line to storage and give the read's ending status.</summary>
        /// <param name="data">The data path.</param>
        /// <param name="nanoseconds">The time of the printing and the new line.</param>
        /// <returns>The ending status.</returns>
        private S370UnitStatus FinishRead(IS370DataPath data, out long nanoseconds)
        {
            nanoseconds = 0;
            _requestArmed = false;
            int shown = _echoed;
            _echoed = 0;

            if (_lineEnd == CancelKey)
            {
                _typedCount = 0;
                _lineEnd = 0;
                nanoseconds = PrintCharacter('*') + NewLine();
                if (TakeTypedLine()) ArmRequest();
                return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd | S370UnitStatus.UnitException;
            }

            string line = Encoding.UTF8.GetString(_typed, 0, _typedCount);
            _typedCount = 0;
            _lineEnd = 0;
            for (int i = 0; i < line.Length; i++)
            {
                if (!S370Ebcdic037.TryFromUnicode(line[i], out byte code))
                {
                    // ASSUMPTION (host side): a character the keyboard cannot make is dropped.
                    continue;
                }

                // With the count used up, "the operation is ended the next time any key is
                // operated. The character bit pattern is not sent to main storage, and nothing
                // is printed" - the channel's refusal makes incorrect length. The rest of the
                // typed line is dropped with it.
                if (!data.TryPutByte(code))
                {
                    // The refused keys were shown while they were typed ahead; nothing of them is
                    // printed, so they go from the host's screen.
                    for (int e = i; e < shown; e++) _console.EmitBytesToHost("\b \b"u8);
                    nanoseconds += NewLine();
                    if (TakeTypedLine()) ArmRequest();
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
                }

                // The printer prints each key as it is typed.
                nanoseconds += PrintCharacter(line[i], i < shown);
            }

            // END: "the end-character bit pattern is not sent to main storage, and nothing is
            // printed"; device end comes with the carrier return.
            nanoseconds += NewLine();

            // A second line typed while the first waited (a paste): it presses REQUEST in its turn.
            if (TakeTypedLine()) ArmRequest();
            return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
        }

        /// <summary>Move typed host bytes into the line buffer until END or CANCEL.</summary>
        /// <returns>True when a line ended by END or CANCEL is waiting.</returns>
        private bool TakeTypedLine()
        {
            while (_lineEnd == 0 && _console.TryDequeueInput(out byte b))
            {
                bool skip = _skipLineFeed && b == 0x0A;
                _skipLineFeed = false;
                if (skip)
                {
                    // The LF of a CR LF pair: one END, not two.
                    continue;
                }

                if (b == 0x0D || b == 0x0A)
                {
                    _lineEnd = EndKey;
                    _skipLineFeed = b == 0x0D;
                }
                else if (b == 0x1B)
                {
                    _lineEnd = CancelKey;
                }
                else if (b == 0x08 || b == 0x7F)
                {
                    EraseTypedCharacter();
                }
                else if (_typedCount < _typed.Length)
                {
                    _typed[_typedCount++] = b;

                    // Shown when the character is whole (UTF-8 lead byte or single byte); a line
                    // with other than plain characters is left for the read to print.
                    if (b < 0x80 && _echoed == _typedCount - 1)
                    {
                        _echoed++;
                        _console.EmitBytesToHost(new ReadOnlySpan<byte>(in b));
                    }
                }
            }


            return _lineEnd != 0;
        }

        /// <summary>Take back the last character of the line being typed, on the host's screen too.</summary>
        private void EraseTypedCharacter()
        {
            if (_typedCount == 0) return;
            bool wasShown = _echoed == _typedCount;

            // A UTF-8 character's continuation bytes (10xxxxxx) go with its lead byte.
            while (_typedCount > 1 && (_typed[_typedCount - 1] & 0xC0) == 0x80) _typedCount--;
            _typedCount--;
            if (!wasShown) return;
            _echoed = _typedCount;
            _console.EmitBytesToHost("\b \b"u8);
        }

        /// <summary>Print one character at the print head, with the end-of-line new line.</summary>
        /// <param name="c">The character.</param>
        /// <param name="shown">The host has been shown it while it was typed: only the print head moves.</param>
        /// <returns>The time, nanoseconds.</returns>
        private long PrintCharacter(char c, bool shown = false)
        {
            if (!shown)
            {
                int length = Encoding.UTF8.GetBytes(new ReadOnlySpan<char>(in c), _utf8);
                _console.EmitBytesToHost(new ReadOnlySpan<byte>(_utf8, 0, length));
            }

            _column++;
            long time = InstantPrinting ? 0 : PrintNanoseconds;

            // "If the end-of-line switch is activated, a new-line function is automatically
            // initiated" (page 16).
            if (_column >= LineWidth)
            {
                time += NewLine();
            }

            return time;
        }

        /// <summary>
        /// New line: carrier return and line feed (GA24-3550-1 page 7 "New Line" and Figure 4).
        /// </summary>
        /// <returns>The time, nanoseconds.</returns>
        private long NewLine()
        {
            int positions = _column;
            _column = 0;
            _console.EmitBytesToHost("\r\n"u8);

            // Figure 4: carrier return 6.67 ms per print position, but 12 ms per position when
            // less than 7 spaces; line feed 140 ms. "line feed is overlapped with carrier return
            // if the return is more than 16 print positions" - read here as the longer of the
            // two (ASSUMPTION about what "overlapped" means in time).
            if (InstantPrinting) return 0;
            long perPosition = positions < 7 ? ShortReturnNanosecondsPerPosition : ReturnNanosecondsPerPosition;
            long carrier = positions * perPosition;
            if (positions > 16)
            {
                return carrier > LineFeedNanoseconds ? carrier : LineFeedNanoseconds;
            }

            return carrier + LineFeedNanoseconds;
        }

        /// <summary>Hold a status for the program and tell whoever listens.</summary>
        /// <param name="status">The status to add.</param>
        private void RaisePending(S370UnitStatus status)
        {
            _pending |= status;

            // Listeners first: the channel may take and clear the status inside StatusPending,
            // and a listener told afterwards would see None.
            StatusPendingRaised?.Invoke(this, _pending);
            _signals?.StatusPending();
        }
    }
}
