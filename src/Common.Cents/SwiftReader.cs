using System.Text;
using System.Text.RegularExpressions;

namespace Common.Cents;

internal static partial class SwiftReader
{
	public static bool IsHeader(string line) =>
		line.StartsWith(":20:", StringComparison.Ordinal) || line.StartsWith(":25:", StringComparison.Ordinal)
		|| line.StartsWith("{1:", StringComparison.Ordinal) || line.StartsWith("{4:", StringComparison.Ordinal);

	private static FinancialFormat Detect(string text, CancellationToken cancellationToken)
	{
		var interim = false;
		foreach (var raw in text.AsSpan().EnumerateLines())
		{
			cancellationToken.ThrowIfCancellationRequested();
			var field = raw.TrimStart();
			if (field is ['{', ..] && field.IndexOf("{2:", StringComparison.Ordinal) is >= 0 and var block)
			{
				return field[(block + 3)..] switch
				{
					['I' or 'O', '9', '4', '0', ..] => FinancialFormat.Mt940,
					['I' or 'O', '9', '4', '2', ..] => FinancialFormat.Mt942,
					_ => FinancialFormat.Unknown,
				};
			}

			if (field.StartsWith(":34F:", StringComparison.Ordinal) || field.StartsWith(":90C:", StringComparison.Ordinal)
				|| field.StartsWith(":90D:", StringComparison.Ordinal))
			{
				interim = true;
			}
		}

		return interim ? FinancialFormat.Mt942 : FinancialFormat.Mt940;
	}

	public static FinancialDocument Read(string text, int firstLine, CancellationToken cancellationToken)
	{
		var format = Detect(text, cancellationToken);
		var document = new DocumentBuilder(format);
		if (format == FinancialFormat.Unknown)
		{
			document.Report(ReadDiagnosticCode.UnsupportedFormat, firstLine, "Expected an MT940 or MT942 envelope.");
			return document.Build();
		}

		var accountStart = 0;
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
			if (envelope >= 0 && content[0] == '{')
				content = content[(envelope + 3)..];

			if (content.Length == 0)
				continue;

			var separator = content.AsSpan(1).IndexOf(':') + 1;
			if (content[0] != ':' || separator is < 3 or > 4)
			{
				if (content is "-" || content.StartsWith("-}", StringComparison.Ordinal))
				{
					Flush();
					key = null;
					currency = null;
				}
				else if (transaction != null && content[0] != '{')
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
					accountStart = document.Transactions.Count;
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
				case "34F" or "90D" or "90C":
					var offset = tag is "34F" ? 0 : value.AsSpan().IndexOfAnyExceptInRange('0', '9');
					if (offset < 0 || value.Length < offset + 3 || !ValidCurrency(value.AsSpan(offset, 3)))
						document.Report(ReadDiagnosticCode.MalformedRecord, line, "Invalid SWIFT currency.");
					else
						currency ??= value.Substring(offset, 3);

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

			if (key != null && currency != null)
			{
				if (document.Accounts[key].Currency == null)
					document.Accounts[key] = document.Accounts[key] with { Currency = currency };

				// A closing balance or an intraday summary may be the first field with a currency.
				for (; accountStart < document.Transactions.Count; accountStart++)
				{
					var item = document.Transactions[accountStart];
					if (item.Details.Currency == null)
						document.Transactions[accountStart] = item with { Details = item.Details with { Currency = currency } };
				}
			}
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

	private static bool ValidCurrency(ReadOnlySpan<char> value) => !value.ContainsAnyExceptInRange('A', 'Z');

	private static string? ReadBalance(DocumentBuilder document, string? key, string tag, string value, int line)
	{
		if (key == null || value.Length < 11 || value[0] is not ('C' or 'D')
			|| ExportValues.CompactDate(value[1..7]) is not { } date
			|| !ValidCurrency(value.AsSpan(7, 3)) || value.AsSpan(10).Contains('.')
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
