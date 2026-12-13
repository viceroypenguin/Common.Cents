using System.Text;

namespace Common.Cents.Tests;

public sealed class WebConnectTests
{
	[Fact]
	public async Task MissingCardAccountsRemainIsolatedAndXmlMayHaveATerminator()
	{
		const string Statement = """
			<CCSTMTRS><CURDEF>GBP</CURDEF><BANKTRANLIST>
			<STMTTRN><DTPOSTED>20250115</DTPOSTED><TRNAMT>-20</TRNAMT><FITID>x</FITID></STMTTRN>
			</BANKTRANLIST></CCSTMTRS>
			""";
		var result = await ReaderTest.Read($"<?xml version=\"1.0\"?>\n<OFX>{Statement}{Statement}</OFX>\0\n");
		Assert.Equal(2, result.Diagnostics.Count);
		Assert.Equal(2, result.Accounts.Count);
		Assert.Equal(2, result.Transactions.Count);
		Assert.All(result.Accounts, (a, i) =>
		{
			Assert.Equal(AccountKind.CreditCard, a.Kind);
			Assert.Null(a.SourceId);
			Assert.Equal(a.Key, result.Transactions[i].AccountKey);
			Assert.Equal("GBP", result.Transactions[i].Details.Currency);
		});
	}

	[Theory]
	[InlineData("web-connect.qfx", "Café du marché", "CAD")]
	[InlineData("web-connect.qbo", "Refund", "USD")]
	public async Task WebConnectUsesOfxDocument(string file, string payee, string currency)
	{
		var result = await ReaderTest.Fixture(file);

		Assert.Equal(FinancialFormat.Ofx, result.Format);
		Assert.Empty(result.Diagnostics);
		var item = Assert.Single(result.Transactions);
		Assert.Equal(payee, item.Details.Payee);
		Assert.Equal(currency, item.Details.Currency);
	}

	[Fact]
	public async Task CompactHeadersAndTrailingNullAreAccepted()
	{
		var token = TestContext.Current.CancellationToken;
		var sample = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "web-connect.qbo"), token);
		var text = sample.Replace("Refund", "Refund €", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal) + "\0";
		using var stream = new MemoryStream(CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetBytes(text));
		var result = await FinancialFile.ReadAsync(stream, cancellationToken: token);

		Assert.Empty(result.Diagnostics);
		Assert.Equal("Refund €", Assert.Single(result.Transactions).Details.Payee);
	}

	[Fact]
	public async Task BlankAccountIdsDoNotDiscardOrMergeStatements()
	{
		const string Statement = """
			<STMTRS><CURDEF>USD</CURDEF>
			<BANKACCTFROM><BANKID>111</BANKID><ACCTID/></BANKACCTFROM>
			<BANKTRANLIST><STMTTRN>
			<DTPOSTED>20241201</DTPOSTED><TRNAMT>13</TRNAMT><FITID>same</FITID>
			</STMTTRN></BANKTRANLIST></STMTRS>
			""";
		var result = await ReaderTest.Read($"OFXHEADER:100\n<OFX>{Statement}{Statement}</OFX>");
		Assert.Equal(2, result.Diagnostics.Count);
		Assert.Equal(2, result.Accounts.Count);
		Assert.All(result.Accounts, a => Assert.Null(a.SourceId));
		Assert.NotEqual(result.Transactions[0].AccountKey, result.Transactions[1].AccountKey);
	}
}
