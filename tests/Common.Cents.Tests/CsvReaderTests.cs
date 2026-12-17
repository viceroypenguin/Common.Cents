namespace Common.Cents.Tests;

public sealed class CsvReaderTests
{
	[Fact]
	public async Task AnOpeningBalanceLabelAloneCannotHideTransactionsOrBadAmounts()
	{
		var result = await ReaderTest.Read("""
			Date,Description,Amount,Balance,ID
			2026-03-01,Opening Balance,5,10,
			2026-03-02,Opening Balance,0,10,recorded
			2026-03-03,Opening Balance,invalid,10,
			""");
		Assert.Equal([5m, 0m], result.Transactions.Select(t => Assert.IsType<CashMovement>(t.Details).Amount));
		Assert.Equal("recorded", result.Transactions[1].SourceTransactionId);
		Assert.All(result.Balances, b => Assert.Equal(BalanceKind.Ledger, b.Kind));
		Assert.Equal(4, Assert.Single(result.Diagnostics).Line);
	}

	[Fact]
	public async Task QuotedHeaderAndAccountlessBalancePreserveSourceDetails()
	{
		var result = await ReaderTest.Read("""
			"Code, type";Date;Payee;Description;Amount;Running Balance;Currency
			X;2024-03-01;Cafe;Lunch;-12.50;150.25;EUR
			Y;2024-03-02;;Deposit;10;bad;EUR
			""");
		Assert.Equal(3, Assert.Single(result.Diagnostics).Line);
		Assert.Empty(result.Accounts);
		var expected = new BalanceSnapshot
		{
			Date = new(2024, 3, 1),
			Amount = 150.25m,
			Currency = "EUR",
			Kind = BalanceKind.Ledger,
		};
		Assert.Equal(expected, Assert.Single(result.Balances));
		Assert.Equal("Cafe", result.Transactions[0].Details.Payee);
		Assert.Equal("Lunch", result.Transactions[0].Details.Memo);
		Assert.Equal("Deposit", result.Transactions[1].Details.Payee);
	}

	[Fact]
	public async Task ContradictoryAmountsAndDoubleNegativesAreNotDeposits()
	{
		var result = await ReaderTest.Read("""
			Date,Amount,Debit,Credit
			2025-03-01,5,5,
			2025-03-02,,,-5
			2025-03-03,(-5),,
			2025-03-04,-5,-5,
			2025-03-05,,,5
			""");
		Assert.Equal([2, 3, 4], result.Diagnostics.Select(d => d.Line));
		Assert.All(result.Diagnostics, d => Assert.Equal(ReadDiagnosticCode.InvalidNumber, d.Code));
		Assert.Equal([-5m, 5m], result.Transactions.Select(t => Assert.IsType<CashMovement>(t.Details).Amount));
	}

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
			""", new()
		{
			CsvOptions = new() { DateOrder = CsvDateOrder.DayMonthYear, NumberFormat = CsvNumberFormat.DecimalComma },
		});
		Assert.Empty(result.Accounts);
		Assert.Equal(new DateOnly(2024, 4, 3), result.Transactions[0].Date);
		Assert.Equal(-1023.45m, Assert.IsType<CashMovement>(result.Transactions[0].Details).Amount);
		Assert.Equal(20.50m, Assert.IsType<CashMovement>(result.Transactions[1].Details).Amount);
		Assert.Equal(4, Assert.Single(result.Diagnostics).Line);
	}

	[Fact]
	public async Task QifAndCsvUseIndependentDateAndNumberFormats()
	{
		var options = new FinancialReadOptions
		{
			QifOptions = new() { DateOrder = QifDateOrder.MonthDayYear, NumberFormat = QifNumberFormat.DecimalPoint },
			CsvOptions = new() { DateOrder = CsvDateOrder.DayMonthYear, NumberFormat = CsvNumberFormat.DecimalComma },
		};

		var qif = await ReaderTest.Read("!Type:Bank\nD03/04/24\nT1,234.56\n^", options);
		var csv = await ReaderTest.Read("Date;Amount\n03/04/24;1.234,56", options);

		Assert.Empty(qif.Diagnostics);
		Assert.Empty(csv.Diagnostics);
		var qifTransaction = Assert.Single(qif.Transactions);
		var csvTransaction = Assert.Single(csv.Transactions);
		Assert.Equal(new DateOnly(2024, 3, 4), qifTransaction.Date);
		Assert.Equal(new DateOnly(2024, 4, 3), csvTransaction.Date);
		Assert.Equal(1234.56m, Assert.IsType<CashMovement>(qifTransaction.Details).Amount);
		Assert.Equal(1234.56m, Assert.IsType<CashMovement>(csvTransaction.Details).Amount);
	}

	[Theory]
	[InlineData((CsvDateOrder)99, CsvNumberFormat.DecimalPoint)]
	[InlineData(CsvDateOrder.Auto, (CsvNumberFormat)99)]
	public async Task RejectsInvalidCsvSettings(CsvDateOrder dateOrder, CsvNumberFormat numberFormat)
	{
		var options = new FinancialReadOptions
		{
			CsvOptions = new() { DateOrder = dateOrder, NumberFormat = numberFormat },
		};

		await Assert.ThrowsAsync<ArgumentOutOfRangeException>("options",
			() => ReaderTest.Read("Date,Amount\n2025-01-01,1", options));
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
