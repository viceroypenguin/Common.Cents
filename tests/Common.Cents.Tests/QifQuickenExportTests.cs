namespace Common.Cents.Tests;

public sealed class QifQuickenExportTests
{
	private const string InvestmentHeader = "!Type:Invst\n";

	private const string RenameBuy = """
		D11/30'24
		NBuy
		YExample New Name
		Q7
		CR
		MNAME CHANGED         N/C FROM
		^
		""";

	private const string RenameSell = """
		D11/30'24
		NSell
		YExample Old Name
		Q7.0
		CR
		Mname changed	N/C TO
		^
		""";

	private const string ShareAddition = "D12/31' 6\nNShrsIn\nYExample Fund\nQ3\n^";

	[Fact]
	public async Task SyntheticExportRecoversAllFourQuickenCornerCases()
	{
		var document = await ExampleFile.Read("synthetic/quicken-corner-cases.qif", FinancialFormat.Qif);

		Assert.Equal([AccountKind.OtherLiability, AccountKind.Investment], document.Accounts.Select(a => a.Kind));
		var security = Assert.Single(document.Securities);
		Assert.Collection(document.Transactions,
			payment =>
			{
				Assert.Equal(document.Accounts[0].Key, payment.AccountKey);
				Assert.Equal(-12.50m, Assert.IsType<CashMovement>(payment.Details).Amount);
			},
			addition =>
			{
				Assert.Equal(document.Accounts[1].Key, addition.AccountKey);
				var shares = Assert.IsType<ShareTransfer>(addition.Details);
				Assert.Equal(security.Key, shares.SecurityKey);
				Assert.Equal(3m, shares.Quantity);
			});
		Assert.Equal(new SecurityPrice { SecurityKey = security.Key, Date = new(2007, 6, 15), Price = 10.25m },
			Assert.Single(document.Prices));
		Assert.Equal([
			(ReadDiagnosticCode.NonstandardQifAccountType, 3),
			(ReadDiagnosticCode.NonstandardQifAccountType, 5),
			(ReadDiagnosticCode.QifZeroShareAddition, 32),
			(ReadDiagnosticCode.MissingQifPrice, 45),
		], document.Diagnostics.Select(d => (d.Code, d.Line)));
		Assert.All(document.Diagnostics, d => Assert.Equal(ReadDiagnosticSeverity.Warning, d.Severity));
		Assert.False(document.IsPartial);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task AdjacentNameChangeEntriesAreSkipped(bool sellFirst)
	{
		var pair = sellFirst ? $"{RenameSell}\n{RenameBuy}" : $"{RenameBuy}\n{RenameSell}";
		var document = await ReaderTest.Read($"{InvestmentHeader}{pair}\n{ShareAddition}");

		Assert.Empty(document.Diagnostics);
		var shares = Assert.IsType<ShareTransfer>(Assert.Single(document.Transactions).Details);
		Assert.Equal(3m, shares.Quantity);
		Assert.Equal(Assert.Single(document.Securities).Key, shares.SecurityKey);
		Assert.Equal("Example Fund", shares.SecurityKey);
	}

	[Fact]
	public async Task UnpairedNameChangeAtEndOfFileIsReported()
	{
		var document = await ReaderTest.Read(InvestmentHeader + RenameBuy);

		Assert.Empty(document.Transactions);
		var diagnostic = Assert.Single(document.Diagnostics);
		Assert.Equal((ReadDiagnosticCode.MalformedRecord, ReadDiagnosticSeverity.Error, 2),
			(diagnostic.Code, diagnostic.Severity, diagnostic.Line));
		Assert.Equal("Missing amount or quantity.", diagnostic.Message);
		Assert.True(document.IsPartial);
	}

	[Theory]
	[InlineData("Q7.0", "Q6")]
	[InlineData("D11/30'24", "D12/30'24")]
	[InlineData("N/C TO", "N/C FROM")]
	[InlineData("NSell", "NBuy")]
	[InlineData("CR", "CR\nI1")]
	[InlineData("CR", "CR\nQ2")]
	public async Task IncompleteTradesWithoutMatchingNameChangeAreReported(string original, string replacement)
	{
		var sell = RenameSell.Replace(original, replacement, StringComparison.Ordinal);
		var document = await ReaderTest.Read($"{InvestmentHeader}{RenameBuy}\n{sell}");

		Assert.Empty(document.Transactions);
		Assert.Equal([2, 9], document.Diagnostics.Select(d => d.Line));
		Assert.All(document.Diagnostics, d => Assert.Equal(ReadDiagnosticCode.MalformedRecord, d.Code));
	}

	[Theory]
	[InlineData("!Account\nNAnother Brokerage\n^\n!Type:Invst", 0)]
	[InlineData(ShareAddition, 1)]
	public async Task NameChangesCannotPairAcrossOtherRecords(string separator, int transactionCount)
	{
		var document = await ReaderTest.Read($"{InvestmentHeader}{RenameBuy}\n{separator}\n{RenameSell}");

		Assert.Equal(transactionCount, document.Transactions.Count);
		Assert.Equal(2, document.Diagnostics.Count);
		Assert.All(document.Diagnostics, d => Assert.Equal(ReadDiagnosticCode.MalformedRecord, d.Code));
	}

	[Fact]
	public async Task NameChangeMemosOnTradesWithAmountsPreserveBothTrades()
	{
		var trades = $"{RenameBuy}\n{RenameSell}".Replace("\n^", "\nT0\n^", StringComparison.Ordinal);
		var document = await ReaderTest.Read(InvestmentHeader + trades);

		Assert.Empty(document.Diagnostics);
		Assert.Equal([7m, -7m], document.Transactions.Select(t => Assert.IsType<InvestmentTrade>(t.Details).Quantity));
	}

	[Theory]
	[InlineData("", "0 shares added to account")]
	[InlineData("Q0\n", "0 shares added to the account")]
	public async Task ZeroShareAdditionMemoProducesAWarningAndSkipsTheEntry(string quantity, string memo)
	{
		var entry = $"D12/31' 6\nNShrsIn\nYZero Share Fund\n{quantity}M{memo}\n^\n";
		var document = await ReaderTest.Read(InvestmentHeader + entry + ShareAddition);

		var shares = Assert.IsType<ShareTransfer>(Assert.Single(document.Transactions).Details);
		Assert.Equal(3m, shares.Quantity);
		Assert.Equal("Example Fund", Assert.Single(document.Securities).Key);
		var diagnostic = Assert.Single(document.Diagnostics);
		Assert.Equal((ReadDiagnosticCode.QifZeroShareAddition, ReadDiagnosticSeverity.Warning),
			(diagnostic.Code, diagnostic.Severity));
		Assert.Equal(quantity.Length == 0 ? 5 : 6, diagnostic.Line);
		Assert.False(document.IsPartial);
	}

	[Theory]
	[InlineData("ShrsIn", "", "Shares added to account", ReadDiagnosticCode.MalformedRecord)]
	[InlineData("ShrsOut", "", "0 shares added to account", ReadDiagnosticCode.MalformedRecord)]
	[InlineData("ShrsIn", "Qinvalid\n", "0 shares added to account", ReadDiagnosticCode.InvalidNumber)]
	public async Task OtherMalformedShareRecordsStillReportErrors(
		string action, string quantity, string memo, ReadDiagnosticCode code)
	{
		var document = await ReaderTest.Read($"{InvestmentHeader}D12/31' 6\nN{action}\nYExample Fund\n{quantity}M{memo}\n^");

		Assert.Empty(document.Transactions);
		var diagnostic = Assert.Single(document.Diagnostics);
		Assert.Equal((code, ReadDiagnosticSeverity.Error), (diagnostic.Code, diagnostic.Severity));
		Assert.True(document.IsPartial);
	}

	[Fact]
	public async Task NonzeroShareQuantityTakesPrecedenceOverZeroShareMemo()
	{
		var document = await ReaderTest.Read(InvestmentHeader
			+ "D12/31' 6\nNShrsIn\nYExample Fund\nQ3\nM0 shares added to account\n^");

		Assert.Empty(document.Diagnostics);
		Assert.Equal(3m, Assert.IsType<ShareTransfer>(Assert.Single(document.Transactions).Details).Quantity);
	}

	[Fact]
	public async Task MissingPricesWarnAndExplicitZeroPricesRemain()
	{
		var document = await ReaderTest.Read("""
			!Type:Prices
			"Missing",," 4/14' 6"
			"AlsoMissing"," "," 4/5' 6"
			"Zero",0," 4/14' 6"
			^
			""");

		var price = Assert.Single(document.Prices);
		Assert.Equal(0m, price.Price);
		Assert.Equal(new DateOnly(2006, 4, 14), price.Date);
		Assert.Equal("Zero", Assert.Single(document.Securities).Symbol);
		Assert.Equal([2, 3], document.Diagnostics.Select(d => d.Line));
		Assert.All(document.Diagnostics, d =>
			Assert.Equal((ReadDiagnosticCode.MissingQifPrice, ReadDiagnosticSeverity.Warning), (d.Code, d.Severity)));
		Assert.False(document.IsPartial);
	}
}
