using System.Text;

namespace Common.Cents.Tests;

public sealed class CsvExampleTests
{
	[Fact]
	public async Task GnuCashKeepsCheckNumberAndQuotedWithdrawal()
	{
		var result = await ExampleFile.Read("gnucash/sample1.csv", FinancialFormat.Csv,
			new() { CsvOptions = new() { DateOrder = CsvDateOrder.MonthDayYear } });
		Assert.Empty(result.Diagnostics);
		var transaction = Assert.Single(result.Transactions);
		Assert.Equal(new DateOnly(2015, 5, 1), transaction.Date);
		Assert.Equal("45", transaction.Details.Number);
		Assert.Equal("Acme Inc.", transaction.Details.Payee);
		Assert.Equal(-1100m, Assert.IsType<CashMovement>(transaction.Details).Amount);
		Assert.Empty(result.Balances);
	}

	[Theory]
	[InlineData("windows-1252", "Café Rémy", 2)]
	[InlineData("windows-1252-euro", "Café €Rémy", 1)]
	public async Task ActualHonorsTheSpecifiedWindowsCodePage(string file, string payee, int count)
	{
		var result = await ExampleFile.Read($"actual/{file}.csv", FinancialFormat.Csv,
			new() { Encoding = CodePagesEncodingProvider.Instance.GetEncoding(1252) });
		Assert.Empty(result.Diagnostics);
		Assert.Equal(count, result.Transactions.Count);
		var transaction = result.Transactions[0];
		Assert.Equal(new DateOnly(2025, 12, 4), transaction.Date);
		Assert.Equal(payee, transaction.Details.Payee);
		Assert.Equal(100.25m, Assert.IsType<CashMovement>(transaction.Details).Amount);
	}

	[Fact]
	public async Task BankStatementParserKeepsSignedAmountsAndRunningBalances()
	{
		var result = await ExampleFile.Read("bankstatementparser/sample_statement.csv", FinancialFormat.Csv);
		Assert.Empty(result.Diagnostics);
		Assert.Equal([2500m, -1200m], result.Transactions.Select(t => Assert.IsType<CashMovement>(t.Details).Amount));
		Assert.Equal(["TXN-001", "TXN-002"], result.Transactions.Select(t => t.SourceTransactionId));
		Assert.Equal([5000m, 3800m], result.Balances.Select(b => b.Amount));
		Assert.Equal("DE123456789", Assert.Single(result.Accounts).Name);
	}

	[Fact]
	public async Task BankStatementParserKeepsDecimalCommaDebitsAndReferences()
	{
		var result = await ExampleFile.Read("bankstatementparser/sample_split_amounts.csv", FinancialFormat.Csv,
			new() { CsvOptions = new() { NumberFormat = CsvNumberFormat.DecimalComma } });
		Assert.Empty(result.Diagnostics);
		Assert.Equal([1250.50m, -200.25m], result.Transactions.Select(t => Assert.IsType<CashMovement>(t.Details).Amount));
		Assert.Equal(["CSV-100", "CSV-101"], result.Transactions.Select(t => t.SourceTransactionId));
		Assert.Equal("DE4455667788", Assert.Single(result.Accounts).Name);
		Assert.Equal("EUR", result.Balances[1].Currency);
		Assert.Equal(2050.25m, result.Balances[1].Amount);
		Assert.Equal("Utility bill", result.Transactions[1].Details.Memo);
	}

	[Fact]
	public async Task BankStatementParserReportsTheGarbledRowOnly()
	{
		var result = await ExampleFile.Read("bankstatementparser/csv_garbled_amount.csv", FinancialFormat.Csv);
		var issue = Assert.Single(result.Diagnostics);
		Assert.Equal((ReadDiagnosticCode.InvalidNumber, 3), (issue.Code, issue.Line));
		var valid = Assert.Single(result.Transactions);
		Assert.Equal(100m, Assert.IsType<CashMovement>(valid.Details).Amount);
	}

	[Theory]
	[InlineData("checking-account", 24, 2643381)]
	[InlineData("checking-debit-credit", 11, 1869194)]
	public async Task DubblOpeningBalanceDoesNotCreateAnExtraPayment(string file, int count, int closingCents)
	{
		var result = await ExampleFile.Read($"dubbl/{file}.csv", FinancialFormat.Csv);
		Assert.Empty(result.Diagnostics);
		Assert.Equal(count, result.Transactions.Count);
		Assert.Equal(count + 1, result.Balances.Count);
		var opening = result.Balances[0];
		Assert.Null(opening.AccountKey);
		Assert.Equal(BalanceKind.OpeningLedger, opening.Kind);
		Assert.Equal(15420.50m, opening.Amount);
		Assert.Equal("INV-2026-001", result.Transactions[0].SourceTransactionId);
		Assert.Equal(closingCents / 100m, result.Balances[^1].Amount);
		Assert.Equal(result.Balances[^1].Amount,
			opening.Amount + result.Transactions.Sum(t => Assert.IsType<CashMovement>(t.Details).Amount));
	}
}
