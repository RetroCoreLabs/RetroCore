//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500.Assembler.Models
{
	/// <summary>
	/// Represents an error encountered during assembly
	/// </summary>
	public class AssemblerError
	{
		/// <summary>
		/// Error message
		/// </summary>
		public string Message { get; set; }

		/// <summary>
		/// Line number where error occurred (1-based, 0 if not applicable)
		/// </summary>
		public int Line { get; set; }

		/// <summary>
		/// Column number where error occurred (1-based, 0 if not applicable)
		/// </summary>
		public int Column { get; set; }

		/// <summary>
		/// Error severity
		/// </summary>
		public ErrorSeverity Severity { get; set; }

		public AssemblerError(string message, int line = 0, int column = 0, ErrorSeverity severity = ErrorSeverity.Error)
		{
			Message = message;
			Line = line;
			Column = column;
			Severity = severity;
		}

		public override string ToString()
		{
			if (Line > 0 && Column > 0)
				return $"{Severity} at line {Line}, column {Column}: {Message}";
			if (Line > 0)
				return $"{Severity} at line {Line}: {Message}";
			return $"{Severity}: {Message}";
		}
	}

	/// <summary>
	/// Error severity levels
	/// </summary>
	public enum ErrorSeverity
	{
		Warning,
		Error,
		Fatal
	}
}
