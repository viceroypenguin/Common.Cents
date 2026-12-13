using System.Text;

namespace Common.Cents.Tests;

public sealed class SwiftExampleTests
{
	[Fact]
	public async Task GnuCashDownloadKeepsLatin1NarrativeAndValueDate()
	{
		var result = await ExampleFile.Read("gnucash/downloaded.mt940", FinancialFormat.Mt940,
			new() { Encoding = Encoding.Latin1 });
		Assert.Empty(result.Diagnostics);
		var transaction = Assert.Single(result.Transactions);
		Assert.Equal(new DateOnly(2006, 4, 28), transaction.Date);
		Assert.Equal(-12.56m, Assert.IsType<CashMovement>(transaction.Details).Amount);
		Assert.Contains("ÜBERWEISUNG", transaction.Details.Memo, StringComparison.Ordinal);
		Assert.Contains("?32GNUCASH", transaction.Details.Memo, StringComparison.Ordinal);
		Assert.Equal([0m, -12.56m], result.Balances.Select(b => b.Amount));
	}

	[Fact]
	public async Task GnuCashGuideStatementPreservesDeutscheMarkAndCheckNumber()
	{
		var result = await ExampleFile.Read("gnucash-docs/gnc_sample_mt940.mt940", FinancialFormat.Mt940);
		Assert.Empty(result.Diagnostics);
		Assert.Equal("DEM", Assert.Single(result.Accounts).Currency);
		Assert.Equal(11, result.Transactions.Count);
		Assert.Equal("16703074", result.Transactions[0].Details.Number);
		Assert.Equal(-6800m, Amounts(result).First());
		Assert.Equal([84349.74m, 84437.04m], result.Balances.Select(b => b.Amount));
		Assert.Equal(87.30m, Amounts(result).Sum());
	}

	[Fact]
	public async Task GnuCashGuideReportSeparatesFundsCodeOwnerReferenceAndBankReference()
	{
		var result = await ExampleFile.Read("gnucash-docs/gnc_sample_mt942.mt942", FinancialFormat.Mt942);
		Assert.Empty(result.Diagnostics);
		var transaction = Assert.Single(result.Transactions);
		Assert.Equal("12345", transaction.SourceTransactionId);
		Assert.Equal("99999", transaction.Details.Number);
		Assert.Equal("DEM", transaction.Details.Currency);
		Assert.Equal(10000m, Assert.IsType<CashMovement>(transaction.Details).Amount);
		Assert.Equal(new DateOnly(1995, 12, 20), transaction.Date);
	}

	[Fact]
	public async Task DubblKeepsReportedBalancesIndependentOfTheDetailSum()
	{
		var result = await ExampleFile.Read("dubbl/checking-account.mt940", FinancialFormat.Mt940);
		Assert.Empty(result.Diagnostics);
		Assert.Equal(16, result.Transactions.Count);
		Assert.Equal("TRN20260302001", result.Transactions[0].SourceTransactionId);
		Assert.Equal("INV-2026-001", result.Transactions[0].Details.Number);
		Assert.Equal(8706.94m, Amounts(result).Sum());
		Assert.Equal([15420.50m, 26433.81m], result.Balances.Select(b => b.Amount));
	}

	[Fact]
	public async Task StatementNormalizerOmitsNonrefAndPreservesBankReferences()
	{
		var result = await ExampleFile.Read("statement-normalizer/sample.mt940", FinancialFormat.Mt940);
		Assert.Empty(result.Diagnostics);
		Assert.Equal(["REF1", "REF2", "REF3", "REF4"], result.Transactions.Select(t => t.SourceTransactionId));
		Assert.All(result.Transactions, t => Assert.Null(t.Details.Number));
		Assert.Equal([-45.20m, 2500m, -62.40m, -118.22m], Amounts(result));
		Assert.Equal(3274.18m, result.Balances[^1].Amount);
	}

	[Fact]
	public async Task BarclaysInterimStatementKeepsChargesAndReferences()
	{
		var result = await ExampleFile.Read("bankstatementparser-loader-mt942/barclays_gbp.mt942", FinancialFormat.Mt942);
		Assert.Empty(result.Diagnostics);
		Assert.Equal([-250.75m, 3000m, -15m], Amounts(result));
		Assert.Equal(["VISA-1234", "ACME-INV-9001", null], result.Transactions.Select(t => t.SourceTransactionId));
		Assert.Equal("GBP", Assert.Single(result.Accounts).Currency);
		Assert.Equal("FEE", result.Transactions[^1].Details.Number);
	}

	[Theory]
	[InlineData("bankstatementparser-loader-mt942/crlf-envelope.mt942", 1, "BANK-1", "Invoice payment\ncontinued", 150000)]
	[InlineData("bankstatementparser/sample.mt942", 2, "MT942-1", "Interim credit transfer\nadditional details line 2", 125050)]
	public async Task InterimNarrativesKeepContinuationLines(
		string file, int count, string reference, string memo, int cents)
	{
		var result = await ExampleFile.Read(file, FinancialFormat.Mt942);
		Assert.Empty(result.Diagnostics);
		Assert.Equal(count, result.Transactions.Count);
		Assert.Equal(reference, result.Transactions[0].SourceTransactionId);
		Assert.Equal(memo, result.Transactions[0].Details.Memo?.ReplaceLineEndings("\n"));
		Assert.Equal(cents / 100m, Amounts(result).First());
	}

	[Fact]
	public async Task CentrapayFinEnvelopePreservesEqualAndOppositeEntries()
	{
		var result = await ExampleFile.Read("swift-parser/test1.mt942", FinancialFormat.Mt942);
		Assert.Empty(result.Diagnostics);
		Assert.Equal("NZD", Assert.Single(result.Accounts).Currency);
		Assert.Equal([-5000m, 5000m], Amounts(result));
		Assert.Contains("/BENM/Transfer", result.Transactions[0].Details.Memo, StringComparison.Ordinal);
		Assert.Contains("/ORDP/test rate", result.Transactions[1].Details.Memo, StringComparison.Ordinal);
	}

	private static IEnumerable<decimal> Amounts(FinancialDocument result) =>
		result.Transactions.Select(t => Assert.IsType<CashMovement>(t.Details).Amount);
}
