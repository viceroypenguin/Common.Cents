using System.Text;

namespace Common.Cents;

/// <summary>Controls how exporter-specific values are interpreted.</summary>
public sealed record FinancialReadOptions
{
	/// <summary>Settings for reading QIF exports.</summary>
	public QifOptions QifOptions { get; init; }

	/// <summary>Settings for reading delimited exports.</summary>
	public CsvOptions CsvOptions { get; init; }

	/// <summary>Fallback text encoding. A byte order mark takes precedence.</summary>
	public Encoding? Encoding { get; init; }
}
