namespace Common.Cents.Tests;

public sealed class SwiftReaderTests
{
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
