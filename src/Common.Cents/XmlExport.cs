using System.Net;
using System.Security;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Common.Cents.Ofx;

namespace Common.Cents;

internal static class XmlExport
{
	public static int Line(this XElement element) => ((IXmlLineInfo)element).LineNumber;

	public static string? Text(this XElement? parent, string name) =>
		parent?.Element(name)?.Value.Trim() is { Length: > 0 } value ? value : null;

	public static async Task<FinancialDocument> ReadAsync(string text, int firstLine, CancellationToken cancellationToken)
	{
		XElement root;
		try
		{
			root = await LoadAsync(text, firstLine, cancellationToken).ConfigureAwait(false);
		}
		catch (XmlException ex)
		{
			var format = text.Contains("OFX", StringComparison.OrdinalIgnoreCase) ? FinancialFormat.Ofx
				: text.Contains("camt.", StringComparison.OrdinalIgnoreCase) ? FinancialFormat.Camt : FinancialFormat.Unknown;
			return new()
			{
				Format = format,
				Diagnostics =
				[
					new()
					{
						Code = ReadDiagnosticCode.MalformedRecord,
						Line = Math.Max(ex.LineNumber, firstLine),
						Message = "Malformed statement document.",
					},
				],
			};
		}

		if (root.Name == "OFX")
			return new OfxReader().Read(root, cancellationToken);

		var message = root.Name == "Document" ? root.Elements().FirstOrDefault() : root;
		if (message?.Name.LocalName is "BkToCstmrStmt" or "BkToCstmrAcctRpt" or "BkToCstmrDbtCdtNtfctn")
			return new CamtReader().Read(message, cancellationToken);

		return new()
		{
			Format = FinancialFormat.Unknown,
			Diagnostics =
			[
				new()
				{
					Code = ReadDiagnosticCode.UnsupportedFormat,
					Line = root.Line(),
					Message = "Unknown XML statement format.",
				},
			],
		};
	}

	private static async Task<XElement> LoadAsync(string text, int firstLine, CancellationToken cancellationToken)
	{
		// Some Web Connect exports end with a C string terminator.
		text = text.TrimEnd('\0', '\r', '\n', ' ', '\t');
		if (text.StartsWith("OFXHEADER:", StringComparison.OrdinalIgnoreCase))
		{
			var start = text.IndexOf('<', StringComparison.Ordinal);
			if (start < 0)
				throw new XmlException("Missing OFX body.", innerException: null, firstLine, 1);

			firstLine += text[..start].ReplaceLineEndings("\n").AsSpan().Count('\n');
			text = CloseSgmlFields(text, start, cancellationToken);
		}

		using var input = new StringReader(text);
		using var reader = XmlReader.Create(input, new XmlReaderSettings
		{
			Async = true,
			DtdProcessing = DtdProcessing.Prohibit,
			XmlResolver = null,
			LineNumberOffset = firstLine - 1,
		});
		var root = await XElement.LoadAsync(reader, LoadOptions.SetLineInfo, cancellationToken).ConfigureAwait(false);
		// Discard versioned namespaces without losing the original line numbers.
		var ofx = root.Name.LocalName.Equals("OFX", StringComparison.OrdinalIgnoreCase);
		foreach (var element in root.DescendantsAndSelf())
		{
			cancellationToken.ThrowIfCancellationRequested();
			element.Name = ofx ? element.Name.LocalName.ToUpperInvariant() : element.Name.LocalName;
		}

		return root;
	}

	// OFX 1.x can omit the end tag of a value, but aggregates still have explicit end tags.
	// Keep existing newlines so both dialects produce diagnostics against the original file.
	private static string CloseSgmlFields(string text, int start, CancellationToken cancellationToken)
	{
		var xml = new StringBuilder(text.Length);
		while (start < text.Length)
		{
			cancellationToken.ThrowIfCancellationRequested();
			var end = text.AsSpan(start).IndexOf('>');
			if (end < 0)
			{
				xml.Append(text.AsSpan(start));
				break;
			}

			end += start;
			var tag = text[(start + 1)..end].Trim();
			xml.Append(text.AsSpan(start, end - start + 1));
			var next = text.AsSpan(end + 1).IndexOf('<');
			if (next >= 0)
				next += end + 1;
			else
				next = text.Length;

			var value = text.AsSpan(end + 1, next - end - 1);
			if (value.Contains('&'))
				xml.Append(SecurityElement.Escape(WebUtility.HtmlDecode(value.ToString())));
			else
				xml.Append(value);

			if (tag.Length != 0 && tag[0] is not ('/' or '!' or '?') && tag[^1] != '/'
				&& (!value.IsWhiteSpace() || IsScalar(tag))
				&& !text.AsSpan(next).StartsWith($"</{tag}>", StringComparison.OrdinalIgnoreCase))
			{
				xml.Append("</").Append(tag).Append('>');
			}

			start = next;
		}

		return xml.ToString();
	}

	// Empty scalar values provide no text to distinguish them from opening aggregates.
	private static bool IsScalar(string tag) => tag is
		"TRNAMT" or "FITID" or "NAME" or "MEMO" or "CHECKNUM" or "REFNUM" or "PAYEEID" or "DTPOSTED" or "DTTRADE"
		or "BALAMT" or "DTASOF" or "ACCTID" or "ACCTTYPE" or "BANKID" or "BROKERID" or "BRANCHID" or "CURDEF"
		or "INTU.BID" or "INTU.USERID" or "UNIQUEID" or "UNIQUEIDTYPE" or "UNITS" or "UNITPRICE" or "TOTAL" or "NUMERATOR" or "DENOMINATOR";
}
