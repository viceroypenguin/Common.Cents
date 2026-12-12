namespace Common.Cents.Qif;

internal sealed partial class QifReader
{
	private void ReadTransaction()
	{
		if (Date(Get('D')) is not { } date)
			return;

		var details = _section == Section.Investment ? ReadInvestment() : ReadCash();
		if (details == null)
			return;

		var (category, transfer) = Destination(Get('L')?.Value);
		details = details with
		{
			Payee = Get('P')?.Value,
			Memo = Get('M')?.Value,
			Number = _section == Section.Cash ? Get('N')?.Value : null,
			CategoryKey = category,
			Transfer = transfer,
			ClearingStatus = Get('C')?.Value switch
			{
				"c" or "C" or "*" => ClearingStatus.Cleared,
				"R" or "X" or "x" => ClearingStatus.Reconciled,
				_ => ClearingStatus.Unspecified,
			},
		};
		_document.Transactions.Add(new() { AccountKey = _account, Date = date, Details = details });
	}

	private CashMovement? ReadCash()
	{
		if (Number(Get('T') ?? Get('U')) is not { } amount)
			return null;

		var splits = new List<SplitAllocation>();
		for (var i = 0; i < _fields.Count; i++)
		{
			if (_fields[i].Code != 'S')
				continue;

			var start = _fields[i];
			Field? value = null;
			string? memo = null;
			while (i + 1 < _fields.Count && _fields[i + 1].Code != 'S')
			{
				var field = _fields[++i];
				if (field.Code == 'E')
					memo = field.Value;
				else if (field.Code == '$')
					value = field;
			}

			if (value == null)
			{
				Malformed(start.Line, "Missing split amount.");
				return null;
			}

			if (Number(value) is not { } splitAmount)
				return null;

			var (category, transfer) = Destination(start.Value);
			splits.Add(new()
			{
				Amount = splitAmount,
				CategoryKey = category,
				Transfer = transfer,
				Memo = memo,
			});
		}

		return new() { Amount = amount, Splits = splits.AsReadOnly() };
	}

	private (string? Category, TransferReference? Transfer) Destination(string? text)
	{
		if (string.IsNullOrWhiteSpace(text))
			return (null, null);

		// Investment records can supply both a category and a transfer, separated by '|'.
		string? category = null;
		TransferReference? transfer = null;
		foreach (var part in text.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
		{
			if (part[0] == '[' && part.IndexOf(']', StringComparison.Ordinal) is > 1 and var end)
				transfer = new() { AccountName = part[1..end] };
			else if (part.Split('/', 2)[0] is { Length: > 0 } name)
			{
				category = name;
				_document.Categories.TryAdd(name, new() { Key = name, Name = name });
			}
		}

		return (category, transfer);
	}

	private void ResolveTransfers(CancellationToken cancellationToken)
	{
		// Only link exact, declared destinations. Preserve every reported side in source order.
		for (var i = 0; i < _document.Transactions.Count; i++)
		{
			cancellationToken.ThrowIfCancellationRequested();
			var transaction = _document.Transactions[i];
			var details = transaction.Details;
			if (details is CashMovement cash && cash.Splits.Any(s => s.Transfer != null))
			{
				details = cash with
				{
					Splits = [.. cash.Splits.Select(s => s with { Transfer = Resolve(s.Transfer) })],
				};
			}

			if (details.Transfer != null)
				details = details with { Transfer = Resolve(details.Transfer) };

			if (!ReferenceEquals(details, transaction.Details))
				_document.Transactions[i] = transaction with { Details = details };
		}
	}

	private TransferReference? Resolve(TransferReference? transfer) =>
		transfer?.AccountName is { } name && _document.Accounts.TryGetValue(name, out var account)
			? transfer with { AccountKey = account.Key }
			: transfer;
}
