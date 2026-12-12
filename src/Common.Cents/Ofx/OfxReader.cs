using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Common.Cents.Ofx;

internal sealed partial class OfxReader
{
	private readonly DocumentBuilder _document = new(FinancialFormat.Ofx);
	private readonly Dictionary<AccountId, SourceAccount> _accounts = [];

	private readonly record struct AccountId
	{
		public required AccountKind Kind { get; init; }

		public required string Id { get; init; }

		public string? Institution { get; init; }

		public string? Branch { get; init; }

		public string? Type { get; init; }
	}

	public async Task<FinancialDocument> ReadAsync(string text, int firstLine, CancellationToken cancellationToken)
	{
		XElement root;
		try
		{
			root = await OfxXml.LoadAsync(text, firstLine, cancellationToken).ConfigureAwait(false);
		}
		catch (XmlException ex)
		{
			_document.Report(ReadDiagnosticCode.MalformedRecord, Math.Max(ex.LineNumber, firstLine), "Malformed OFX document.");
			return _document.Build();
		}

		if (root.Name != "OFX")
		{
			return new()
			{
				Format = FinancialFormat.Unknown,
				Diagnostics =
				[
					new()
					{
						Code = ReadDiagnosticCode.UnsupportedFormat,
						Line = root.Line(),
						Message = "Expected an OFX document.",
					},
				],
			};
		}

		// Register every account before resolving transfers. Statements may share an account or a FITID.
		var failed = new HashSet<XElement>();
		foreach (var status in root.Descendants("STATUS"))
		{
			cancellationToken.ThrowIfCancellationRequested();
			if (status.Text("CODE") is not { } code || code is "0")
				continue;

			_document.Report(ReadDiagnosticCode.StatementError, status.Line(), $"OFX status {code}.");
			if (status.Text("SEVERITY") is not ("WARN" or "INFO") && status.Parent is { } response)
				failed.Add(response.Name == "SONRS" ? root : response);
		}

		var statements = new List<(XElement Statement, SourceAccount Account)>();
		foreach (var element in root.Descendants())
		{
			cancellationToken.ThrowIfCancellationRequested();
			switch (element.Name.LocalName)
			{
				case "SECINFO" or "STMTRS" or "CCSTMTRS" or "INVSTMTRS"
					when failed.Count != 0 && element.AncestorsAndSelf().Any(failed.Contains):
					break;
				case "SECINFO":
					ReadSecurity(element);
					break;
				case "STMTRS" or "CCSTMTRS" or "INVSTMTRS":
					if (RegisterAccount(element) is { } account)
						statements.Add((element, account));

					break;
				default:
					break;
			}
		}

		if (statements.Count == 0 && _document.Securities.Count == 0 && _document.Diagnostics.Count == 0)
			Malformed(root, "No supported statements or securities were found.");

		foreach (var (statement, account) in statements)
		{
			cancellationToken.ThrowIfCancellationRequested();
			ReadStatement(statement, account, cancellationToken);
		}

		return _document.Build();
	}

	private SourceAccount? RegisterAccount(XElement statement)
	{
		var from = statement.Element("BANKACCTFROM") ?? statement.Element("CCACCTFROM") ?? statement.Element("INVACCTFROM");
		var currency = statement.Text("CURDEF");
		var key = string.Create(CultureInfo.InvariantCulture, $"account-{_document.Accounts.Count + 1}");
		if (from == null)
		{
			Malformed(statement, "Missing statement account identifier.");
			return null;
		}

		if (from.Text("ACCTID") is not { } id)
		{
			// Some QBO exporters leave ACCTID blank. Never merge these statements by bank alone.
			Malformed(from.Element("ACCTID") ?? from, "Missing account ID. Assign the statement before importing.");
			var unidentified = new SourceAccount
			{
				Key = key,
				Name = from.Text("ACCTNAME") ?? "Unidentified account",
				Kind = Kind(from),
				Currency = currency,
				InstitutionId = from.Text("BANKID") ?? from.Text("BROKERID"),
			};
			_document.Accounts.Add(key, unidentified);
			return unidentified;
		}

		var identity = Identity(from, id);
		if (_accounts.TryGetValue(identity, out var existing))
		{
			if (existing.Currency == null && currency != null)
			{
				existing = existing with { Currency = currency };
				_accounts[identity] = existing;
				_document.Accounts[existing.Key] = existing;
			}

			return existing with { Currency = currency ?? existing.Currency };
		}

		var account = new SourceAccount
		{
			Key = key,
			Name = from.Text("ACCTNAME") ?? identity.Id,
			Kind = identity.Kind,
			Currency = currency,
			SourceId = identity.Id,
			InstitutionId = identity.Institution,
		};
		_accounts.Add(identity, account);
		_document.Accounts.Add(key, account);
		return account;
	}

	private static AccountKind Kind(XElement account) =>
		account.Name.LocalName switch
		{
			"CCACCTFROM" or "CCACCTTO" => AccountKind.CreditCard,
			"INVACCTFROM" or "INVACCTTO" => AccountKind.Investment,
			_ => AccountKind.Bank,
		};

	private static AccountId Identity(XElement account, string id) =>
		new()
		{
			Kind = Kind(account),
			Id = id,
			Institution = account.Text("BANKID") ?? account.Text("BROKERID"),
			Branch = account.Text("BRANCHID"),
			Type = account.Text("ACCTTYPE"),
		};

	private TransferReference? Transfer(XElement transaction, string? linkId)
	{
		var destination = transaction.Element("BANKACCTTO") ?? transaction.Element("CCACCTTO")
			?? transaction.Element("INVACCTTO") ?? transaction.Element("INVACCTFROM");
		if (destination == null || destination.Text("ACCTID") is not { } id)
			return linkId == null ? null : new() { LinkId = linkId };

		var identity = Identity(destination, id);
		return new()
		{
			AccountKey = DestinationKey(identity),
			AccountName = identity.Id,
			LinkId = linkId,
			InstitutionId = identity.Institution,
		};
	}

	private string? DestinationKey(AccountId destination)
	{
		// Branch and account type can be omitted on a transfer. Never pick between multiple matches.
		if (destination.Branch != null && destination.Type != null)
			return _accounts.GetValueOrDefault(destination)?.Key;

		string? key = null;
		foreach (var (identity, account) in _accounts)
		{
			if (identity != destination with { Branch = destination.Branch ?? identity.Branch, Type = destination.Type ?? identity.Type })
			{
				continue;
			}

			if (key != null)
				return null;

			key = account.Key;
		}

		return key;
	}

	private void ReadStatement(XElement statement, SourceAccount account, CancellationToken cancellationToken)
	{
		foreach (var list in statement.Elements())
		{
			switch (list.Name.LocalName)
			{
				case "BANKTRANLIST":
					foreach (var entry in list.Elements("STMTTRN"))
					{
						cancellationToken.ThrowIfCancellationRequested();
						ReadCash(entry, account);
					}

					break;
				case "INVTRANLIST":
					foreach (var entry in list.Elements())
					{
						cancellationToken.ThrowIfCancellationRequested();
						ReadInvestment(entry, account);
					}

					break;
				case "LEDGERBAL" or "AVAILBAL":
					var kind = list.Name == "LEDGERBAL" ? BalanceKind.Ledger : BalanceKind.Available;
					ReadBalance(list, "BALAMT", list, account, kind);
					break;
				case "INVBAL":
					if (list.Element("AVAILCASH") != null)
						ReadBalance(list, "AVAILCASH", statement, account, BalanceKind.AvailableCash);

					if (list.Element("MKTVAL") != null)
						ReadBalance(list, "MKTVAL", statement, account, BalanceKind.MarketValue);

					break;
				case "INVPOSLIST":
					foreach (var position in list.Descendants("INVPOS"))
					{
						cancellationToken.ThrowIfCancellationRequested();
						if (SecurityKey(position) is { } security)
							ReadPrice(position, security, "DTPRICEASOF", account.Currency);
					}

					break;
				default:
					break;
			}
		}
	}

	private void ReadBalance(XElement balance, string field, XElement asOf, SourceAccount account, BalanceKind kind)
	{
		if (Number(balance, field) is not { } amount)
			return;

		var date = asOf.Element("DTASOF") == null ? null : Date(asOf, "DTASOF");
		_document.Balances.Add(new()
		{
			AccountKey = account.Key,
			Date = date,
			Amount = amount,
			Currency = Currency(balance, account.Currency),
			Kind = kind,
		});
	}

	private string? TransactionId(XElement entry)
	{
		var id = entry.Text("FITID");
		if (id == null)
			Malformed(entry.Element("FITID") ?? entry, "Missing transaction identifier.");

		return id;
	}

	private bool IsCorrection(XElement entry)
	{
		if ((entry.Element("CORRECTFITID") ?? entry.Element("CORRECTACTION")) is not { } correction)
			return false;

		_document.Report(ReadDiagnosticCode.UnsupportedTransactionType, correction.Line(),
			"OFX correction requires the original transaction. Skipped this instruction.");
		return true;
	}

	private void ReadCash(XElement entry, SourceAccount account)
	{
		if (IsCorrection(entry) || Date(entry, "DTPOSTED") is not { } date || Number(entry, "TRNAMT") is not { } amount)
			return;

		var link = entry.Text("TRNTYPE") is "XFER" ? entry.Text("SRVRTID") ?? entry.Text("REFNUM") : null;
		var movement = new CashMovement
		{
			Amount = amount,
			Payee = entry.Text("NAME") ?? entry.Element("PAYEE").Text("NAME"),
			Memo = entry.Text("MEMO"),
			Number = entry.Text("CHECKNUM") ?? entry.Text("REFNUM"),
			Currency = Currency(entry, account.Currency),
			Transfer = Transfer(entry, entry.Text("RELFITID") ?? link),
		};
		_document.Transactions.Add(new()
		{
			AccountKey = account.Key,
			Date = date,
			SourceTransactionId = TransactionId(entry),
			Details = movement,
		});
	}

	private static string? Currency(XElement entry, string? fallback) => entry.Element("CURRENCY").Text("CURSYM") ?? fallback;
}
