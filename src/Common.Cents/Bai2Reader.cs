using System.Globalization;

namespace Common.Cents;

internal sealed class Bai2Reader
{
	private readonly DocumentBuilder _document = new(FinancialFormat.Bai2);
	private SourceAccount? _account;
	private DateOnly? _date;
	private string? _institution;
	private string _currency = "USD";
	private decimal _scale;
	private int _accountStart;
	private int _groupStart;
	private int _accounts;
	private int _groups;
	private decimal _accountTotal;
	private decimal _groupTotal;
	private decimal _fileTotal;
	private bool _finished;

	public async Task<FinancialDocument> ReadAsync(StreamReader reader, string header, int line, CancellationToken cancellationToken)
	{
		var file = header.TrimEnd('/', ' ').Split(',', StringSplitOptions.TrimEntries);
		if (file.Length != 9 || file[8] is not "2")
		{
			_document.Report(ReadDiagnosticCode.UnsupportedFormat, line, "Expected BAI version 2.");
			return _document.Build();
		}

		var ordinal = 1;
		var continuations = new List<(string Text, int Line)>();
		string? record = null;
		var start = line;
		while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } raw)
		{
			cancellationToken.ThrowIfCancellationRequested();
			line++;
			var text = raw.Trim();
			if (text.Length == 0)
				continue;

			if (text[^1] == '/')
				text = text[..^1];

			if (text.StartsWith("88,", StringComparison.Ordinal) && record != null)
			{
				continuations.Add((text[3..], line));
				continue;
			}

			if (record != null)
			{
				Process(record, continuations, start, ordinal);
				ordinal += continuations.Count;
				continuations.Clear();
			}

			record = text;
			start = line;
			ordinal++;
		}

		if (record != null)
			Process(record, continuations, start, ordinal);

		if (!_finished)
			Malformed(line, "Missing file trailer.");

		return _document.Build();
	}

	private void Process(string record, List<(string Text, int Line)> continuations, int line, int ordinal)
	{
		var fields = record.Split(',', StringSplitOptions.TrimEntries);
		if (_finished)
		{
			Malformed(line, "Unexpected data after file trailer.");
			return;
		}

		if (continuations.Count != 0 && fields[0] is not ("03" or "16"))
			Malformed(continuations[0].Line, "Unexpected continuation record.");

		switch (fields[0])
		{
			case "02":
				if (_groupStart != 0)
					Malformed(line, "Previous group has no trailer.");

				_groupStart = ordinal;
				_groups++;
				_groupTotal = 0;
				_accounts = 0;
				_accountStart = 0;
				_account = null;
				_institution = Field(fields, 2);
				_currency = Field(fields, 6) ?? "USD";
				_date = ExportValues.CompactDate(Field(fields, 4) ?? "");
				if (_date == null)
					_document.Report(ReadDiagnosticCode.InvalidDate, line, "Missing or invalid group as-of date.");

				if (Field(fields, 3) is not "1")
				{
					_document.Report(ReadDiagnosticCode.UnsupportedSection, line, "Expected an update group.");
					_date = null;
				}

				break;
			case "03":
				if (_accountStart != 0 || _groupStart == 0)
					Malformed(line, "Missing account trailer or group header.");

				_accountStart = ordinal;
				_accounts++;
				_accountTotal = 0;
				_account = null;
				ReadAccount(fields, continuations, line);
				break;
			case "16":
				if (_accountStart == 0)
					Malformed(line, "Missing account header.");
				else
					ReadDetail(fields, continuations, line);

				break;
			case "49":
				if (_accountStart == 0)
					Malformed(line, "Unexpected account trailer.");

				CheckTrailer(fields, line, _accountTotal, ordinal - _accountStart + 1);
				_groupTotal += _accountTotal;
				_account = null;
				_accountStart = 0;
				break;
			case "98":
				if (_accountStart != 0 || _groupStart == 0)
					Malformed(line, "Unclosed account or missing group header.");

				CheckTrailer(fields, line, _groupTotal, ordinal - _groupStart + 1, _accounts);
				_fileTotal += _groupTotal;
				_account = null;
				_accountStart = _groupStart = 0;
				_date = null;
				break;
			case "99":
				if (_groupStart != 0 || _groups == 0)
					Malformed(line, "Unclosed or missing group.");

				CheckTrailer(fields, line, _fileTotal, ordinal, _groups);
				_finished = true;
				break;
			default:
				_document.Report(ReadDiagnosticCode.UnsupportedSection, line, $"Unsupported BAI2 record {fields[0]}.");
				break;
		}
	}

	private void ReadAccount(string[] fields, List<(string Text, int Line)> continuations, int line)
	{
		if (Field(fields, 1) is not { } id)
		{
			Malformed(line, "Missing account identifier.");
			return;
		}

		var currency = (Field(fields, 2) ?? _currency).ToUpperInvariant();
		if (currency.Length != 3 || !currency.All(char.IsAsciiLetterUpper))
			Malformed(line, "Expected a three-letter account currency.");
		else if (_date != null && _groupStart != 0)
		{
			_scale = Scale(currency);
			_account = new()
			{
				Key = $"{_institution}:{id}:{currency}",
				Name = id,
				Kind = AccountKind.Bank,
				Currency = currency,
				SourceId = id,
				InstitutionId = _institution,
			};
			_document.Accounts.TryAdd(_account.Key, _account);
		}

		// Account status and summary records repeat type, amount, item count and funds type.
		var values = new List<string>(fields);
		var lines = new List<int>(Enumerable.Repeat(line, fields.Length));
		foreach (var (part, position) in continuations)
		{
			var extra = part.Split(',', StringSplitOptions.TrimEntries);
			values.AddRange(extra);
			lines.AddRange(Enumerable.Repeat(position, extra.Length));
		}

		for (var i = 3; i < values.Count;)
		{
			if (values[i].Length == 0)
			{
				i++;
				continue;
			}

			if (values[i].Length != 3 || !values[i].All(char.IsAsciiDigit))
			{
				Malformed(lines[i], "Invalid account status or summary code.");
				break;
			}

			var kind = values[i] switch
			{
				"010" => BalanceKind.OpeningLedger,
				"015" or "030" => BalanceKind.Ledger,
				"040" or "045" or "060" => BalanceKind.Available,
				_ => (BalanceKind?)null,
			};
			if (Integer(Field(values, i + 1)) is { } raw)
			{
				_accountTotal += raw;
				if (_account != null && kind != null)
					_document.Balances.Add(new()
					{
						AccountKey = _account.Key,
						Date = _date,
						Amount = raw / _scale,
						Currency = currency,
						Kind = kind.Value,
					});
			}
			else if (Field(values, i + 1) != null || kind != null)
				_document.Report(ReadDiagnosticCode.InvalidNumber, lines[Math.Min(i + 1, lines.Count - 1)], "Invalid account amount.");

			if (AfterFunds(values, i + 3) is not { } next)
			{
				Malformed(lines[Math.Min(i + 3, lines.Count - 1)], "Invalid account funds field.");
				break;
			}

			i = next;
		}
	}

	private void ReadDetail(string[] fields, List<(string Text, int Line)> continuations, int line)
	{
		if (Integer(Field(fields, 2)) is not { } raw || raw < 0)
		{
			_document.Report(ReadDiagnosticCode.InvalidNumber, line, "Expected an unsigned detail amount in minor units.");
			return;
		}

		// Trailer arithmetic uses source values, before applying debit signs and currency scaling.
		_accountTotal += raw;
		if (_account == null || _date == null)
			return;

		if (Direction(Field(fields, 1)) is not { } sign)
		{
			_document.Report(ReadDiagnosticCode.UnsupportedTransactionType, line, $"Unsupported BAI2 detail code {Field(fields, 1)}.");
			return;
		}

		// An 88 may finish the structured fields of a detail before free-form text begins.
		var used = 0;
		if (continuations.Count != 0 && fields.Length < RequiredFields(fields))
		{
			var extended = new List<string>(fields);
			while (used < continuations.Count && extended.Count < RequiredFields(extended))
				extended.AddRange(continuations[used++].Text.Split(',', StringSplitOptions.TrimEntries));

			fields = [.. extended];
		}

		if (AfterFunds(fields, 3) is not { } index || index > fields.Length)
		{
			Malformed(line, "Invalid detail funds field.");
			return;
		}

		var date = _date.Value;
		if (fields[3] is "V")
		{
			if (ExportValues.CompactDate(fields[4]) is not { } valueDate)
			{
				_document.Report(ReadDiagnosticCode.InvalidDate, line, "Invalid value date.");
				return;
			}

			date = valueDate;
		}

		var memo = string.Join(',', fields.Skip(index + 2));
		if (continuations.Count > used)
			memo = string.Join("\n", continuations.Skip(used).Select(c => c.Text).Prepend(memo).Where(s => s.Length != 0));

		var movement = new CashMovement
		{
			Amount = sign * raw / _scale,
			Currency = _account.Currency,
			Number = Field(fields, index + 1),
			Memo = memo.Length == 0 ? null : memo,
		};
		_document.Transactions.Add(new()
		{
			AccountKey = _account.Key,
			Date = date,
			SourceTransactionId = Field(fields, index),
			Details = movement,
		});
	}

	private void CheckTrailer(string[] fields, int line, decimal total, int count, int? children = null)
	{
		// A blank zero account total occurs in bank exports. Group and file totals are required.
		var reported = Integer(Field(fields, 1) ?? (children == null ? "0" : null));
		if (reported != total || Integer(Field(fields, children == null ? 2 : 3)) != count
			|| (children != null && Integer(Field(fields, 2)) != children))
		{
			_document.Report(ReadDiagnosticCode.ControlTotalMismatch, line, $"Check BAI2 trailer {fields[0]} totals and counts.");
		}
	}

	private void Malformed(int line, string message) => _document.Report(ReadDiagnosticCode.MalformedRecord, line, message);

	private static string? Field(IReadOnlyList<string> fields, int index) =>
		index < fields.Count && fields[index].Length != 0 ? fields[index] : null;

	private static decimal? Integer(string? value) =>
		long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ? number : null;

	private static decimal RequiredFields(IReadOnlyList<string> fields) => Field(fields, 3) switch
	{
		"V" => 8,
		"S" => 9,
		"D" when Integer(Field(fields, 4)) is > 0 and var count => 7 + (2 * count),
		_ => 6,
	};

	private static int? AfterFunds(IReadOnlyList<string> fields, int index) => Field(fields, index) switch
	{
		null or "0" or "1" or "2" or "Z" => index + 1,
		"V" when index + 3 <= fields.Count => index + 3,
		"S" when Integer(Field(fields, index + 1)) != null && Integer(Field(fields, index + 2)) != null
			&& Integer(Field(fields, index + 3)) != null => index + 4,
		"D" when Integer(Field(fields, index + 1)) is > 0 and var count && count <= (fields.Count - index - 2) / 2
			&& Enumerable.Range(index + 2, 2 * (int)count).All(i => Integer(Field(fields, i)) != null) =>
			index + 2 + (2 * (int)count),
		_ => null,
	};

	private static decimal Scale(string currency) => currency switch
	{
		"BIF" or "CLP" or "DJF" or "GNF" or "ISK" or "JPY" or "KMF" or "KRW" or "PYG" or "RWF" or "UGX" or "UYI"
			or "VND" or "VUV" or "XAF" or "XOF" or "XPF" => 1m,
		"BHD" or "IQD" or "JOD" or "KWD" or "LYD" or "OMR" or "TND" => 1000m,
		"CLF" or "UYW" => 10000m,
		_ => 100m,
	};

	// Recognize monetary detail codes explicitly. Summary and bank-defined codes must not become cash flows.
	private static int? Direction(string? code) => code switch
	{
		"108" or "115" or "116" or "118" or "121" or "122" or "123" or "135" or "136" or "142" or "143" or "145"
			or "147" or "155" or "156" or "158" or "164" or "165" or "166" or "171" or "172" or "173" or "174"
			or "175" or "176" or "184" or "187" or "189" or "191" or "195" or "196" or "198" or "201" or "202"
			or "206" or "208" or "212" or "213" or "214" or "216" or "218" or "221" or "222" or "224" or "226"
			or "227" or "229" or "232" or "233" or "234" or "235" or "236" or "237" or "238" or "240" or "241"
			or "242" or "243" or "244" or "246" or "247" or "248" or "249" or "252" or "254" or "255" or "257"
			or "258" or "261" or "263" or "266" or "268" or "274" or "275" or "276" or "277" or "278" or "281"
			or "286" or "295" or "301" or "306" or "308" or "331" or "342" or "344" or "345" or "346" or "347"
			or "348" or "349" or "351" or "353" or "354" or "357" or "358" or "359" or "362" or "363" or "364"
			or "366" or "367" or "368" or "369" or "372" or "373" or "374" or "376" or "377" or "378" or "379"
			or "381" or "382" or "383" or "384" or "386" or "387" or "388" or "391" or "392" or "393" or "394"
			or "395" or "397" or "398" or "399" or "706" or "708" or "721" or "722" or "723" or "724" or "725"
			or "726" or "727" or "728" => 1,
		"408" or "409" or "415" or "421" or "422" or "423" or "435" or "445" or "447" or "451" or "452" or "455"
			or "458" or "462" or "464" or "466" or "468" or "469" or "472" or "474" or "475" or "476" or "477"
			or "479" or "481" or "484" or "485" or "487" or "489" or "491" or "493" or "495" or "496" or "498"
			or "501" or "502" or "506" or "508" or "512" or "513" or "514" or "516" or "518" or "522" or "524"
			or "526" or "527" or "529" or "531" or "533" or "535" or "538" or "540" or "541" or "542" or "543"
			or "544" or "546" or "547" or "548" or "549" or "552" or "554" or "555" or "557" or "558" or "561"
			or "563" or "564" or "566" or "567" or "568" or "574" or "575" or "577" or "578" or "581" or "595"
			or "597" or "616" or "622" or "627" or "629" or "631" or "633" or "634" or "641" or "644" or "651"
			or "654" or "656" or "657" or "658" or "659" or "661" or "662" or "663" or "664" or "666" or "667"
			or "668" or "669" or "672" or "673" or "674" or "676" or "677" or "678" or "679" or "681" or "682"
			or "683" or "684" or "686" or "687" or "688" or "691" or "692" or "693" or "694" or "695" or "696"
			or "697" or "698" or "699" => -1,
		_ => null,
	};
}
