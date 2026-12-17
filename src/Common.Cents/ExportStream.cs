using System.Text;

namespace Common.Cents;

/// <summary>Replays the bytes inspected for an OFX encoding header, even when the source cannot seek.</summary>
internal sealed class ExportStream(ReadOnlyMemory<byte> prefix, Stream source) : Stream
{
	private ReadOnlyMemory<byte> _prefix = prefix;

	public static async ValueTask<ExportStream> OpenAsync(Stream source, CancellationToken cancellationToken)
	{
		var buffer = new byte[1024];
		var length = await source.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken)
			.ConfigureAwait(false);
		return new(buffer.AsMemory(0, length), source);
	}

	public Encoding DetectEncoding()
	{
		var start = Encoding.ASCII.GetString(_prefix.Span).TrimStart();
		if (start.StartsWith("<?xml", StringComparison.Ordinal) && start.IndexOf("?>", StringComparison.Ordinal) is > 0 and var end)
		{
			var declaration = start[..end];
			var index = declaration.IndexOf("encoding", StringComparison.Ordinal);
			if (index >= 0)
			{
				var value = declaration[(index + "encoding".Length)..].TrimStart(' ', '\t', '\r', '\n', '=');
				if (value is ['\'' or '"', ..] && value.AsSpan(1).IndexOf(value[0]) is > 0 and var length)
				{
					return value.Substring(1, length).ToUpperInvariant() switch
					{
						"WINDOWS-1252" or "CP1252" => CodePagesEncodingProvider.Instance.GetEncoding(1252)!,
						"ISO-8859-1" or "ISO8859-1" => Encoding.Latin1,
						_ => Encoding.UTF8,
					};
				}
			}
		}

		if (start.StartsWith("OFXHEADER:", StringComparison.OrdinalIgnoreCase))
		{
			using var header = new StringReader(start);
			while (header.ReadLine() is { } line && !line.Contains('<', StringComparison.Ordinal))
			{
				var pair = line.Split(':', 2, StringSplitOptions.TrimEntries);
				if (pair.Length != 2)
					continue;

				if (pair[0].Equals("ENCODING", StringComparison.OrdinalIgnoreCase)
					&& pair[1].ToUpperInvariant() is "UTF-8" or "UTF8" or "UNICODE")
				{
					return Encoding.UTF8;
				}

				if (pair[0].Equals("CHARSET", StringComparison.OrdinalIgnoreCase))
				{
					if (pair[1] is "1252" or "WINDOWS-1252")
						return CodePagesEncodingProvider.Instance.GetEncoding(1252)!;

					if (pair[1] is "ISO-8859-1" or "ISO8859-1")
						return Encoding.Latin1;
				}
			}
		}

		return Encoding.UTF8;
	}

	public override bool CanRead => source.CanRead;
	public override bool CanSeek => false;
	public override bool CanWrite => false;
	public override long Length => throw new NotSupportedException();
	public override long Position
	{
		get => throw new NotSupportedException();
		set => throw new NotSupportedException();
	}

	public override int Read(byte[] buffer, int offset, int count) =>
		_prefix.IsEmpty ? source.Read(buffer, offset, count) : CopyPrefix(buffer.AsSpan(offset, count));

	public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		return _prefix.IsEmpty ? source.ReadAsync(buffer, cancellationToken) : ValueTask.FromResult(CopyPrefix(buffer.Span));
	}

	private int CopyPrefix(Span<byte> buffer)
	{
		var count = Math.Min(buffer.Length, _prefix.Length);
		_prefix.Span[..count].CopyTo(buffer);
		_prefix = _prefix[count..];
		return count;
	}

	public override void Flush() { }
	public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
	public override void SetLength(long value) => throw new NotSupportedException();
	public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
