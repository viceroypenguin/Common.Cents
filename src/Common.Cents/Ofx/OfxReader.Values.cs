using System.Globalization;
using System.Xml.Linq;

namespace Common.Cents.Ofx;

internal sealed partial class OfxReader
{
	private void Malformed(XElement entry, string message) =>
		_document.Report(ReadDiagnosticCode.MalformedRecord, entry.Line(), message);

	private DateOnly? Date(XElement entry, string name)
	{
		if (entry.Text(name) is not { } text)
		{
			Malformed(entry.Element(name) ?? entry, $"Missing {name}.");
			return null;
		}

		// Keep the institution's calendar date, regardless of its time zone or the importing machine.
		if (text.Length >= 8 && ValidTime(text.AsSpan(8))
			&& DateOnly.TryParseExact(text.AsSpan(0, 8), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
		{
			return date;
		}

		_document.Report(ReadDiagnosticCode.InvalidDate, entry.Element(name)!.Line(), $"Invalid date in {name}.");
		return null;
	}

	private static bool ValidTime(ReadOnlySpan<char> suffix)
	{
		var zone = suffix.IndexOf('[');
		if (zone >= 0)
		{
			if (suffix[^1] != ']' || suffix.Length - zone < 3)
				return false;

			var offset = suffix[(zone + 1)..^1];
			var separator = offset.IndexOf(':');
			if (separator >= 0)
				offset = offset[..separator];

			if (!decimal.TryParse(offset, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
				CultureInfo.InvariantCulture, out var hours) || hours is < -14 or > 14)
			{
				return false;
			}

			suffix = suffix[..zone];
		}

		return suffix.IsEmpty || TimeOnly.TryParseExact(suffix, ["HH", "HHmm", "HHmmss", "HHmmss.FFFFFFF"],
			CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
	}

	private decimal? Number(XElement entry, string name, bool required = true)
	{
		if (entry.Text(name) is not { } text)
		{
			if (required)
				Malformed(entry.Element(name) ?? entry, $"Missing {name}.");

			return null;
		}

		// OFX permits a point or comma as the decimal separator and no grouping characters.
		const NumberStyles Styles = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
		if (decimal.TryParse(text.Replace(',', '.'), Styles, CultureInfo.InvariantCulture, out var number))
			return number;

		_document.Report(ReadDiagnosticCode.InvalidNumber, entry.Element(name)!.Line(), $"Invalid amount or quantity in {name}.");
		return null;
	}

	private string? SecurityKey(XElement entry)
	{
		var security = entry.Element("SECID");
		if (security.Text("UNIQUEID") is not { } id)
		{
			Malformed(security ?? entry, "Missing security identifier.");
			return null;
		}

		var type = security.Text("UNIQUEIDTYPE");
		var key = $"{type}:{id}";
		_document.Securities.TryAdd(key, new()
		{
			Key = key,
			Name = id,
			Identifier = id,
			IdentifierType = type,
		});
		return key;
	}

	private void ReadSecurity(XElement info)
	{
		if (SecurityKey(info) is not { } key)
			return;

		var security = _document.Securities[key];
		_document.Securities[key] = security with
		{
			Name = info.Text("SECNAME") ?? security.Name,
			Symbol = info.Text("TICKER"),
			Type = info.Parent?.Name.LocalName,
		};
		ReadPrice(info, key, "DTASOF", currency: null);
	}

	private void ReadPrice(XElement info, string key, string asOf, string? currency)
	{
		if (Number(info, "UNITPRICE", required: false) is { } price && Date(info, asOf) is { } date)
			_document.Prices.Add(new()
			{
				SecurityKey = key,
				Date = date,
				Price = price,
				Currency = Currency(info, currency),
			});
	}
}
