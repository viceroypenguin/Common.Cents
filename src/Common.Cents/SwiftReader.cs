using System.Text;
using System.Text.RegularExpressions;

namespace Common.Cents;

internal static partial class SwiftReader
{
	public static bool IsHeader(string line) =>
		line.StartsWith(":20:", StringComparison.Ordinal) || line.StartsWith(":25:", StringComparison.Ordinal)
		|| line.StartsWith("{1:", StringComparison.Ordinal) || line.StartsWith("{4:", StringComparison.Ordinal);

	public static FinancialDocument Read(string text, int firstLine, CancellationToken cancellationToken)
	{
		var interim = text.Contains("{2:I942", StringComparison.Ordinal) || text.Contains("{2:O942", StringComparison.Ordinal)
			|| text.Contains(":34F:", StringComparison.Ordinal) || text.Contains(":90C:", StringComparison.Ordinal)
			|| text.Contains(":90D:", StringComparison.Ordinal);
		var document = new DocumentBuilder(interim ? FinancialFormat.Mt942 : FinancialFormat.Mt940);
		string? key = null;
		string? currency = null;
		FinancialTransaction? transaction = null;
		var memo = new StringBuilder();
		var line = firstLine - 1;
		using var input = new StringReader(text);
		while (input.ReadLine() is { } raw)
		{
			cancellationToken.ThrowIfCancellationRequested();
			line++;
			var content = raw.Trim();
			var envelope = content.IndexOf("{4:", StringComparison.Ordinal);
			if (envelope >= 0)
				content = content[(envelope + 3)..];

			if (content.Length == 0)
				continue;

			var separator = content.AsSpan(1).IndexOf(':') + 1;
			if (content[0] != ':' || separator is < 3 or > 4)
			{
				if (transaction != null && content[0] is not ('{' or '-'))
					memo.AppendLine(content);

				continue;
			}

			var tag = content[1..separator];
			var value = content[(separator + 1)..].Trim();
			if (tag is "86")
			{
				if (transaction != null)
					memo.AppendLine(value);

				continue;
			}

			Flush();
			switch (tag)
			{
				case "20":
					key = null;
					currency = null;
					break;
				case "25":
					key = value.Length == 0 ? null : value;
					currency = null;
					if (key == null)
						document.Report(ReadDiagnosticCode.MalformedRecord, line, "Empty account field.");
					else
						document.Accounts.TryAdd(key, new()
						{
							Key = key,
							Name = key,
							Kind = AccountKind.Bank,
							SourceId = key,
						});

					break;
				case "34F" when value.Length >= 3:
					currency = value[..3];
					break;
				case "60F" or "60M" or "62F" or "62M" or "64" or "65":
					if (ReadBalance(document, key, tag, value, line) is { } unit)
						currency = unit;

					break;
				case "61":
					if (key == null)
						document.Report(ReadDiagnosticCode.MalformedRecord, line, "Missing account before statement line.");
					else
						transaction = ReadTransaction(document, key, currency, value, line);

					break;
				default:
					break;
			}

			if (key != null && currency != null && document.Accounts[key].Currency == null)
				document.Accounts[key] = document.Accounts[key] with { Currency = currency };
		}

		Flush();
		if (document.Accounts.Count == 0 && document.Diagnostics.Count == 0)
			document.Report(ReadDiagnosticCode.MalformedRecord, firstLine, "Missing SWIFT account field.");

		return document.Build();

		void Flush()
		{
			if (transaction == null)
				return;

			var details = transaction.Details with { Memo = memo.Length == 0 ? null : memo.ToString().TrimEnd() };
			document.Transactions.Add(transaction with { Details = details });
			memo.Clear();
			transaction = null;
		}
	}

	private static string? ReadBalance(DocumentBuilder document, string? key, string tag, string value, int line)
	{
		if (key == null || value.Length < 11 || value[0] is not ('C' or 'D')
			|| ExportValues.CompactDate(value[1..7]) is not { } date
			|| ExportValues.Number(value[10..], decimalComma: true) is not { } amount || amount < 0)
		{
			document.Report(ReadDiagnosticCode.MalformedRecord, line, "Invalid statement balance or missing account.");
			return null;
		}

		var currency = value[7..10];
		var kind = tag switch
		{
			"60F" or "60M" => BalanceKind.OpeningLedger,
			"64" or "65" => BalanceKind.Available,
			_ => BalanceKind.Ledger,
		};
		document.Balances.Add(new()
		{
			AccountKey = key,
			Date = date,
			Amount = value[0] == 'D' ? -amount : amount,
			Currency = currency,
			Kind = kind,
		});
		return currency;
	}

	// Value date, optional entry MMDD, debit/credit mark, optional funds code, amount,
	// transaction type, and account owner reference followed by an optional bank reference.
	[GeneratedRegex(@"^(?<date>[0-9]{6})(?:[0-9]{4})?(?<mark>R?[CD])[A-Z]?(?<amount>[0-9]+(?:,[0-9]*)?)[A-Z][A-Z0-9]{3}(?<refs>.*)$",
		RegexOptions.CultureInvariant, 1000)]
	private static partial Regex StatementLine();

	private static FinancialTransaction? ReadTransaction(DocumentBuilder document, string key, string? currency, string text, int line)
	{
		var match = StatementLine().Match(text);
		if (!match.Success)
		{
			document.Report(ReadDiagnosticCode.MalformedRecord, line, "Invalid SWIFT statement line.");
			return null;
		}

		if (ExportValues.CompactDate(match.Groups["date"].Value) is not { } date)
		{
			document.Report(ReadDiagnosticCode.InvalidDate, line, "Invalid value date.");
			return null;
		}

		if (ExportValues.Number(match.Groups["amount"].Value, decimalComma: true) is not { } amount)
		{
			document.Report(ReadDiagnosticCode.InvalidNumber, line, "Invalid statement amount.");
			return null;
		}

		var mark = match.Groups["mark"].Value;
		var references = match.Groups["refs"].Value.Split("//", 2, StringSplitOptions.TrimEntries);
		var bankReference = references.Length == 2 && references[1] is not ("" or "NONREF") ? references[1] : null;
		var movement = new CashMovement
		{
			Amount = mark is "D" or "RC" ? -amount : amount,
			IsReversal = mark is "RC" or "RD",
			Currency = currency,
			Number = references[0] is "" or "NONREF" ? null : references[0],
		};
		return new()
		{
			AccountKey = key,
			Date = date,
			SourceTransactionId = bankReference,
			Details = movement,
		};
	}
}
