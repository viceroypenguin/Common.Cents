namespace Common.Cents.Tests;

public sealed class CsvReaderTests
{
	[Fact]
	public async Task ReadsQuotedFieldsWithEmbeddedCommasQuotesAndNewlines()
	{
		var result = await ReaderTest.Fixture("statement.csv");

		Assert.Equal(FinancialFormat.Csv, result.Format);
		Assert.Empty(result.Diagnostics);
		Assert.Equal(2, result.Transactions.Count);
		var entry = result.Transactions[0];
		Assert.Equal(Assert.Single(result.Accounts).Key, entry.AccountKey);
		Assert.Equal(new DateOnly(2025, 2, 1), entry.Date);
		Assert.Equal("0001", entry.SourceTransactionId);
		var cash = Assert.IsType<CashMovement>(entry.Details);
		Assert.Equal(-1002.5m, cash.Amount);
		Assert.Equal("Cafe, Inc.", cash.Payee);
		Assert.Equal("Lunch \"special\"\nand tip", cash.Memo?.ReplaceLineEndings("\n"));
		Assert.Equal("USD", cash.Currency);
		Assert.Equal(result.Categories[0].Key, cash.CategoryKey);
		Assert.Equal(1022.50m, result.Balances[1].Amount);
	}

	[Fact]
	public async Task SupportsLocalizedSeparateDebitsAndCredits()
	{
		var result = await ReaderTest.Read("""
			Date;Description;Debit;Credit
			03/04/24;Payment;1.023,45;
			04/04/24;Refund;;20,50
			05/04/24;Conflicting;1;2
			""", new() { CsvOptions = new() { NumberFormat = CsvNumberFormat.DecimalComma, DateOrder = CsvDateOrder.DayMonthYear } });
		Assert.Empty(result.Accounts);
		Assert.Equal(new DateOnly(2024, 4, 3), result.Transactions[0].Date);
		Assert.Equal(-1023.45m, Assert.IsType<CashMovement>(result.Transactions[0].Details).Amount);
		Assert.Equal(20.50m, Assert.IsType<CashMovement>(result.Transactions[1].Details).Amount);
		Assert.Equal(4, Assert.Single(result.Diagnostics).Line);
	}

	[Fact]
	public async Task MalformedRowsHavePhysicalLineNumbers()
	{
		var result = await ReaderTest.Read("\nDate\tAmount\n03/04/24\t15\n2024-03-05\tbad\n2024-03-06\n2024-03-07\t(5.5)");
		Assert.Equal([(ReadDiagnosticCode.AmbiguousDate, 3), (ReadDiagnosticCode.InvalidNumber, 4),
			(ReadDiagnosticCode.MalformedRecord, 5)], result.Diagnostics.Select(d => (d.Code, d.Line)));
		Assert.Equal(-5.5m, Assert.IsType<CashMovement>(Assert.Single(result.Transactions).Details).Amount);
	}

	[Theory]
	[InlineData("Date,Payee")]
	[InlineData("Date,Amount,Amount")]
	public async Task RejectsIncompleteOrDuplicateHeaders(string header)
	{
		var result = await ReaderTest.Read(header + "\n2024-01-30,10,10");
		Assert.Empty(result.Transactions);
		Assert.Equal(ReadDiagnosticCode.MalformedRecord, Assert.Single(result.Diagnostics).Code);
	}
}
