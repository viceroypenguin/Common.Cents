using System.Globalization;

namespace Common.Cents.Qif;

internal static class QifValues
{
	private static readonly NumberFormatInfo DecimalComma = new()
	{
		NumberDecimalSeparator = ",",
		NumberGroupSeparator = ".",
	};

	public static decimal? Number(string text, QifNumberFormat format)
	{
		var info = format == QifNumberFormat.DecimalComma ? DecimalComma : NumberFormatInfo.InvariantInfo;
		var groups = text.TrimStart('+', '-').Split(info.NumberDecimalSeparator)[0].Split(info.NumberGroupSeparator);
		// Decimal.TryParse accepts "1,25" as 125 with a decimal point. Require complete groups.
		if (groups.Length > 1 && (groups[0].Length is < 1 or > 3 || groups.Skip(1).Any(g => g.Length != 3)))
			return null;

		const NumberStyles Styles = NumberStyles.AllowLeadingSign | NumberStyles.AllowThousands | NumberStyles.AllowDecimalPoint;
		return decimal.TryParse(text, Styles, info, out var value) ? value : null;
	}

	public static decimal? Price(string text, QifNumberFormat format)
	{
		if (!text.Contains('/', StringComparison.Ordinal))
			return Number(text, format);

		var fraction = text.Split('/', StringSplitOptions.TrimEntries);
		var parts = fraction[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
		if (fraction.Length != 2 || parts.Length is not (1 or 2)
			|| Number(parts[^1], format) is not { } numerator || numerator < 0m
			|| Number(fraction[1], format) is not { } denominator || denominator <= 0m)
		{
			return null;
		}

		var whole = parts.Length == 2 ? Number(parts[0], format) : 0m;
		try
		{
			return whole + (whole < 0 ? -numerator : numerator) / denominator;
		}
		catch (OverflowException)
		{
			return null;
		}
	}

	public static DateOnly? Date(string text, QifDateOrder order, out bool ambiguous)
	{
		ambiguous = false;
		var parts = text.Split(['/', '\'', '-', '.'], 3, StringSplitOptions.TrimEntries);
		if (parts.Length != 3)
			return null;

		// Some bank exports append the payee directly after a three-digit year since 1900.
		if (parts[2].Length > 3 && parts[2][0] is '0' or '1' && char.IsLetter(parts[2][3]))
			parts[2] = parts[2][..3];

		if (parts.Any(p => p.Length is 0 or > 4 || !p.All(char.IsAsciiDigit)))
			return null;

		var first = int.Parse(parts[0], CultureInfo.InvariantCulture);
		var second = int.Parse(parts[1], CultureInfo.InvariantCulture);
		var third = int.Parse(parts[2], CultureInfo.InvariantCulture);
		if (parts[0].Length == 4)
			order = QifDateOrder.YearMonthDay;
		else if (order == QifDateOrder.Auto)
		{
			if (first != second && first is >= 1 and <= 12 && second is >= 1 and <= 12)
			{
				ambiguous = true;
				return null;
			}

			order = first > 12 ? QifDateOrder.DayMonthYear : QifDateOrder.MonthDayYear;
		}

		var (year, month, day) = order switch
		{
			QifDateOrder.YearMonthDay => (first, second, third),
			QifDateOrder.DayMonthYear => (third, second, first),
			QifDateOrder.MonthDayYear => (third, first, second),
			QifDateOrder.Auto => throw new InvalidOperationException("Unresolved date order."),
			_ => throw new ArgumentOutOfRangeException(nameof(order)),
		};
		var yearLength = parts[order == QifDateOrder.YearMonthDay ? 0 : 2].Length;
		if (yearLength <= 2)
			year += text.Contains('\'', StringComparison.Ordinal) || year < 50 ? 2000 : 1900;
		else if (yearLength == 3)
			year += 1900;

		if (year < 1 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month))
			return null;

		return new DateOnly(year, month, day);
	}
}
