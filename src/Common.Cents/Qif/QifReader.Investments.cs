namespace Common.Cents.Qif;

internal sealed partial class QifReader
{
	private TransactionDetails? ReadInvestment()
	{
		var action = Get('N');
		if (action?.Value is not { } name)
		{
			Malformed(_fields[0].Line, "Missing investment action.");
			return null;
		}

		var code = name.ToUpperInvariant();
		var total = Get('T') ?? Get('U') ?? Get('$');
		if (code is "CASH" or "XIN" or "XOUT" or "CONTRIBX" or "WITHDRWX" or "WITHDRW" or "DEPOSIT")
		{
			if (Number(total) is not { } cash)
				return null;

			var amount = code switch
			{
				"XOUT" or "WITHDRWX" or "WITHDRW" => -Math.Abs(cash),
				"XIN" or "CONTRIBX" or "DEPOSIT" => Math.Abs(cash),
				_ => cash,
			};
			return new CashMovement { Amount = amount };
		}

		var security = Get('Y')?.Value;
		var details = code switch
		{
			"STKSPLIT" => ReadSplit(security),
			"BUY" or "BUYX" => ReadTrade(security, total, purchase: true),
			"SELL" or "SELLX" => ReadTrade(security, total, purchase: false),
			"SHRSIN" or "SHRSOUT" => ReadShares(security, incoming: code is "SHRSIN"),
			"DIV" or "DIVX" or "REINVDIV" => ReadIncome(security, total, IncomeKind.Dividend, code is "REINVDIV"),
			"INTINC" or "INTINCX" or "REINVINT" => ReadIncome(security, total, IncomeKind.Interest, code is "REINVINT"),
			"MISCINC" or "MISCINCX" => ReadIncome(security, total, IncomeKind.Other, reinvest: false),
			"RTRNCAP" or "RTRNCAPX" => ReadIncome(security, total, IncomeKind.ReturnOfCapital, reinvest: false),
			"CGLONG" or "CGSHORT" or "CGMID" or "CGLONGX" or "CGSHORTX" or "CGMIDX"
				or "REINVLG" or "REINVSH" or "REINVMD" =>
				ReadIncome(security, total, IncomeKind.CapitalGain, code.StartsWith("REINV", StringComparison.Ordinal)),
			_ => Unsupported(action),
		};

		if (details != null && security != null)
			_document.Securities.TryAdd(security, new() { Key = security, Name = security });

		return details;
	}

	private TransactionDetails? Unsupported(Field action)
	{
		_document.Report(ReadDiagnosticCode.UnsupportedInvestmentAction, action.Line,
			$"Unsupported investment action {action.Value}.");
		return null;
	}

	private (string Security, decimal Quantity)? Position(string? security)
	{
		if (security == null)
		{
			Malformed(_fields[0].Line, "Missing security name.");
			return null;
		}

		return Number(Get('Q')) is { } quantity ? (security, quantity) : null;
	}

	private StockSplit? ReadSplit(string? security)
	{
		if (Position(security) is not { } position)
			return null;

		// Quicken encodes the multiplier in tenths. Q20 is a 2-for-1 split.
		if (position.Quantity / 10m <= 0)
		{
			Malformed(Get('Q')!.Line, "A stock split must have a positive ratio.");
			return null;
		}

		return new()
		{
			SecurityKey = position.Security,
			Numerator = position.Quantity,
			Denominator = 10m,
		};
	}

	private InvestmentTrade? ReadTrade(string? security, Field? total, bool purchase)
	{
		if (Position(security) is not { } position || Number(total) is not { } amount)
			return null;

		return new()
		{
			SecurityKey = position.Security,
			Quantity = purchase ? Math.Abs(position.Quantity) : -Math.Abs(position.Quantity),
			Amount = purchase ? -Math.Abs(amount) : Math.Abs(amount),
			UnitPrice = Number(Get('I'), required: false),
			Commission = Number(Get('O'), required: false),
		};
	}

	private ShareTransfer? ReadShares(string? security, bool incoming)
	{
		if (incoming && security != null
			&& Get('M') is { Value: { } memo } memoField
			&& (NormalizeMemo(memo) is "0 SHARES ADDED TO ACCOUNT" or "0 SHARES ADDED TO THE ACCOUNT")
			&& HasOnlyUnpricedInvestmentFields()
			&& (Get('Q')?.Value is not { } quantity || ParseAmount(quantity) == 0m))
		{
			_document.Report(ReadDiagnosticCode.QifZeroShareAddition, memoField.Line,
				"Skipped a share addition whose memo reported zero shares.", ReadDiagnosticSeverity.Warning);
			return null;
		}

		if (Position(security) is not { } position)
			return null;

		return new()
		{
			SecurityKey = position.Security,
			Quantity = incoming ? Math.Abs(position.Quantity) : -Math.Abs(position.Quantity),
		};
	}

	private Dividend? ReadIncome(string? security, Field? total, IncomeKind kind, bool reinvest)
	{
		if (Number(total) is not { } amount)
			return null;

		if (!reinvest)
			return new() { SecurityKey = security, Amount = amount, Kind = kind };

		if (Position(security) is not { } position)
			return null;

		return new()
		{
			SecurityKey = position.Security,
			Amount = amount,
			Kind = kind,
			ReinvestedQuantity = position.Quantity,
			UnitPrice = Number(Get('I'), required: false),
		};
	}
}
