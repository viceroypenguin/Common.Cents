using Microsoft.VisualBasic.FileIO;

namespace Common.Cents;

internal sealed class CsvReader(CsvOptions options)
{
	private readonly DocumentBuilder _document = new(FinancialFormat.Csv);
	private readonly Dictionary<string, int> _columns = [with(StringComparer.OrdinalIgnoreCase)];

	public static string? Delimiter(string header)
	{
		if (!header.Contains("date", StringComparison.OrdinalIgnoreCase))
			return null;

		var quoted = false;
		foreach (var ch in header)
		{
			if (ch == '"')
				quoted = !quoted;
			else if (!quoted && ch is ',' or ';' or '\t')
				return ch.ToString();
		}

		return null;
	}

	public FinancialDocument Read(string text, string delimiter, int firstLine, CancellationToken cancellationToken)
	{
		using var input = new StringReader(text);
		using var parser = new TextFieldParser(input) { Delimiters = [delimiter], HasFieldsEnclosedInQuotes = true };
		var width = 0;
		while (!parser.EndOfData)
		{
			cancellationToken.ThrowIfCancellationRequested();
			var line = firstLine + (int)parser.LineNumber - 1;
			try
			{
				if (parser.ReadFields() is not { } fields)
					break;

				if (width == 0)
				{
					if (!ReadHeader(fields, line))
						break;

					width = fields.Length;
				}
				else if (fields.Length == width || (fields.Length == width + 1 && fields[^1].Length == 0))
					ReadRow(fields, line);
				else
					_document.Report(ReadDiagnosticCode.MalformedRecord, line, "Unexpected CSV field count.");
			}
			catch (MalformedLineException)
			{
				_document.Report(ReadDiagnosticCode.MalformedRecord, line, "Invalid CSV quoting.");
			}
		}

		return _document.Build();
	}

	private bool ReadHeader(string[] fields, int line)
	{
		for (var i = 0; i < fields.Length; i++)
		{
			var name = fields[i].Trim();
			if (name.Length != 0 && !_columns.TryAdd(name, i))
			{
				_document.Report(ReadDiagnosticCode.MalformedRecord, line, $"Duplicate CSV column {name}.");
				return false;
			}
		}

		Alias("Date", "Posting Date", "Posted Date", "Post Date", "Booking Date", "Transaction Date");
		Alias("Amount", "Transaction Amount");
		Alias("Debit", "Withdrawal", "Withdrawals", "Money Out", "Outflow");
		Alias("Credit", "Deposit", "Deposits", "Money In", "Inflow");
		Alias("Payee", "Name", "Merchant");
		Alias("Memo", "Notes", "Details");
		Alias("Account", "Account Number", "Account Name", "IBAN");
		Alias("Currency", "CCY");
		Alias("ID", "Transaction ID", "FITID", "Reference", "Ref");
		Alias("Number", "Check Number", "Check or Slip #", "Num");
		Alias("Balance", "Running Balance");
		if (_columns.ContainsKey("Date") && (_columns.ContainsKey("Amount")
			|| (_columns.ContainsKey("Debit") && _columns.ContainsKey("Credit"))))
		{
			return true;
		}

		_document.Report(ReadDiagnosticCode.MalformedRecord, line, "Expected Date and either Amount or Debit and Credit.");
		return false;
	}

	private void Alias(string name, params string[] alternatives)
	{
		foreach (var alternative in alternatives)
		{
			if (_columns.TryGetValue(alternative, out var index))
				_columns.TryAdd(name, index);
		}
	}

	private void ReadRow(string[] fields, int line)
	{
		string? Get(string name) =>
			_columns.TryGetValue(name, out var i) && fields[i].Trim() is { Length: > 0 } value ? value : null;

		var date = ExportValues.Date(Get("Date") ?? "", (DateComponentOrder)options.DateOrder, out var ambiguous);
		if (date == null)
		{
			_document.Report(ambiguous ? ReadDiagnosticCode.AmbiguousDate : ReadDiagnosticCode.InvalidDate,
				line, ambiguous ? "Set CsvOptions.DateOrder to interpret this date." : "Invalid CSV date.");
			return;
		}

		var signed = Get("Amount");
		var debit = Get("Debit");
		var credit = Get("Credit");
		var amount = ReadAmount(signed, debit, credit);
		var opening = Get("Balance") != null && Get("ID") == null
			&& string.Equals(Get("Description"), "Opening Balance", StringComparison.OrdinalIgnoreCase)
			&& (amount == 0 || (signed == null && debit == null && credit == null));

		if (amount == null && !opening)
		{
			_document.Report(ReadDiagnosticCode.InvalidNumber, line, "Expected one valid amount, debit or credit.");
			return;
		}

		var currency = Get("Currency");
		var account = Get("Account");
		if (account != null)
			_document.Accounts.TryAdd(account, new()
			{
				Key = account,
				Name = account,
				Kind = AccountKind.Unknown,
				Currency = currency,
			});

		if (Get("Balance") is { } balance)
		{
			if (Money(balance) is { } value)
				_document.Balances.Add(new()
				{
					AccountKey = account,
					Date = date,
					Amount = value,
					Currency = currency,
					Kind = opening ? BalanceKind.OpeningLedger : BalanceKind.Ledger,
				});
			else
				_document.Report(ReadDiagnosticCode.InvalidNumber, line, "Invalid running balance.");
		}

		if (opening || amount == null)
			return;

		var category = Get("Category");
		if (category != null)
			_document.Categories.TryAdd(category, new() { Key = category, Name = category });

		var movement = new CashMovement
		{
			Amount = amount.Value,
			Currency = currency,
			CategoryKey = category,
			Payee = Get("Payee") ?? Get("Description"),
			Memo = Get("Memo") ?? (Get("Payee") != null ? Get("Description") : null),
			Number = Get("Number"),
		};
		_document.Transactions.Add(new()
		{
			AccountKey = account,
			Date = date.Value,
			SourceTransactionId = Get("ID"),
			Details = movement,
		});
	}

	private decimal? ReadAmount(string? signed, string? debit, string? credit)
	{
		var amount = Money(signed);
		if (debit == null && credit == null)
			return amount;

		// Debit columns can be signed or unsigned. Never turn a negative credit into a deposit.
		if (Money(debit ?? "0") is not { } outgoing || Money(credit ?? "0") is not { } incoming
			|| incoming < 0 || (outgoing != 0 && incoming != 0))
		{
			return null;
		}

		var net = incoming - Math.Abs(outgoing);
		return signed == null || amount == net ? net : null;
	}

	private decimal? Money(string? value)
	{
		if (value == null)
			return null;

		var decimalComma = options.NumberFormat == CsvNumberFormat.DecimalComma;
		if (value is ['(', .., ')'])
			return value[1] is '-' or '+' ? null : -ExportValues.Number(value[1..^1], decimalComma);

		return ExportValues.Number(value, decimalComma);
	}
}
