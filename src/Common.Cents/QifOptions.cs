using System.Runtime.InteropServices;

namespace Common.Cents;

/// <summary>Controls how the QIF reader interprets dates and numbers.</summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct QifOptions
{
	/// <summary>Order of the date components in QIF records.</summary>
	public QifDateOrder DateOrder { get; init; }

	/// <summary>Decimal and thousands separators for amounts, prices and quantities.</summary>
	public QifNumberFormat NumberFormat { get; init; }
}

/// <summary>Order of numeric date fields in a QIF file.</summary>
public enum QifDateOrder
{
	/// <summary>Accept unambiguous dates and report ambiguous dates without guessing.</summary>
	Auto = DateComponentOrder.Auto,

	/// <summary>Month, day, year.</summary>
	MonthDayYear = DateComponentOrder.MonthDayYear,

	/// <summary>Day, month, year.</summary>
	DayMonthYear = DateComponentOrder.DayMonthYear,

	/// <summary>Year, month, day.</summary>
	YearMonthDay = DateComponentOrder.YearMonthDay,
}

/// <summary>Numeric conventions for amounts, prices and quantities in QIF.</summary>
public enum QifNumberFormat
{
	/// <summary>Decimal point and optional comma grouping, as in 1,234.56.</summary>
	DecimalPoint,

	/// <summary>Decimal comma and optional point grouping, as in 1.234,56.</summary>
	DecimalComma,
}
