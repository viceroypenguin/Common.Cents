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

	public bool TryAddJournalEntry(JournalEntry entry, DateOnly date, int line, string? sourceId = null)
	{
		if (entry.Postings.Count < 2)
		{
			Report(ReadDiagnosticCode.MalformedRecord, line, "A journal entry requires at least two postings.");
			return false;
		}

		try
		{
			if (entry.Postings.Sum(p => p.Amount) != 0m)
			{
				Report(ReadDiagnosticCode.ControlTotalMismatch, line, "The journal entry's debits and credits do not balance.");
				return false;
			}
		}
		catch (OverflowException)
		{
			Report(ReadDiagnosticCode.InvalidNumber, line, "The journal entry total exceeds the supported range.");
			return false;
		}

		foreach (var posting in entry.Postings)
		{
			var key = posting.AccountKey;
			Accounts.TryAdd(key, new() { Key = key, Name = key, Kind = AccountKind.Unknown });
		}

		Transactions.Add(new() { Date = date, SourceTransactionId = sourceId, Details = entry });
		return true;
	}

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
