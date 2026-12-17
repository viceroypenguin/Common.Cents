namespace Common.Cents.Tests;

public sealed class PeachtreeCsvReaderTests
{
	[Fact]
	public async Task GeneralJournalUsesDistributionCountAndTransactionNumber()
	{
		var document = await ExampleFile.Read("synthetic/peachtree-general-journal.csv", FinancialFormat.PeachtreeCsv);

		Assert.Empty(document.Diagnostics);
		Assert.Equal(["01010", "06010", "01020"], document.Accounts.Select(a => a.SourceId));
		Assert.Equal(["701", "702"], document.Transactions.Select(t => t.SourceTransactionId));
		Assert.All(document.Transactions, t =>
		{
			Assert.Null(t.AccountKey);
			Assert.Equal(new DateOnly(2025, 2, 3), t.Date);
			Assert.Equal("J-001", t.Details.Number);
		});
		var first = Assert.IsType<JournalEntry>(document.Transactions[0].Details);
		Assert.Equal("General Journal", first.SourceType);
		Assert.Equal("Transfer, net of fees", first.Postings[0].Memo);
		Assert.Equal([98.50m, 1.50m, -100m], first.Postings.Select(p => p.Amount));
		var second = Assert.IsType<JournalEntry>(document.Transactions[1].Details);
		Assert.Equal([25m, -25m], second.Postings.Select(p => p.Amount));
	}

	[Fact]
	public async Task CashReceiptRetainsCashDistributionsAndDiscounts()
	{
		var document = await ExampleFile.Read("synthetic/peachtree-cash-receipts.csv", FinancialFormat.PeachtreeCsv);

		Assert.Empty(document.Diagnostics);
		var entry = Assert.IsType<JournalEntry>(Assert.Single(document.Transactions).Details);
		Assert.Equal("Cash Receipts Journal", entry.SourceType);
		Assert.Equal("RC-001", entry.Number);
		Assert.Equal("C001", entry.Payee);
		Assert.Equal(["01010", "04001", "06200", "04002", "06200"], entry.Postings.Select(p => p.AccountKey));
		Assert.Equal([98m, -60m, 1m, -40m, 1m], entry.Postings.Select(p => p.Amount));
	}

	[Fact]
	public async Task CashDisbursementRetainsCheckNumberAndCreditDiscount()
	{
		var document = await ExampleFile.Read("synthetic/peachtree-cash-disbursements.csv", FinancialFormat.PeachtreeCsv);

		Assert.Empty(document.Diagnostics);
		var entry = Assert.IsType<JournalEntry>(Assert.Single(document.Transactions).Details);
		Assert.Equal("Cash Disbursements Journal", entry.SourceType);
		Assert.Equal("CK-001", entry.Number);
		Assert.Equal("V001", entry.Payee);
		Assert.Equal("Example check", entry.Memo);
		Assert.Equal(["01010", "06020", "06200"], entry.Postings.Select(p => p.AccountKey));
		Assert.Equal([-98m, 100m, -2m], entry.Postings.Select(p => p.Amount));
	}

	[Fact]
	public async Task InvalidGroupsDoNotConsumeFollowingEntries()
	{
		const string Text = """
			Date,Reference,Number of Distributions,GL Account,Description,Amount
			02/03/25,J1,3,1010,Truncated,1.00
			02/03/25,J2,2,1010,Missing account,1.00
			02/03/25,J2,2,,Missing account,-1.00
			02/03/25,J3,2,1010,Unbalanced,2.00
			02/03/25,J3,2,1020,Unbalanced,-1.00
			02/03/25,J4,2,1010,Valid,2.00
			02/03/25,J4,2,1020,Valid,(2.00)
			""";
		var document = await ReaderTest.Read(Text);

		Assert.True(document.IsPartial);
		Assert.Equal("J4", Assert.Single(document.Transactions).Details.Number);
		Assert.Equal([
			(ReadDiagnosticCode.ControlTotalMismatch, 2),
			(ReadDiagnosticCode.MalformedRecord, 4),
			(ReadDiagnosticCode.ControlTotalMismatch, 5),
		], document.Diagnostics.Select(d => (d.Code, d.Line)));
	}

	[Fact]
	public async Task UnrecognizedJournalDoesNotBecomeBankStatementRows()
	{
		var document = await ReaderTest.Read("""
			Date,Customer ID,Invoice/CM #,Number of Distributions,G/L Account,Amount
			2/3/25,C1,123,1,4000,-50
			""");

		Assert.Equal(FinancialFormat.PeachtreeCsv, document.Format);
		Assert.Empty(document.Transactions);
		Assert.Equal(ReadDiagnosticCode.UnsupportedSection, Assert.Single(document.Diagnostics).Code);
	}

	[Fact]
	public async Task MissingAccountColumnDoesNotMakeTheJournalAStatement()
	{
		var document = await ReaderTest.Read("Date,Reference,Number of Distributions,Amount\n2/3/25,J1,2,50\n2/3/25,J1,2,-50");

		Assert.Equal(FinancialFormat.PeachtreeCsv, document.Format);
		Assert.Empty(document.Transactions);
		Assert.Equal(ReadDiagnosticCode.MalformedRecord, Assert.Single(document.Diagnostics).Code);
	}

	[Fact]
	public async Task BankCsvOptionsDoNotChangePeachtreeConventions()
	{
		var document = await ReaderTest.Read("""
			Date,Reference,Number of Distributions,G/L Account,Amount
			02/03/25,J1,2,0010,1.25
			02/03/25,J1,2,0020,-1.25
			""", new() { CsvOptions = new() { DateOrder = CsvDateOrder.DayMonthYear, NumberFormat = CsvNumberFormat.DecimalComma } });

		Assert.Empty(document.Diagnostics);
		var transaction = Assert.Single(document.Transactions);
		Assert.Equal(new DateOnly(2025, 2, 3), transaction.Date);
		Assert.Equal([1.25m, -1.25m], Assert.IsType<JournalEntry>(transaction.Details).Postings.Select(p => p.Amount));
	}
}
