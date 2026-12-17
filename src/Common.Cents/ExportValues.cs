using System.Globalization;

namespace Common.Cents;

internal static class ExportValues
{
	private static readonly NumberFormatInfo DecimalComma = new()
	{
		NumberDecimalSeparator = ",",
		NumberGroupSeparator = ".",
	};

	public static decimal? Number(string text, bool decimalComma)
	{
		var info = decimalComma ? DecimalComma : NumberFormatInfo.InvariantInfo;
		var groups = text.TrimStart('+', '-').Split(info.NumberDecimalSeparator)[0].Split(info.NumberGroupSeparator);
		// Decimal.TryParse accepts "1,25" as 125 with a decimal point. Require complete groups.
		if (groups.Length > 1 && (groups[0].Length is < 1 or > 3 || groups.Skip(1).Any(g => g.Length != 3)))
			return null;

		const NumberStyles Styles = NumberStyles.AllowLeadingSign | NumberStyles.AllowThousands | NumberStyles.AllowDecimalPoint;
		return decimal.TryParse(text, Styles, info, out var value) ? value : null;
	}

	public static decimal? AccountingNumber(string? text, bool decimalComma)
	{
		if (text == null)
			return null;

		if (text is ['(', .., ')'])
			return text[1] is '-' or '+' ? null : -Number(text[1..^1], decimalComma);

		return Number(text, decimalComma);
	}

	public static decimal? Price(string text, bool decimalComma)
	{
		if (!text.Contains('/', StringComparison.Ordinal))
			return Number(text, decimalComma);

		var fraction = text.Split('/', StringSplitOptions.TrimEntries);
		var parts = fraction[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
		if (fraction.Length != 2 || parts.Length is not (1 or 2)
			|| Number(parts[^1], decimalComma) is not { } numerator || numerator < 0m
			|| Number(fraction[1], decimalComma) is not { } denominator || denominator <= 0m)
		{
			return null;
		}

		var whole = parts.Length == 2 ? Number(parts[0], decimalComma) : 0m;
		try
		{
			return whole + (whole < 0 ? -numerator : numerator) / denominator;
		}
		catch (OverflowException)
		{
			return null;
		}
	}

	// YYMMDD in statement formats. Avoid the host calendar's configurable two-digit year window.
	public static DateOnly? CompactDate(string text)
	{
		if (text.Length != 6 || !text.All(char.IsAsciiDigit))
			return null;

		var full = (text[0] < '5' ? "20" : "19") + text;
		return DateOnly.TryParseExact(full, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
	}

	public static DateOnly? Date(string text, DateComponentOrder order, out bool ambiguous, bool qif = false)
	{
		ambiguous = false;
		var parts = text.Split(['/', '\'', '-', '.'], 3, StringSplitOptions.TrimEntries);
		if (parts.Length != 3)
			return null;

		// Some bank exports append the payee directly after a three-digit year since 1900.
		if (qif && parts[2].Length > 3 && parts[2][0] is '0' or '1' && char.IsLetter(parts[2][3]))
			parts[2] = parts[2][..3];

		if (parts.Any(p => p.Length is 0 or > 4 || !p.All(char.IsAsciiDigit)))
			return null;

		var first = int.Parse(parts[0], CultureInfo.InvariantCulture);
		var second = int.Parse(parts[1], CultureInfo.InvariantCulture);
		var third = int.Parse(parts[2], CultureInfo.InvariantCulture);
		if (parts[0].Length == 4)
			order = DateComponentOrder.YearMonthDay;
		else if (order == DateComponentOrder.Auto)
		{
			if (first != second && first is >= 1 and <= 12 && second is >= 1 and <= 12)
			{
				ambiguous = true;
				return null;
			}

			order = first > 12 ? DateComponentOrder.DayMonthYear : DateComponentOrder.MonthDayYear;
		}

		var (year, month, day) = order switch
		{
			DateComponentOrder.YearMonthDay => (first, second, third),
			DateComponentOrder.DayMonthYear => (third, second, first),
			DateComponentOrder.MonthDayYear => (third, first, second),
			DateComponentOrder.Auto => throw new InvalidOperationException("Unresolved date order."),
			_ => throw new ArgumentOutOfRangeException(nameof(order)),
		};
		var yearLength = parts[order == DateComponentOrder.YearMonthDay ? 0 : 2].Length;
		if (yearLength <= 2)
			year += text.Contains('\'', StringComparison.Ordinal) || year < 50 ? 2000 : 1900;
		else if (!qif && yearLength == 3)
			return null;
		else if (yearLength == 3)
			year += 1900;

		if (year < 1 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month))
			return null;

		return new DateOnly(year, month, day);
	}
}

internal enum DateComponentOrder
{
	Auto,
	MonthDayYear,
	DayMonthYear,
	YearMonthDay,
}
