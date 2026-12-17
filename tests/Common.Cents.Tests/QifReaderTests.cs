using System.Text;

namespace Common.Cents.Tests;

public sealed class QifReaderTests
{
	[Fact]
	public async Task ExplicitOrderKeepsIsoDatesAndFractionalTradePrices()
	{
		var result = await ReaderTest.Read("!Type:Invst\nD2024-01-31\nNBuy\nYFund\nI12 3/8\nQ2\nT24.75\n^",
			new() { QifOptions = new() { DateOrder = QifDateOrder.MonthDayYear } });
		Assert.Empty(result.Diagnostics);
		var trade = Assert.IsType<InvestmentTrade>(Assert.Single(result.Transactions).Details);
		Assert.Equal(12.375m, trade.UnitPrice);
	}

	[Fact]
	public async Task InvalidAllocationAndDestinationDoNotBecomeValidCategories()
	{
		var result = await ReaderTest.Read("!Type:Bank\nD1/30/24\nT-20\nSFood\n$-5\n^\nD1/31/24\nT1\nL[Bad\n^");
		Assert.Equal([4, 9], result.Diagnostics.Select(d => d.Line));
		Assert.Equal("Food", Assert.Single(result.Categories).Name);
		Assert.Equal(2, result.Transactions.Count);
		Assert.Null(result.Transactions[1].Details.CategoryKey);
	}

	[Fact]
	public async Task PriceRequiresAnUnambiguousSymbolAndValidFraction()
	{
		var result = await ReaderTest.Read("""
			!Type:Prices
			"F",12,"1/31/24"
			"G",1/2/3,"1/31/24"
			^
			!Type:Security
			NFirst
			SF
			^
			NSecond
			SF
			^
			""");
		Assert.Empty(result.Prices);
		Assert.Contains(result.Diagnostics, d => d is { Line: 2, Code: ReadDiagnosticCode.MalformedRecord });
		Assert.Contains(result.Diagnostics, d => d is { Line: 3, Code: ReadDiagnosticCode.InvalidNumber });
	}

	[Fact]
	public async Task MissingAccountNameClearsThePreviousAccount()
	{
		var result = await ReaderTest.Read("!Account\nNFirst\n^\nTBank\n^\n!Type:Bank\nD1/31/24\nT7\n^");
		Assert.Null(Assert.Single(result.Transactions).AccountKey);
		Assert.Equal(4, Assert.Single(result.Diagnostics).Line);
	}

	[Fact]
	public async Task BankExportNeedsNoAccount()
	{
		var document = await ReaderTest.Fixture("bank.qif");

		Assert.Equal(FinancialFormat.Qif, document.Format);
		Assert.False(document.IsPartial);
		Assert.Empty(document.Accounts);
		Assert.All(document.Transactions, t => Assert.Null(t.AccountKey));
		Assert.Equal(new DateOnly(1999, 3, 25), document.Transactions[0].Date);
		Assert.Equal(new DateOnly(2004, 3, 26), document.Transactions[1].Date);
		var cash = Assert.IsType<CashMovement>(document.Transactions[0].Details);
		Assert.Equal(-1234.56m, cash.Amount);
		Assert.Equal("Sam's", cash.Payee);
		Assert.Equal("Household supplies", cash.Memo);
		Assert.Equal("4001", cash.Number);
		Assert.Equal(ClearingStatus.Cleared, cash.ClearingStatus);
		Assert.Equal(Assert.Single(document.Categories).Key, cash.CategoryKey);
	}

	[Fact]
	public async Task MixedExportResolvesLaterDeclarationsAndInterpretsQuickenSplits()
	{
		var document = await ReaderTest.Fixture("mixed.qif");

		Assert.Empty(document.Diagnostics);
		Assert.Equal(3, document.Accounts.Count);
		var checking = document.Accounts[0];
		var brokerage = document.Accounts[1];
		var savings = document.Accounts[2];
		Assert.Equal(AccountKind.Investment, brokerage.Kind);
		var expected = new BalanceSnapshot
		{
			AccountKey = checking.Key,
			Date = new(2023, 12, 31),
			Amount = 1000m,
			Kind = BalanceKind.Ledger,
		};
		Assert.Equal(expected, Assert.Single(document.Balances));

		var cash = Assert.IsType<CashMovement>(document.Transactions[0].Details);
		Assert.Equal(checking.Key, document.Transactions[0].AccountKey);
		Assert.Equal(-50m, cash.Amount);
		Assert.False(document.Categories[0].IsIncome);
		Assert.Equal(document.Categories[0].Key, cash.Splits[0].CategoryKey);
		Assert.Equal("Weekly shop", cash.Splits[0].Memo);
		Assert.Equal(-40m, cash.Splits[0].Amount);
		Assert.Equal(-10m, cash.Splits[1].Amount);
		Assert.Equal(savings.Key, cash.Splits[1].Transfer?.AccountKey);

		var security = Assert.Single(document.Securities);
		Assert.Equal("EXF", security.Symbol);
		Assert.Equal(2, document.Prices.Count);
		Assert.All(document.Prices, p => Assert.Equal(security.Key, p.SecurityKey));
		Assert.Equal(12.375m, document.Prices[0].Price);
		Assert.Equal(13.4m, document.Prices[1].Price);
		var trade = Assert.IsType<InvestmentTrade>(document.Transactions[1].Details);
		Assert.Equal(-43m, trade.Amount);
		Assert.Equal(4.25m, trade.Quantity);
		Assert.Equal(0.50m, trade.Commission);
		Assert.Equal(10m, trade.UnitPrice);
		Assert.Equal(brokerage.Key, document.Transactions[2].AccountKey);
		var split = Assert.IsType<StockSplit>(document.Transactions[2].Details);
		Assert.Equal(security.Key, split.SecurityKey);
		Assert.Equal(2m, split.Ratio);
		var income = Assert.IsType<Dividend>(document.Transactions[3].Details);
		Assert.Equal(checking.Key, income.Transfer?.AccountKey);
		Assert.Equal("Income", income.CategoryKey);
		Assert.Equal(-2.25m, Assert.IsType<ShareTransfer>(document.Transactions[4].Details).Quantity);
		Assert.Equal(savings.Key, document.Transactions[5].AccountKey);
	}

	[Fact]
	public async Task IdenticalTransfersRemainSeparateWithBothDestinations()
	{
		const string Text = """
			!Account
			NFrom
			^
			!Type:Bank
			D2024-02-01
			T-20
			L[To]
			^
			D2024-02-01
			T-20
			L[To]
			^
			!Account
			NTo
			^
			!Type:Bank
			D2024-02-01
			T20
			L[From]
			^
			D2024-02-01
			T20
			L[From]
			^
			""";
		var result = await ReaderTest.Read(Text);

		Assert.Empty(result.Diagnostics);
		Assert.Equal(4, result.Transactions.Count);
		Assert.All(result.Transactions, (t, i) =>
		{
			Assert.Equal(result.Accounts[i / 2].Key, t.AccountKey);
			Assert.Equal(result.Accounts[1 - (i / 2)].Key, t.Details.Transfer?.AccountKey);
			Assert.Null(t.Details.Transfer?.LinkId);
		});
	}

	[Fact]
	public async Task AmbiguityIsReportedUnlessOrderIsSupplied()
	{
		const string Text = "!Type:Cash\nD03/04/24\nT1\n^";
		var result = await ReaderTest.Read(Text);
		Assert.Empty(result.Transactions);
		Assert.True(result.IsPartial);
		var diagnostic = Assert.Single(result.Diagnostics);
		Assert.Equal(ReadDiagnosticCode.AmbiguousDate, diagnostic.Code);
		Assert.Equal(2, diagnostic.Line);

		var us = await ReaderTest.Read(Text, new() { QifOptions = new() { DateOrder = QifDateOrder.MonthDayYear } });
		var uk = await ReaderTest.Read(Text, new() { QifOptions = new() { DateOrder = QifDateOrder.DayMonthYear } });
		Assert.Equal(new DateOnly(2024, 3, 4), Assert.Single(us.Transactions).Date);
		Assert.Equal(new DateOnly(2024, 4, 3), Assert.Single(uk.Transactions).Date);
	}

	[Theory]
	[InlineData((QifDateOrder)99, QifNumberFormat.DecimalPoint)]
	[InlineData(QifDateOrder.Auto, (QifNumberFormat)99)]
	public async Task RejectsInvalidQifSettings(QifDateOrder dateOrder, QifNumberFormat numberFormat)
	{
		var options = new FinancialReadOptions
		{
			QifOptions = new() { DateOrder = dateOrder, NumberFormat = numberFormat },
		};

		await Assert.ThrowsAsync<ArgumentOutOfRangeException>("options",
			() => ReaderTest.Read("!Type:Bank\nD1/1/25\nT1\n^", options));
	}

	[Fact]
	public async Task LocalizedInputHonorsOptionsAndPreservesUnresolvedDestinations()
	{
		var result = await ReaderTest.Read("!Type:CCard\rD31.03.2024\rT-1.234,56\rPCafé\rL[External]\r^",
			new() { QifOptions = new() { NumberFormat = QifNumberFormat.DecimalComma }, Encoding = Encoding.Latin1 });
		var cash = Assert.IsType<CashMovement>(Assert.Single(result.Transactions).Details);
		Assert.Equal(-1234.56m, cash.Amount);
		Assert.Equal("Café", cash.Payee);
		Assert.Equal("External", cash.Transfer?.AccountName);
		Assert.Null(cash.Transfer?.AccountKey);
	}

	[Fact]
	public async Task InvalidRecordsDoNotHideFollowingTransactions()
	{
		var result = await ReaderTest.Read("""
			!Type:Bank
			D2/30/2024
			T2
			^
			D2/28/2024
			T1,25
			^
			!Type:Invst
			D2/28/2024
			NUnknown
			^
			D2/28/2024
			NStkSplit
			Q0
			YFund
			^
			!Type:Class
			NClass
			^
			!Type:Bank
			D2/29/2024
			T17
			^
			D2/29/2024
			T18
			""");
		Assert.Equal(17m, Assert.IsType<CashMovement>(Assert.Single(result.Transactions).Details).Amount);
		Assert.Equal(
			[(ReadDiagnosticCode.InvalidDate, 2), (ReadDiagnosticCode.InvalidNumber, 6),
				(ReadDiagnosticCode.UnsupportedInvestmentAction, 10), (ReadDiagnosticCode.MalformedRecord, 14),
				(ReadDiagnosticCode.UnsupportedSection, 17), (ReadDiagnosticCode.MalformedRecord, 24)],
			result.Diagnostics.Select(d => (d.Code, d.Line)));
	}

	[Fact]
	public async Task SaleReinvestmentAndReverseSplitPreserveDirection()
	{
		var document = await ReaderTest.Read("""
			!Type:Invst
			D1/25/2024
			NSellX
			YFund
			Q4
			T50
			L[External]
			^
			D1/26/2024
			NReinvDiv
			YFund
			T10
			Q0.8
			I12.50
			^
			D1/27/2024
			NStkSplit
			YFund
			Q5
			^
			""");
		Assert.Empty(document.Diagnostics);
		var sale = Assert.IsType<InvestmentTrade>(document.Transactions[0].Details);
		Assert.Equal(50m, sale.Amount);
		Assert.Equal(-4m, sale.Quantity);
		Assert.Equal("External", sale.Transfer?.AccountName);
		Assert.Equal(0.8m, Assert.IsType<Dividend>(document.Transactions[1].Details).ReinvestedQuantity);
		Assert.Equal(0.5m, Assert.IsType<StockSplit>(document.Transactions[2].Details).Ratio);
	}

	[Fact]
	public async Task MissingTerminatorDoesNotMergeTwoRecords()
	{
		var result = await ReaderTest.Read("!Type:Bank\nD1/25/24\nT14\nD1/26/24\nT7\n^");
		Assert.Equal(ReadDiagnosticCode.MalformedRecord, Assert.Single(result.Diagnostics).Code);
		Assert.Equal(7m, Assert.IsType<CashMovement>(Assert.Single(result.Transactions).Details).Amount);
	}
}
