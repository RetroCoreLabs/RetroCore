//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Sintran.FileSystem;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Sintran
{
	/// <summary>
	/// Test interactive input/output with NC program via BlockingConsoleIO.
	/// This validates the keyboard input path from UI to SINTRAN console.
	/// </summary>
	[TestFixture]
	[Category("ND500")]
	[Category("Sintran")]
	[Category("Interactive")]
	public class TestNC_InteractiveInput
	{
		private static readonly string TEST_DOM_FILE = GetTestDomFile();
		private static string GetTestDomFile()
		{
			string windowsPath = @"D:\ND\500\FraTor\nc\nc-a06.dom";
			string linuxPath = "/mnt/d/ND/500/FraTor/nc/nc-a06.dom";
			return File.Exists(windowsPath) ? windowsPath : linuxPath;
		}

		private CpuND500 _cpu;
		private SystemBusAdapter _systemBus;
		private GenericMachineMemory _mem;
		private BlockingConsoleIO _console;
		private StringBuilder _output;
		private volatile bool _cpuRunning;
		private Thread _cpuThread;

		[SetUp]
		public void Setup()
		{
			// Initialize memory (16MB for ND-500)
			_mem = new GenericMachineMemory(16 * 1024 * 1024);
			_systemBus = new SystemBusAdapter(_mem);
			_mem.SetEndian(RetroCore.Abstractions.Memory.Endian.BigEndian);

			// Initialize CPU with SINTRAN emulation
			_cpu = new CpuND500(new Registers(), _systemBus);

			// Set up BlockingConsoleIO for interactive input/output
			_console = new BlockingConsoleIO();
			_output = new StringBuilder();

			// Capture console output
			_console.OnOutput += (ch) =>
			{
				lock (_output)
				{
					_output.Append((char)ch);
				}
			};

			// Connect to SINTRAN
			if (_cpu.SintranEmulation != null)
			{
				_cpu.SintranEmulation.ConsoleIO = _console;
			}
		}

		[TearDown]
		public void TearDown()
		{
			// Stop CPU thread
			_cpuRunning = false;
			_console?.Shutdown();

			if (_cpuThread != null && _cpuThread.IsAlive)
			{
				_cpuThread.Join(2000);
			}

			if (_cpu?.SintranEmulation != null)
			{
				_cpu.SintranEmulation.Shutdown();
			}

			_cpu = null;
			_systemBus = null;
			_mem = null;
			_console = null;
			_output = null;
		}

		/// <summary>
		/// Run CPU in background thread until stopped or crashed
		/// </summary>
		private void StartCpuThread()
		{
			_cpuRunning = true;
			_cpuThread = new Thread(() =>
			{
				while (_cpuRunning && (_cpu.CpuRegisters.stopMode & (StopMode.CRASHED | StopMode.HALT)) == 0)
				{
					try
					{
						_cpu.ExecuteOneClockCycle(false);
					}
					catch (Exception ex)
					{
						TestContext.WriteLine($"CPU exception: {ex.Message}");
						break;
					}
				}
			});
			_cpuThread.IsBackground = true;
			_cpuThread.Start();
		}

		/// <summary>
		/// Get current captured output
		/// </summary>
		private string GetOutput()
		{
			lock (_output)
			{
				return _output.ToString();
			}
		}

		/// <summary>
		/// Wait for output to contain expected text
		/// </summary>
		private bool WaitForOutput(string expected, int timeoutMs = 5000)
		{
			var start = DateTime.Now;
			while ((DateTime.Now - start).TotalMilliseconds < timeoutMs)
			{
				if (GetOutput().Contains(expected))
					return true;
				Thread.Sleep(50);
			}
			return false;
		}

		/// <summary>
		/// Send input string to console
		/// </summary>
		private void SendInput(string input)
		{
			_console.SendInput(input);
		}

		[Test]
		public void NC_LoadAndShowPrompt()
		{
			// Skip if DOM file doesn't exist
			if (!File.Exists(TEST_DOM_FILE))
			{
				Assert.Ignore($"Test DOM file not found: {TEST_DOM_FILE}");
				return;
			}

			// Load DOM file
			string result = _cpu.LoadDOMFile(TEST_DOM_FILE, targetDomain: 1, autoStart: true, verbose: false);
			TestContext.WriteLine($"Load result length: {result.Length}");
			Assert.That(result.Length, Is.GreaterThan(0), "Load should produce some result");

			// Start CPU
			StartCpuThread();

			// Wait for initial output - give more time
			Thread.Sleep(2000);

			// Get and display output
			string output = GetOutput();
			TestContext.WriteLine($"=== Console Output ({output.Length} chars) ===");
			TestContext.WriteLine(output);
			TestContext.WriteLine($"=== End Output ===");

			Assert.That(output.Length, Is.GreaterThan(0), "Should have some output from NC");
		}

		[Test]
		public void NC_SendHelpCommand()
		{
			// Skip if DOM file doesn't exist
			if (!File.Exists(TEST_DOM_FILE))
			{
				Assert.Ignore($"Test DOM file not found: {TEST_DOM_FILE}");
				return;
			}

			// Load DOM file
			string result = _cpu.LoadDOMFile(TEST_DOM_FILE, targetDomain: 1, autoStart: true, verbose: false);
			Assert.That(result.Length, Is.GreaterThan(0), "Load should produce some result");

			// Start CPU
			StartCpuThread();

			// Wait for initial output - give time for NC to start
			Thread.Sleep(2000);

			string initialOutput = GetOutput();
			TestContext.WriteLine($"=== Initial Output ({initialOutput.Length} chars) ===");
			TestContext.WriteLine(initialOutput);
			TestContext.WriteLine($"=== End Initial ===");

			// Clear output to see just the help response
			lock (_output)
			{
				_output.Clear();
			}

			// Send "help" command followed by Enter (carriage return)
			TestContext.WriteLine("Sending: help<CR>");
			SendInput("help\r");

			// Wait for response
			Thread.Sleep(2000); // Give time for full output

			// Get and display output
			string output = GetOutput();
			TestContext.WriteLine($"=== Help Response ({output.Length} chars) ===");
			TestContext.WriteLine(output);
			TestContext.WriteLine($"=== End Response ===");

			// Verify we got some response
			Assert.That(output.Length, Is.GreaterThan(0), "Should get response to help command");
		}

		[Test]
		public void NC_SendHelpCommandTwice()
		{
			// Skip if DOM file doesn't exist
			if (!File.Exists(TEST_DOM_FILE))
			{
				Assert.Ignore($"Test DOM file not found: {TEST_DOM_FILE}");
				return;
			}

			// Load DOM file
			string result = _cpu.LoadDOMFile(TEST_DOM_FILE, targetDomain: 1, autoStart: true, verbose: false);
			Assert.That(result.Length, Is.GreaterThan(0), "Load should produce some result");

			// Start CPU
			StartCpuThread();

			// Wait for initial output - give time for NC to start
			Thread.Sleep(2000);

			string initialOutput = GetOutput();
			TestContext.WriteLine($"=== Initial Output ({initialOutput.Length} chars) ===");
			TestContext.WriteLine(initialOutput);
			TestContext.WriteLine($"=== End Initial Output ===");

			// Clear output
			lock (_output)
			{
				_output.Clear();
			}

			// Send first "help" command
			TestContext.WriteLine("\nSending: help<CR> (first time)");
			SendInput("help\r");

			// Wait for response
			Thread.Sleep(2000);

			string firstHelp = GetOutput();
			TestContext.WriteLine($"=== First Help Response ({firstHelp.Length} chars) ===");
			TestContext.WriteLine(firstHelp);
			TestContext.WriteLine($"=== End First Help ===");

			// Clear output
			lock (_output)
			{
				_output.Clear();
			}

			// Send second "help" command
			TestContext.WriteLine("\nSending: help<CR> (second time)");
			SendInput("help\r");

			// Wait for response
			Thread.Sleep(2000);

			string secondHelp = GetOutput();
			TestContext.WriteLine($"=== Second Help Response ({secondHelp.Length} chars) ===");
			TestContext.WriteLine(secondHelp);
			TestContext.WriteLine($"=== End Second Help ===");

			// Both responses should have content
			Assert.That(firstHelp.Length, Is.GreaterThan(0), "First help should produce output");
			Assert.That(secondHelp.Length, Is.GreaterThan(0), "Second help should produce output");
		}
	}
}
