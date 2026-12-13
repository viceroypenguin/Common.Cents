namespace Common.Cents.Tests;

public sealed class UnsupportedExportTests
{
	[Theory]
	[InlineData("customers_import.csv")]
	[InlineData("invoice.csv")]
	public async Task GnuCashNonStatementExportsDoNotProduceTransactions(string file)
	{
		var document = await ExampleFile.Read($"gnucash/{file}", FinancialFormat.Unknown);
		Assert.True(document.IsPartial);
		Assert.Empty(document.Accounts);
		Assert.Empty(document.Transactions);
		Assert.Empty(document.Balances);
		var issue = Assert.Single(document.Diagnostics);
		Assert.Equal(ReadDiagnosticCode.UnsupportedFormat, issue.Code);
		Assert.Equal(1, issue.Line);
	}
}
