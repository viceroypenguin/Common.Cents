using System.Text;

namespace Common.Cents;

/// <summary>Controls how exporter-specific values are interpreted.</summary>
public sealed record FinancialReadOptions
{
	/// <summary>Fallback text encoding. A byte order mark takes precedence.</summary>
	public Encoding? Encoding { get; init; }
}
