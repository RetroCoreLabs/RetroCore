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
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;

using NUnit.Framework;

using RetroCore.Testing;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// The help is inside the one exe file of each program: both are published as they are released, started from
    /// an empty folder, and asked for their help over MCP.
    /// </summary>
    /// <remarks>
    /// On request only: a publish takes minutes. RetroCore needs a display; on Linux give it a hidden one
    /// (<c>xvfb-run</c>). NuGet needs the package login of the build in the environment.
    /// </remarks>
    [TestFixture]
    [Explicit("Publishes both programs as one file each and starts them; takes minutes.")]
    public sealed class SingleFileHelpTests
    {
        private static readonly TimeSpan s_publishLimit = TimeSpan.FromMinutes(20);
        private static readonly TimeSpan s_startLimit = TimeSpan.FromMinutes(2);

        /// <summary>
        /// The published program is one file, and answers machine.help with the text of the pages.
        /// </summary>
        /// <param name="project">The project folder under Apps.</param>
        /// <param name="program">The program's file name without an ending.</param>
        [TestCase("RetroCore.Cli", "retrocore-cli")]
        [TestCase("RetroCore.Desktop", "RetroCore")]
        public void ThePublishedFile_HoldsTheHelp(string project, string program)
        {
            // Not in the system's temporary folder: the two publishes take some hundred megabytes.
            string work = Path.Combine(TestContext.CurrentContext.WorkDirectory, "single-file-help", project);
            if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
            string published = Path.Combine(work, "out");
            string home = Path.Combine(work, "home");
            Directory.CreateDirectory(home);
            string rid = System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier;
            Publish(Path.Combine(RepoFolders.Src, "Apps", project, project + ".csproj"), rid, published);

            string[] files = Directory.GetFiles(published, "*", SearchOption.AllDirectories);
            for (int i = 0; i < files.Length; i++) TestContext.Out.WriteLine(files[i] + " " + new FileInfo(files[i]).Length);
            string[] help = Directory.GetFiles(published, "*.md", SearchOption.AllDirectories);
            Assert.That(help, Is.Empty, "no help file lies beside the program");

            // Only the program itself is taken along, so nothing beside it can hold the text.
            string file = program + (OperatingSystem.IsWindows() ? ".exe" : string.Empty);
            string alone = Path.Combine(work, "alone");
            Directory.CreateDirectory(alone);
            File.Copy(Path.Combine(published, file), Path.Combine(alone, file));

            int port = FreePort();
            ProcessStartInfo start = new ProcessStartInfo(Path.Combine(alone, file)) { WorkingDirectory = alone };
            start.ArgumentList.Add("--home");
            start.ArgumentList.Add(home);
            start.ArgumentList.Add("--mcp=" + port);
            if (project == "RetroCore.Cli") start.ArgumentList.Add("--console");
            start.RedirectStandardInput = true;
            start.RedirectStandardOutput = true;
            start.RedirectStandardError = true;
            using Process process = Process.Start(start)!;
            StringBuilder said = new StringBuilder();
            process.OutputDataReceived += (sender, e) => Append(said, e.Data);
            process.ErrorDataReceived += (sender, e) => Append(said, e.Data);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            try
            {
                using TcpClient client = Connect(port, process, said);
                using StreamReader reader = new StreamReader(client.GetStream());
                using StreamWriter writer = new StreamWriter(client.GetStream()) { AutoFlush = true, NewLine = "\n" };

                Assert.That(Ask(reader, writer, "machine.help sun4m-lx install"), Does.Contain("boot cdrom").And.Contain("suninstall"));
                Assert.That(Ask(reader, writer, "machine.help commodorelcd start"), Does.Contain("Left Alt + Shift"));
                Assert.That(Ask(reader, writer, "machine.help sun4m-lx reference"), Does.Contain("Machines/Sun4m/ROMs"), "the generated chapter");
            }
            finally
            {
                process.Kill();
                process.WaitForExit();
            }
        }

        private static void Append(StringBuilder text, string? line)
        {
            lock (text) text.AppendLine(line);
        }

        private static void Publish(string project, string rid, string folder)
        {
            // The program that runs this test is the one that publishes: the same .NET.
            string dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";
            ProcessStartInfo start = new ProcessStartInfo(dotnet) { RedirectStandardOutput = true, RedirectStandardError = true };

            // The settings of .github/workflows/release.yml.
            string[] arguments =
            {
                "publish", project, "-c", "Release", "-r", rid, "--self-contained", "true", "-p:PublishSingleFile=true",
                "-p:IncludeNativeLibrariesForSelfExtract=true", "-p:EnableCompressionInSingleFile=true", "-p:DebugType=none",
                "-p:DebugSymbols=false", "-p:TreatWarningsAsErrors=false", "-nodeReuse:false", "-o", folder,
            };
            for (int i = 0; i < arguments.Length; i++) start.ArgumentList.Add(arguments[i]);

            // The test runner's own MSBuild settings would lead the publish to the runner's files.
            start.Environment.Remove("MSBuildSDKsPath");
            start.Environment.Remove("MSBUILD_EXE_PATH");
            start.Environment.Remove("MSBuildExtensionsPath");
            StringBuilder said = new StringBuilder();
            using Process process = Process.Start(start)!;
            process.OutputDataReceived += (sender, e) => Append(said, e.Data);
            process.ErrorDataReceived += (sender, e) => Append(said, e.Data);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            bool ended = process.WaitForExit((int)s_publishLimit.TotalMilliseconds);
            if (!ended) process.Kill();
            lock (said) Assert.That(ended && process.ExitCode == 0, Is.True, said.ToString());
        }

        private static int FreePort()
        {
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        private static TcpClient Connect(int port, Process process, StringBuilder said)
        {
            Stopwatch waited = Stopwatch.StartNew();
            while (true)
            {
                try
                {
                    TcpClient client = new TcpClient();
                    client.Connect(IPAddress.Loopback, port);
                    client.ReceiveTimeout = (int)s_startLimit.TotalMilliseconds;
                    return client;
                }
                catch (SocketException)
                {
                    lock (said) Assert.That(!process.HasExited && waited.Elapsed < s_startLimit, Is.True, "the program does not answer. It said: " + said);
                    Thread.Sleep(200);
                }
            }
        }

        // One command over MCP: JSON-RPC, one message on a line.
        private static string Ask(StreamReader reader, StreamWriter writer, string commandLine)
        {
            Dictionary<string, object> request = new Dictionary<string, object>
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 1,
                ["method"] = "tools/call",
                ["params"] = new Dictionary<string, object>
                {
                    ["name"] = "cli_run",
                    ["arguments"] = new Dictionary<string, object> { ["command"] = commandLine },
                },
            };
            writer.WriteLine(JsonSerializer.Serialize(request));
            string answer = reader.ReadLine() ?? string.Empty;
            using JsonDocument document = JsonDocument.Parse(answer);
            Assert.That(document.RootElement.TryGetProperty("result", out JsonElement result), Is.True, answer);
            string text = result.GetProperty("content")[0].GetProperty("text").GetString() ?? string.Empty;

            // The console text is cut into lines of a fixed width, which may fall inside the words looked for.
            return string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        }
    }
}
