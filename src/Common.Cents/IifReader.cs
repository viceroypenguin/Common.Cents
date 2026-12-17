namespace Common.Cents;

internal sealed class IifReader
{
	private sealed record Header
	{
		public required Dictionary<string, int> Columns { get; init; }

		public required int Width { get; init; }
	}

	private sealed record Row
	{
		public required Header Header { get; init; }

		public required string[] Fields { get; init; }

		public string? Get(string name) =>
			Header.Columns.TryGetValue(name, out var column) && column < Fields.Length
				&& Fields[column].Trim() is { Length: > 0 } value ? value : null;
	}

	private sealed record PendingEntry
	{
		public required int Line { get; init; }

		public DateOnly? Date { get; set; }

		public Row? HeaderRow { get; init; }

		public List<JournalPosting> Postings { get; } = [];

		public bool Failed { get; set; }
	}

	private readonly DocumentBuilder _document = new(FinancialFormat.Iif);
	private readonly Dictionary<string, Header> _headers = [with(StringComparer.Ordinal)];
	private readonly HashSet<string> _unsupported = [with(StringComparer.Ordinal)];
	private PendingEntry? _pending;

	public static bool IsHeader(string line)
	{
		var end = line.IndexOf('\t', StringComparison.Ordinal);
		var code = (end < 0 ? line : line[..end]).Trim().ToUpperInvariant();
		return code is "!HDR" or "!ACCNT" or "!TRNS" or "!SPL" or "!ENDTRNS"
			or "!CUST" or "!VEND" or "!EMP" or "!OTHERNAME" or "!INVITEM" or "!CLASS" or "!TERMS";
	}

	public async Task<FinancialDocument> ReadAsync(
		StreamReader reader, string header, int line, CancellationToken cancellationToken)
	{
		ReadLine(header, line);
		while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } text)
		{
			cancellationToken.ThrowIfCancellationRequested();
			line++;
			if (!string.IsNullOrWhiteSpace(text))
				ReadLine(text, line);
		}

		DiscardIncompleteEntry();
		return _document.Build();
	}

	private void ReadLine(string text, int line)
	{
		var fields = text.Split('\t');
		var code = fields[0].Trim().ToUpperInvariant();
		switch (code)
		{
			case ['!', ..]:
				DiscardIncompleteEntry();
				ReadHeader(code[1..], fields, line);
				break;
			case "TRNS":
				DiscardIncompleteEntry();
				StartEntry(ReadRow(code, fields, line), line);
				break;
			case "SPL" when _pending is { } entry:
				AddPosting(entry, ReadRow(code, fields, line), line);
				break;
			case "SPL":
				_document.Report(ReadDiagnosticCode.MalformedRecord, line, "IIF split without a transaction.");
				break;
			case "ENDTRNS":
				CompleteEntry(line);
				break;
			case "ACCNT":
				DiscardIncompleteEntry();
				ReadAccount(ReadRow(code, fields, line), line);
				break;
			case "HDR":
				DiscardIncompleteEntry();
				break;
			default:
				DiscardIncompleteEntry();
				ReportUnsupported(code, line);
				break;
		}
	}

	private void ReadHeader(string code, string[] fields, int line)
	{
		if (code is "HDR" or "ENDTRNS")
			return;

		if (code is not ("TRNS" or "SPL" or "ACCNT"))
		{
			ReportUnsupported(code, line);
			return;
		}

		_headers.Remove(code);
		var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
		for (var i = 1; i < fields.Length; i++)
		{
			var name = fields[i].Trim();
			if (name.Length != 0 && !columns.TryAdd(name, i))
			{
				_document.Report(ReadDiagnosticCode.MalformedRecord, line, "Duplicate IIF column name.");
				return;
			}
		}

		_headers[code] = new() { Columns = columns, Width = fields.Length };
	}

	private Row? ReadRow(string code, string[] fields, int line)
	{
		if (!_headers.TryGetValue(code, out var header))
			_document.Report(ReadDiagnosticCode.MalformedRecord, line, $"Missing IIF {code} column header.");
		else if (fields.Skip(header.Width).Any(f => !string.IsNullOrWhiteSpace(f)))
			_document.Report(ReadDiagnosticCode.MalformedRecord, line, $"Unexpected fields on IIF {code} row.");
		else
			return new() { Header = header, Fields = fields };

		return null;
	}

	private void StartEntry(Row? row, int line)
	{
		var entry = new PendingEntry { HeaderRow = row, Line = line };
		_pending = entry;
		if (row == null)
			return;

		entry.Date = ExportValues.Date(row.Get("DATE") ?? "", DateComponentOrder.MonthDayYear, out _);
		if (entry.Date == null)
			_document.Report(ReadDiagnosticCode.InvalidDate, line, "Invalid IIF transaction date.");

		AddPosting(entry, row, line);
	}

	private void AddPosting(PendingEntry entry, Row? row, int line)
	{
		if (row == null)
			entry.Failed = true;
		else if (row.Get("ACCNT") is not { } account)
			PostingError(ReadDiagnosticCode.MalformedRecord, "Missing IIF posting account.");
		else if (ExportValues.Number(row.Get("AMOUNT") ?? "", decimalComma: false) is not { } amount)
			PostingError(ReadDiagnosticCode.InvalidNumber, "Invalid IIF posting amount.");
		else if (entry.Date is { } date && row.Get("DATE") is { } postingDate
			&& ExportValues.Date(postingDate, DateComponentOrder.MonthDayYear, out _) != date)
			PostingError(ReadDiagnosticCode.InvalidDate, "IIF posting date differs from its transaction date.");
		else
			entry.Postings.Add(new()
			{
				AccountKey = account,
				Amount = amount,
				Memo = row.Get("MEMO"),
				EntityName = row.Get("NAME"),
				ClassName = row.Get("CLASS"),
			});

		void PostingError(ReadDiagnosticCode code, string message)
		{
			entry.Failed = true;
			_document.Report(code, line, message);
		}
	}

	private void CompleteEntry(int line)
	{
		var entry = _pending;
		_pending = null;
		if (entry == null)
			_document.Report(ReadDiagnosticCode.MalformedRecord, line, "IIF ENDTRNS without a transaction.");
		else if (!entry.Failed && entry.Date is { } date && entry.HeaderRow is { } row)
			_document.TryAddJournalEntry(new()
			{
				Postings = entry.Postings.AsReadOnly(),
				SourceType = row.Get("TRNSTYPE"),
				Number = row.Get("DOCNUM"),
				Payee = row.Get("NAME"),
				Memo = row.Get("MEMO"),
				Currency = row.Get("CURRENCY"),
			}, date, entry.Line, row.Get("TRNSID"));
	}

	private void DiscardIncompleteEntry()
	{
		if (_pending is not { } entry)
			return;

		_pending = null;
		_document.Report(ReadDiagnosticCode.MalformedRecord, entry.Line, "Missing IIF ENDTRNS record.");
	}

	private void ReadAccount(Row? row, int line)
	{
		if (row == null)
			return;

		if (row.Get("NAME") is not { } name)
		{
			_document.Report(ReadDiagnosticCode.MalformedRecord, line, "Missing IIF account name.");
			return;
		}

		var kind = row.Get("ACCNTTYPE")?.ToUpperInvariant() switch
		{
			"BANK" => AccountKind.Bank,
			"CCARD" or "CREDITCARD" => AccountKind.CreditCard,
			"AR" or "OASSET" or "FIXASSET" => AccountKind.OtherAsset,
			"AP" or "OLIAB" or "LTLIAB" => AccountKind.OtherLiability,
			"EQUITY" => AccountKind.Equity,
			"INC" or "EXINC" => AccountKind.Income,
			"EXP" or "COGS" or "EXEXP" => AccountKind.Expense,
			_ => AccountKind.Unknown,
		};
		_document.Accounts[name] = new()
		{
			Key = name,
			Name = name,
			Kind = kind,
			SourceId = row.Get("ACCNUM"),
		};
	}

	private void ReportUnsupported(string code, int line)
	{
		if (_unsupported.Add(code))
			_document.Report(ReadDiagnosticCode.UnsupportedSection, line, $"Skipped IIF record type {code}.");
	}
}
