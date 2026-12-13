using System.Text;

namespace Common.Cents.Tests;

public sealed class FinancialFileTests
{
	[Fact]
	public async Task EmptyStreamReturnsDiagnosticAndLeavesStreamOpen()
	{
		using var stream = new MemoryStream("  \r\n\t"u8.ToArray());
		var result = await FinancialFile.ReadAsync(stream, cancellationToken: TestContext.Current.CancellationToken);

		Assert.True(stream.CanRead);
		Assert.True(result.IsPartial);
		Assert.Equal(FinancialFormat.Unknown, result.Format);
		Assert.Equal(ReadDiagnosticCode.EmptyFile, Assert.Single(result.Diagnostics).Code);
		Assert.Empty(result.Transactions);
		Assert.Empty(result.Accounts);
	}

	[Fact]
	public async Task PathAndStreamReportTheSameUnsupportedInput()
	{
		var token = TestContext.Current.CancellationToken;
		var path = Path.GetTempFileName();
		try
		{
			const string Text = "\n \nUnrecognized export";
			await File.WriteAllTextAsync(path, Text, token);
			var fromFile = await FinancialFile.ReadAsync(path, cancellationToken: token);
			using var stream = new MemoryStream(Encoding.UTF8.GetBytes(Text));
			var fromStream = await FinancialFile.ReadAsync(stream, cancellationToken: token);

			Assert.Equal(fromFile.Diagnostics, fromStream.Diagnostics);
			var issue = Assert.Single(fromFile.Diagnostics);
			Assert.Equal(ReadDiagnosticCode.UnsupportedFormat, issue.Code);
			Assert.Equal(3, issue.Line);
		}
		finally
		{
			File.Delete(path);
		}
	}

	[Fact]
	public async Task CancellationPrecedesReadingOrOpening()
	{
		var token = new CancellationToken(canceled: true);
		using var stream = new MemoryStream();
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => FinancialFile.ReadAsync(stream, cancellationToken: token));
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => FinancialFile.ReadAsync("missing.qif", cancellationToken: token));
	}

	[Fact]
	public async Task InvalidOptionsAreRejected()
	{
		using var stream = new MemoryStream();
		var options = new FinancialReadOptions { DateOrder = (QifDateOrder)99 };
		await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
			() => FinancialFile.ReadAsync(stream, options, TestContext.Current.CancellationToken));
	}

	[Fact]
	public async Task UnreadableStreamIsRejectedBeforeReading()
	{
		using var stream = new MemoryStream();
		stream.Close();
		await Assert.ThrowsAsync<ArgumentException>("stream",
			() => FinancialFile.ReadAsync(stream, cancellationToken: TestContext.Current.CancellationToken));
	}

	[Fact]
	public async Task DetectionUsesCurrentPositionAndRejectsUnrelatedHeaders()
	{
		using var stream = new MemoryStream("!Type:Bank\n!Accounting report"u8.ToArray()) { Position = 11 };
		var result = await FinancialFile.ReadAsync(stream, cancellationToken: TestContext.Current.CancellationToken);
		Assert.Equal(FinancialFormat.Unknown, result.Format);
		Assert.Equal(ReadDiagnosticCode.UnsupportedFormat, Assert.Single(result.Diagnostics).Code);
		Assert.True(stream.CanRead);
	}

	[Fact]
	public void DocumentDefaultsToEmptyCollections()
	{
		var document = new FinancialDocument { Format = FinancialFormat.Qif };

		Assert.Empty(document.Accounts);
		Assert.Empty(document.Transactions);
		Assert.Empty(document.Categories);
		Assert.Empty(document.Securities);
		Assert.Empty(document.Prices);
		Assert.Empty(document.Balances);
		Assert.Empty(document.Diagnostics);
		Assert.False(document.IsPartial);
	}

	[Fact]
	public void SplitRetainsExactSourceRatioAndQuantities()
	{
		TransactionDetails details = new StockSplit
		{
			SecurityKey = "security",
			Numerator = 3,
			Denominator = 2,
			OldQuantity = 100,
			NewQuantity = 150,
		};
		var transaction = new FinancialTransaction
		{
			Date = new(2025, 2, 1),
			SourceTransactionId = "trade",
			Details = details,
		};
		var split = Assert.IsType<StockSplit>(transaction.Details);
		Assert.Equal(1.5m, split.Ratio);
		Assert.Equal(100, split.OldQuantity);
		Assert.Equal(150, split.NewQuantity);
		Assert.Null(transaction.AccountKey);
	}
}
