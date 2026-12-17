namespace Common.Cents.Qif;

/// <summary>Records legacy liability headers before text decoding loses their byte values.</summary>
internal sealed class QifLegacySectionProbe(Stream source) : Stream
{
	private static ReadOnlySpan<byte> TypePrefix => "!TYPE:"u8;
	private static ReadOnlySpan<byte> LegacyType => [0xFB, 0xFF, 0xFF, 0xFF];
	private static ReadOnlySpan<byte> Utf8Bom => "\uFEFF"u8;

	private readonly HashSet<int> _legacyLines = [];
	private int _line = 1;
	private int _matched;
	private int _bomLength;
	private bool _skipLineFeed;
	private bool _tracking = true;

	public bool IsLegacyLiabilityHeader(int line) => _legacyLines.Contains(line);

	public void StopTracking() => _tracking = false;

	public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

	public override int Read(Span<byte> buffer)
	{
		var count = source.Read(buffer);
		if (!buffer.IsEmpty)
			Observe(buffer[..count]);

		return count;
	}

	public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
	{
		var count = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
		if (!buffer.IsEmpty)
			Observe(buffer.Span[..count]);

		return count;
	}

	private void Observe(ReadOnlySpan<byte> bytes)
	{
		if (!_tracking)
			return;

		if (bytes.IsEmpty)
		{
			RecordLegacyHeader();
			return;
		}

		foreach (var value in bytes)
		{
			if (_bomLength < Utf8Bom.Length)
			{
				if (value == Utf8Bom[_bomLength])
				{
					_bomLength++;
					continue;
				}

				if (_bomLength > 0)
					_matched = -1;

				_bomLength = Utf8Bom.Length;
			}

			if (_skipLineFeed)
			{
				_skipLineFeed = false;
				if (value == '\n')
					continue;
			}

			if (value is (byte)'\r' or (byte)'\n')
			{
				RecordLegacyHeader();
				_line++;
				_matched = 0;
				_skipLineFeed = value == '\r';
				continue;
			}

			if (_matched < 0)
				continue;

			var prefixLength = TypePrefix.Length;
			var headerLength = prefixLength + LegacyType.Length;
			if ((_matched == 0 || _matched == prefixLength || _matched == headerLength)
				&& value is (byte)' ' or (byte)'\t' or (byte)'\v' or (byte)'\f')
			{
				continue;
			}

			var matches = _matched < prefixLength
				? ToUpperAscii(value) == TypePrefix[_matched]
				: _matched < headerLength && value == LegacyType[_matched - prefixLength];
			_matched = matches ? _matched + 1 : -1;
		}
	}

	private void RecordLegacyHeader()
	{
		if (_matched == TypePrefix.Length + LegacyType.Length)
			_legacyLines.Add(_line);
	}

	private static byte ToUpperAscii(byte value) =>
		value is >= (byte)'a' and <= (byte)'z' ? (byte)(value - ('a' - 'A')) : value;

	public override bool CanRead => source.CanRead;
	public override bool CanSeek => false;
	public override bool CanWrite => false;
	public override long Length => throw new NotSupportedException();
	public override long Position
	{
		get => throw new NotSupportedException();
		set => throw new NotSupportedException();
	}

	public override void Flush() { }
	public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
	public override void SetLength(long value) => throw new NotSupportedException();
	public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
