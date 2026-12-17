namespace Common.Cents;

/// <summary>
/// One reported event. An accountless export has a null AccountKey.
/// SourceTransactionId is only meaningful within its source account.
/// </summary>
public sealed record FinancialTransaction
{
	/// <summary>The document-local account key, if the export identifies the account.</summary>
	public string? AccountKey { get; init; }

	/// <summary>The transaction date interpreted from the source.</summary>
	public required DateOnly Date { get; init; }

	/// <summary>The source transaction identifier within its account, if supplied.</summary>
	public string? SourceTransactionId { get; init; }

	/// <summary>The reported cash movement or investment event.</summary>
	public required TransactionDetails Details { get; init; }
}

/// <summary>Information shared by cash and investment events.</summary>
public abstract record TransactionDetails
{
	/// <summary>Currency of the reported amount, when known.</summary>
	public string? Currency { get; init; }

	/// <summary>Payee or statement name.</summary>
	public string? Payee { get; init; }

	/// <summary>Source memo.</summary>
	public string? Memo { get; init; }

	/// <summary>Check number or other source reference.</summary>
	public string? Number { get; init; }

	/// <summary>Whether the source marked the transaction as cleared or reconciled.</summary>
	public ClearingStatus ClearingStatus { get; init; }

	/// <summary>True when the source explicitly marks the event as reversing a previous entry.</summary>
	public bool IsReversal { get; init; }

	/// <summary>Document-local category, if assigned.</summary>
	public string? CategoryKey { get; init; }

	/// <summary>Evidence linking this side of a transfer to another account or transaction.</summary>
	public TransferReference? Transfer { get; init; }
}

/// <summary>Status assigned by the exporter.</summary>
public enum ClearingStatus
{
	/// <summary>No status was supplied.</summary>
	Unspecified,
	/// <summary>Marked as cleared.</summary>
	Cleared,
	/// <summary>Marked as reconciled.</summary>
	Reconciled,
	/// <summary>Reported as pending, before final booking.</summary>
	Pending,
}

/// <summary>
/// A reported counterparty or explicit link. AccountKey is null for unresolved destinations.
/// LinkId is a source-provided association, never inferred by comparing dates and amounts.
/// </summary>
public sealed record TransferReference
{
	/// <summary>The document-local key of a resolved destination, if available.</summary>
	public string? AccountKey { get; init; }

	/// <summary>The destination name or identifier reported by the source, if supplied.</summary>
	public string? AccountName { get; init; }

	/// <summary>The source identifier linking related events, if supplied.</summary>
	public string? LinkId { get; init; }

	/// <summary>The institution identifier for the destination, if supplied.</summary>
	public string? InstitutionId { get; init; }
}

/// <summary>A cash movement into or out of an account.</summary>
public sealed record CashMovement : TransactionDetails
{
	/// <summary>The signed cash flow. A withdrawal has a negative amount.</summary>
	public required decimal Amount { get; init; }

	/// <summary>Signed components of the amount, in source order.</summary>
	public IReadOnlyList<SplitAllocation> Splits { get; init; } = [];
}

/// <summary>One signed allocation to a category or transfer destination.</summary>
public sealed record SplitAllocation
{
	/// <summary>The signed amount allocated to this component.</summary>
	public required decimal Amount { get; init; }

	/// <summary>The document-local category key, if assigned.</summary>
	public string? CategoryKey { get; init; }

	/// <summary>The source transfer destination or link, if supplied.</summary>
	public TransferReference? Transfer { get; init; }

	/// <summary>The memo associated with this allocation, if supplied.</summary>
	public string? Memo { get; init; }
}

/// <summary>
/// A reported purchase or sale of a security.
/// </summary>
public sealed record InvestmentTrade : TransactionDetails
{
	/// <summary>The document-local security key.</summary>
	public required string SecurityKey { get; init; }

	/// <summary>The signed change in units. A purchase increases units.</summary>
	public required decimal Quantity { get; init; }

	/// <summary>The signed cash flow. A purchase consumes cash.</summary>
	public required decimal Amount { get; init; }

	/// <summary>The reported price per unit, if supplied.</summary>
	public decimal? UnitPrice { get; init; }

	/// <summary>The commission reported for the trade, if supplied.</summary>
	public decimal? Commission { get; init; }

	/// <summary>Other fees reported for the trade, if supplied.</summary>
	public decimal? Fees { get; init; }
}

/// <summary>Income, optionally reinvested in additional units of the security.</summary>
public sealed record Dividend : TransactionDetails
{
	/// <summary>The document-local security key, if the source identifies one.</summary>
	public string? SecurityKey { get; init; }

	/// <summary>The reported amount of income.</summary>
	public required decimal Amount { get; init; }

	/// <summary>The reported income classification.</summary>
	public IncomeKind Kind { get; init; } = IncomeKind.Dividend;

	/// <summary>The units acquired through reinvestment, if reported.</summary>
	public decimal? ReinvestedQuantity { get; init; }

	/// <summary>The reported price per reinvested unit, if supplied.</summary>
	public decimal? UnitPrice { get; init; }
}

/// <summary>The reported type of investment income.</summary>
public enum IncomeKind
{
	/// <summary>Dividend income.</summary>
	Dividend,
	/// <summary>Interest income.</summary>
	Interest,
	/// <summary>A capital gain distribution.</summary>
	CapitalGain,
	/// <summary>A return of capital.</summary>
	ReturnOfCapital,
	/// <summary>Other investment income.</summary>
	Other,
}

/// <summary>A transfer of units. A negative quantity means shares left the account.</summary>
public sealed record ShareTransfer : TransactionDetails
{
	/// <summary>The document-local security key.</summary>
	public required string SecurityKey { get; init; }

	/// <summary>The signed number of units transferred. A negative value means shares left the account.</summary>
	public required decimal Quantity { get; init; }
}

/// <summary>A change in units per share. The consumer decides how to adjust lots.</summary>
public sealed record StockSplit : TransactionDetails
{
	/// <summary>The document-local key of the split security.</summary>
	public required string SecurityKey { get; init; }

	/// <summary>The reported number of new units in the split ratio.</summary>
	public required decimal Numerator { get; init; }

	/// <summary>The reported number of old units in the split ratio.</summary>
	public required decimal Denominator { get; init; }

	/// <summary>The reported units before the split, if supplied.</summary>
	public decimal? OldQuantity { get; init; }

	/// <summary>The reported units after the split, if supplied.</summary>
	public decimal? NewQuantity { get; init; }

	/// <summary>The reported cash adjustment for fractional shares, if supplied.</summary>
	public decimal? CashInLieu { get; init; }

	/// <summary>New units per old unit. For example, a 2-for-1 split has a ratio of 2.</summary>
	public decimal Ratio => Numerator / Denominator;
}
