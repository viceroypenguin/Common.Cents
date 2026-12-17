namespace Common.Cents;

/// <summary>A problem encountered at a one-based line number in the source file.</summary>
public sealed record ReadDiagnostic
{
	/// <summary>The stable identifier for the problem.</summary>
	public required ReadDiagnosticCode Code { get; init; }

	/// <summary>The one-based source line where the problem was found.</summary>
	public required int Line { get; init; }

	/// <summary>A human-readable description of the problem.</summary>
	public required string Message { get; init; }

	/// <summary>Whether the issue prevented a complete read or was recovered.</summary>
	public ReadDiagnosticSeverity Severity { get; init; }
}

/// <summary>The effect of a diagnostic on the read result.</summary>
public enum ReadDiagnosticSeverity
{
	/// <summary>The issue may have prevented some or all of the export from being read.</summary>
	Error,

	/// <summary>The reader recovered from a nonstandard value or skipped a record with no reportable data.</summary>
	Warning,
}

/// <summary>Stable identifiers for problems that may require a caller's attention.</summary>
public enum ReadDiagnosticCode
{
	/// <summary>No problem was reported.</summary>
	None = 0,

	/// <summary>No non-blank input was found.</summary>
	EmptyFile = 1,

	/// <summary>The format could not be read.</summary>
	UnsupportedFormat = 2,

	/// <summary>A required field or record boundary is missing or invalid.</summary>
	MalformedRecord = 3,

	/// <summary>Multiple dates are possible. Set the date order explicitly.</summary>
	AmbiguousDate = 4,

	/// <summary>The date could not be interpreted.</summary>
	InvalidDate = 5,

	/// <summary>An amount, quantity, or price could not be interpreted.</summary>
	InvalidNumber = 6,

	/// <summary>The reader could not interpret an investment action.</summary>
	UnsupportedInvestmentAction = 7,

	/// <summary>The reader skipped an unrecognized section.</summary>
	UnsupportedSection = 8,

	/// <summary>A statement reported a failure.</summary>
	StatementError = 9,
	/// <summary>A statement control total or record count does not match its contents.</summary>
	ControlTotalMismatch = 10,
	/// <summary>The source transaction type cannot be mapped safely.</summary>
	UnsupportedTransactionType = 11,

	/// <summary>The reader interpreted a nonstandard QIF type as an other liability.</summary>
	NonstandardQifAccountType = 100,

	/// <summary>The reader skipped a QIF share addition whose memo reported zero shares.</summary>
	QifZeroShareAddition = 101,

	/// <summary>The reader skipped a QIF security price row with an empty price field.</summary>
	MissingQifPrice = 102,
}
