using System.Text;

namespace Common.Cents.Tests;

internal static class ReaderTest
{
	public static Task<FinancialDocument> Fixture(string name, FinancialReadOptions? options = null) =>
		FinancialFile.ReadAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", name), options, TestContext.Current.CancellationToken);

	public static async Task<FinancialDocument> Read(string text, FinancialReadOptions? options = null)
	{
		using var stream = new MemoryStream((options?.Encoding ?? Encoding.UTF8).GetBytes(text));
		return await FinancialFile.ReadAsync(stream, options, TestContext.Current.CancellationToken);
	}
}
