namespace Common.Cents.Qif;

internal sealed partial class QifReader(QifOptions options, QifLegacySectionProbe legacySections)
{
	private enum Section { Skip, Account, Category, Security, Prices, Cash, Investment }

	private sealed record Field
	{
		public required string Text { get; init; }

		public required int Line { get; init; }

		public char Code => Text[0];
		public string? Value => Text.Length > 1 ? Text[1..].TrimStart() : null;
	}

	private readonly DocumentBuilder _document = new(FinancialFormat.Qif);
	private readonly List<Field> _fields = [];
	private readonly List<(SecurityPrice Price, int Line)> _prices = [];
	private Section _section;
	private string? _account;

	private bool UseDecimalComma => options.NumberFormat == QifNumberFormat.DecimalComma;

	public async Task<FinancialDocument> ReadAsync(
		StreamReader reader,
		string header,
		int lineNumber,
		CancellationToken cancellationToken)
	{
		StartSection(header.Trim(), lineNumber);
		while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } text)
		{
			cancellationToken.ThrowIfCancellationRequested();
			lineNumber++;
			var line = text.Trim();
			if (line.Length == 0)
				continue;

			if (line[0] == '!')
			{
				DiscardIncompleteRecord();
				StartSection(line, lineNumber);
			}
			else if (line is "^" or "^^")
			{
				if (_fields.Count != 0)
					ReadRecord();

				_fields.Clear();
			}
			else if (_section != Section.Skip)
			{
				if (line[0] == 'D' && _section is Section.Cash or Section.Investment && Get('D') != null)
					DiscardIncompleteRecord();

				_fields.Add(new() { Text = line, Line = lineNumber });
			}
		}

		DiscardIncompleteRecord();
		ResolvePrices();
		ResolveTransfers(cancellationToken);
		return _document.Build();
	}

	private void DiscardIncompleteRecord()
	{
		ReportUnpairedNameChange();
		if (_fields.Count == 0)
			return;

		if (_section == Section.Account)
			_account = null;

		Malformed(_fields[0].Line, "Missing ^ at the end of the record.");
		_fields.Clear();
	}

	private void StartSection(string header, int line)
	{
		if (legacySections.IsLegacyLiabilityHeader(line)
			&& header.StartsWith("!Type:", StringComparison.OrdinalIgnoreCase))
		{
			WarnLegacyLiabilityType(line);
			header = "!Type:Oth L";
		}

		switch (header.ToUpperInvariant())
		{
			case "!ACCOUNT":
				_account = null;
				_section = Section.Account;
				break;
			case "!TYPE:CAT":
				_section = Section.Category;
				break;
			case "!TYPE:SECURITY":
				_section = Section.Security;
				break;
			case "!TYPE:PRICES":
				_section = Section.Prices;
				break;
			case "!TYPE:BANK" or "!TYPE:CASH" or "!TYPE:CCARD" or "!TYPE:OTH A" or "!TYPE:OTH L":
				_section = Section.Cash;
				break;
			case "!TYPE:INVST":
				_section = Section.Investment;
				break;
			case "!OPTION:AUTOSWITCH" or "!CLEAR:AUTOSWITCH":
				_account = null;
				_section = Section.Skip;
				break;
			default:
				_document.Report(ReadDiagnosticCode.UnsupportedSection, line, $"Skipped section {header}.");
				_section = Section.Skip;
				break;
		}
	}

	private void ReadRecord()
	{
		var name = Get('N')?.Value;
		if (_section == Section.Investment && TryReadNameChange(name))
			return;

		ReportUnpairedNameChange();
		switch (_section)
		{
			case Section.Skip:
				break;
			case Section.Prices:
				foreach (var field in _fields)
					ReadPrice(field);

				break;
			case Section.Cash or Section.Investment:
				ReadTransaction();
				break;
			case Section.Account or Section.Category or Section.Security when name == null:
				if (_section == Section.Account)
					_account = null;

				Malformed(_fields[0].Line, "Missing name.");
				break;
			case Section.Account:
				_account = name;
				var kind = ReadAccountKind(Get('T'));
				if (kind != AccountKind.Unknown || !_document.Accounts.ContainsKey(name))
					_document.Accounts[name] = new() { Key = name, Name = name, Kind = kind };

				if (Get('$') is { } balance && Number(balance) is { } amount)
				{
					var date = Get('/') is { } dateField ? Date(dateField) : null;
					_document.Balances.Add(new()
					{
						AccountKey = name,
						Date = date,
						Amount = amount,
						Kind = BalanceKind.Ledger,
					});
				}

				break;
			case Section.Category:
				bool? income = Get('I') != null ? true : Get('E') != null ? false : null;
				_document.Categories[name] = new()
				{
					Key = name,
					Name = name,
					IsIncome = income,
					Description = Get('D')?.Value,
				};
				break;
			case Section.Security:
				_document.Securities[name] = new()
				{
					Key = name,
					Name = name,
					Symbol = Get('S')?.Value,
					Type = Get('T')?.Value,
				};
				break;
			default:
				throw new InvalidOperationException("Unexpected section.");
		}
	}

	private AccountKind ReadAccountKind(Field? type)
	{
		if (type is { Value: "\u0001" })
		{
			WarnLegacyLiabilityType(type.Line);
			return AccountKind.OtherLiability;
		}

		return type?.Value?.ToUpperInvariant() switch
		{
			"BANK" => AccountKind.Bank,
			"CASH" => AccountKind.Cash,
			"CCARD" => AccountKind.CreditCard,
			"MUTUAL" or "INVST" or "INVESTMENT" or "PORT" or "401(K)/403(B)" or "IRA" or "HSA" => AccountKind.Investment,
			"OTH A" => AccountKind.OtherAsset,
			"OTH L" => AccountKind.OtherLiability,
			_ => AccountKind.Unknown,
		};
	}

	private void WarnLegacyLiabilityType(int line) =>
		_document.Report(ReadDiagnosticCode.NonstandardQifAccountType, line,
			"Interpreted a nonstandard QIF account type as Oth L.", ReadDiagnosticSeverity.Warning);

	private void ReadPrice(Field field)
	{
		// Price rows use a quoted symbol and date. A localized decimal may also contain a comma.
		var text = field.Text;
		var first = text.IndexOf(',', StringComparison.Ordinal);
		var last = text.AsSpan().LastIndexOf(',');
		if (first <= 0 || first == last || text[..first].Trim(' ', '"') is not { Length: > 0 } symbol)
		{
			Malformed(field.Line, "Expected a symbol, price and date.");
			return;
		}

		var priceText = text[(first + 1)..last].Trim(' ', '"');
		if (string.IsNullOrWhiteSpace(priceText))
		{
			_document.Report(ReadDiagnosticCode.MissingQifPrice, field.Line,
				"Skipped a security price row with a missing price.", ReadDiagnosticSeverity.Warning);
			return;
		}

		var price = ExportValues.Price(priceText, UseDecimalComma);
		if (price == null)
			_document.Report(ReadDiagnosticCode.InvalidNumber, field.Line, "Invalid security price.");
		else if (Date(text[(last + 1)..].Trim(' ', '"'), field.Line) is { } date)
			_prices.Add((new() { SecurityKey = symbol, Date = date, Price = price.Value }, field.Line));
	}

	private void ResolvePrices()
	{
		var symbols = new Dictionary<string, string?>(StringComparer.Ordinal);
		foreach (var security in _document.Securities.Values)
		{
			if (security.Symbol is { } symbol && !symbols.TryAdd(symbol, security.Key))
				symbols[symbol] = null;
		}

		foreach (var (price, line) in _prices)
		{
			var symbol = price.SecurityKey;
			if (!symbols.TryGetValue(symbol, out var key))
			{
				key = symbol;
				_document.Securities.TryAdd(key, new() { Key = key, Name = key, Symbol = symbol });
			}

			if (key == null)
				Malformed(line, "More than one security uses this price symbol.");
			else
				_document.Prices.Add(price with { SecurityKey = key });
		}
	}

	private Field? Get(char code) => _fields.Find(f => f.Code == code);

	private void Malformed(int line, string message) => _document.Report(ReadDiagnosticCode.MalformedRecord, line, message);

	private DateOnly? Date(Field? field)
	{
		if (field?.Value is not { } text)
		{
			Malformed(field?.Line ?? _fields[0].Line, "Missing date.");
			return null;
		}

		return Date(text, field.Line);
	}

	private DateOnly? Date(string text, int line)
	{
		var date = ParseDate(text, out var ambiguous);
		if (ambiguous)
			_document.Report(ReadDiagnosticCode.AmbiguousDate, line, "Set QifOptions.DateOrder to interpret this date.");
		else if (date == null)
			_document.Report(ReadDiagnosticCode.InvalidDate, line, "Invalid date.");

		return date;
	}

	private DateOnly? ParseDate(string text, out bool ambiguous) =>
		ExportValues.Date(text, (DateComponentOrder)options.DateOrder, out ambiguous, qif: true);

	private decimal? Number(Field? field, bool required = true)
	{
		if (field?.Value is not { } text)
		{
			if (required)
				Malformed(field?.Line ?? _fields[0].Line, "Missing amount or quantity.");

			return null;
		}

		var number = field.Code == 'I'
			? ExportValues.Price(text, UseDecimalComma)
			: ParseAmount(text);
		if (number == null)
			_document.Report(ReadDiagnosticCode.InvalidNumber, field.Line, "Invalid amount or quantity.");

		return number;
	}

	private decimal? ParseAmount(string text) => ExportValues.Number(text, UseDecimalComma);
}
