namespace Common.Cents.Tests;

public sealed class BankingToolsOfxTests
{
	private static Task<FinancialDocument> Read(string file) =>
		ExampleFile.Read($"BankingTools/Sample{file}.ofx", FinancialFormat.Ofx);

	[Theory]
	[InlineData("-Banco do Brasil", AccountKind.Bank, "BRL", 3, 332255, "2014030503444800")]
	[InlineData("-itau", AccountKind.Bank, "BRL", 3, -64444, "20131209001")]
	[InlineData("-santander", AccountKind.Bank, "BRL", 3, -56666, "00510367")]
	[InlineData("BankStatement-1", AccountKind.Bank, "USD", 3, 25999624, "215308-000344")]
	[InlineData("BankStatement-2", AccountKind.Bank, "USD", 2, -50000, "00002")]
	[InlineData("BankStatement_cibc", AccountKind.Bank, "CAD", 6, -380759, "23352352113424231137000001")]
	[InlineData("CreditCardStatement", AccountKind.CreditCard, "USD", 1, -3762, "M20150603020910ir2sab-000325")]
	[InlineData("CreditCardStatement_cibc", AccountKind.CreditCard, "CAD", 4, -30232, "202334900570278")]
	public async Task CashStatementsKeepSignedAmountsAndIds(
		string file, AccountKind kind, string currency, int count, int netCents, string firstId)
	{
		var result = await Read(file);
		Assert.Empty(result.Diagnostics);
		var account = Assert.Single(result.Accounts);
		Assert.Equal(kind, account.Kind);
		Assert.Equal(count, result.Transactions.Count);
		Assert.Equal(firstId, result.Transactions[0].SourceTransactionId);
		Assert.All(result.Transactions, t =>
		{
			Assert.Equal(account.Key, t.AccountKey);
			Assert.Equal(currency, t.Details.Currency);
		});
		Assert.Equal(netCents / 100m, result.Transactions.Sum(t => Assert.IsType<CashMovement>(t.Details).Amount));
	}

	[Fact]
	public async Task MissingBalanceDoesNotDiscardCashTransactions()
	{
		var result = await Read("-empty-balance");
		var issue = Assert.Single(result.Diagnostics);
		Assert.Equal((ReadDiagnosticCode.MalformedRecord, 72), (issue.Code, issue.Line));
		Assert.Empty(result.Balances);
		Assert.Equal(3, result.Transactions.Count);
		Assert.Equal(-566.66m, result.Transactions.Sum(t => Assert.IsType<CashMovement>(t.Details).Amount));
	}

	[Fact]
	public async Task TangerineStatementHasBalancesWithoutTransactions()
	{
		var result = await Read("BankStatement_tangerine");
		Assert.Empty(result.Diagnostics);
		Assert.Empty(result.Transactions);
		Assert.Equal([BalanceKind.Ledger, BalanceKind.Available], result.Balances.Select(b => b.Kind));
		Assert.Equal([104651.63m, 2222222.63m], result.Balances.Select(b => b.Amount));
		Assert.All(result.Balances, b => Assert.Equal("CAD", b.Currency));
	}

	[Fact]
	public async Task MultiStatementKeepsCardAndBankActivitySeparate()
	{
		var result = await Read("MultiStatement");
		Assert.Empty(result.Diagnostics);
		var bank = Assert.Single(result.Accounts, a => a.Kind == AccountKind.Bank);
		var card = Assert.Single(result.Accounts, a => a.Kind == AccountKind.CreditCard);
		Assert.Equal([bank.Key, bank.Key, card.Key], result.Transactions.Select(t => t.AccountKey));
		Assert.Equal([-200m, -300m, -37.62m], result.Transactions.Select(t => Assert.IsType<CashMovement>(t.Details).Amount));
	}

	[Fact]
	public async Task SignOnAloneIsNotAStatement()
	{
		var result = await Read("SignOnResponse");
		Assert.Empty(result.Accounts);
		Assert.Empty(result.Transactions);
		var issue = Assert.Single(result.Diagnostics);
		Assert.Equal((ReadDiagnosticCode.MalformedRecord, 12), (issue.Code, issue.Line));
	}

	[Fact]
	public async Task CorrectionInstructionsDoNotBecomeNewCashMovements()
	{
		var result = await Read("InvestmentStatement_BankTransactions");
		Assert.Equal([40, 69], result.Diagnostics.Select(d => d.Line));
		Assert.All(result.Diagnostics, d => Assert.Equal(ReadDiagnosticCode.UnsupportedTransactionType, d.Code));
		Assert.Empty(result.Transactions);
		Assert.Equal(500m, Assert.Single(result.Balances).Amount);
	}

	[Theory]
	[InlineData("Full", 7, 5, 94, 116, 125, 130, 136)]
	[InlineData("Minimal", 6, 0, 76, 91, 97, 102, 108)]
	public async Task InvestmentEventsKeepExplicitSplitTermsAndSkipUnsupportedActions(
		string version, int securities, int prices, params int[] unsupportedLines)
	{
		var result = await Read($"InvestmentStatement_{version}Transactions");
		Assert.Equal(unsupportedLines, result.Diagnostics.Select(d => d.Line));
		Assert.All(result.Diagnostics, d => Assert.Equal(ReadDiagnosticCode.UnsupportedInvestmentAction, d.Code));
		Assert.Equal(15, result.Transactions.Count);
		Assert.Equal(securities, result.Securities.Count);
		Assert.Equal(prices, result.Prices.Count);
		var buy = Assert.IsType<InvestmentTrade>(result.Transactions[0].Details);
		Assert.Equal((10m, -1000m), (buy.Quantity, buy.Amount));
		var entry = Assert.Single(result.Transactions, t => t.SourceTransactionId is "SPLIT001");
		var split = Assert.IsType<StockSplit>(entry.Details);
		Assert.Equal((2m, 1m), (split.Numerator, split.Denominator));
		Assert.Equal(50m, split.OldQuantity);
		Assert.Equal(100m, split.NewQuantity);
		Assert.Equal(version is "Full" ? 0.5m : null, split.CashInLieu);
		Assert.Equal(100m, Assert.IsType<ShareTransfer>(result.Transactions[^1].Details).Quantity);
	}

	[Theory]
	[InlineData("Full", 5)]
	[InlineData("Minimal", 0)]
	public async Task SecurityListsCanArriveWithoutAnAccount(string version, int prices)
	{
		var result = await Read($"InvestmentStatement_{version}Securities");
		Assert.Empty(result.Diagnostics);
		Assert.Empty(result.Accounts);
		Assert.Equal(5, result.Securities.Count);
		Assert.Equal(prices, result.Prices.Count);
		var bond = Assert.Single(result.Securities, s => s.Identifier is "DBT111111");
		Assert.Equal("Corporate Bond 2030", bond.Name);
		if (prices != 0)
			Assert.Contains(result.Prices, p => p.SecurityKey.Equals(bond.Key, StringComparison.Ordinal) && p.Price == 102.50m);
	}

	[Fact]
	public async Task InvestmentCashUsesTheStatementDate()
	{
		var result = await Read("InvestmentStatement_FullBalances");
		Assert.Empty(result.Diagnostics);
		var balance = Assert.Single(result.Balances);
		Assert.Equal(BalanceKind.AvailableCash, balance.Kind);
		Assert.Equal(1000m, balance.Amount);
		Assert.Equal(new DateOnly(2025, 11, 14), balance.Date);
	}

	[Fact]
	public async Task MinimalInvestmentStatementKeepsTheAccount()
	{
		var result = await Read("InvestmentStatement_MinimalStatement");
		Assert.Empty(result.Diagnostics);
		var account = Assert.Single(result.Accounts);
		Assert.Equal(AccountKind.Investment, account.Kind);
		Assert.Equal("EDGECASE01", account.SourceId);
		Assert.Equal("testbroker.com", account.InstitutionId);
		Assert.Empty(result.Transactions);
	}

	[Fact]
	public async Task ReferenceExampleSeparatesTradesFromIncome()
	{
		var result = await Read("InvestmentStatement_ReferenceExample");
		Assert.Empty(result.Diagnostics);
		Assert.Equal(3, result.Transactions.Count);
		var buy = Assert.IsType<InvestmentTrade>(result.Transactions[0].Details);
		Assert.Equal((3m, -416.08m), (buy.Quantity, buy.Amount));
		Assert.Equal(1127.87m, Assert.IsType<InvestmentTrade>(result.Transactions[1].Details).Amount);
		Assert.Equal(0.79m, Assert.IsType<Dividend>(result.Transactions[2].Details).Amount);
	}

	[Fact]
	public async Task ThreeBrokerageStatementsKeepTheirOwnIncomeAndBalances()
	{
		var result = await Read("InvestmentStatement_ThreeStatements");
		Assert.Empty(result.Diagnostics);
		Assert.Equal(3, result.Accounts.Count);
		Assert.Equal(result.Accounts.Select(a => a.Key), result.Transactions.Select(t => t.AccountKey));
		Assert.Equal(result.Accounts.Select(a => a.Key), result.Balances.Select(b => b.AccountKey));
		Assert.Equal([1000m, 250m, 500m], result.Balances.Select(b => b.Amount));
		var income = result.Transactions.Select(t => Assert.IsType<Dividend>(t.Details)).ToArray();
		Assert.Equal([10m, 5m, 15m], income.Select(d => d.Amount));
		Assert.Equal([IncomeKind.Dividend, IncomeKind.Interest, IncomeKind.Interest], income.Select(d => d.Kind));
	}
}
