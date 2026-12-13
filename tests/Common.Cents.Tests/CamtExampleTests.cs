namespace Common.Cents.Tests;

public sealed class CamtExampleTests
{
	[Fact]
	public async Task IntradayReportDistinguishesPendingAndBookedEntries()
	{
		var result = await ExampleFile.Read("statement-normalizer/sample.camt052.xml", FinancialFormat.Camt);
		Assert.Empty(result.Diagnostics);
		Assert.Equal(["IRPT1", "IRPT2"], result.Transactions.Select(t => t.SourceTransactionId));
		Assert.Equal([ClearingStatus.Pending, ClearingStatus.Cleared], result.Transactions.Select(t => t.Details.ClearingStatus));
		Assert.Equal([-19.99m, 820m], Amounts(result));
		Assert.Equal("CARD PAYMENT COFFEE BAR CENTRAL", result.Transactions[0].Details.Memo);
	}

	[Fact]
	public async Task PriorClosingBalanceAndPlaceholderReferencesAreHandledSeparately()
	{
		var result = await ExampleFile.Read("ofxstatement-iso20022/camt052.xml", FinancialFormat.Camt);
		Assert.Empty(result.Diagnostics);
		Assert.Equal(5, result.Transactions.Count);
		Assert.All(result.Transactions, t => Assert.Null(t.SourceTransactionId));
		Assert.Equal([268.35m, 16.95m], result.Balances.Select(b => b.Amount));
		Assert.Equal(new DateOnly(2021, 2, 4), result.Balances[0].Date);
		Assert.Equal(new DateOnly(2021, 2, 5), result.Balances[1].Date);
		Assert.Equal(result.Balances[1].Amount, result.Balances[0].Amount + Amounts(result).Sum());
	}

	[Fact]
	public async Task SwissStatementKeepsServiceAndEndToEndReferences()
	{
		var result = await ExampleFile.Read("ofxstatement-iso20022/camt053.xml", FinancialFormat.Camt);
		Assert.Empty(result.Diagnostics);
		var transaction = Assert.Single(result.Transactions);
		Assert.Equal("8082230156M02SJ62/1010", transaction.SourceTransactionId);
		Assert.Equal("9502830971", transaction.Details.Transfer?.LinkId);
		Assert.Equal("CHF", transaction.Details.Currency);
		Assert.Equal("PAYMENT INFO", transaction.Details.Memo);
		Assert.Equal(1284.30m, Assert.IsType<CashMovement>(transaction.Details).Amount);
		Assert.Equal([832.01m, 2116.31m, 2116.31m], result.Balances.Select(b => b.Amount));
	}

	[Fact]
	public async Task DirigibleBatchDoesNotDoubleCountInvoices()
	{
		var result = await ExampleFile.Read("dirigible/statement-batch.camt053.xml", FinancialFormat.Camt);
		Assert.Empty(result.Diagnostics);
		Assert.Equal([300m, 55m, -40m], Amounts(result));
		var batch = Assert.IsType<CashMovement>(result.Transactions[0].Details);
		Assert.Equal([100m, 120m, 80m], batch.Splits.Select(s => s.Amount));
		Assert.Equal(["INV-2001", "INV-2002", null], batch.Splits.Select(s => s.Transfer?.LinkId));
		Assert.Equal(ClearingStatus.Pending, result.Transactions[1].Details.ClearingStatus);
		Assert.True(result.Transactions[2].Details.IsReversal);
	}

	[Fact]
	public async Task SwedishStatementReconcilesSignedCashWithLedgerBalances()
	{
		var result = await ExampleFile.Read("bankstatementparser/camt.053.001.02.xml", FinancialFormat.Camt);
		Assert.Empty(result.Diagnostics);
		Assert.Equal([105678.50m, -200000m, 30000m], Amounts(result));
		Assert.Equal([500000m, 435678.50m], result.Balances.Select(b => b.Amount));
		Assert.Equal(result.Balances[1].Amount, result.Balances[0].Amount + Amounts(result).Sum());
		Assert.All(result.Transactions, t => Assert.Equal("SEK", t.Details.Currency));
	}

	[Fact]
	public async Task CreditNotificationKeepsTheBookingDateAndRemittanceReference()
	{
		var result = await ExampleFile.Read("Iso20022Net/camt.054.001.02.xml", FinancialFormat.Camt);
		Assert.Empty(result.Diagnostics);
		Assert.Empty(result.Balances);
		var credit = Assert.Single(result.Transactions);
		Assert.Equal(new DateOnly(2010, 10, 18), credit.Date);
		Assert.Equal("AAAASESS-FP-CN-98765/01", credit.SourceTransactionId);
		Assert.Equal("MUELL/FINP/RA12345", credit.Details.Transfer?.LinkId);
		Assert.Equal(105678.50m, Assert.IsType<CashMovement>(credit.Details).Amount);
	}

	private static IEnumerable<decimal> Amounts(FinancialDocument result) =>
		result.Transactions.Select(t => Assert.IsType<CashMovement>(t.Details).Amount);
}
