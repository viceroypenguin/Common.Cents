namespace Common.Cents.Tests;

public sealed class Bai2ExampleTests
{
	[Fact]
	public async Task EmptyAccountsCanHaveBlankZeroTotals()
	{
		var result = await ExampleFile.Read("bai2/account_trailer_amount_blank_example.bai2", FinancialFormat.Bai2);
		Assert.Empty(result.Diagnostics);
		Assert.Equal(["12345", "54321"], result.Accounts.Select(a => a.SourceId));
		Assert.Empty(result.Transactions);
		Assert.Empty(result.Balances);
	}

	[Fact]
	public async Task CitiKeepsTheValueDateAndContinuationText()
	{
		var result = await ExampleFile.Read("bai2/citi_example.bai2", FinancialFormat.Bai2);
		Assert.Empty(result.Diagnostics);
		var entry = Assert.Single(result.Transactions);
		Assert.Equal(new DateOnly(2015, 7, 15), entry.Date);
		Assert.Equal("1234567890", entry.SourceTransactionId);
		var cash = Assert.IsType<CashMovement>(entry.Details);
		Assert.Equal(0.01m, cash.Amount);
		Assert.Equal("GBP", cash.Currency);
		Assert.Equal("RP12312312312312", cash.Number);
		Assert.StartsWith("FR:FP SIP INCOMING\nENDT:20150715", cash.Memo, StringComparison.Ordinal);
		Assert.Equal([100m, 100m], result.Balances.Select(b => b.Amount));
	}

	[Fact]
	public async Task NatWestSummaryLinesAreNotExtraTransactions()
	{
		var result = await ExampleFile.Read("bai2/nwb_example.bai2", FinancialFormat.Bai2);
		Assert.Empty(result.Diagnostics);
		Assert.Equal(5, result.Transactions.Count);
		Assert.Equal(-26.76m, result.Transactions.Sum(t => Assert.IsType<CashMovement>(t.Details).Amount));
		Assert.Equal([365.21m, 338.45m, 338.45m, 338.45m], result.Balances.Select(b => b.Amount));
		Assert.Equal(2, result.Balances.Count(b => b.Kind == BalanceKind.Available));
	}

	[Fact]
	public async Task SvbReusesOneAccountAcrossTwoReportingDates()
	{
		var result = await ExampleFile.Read("bai2/svb_us_example.bai2", FinancialFormat.Bai2);
		Assert.Empty(result.Diagnostics);
		var account = Assert.Single(result.Accounts);
		Assert.All(result.Transactions, t => Assert.Equal(account.Key, t.AccountKey));
		Assert.Equal([new DateOnly(2022, 2, 1), new DateOnly(2022, 2, 2)], result.Transactions.Select(t => t.Date));
		Assert.Equal([4901.96m, 9058m], result.Transactions.Select(t => Assert.IsType<CashMovement>(t.Details).Amount));
		Assert.Equal(8, result.Balances.Count);
		Assert.Equal(result.Balances[1].Amount, result.Balances[4].Amount);
	}

	[Theory]
	[InlineData("clean-funds")]
	[InlineData("clean-two-88")]
	public async Task BdeFundsAndSummaryContinuationsLeaveReferenceFieldsAligned(string file)
	{
		var result = await ExampleFile.Read($"bai2-control-check/{file}.bai2", FinancialFormat.Bai2);
		Assert.Empty(result.Diagnostics);
		Assert.Equal(1m, Assert.Single(result.Balances).Amount);
		var payment = Assert.Single(result.Transactions);
		Assert.Equal("REF", payment.SourceTransactionId);
		Assert.Equal("CUST", payment.Details.Number);
		Assert.Equal("USD", payment.Details.Currency);
		Assert.Equal(2m, Assert.IsType<CashMovement>(payment.Details).Amount);
	}

	[Fact]
	public async Task DubblInvalidTrailersDoNotHideTheUnderlyingPayments()
	{
		var result = await ExampleFile.Read("dubbl/checking-account.bai2", FinancialFormat.Bai2);
		Assert.Equal([28, 29, 30], result.Diagnostics.Select(d => d.Line));
		Assert.All(result.Diagnostics, d => Assert.Equal(ReadDiagnosticCode.ControlTotalMismatch, d.Code));
		Assert.Equal(24, result.Transactions.Count);
		Assert.Equal(11013.31m, result.Transactions.Sum(t => Assert.IsType<CashMovement>(t.Details).Amount));
		Assert.Equal([15420.50m, 26433.81m], result.Balances.Select(b => b.Amount));
	}
}
