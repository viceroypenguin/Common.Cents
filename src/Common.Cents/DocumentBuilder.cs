namespace Common.Cents;

/// <summary>Per-read state. Later declarations may complete an earlier reference.</summary>
internal sealed class DocumentBuilder(FinancialFormat format)
{
	public Dictionary<string, SourceAccount> Accounts { get; } = [with(StringComparer.Ordinal)];
	public List<FinancialTransaction> Transactions { get; } = [];
	public Dictionary<string, SourceCategory> Categories { get; } = [with(StringComparer.Ordinal)];
	public Dictionary<string, SourceSecurity> Securities { get; } = [with(StringComparer.Ordinal)];
	public List<SecurityPrice> Prices { get; } = [];
	public List<BalanceSnapshot> Balances { get; } = [];
	public List<ReadDiagnostic> Diagnostics { get; } = [];

	public void Report(
		ReadDiagnosticCode code, int line, string message, ReadDiagnosticSeverity severity = ReadDiagnosticSeverity.Error) =>
		Diagnostics.Add(new() { Code = code, Line = line, Message = message, Severity = severity });

	public FinancialDocument Build() =>
		new()
		{
			Format = format,
			Accounts = [.. Accounts.Values],
			Transactions = Transactions.AsReadOnly(),
			Categories = [.. Categories.Values],
			Securities = [.. Securities.Values],
			Prices = Prices.AsReadOnly(),
			Balances = Balances.AsReadOnly(),
			Diagnostics = Diagnostics.AsReadOnly(),
		};
}
