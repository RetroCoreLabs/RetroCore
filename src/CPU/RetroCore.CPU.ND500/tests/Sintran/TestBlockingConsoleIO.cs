//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Threading;
using System.Threading.Tasks;
using RetroCore.CPU.ND500.Sintran.FileSystem;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Sintran
{
	/// <summary>
	/// Unit tests for BlockingConsoleIO.
	/// Tests timeout behavior, shutdown detection, and thread safety.
	/// </summary>
	[TestFixture]
	[Category("ND500")]
	[Category("Sintran")]
	[Category("ConsoleIO")]
	public class TestBlockingConsoleIO
	{
		private BlockingConsoleIO _console;

		[SetUp]
		public void Setup()
		{
			_console = new BlockingConsoleIO();
		}

		[TearDown]
		public void TearDown()
		{
			_console?.Shutdown();
			_console = null;
		}

		#region Basic Input/Output Tests

		[Test]
		public void SendInput_SingleChar_IsAvailable()
		{
			// Arrange & Act
			_console.SendInput('A');

			// Assert
			Assert.That(_console.IsInputAvailable(), Is.True);
		}

		[Test]
		public void SendInput_SingleChar_CanBeRead()
		{
			// Arrange
			_console.SendInput('X');

			// Act
			int ch = _console.ReadChar();

			// Assert
			Assert.That(ch, Is.EqualTo('X'));
			Assert.That(_console.IsInputAvailable(), Is.False);
		}

		[Test]
		public void SendInput_String_CharsQueuedInOrder()
		{
			// Arrange
			_console.SendInput("ABC");

			// Act & Assert
			Assert.That(_console.ReadChar(), Is.EqualTo('A'));
			Assert.That(_console.ReadChar(), Is.EqualTo('B'));
			Assert.That(_console.ReadChar(), Is.EqualTo('C'));
			Assert.That(_console.IsInputAvailable(), Is.False);
		}

		[Test]
		public void WriteChar_CapturedInOutputBuffer()
		{
			// Arrange & Act
			_console.WriteChar('H');
			_console.WriteChar('i');

			// Assert
			string output = _console.GetOutput();
			Assert.That(output, Is.EqualTo("Hi"));
		}

		[Test]
		public void GetOutput_ClearsBuffer()
		{
			// Arrange
			_console.WriteChar('X');
			_console.GetOutput();

			// Act
			string secondGet = _console.GetOutput();

			// Assert
			Assert.That(secondGet, Is.Empty);
		}

		[Test]
		public void ClearInput_RemovesQueuedChars()
		{
			// Arrange
			_console.SendInput("TEST");

			// Act
			_console.ClearInput();

			// Assert
			Assert.That(_console.IsInputAvailable(), Is.False);
		}

		#endregion

		#region Timeout Tests

		[Test]
		public void ReadChar_NoInput_ReturnsMinusOneAfterTimeout()
		{
			// Arrange
			_console.ReadTimeoutMs = 50;  // Short timeout for test

			// Act
			var stopwatch = System.Diagnostics.Stopwatch.StartNew();
			int ch = _console.ReadChar();
			stopwatch.Stop();

			// Assert
			Assert.That(ch, Is.EqualTo(-1), "Should return -1 on timeout");
			Assert.That(stopwatch.ElapsedMilliseconds, Is.GreaterThanOrEqualTo(40),
				"Should wait approximately the timeout period");
			Assert.That(stopwatch.ElapsedMilliseconds, Is.LessThan(200),
				"Should not wait excessively");
		}

		[Test]
		public void ReadChar_NonBlockingMode_ReturnsImmediately()
		{
			// Arrange
			_console.ReadTimeoutMs = 0;  // Non-blocking

			// Act
			var stopwatch = System.Diagnostics.Stopwatch.StartNew();
			int ch = _console.ReadChar();
			stopwatch.Stop();

			// Assert
			Assert.That(ch, Is.EqualTo(-1));
			Assert.That(stopwatch.ElapsedMilliseconds, Is.LessThan(50),
				"Non-blocking mode should return immediately");
		}

		[Test]
		public void ReadChar_InputArrivesBeforeTimeout_ReturnsChar()
		{
			// Arrange
			_console.ReadTimeoutMs = 500;

			// Send input from another thread after 50ms
			Task.Run(async () =>
			{
				await Task.Delay(50);
				_console.SendInput('Z');
			});

			// Act
			var stopwatch = System.Diagnostics.Stopwatch.StartNew();
			int ch = _console.ReadChar();
			stopwatch.Stop();

			// Assert
			Assert.That(ch, Is.EqualTo('Z'), "Should receive the sent character");
			Assert.That(stopwatch.ElapsedMilliseconds, Is.LessThan(200),
				"Should not wait for full timeout");
		}

		#endregion

		#region Shutdown Tests

		[Test]
		public void IsShutdown_InitiallyFalse()
		{
			Assert.That(_console.IsShutdown, Is.False);
		}

		[Test]
		public void Shutdown_SetsIsShutdownTrue()
		{
			// Act
			_console.Shutdown();

			// Assert
			Assert.That(_console.IsShutdown, Is.True);
		}

		[Test]
		public void ReadChar_AfterShutdown_ReturnsMinusOne()
		{
			// Arrange
			_console.ReadTimeoutMs = -1;  // Would block forever without shutdown

			// Shutdown from another thread
			Task.Run(async () =>
			{
				await Task.Delay(50);
				_console.Shutdown();
			});

			// Act
			var stopwatch = System.Diagnostics.Stopwatch.StartNew();
			int ch = _console.ReadChar();
			stopwatch.Stop();

			// Assert
			Assert.That(ch, Is.EqualTo(-1), "Should return -1 after shutdown");
			Assert.That(stopwatch.ElapsedMilliseconds, Is.LessThan(200),
				"Should not block indefinitely after shutdown");
		}

		[Test]
		public void Shutdown_UnblocksWaitingRead()
		{
			// Arrange
			_console.ReadTimeoutMs = 5000;  // Long timeout
			int result = 999;
			bool readCompleted = false;

			// Start read on background thread
			var readTask = Task.Run(() =>
			{
				result = _console.ReadChar();
				readCompleted = true;
			});

			// Wait a bit then shutdown
			Thread.Sleep(100);
			Assert.That(readCompleted, Is.False, "Read should still be waiting");

			// Act
			_console.Shutdown();

			// Wait for read to complete
			bool completed = readTask.Wait(1000);

			// Assert
			Assert.That(completed, Is.True, "Read should complete after shutdown");
			Assert.That(result, Is.EqualTo(-1), "Read should return -1");
		}

		#endregion

		#region OnOutput Event Tests

		[Test]
		public void WriteChar_FiresOnOutputEvent()
		{
			// Arrange
			int receivedChar = 0;
			_console.OnOutput += (ch) => receivedChar = ch;

			// Act
			_console.WriteChar('Q');

			// Assert
			Assert.That(receivedChar, Is.EqualTo('Q'));
		}

		[Test]
		public void WriteChar_OnOutputReceivesAllChars()
		{
			// Arrange
			string received = "";
			_console.OnOutput += (ch) => received += (char)ch;

			// Act
			_console.WriteChar('H');
			_console.WriteChar('i');
			_console.WriteChar('!');

			// Assert
			Assert.That(received, Is.EqualTo("Hi!"));
		}

		#endregion

		#region Thread Safety Tests

		[Test]
		public void ConcurrentSendAndRead_NoDeadlock()
		{
			// Arrange
			_console.ReadTimeoutMs = 100;
			int charsRead = 0;
			int charsSent = 0;
			const int charCount = 100;

			// Act - concurrent send and read
			var sendTask = Task.Run(() =>
			{
				for (int i = 0; i < charCount; i++)
				{
					_console.SendInput((char)('A' + (i % 26)));
					Interlocked.Increment(ref charsSent);
					Thread.Sleep(1);
				}
			});

			var readTask = Task.Run(() =>
			{
				for (int i = 0; i < charCount; i++)
				{
					int ch = _console.ReadChar();
					if (ch >= 0)
					{
						Interlocked.Increment(ref charsRead);
					}
				}
			});

			// Wait for both to complete
			// 100 reads that each may wait ReadTimeoutMs (100 ms) take up to 10 seconds when the sender gets
			// little processor time. The limit lies well above that, so only a real deadlock reaches it.
			bool completed = Task.WaitAll(new[] { sendTask, readTask }, 30000);

			// Assert
			Assert.That(completed, Is.True, "Should complete without deadlock");
			Assert.That(charsSent, Is.EqualTo(charCount), "All chars should be sent");
			TestContext.WriteLine($"Chars sent: {charsSent}, Chars read: {charsRead}");
		}

		#endregion
	}
}
