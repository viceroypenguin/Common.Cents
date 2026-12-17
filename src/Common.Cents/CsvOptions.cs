using System.Runtime.InteropServices;

namespace Common.Cents;

/// <summary>Controls how the delimited export reader interprets dates and numbers.</summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct CsvOptions
{
	/// <summary>Order of the date components in CSV rows.</summary>
	public CsvDateOrder DateOrder { get; init; }

	/// <summary>Decimal and thousands separators in amounts and balances.</summary>
	public CsvNumberFormat NumberFormat { get; init; }
}

/// <summary>Order of numeric date fields in a delimited export.</summary>
public enum CsvDateOrder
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

/// <summary>Numeric conventions for amounts and balances in a delimited export.</summary>
public enum CsvNumberFormat
{
	/// <summary>Decimal point and optional comma grouping, as in 1,234.56.</summary>
	DecimalPoint,

	/// <summary>Decimal comma and optional point grouping, as in 1.234,56.</summary>
	DecimalComma,
}
