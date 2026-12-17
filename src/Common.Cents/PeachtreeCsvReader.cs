namespace Common.Cents;

internal sealed class PeachtreeCsvReader(DocumentBuilder document, Dictionary<string, int> columns)
{
	private enum JournalKind { General, Receipt, Disbursement }

	private sealed record EntryKey
	{
		public required DateOnly Date { get; init; }

		public string? Number { get; init; }

		public string? SourceId { get; init; }

		public string? Entity { get; init; }
	}

	private sealed record PendingEntry
	{
		public required EntryKey Key { get; init; }

		public required int Line { get; init; }

		public required int Count { get; init; }

		public int Rows { get; set; }

		public bool Failed { get; set; }

		public string? CashAccount { get; set; }

		public decimal? CashAmount { get; set; }

		public string? DiscountAccount { get; set; }

		public string? Memo { get; init; }

		public List<(JournalPosting Posting, decimal Discount)> Distributions { get; } = [];
	}

	private PendingEntry? _pending;
	private JournalKind _kind;
	private string _numberColumn = "Reference";

	public static bool IsJournalHeader(string[] fields) =>
		fields.Any(f => f.Trim().Equals("Number of Distributions", StringComparison.OrdinalIgnoreCase));

	public bool ReadHeader(int line)
	{
		if (columns.TryGetValue("GL Account", out var gl))
			columns.TryAdd("G/L Account", gl);
		if (columns.TryGetValue("Check #", out var check))
			columns.TryAdd("Check Number", check);

		if (!columns.ContainsKey("Date") || !columns.ContainsKey("Amount") || !columns.ContainsKey("G/L Account"))
		{
			document.Report(ReadDiagnosticCode.MalformedRecord, line, "Expected Date, G/L Account, and Amount in the Peachtree journal.");
			return false;
		}

		if (columns.ContainsKey("Cash Account") && columns.ContainsKey("Cash Amount"))
		{
			if (columns.ContainsKey("Vendor ID") && columns.ContainsKey("Check Number"))
			{
				_kind = JournalKind.Disbursement;
				_numberColumn = "Check Number";
				return true;
			}

			if (columns.ContainsKey("Customer ID") && columns.ContainsKey("Reference"))
			{
				_kind = JournalKind.Receipt;
				return true;
			}
		}
		else if (columns.ContainsKey("Reference") && !columns.ContainsKey("Cash Account")
			&& !columns.ContainsKey("Customer ID") && !columns.ContainsKey("Vendor ID"))
		{
			return true;
		}

		document.Report(ReadDiagnosticCode.UnsupportedSection, line, "Unsupported Peachtree journal template.");
		return false;
	}

	public void ReadRow(string[] fields, int line)
	{
		string? Get(string name) =>
			columns.TryGetValue(name, out var index) && fields[index].Trim() is { Length: > 0 } value ? value : null;

		if (ExportValues.Date(Get("Date") ?? "", DateComponentOrder.MonthDayYear, out _) is not { } date)
		{
			document.Report(ReadDiagnosticCode.InvalidDate, line, "Invalid Peachtree entry date.");
			RejectDistribution();
			return;
		}

		var count = ExportValues.Number(Get("Number of Distributions") ?? "", decimalComma: false);
		if (count is not (>= 1m and <= int.MaxValue) || decimal.Truncate(count.Value) != count)
		{
			document.Report(ReadDiagnosticCode.InvalidNumber, line, "Invalid Peachtree distribution count.");
			RejectDistribution();
			return;
		}

		var entity = _kind switch
		{
			JournalKind.General => null,
			JournalKind.Receipt => Get("Customer ID") ?? Get("Vendor ID"),
			JournalKind.Disbursement => Get("Vendor ID") ?? Get("Customer ID"),
			_ => throw new InvalidOperationException("Unexpected Peachtree journal type."),
		};
		var key = new EntryKey
		{
			Date = date,
			Number = Get(_numberColumn),
			SourceId = Get("Transaction Number"),
			Entity = entity,
		};
		if (_pending is { } previous && previous.Key != key)
			DiscardIncompleteEntry();

		var entry = _pending ??= new() { Key = key, Line = line, Count = (int)count.Value, Memo = Get("Memo") };
		entry.Rows++;
		if (entry.Count != count)
			Fail(entry, ReadDiagnosticCode.ControlTotalMismatch, line, "Inconsistent Peachtree distribution count.");

		if (!entry.Failed)
		{
			ReadDistribution(entry, Get("G/L Account"), Get("Amount"), Get("Description"), Get("Discount Amount"), line);
			if (_kind != JournalKind.General && !entry.Failed)
				ReadCashFields(entry, Get("Cash Account"), Get("Cash Amount"), Get("Discount Account"), line);
		}

		if (entry.Rows == entry.Count)
			CompleteEntry(entry);
	}

	public void RejectDistribution()
	{
		if (_pending is not { } entry)
			return;

		entry.Failed = true;
		if (++entry.Rows == entry.Count)
			_pending = null;
	}

	public void DiscardIncompleteEntry()
	{
		if (_pending is not { } entry)
			return;

		_pending = null;
		document.Report(ReadDiagnosticCode.ControlTotalMismatch, entry.Line,
			$"Expected {entry.Count} Peachtree distributions and found {entry.Rows}.");
	}

	private void ReadDistribution(
		PendingEntry entry, string? account, string? amountText, string? memo, string? discountText, int line)
	{
		if (account == null)
			Fail(entry, ReadDiagnosticCode.MalformedRecord, line, "Missing G/L account for a Peachtree distribution.");
		else if (ExportValues.AccountingNumber(amountText, decimalComma: false) is not { } amount)
			Fail(entry, ReadDiagnosticCode.InvalidNumber, line, "Invalid Peachtree distribution amount.");
		else if (ExportValues.AccountingNumber(discountText ?? "0", decimalComma: false) is not { } discount)
			Fail(entry, ReadDiagnosticCode.InvalidNumber, line, "Invalid Peachtree discount amount.");
		else
			entry.Distributions.Add((new()
			{
				AccountKey = account,
				Amount = amount,
				EntityName = entry.Key.Entity,
				Memo = memo,
			}, discount));
	}

	private void ReadCashFields(PendingEntry entry, string? account, string? amountText, string? discountAccount, int line)
	{
		var amount = ExportValues.AccountingNumber(amountText, decimalComma: false);
		if (amountText != null && amount == null)
			Fail(entry, ReadDiagnosticCode.InvalidNumber, line, "Invalid Peachtree cash amount.");
		else if (Conflicts(entry.CashAccount, account) || Conflicts(entry.DiscountAccount, discountAccount)
			|| (entry.CashAmount.HasValue && amount.HasValue && entry.CashAmount != amount))
		{
			Fail(entry, ReadDiagnosticCode.MalformedRecord, line, "Inconsistent cash fields in a Peachtree entry.");
		}
		else
		{
			entry.CashAccount ??= account;
			entry.CashAmount ??= amount;
			entry.DiscountAccount ??= discountAccount;
		}
	}

	private void CompleteEntry(PendingEntry entry)
	{
		_pending = null;
		if (entry.Failed)
			return;

		var postings = new List<JournalPosting>();
		if (_kind != JournalKind.General)
		{
			if (entry.CashAccount is not { } cashAccount || entry.CashAmount is not { } cashAmount)
			{
				document.Report(ReadDiagnosticCode.MalformedRecord, entry.Line, "Missing Peachtree cash account or amount.");
				return;
			}

			postings.Add(new() { AccountKey = cashAccount, Amount = cashAmount });
		}

		foreach (var (posting, discount) in entry.Distributions)
		{
			postings.Add(posting);
			if (discount == 0m)
				continue;

			if (entry.DiscountAccount is not { } account)
			{
				document.Report(ReadDiagnosticCode.MalformedRecord, entry.Line, "Missing Peachtree discount account.");
				return;
			}

			postings.Add(posting with { AccountKey = account, Amount = _kind == JournalKind.Disbursement ? -discount : discount });
		}

		var kind = _kind switch
		{
			JournalKind.General => "General Journal",
			JournalKind.Receipt => "Cash Receipts Journal",
			JournalKind.Disbursement => "Cash Disbursements Journal",
			_ => throw new InvalidOperationException("Unexpected Peachtree journal type."),
		};
		if (!document.TryAddJournalEntry(new()
		{
			SourceType = kind,
			Postings = postings.AsReadOnly(),
			Number = entry.Key.Number,
			Payee = entry.Key.Entity,
			Memo = entry.Memo,
		}, entry.Key.Date, entry.Line, entry.Key.SourceId))
		{
			return;
		}

		foreach (var posting in postings)
		{
			var key = posting.AccountKey;
			if (document.Accounts[key] is { SourceId: null } account)
				document.Accounts[key] = account with { SourceId = key };
		}
	}

	private void Fail(PendingEntry entry, ReadDiagnosticCode code, int line, string message)
	{
		entry.Failed = true;
		document.Report(code, line, message);
	}

	private static bool Conflicts(string? previous, string? current) =>
		previous != null && current != null && !previous.Equals(current, StringComparison.Ordinal);
}
