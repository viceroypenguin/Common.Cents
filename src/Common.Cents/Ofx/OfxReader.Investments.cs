using System.Xml.Linq;

namespace Common.Cents.Ofx;

internal sealed partial class OfxReader
{
	private void ReadInvestment(XElement entry, SourceAccount account)
	{
		var action = entry.Name.LocalName;
		if (action is "DTSTART" or "DTEND")
			return;

		if (action is "INVBANKTRAN")
		{
			if (entry.Element("STMTTRN") is { } cash)
				ReadCash(cash, account);
			else
				Malformed(entry, "Missing investment bank transaction.");

			return;
		}

		if (action is not ("BUYSTOCK" or "BUYMF" or "BUYDEBT" or "BUYOPT" or "BUYOTHER"
			or "SELLSTOCK" or "SELLMF" or "SELLDEBT" or "SELLOPT" or "SELLOTHER"
			or "INCOME" or "REINVEST" or "RETOFCAP" or "TRANSFER" or "SPLIT"))
		{
			_document.Report(ReadDiagnosticCode.UnsupportedInvestmentAction, entry.Line(),
				$"Unsupported investment action {action}.");
			return;
		}

		var body = entry.Element("INVBUY") ?? entry.Element("INVSELL") ?? entry;
		if (body.Element("INVTRAN") is not { } transaction)
		{
			Malformed(body, "Missing investment transaction.");
			return;
		}

		if (IsCorrection(transaction) || Date(transaction, "DTTRADE") is not { } date || SecurityKey(body) is not { } key)
			return;

		TransactionDetails? details = action switch
		{
			"SPLIT" => ReadSplit(body, key),
			"TRANSFER" => ReadShares(body, key),
			"INCOME" or "REINVEST" or "RETOFCAP" => ReadIncome(body, key, action),
			_ => ReadTrade(body, key, action.StartsWith("BUY", StringComparison.Ordinal)),
		};
		if (details == null)
			return;

		var link = transaction.Text("RELFITID") ?? body.Text("RELFITID") ?? entry.Text("RELFITID")
			?? (action is "TRANSFER" ? transaction.Text("SRVRTID") : null);
		details = details with
		{
			Currency = Currency(body, account.Currency),
			Memo = transaction.Text("MEMO") ?? body.Text("MEMO"),
			Transfer = Transfer(entry, link),
		};
		_document.Transactions.Add(new()
		{
			AccountKey = account.Key,
			Date = date,
			SourceTransactionId = TransactionId(transaction),
			Details = details,
		});
	}

	private InvestmentTrade? ReadTrade(XElement entry, string key, bool purchase)
	{
		if (Number(entry, "UNITS") is not { } units || Number(entry, "TOTAL") is not { } amount)
			return null;

		return new()
		{
			SecurityKey = key,
			Quantity = purchase ? Math.Abs(units) : -Math.Abs(units),
			Amount = amount,
			UnitPrice = Number(entry, "UNITPRICE", required: false),
			Commission = Number(entry, "COMMISSION", required: false),
			Fees = Number(entry, "FEES", required: false),
		};
	}

	private Dividend? ReadIncome(XElement entry, string key, string action)
	{
		if (Number(entry, "TOTAL") is not { } amount)
			return null;

		var kind = action is "RETOFCAP" ? IncomeKind.ReturnOfCapital : entry.Text("INCOMETYPE") switch
		{
			"DIV" => IncomeKind.Dividend,
			"INT" or "INTEREST" => IncomeKind.Interest,
			"CGLONG" or "CGSHORT" => IncomeKind.CapitalGain,
			_ => IncomeKind.Other,
		};
		if (action is not "REINVEST")
			return new() { SecurityKey = key, Amount = amount, Kind = kind };

		if (Number(entry, "UNITS") is not { } units)
			return null;

		return new()
		{
			SecurityKey = key,
			Amount = amount,
			Kind = kind,
			ReinvestedQuantity = units,
			UnitPrice = Number(entry, "UNITPRICE", required: false),
		};
	}

	private ShareTransfer? ReadShares(XElement entry, string key)
	{
		if (Number(entry, "UNITS") is not { } units)
			return null;

		if (entry.Text("TFERACTION") is not ("IN" or "OUT"))
		{
			Malformed(entry, "Missing or unknown share transfer direction.");
			return null;
		}

		return new()
		{
			SecurityKey = key,
			Quantity = entry.Text("TFERACTION") is "IN" ? Math.Abs(units) : -Math.Abs(units),
		};
	}

	private StockSplit? ReadSplit(XElement entry, string key)
	{
		if (Number(entry, "NUMERATOR") is not { } numerator || Number(entry, "DENOMINATOR") is not { } denominator)
			return null;

		if (numerator <= 0 || denominator <= 0)
		{
			Malformed(entry, "A stock split must have a positive numerator and denominator.");
			return null;
		}

		var split = new StockSplit
		{
			SecurityKey = key,
			Numerator = numerator,
			Denominator = denominator,
			OldQuantity = Number(entry, "OLDUNITS", required: false),
			NewQuantity = Number(entry, "NEWUNITS", required: false),
			CashInLieu = Number(entry, "FRACCASH", required: false),
		};
		try
		{
			if (split.Ratio > 0)
				return split;
		}
		catch (OverflowException)
		{
			// The individual quantities fit in a decimal but their ratio does not.
		}

		Malformed(entry, "Stock split ratio is outside the decimal range.");
		return null;
	}
}
