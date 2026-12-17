namespace Common.Cents.Tests;

/// <summary>Exercises both public entry points for each upstream example.</summary>
internal static class ExampleFile
{
	public static async Task<FinancialDocument> Read(
		string name, FinancialFormat format, FinancialReadOptions? options = null)
	{
		var path = Path.Combine(AppContext.BaseDirectory, "Examples", name);
		var token = TestContext.Current.CancellationToken;
		var document = await FinancialFile.ReadAsync(path, options, token);
		Assert.Equal(format, document.Format);

		await using var stream = File.OpenRead(path);
		var fromStream = await FinancialFile.ReadAsync(stream, options, token);
		Assert.True(stream.CanRead);
		Assert.Equivalent(document, fromStream, strict: true);
		return document;
	}
}
