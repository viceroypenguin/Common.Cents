namespace Common.Cents.Tests;

public sealed class SwiftReaderTests
{
	[Fact]
	public async Task NarrativeIsNotAMessageHeaderOrATerminator()
	{
		var result = await ReaderTest.Read("""
			:20:STMT
			:25:A
			:61:250101D2,50NTRFNONREF
			:86:Payment :90C: reference {4: note
			- additional detail
			:62F:C250101EUR10,00
			""");
		Assert.Empty(result.Diagnostics);
		Assert.Equal(FinancialFormat.Mt940, result.Format);
		var cash = Assert.Single(result.Transactions).Details;
		Assert.Equal("EUR", cash.Currency);
		Assert.Equal("Payment :90C: reference {4: note\n- additional detail", cash.Memo?.ReplaceLineEndings("\n"));
	}

	[Fact]
	public async Task IntradaySummaryCurrencyIsLocalToTheAccount()
	{
		var result = await ReaderTest.Read(":20:ONE\n:25:A\n:61:250102C1,NTRFNONREF\n:20:TWO\n:25:B\n:61:250102D1,NTRFNONREF\n:90D:1USD1,");
		Assert.Empty(result.Diagnostics);
		Assert.Equal(FinancialFormat.Mt942, result.Format);
		Assert.Null(result.Transactions[0].Details.Currency);
		Assert.Equal("USD", result.Transactions[1].Details.Currency);
	}

	[Fact]
	public async Task OtherFinMessageTypesAreUnsupported()
	{
		var result = await ReaderTest.Read("{1:F01BANK}{2:I103BANK}{4:\n:20:WIRE\n:25:ACCOUNT\n-}");
		Assert.Equal(FinancialFormat.Unknown, result.Format);
		Assert.Equal(ReadDiagnosticCode.UnsupportedFormat, Assert.Single(result.Diagnostics).Code);
	}

	[Fact]
	public async Task BalanceCannotUseGroupingOrAnInvalidCurrency()
	{
		var result = await ReaderTest.Read(":25:A\n:60F:C250131EUR1.234\n:62F:C25013112315,00");
		Assert.Empty(result.Balances);
		Assert.Equal([2, 3], result.Diagnostics.Select(d => d.Line));
	}

	[Fact]
	public async Task StatementKeepsBalancesValueDatesAndBothReferences()
	{
		var result = await ReaderTest.Fixture("statement.mt940");
		Assert.Equal(FinancialFormat.Mt940, result.Format);
		Assert.Empty(result.Diagnostics);
		Assert.Equal("EUR", Assert.Single(result.Accounts).Currency);
		Assert.Equal(2, result.Transactions.Count);
		var debit = result.Transactions[0];
		Assert.Equal("BANK-1", debit.SourceTransactionId);
		Assert.Equal(new DateOnly(2025, 1, 1), debit.Date);
		Assert.Equal("INVOICE001", debit.Details.Number);
		Assert.Equal("Invoice 001\nAdditional text", debit.Details.Memo?.ReplaceLineEndings("\n"));
		Assert.Equal(-12.34m, Assert.IsType<CashMovement>(debit.Details).Amount);
		Assert.Equal(10m, Assert.IsType<CashMovement>(result.Transactions[1].Details).Amount);
		Assert.Null(result.Transactions[1].Details.Number);
		Assert.Equal([BalanceKind.OpeningLedger, BalanceKind.Ledger, BalanceKind.Available], result.Balances.Select(b => b.Kind));
		Assert.Equal(147.66m, result.Balances[1].Amount);
	}

	[Fact]
	public async Task InterimReportUnderstandsReversedCreditsAndDebits()
	{
		var result = await ReaderTest.Fixture("interim.mt942");
		Assert.Equal(FinancialFormat.Mt942, result.Format);
		Assert.Empty(result.Diagnostics);
		Assert.Empty(result.Balances);
		Assert.All(result.Transactions, t =>
		{
			Assert.Equal("GBP", t.Details.Currency);
			Assert.True(t.Details.IsReversal);
		});
		Assert.Equal([-20m, 14m], result.Transactions.Select(t => Assert.IsType<CashMovement>(t.Details).Amount));
	}

	[Fact]
	public async Task InvalidLinesDoNotLeakDescriptionsOrAccountState()
	{
		var result = await ReaderTest.Read("""
			:20:ONE
			:25:A
			:60F:D991231USD1,00
			:61:991231C10,NTRFNONREF
			:61:000230D11,NTRFREF
			:86:Invalid
			:20:TWO
			:25:B
			:60F:bad
			:61:invalid
			:61:000101D1,NTRFREF
			""");
		Assert.Equal([5, 9, 10], result.Diagnostics.Select(d => d.Line));
		Assert.Equal(-1m, Assert.Single(result.Balances).Amount);
		Assert.Equal("A", result.Transactions[0].AccountKey);
		Assert.Null(result.Transactions[0].Details.Memo);
		Assert.Equal("B", result.Transactions[1].AccountKey);
		Assert.Null(result.Transactions[1].Details.Currency);
		Assert.Equal(new DateOnly(2000, 1, 1), result.Transactions[1].Date);
	}
}
