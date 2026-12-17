using System.Text;

namespace Common.Cents.Tests;

public sealed class GnuCashQifTests
{
	// Money 95's French examples use Latin-1 but keep month-first dates and US number conventions.
	private static Task<FinancialDocument> Read(string file) =>
		ExampleFile.Read($"gnucash/{file}.qif", FinancialFormat.Qif, new()
		{
			QifOptions = new() { DateOrder = QifDateOrder.MonthDayYear },
			Encoding = Encoding.Latin1,
		});

	[Fact]
	public async Task Money95BankPreservesAccentedPayeesAndCategoryNames()
	{
		var result = await Read("Money95bank_fr");
		Assert.Empty(result.Diagnostics);
		Assert.Equal(143, result.Transactions.Count);
		Assert.Equal("Crédit Mutuel", result.Transactions[^1].Details.Payee);
		Assert.Contains(result.Categories, c => c.Name is "Loisirs:Canal Plus-Câble");
		Assert.Equal(8822.40m, CashTotal(result));
	}

	[Fact]
	public async Task Money95SavingsIsABankSectionDespiteTheFileName()
	{
		var result = await Read("Money95invst_fr");
		Assert.Empty(result.Diagnostics);
		Assert.Equal(10, result.Transactions.Count);
		Assert.Equal(164608.32m, CashTotal(result));
		var withdrawal = Assert.Single(result.Transactions, t => t.Details.Memo is "Pour équilibrage");
		Assert.Equal(-4500m, Assert.IsType<CashMovement>(withdrawal.Details).Amount);
		Assert.Equal("Compte courant", withdrawal.Details.Transfer?.AccountName);
	}

	[Fact]
	public async Task Money95MutualFundPurchasesIncludeCommissionAndFundingAccount()
	{
		var result = await Read("Money95mfunds_fr");
		Assert.Empty(result.Diagnostics);
		var trades = result.Transactions.Select(t => Assert.IsType<InvestmentTrade>(t.Details)).ToArray();
		Assert.Equal([60m, 90m, 60m], trades.Select(t => t.Quantity));
		Assert.Equal([-24618.15m, -32544m, -20532m], trades.Select(t => t.Amount));
		Assert.Equal(6337.35m, trades[0].Commission);
		Assert.All(trades, trade => Assert.Equal("Livret bleu", trade.Transfer?.AccountName));
	}

	[Fact]
	public async Task Money95StocksKeepsFractionalShares()
	{
		var result = await Read("Money95stocks_fr");
		Assert.Empty(result.Diagnostics);
		Assert.Equal(28, result.Transactions.Count);
		Assert.Equal(2, result.Securities.Count);
		var incoming = Assert.IsType<ShareTransfer>(result.Transactions[0].Details);
		Assert.Equal(94.008451m, incoming.Quantity);
		var buy = Assert.IsType<InvestmentTrade>(result.Transactions[^1].Details);
		Assert.Equal(incoming.SecurityKey, buy.SecurityKey);
		Assert.Equal(2.459171m, buy.Quantity);
		Assert.Equal(-482.10m, buy.Amount);
	}

	[Fact]
	public async Task AbcAllKeepsAllocationsAndReportsUnsupportedSections()
	{
		var result = await Read("abc-all");
		Assert.Equal([1, 507], result.Diagnostics.Select(d => d.Line));
		Assert.All(result.Diagnostics, d => Assert.Equal(ReadDiagnosticCode.UnsupportedSection, d.Code));
		Assert.Equal(6, result.Accounts.Count);
		Assert.Equal(10, result.Transactions.Count);
		var deposit = Assert.IsType<CashMovement>(result.Transactions[2].Details);
		Assert.Equal(3300m, deposit.Amount);
		Assert.Equal([1100m, 1900m, 300m], deposit.Splits.Select(s => s.Amount));
	}

	[Fact]
	public async Task AbcAndSwipePreserveBothSidesOfCapitalGainTransfers()
	{
		var bank = await Read("abc");
		var broker = await Read("swipe");
		Assert.Empty(bank.Diagnostics);
		Assert.Empty(broker.Diagnostics);
		Assert.Equal(7, bank.Transactions.Count);
		Assert.Equal(11, broker.Transactions.Count);
		Assert.Empty(bank.Accounts);
		Assert.Empty(broker.Accounts);
		var receipts = bank.Transactions.Where(t => t.Date == new DateOnly(1997, 11, 11)).ToArray();
		Assert.Equal([12m, 11m], receipts.Select(t => Assert.IsType<CashMovement>(t.Details).Amount));
		Assert.All(receipts, t => Assert.Equal("Swipe Brokers", t.Details.Transfer?.AccountName));
		var distributions = broker.Transactions.Select(t => t.Details).OfType<Dividend>()
			.Where(d => d is { Kind: IncomeKind.CapitalGain, Transfer: not null }).ToArray();
		Assert.Equal([12m, 11m], distributions.Select(d => d.Amount));
		Assert.All(distributions, d => Assert.Equal("ABC Bank", d.Transfer?.AccountName));
	}

	[Fact]
	public async Task AbcDefaultsReportAmbiguityAtTheOriginalDateLine()
	{
		var result = await ExampleFile.Read("gnucash/abc.qif", FinancialFormat.Qif);
		Assert.Equal(4, result.Diagnostics.Count);
		Assert.All(result.Diagnostics, d => Assert.Equal(ReadDiagnosticCode.AmbiguousDate, d.Code));
		Assert.Equal(9, result.Diagnostics[0].Line);
		Assert.Equal(3, result.Transactions.Count);
	}

	[Fact]
	public async Task SwipeSignsPurchasesAndSales()
	{
		var result = await Read("swipe");
		Assert.Empty(result.Diagnostics);
		var buy = Assert.IsType<InvestmentTrade>(result.Transactions[1].Details);
		var sale = Assert.IsType<InvestmentTrade>(result.Transactions[^1].Details);
		Assert.Equal(buy.SecurityKey, sale.SecurityKey);
		Assert.Equal((100m, -3500m), (buy.Quantity, buy.Amount));
		Assert.Equal((-10m, 500m), (sale.Quantity, sale.Amount));
	}

	[Fact]
	public async Task BogusKeepsDeclaredTransferDestinationBeforeMemorizedSection()
	{
		var result = await Read("bogus");
		var issue = Assert.Single(result.Diagnostics);
		Assert.Equal((ReadDiagnosticCode.UnsupportedSection, 534), (issue.Code, issue.Line));
		Assert.Equal(8, result.Transactions.Count);
		var destination = Assert.Single(result.Accounts, a => a.Kind == AccountKind.Investment);
		Assert.Equal(destination.Key, result.Transactions[^1].Details.Transfer?.AccountKey);
	}

	[Fact]
	public async Task CbbSplitsKeepSignedComponentsAndMemos()
	{
		var result = await Read("cbb-export");
		Assert.Empty(result.Diagnostics);
		Assert.Equal(9, result.Transactions.Count);
		Assert.Equal(-507.59m, CashTotal(result));
		var payment = Assert.IsType<CashMovement>(result.Transactions[1].Details);
		Assert.Equal([-53.30m, -44.75m], payment.Splits.Select(s => s.Amount));
		Assert.Equal("Wal-Mart", payment.Splits[1].Memo);
	}

	[Fact]
	public async Task DivXKeepsIncomeTypesAndResolvesDeclaredDestinations()
	{
		var result = await Read("divx");
		Assert.Empty(result.Diagnostics);
		Assert.Equal(7, result.Transactions.Count);
		var income = result.Transactions.Select(t => t.Details).OfType<Dividend>().ToArray();
		Assert.Equal([IncomeKind.Dividend, IncomeKind.Interest, IncomeKind.Other], income.Select(d => d.Kind));
		Assert.Equal([0.75m, 62.93m, 36m], income.Select(d => d.Amount));
		Assert.Equal(result.Accounts[0].Key, income[0].Transfer?.AccountKey);
	}

	[Theory]
	[InlineData("every", 16, 164, 20, 142, 1605)]
	[InlineData("quicktest", 14, 47, 16, 29, 757)]
	public async Task QuickenInvestmentHistoryKeepsDistinctEvents(
		string file, int accounts, int transactions, int trades, int distributions, int memorizedLine)
	{
		var result = await Read(file);
		Assert.Equal([1, memorizedLine], result.Diagnostics.Select(d => d.Line));
		Assert.All(result.Diagnostics, d => Assert.Equal(ReadDiagnosticCode.UnsupportedSection, d.Code));
		Assert.Equal(accounts, result.Accounts.Count);
		Assert.Equal(transactions, result.Transactions.Count);
		Assert.Equal(trades, result.Transactions.Count(t => t.Details is InvestmentTrade));
		Assert.Equal(distributions, result.Transactions.Count(t => t.Details is Dividend));
		Assert.Equal(3.049m, Assert.IsType<ShareTransfer>(result.Transactions[0].Details).Quantity);
	}

	[Fact]
	public async Task Money95UsLeavesUndeclaredAccountsUnresolved()
	{
		var result = await Read("ms-money");
		Assert.Empty(result.Diagnostics);
		Assert.Equal(347, result.Transactions.Count);
		Assert.Equal(2001.93m, CashTotal(result));
		Assert.All(result.Transactions, t => Assert.Null(t.AccountKey));
		Assert.Equal("New Bank", result.Transactions[0].Details.Transfer?.AccountName);
	}

	[Fact]
	public async Task PricesKeepValidFractionsAfterAnUnterminatedTrade()
	{
		var result = await Read("price");
		Assert.Equal([
			(ReadDiagnosticCode.MalformedRecord, ReadDiagnosticSeverity.Error, 48),
			(ReadDiagnosticCode.MissingQifPrice, ReadDiagnosticSeverity.Warning, 83),
		], result.Diagnostics.Select(d => (d.Code, d.Severity, d.Line)));
		Assert.Equal(2, result.Transactions.Count);
		Assert.Equal(8, result.Prices.Count);
		var abc = Assert.Single(result.Securities, s => s.Symbol is "ABC");
		Assert.Contains(new SecurityPrice { SecurityKey = abc.Key, Date = new(2019, 1, 3), Price = 1.9375m }, result.Prices);
	}

	[Fact]
	public async Task WebUsesThreeDigitYearsWithoutAnAccount()
	{
		var result = await Read("web");
		Assert.Empty(result.Diagnostics);
		Assert.Empty(result.Accounts);
		Assert.Equal(7, result.Transactions.Count);
		Assert.Equal(new DateOnly(1999, 3, 25), result.Transactions[0].Date);
		Assert.Equal("Share Withdrawal", result.Transactions[0].Details.Payee);
		Assert.Equal(-499.95m, CashTotal(result));
	}

	private static decimal CashTotal(FinancialDocument document) =>
		document.Transactions.Sum(t => Assert.IsType<CashMovement>(t.Details).Amount);
}
