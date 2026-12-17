using Common.Cents.Qif;

namespace Common.Cents;

/// <summary>Reads one financial document from a path or stream.</summary>
public static class FinancialFile
{
	/// <summary>Reads a file and closes it before returning the document.</summary>
	public static async Task<FinancialDocument> ReadAsync(
		string path,
		FinancialReadOptions? options = null,
		CancellationToken cancellationToken = default
	)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(path);
		cancellationToken.ThrowIfCancellationRequested();

		var stream = new FileStream(
			path,
			FileMode.Open,
			FileAccess.Read,
			FileShare.Read,
			4096,
			FileOptions.Asynchronous | FileOptions.SequentialScan
		);

		await using (stream.ConfigureAwait(false))
			return await ReadAsync(stream, options, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// Reads from the stream's current position and leaves it open. Seeking is not required.
	/// Inspect <see cref="FinancialDocument.Diagnostics"/> before importing the result.
	/// </summary>
	public static async Task<FinancialDocument> ReadAsync(
		Stream stream,
		FinancialReadOptions? options = null,
		CancellationToken cancellationToken = default
	)
	{
		ArgumentNullException.ThrowIfNull(stream);

		if (!stream.CanRead)
			throw new ArgumentException("The stream must be readable.", nameof(stream));

		cancellationToken.ThrowIfCancellationRequested();
		options ??= new();

		using var input = await ExportStream.OpenAsync(stream, cancellationToken).ConfigureAwait(false);
		using var qifProbe = new QifLegacySectionProbe(input);
		using var reader = new StreamReader(qifProbe, options.Encoding ?? input.DetectEncoding(), leaveOpen: true);
		var lineNumber = 0;

		while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
		{
			cancellationToken.ThrowIfCancellationRequested();
			lineNumber++;

			if (string.IsNullOrWhiteSpace(line))
				continue;

			var format = DetectFormat(line.TrimStart());
			if (format != FinancialFormat.Qif)
				qifProbe.StopTracking();

			if (format == FinancialFormat.Qif)
			{
				var qifOptions = options.QifOptions;
				if (!Enum.IsDefined(qifOptions.DateOrder) || !Enum.IsDefined(qifOptions.NumberFormat))
					throw new ArgumentOutOfRangeException(nameof(options), "Invalid QIF date order or number format.");

				return await new QifReader(qifOptions, qifProbe).ReadAsync(reader, line, lineNumber, cancellationToken).ConfigureAwait(false);
			}

			if (IifReader.IsHeader(line))
				return await new IifReader().ReadAsync(reader, line, lineNumber, cancellationToken).ConfigureAwait(false);

			if (format == FinancialFormat.Ofx || line.TrimStart() is ['<', ..])
			{
				var rest = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
				var text = line.TrimStart() + "\n" + rest;
				return await XmlExport.ReadAsync(text, lineNumber, cancellationToken).ConfigureAwait(false);
			}

			if (line.TrimStart().StartsWith("01,", StringComparison.Ordinal))
				return await new Bai2Reader().ReadAsync(reader, line, lineNumber, cancellationToken).ConfigureAwait(false);

			if (SwiftReader.IsHeader(line.TrimStart()))
			{
				var rest = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
				return SwiftReader.Read(line + "\n" + rest, lineNumber, cancellationToken);
			}

			if (CsvReader.Delimiter(line) is { } delimiter)
			{
				var csvOptions = options.CsvOptions;
				if (!Enum.IsDefined(csvOptions.DateOrder) || !Enum.IsDefined(csvOptions.NumberFormat))
					throw new ArgumentOutOfRangeException(nameof(options), "Invalid CSV date order or number format.");

				var rest = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
				return new CsvReader(csvOptions).Read(line + "\n" + rest, delimiter, lineNumber, cancellationToken);
			}

			return Failure(format, ReadDiagnosticCode.UnsupportedFormat, lineNumber, "No reader for this format.");
		}

		return Failure(FinancialFormat.Unknown, ReadDiagnosticCode.EmptyFile, 1, "The export is empty.");
	}

	private static FinancialFormat DetectFormat(string line)
	{
		if (line.StartsWith("!Type:", StringComparison.OrdinalIgnoreCase)
			|| line.TrimEnd().Equals("!Account", StringComparison.OrdinalIgnoreCase)
			|| line.StartsWith("!Option:", StringComparison.OrdinalIgnoreCase)
			|| line.StartsWith("!Clear:", StringComparison.OrdinalIgnoreCase))
		{
			return FinancialFormat.Qif;
		}

		if (line.StartsWith("OFXHEADER:", StringComparison.OrdinalIgnoreCase)
			|| line.StartsWith("<OFX", StringComparison.OrdinalIgnoreCase)
			|| line.StartsWith("<?OFX", StringComparison.OrdinalIgnoreCase))
		{
			return FinancialFormat.Ofx;
		}

		return FinancialFormat.Unknown;
	}

	private static FinancialDocument Failure(FinancialFormat format, ReadDiagnosticCode code, int line, string message) =>
		new()
		{
			Format = format,
			Diagnostics = [new() { Code = code, Line = line, Message = message }],
		};
}
