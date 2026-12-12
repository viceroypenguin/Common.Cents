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
		var statements = new List<(XElement Statement, SourceAccount Account)>();
		foreach (var element in root.Descendants())
		{
			cancellationToken.ThrowIfCancellationRequested();
			switch (element.Name.LocalName)
			{
				case "STATUS" when element.Text("CODE") is { } code and not "0":
					_document.Report(ReadDiagnosticCode.StatementError, element.Line(), $"OFX status {code}.");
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
		if (from == null || Identity(from) is not { } identity)
		{
			Malformed(from ?? statement, "Missing statement account identifier.");
			return null;
		}

		var currency = statement.Text("CURDEF");
		if (_accounts.TryGetValue(identity, out var existing))
			return existing with { Currency = currency ?? existing.Currency };

		var key = string.Create(CultureInfo.InvariantCulture, $"account-{_accounts.Count + 1}");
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

	private static AccountId? Identity(XElement account)
	{
		if (account.Text("ACCTID") is not { } id)
			return null;

		var kind = account.Name.LocalName switch
		{
			"CCACCTFROM" or "CCACCTTO" => AccountKind.CreditCard,
			"INVACCTFROM" or "INVACCTTO" => AccountKind.Investment,
			_ => AccountKind.Bank,
		};
		return new()
		{
			Kind = kind,
			Id = id,
			Institution = account.Text("BANKID") ?? account.Text("BROKERID"),
			Branch = account.Text("BRANCHID"),
			Type = account.Text("ACCTTYPE"),
		};
	}

	private TransferReference? Transfer(XElement transaction, string? linkId)
	{
		var destination = transaction.Element("BANKACCTTO") ?? transaction.Element("CCACCTTO")
			?? transaction.Element("INVACCTTO") ?? transaction.Element("INVACCTFROM");
		if (destination == null || Identity(destination) is not { } identity)
			return linkId == null ? null : new() { LinkId = linkId };

		_accounts.TryGetValue(identity, out var account);
		return new()
		{
			AccountKey = account?.Key,
			AccountName = identity.Id,
			LinkId = linkId,
			InstitutionId = identity.Institution,
		};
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

	private void ReadCash(XElement entry, SourceAccount account)
	{
		if (Date(entry, "DTPOSTED") is not { } date || Number(entry, "TRNAMT") is not { } amount)
			return;

		var link = entry.Text("TRNTYPE") is "XFER" ? entry.Text("SRVRTID") ?? entry.Text("REFNUM") : null;
		var movement = new CashMovement
		{
			Amount = amount,
			Payee = entry.Text("NAME") ?? entry.Element("PAYEE").Text("NAME"),
			Memo = entry.Text("MEMO"),
			Number = entry.Text("CHECKNUM") ?? entry.Text("REFNUM"),
			Currency = Currency(entry, account.Currency),
			Transfer = Transfer(entry, link),
		};
		_document.Transactions.Add(new()
		{
			AccountKey = account.Key,
			Date = date,
			SourceTransactionId = entry.Text("FITID"),
			Details = movement,
		});
	}

	private static string? Currency(XElement entry, string? fallback) => entry.Element("CURRENCY").Text("CURSYM") ?? fallback;
}
