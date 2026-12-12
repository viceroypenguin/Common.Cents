using System.Globalization;
using System.Xml.Linq;

namespace Common.Cents;

internal sealed class CamtReader
{
	private readonly DocumentBuilder _document = new(FinancialFormat.Camt);

	public FinancialDocument Read(XElement message, CancellationToken cancellationToken)
	{
		var section = message.Name.LocalName switch
		{
			"BkToCstmrAcctRpt" => "Rpt",
			"BkToCstmrDbtCdtNtfctn" => "Ntfctn",
			_ => "Stmt",
		};
		foreach (var statement in message.Elements(section))
		{
			cancellationToken.ThrowIfCancellationRequested();
			var source = statement.Element("Acct");
			if (source == null || AccountNumber(source) is not { } id)
			{
				_document.Report(ReadDiagnosticCode.MalformedRecord, statement.Line(), "Missing account identifier.");
				continue;
			}

			var institution = source.Element("Svcr")?.Element("FinInstnId");
			var bank = institution.Text("BICFI") ?? institution.Text("BIC");
			var account = new SourceAccount
			{
				Key = $"{bank}:{id}",
				Name = source.Text("Nm") ?? id,
				Kind = AccountKind.Bank,
				Currency = source.Text("Ccy"),
				SourceId = id,
				InstitutionId = bank,
			};
			_document.Accounts.TryAdd(account.Key, account);
			foreach (var balance in statement.Elements("Bal"))
				ReadBalance(balance, account);

			foreach (var entry in statement.Elements("Ntry"))
			{
				cancellationToken.ThrowIfCancellationRequested();
				ReadEntry(entry, account);
			}
		}

		if (_document.Accounts.Count == 0 && _document.Diagnostics.Count == 0)
			_document.Report(ReadDiagnosticCode.MalformedRecord, message.Line(), $"Missing {section}.");

		return _document.Build();
	}

	private static string? AccountNumber(XElement? source)
	{
		var identifier = source?.Element("Id");
		return identifier.Text("IBAN") ?? identifier?.Element("Othr").Text("Id");
	}

	private void ReadEntry(XElement entry, SourceAccount account)
	{
		var when = entry.Element("BookgDt") ?? entry.Element("ValDt");
		if (Date(when ?? entry) is not { } date || Amount(entry) is not { } amount)
			return;

		var status = entry.Element("Sts").Text("Cd") ?? entry.Text("Sts");
		var currency = (string?)entry.Element("Amt")?.Attribute("Ccy") ?? account.Currency;
		var items = entry.Elements("NtryDtls").Elements("TxDtls").ToArray();
		var item = items.Length == 1 ? items[0] : null;
		var reference = item?.Element("Refs");
		var id = entry.Text("AcctSvcrRef") ?? entry.Text("NtryRef") ?? reference.Text("AcctSvcrRef") ?? reference.Text("TxId");
		var credit = entry.Text("CdtDbtInd") is "CRDT";
		var movement = new CashMovement
		{
			Amount = amount,
			Currency = currency,
			Payee = Party(item, credit),
			Memo = Memo(item) ?? entry.Text("AddtlNtryInf"),
			Number = Link(item),
			Transfer = Transfer(item, credit),
			ClearingStatus = status switch
			{
				"PDNG" => ClearingStatus.Pending,
				"BOOK" => ClearingStatus.Cleared,
				_ => ClearingStatus.Unspecified,
			},
			IsReversal = entry.Text("RvslInd") is "true" or "1",
			Splits = items.Length > 1 ? Allocations(items, amount, currency, credit) : [],
		};
		_document.Transactions.Add(new()
		{
			AccountKey = account.Key,
			Date = date,
			SourceTransactionId = id,
			Details = movement,
		});
	}

	private SplitAllocation[] Allocations(XElement[] items, decimal total, string? currency, bool credit)
	{
		// A batch is one bank posting. Only expose its components if the reported amounts reconcile.
		var splits = new List<SplitAllocation>();
		var sum = 0m;
		foreach (var item in items)
		{
			var field = item.Element("Amt") ?? item.Element("AmtDtls")?.Element("TxAmt")?.Element("Amt");
			var direction = item.Text("CdtDbtInd") ?? (credit ? "CRDT" : "DBIT");
			if (Signed(field, direction) is not { } value
				|| ((string?)field?.Attribute("Ccy") is { } unit && !unit.Equals(currency, StringComparison.Ordinal)))
			{
				_document.Report(ReadDiagnosticCode.MalformedRecord, item.Line(), "Missing or incompatible batch amount.");
				return [];
			}

			try
			{
				sum += value;
			}
			catch (OverflowException)
			{
				_document.Report(ReadDiagnosticCode.InvalidNumber, item.Line(), "Batch total outside the decimal range.");
				return [];
			}

			var incoming = direction is "CRDT";
			splits.Add(new()
			{
				Amount = value,
				Transfer = Transfer(item, incoming),
				Memo = Memo(item) ?? Party(item, incoming),
			});
		}

		if (sum == total)
			return [.. splits];

		_document.Report(ReadDiagnosticCode.MalformedRecord, items[0].Line(), "Batch amounts do not match the entry.");
		return [];
	}

	private static string? Party(XElement? item, bool credit)
	{
		var party = item?.Element("RltdPties")?.Element(credit ? "Dbtr" : "Cdtr");
		return party.Text("Nm") ?? party?.Element("Pty").Text("Nm");
	}

	private static string? Memo(XElement? item)
	{
		var remittance = item?.Element("RmtInf");
		if (remittance?.Element("Ustrd") != null)
			return string.Join(" ", remittance.Elements("Ustrd").Select(e => e.Value.Trim()));

		return remittance?.Element("Strd")?.Element("CdtrRefInf").Text("Ref") ?? item.Text("AddtlTxInf");
	}

	private static string? Link(XElement? item) =>
		item?.Element("Refs").Text("EndToEndId") is { } id and not "NOTPROVIDED" ? id : null;

	private static TransferReference? Transfer(XElement? item, bool credit)
	{
		var account = AccountNumber(item?.Element("RltdPties")?.Element(credit ? "DbtrAcct" : "CdtrAcct"));
		var link = Link(item);
		return account == null && link == null ? null : new() { AccountName = account, LinkId = link };
	}

	private void ReadBalance(XElement balance, SourceAccount account)
	{
		var kind = balance.Element("Tp")?.Element("CdOrPrtry").Text("Cd") switch
		{
			"OPBD" => BalanceKind.OpeningLedger,
			"CLBD" or "ITBD" => BalanceKind.Ledger,
			"CLAV" or "ITAV" or "OPAV" => BalanceKind.Available,
			_ => (BalanceKind?)null,
		};
		if (kind == null)
		{
			_document.Report(ReadDiagnosticCode.UnsupportedSection, balance.Line(), "Unsupported balance type.");
			return;
		}

		if (Amount(balance) is { } value)
		{
			var date = balance.Element("Dt") is { } when ? Date(when) : null;
			var currency = (string?)balance.Element("Amt")?.Attribute("Ccy") ?? account.Currency;
			_document.Balances.Add(new()
			{
				AccountKey = account.Key,
				Date = date,
				Amount = value,
				Currency = currency,
				Kind = kind.Value,
			});
		}
	}

	private DateOnly? Date(XElement when)
	{
		var text = when.Text("Dt") ?? when.Text("DtTm");
		if (text is { Length: >= 10 } && (text.Length == 10 || text[10] == 'T')
			&& DateOnly.TryParseExact(text.AsSpan(0, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
		{
			return date;
		}

		_document.Report(ReadDiagnosticCode.InvalidDate, when.Line(), "Missing or invalid statement date.");
		return null;
	}

	private decimal? Amount(XElement entry)
	{
		var field = entry.Element("Amt");
		var value = Signed(field, entry.Text("CdtDbtInd"));
		if (value == null)
			_document.Report(ReadDiagnosticCode.InvalidNumber, (field ?? entry).Line(), "Missing or invalid amount or credit/debit indicator.");

		return value;
	}

	private static decimal? Signed(XElement? field, string? direction)
	{
		if (!decimal.TryParse(field?.Value.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount))
			return null;

		return direction switch { "DBIT" => -amount, "CRDT" => amount, _ => null };
	}
}
