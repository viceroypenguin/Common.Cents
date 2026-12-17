namespace Common.Cents.Tests;

public sealed class IifReaderTests
{
	[Fact]
	public async Task ExampleRetainsDeclaredAccountsAndAllPostingsInOneEntry()
	{
		var document = await ExampleFile.Read("synthetic/quickbooks-journal.iif", FinancialFormat.Iif);

		Assert.Empty(document.Diagnostics);
		Assert.Equal([AccountKind.Bank, AccountKind.OtherAsset, AccountKind.Expense], document.Accounts.Select(a => a.Kind));
		Assert.Equal(["1010", "1020", "6010"], document.Accounts.Select(a => a.SourceId));
		var transaction = Assert.Single(document.Transactions);
		Assert.Null(transaction.AccountKey);
		Assert.Equal("1001", transaction.SourceTransactionId);
		Assert.Equal(new DateOnly(2025, 2, 3), transaction.Date);
		var entry = Assert.IsType<JournalEntry>(transaction.Details);
		Assert.Equal("P-001", entry.Number);
		Assert.Equal("GENERAL JOURNAL", entry.SourceType);
		Assert.Equal("Batch settlement", entry.Memo);
		Assert.Equal(["Checking", "Processing Fees", "Clearing"], entry.Postings.Select(p => p.AccountKey));
		Assert.Equal([98.50m, 1.50m, -100m], entry.Postings.Select(p => p.Amount));
		Assert.Equal("Example Processor", entry.Postings[1].EntityName);
		Assert.Equal("Office", entry.Postings[1].ClassName);
		Assert.Equal("Fee", entry.Postings[1].Memo);
	}

	[Fact]
	public async Task ColumnOrderAndAccountDeclarationsCanChangeAfterTransactions()
	{
		const string Text = """
			!TRNS	DATE	AMOUNT	ACCNT
			!SPL	ACCNT	AMOUNT
			!ENDTRNS
			TRNS	2025-03-04	5	Savings
			SPL	Checking	-5
			ENDTRNS
			!TRNS	ACCNT	DATE	AMOUNT
			TRNS	Savings	2025-03-04	5
			SPL	Checking	-5
			ENDTRNS
			!ACCNT	ACCNTTYPE	NAME
			ACCNT	BANK	Savings
			""";
		var document = await ReaderTest.Read(Text);

		Assert.Empty(document.Diagnostics);
		Assert.Equal(2, document.Transactions.Count);
		Assert.Equal(AccountKind.Bank, Assert.Single(document.Accounts, a => a.Key is "Savings").Kind);
		Assert.All(document.Transactions, t =>
			Assert.Equal([5m, -5m], Assert.IsType<JournalEntry>(t.Details).Postings.Select(p => p.Amount)));
	}

	[Fact]
	public async Task InvalidPostingAndUnbalancedOrUnterminatedEntriesAreSkipped()
	{
		const string Text = """
			!TRNS	DATE	AMOUNT	ACCNT
			!SPL	ACCNT	AMOUNT
			TRNS	1/31/25	30	Bad1
			SPL	Cash	?
			ENDTRNS
			TRNS	1/31/25	20	Bad2
			SPL	Cash	-10
			ENDTRNS
			TRNS	1/31/25	20	Bad3
			SPL	Cash	-20
			TRNS	1/31/25	10	Good
			SPL	Cash	-10
			ENDTRNS
			""";
		var document = await ReaderTest.Read(Text);

		Assert.True(document.IsPartial);
		Assert.Equal(["Good", "Cash"], document.Accounts.Select(a => a.Key));
		Assert.Equal([10m, -10m],
			Assert.IsType<JournalEntry>(Assert.Single(document.Transactions).Details).Postings.Select(p => p.Amount));
		Assert.Equal([
			(ReadDiagnosticCode.InvalidNumber, 4), (ReadDiagnosticCode.ControlTotalMismatch, 6), (ReadDiagnosticCode.MalformedRecord, 9),
		], document.Diagnostics.Select(d => (d.Code, d.Line)));
	}

	[Fact]
	public async Task UnsupportedListsAndOrphanSplitsProduceDiagnostics()
	{
		var document = await ReaderTest.Read("!CUST\tNAME\nCUST\tExample\n!SPL\tACCNT\tAMOUNT\nSPL\tChecking\t1\nENDTRNS");

		Assert.Equal(FinancialFormat.Iif, document.Format);
		Assert.Empty(document.Transactions);
		Assert.Equal([
			(ReadDiagnosticCode.UnsupportedSection, 1), (ReadDiagnosticCode.MalformedRecord, 4), (ReadDiagnosticCode.MalformedRecord, 5),
		], document.Diagnostics.Select(d => (d.Code, d.Line)));
	}
}
