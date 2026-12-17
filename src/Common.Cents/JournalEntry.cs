namespace Common.Cents;

/// <summary>One source entry whose debit and credit postings belong to the same transaction.</summary>
public sealed record JournalEntry : TransactionDetails
{
	/// <summary>The postings in source order. Each posting identifies its own ledger account.</summary>
	public required IReadOnlyList<JournalPosting> Postings { get; init; }

	/// <summary>The transaction type reported by the exporter, if supplied.</summary>
	public string? SourceType { get; init; }
}

/// <summary>A debit or credit to a source ledger account within a journal entry.</summary>
public sealed record JournalPosting
{
	/// <summary>The document-local key of the ledger account.</summary>
	public required string AccountKey { get; init; }

	/// <summary>The signed posting amount. Debits are positive and credits are negative.</summary>
	public required decimal Amount { get; init; }

	/// <summary>The memo reported for the posting, if supplied.</summary>
	public string? Memo { get; init; }

	/// <summary>The customer, vendor, employee, or other entity named on the posting.</summary>
	public string? EntityName { get; init; }

	/// <summary>The source class assigned to this posting, if supplied.</summary>
	public string? ClassName { get; init; }
}
