//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using Avalonia;

namespace RetroCore.Desktop
{
    /// <summary>
    /// Application entry point and Avalonia app-builder configuration.
    /// </summary>
    internal static class Program
    {
        /// <summary>kernel32: the parent-process value for <see cref="AttachConsole"/>.</summary>
        private const int AttachParentProcess = -1;

        /// <summary>
        /// A CLI script to run once start-up is done, from <c>--script &lt;path&gt;</c>,
        /// or <c>null</c> when none was given. Read once by the main window.
        /// </summary>
        public static string? StartupScript { get; private set; }

        /// <summary>
        /// <c>true</c> when <c>--full-speed</c> was given: run machines as fast as the host can for
        /// this run, whatever the saved preference says. Read once by the host.
        /// </summary>
        public static bool FullSpeedRequested { get; private set; }

        /// <summary>
        /// The speed given with <c>--speed</c>, in percent of the rated clock, for this run only;
        /// 0 when none was given. Read once by the host.
        /// </summary>
        public static int SpeedPercentRequested { get; private set; }

        /// <summary>
        /// The machine to start at launch, from <c>--machine &lt;id&gt;</c>, or <c>null</c> to start
        /// none. Read once by the main window.
        /// </summary>
        public static string? StartupMachineId { get; private set; }

        /// <summary>
        /// What <c>--dap</c> / <c>--dap=&lt;port&gt;</c> asked for, read once by the main window: the
        /// debugger listener on for this run, and the <c>--machine</c> machine held before its first
        /// instruction until a debugger continues it. <c>null</c> when the flag was not given.
        /// </summary>
        public static StartupArguments? StartupDebugger { get; private set; }

        /// <summary>
        /// The Demozoo key given after <c>--demozoo-key</c>, for this run, or <c>null</c> to use
        /// the one in preferences.txt. Read once by the host.
        /// </summary>
        public static string? DemozooKeyRequested { get; private set; }

        /// <summary>
        /// The command line as read, for the log settings it may carry (<c>--log-to</c>,
        /// <c>--log-file</c>, <c>--nats-server</c>, <c>--nats-subject</c>). Read once by the host.
        /// </summary>
        public static StartupArguments StartupLog { get; private set; } = new StartupArguments();

        /// <summary>
        /// What was wrong with the command line, for the status bar, or <c>null</c>.
        /// </summary>
        public static string? StartupProblem { get; private set; }

        /// <summary>
        /// Process entry point. Boots Avalonia with the classic desktop (windowed) lifetime.
        /// </summary>
        /// <remarks>
        /// Marked <c>[STAThread]</c> because several desktop platforms (Windows shell dialogs,
        /// clipboard, drag-and-drop) require a single-threaded apartment on the UI thread.
        /// </remarks>
        /// <param name="args">
        /// Command-line arguments forwarded to the desktop lifetime. <c>--script &lt;path&gt;</c>
        /// runs a CLI script once start-up is done.
        /// </param>
        [STAThread]
        public static void Main(string[] args)
        {
            // Diagnostic: capture any unhandled exception (startup or UI thread) to a crash log so a
            // silent exit-1 leaves a stack trace instead of nothing. Writing is best-effort. The path
            // is shared with the main window's startup check via CrashLog.FilePath.
            //
            // Where RetroCore keeps its files (house UI guide section 17) is opened first, so the crash
            // log, the logs and every setting below use the right folders: the pointer file
            // %USERPROFILE%\RetroCore\data-root.json names the data root. The first start with no
            // pointer takes over the old Documents\RetroCore (writes its marker and the pointer, copies
            // nothing). A missing data root is asked about in App before the main window is made;
            // nothing is made in its place.
            //
            // The environment variable RETROCORE_HOME, when it is set, names the data root for this
            // run instead (2026-12-26: one rule for every operating system, the programs and the
            // tests alike; OpenForThisProcess reads it): the pointer file is neither read nor
            // written, as with retrocore-cli's --home. Settings > Storage says the variable is in
            // force. A value that is not a full path, or a folder that is not there, stops the start
            // with a plain text: the window that asks about a missing data root offers to pick
            // another folder or use the default, and both would change the user's pointer file,
            // which a run that was told its folder must not touch.
            RetroCore.Hosting.Machines.Config.RetroCoreHome opened;
            try
            {
                opened = RetroCore.Hosting.Machines.Config.RetroCoreHome.OpenForThisProcess();
            }
            catch (InvalidOperationException ex) when (Environment.GetEnvironmentVariable(RetroCore.Abstractions.Paths.RetroCorePaths.HomeEnvironmentVariable) != null)
            {
                ShowStartProblems(new[] { ex.Message });
                Environment.ExitCode = 1;
                return;
            }
            if (opened.IsGivenForRun && opened.IsMissing)
            {
                ShowStartProblems(new[] { opened.MissingMessage() });
                Environment.ExitCode = 1;
                return;
            }
            string crashLog = CrashLog.FilePath;
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                try
                {
                    System.IO.File.AppendAllText(crashLog,
                        "[" + DateTime.Now.ToString("o") + "] UNHANDLED:\r\n" + e.ExceptionObject + "\r\n\r\n");
                }
                catch (System.IO.IOException)
                {
                }
            };

            // --full-speed is for this run only (the Machine menu's "Full speed" item saves the
            // choice; key full-speed in preferences.txt). Without --machine no machine starts at
            // launch; the window opens empty.
            StartupArguments startup = StartupArguments.Parse(args);
            if (startup.Help)
            {
                WriteHelp();
                return;
            }
            // A start option with a wrong or missing value: say so and stop, before the window opens,
            // so nothing starts with a value that was not asked for (Ronny, 2026-12-04). The same
            // messages as retrocore-cli, from the shared reader.
            if (startup.MustStop)
            {
                ShowStartProblems(startup.Problems);
                Environment.ExitCode = 1;
                return;
            }
            if (OperatingSystem.IsLinux())
            {
                System.Collections.Generic.IReadOnlyList<string> missing = MissingLibraries.Problems(MissingLibraries.IsThere);
                if (missing.Count > 0)
                {
                    ShowStartProblems(missing);
                    Environment.ExitCode = 1;
                    return;
                }
            }
            StartupScript = startup.Script;
            StartupMachineId = startup.MachineId;
            FullSpeedRequested = startup.FullSpeed;
            SpeedPercentRequested = startup.SpeedPercent;
            DemozooKeyRequested = startup.DemozooKey;
            StartupDebugger = startup.Dap ? startup : null;
            StartupProblem = startup.Problem;
            StartupLog = startup;

            // Register the pcap Ethernet backend so a machine's net=pcap option (set via the
            // generic config window or --args) resolves to a real host adapter. The host owns
            // the pcap dependency; machines reference only the abstraction.
            RetroIO.Network.Pcap.PcapEthernetBackend.RegisterFactory();
            // The built-in NAT (net=nat, the net.nat command): no native part, no admin rights.
            RetroIO.Network.Nat.NatEthernetBackend.RegisterFactory();
            // Links to other emulators (net=tcp:HOST:PORT, listen, hub, udp; the net.link command).
            RetroIO.Network.Ethernet.EthernetLinks.RegisterFactories();
            global::RetroCore.Network.DialUp.SlipDialUpService.RegisterFactory();

            // Feed the generic config's "ethernet-adapters" dynamic option with the REAL host
            // adapters, so a machine's net-device option shows them as a live dropdown.
            RetroCore.Abstractions.Machines.MachineOptionValueProviders.Register(
                "ethernet-adapters",
                RetroIO.Network.Pcap.PcapEthernetBackend.ListDeviceLabels);

            try
            {
                BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            }
            catch (Exception ex)
            {
                try
                {
                    System.IO.File.AppendAllText(crashLog,
                        "[" + DateTime.Now.ToString("o") + "] RUN-LOOP:\r\n" + ex + "\r\n\r\n");
                }
                catch (System.IO.IOException)
                {
                }
                throw;
            }
        }

        /// <summary>
        /// Builds the Avalonia application with platform auto-detection and the Inter font.
        /// </summary>
        /// <remarks>
        /// Also used by the Avalonia XAML previewer, which calls this method by convention.
        /// </remarks>
        /// <returns>
        /// The configured <see cref="AppBuilder"/>.
        /// </returns>
        public static AppBuilder BuildAvaloniaApp()
        {
            return AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .WithInterFont()
                .LogToTrace();
        }

        /// <summary>
        /// Prints the command-line help to the console the app was started from: the shared text
        /// of both programs (StartOptions.HelpText), with the window app's notes.
        /// </summary>
        /// <remarks>
        /// The app is a windowed program, so on Windows it has no console of its own: it attaches
        /// to the parent's (the shell that started it) for the length of the help text.
        /// </remarks>
        private static void WriteHelp()
        {
            if (OperatingSystem.IsWindows())
            {
                AttachConsole(AttachParentProcess);
            }
            Console.WriteLine();
            Console.Write(RetroCore.Hosting.Machines.Config.StartOptions.HelpText(
                RetroCore.Hosting.Machines.Config.StartHost.WindowApp, RetroCore.Machines.MacIIci.MacIIciStartOptions.Options));
        }

        /// <summary>
        /// Shows what is wrong with the command line, before any window opens: on the console the
        /// app was started from, and in a message box on Windows (started from a shortcut there is
        /// no console to read).
        /// </summary>
        /// <param name="problems">One plain sentence per problem.</param>
        private static void ShowStartProblems(System.Collections.Generic.IReadOnlyList<string> problems)
        {
            string text = "RetroCore did not start:\n\n" + string.Join("\n", problems) + "\n\n'retrocore --help' lists the options.";
            if (OperatingSystem.IsWindows())
            {
                AttachConsole(AttachParentProcess);
            }
            Console.Error.WriteLine();
            Console.Error.WriteLine(text);
            if (OperatingSystem.IsWindows())
            {
                MessageBox(IntPtr.Zero, text, "RetroCore", MessageBoxIconError);
            }
        }

        /// <summary>user32: the error icon for <see cref="MessageBox"/>.</summary>
        private const uint MessageBoxIconError = 0x10;

        /// <summary>user32: shows a message box (used before Avalonia is started).</summary>
        /// <param name="owner">The owner window, or zero.</param>
        /// <param name="text">The message.</param>
        /// <param name="caption">The title.</param>
        /// <param name="type">The buttons and icon.</param>
        /// <returns>The button pressed.</returns>
        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int MessageBox(IntPtr owner, string text, string caption, uint type);

        /// <summary>kernel32: attaches this process to another process's console.</summary>
        /// <param name="processId">The process whose console to use, or <see cref="AttachParentProcess"/>.</param>
        /// <returns>Non-zero on success.</returns>
        [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "AttachConsole")]
        private static extern int AttachConsole(int processId);
    }
}
