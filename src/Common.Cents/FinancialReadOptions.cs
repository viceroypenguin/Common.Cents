using System.Text;

namespace Common.Cents;

/// <summary>Controls how exporter-specific values are interpreted.</summary>
public sealed record FinancialReadOptions
{
	/// <summary>Order of the date components in QIF records.</summary>
	public QifDateOrder DateOrder { get; init; }

	/// <summary>Decimal and thousands separators in QIF numbers.</summary>
	public QifNumberFormat NumberFormat { get; init; }

	/// <summary>Fallback text encoding. A byte order mark takes precedence.</summary>
	public Encoding? Encoding { get; init; }
}

/// <summary>Order of numeric date fields in a QIF file.</summary>
public enum QifDateOrder
{
	/// <summary>Accept unambiguous dates and report ambiguous dates without guessing.</summary>
	Auto,
	/// <summary>Month, day, year.</summary>
	MonthDayYear,
	/// <summary>Day, month, year.</summary>
	DayMonthYear,
	/// <summary>Year, month, day.</summary>
	YearMonthDay,
}

/// <summary>Numeric conventions for amounts, prices and quantities in QIF.</summary>
public enum QifNumberFormat
{
	/// <summary>Decimal point and optional comma grouping, as in 1,234.56.</summary>
	DecimalPoint,
	/// <summary>Decimal comma and optional point grouping, as in 1.234,56.</summary>
	DecimalComma,
}
