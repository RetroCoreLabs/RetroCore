//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using RetroCore.Testing;

namespace RetroCore.Common.SoftFloat.Tests
{
    /// <summary>
    /// The TestFloat vector files on disk: whether they are all there, and the script that makes them.
    /// </summary>
    /// <remarks>
    /// The files are too big for the repository (about 1.2 GB). The script build-guests in
    /// src/eng/scripts/riscv fetches the sources at the commits pinned in it, builds testfloat_gen and
    /// writes the files into the softfloat folder of the RiscV machine folder it is given. On Windows
    /// build-guests.ps1 runs the same build-guests.sh inside WSL.
    /// </remarks>
    internal static class TestFloatVectorFiles
    {
        /// <summary>
        /// The script's folder below the machine folder.
        /// </summary>
        public const string FolderName = "softfloat";

        /// <summary>
        /// The list of files and their vector counts, which the script adds to after each file.
        /// </summary>
        public const string CountsFile = "COUNTS.txt";

        // Lines of the script's output kept for the message when it fails.
        private const int OutputLinesKept = 30;

        /// <summary>
        /// Finds what is missing from a vector folder.
        /// </summary>
        /// <remarks>
        /// A file counts as there only when COUNTS.txt lists it too: the script lists a file after
        /// writing it, so a file cut off by a stopped run is not listed.
        /// </remarks>
        /// <param name="folder">
        /// The softfloat folder.
        /// </param>
        /// <param name="files">
        /// The file names wanted.
        /// </param>
        /// <returns>
        /// The first file name that is missing, or null when all are there.
        /// </returns>
        public static string? FirstMissing(string folder, IReadOnlyList<string> files)
        {
            string countsPath = Path.Combine(folder, CountsFile);
            if (!File.Exists(countsPath))
            {
                return CountsFile;
            }

            HashSet<string> listed = new HashSet<string>();
            string[] lines = File.ReadAllLines(countsPath);
            for (int i = 0; i < lines.Length; i++)
            {
                int space = lines[i].IndexOf(' ');
                if (space > 0)
                {
                    listed.Add(lines[i].Substring(0, space));
                }
            }

            for (int i = 0; i < files.Count; i++)
            {
                if (!listed.Contains(files[i]) || !File.Exists(Path.Combine(folder, files[i])))
                {
                    return files[i];
                }
            }

            return null;
        }

        /// <summary>
        /// The command that makes the vector files on this kind of system.
        /// </summary>
        /// <param name="windows">
        /// True for Windows (the .ps1 script), false for the others (the .sh script).
        /// </param>
        /// <param name="scriptFolder">
        /// The folder with the build-guests scripts.
        /// </param>
        /// <param name="machineFolder">
        /// The RiscV machine folder in the data folder in use; the script makes softfloat in it.
        /// </param>
        /// <returns>
        /// The program and its arguments, output redirected.
        /// </returns>
        public static ProcessStartInfo Command(bool windows, string scriptFolder, string machineFolder)
        {
            ProcessStartInfo start = new ProcessStartInfo
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            if (windows)
            {
                start.FileName = "powershell";
                start.ArgumentList.Add("-NoProfile");
                start.ArgumentList.Add("-ExecutionPolicy");
                start.ArgumentList.Add("Bypass");
                start.ArgumentList.Add("-File");
                start.ArgumentList.Add(Path.Combine(scriptFolder, "build-guests.ps1"));
                start.ArgumentList.Add("-Out");
                start.ArgumentList.Add(machineFolder);
                start.ArgumentList.Add("-Only");
                start.ArgumentList.Add("testfloat");
            }
            else
            {
                start.FileName = "bash";
                start.ArgumentList.Add(Path.Combine(scriptFolder, "build-guests.sh"));
                start.ArgumentList.Add("--out");
                start.ArgumentList.Add(machineFolder);
                start.ArgumentList.Add("--only");
                start.ArgumentList.Add("testfloat");
            }

            return start;
        }

        /// <summary>
        /// Makes the vector files when one is missing, and does nothing when all are there.
        /// </summary>
        /// <param name="machineFolder">
        /// The RiscV machine folder in the data folder in use.
        /// </param>
        /// <param name="files">
        /// The file names wanted.
        /// </param>
        /// <param name="scriptFolder">
        /// The folder with the build-guests scripts.
        /// </param>
        /// <param name="say">
        /// Receives the messages for the person who runs the tests, and the script's output.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// The script could not be started, failed, or left a file out; the message holds the command and the end of its output.
        /// </exception>
        public static void MakeWhenMissing(string machineFolder, IReadOnlyList<string> files, string scriptFolder, Action<string> say)
        {
            string folder = Path.Combine(machineFolder, FolderName);
            string? missing = FirstMissing(folder, files);
            if (missing == null)
            {
                return;
            }

            ProcessStartInfo command = Command(OperatingSystem.IsWindows(), scriptFolder, machineFolder);
            string text = CommandText(command);
            say("The TestFloat vectors are not complete: " + missing + " is missing in " + folder + "."
                + "\nThey are made now: two source repositories are downloaded from GitHub, a generator is built, and "
                + files.Count + " files (100 million vectors, about 1.2 GB) are written there."
                + "\nThis takes long, and longer on a slow computer; it is done once. It needs git, make and gcc"
                + (OperatingSystem.IsWindows() ? " in WSL." : ".")
                + "\nCommand: " + text);

            Queue<string> last = new Queue<string>();
            int exitCode = Run(command, text, say, last);
            StringBuilder end = new StringBuilder();
            while (last.Count > 0)
            {
                end.Append('\n').Append(last.Dequeue());
            }

            if (exitCode != 0)
            {
                throw new InvalidOperationException("Making the TestFloat vectors failed with exit code " + exitCode + ".\nCommand: " + text + "\nThe end of its output:" + end);
            }

            missing = FirstMissing(folder, files);
            if (missing != null)
            {
                throw new InvalidOperationException("The script ended without an error, but " + missing + " is still missing in " + folder + ".\nCommand: " + text + "\nThe end of its output:" + end);
            }
        }

        /// <summary>
        /// The folder with the build-guests scripts in this repository.
        /// </summary>
        /// <returns>
        /// The full path.
        /// </returns>
        public static string ScriptFolder() => Path.Combine(RepoFolders.Src, "eng", "scripts", "riscv");

        private static int Run(ProcessStartInfo command, string text, Action<string> say, Queue<string> last)
        {
            using Process process = new Process { StartInfo = command };
            object gate = new object();
            DataReceivedEventHandler onLine = (sender, e) =>
            {
                if (e.Data == null)
                {
                    return;
                }

                // Output and error lines arrive on two threads.
                lock (gate)
                {
                    last.Enqueue(e.Data);
                    if (last.Count > OutputLinesKept)
                    {
                        last.Dequeue();
                    }

                    say(e.Data);
                }
            };
            process.OutputDataReceived += onLine;
            process.ErrorDataReceived += onLine;
            try
            {
                process.Start();
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                throw new InvalidOperationException("The script that makes the TestFloat vectors could not be started: " + ex.Message + "\nCommand: " + text, ex);
            }

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            process.WaitForExit();
            return process.ExitCode;
        }

        private static string CommandText(ProcessStartInfo command)
        {
            StringBuilder text = new StringBuilder(command.FileName);
            for (int i = 0; i < command.ArgumentList.Count; i++)
            {
                string argument = command.ArgumentList[i];
                text.Append(' ').Append(argument.Contains(' ') ? "\"" + argument + "\"" : argument);
            }

            return text.ToString();
        }
    }
}
