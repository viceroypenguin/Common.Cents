using System.Globalization;
using System.Xml.Linq;

namespace Common.Cents;

internal sealed class CamtReader
{
	private readonly DocumentBuilder _document = new(FinancialFormat.Camt);
	private readonly Dictionary<string, string?> _ibans = [with(StringComparer.Ordinal)];

	public FinancialDocument Read(XElement message, CancellationToken cancellationToken)
	{
		var section = message.Name.LocalName switch
		{
			"BkToCstmrAcctRpt" => "Rpt",
			"BkToCstmrDbtCdtNtfctn" => "Ntfctn",
			_ => "Stmt",
		};
		var statements = new List<(XElement Statement, SourceAccount Account)>();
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
			statements.Add((statement, account));
			if (source.Element("Id").Text("IBAN") is { } iban
				&& !_ibans.TryAdd(iban, account.Key) && !string.Equals(_ibans[iban], account.Key, StringComparison.Ordinal))
			{
				_ibans[iban] = null;
			}
		}

		foreach (var (statement, account) in statements)
		{
			cancellationToken.ThrowIfCancellationRequested();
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
		var status = entry.Element("Sts").Text("Cd") ?? entry.Text("Sts");
		if (status is "INFO")
		{
			_document.Report(ReadDiagnosticCode.UnsupportedTransactionType, entry.Element("Sts")!.Line(),
				"Informational entry skipped because it is not a cash movement.");
			return;
		}

		var when = entry.Element("BookgDt") ?? entry.Element("ValDt");
		if (Date(when ?? entry) is not { } date || Amount(entry) is not { } amount)
			return;

		var currency = (string?)entry.Element("Amt")?.Attribute("Ccy") ?? account.Currency;
		var items = entry.Elements("NtryDtls").Elements("TxDtls").ToArray();
		var item = items.Length == 1 ? items[0] : null;
		var reference = item?.Element("Refs");
		var id = Reference(entry, "AcctSvcrRef") ?? Reference(entry, "NtryRef")
			?? Reference(reference, "AcctSvcrRef") ?? Reference(reference, "TxId");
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
				"PDNG" or "FUTR" => ClearingStatus.Pending,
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

	private static string? Reference(XElement? source, string field) =>
		source.Text(field) is { } id and not ("NOTPROVIDED" or "NONREF") ? id : null;

	private static string? Link(XElement? item) => Reference(item?.Element("Refs"), "EndToEndId");

	private TransferReference? Transfer(XElement? item, bool credit)
	{
		var party = item?.Element("RltdPties")?.Element(credit ? "DbtrAcct" : "CdtrAcct");
		var account = AccountNumber(party);
		var link = Link(item);
		var key = party?.Element("Id").Text("IBAN") is { } iban ? _ibans.GetValueOrDefault(iban) : null;
		return account == null && link == null ? null : new() { AccountKey = key, AccountName = account, LinkId = link };
	}

	private void ReadBalance(XElement balance, SourceAccount account)
	{
		var kind = balance.Element("Tp")?.Element("CdOrPrtry").Text("Cd") switch
		{
			"OPBD" => BalanceKind.OpeningLedger,
			"CLBD" or "ITBD" or "PRCD" => BalanceKind.Ledger,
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
		var day = when.Text("Dt");
		if (DateTimeOffset.TryParseExact(day ?? when.Text("DtTm"),
			day != null ? "yyyy-MM-ddK" : "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK",
			CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var timestamp))
		{
			// Preserve the date where the bank posted the entry, even across a UTC day boundary.
			return DateOnly.FromDateTime(timestamp.DateTime);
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
