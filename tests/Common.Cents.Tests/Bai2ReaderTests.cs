namespace Common.Cents.Tests;

public sealed class Bai2ReaderTests
{
	[Fact]
	public async Task ContinuationsMayCompleteTheFundsAndReferenceFields()
	{
		var result = await ReaderTest.Read("""
			01,BANK,CLIENT,240229,1200,1,,,2/
			02,CLIENT,BANK,1,240229,1200,jpy,2/
			03,A,,/
			16,195,125,V,240228/
			88,1200,BANKREF,CUSTREF,First/
			88,Second/
			49,125,5/
			98,125,1,7/
			99,125,1,9/
			""");
		Assert.Empty(result.Diagnostics);
		var transaction = Assert.Single(result.Transactions);
		Assert.Equal("BANKREF", transaction.SourceTransactionId);
		Assert.Equal("CUSTREF", transaction.Details.Number);
		Assert.Equal("JPY", transaction.Details.Currency);
		Assert.Equal(125m, Assert.IsType<CashMovement>(transaction.Details).Amount);
		Assert.Equal("First\nSecond", transaction.Details.Memo);
		Assert.Equal(new DateOnly(2024, 2, 28), transaction.Date);
	}

	[Fact]
	public async Task MissingTrailerAmountsAndOrphanContinuationsCannotPassAsZero()
	{
		var result = await ReaderTest.Read("""
			01,BANK,CLIENT,240229,1200,1,,,2/
			02,CLIENT,BANK,1,240229,1200,USD,2/
			03,A,,/
			49,,2/
			98,,1,4/
			99,,1,6/
			88,unexpected/
			""");

		Assert.Equal([5, 6], result.Diagnostics.Where(d => d.Code == ReadDiagnosticCode.ControlTotalMismatch).Select(d => d.Line));
		Assert.Contains(result.Diagnostics, d => d is { Line: 7, Code: ReadDiagnosticCode.MalformedRecord });
	}

	[Fact]
	public async Task InvalidFundsAndCurrencyCannotShiftOrRescaleValidPayments()
	{
		var result = await ReaderTest.Read("""
			01,BANK,CLIENT,240229,1200,1,,,2/
			02,CLIENT,BANK,1,240229,1200,USD,2/
			03,A,123,/
			16,195,50,0,WRONG,,/
			49,50,3/
			03,B,,/
			88,015,bad,,,/
			16,195,20,S,20,broken,0,INVALID,,/
			16,195,30,D,1,X,30,INVALID,,/
			16,195,40,0,GOOD,,/
			49,90,6/
			98,140,2,11/
			99,140,1,13/
			""");
		Assert.Equal([3, 7, 8, 9], result.Diagnostics.Select(d => d.Line));
		Assert.Equal("GOOD", Assert.Single(result.Transactions).SourceTransactionId);
	}

	[Fact]
	public async Task AppliesCurrencyScaleAndSignOnlyAfterCheckingSourceAmounts()
	{
		var result = await ReaderTest.Fixture("statement.bai2");

		Assert.Equal(FinancialFormat.Bai2, result.Format);
		Assert.Empty(result.Diagnostics);
		Assert.Equal(2, result.Accounts.Count);
		Assert.Equal("0001", result.Accounts[0].SourceId);
		Assert.Equal("BANK", result.Accounts[0].InstitutionId);
		Assert.Equal("USD", result.Accounts[0].Currency);
		Assert.Equal(4, result.Balances.Count);
		Assert.Equal(119.50m, result.Balances[1].Amount);
		Assert.Equal(BalanceKind.Available, result.Balances[2].Kind);
		Assert.Equal(118m, result.Balances[2].Amount);
		Assert.Equal(3, result.Transactions.Count);
		var deposit = result.Transactions[0];
		Assert.Equal(result.Accounts[0].Key, deposit.AccountKey);
		Assert.Equal(new DateOnly(2025, 1, 31), deposit.Date);
		Assert.Equal("TRN1", deposit.SourceTransactionId);
		Assert.Equal("INV1", deposit.Details.Number);
		Assert.Equal("Deposit\nInvoice 001", deposit.Details.Memo);
		Assert.Equal(25m, Assert.IsType<CashMovement>(deposit.Details).Amount);
		Assert.Equal(-5.5m, Assert.IsType<CashMovement>(result.Transactions[1].Details).Amount);
		var yen = result.Transactions[2];
		Assert.Equal(result.Accounts[1].Key, yen.AccountKey);
		Assert.Equal("JPY", yen.Details.Currency);
		Assert.Equal("TRN3", yen.SourceTransactionId);
		Assert.Equal(new DateOnly(2025, 2, 1), yen.Date);
		Assert.Equal(127m, Assert.IsType<CashMovement>(yen.Details).Amount);
	}

	[Fact]
	public async Task ReportsBadControlTotalsAndCountsWithoutDiscardingDetails()
	{
		var result = await ReaderTest.Read("""
			01,BANK,CLIENT,240229,1200,1,,,2/
			02,CLIENT,BANK,1,240229,1200,KWD,2/
			03,A,,/
			16,469,1234,D,2,0,1200,1,34,DEBIT,CLIENT,Vendor/
			49,9999,3/
			98,1234,2,5/
			99,1234,1,9/
			""");

		Assert.Equal([5, 6, 7], result.Diagnostics.Select(d => d.Line));
		Assert.All(result.Diagnostics, d => Assert.Equal(ReadDiagnosticCode.ControlTotalMismatch, d.Code));
		var payment = Assert.Single(result.Transactions);
		Assert.Equal("DEBIT", payment.SourceTransactionId);
		Assert.Equal(-1.234m, Assert.IsType<CashMovement>(payment.Details).Amount);
	}

	[Fact]
	public async Task UnsupportedAndMalformedDetailsCannotBecomeCashMovements()
	{
		var result = await ReaderTest.Read("""
			01,BANK,CLIENT,240229,1200,1,,,2/
			02,CLIENT,BANK,1,240229,1200,USD,2/
			03,A,,/
			16,999,101,0,UNKNOWN,,/
			16,195,20,V,240231,0000,BADDATE,,/
			16,495,-11,0,NEGATIVE,,/
			16,165,50,0,GOOD,,/
			49,171,6/
			98,171,1,8/
			99,171,1,10/
			""");

		Assert.Equal("GOOD", Assert.Single(result.Transactions).SourceTransactionId);
		Assert.Equal([ReadDiagnosticCode.UnsupportedTransactionType, ReadDiagnosticCode.InvalidDate,
			ReadDiagnosticCode.InvalidNumber], result.Diagnostics.Select(d => d.Code));
	}

	[Fact]
	public async Task UnclosedFileIsPartial()
	{
		var result = await ReaderTest.Read("01,BANK,CLIENT,240229,1200,1,,,2/\n02,CLIENT,BANK,1,240229,1200,USD,2/");
		Assert.Equal(ReadDiagnosticCode.MalformedRecord, Assert.Single(result.Diagnostics).Code);
	}
}
