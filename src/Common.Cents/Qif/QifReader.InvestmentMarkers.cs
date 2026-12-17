namespace Common.Cents.Qif;

internal sealed partial class QifReader
{
	private sealed record NameChange
	{
		public required int Line { get; init; }

		public required DateOnly Date { get; init; }

		public required string Security { get; init; }

		public required decimal Quantity { get; init; }

		public required bool IsPurchase { get; init; }

		public required bool IsFrom { get; init; }
	}

	private NameChange? _pendingNameChange;

	private bool TryReadNameChange(string? action)
	{
		var isPurchase = string.Equals(action, "Buy", StringComparison.OrdinalIgnoreCase);
		if ((!isPurchase && !string.Equals(action, "Sell", StringComparison.OrdinalIgnoreCase)) || Get('M')?.Value is not { } memo)
			return false;

		var marker = NormalizeMemo(memo);
		if (marker is not ("NAME CHANGED N/C FROM" or "NAME CHANGED N/C TO")
			|| !HasOnlyUnpricedInvestmentFields()
			|| Get('D')?.Value is not { } dateText || ParseDate(dateText, out _) is not { } date
			|| Get('Y')?.Value is not { } security
			|| Get('Q')?.Value is not { } quantityText || ParseAmount(quantityText) is not { } quantity || quantity == 0m)
		{
			return false;
		}

		var isFrom = marker is "NAME CHANGED N/C FROM";
		quantity = Math.Abs(quantity);
		if (_pendingNameChange is { } previous
			&& previous.Date == date && previous.Quantity == quantity
			&& previous.IsPurchase != isPurchase && previous.IsFrom != isFrom
			&& !previous.Security.Equals(security, StringComparison.OrdinalIgnoreCase))
		{
			_pendingNameChange = null;
		}
		else
		{
			ReportUnpairedNameChange();
			_pendingNameChange = new()
			{
				Line = _fields[0].Line,
				Date = date,
				Security = security,
				Quantity = quantity,
				IsPurchase = isPurchase,
				IsFrom = isFrom,
			};
		}

		return true;
	}

	private void ReportUnpairedNameChange()
	{
		if (_pendingNameChange is not { } pending)
			return;

		_pendingNameChange = null;
		Malformed(pending.Line, "Missing amount or quantity.");
	}

	private bool HasOnlyUnpricedInvestmentFields()
	{
		var codes = new HashSet<char>();
		return _fields.All(f => (f.Code is 'D' or 'N' or 'Y' or 'Q' or 'C' or 'M') && codes.Add(f.Code));
	}

	private static string NormalizeMemo(string memo) =>
		string.Join(' ', memo.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
}
