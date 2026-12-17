using System.Text;

namespace Common.Cents.Tests;

public sealed class QifLegacyAccountTypeTests
{
	[Theory]
	[InlineData("\n", false, false)]
	[InlineData("\r\n", true, false)]
	[InlineData("\r", false, true)]
	public async Task LegacyTypesKeepLiabilityAccountAndTransactions(
		string newline, bool utf8Bom, bool latin1)
	{
		var prefix = "!Account\nNExample debt\nT".ReplaceLineEndings(newline);
		var section = "\n^\n\t!tYpE: ".ReplaceLineEndings(newline);
		var transaction = " \nD2025-01-02\nT-12.50\n^".ReplaceLineEndings(newline);
		byte[] bytes =
		[
			.. utf8Bom ? Encoding.UTF8.GetPreamble() : [],
			.. Encoding.ASCII.GetBytes(prefix), 0x01,
			.. Encoding.ASCII.GetBytes(section), 0xFB, 0xFF, 0xFF, 0xFF,
			.. Encoding.ASCII.GetBytes(transaction),
		];
		using var stream = new ChunkedStream(bytes);
		var options = latin1 ? new FinancialReadOptions { Encoding = Encoding.Latin1 } : null;

		var document = await FinancialFile.ReadAsync(stream, options, TestContext.Current.CancellationToken);

		var account = Assert.Single(document.Accounts);
		Assert.Equal(AccountKind.OtherLiability, account.Kind);
		var payment = Assert.Single(document.Transactions);
		Assert.Equal(account.Key, payment.AccountKey);
		Assert.Equal(-12.50m, Assert.IsType<CashMovement>(payment.Details).Amount);
		Assert.Equal([3, 5], document.Diagnostics.Select(d => d.Line));
		Assert.All(document.Diagnostics, d =>
		{
			Assert.Equal(ReadDiagnosticCode.NonstandardQifAccountType, d.Code);
			Assert.Equal(ReadDiagnosticSeverity.Warning, d.Severity);
		});
		Assert.False(document.IsPartial);
		Assert.True(stream.CanRead);
	}

	[Fact]
	public async Task LegacyTypeMayBeTheFirstHeaderWithoutAnAccountDeclaration()
	{
		byte[] bytes = [.. "!Type:"u8, 0xFB, 0xFF, 0xFF, 0xFF, .. "\nD2025-01-02\nT-10\n^"u8];
		using var stream = new MemoryStream(bytes);

		var document = await FinancialFile.ReadAsync(stream, cancellationToken: TestContext.Current.CancellationToken);

		Assert.Equal(FinancialFormat.Qif, document.Format);
		Assert.Empty(document.Accounts);
		Assert.Null(Assert.Single(document.Transactions).AccountKey);
		var diagnostic = Assert.Single(document.Diagnostics);
		Assert.Equal(ReadDiagnosticCode.NonstandardQifAccountType, diagnostic.Code);
		Assert.Equal((1, ReadDiagnosticSeverity.Warning), (diagnostic.Line, diagnostic.Severity));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task UnrelatedInvalidHeadersDoNotBecomeLiabilityStatements(bool extraByte)
	{
		byte[] type = extraByte ? [0xFB, 0xFF, 0xFF, 0xFF, 0xFF] : [0xFC, 0xFF, 0xFF, 0xFF];
		byte[] bytes = [.. "!Type:"u8, .. type, .. "\nD2025-01-02\nT-10\n^"u8];
		using var stream = new MemoryStream(bytes);

		var document = await FinancialFile.ReadAsync(stream, cancellationToken: TestContext.Current.CancellationToken);

		Assert.Empty(document.Transactions);
		var diagnostic = Assert.Single(document.Diagnostics);
		Assert.Equal(ReadDiagnosticCode.UnsupportedSection, diagnostic.Code);
		Assert.Equal(ReadDiagnosticSeverity.Error, diagnostic.Severity);
		Assert.True(document.IsPartial);
	}

	private sealed class ChunkedStream(byte[] bytes) : MemoryStream(bytes)
	{
		public override bool CanSeek => false;

		public override long Seek(long offset, SeekOrigin loc) => throw new NotSupportedException();

		public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
			base.ReadAsync(buffer[..Math.Min(buffer.Length, 1)], cancellationToken);
	}
}
