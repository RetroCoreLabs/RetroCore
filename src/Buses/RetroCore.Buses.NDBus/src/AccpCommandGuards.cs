namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// The ACCP's guard state, as the real ND-324716 firmware keeps it in RAM.
    /// </summary>
    /// <remarks>
    /// Each field names the firmware cell it stands for (ACCP-OCTOBUS-COMMAND-TABLE carve):
    /// <c>0x1143AC</c> microprogram running, <c>0x1143A6</c> system parameters given,
    /// <c>0x1143B2</c> parameter pointer given, <c>0x1143B6</c> kicks enabled. The station owns
    /// the live values; this struct is only the snapshot handed to <see cref="AccpCommandGuards"/>
    /// so the guard logic holds no state of its own and cannot drift from the station.
    /// </remarks>
    public readonly struct AccpGuardState
    {
        /// <summary>Firmware cell 0x1143AC: the microprogram has been started and not stopped.</summary>
        public readonly bool MicroprogramRunning;

        /// <summary>Firmware cell 0x1143A6: CMSYSPAR (0x0E) has been received.</summary>
        public readonly bool SystemParametersGiven;

        /// <summary>Firmware cell 0x1143B2: LPARP (0x11) has been received.</summary>
        public readonly bool ParameterPointerGiven;

        /// <summary>Firmware cell 0x1143B6: ENKICK (0x31) is in force.</summary>
        public readonly bool KicksEnabled;

        /// <summary>Builds a snapshot.</summary>
        /// <param name="microprogramRunning">Cell 0x1143AC.</param>
        /// <param name="systemParametersGiven">Cell 0x1143A6.</param>
        /// <param name="parameterPointerGiven">Cell 0x1143B2.</param>
        /// <param name="kicksEnabled">Cell 0x1143B6.</param>
        public AccpGuardState(bool microprogramRunning, bool systemParametersGiven,
                              bool parameterPointerGiven, bool kicksEnabled)
        {
            MicroprogramRunning = microprogramRunning;
            SystemParametersGiven = systemParametersGiven;
            ParameterPointerGiven = parameterPointerGiven;
            KicksEnabled = kicksEnabled;
        }
    }

    /// <summary>
    /// Decides, the way the real ACCP firmware does, whether an octobus command is accepted in
    /// the current state or refused with a Messnak - and with which error code.
    /// </summary>
    /// <remarks>
    /// <para><b>Where every rule comes from</b></para>
    /// The table is the measured behaviour of the real firmware: test
    /// <c>AccpCommandStateMatrixTests</c> (Accp machine test project) sends all 46 command codes
    /// to the real ND-324716 image in five states and prints each reply. The raw output is kept
    /// in the ND5000UC repo as <c>docs/REAL-ACCP-COMMAND-STATE-MATRIX-2026-09-18.md</c>. Nothing
    /// here is taken from the manual alone.
    /// <para><b>The measured rules</b></para>
    /// <list type="bullet">
    /// <item>A code with no dispatcher arm (0x19, 0x1A, 0x2E, 0x2F, anything outside 0x0D-0x3E)
    ///   naks <b>6</b>, "not defined as ACCP command".</item>
    /// <item>"Illegal while the microprogram is running" naks <b>-1</b> (0xFF): VPARP 0x12, LOCSM
    ///   0x13, DUCS 0x15, RUNTST 0x1B, RESTMIC 0x1E, RMIR 0x22, RAIB16 0x24, STARTMIC 0x36, DCCD
    ///   0x3B, DUCC 0x3C.</item>
    /// <item>"Illegal while kicks are enabled" naks <b>-2</b> (0xFE): RAIB32D 0x25, LAOB32M 0x34,
    ///   RAIB32M 0x35.</item>
    /// <item>"No parameter pointer given" naks <b>1</b>: VPARP 0x12, LOCSM 0x13, DUCS 0x15,
    ///   LAOB32M 0x34, RAIB32M 0x35, DUCC 0x3C.</item>
    /// <item>STOPMIC 0x1C has the inverse guard: it naks <b>0</b>, "microprogram not started",
    ///   when the microprogram is NOT running.</item>
    /// <item>Read-back 0x0D naks <b>13</b> until CMSYSPAR has been given - and that nak is the
    ///   short two-byte form, without the status bytes.</item>
    /// </list>
    /// <para><b>[OPEN] - measured gaps, do not read as settled</b></para>
    /// (The guard ORDER is measured, not open: matrix state S5, running with no pointer given,
    /// answers -1 for 0x12/0x13/0x15/0x3C and 1 for 0x34/0x35 - running is tested first.)
    /// LOCSD 0x14 and DCSD 0x16 DO carry the running guard (measured at full length,
    /// <c>Diag_RunningGuardAtFullLength</c>: -1 while running) - but for these two the card reads
    /// the parameters FIRST, so a short one gets no reply even while running; see
    /// <see cref="LengthIsCheckedBeforeGuards"/>. ALIVE 0x1F is not decided here at all: the real
    /// card naks 7 from a hardware alive signal, not from the running cell.
    /// </remarks>
    public static class AccpCommandGuards
    {
        /// <summary>Verdict value meaning the command is accepted.</summary>
        public const int Accepted = int.MinValue;

        /// <summary>Messnak code: illegal while kicks are enabled (wire byte 0xFE).</summary>
        public const int NakKicksEnabled = -2;

        /// <summary>Messnak code: illegal while the microprogram is running (wire byte 0xFF).</summary>
        public const int NakMicroprogramRunning = -1;

        /// <summary>Messnak code: microprogram not started.</summary>
        public const int NakMicroprogramNotStarted = 0;

        /// <summary>Messnak code: no parameter pointer given.</summary>
        public const int NakNoParameterPointer = 1;

        /// <summary>Messnak code: not defined as ACCP command.</summary>
        public const int NakNoSuchCommand = 6;

        /// <summary>Messnak code the firmware emits from arm 0x0D before CMSYSPAR (undocumented).</summary>
        public const int NakSystemParametersNotGiven = 13;

        /// <summary>
        /// Returns <see cref="Accepted"/>, or the Messnak error code the real firmware answers.
        /// </summary>
        /// <param name="command">The ACCP command code (message body byte 0).</param>
        /// <param name="state">The guard state at the moment the command arrives.</param>
        /// <returns><see cref="Accepted"/> or a Messnak code (-2 .. 13).</returns>
        public static int Evaluate(byte command, AccpGuardState state)
        {
            if (!HasDispatcherArm(command))
                return NakNoSuchCommand;

            if (command == 0x1C)
                return state.MicroprogramRunning ? Accepted : NakMicroprogramNotStarted;

            if (command == 0x0D)
                return state.SystemParametersGiven ? Accepted : NakSystemParametersNotGiven;

            if (state.MicroprogramRunning && IllegalWhileRunning(command))
                return NakMicroprogramRunning;

            if (state.KicksEnabled && IllegalWhileKicksEnabled(command))
                return NakKicksEnabled;

            if (!state.ParameterPointerGiven && NeedsParameterPointer(command))
                return NakNoParameterPointer;

            return Accepted;
        }

        /// <summary>True when the Messnak for this code is the short form without status bytes.</summary>
        /// <param name="nakCode">A code returned by <see cref="Evaluate"/>.</param>
        /// <returns>True for code 13 (arm 0x0D), measured as the two bytes <c>FF 0D</c>.</returns>
        public static bool NakIsShortForm(int nakCode)
        {
            return nakCode == NakSystemParametersNotGiven;
        }

        /// <summary>
        /// The number of parameter bytes the real firmware needs before it answers a command.
        /// A message with fewer gets NO REPLY from the card and changes nothing.
        /// </summary>
        /// <param name="command">Command code.</param>
        /// <returns>
        /// The measured length, or 0 when the command takes none OR its length is not measured.
        /// </returns>
        /// <remarks>
        /// Measured by <c>AccpCommandStateMatrixTests.Diag_ParameterLengthSweep</c>: each command
        /// sent to the real ND-324716 image with 0, 1, 2 ... zero parameter bytes; the value here
        /// is the first length that got an answer. LOCSD 0x14 (20) and LMIR 0x21 (16) come from
        /// <c>Diag_LongParameterLength</c>, sent as paced frames because they do not fit the card's
        /// 16-frame FIFO; two replies arrived together at that length, so the byte below is not
        /// cleanly excluded by the test alone - the manual's layouts (128-bit MIR; 8 words + address +
        /// checksum) agree with 16 and 20. Deliberately 0: LOCSM 0x13,
        /// DUCS 0x15, LAOB32M 0x34, RAIB32M 0x35, DUCC 0x3C take their parameters from MFbus
        /// memory at the LPARP pointer, and SINTRAN sends them bare. ECHO 0x0F needs its count
        /// byte; the echoed bytes after it are not checked here.
        /// </remarks>
        public static int MinimumParameterBytes(byte command)
        {
            switch (command)
            {
                case 0x0F: case 0x38:
                    return 1;
                case 0x16: case 0x20: case 0x26: case 0x29: case 0x2A: case 0x36:
                    return 2;
                case 0x11: case 0x1E: case 0x23: case 0x27: case 0x2C: case 0x33:
                    return 4;
                case 0x0E: case 0x2D:
                    return 6;
                case 0x2B: case 0x3A:
                    return 8;
                case 0x21:            // LMIR: the 128-bit microinstruction register
                    return 16;
                case 0x14:            // LOCSD: 8 words + control-store address + checksum
                    return 20;
                default:
                    return 0;
            }
        }

        /// <summary>
        /// True for the commands whose arm reads its parameters BEFORE it tests the state guards, so a
        /// too-short message gets no reply even in a state where the full message would be refused.
        /// </summary>
        /// <param name="command">Command code.</param>
        /// <returns>True for LOCSD 0x14 and DCSD 0x16 (measured). Every other measured command tests
        /// its guards first - a bare STARTMIC 0x36 while running still naks -1.</returns>
        public static bool LengthIsCheckedBeforeGuards(byte command)
        {
            return command == 0x14 || command == 0x16;
        }

        /// <summary>True when the firmware's compare chain has an arm for this code.</summary>
        /// <param name="command">Command code.</param>
        /// <returns>False for the four holes and everything outside 0x0D-0x3E.</returns>
        public static bool HasDispatcherArm(byte command)
        {
            if (command < 0x0D || command > 0x3E) return false;
            return command != 0x19 && command != 0x1A && command != 0x2E && command != 0x2F;
        }

        private static bool IllegalWhileRunning(byte command)
        {
            switch (command)
            {
                case 0x12: case 0x13: case 0x14: case 0x15: case 0x16: case 0x1B: case 0x1E:
                case 0x22: case 0x24: case 0x36: case 0x3B: case 0x3C:
                    return true;
                default:
                    return false;
            }
        }

        private static bool IllegalWhileKicksEnabled(byte command)
        {
            return command == 0x25 || command == 0x34 || command == 0x35;
        }

        private static bool NeedsParameterPointer(byte command)
        {
            switch (command)
            {
                case 0x12: case 0x13: case 0x15: case 0x34: case 0x35: case 0x3C:
                    return true;
                default:
                    return false;
            }
        }
    }
}
