namespace Common.Cents;

/// <summary>One export, in source order. All keys are local to this document.</summary>
public sealed record FinancialDocument
{
	/// <summary>The detected source format.</summary>
	public required FinancialFormat Format { get; init; }

	/// <summary>The source accounts, keyed within this document.</summary>
	public IReadOnlyList<SourceAccount> Accounts { get; init; } = [];

	/// <summary>The reported events in source order.</summary>
	public IReadOnlyList<FinancialTransaction> Transactions { get; init; } = [];

	/// <summary>The categories declared or referenced in the export.</summary>
	public IReadOnlyList<SourceCategory> Categories { get; init; } = [];

	/// <summary>The securities declared or referenced in the export.</summary>
	public IReadOnlyList<SourceSecurity> Securities { get; init; } = [];

	/// <summary>The prices reported for individual securities.</summary>
	public IReadOnlyList<SecurityPrice> Prices { get; init; } = [];

	/// <summary>The balance snapshots reported by the source.</summary>
	public IReadOnlyList<BalanceSnapshot> Balances { get; init; } = [];

	/// <summary>The issues encountered while reading the export.</summary>
	public IReadOnlyList<ReadDiagnostic> Diagnostics { get; init; } = [];

	/// <summary>True if the reader encountered an error. Review diagnostics before importing.</summary>
	public bool IsPartial => Diagnostics.Any(d => d.Severity == ReadDiagnosticSeverity.Error);
}

/// <summary>Format detected from the contents of an export.</summary>
public enum FinancialFormat
{
	/// <summary>The input could not be identified.</summary>
	Unknown,
	/// <summary>Quicken Interchange Format.</summary>
	Qif,
	/// <summary>Open Financial Exchange.</summary>
	Ofx,
	/// <summary>A delimited bank or card transaction export.</summary>
	Csv,
	/// <summary>ISO 20022 bank-to-customer reporting (camt.052, camt.053 or camt.054).</summary>
	Camt,
	/// <summary>SWIFT customer statement.</summary>
	Mt940,
	/// <summary>SWIFT interim transaction report.</summary>
	Mt942,
	/// <summary>BAI version 2 cash management balance reporting.</summary>
	Bai2,
	/// <summary>Intuit Interchange Format.</summary>
	Iif,
	/// <summary>A Peachtree or Sage 50 U.S. delimited journal export.</summary>
	PeachtreeCsv,
}

/// <summary>An account and its optional external identifiers, scoped to the institution.</summary>
public sealed record SourceAccount
{
	/// <summary>The document-local account key.</summary>
	public required string Key { get; init; }

	/// <summary>The account name or identifier provided by the source.</summary>
	public required string Name { get; init; }

	/// <summary>The account classification reported by the source.</summary>
	public required AccountKind Kind { get; init; }

	/// <summary>The reported account currency, if known.</summary>
	public string? Currency { get; init; }

	/// <summary>The account identifier assigned by the source, if present.</summary>
	public string? SourceId { get; init; }

	/// <summary>The institution identifier assigned by the source, if present.</summary>
	public string? InstitutionId { get; init; }
}

/// <summary>Account classification reported by the exporter.</summary>
public enum AccountKind
{
	/// <summary>No recognized classification.</summary>
	Unknown,
	/// <summary>A bank account, including checking and savings.</summary>
	Bank,
	/// <summary>Cash on hand.</summary>
	Cash,
	/// <summary>A credit card account.</summary>
	CreditCard,
	/// <summary>A brokerage or retirement account.</summary>
	Investment,
	/// <summary>Another type of asset.</summary>
	OtherAsset,
	/// <summary>Another type of liability.</summary>
	OtherLiability,
	/// <summary>An equity account.</summary>
	Equity,
	/// <summary>A revenue or other income account.</summary>
	Income,
	/// <summary>An expense or cost account.</summary>
	Expense,
}

/// <summary>A category, including its parent path if present. IsIncome is null if unspecified.</summary>
public sealed record SourceCategory
{
	/// <summary>The document-local category key.</summary>
	public required string Key { get; init; }

	/// <summary>The reported category name, including any parent path.</summary>
	public required string Name { get; init; }

	/// <summary>True for income and false for expense. Null if unspecified.</summary>
	public bool? IsIncome { get; init; }

	/// <summary>The description provided by the source, if any.</summary>
	public string? Description { get; init; }
}

/// <summary>A security referenced by name, symbol, or an identifier such as a CUSIP.</summary>
public sealed record SourceSecurity
{
	/// <summary>The document-local security key.</summary>
	public required string Key { get; init; }

	/// <summary>The name or identifier reported for the security.</summary>
	public required string Name { get; init; }

	/// <summary>The reported ticker symbol, if present.</summary>
	public string? Symbol { get; init; }

	/// <summary>The external identifier reported for the security, if present.</summary>
	public string? Identifier { get; init; }

	/// <summary>The type of external identifier, such as CUSIP, if reported.</summary>
	public string? IdentifierType { get; init; }

	/// <summary>The security classification reported by the source, if present.</summary>
	public string? Type { get; init; }
}

/// <summary>A price reported by the source for one unit of a security.</summary>
public sealed record SecurityPrice
{
	/// <summary>The document-local key of the priced security.</summary>
	public required string SecurityKey { get; init; }

	/// <summary>The date the price applies to.</summary>
	public required DateOnly Date { get; init; }

	/// <summary>The reported price per unit.</summary>
	public required decimal Price { get; init; }

	/// <summary>The currency of the reported price, if known.</summary>
	public string? Currency { get; init; }
}

/// <summary>A reported balance. The account key and date are null when absent from the export.</summary>
public sealed record BalanceSnapshot
{
	/// <summary>The document-local account key, if the export identifies the account.</summary>
	public string? AccountKey { get; init; }

	/// <summary>The reported balance date, if supplied.</summary>
	public DateOnly? Date { get; init; }

	/// <summary>The signed balance reported by the source.</summary>
	public required decimal Amount { get; init; }

	/// <summary>The reported balance currency, if known.</summary>
	public string? Currency { get; init; }

	/// <summary>The meaning of the balance in the export.</summary>
	public required BalanceKind Kind { get; init; }
}

/// <summary>The meaning of a balance in a statement.</summary>
public enum BalanceKind
{
	/// <summary>The posted or statement balance.</summary>
	Ledger,
	/// <summary>Funds available to spend.</summary>
	Available,
	/// <summary>Cash available in an investment account.</summary>
	AvailableCash,
	/// <summary>The value of holdings in an investment account.</summary>
	MarketValue,
	/// <summary>Ledger balance at the start of the statement.</summary>
	OpeningLedger,
}
