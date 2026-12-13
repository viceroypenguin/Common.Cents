using System.Text;

namespace Common.Cents.Tests;

public sealed class WebConnectExampleTests
{
	[Theory]
	[InlineData("cibc_checking", AccountKind.Bank, "CAD", 7, -5440, 9321)]
	[InlineData("cibc_visa", AccountKind.CreditCard, "CAD", 15, -18944, -48700)]
	[InlineData("rbc_gi", AccountKind.Bank, "CAD", 18, 47389, 101086)]
	[InlineData("wamu", AccountKind.Bank, "USD", 177, 64449, 51644)]
	public async Task GnuCashStatementsPreserveAccountTypeCashAndLedgerBalance(
		string file, AccountKind kind, string currency, int entries, int netCents, int closingCents)
	{
		var result = await ExampleFile.Read($"gnucash/{file}.qfx", FinancialFormat.Ofx);
		Assert.Empty(result.Diagnostics);
		var account = Assert.Single(result.Accounts);
		Assert.Equal(kind, account.Kind);
		Assert.Equal(currency, account.Currency);
		Assert.Equal(entries, result.Transactions.Count);
		Assert.Equal(netCents / 100m, result.Transactions.Sum(t => Assert.IsType<CashMovement>(t.Details).Amount));
		var ledger = Assert.Single(result.Balances, b => b.Kind == BalanceKind.Ledger);
		Assert.Equal(account.Key, ledger.AccountKey);
		Assert.Equal(closingCents / 100m, ledger.Amount);
	}

	[Fact]
	public async Task ActualKeepsUtf8PayeeAndMemo()
	{
		var result = await ExampleFile.Read("actual/utf-8.qfx", FinancialFormat.Ofx);
		Assert.Empty(result.Diagnostics);
		var transaction = Assert.Single(result.Transactions);
		Assert.Equal("cafeUtf8xx", transaction.SourceTransactionId);
		Assert.Equal("Café Métro €uro", transaction.Details.Payee);
		Assert.Equal("Paiement 5€ — débit", transaction.Details.Memo);
		Assert.Equal(-20m, Assert.IsType<CashMovement>(transaction.Details).Amount);
	}

	[Theory]
	[InlineData("sample-nfcu")]
	[InlineData("sample-nfcu-wrapped")]
	[InlineData("sample-non-utf8")]
	public async Task MonetrVariantsKeepBothSameDayEntries(string file)
	{
		var result = await ExampleFile.Read($"monetr/{file}.qfx", FinancialFormat.Ofx);
		Assert.Empty(result.Diagnostics);
		Assert.Equal([4.86m, 140m, 140m], result.Transactions.Select(t => Assert.IsType<CashMovement>(t.Details).Amount));
		Assert.Equal(result.Transactions[0].Date, result.Transactions[1].Date);
		Assert.Equal("202312290615000000000", result.Transactions[0].SourceTransactionId);
		Assert.Equal("202312290615000000001", result.Transactions[1].SourceTransactionId);
		Assert.Equal(6217.73m, result.Balances[0].Amount);
	}

	[Fact]
	public async Task CallerCanOverrideAnIncorrectCharsetDeclaration()
	{
		// This sample declares Windows-1252 but includes a four-byte UTF-8 character.
		var result = await ExampleFile.Read("monetr/sample-non-utf8.qfx", FinancialFormat.Ofx,
			new() { Encoding = Encoding.UTF8 });
		Assert.Empty(result.Diagnostics);
		Assert.Contains("\U000102BF", result.Transactions[1].Details.Payee, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData("beangulp/example.qbo", 3, "CAD", 23, -69181, 6)]
	[InlineData("tidyimport-samples/sample.qbo", 1, "USD", 7, -183616, 1)]
	[InlineData("ledgeline/web-connect-accounts.qbo", 3, "USD", 5, 228160, 6)]
	public async Task QuickBooksExportsScopeTransactionsAndBalancesToAccounts(
		string file, int accounts, string currency, int transactions, int netCents, int balances)
	{
		var result = await ExampleFile.Read(file, FinancialFormat.Ofx);
		Assert.Empty(result.Diagnostics);
		Assert.Equal(accounts, result.Accounts.Count);
		Assert.Equal(transactions, result.Transactions.Count);
		Assert.Equal(balances, result.Balances.Count);
		Assert.Equal(netCents / 100m, result.Transactions.Sum(t => Assert.IsType<CashMovement>(t.Details).Amount));
		var keys = result.Accounts.Select(a => a.Key).ToArray();
		Assert.All(result.Transactions, t =>
		{
			Assert.Contains(t.AccountKey, keys);
			Assert.Equal(currency, t.Details.Currency);
		});
		Assert.All(result.Balances, b => Assert.Contains(b.AccountKey, keys));
	}

	[Fact]
	public async Task StripeKeepsElevenEntriesWithAnEmptyAccountIdentifier()
	{
		var result = await ExampleFile.Read("stripe-iiftoqbo/basic.qbo", FinancialFormat.Ofx);
		var issue = Assert.Single(result.Diagnostics);
		Assert.Equal((ReadDiagnosticCode.MalformedRecord, 11), (issue.Code, issue.Line));
		var account = Assert.Single(result.Accounts);
		Assert.Null(account.SourceId);
		Assert.Equal(11, result.Transactions.Count);
		Assert.All(result.Transactions, t => Assert.Equal(account.Key, t.AccountKey));
		Assert.Equal(21.08m, result.Transactions.Sum(t => Assert.IsType<CashMovement>(t.Details).Amount));
	}
}
