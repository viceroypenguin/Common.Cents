namespace Common.Cents.Tests;

public sealed class CamtReaderTests
{
	[Fact]
	public async Task BothSidesKeepTheirIbanLinksAndSkipPlaceholderIds()
	{
		var result = await ReaderTest.Read("""
			<Document><BkToCstmrStmt>
			<Stmt><Acct><Id><IBAN>A</IBAN></Id></Acct>
			<Ntry><NtryRef>first</NtryRef><Amt>30</Amt><CdtDbtInd>DBIT</CdtDbtInd><BookgDt><Dt>2025-01-14</Dt></BookgDt>
			<AcctSvcrRef>NOTPROVIDED</AcctSvcrRef><NtryDtls><TxDtls><Refs><EndToEndId>pair</EndToEndId></Refs>
			<RltdPties><CdtrAcct><Id><IBAN>B</IBAN></Id></CdtrAcct></RltdPties></TxDtls></NtryDtls></Ntry></Stmt>
			<Stmt><Acct><Id><IBAN>B</IBAN></Id></Acct>
			<Ntry><Amt>30</Amt><CdtDbtInd>CRDT</CdtDbtInd><BookgDt><Dt>2025-01-14</Dt></BookgDt>
			<NtryDtls><TxDtls><Refs><EndToEndId>pair</EndToEndId><TxId>NOTPROVIDED</TxId></Refs>
			<RltdPties><DbtrAcct><Id><IBAN>A</IBAN></Id></DbtrAcct></RltdPties></TxDtls></NtryDtls></Ntry></Stmt>
			</BkToCstmrStmt></Document>
			""");
		Assert.Empty(result.Diagnostics);
		Assert.Equal(2, result.Transactions.Count);
		Assert.Equal("first", result.Transactions[0].SourceTransactionId);
		Assert.Null(result.Transactions[1].SourceTransactionId);
		Assert.All(result.Transactions, (t, i) =>
		{
			Assert.Equal(result.Accounts[i].Key, t.AccountKey);
			Assert.Equal(result.Accounts[1 - i].Key, t.Details.Transfer?.AccountKey);
			Assert.Equal("pair", t.Details.Transfer?.LinkId);
		});
	}

	[Fact]
	public async Task InvalidTimesAndInformationalEntriesAreNotPosted()
	{
		var result = await ReaderTest.Read("""
			<BkToCstmrStmt><Stmt><Acct><Id><IBAN>A</IBAN></Id></Acct>
			<Ntry><Amt>90</Amt><CdtDbtInd>DBIT</CdtDbtInd><Sts><Cd>INFO</Cd></Sts><BookgDt><Dt>2025-01-01</Dt></BookgDt></Ntry>
			<Ntry><Amt>10</Amt><CdtDbtInd>CRDT</CdtDbtInd><BookgDt><DtTm>2025-01-01T25:00:00</DtTm></BookgDt></Ntry>
			<Ntry><Amt>10</Amt><CdtDbtInd>CRDT</CdtDbtInd><Sts>FUTR</Sts><ValDt><DtTm>2025-01-01T00:00:00+05:00</DtTm></ValDt></Ntry>
			</Stmt></BkToCstmrStmt>
			""");
		Assert.Equal([(ReadDiagnosticCode.UnsupportedTransactionType, 2), (ReadDiagnosticCode.InvalidDate, 3)],
			result.Diagnostics.Select(d => (d.Code, d.Line)));
		var transaction = Assert.Single(result.Transactions);
		Assert.Equal(new DateOnly(2025, 1, 1), transaction.Date);
		Assert.Equal(ClearingStatus.Pending, transaction.Details.ClearingStatus);
	}

	[Fact]
	public async Task BookedEntriesPreserveReferencesAndDoNotDoubleCountBatches()
	{
		var result = await ReaderTest.Fixture("statement.camt053.xml");
		Assert.Equal(FinancialFormat.Camt, result.Format);
		Assert.Empty(result.Diagnostics);
		var account = Assert.Single(result.Accounts);
		Assert.Equal("EX0001", account.SourceId);
		Assert.Equal("Operating", account.Name);
		var expected = new BalanceSnapshot
		{
			AccountKey = account.Key,
			Date = new(2025, 1, 1),
			Amount = 123m,
			Currency = "EUR",
			Kind = BalanceKind.OpeningLedger,
		};
		Assert.Equal(expected, Assert.Single(result.Balances));
		Assert.Equal(2, result.Transactions.Count);
		var payment = result.Transactions[0];
		Assert.Equal("1234", payment.SourceTransactionId);
		Assert.Equal(new DateOnly(2025, 1, 2), payment.Date);
		var cash = Assert.IsType<CashMovement>(payment.Details);
		Assert.Equal(-25.5m, cash.Amount);
		Assert.Equal("Supplier", cash.Payee);
		Assert.Equal("Invoice 12", cash.Memo);
		Assert.Equal("abc", cash.Transfer?.LinkId);
		Assert.Equal("EX0002", cash.Transfer?.AccountName);
		var batch = Assert.IsType<CashMovement>(result.Transactions[1].Details);
		Assert.Equal(30m, batch.Amount);
		Assert.Equal([10m, 20m], batch.Splits.Select(s => s.Amount));
		Assert.Equal("First", batch.Splits[0].Memo);
	}

	[Theory]
	[InlineData("BkToCstmrAcctRpt", "Rpt", "052")]
	[InlineData("BkToCstmrDbtCdtNtfctn", "Ntfctn", "054")]
	public async Task ReadsReportsAndNotifications(string message, string section, string version)
	{
		var result = await ReaderTest.Read($"""
			<Document xmlns="urn:iso:std:iso:20022:tech:xsd:camt.{version}.001.04">
			<{message}><{section}>
			<Acct><Id><Othr><Id>local</Id></Othr></Id></Acct>
			<Ntry><Amt Ccy="USD">50</Amt><CdtDbtInd>CRDT</CdtDbtInd><RvslInd>true</RvslInd>
			<Sts>PDNG</Sts><ValDt><Dt>2026-01-31</Dt></ValDt></Ntry>
			</{section}></{message}></Document>
			""");

		Assert.Empty(result.Diagnostics);
		Assert.Equal("local", Assert.Single(result.Accounts).SourceId);
		var cash = Assert.IsType<CashMovement>(Assert.Single(result.Transactions).Details);
		Assert.True(cash.IsReversal);
		Assert.Equal(ClearingStatus.Pending, cash.ClearingStatus);
		Assert.Equal(50m, cash.Amount);
	}

	[Fact]
	public async Task RetainsBookedTotalWhenBreakdownCannotBeReconciled()
	{
		var result = await ReaderTest.Read("""
			<Document><BkToCstmrStmt><Stmt><Acct><Id><IBAN>A</IBAN></Id></Acct>
			<Ntry><Amt>10</Amt><CdtDbtInd>DBIT</CdtDbtInd><BookgDt><Dt>2024-01-01</Dt></BookgDt>
			<NtryDtls><TxDtls><Amt>5</Amt></TxDtls><TxDtls><Amt>7</Amt></TxDtls></NtryDtls></Ntry>
			</Stmt></BkToCstmrStmt></Document>
			""");
		Assert.Equal(3, Assert.Single(result.Diagnostics).Line);
		var cash = Assert.IsType<CashMovement>(Assert.Single(result.Transactions).Details);
		Assert.Equal(-10m, cash.Amount);
		Assert.Empty(cash.Splits);
	}
}
