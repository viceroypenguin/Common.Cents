using System.Text;

namespace Common.Cents.Tests;

public sealed class OfxReaderTests
{
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task IncompleteTransferReferenceRequiresOneMatchingAccount(bool ambiguous)
	{
		const string Savings = "<STMTRS><BANKACCTFROM><BANKID>X</BANKID><ACCTID>B</ACCTID><ACCTTYPE>SAVINGS</ACCTTYPE></BANKACCTFROM></STMTRS>";
		var result = await ReaderTest.Read($"""
			<OFX><STMTRS><BANKACCTFROM><BANKID>X</BANKID><ACCTID>A</ACCTID></BANKACCTFROM>
			<BANKTRANLIST><STMTTRN><DTPOSTED>20250101</DTPOSTED><TRNAMT>-1</TRNAMT><FITID>i</FITID>
			<BANKACCTTO><BANKID>X</BANKID><ACCTID>B</ACCTID></BANKACCTTO></STMTTRN></BANKTRANLIST></STMTRS>
			<STMTRS><BANKACCTFROM><BANKID>X</BANKID><ACCTID>B</ACCTID><ACCTTYPE>CHECKING</ACCTTYPE></BANKACCTFROM></STMTRS>
			{(ambiguous ? Savings : "")}</OFX>
			""");
		Assert.Empty(result.Diagnostics);
		var transfer = Assert.Single(result.Transactions).Details.Transfer;
		Assert.Equal("B", transfer?.AccountName);
		Assert.Equal(ambiguous ? null : result.Accounts[1].Key, transfer?.AccountKey);
	}

	[Fact]
	public async Task FailedResponseAndCorrectionAreNotOrdinaryDeposits()
	{
		var result = await ReaderTest.Read("""
			<OFX><BANKMSGSRSV1>
			<STMTTRNRS><STATUS><CODE>2000</CODE><SEVERITY>ERROR</SEVERITY></STATUS>
			<STMTRS><BANKACCTFROM><ACCTID>failed</ACCTID></BANKACCTFROM>
			<BANKTRANLIST><STMTTRN><DTPOSTED>20250101</DTPOSTED><TRNAMT>20</TRNAMT><FITID>A</FITID></STMTTRN></BANKTRANLIST>
			</STMTRS></STMTTRNRS>
			<STMTTRNRS><STMTRS><BANKACCTFROM><ACCTID>ok</ACCTID></BANKACCTFROM>
			<BANKTRANLIST>
			<STMTTRN><DTPOSTED>20250101</DTPOSTED><TRNAMT>20</TRNAMT><FITID>B</FITID><CORRECTFITID>A</CORRECTFITID><CORRECTACTION>DELETE</CORRECTACTION></STMTTRN>
			<STMTTRN><DTPOSTED>20250101</DTPOSTED><TRNAMT>20</TRNAMT><FITID>C</FITID><RELFITID>other</RELFITID></STMTTRN>
			</BANKTRANLIST></STMTRS></STMTTRNRS>
			</BANKMSGSRSV1></OFX>
			""");
		Assert.Equal("ok", Assert.Single(result.Accounts).SourceId);
		var transaction = Assert.Single(result.Transactions);
		Assert.Equal("C", transaction.SourceTransactionId);
		Assert.Equal("other", transaction.Details.Transfer?.LinkId);
		Assert.Equal([(ReadDiagnosticCode.StatementError, 2), (ReadDiagnosticCode.UnsupportedTransactionType, 8)],
			result.Diagnostics.Select(d => (d.Code, d.Line)));
	}

	[Fact]
	public async Task DeclaredXmlEncodingIsUsedOnAForwardOnlyStream()
	{
		const string Text = """
			<?xml version="1.0" encoding='iso-8859-1'?>
			<OFX><STMTRS><BANKACCTFROM><ACCTID>1</ACCTID></BANKACCTFROM>
			<BANKTRANLIST><STMTTRN><DTPOSTED>20240131</DTPOSTED><TRNAMT>3</TRNAMT><NAME>Café</NAME><FITID>t</FITID></STMTTRN></BANKTRANLIST>
			</STMTRS></OFX>
			""";
		using var stream = new NonSeekableStream(Encoding.Latin1.GetBytes(Text));
		var result = await FinancialFile.ReadAsync(stream, cancellationToken: TestContext.Current.CancellationToken);
		Assert.Equal("Café", Assert.Single(result.Transactions).Details.Payee);
		Assert.Empty(result.Diagnostics);
	}

	[Fact]
	public async Task InvalidTimeSuffixAndMissingIdReportOriginalLinesOnCrInput()
	{
		var result = await ReaderTest.Read("OFXHEADER:100\rVERSION:102\r\r<OFX><STMTRS><BANKACCTFROM><ACCTID>A</BANKACCTFROM>\r"
			+ "<BANKTRANLIST>\r<STMTTRN><DTPOSTED>20250101256000<TRNAMT>5</STMTTRN>\r"
			+ "<STMTTRN><DTPOSTED>20250101123000.123[-5:EST]<TRNAMT>7</STMTTRN></BANKTRANLIST></STMTRS></OFX>");
		Assert.Equal([(ReadDiagnosticCode.InvalidDate, 6), (ReadDiagnosticCode.MalformedRecord, 7)],
			result.Diagnostics.Select(d => (d.Code, d.Line)));
		Assert.Null(Assert.Single(result.Transactions).SourceTransactionId);
	}

	[Fact]
	public async Task SgmlKeepsAccountScopedIdsAndBothTransferSides()
	{
		var result = await ReaderTest.Fixture("bank.ofx");

		Assert.Equal(FinancialFormat.Ofx, result.Format);
		Assert.Empty(result.Diagnostics);
		Assert.Equal(2, result.Accounts.Count);
		var bank = result.Accounts[0];
		var card = result.Accounts[1];
		Assert.Equal("0004", bank.InstitutionId);
		Assert.Equal("0011", bank.SourceId);
		Assert.Equal(AccountKind.CreditCard, card.Kind);
		Assert.NotEqual(bank.Key, card.Key);
		Assert.Equal(2, result.Transactions.Count);
		Assert.All(result.Transactions, (t, i) =>
		{
			Assert.Equal(result.Accounts[i].Key, t.AccountKey);
			Assert.Equal(result.Accounts[1 - i].Key, t.Details.Transfer?.AccountKey);
			Assert.Equal("transfer42", t.Details.Transfer?.LinkId);
			Assert.Equal("reused", t.SourceTransactionId);
			Assert.Equal(new DateOnly(2024, 12, 31), t.Date);
			Assert.Equal("USD", t.Details.Currency);
		});
		var debit = Assert.IsType<CashMovement>(result.Transactions[0].Details);
		Assert.Equal(-12.34m, debit.Amount);
		Assert.Equal("Store & Co", debit.Payee);
		Assert.Equal("Food & drink", debit.Memo);
		Assert.Equal(12.34m, Assert.IsType<CashMovement>(result.Transactions[1].Details).Amount);
		Assert.Equal(new BalanceSnapshot
		{
			AccountKey = bank.Key,
			Date = new(2024, 12, 31),
			Amount = 130m,
			Currency = "USD",
			Kind = BalanceKind.Ledger,
		}, result.Balances[0]);
		Assert.Equal(BalanceKind.Available, result.Balances[1].Kind);
		Assert.Equal(120.41m, result.Balances[1].Amount);
	}

	[Fact]
	public async Task XmlPreservesSplitTermsAndResolvesLaterSecurityList()
	{
		var result = await ReaderTest.Fixture("investments.ofx");
		Assert.Empty(result.Diagnostics);
		var account = Assert.Single(result.Accounts);
		Assert.Equal(AccountKind.Investment, account.Kind);
		var security = Assert.Single(result.Securities);
		Assert.Equal("123", security.Identifier);
		Assert.Equal("Example Stock", security.Name);
		Assert.Equal("EX", security.Symbol);
		var expected = new SecurityPrice
		{
			SecurityKey = security.Key,
			Date = new(2025, 3, 15),
			Price = 3.31m,
			Currency = "EUR",
		};
		Assert.Equal(expected, Assert.Single(result.Prices));
		Assert.Equal(5, result.Transactions.Count);
		Assert.All(result.Transactions, t => Assert.Equal(account.Key, t.AccountKey));
		var trade = Assert.IsType<InvestmentTrade>(result.Transactions[0].Details);
		Assert.Equal(20m, trade.Quantity);
		Assert.Equal(-87m, trade.Amount);
		Assert.Equal(2m, trade.Commission);
		Assert.Equal("First & only", trade.Memo);
		Assert.Equal("split", result.Transactions[1].SourceTransactionId);
		var split = Assert.IsType<StockSplit>(result.Transactions[1].Details);
		Assert.Equal(security.Key, split.SecurityKey);
		Assert.Equal(3m, split.Numerator);
		Assert.Equal(2m, split.Denominator);
		Assert.Equal(1.5m, split.Ratio);
		Assert.Equal(20m, split.OldQuantity);
		Assert.Equal(30m, split.NewQuantity);
		Assert.Equal(0.01m, split.CashInLieu);
		Assert.Equal(2.5m, Assert.IsType<Dividend>(result.Transactions[2].Details).Amount);
		Assert.Equal(-5m, Assert.IsType<ShareTransfer>(result.Transactions[3].Details).Quantity);
		Assert.Equal(150m, Assert.IsType<CashMovement>(result.Transactions[4].Details).Amount);
		Assert.Equal(65.51m, Assert.Single(result.Balances).Amount);
	}

	[Fact]
	public async Task SgmlDiagnosticsUseOriginalLineNumbersAndPreserveGoodRecords()
	{
		var result = await ReaderTest.Read("""

			OFXHEADER:100
			VERSION:102

			<OFX><STMTRS><BANKACCTFROM><ACCTID>A</BANKACCTFROM>
			<BANKTRANLIST>
			<STMTTRN><DTPOSTED>20240231<TRNAMT>10</STMTTRN>
			<STMTTRN><DTPOSTED>20240229
			<TRNAMT>bad</STMTTRN>
			<STMTTRN><DTPOSTED>20240229<TRNAMT>-2,50<FITID>A1</STMTTRN>
			</BANKTRANLIST>
			<LEDGERBAL><BALAMT><DTASOF>20240229</LEDGERBAL>
			</STMTRS></OFX>
			""");

		Assert.True(result.IsPartial);
		Assert.Equal(-2.50m, Assert.IsType<CashMovement>(Assert.Single(result.Transactions).Details).Amount);
		Assert.Empty(result.Balances);
		Assert.Equal([(ReadDiagnosticCode.InvalidDate, 7), (ReadDiagnosticCode.InvalidNumber, 9),
			(ReadDiagnosticCode.MalformedRecord, 12)], result.Diagnostics.Select(d => (d.Code, d.Line)));
	}

	[Fact]
	public async Task InvalidSplitsAndUnsupportedActionsProduceDiagnostics()
	{
		var result = await ReaderTest.Read("""
			<OFX><INVSTMTRS><INVACCTFROM><ACCTID>X</ACCTID></INVACCTFROM>
			<INVTRANLIST>
			<CLOSUREOPT/>
			<SPLIT><INVTRAN><DTTRADE>20250404</DTTRADE></INVTRAN>
			<SECID><UNIQUEID>S</UNIQUEID></SECID>
			<NUMERATOR>1</NUMERATOR><DENOMINATOR>0</DENOMINATOR>
			</SPLIT></INVTRANLIST></INVSTMTRS></OFX>
			""");

		Assert.Empty(result.Transactions);
		Assert.Equal(ReadDiagnosticCode.UnsupportedInvestmentAction, result.Diagnostics[0].Code);
		Assert.Equal(3, result.Diagnostics[0].Line);
		Assert.Equal(ReadDiagnosticCode.MalformedRecord, result.Diagnostics[1].Code);
	}

	[Theory]
	[InlineData("<OFX><STMTRS></OFX>")]
	[InlineData("<OFX><SIGNONMSGSRSV1/></OFX>")]
	[InlineData("OFXHEADER:100\nVERSION:102")]
	[InlineData("<?xml version=\"1.0\"?><!DOCTYPE OFX [<!ENTITY payee 'unsafe'>]><OFX>&payee;</OFX>")]
	public async Task InvalidOrEmptyStatementsAreReported(string text)
	{
		var result = await ReaderTest.Read(text);
		Assert.Equal(ReadDiagnosticCode.MalformedRecord, Assert.Single(result.Diagnostics).Code);
		Assert.Empty(result.Transactions);
	}

	[Fact]
	public async Task NonSeekableStreamHonorsDeclaredEncodingAndStaysOpen()
	{
		var text = "OFXHEADER:100\nENCODING:USASCII\nCHARSET:1252\n\n<OFX><STMTRS><BANKACCTFROM><ACCTID>X</BANKACCTFROM>"
			+ new string(' ', 1100)
			+ "<BANKTRANLIST><STMTTRN><DTPOSTED>20240229<TRNAMT>20<FITID>1<NAME>Café €</STMTTRN></BANKTRANLIST></STMTRS></OFX>";
		using var stream = new NonSeekableStream(CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetBytes(text));
		var result = await FinancialFile.ReadAsync(stream, cancellationToken: TestContext.Current.CancellationToken);

		Assert.True(stream.CanRead);
		Assert.Equal("Café €", Assert.Single(result.Transactions).Details.Payee);
	}

	private sealed class NonSeekableStream(byte[] bytes) : MemoryStream(bytes)
	{
		public override bool CanSeek => false;
		public override long Seek(long offset, SeekOrigin loc) => throw new NotSupportedException();
	}
}
