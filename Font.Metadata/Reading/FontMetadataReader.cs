using System.Buffers;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System;
using Fonts.Metadata.Internal;

namespace Fonts.Metadata {
    /// <summary>Probes and reads SFNT, TTC, WOFF, WOFF2 and EOT metadata at a caller-selected input origin.</summary>
    /// <remarks>
    /// Results own their data. Do not mutate input memory during a call. Options and limits are immutable.
    /// Cancellation and I/O exceptions propagate; they are never classified as malformed fonts.
    /// Complete means complete supported metadata, not validation of outlines, checksums or licensing.
    /// </remarks>
    public static class FontMetadataReader {
        const int StreamBufferSize = 80 * 1024;
        const string UnreadableStreamMessage = "The stream must be readable.";
        const string UnseekableProbeStreamMessage = "Probing requires a seekable stream.";
        /// <summary>Checks the start of an input span for a font candidate without allocating for valid arguments.</summary>
        /// <param name="data">Input beginning at the candidate's first byte.</param>
        /// <param name="maxTables">Maximum declared table count for SFNT, WOFF and WOFF2.</param>
        /// <returns>Leading container facts and, for a candidate, the length to pass to inspection.</returns>
        /// <remarks>The probe performs bounded structural checks. Use inspection to read metadata and obtain full diagnostics.</remarks>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxTables"/> is zero or negative.</exception>
        public static FontProbeResult Probe(ReadOnlySpan<byte> data, int maxTables = 4096) {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTables);
            return ContainerProbe.Check(data, maxTables);
        }
        /// <summary>Probes a span using the signature and structural checks for the expected container.</summary>
        /// <param name="data">Input beginning at the candidate's first byte.</param>
        /// <param name="expectedFormat">A supported container format whose signature must match.</param>
        /// <param name="maxTables">Maximum declared table count for SFNT, WOFF and WOFF2.</param>
        /// <returns>Leading container facts, or a not-recognized result if the expected signature is absent.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="expectedFormat"/> is unsupported or <paramref name="maxTables"/> is nonpositive.</exception>
        public static FontProbeResult ProbeAs(ReadOnlySpan<byte> data, FontFormat expectedFormat, int maxTables = 4096) {
            ValidateExpectedFormat(expectedFormat, nameof(expectedFormat));
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTables);
            return ContainerProbe.CheckAs(data, maxTables, expectedFormat);
        }
        /// <summary>Probes from the current position of a readable, seekable stream.</summary>
        /// <param name="stream">Caller-owned stream whose reported length bounds the probe.</param>
        /// <param name="maxTables">Maximum declared table count for SFNT, WOFF and WOFF2.</param>
        /// <param name="cancellationToken">Observed before input and between synchronous reads.</param>
        /// <returns>Leading container facts and, for a candidate, the length to pass to inspection.</returns>
        /// <remarks>The probe reads only the necessary header and any SFNT directory records. It restores the original position and leaves the stream open.</remarks>
        /// <exception cref="ArgumentNullException"><paramref name="stream"/> is null.</exception>
        /// <exception cref="ArgumentException"><paramref name="stream"/> is unreadable.</exception>
        /// <exception cref="NotSupportedException"><paramref name="stream"/> is not seekable.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxTables"/> is nonpositive.</exception>
        /// <exception cref="OperationCanceledException">Cancellation was requested.</exception>
        /// <exception cref="EndOfStreamException">A read reached EOF before the reported length.</exception>
        /// <exception cref="IOException">Stream input or position restoration failed.</exception>
        public static FontProbeResult ProbeStream(Stream stream, int maxTables = 4096, CancellationToken cancellationToken = default) {
            return ProbeStreamCore(stream, FontFormat.Unknown, maxTables, cancellationToken);
        }
        /// <summary>Probes a readable, seekable stream using the signature and structural checks for the expected container.</summary>
        /// <param name="stream">Caller-owned stream positioned at the candidate's first byte.</param>
        /// <param name="expectedFormat">A supported container format whose signature must match.</param>
        /// <param name="maxTables">Maximum declared table count for SFNT, WOFF and WOFF2.</param>
        /// <param name="cancellationToken">Observed before input and between synchronous reads.</param>
        /// <returns>Leading container facts, or a not-recognized result if the expected signature is absent.</returns>
        /// <remarks>Input, position restoration and ownership follow <see cref="ProbeStream"/>.</remarks>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="expectedFormat"/> is unsupported or <paramref name="maxTables"/> is nonpositive.</exception>
        public static FontProbeResult ProbeStreamAs(Stream stream, FontFormat expectedFormat, int maxTables = 4096,
            CancellationToken cancellationToken = default) {
            ValidateExpectedFormat(expectedFormat, nameof(expectedFormat));
            return ProbeStreamCore(stream, expectedFormat, maxTables, cancellationToken);
        }
        static FontProbeResult ProbeStreamCore(Stream stream, FontFormat expected, int maxTables, CancellationToken token) {
            ArgumentNullException.ThrowIfNull(stream);
            if(!stream.CanRead)
                throw new ArgumentException(UnreadableStreamMessage, nameof(stream));
            if(!stream.CanSeek)
                throw new NotSupportedException(UnseekableProbeStreamMessage);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTables);
            token.ThrowIfCancellationRequested();
            long position = stream.Position;
            try {
                long available = Math.Max(0, stream.Length - position);
                return ContainerProbe.CheckStream(stream, available, maxTables, expected, token);
            }
            finally {
                stream.Position = position;
            }
        }
        /// <summary>Inspects leading metadata and preserves verified partial results. Invalid arguments throw.</summary>
        public static FontInspectionResult Inspect(byte[] data, FontReadOptions? options = null, CancellationToken cancellationToken = default) {
            ArgumentNullException.ThrowIfNull(data);
            return Inspect(data.AsSpan(), options, cancellationToken);
        }
        /// <summary>Inspects leading metadata and preserves verified partial results. Invalid arguments throw.</summary>
        public static FontInspectionResult Inspect(byte[] data, int offset, int count, FontReadOptions? options = null, CancellationToken cancellationToken = default) {
            ArgumentNullException.ThrowIfNull(data);
            return Inspect(data.AsSpan(offset, count), options, cancellationToken);
        }
        /// <summary>Inspects leading metadata and preserves verified partial results. Invalid arguments throw.</summary>
        public static FontInspectionResult Inspect(ReadOnlyMemory<byte> data, FontReadOptions? options = null, CancellationToken cancellationToken = default) {
            return Inspect(data.Span, options, cancellationToken);
        }
        /// <summary>Inspects leading metadata without retaining the input span. Invalid arguments throw.</summary>
        public static FontInspectionResult Inspect(ReadOnlySpan<byte> data, FontReadOptions? options = null, CancellationToken cancellationToken = default) {
            options ??= new FontReadOptions();
            FontReadLimits limits = options.Validate();
            cancellationToken.ThrowIfCancellationRequested();
            if(data.Length > limits.MaxInputBytes)
                return SfntParser.InputLimit(data.Slice(0, limits.MaxInputBytes), options.ExpectedFormat);
            return ContainerParser.Parse(data, options, cancellationToken);
        }
        /// <summary>Inspects from the current stream position; never closes the stream and restores seekable positions in finally.</summary>
        /// <remarks>Non-seekable streams are consumed. Input beyond MaxInputBytes is not parsed. I/O and cancellation exceptions propagate.</remarks>
        public static FontInspectionResult Inspect(Stream stream, FontReadOptions? options = null, CancellationToken cancellationToken = default) {
            options = ValidateStreamOptions(stream, options);
            int maximum = options.Limits.MaxInputBytes;
            cancellationToken.ThrowIfCancellationRequested();
            long? position = stream.CanSeek ? stream.Position : null;
            int chunkSize = Math.Min(StreamBufferSize, maximum);
            byte[] buffer = ArrayPool<byte>.Shared.Rent(chunkSize);
            try {
                using(var content = new MemoryStream()) {
                    while(content.Length < maximum) {
                        cancellationToken.ThrowIfCancellationRequested();
                        int requested = (int)Math.Min(chunkSize, maximum - content.Length);
                        int read = stream.Read(buffer, 0, requested);
                        cancellationToken.ThrowIfCancellationRequested();
                        if(read == 0) {
                            return InspectBufferedContent(content, options, cancellationToken);
                        }
                        AppendContent(content, buffer, read, maximum);
                    }
                    cancellationToken.ThrowIfCancellationRequested();
                    // Probe once at the exact limit; EOF is allowed, any extra byte means
                    // the entire input is oversized. Caller stream ownership is unchanged.
                    int extra = stream.ReadByte();
                    cancellationToken.ThrowIfCancellationRequested();
                    return InspectBufferedContent(content, options, cancellationToken, oversized: extra >= 0);
                }
            }
            finally {
                ArrayPool<byte>.Shared.Return(buffer);
                if(position.HasValue)
                    stream.Position = position.Value;
            }
        }
        /// <summary>Opens and inspects a file, preserving partial results. Owns and closes only the file stream it opens.</summary>
        public static FontInspectionResult InspectFile(string path, FontReadOptions? options = null, CancellationToken cancellationToken = default) {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            (options ?? new FontReadOptions()).Validate();
            cancellationToken.ThrowIfCancellationRequested();
            using(var stream = File.OpenRead(path)) {
                return Inspect(stream, options, cancellationToken);
            }
        }
        /// <summary>Reads asynchronously from the current stream position and inspects the buffered input.</summary>
        /// <remarks>
        /// The caller owns the stream. Seekable positions are restored in finally; non-seekable streams are consumed.
        /// At most one byte beyond MaxInputBytes is read. Cancellation is cooperative during input and parsing.
        /// </remarks>
        public static async Task<FontInspectionResult> InspectAsync(Stream stream, FontReadOptions? options = null, CancellationToken cancellationToken = default) {
            options = ValidateStreamOptions(stream, options);
            int maximum = options.Limits.MaxInputBytes;
            cancellationToken.ThrowIfCancellationRequested();
            long? position = stream.CanSeek ? stream.Position : null;
            int chunkSize = Math.Min(StreamBufferSize, maximum);
            byte[] buffer = ArrayPool<byte>.Shared.Rent(chunkSize);
            try {
                using(var content = new MemoryStream()) {
                    while(content.Length < maximum) {
                        cancellationToken.ThrowIfCancellationRequested();
                        int requested = (int)Math.Min(chunkSize, maximum - content.Length);
                        int read = await stream.ReadAsync(buffer.AsMemory(0, requested), cancellationToken).ConfigureAwait(false);
                        cancellationToken.ThrowIfCancellationRequested();
                        if(read == 0)
                            return InspectBufferedContent(content, options, cancellationToken);
                        AppendContent(content, buffer, read, maximum);
                    }
                    // Probe for EOF without storing or parsing the extra byte.
                    cancellationToken.ThrowIfCancellationRequested();
                    int extra = await stream.ReadAsync(buffer.AsMemory(0, 1), cancellationToken).ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();
                    return InspectBufferedContent(content, options, cancellationToken, oversized: extra != 0);
                }
            }
            finally {
                ArrayPool<byte>.Shared.Return(buffer);
                if(position.HasValue)
                    stream.Position = position.Value;
            }
        }
        /// <summary>Opens a file for asynchronous input and inspects it, preserving partial results.</summary>
        /// <remarks>The operation closes the file stream it opens. File I/O errors and cancellation propagate.</remarks>
        public static async Task<FontInspectionResult> InspectFileAsync(string path, FontReadOptions? options = null, CancellationToken cancellationToken = default) {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            (options ?? new FontReadOptions()).Validate();
            cancellationToken.ThrowIfCancellationRequested();
            using(var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, StreamBufferSize, FileOptions.Asynchronous)) {
                return await InspectAsync(stream, options, cancellationToken).ConfigureAwait(false);
            }
        }
        /// <summary>Returns complete metadata, otherwise throws FontReadException or FontFeatureNotSupportedException with the inspection Result.</summary>
        public static FontMetadata Read(byte[] data, FontReadOptions? options = null, CancellationToken cancellationToken = default) {
            return RequireComplete(Inspect(data, options, cancellationToken));
        }
        /// <summary>Returns complete metadata, otherwise throws FontReadException or FontFeatureNotSupportedException with the inspection Result.</summary>
        public static FontMetadata Read(byte[] data, int offset, int count, FontReadOptions? options = null, CancellationToken cancellationToken = default) {
            return RequireComplete(Inspect(data, offset, count, options, cancellationToken));
        }
        /// <summary>Returns complete metadata, otherwise throws FontReadException or FontFeatureNotSupportedException with the inspection Result.</summary>
        public static FontMetadata Read(ReadOnlyMemory<byte> data, FontReadOptions? options = null, CancellationToken cancellationToken = default) {
            return RequireComplete(Inspect(data, options, cancellationToken));
        }
        /// <summary>Returns complete metadata, otherwise throws FontReadException or FontFeatureNotSupportedException with the inspection Result.</summary>
        public static FontMetadata Read(ReadOnlySpan<byte> data, FontReadOptions? options = null, CancellationToken cancellationToken = default) {
            return RequireComplete(Inspect(data, options, cancellationToken));
        }
        /// <summary>Returns complete metadata, otherwise throws FontReadException or FontFeatureNotSupportedException with the inspection Result.</summary>
        public static FontMetadata Read(Stream stream, FontReadOptions? options = null, CancellationToken cancellationToken = default) {
            return RequireComplete(Inspect(stream, options, cancellationToken));
        }
        /// <summary>Reads a file strictly; incomplete results remain available on the thrown exception. File I/O errors propagate.</summary>
        public static FontMetadata ReadFile(string path, FontReadOptions? options = null, CancellationToken cancellationToken = default) {
            return RequireComplete(InspectFile(path, options, cancellationToken));
        }
        /// <summary>Reads a caller-owned stream asynchronously and returns complete metadata or throws with the inspection result.</summary>
        /// <seealso cref="InspectAsync"/>
        public static async Task<FontMetadata> ReadAsync(Stream stream, FontReadOptions? options = null, CancellationToken cancellationToken = default) {
            return RequireComplete(await InspectAsync(stream, options, cancellationToken).ConfigureAwait(false));
        }
        /// <summary>Reads a file asynchronously and returns complete metadata or throws with the inspection result.</summary>
        /// <seealso cref="InspectFileAsync"/>
        public static async Task<FontMetadata> ReadFileAsync(string path, FontReadOptions? options = null, CancellationToken cancellationToken = default) {
            return RequireComplete(await InspectFileAsync(path, options, cancellationToken).ConfigureAwait(false));
        }
        /// <summary>Reports implemented readers, not whether a particular byte sequence is valid.</summary>
        public static bool IsFormatSupported(FontFormat format) {
            return format is FontFormat.Sfnt or FontFormat.Collection or FontFormat.Woff or FontFormat.Woff2 or FontFormat.Eot;
        }
        internal static void ValidateExpectedFormat(FontFormat format, string parameterName) {
            if(!IsFormatSupported(format))
                throw new ArgumentOutOfRangeException(parameterName, format, null);
        }
        /// <summary>Recognizes common font filename extensions, without validating content.</summary>
        public static bool HasFontExtension(string path) {
            ArgumentNullException.ThrowIfNull(path);
            return Path.GetExtension(path).ToLowerInvariant() is ".ttf" or ".otf" or ".ttc" or ".otc" or ".woff" or ".woff2" or ".eot";
        }
        static FontReadOptions ValidateStreamOptions(Stream stream, FontReadOptions? options) {
            ArgumentNullException.ThrowIfNull(stream);
            if(!stream.CanRead)
                throw new ArgumentException(UnreadableStreamMessage, nameof(stream));
            options ??= new FontReadOptions();
            options.Validate();
            return options;
        }
        static void AppendContent(MemoryStream content, byte[] buffer, int read, int maximum) {
            int required = (int)content.Length + read;
            if(required > content.Capacity) {
                // Keep geometric growth within the input budget, including for tiny limits.
                content.Capacity = (int)Math.Min(maximum, Math.Max(required, (long)content.Capacity * 2));
            }
            content.Write(buffer, 0, read);
        }
        static FontInspectionResult InspectBufferedContent(MemoryStream content, FontReadOptions options, CancellationToken token, bool oversized = false) {
            var bytes = content.GetBuffer().AsSpan(0, (int)content.Length);
            if(oversized)
                return SfntParser.InputLimit(bytes, options.ExpectedFormat);
            return ContainerParser.Parse(bytes, options, token);
        }
        static FontMetadata RequireComplete(FontInspectionResult result) {
            if(result.Status == FontReadStatus.Complete)
                return result.Metadata!;
            if(result.Status == FontReadStatus.Unsupported)
                throw new FontFeatureNotSupportedException(result);
            throw new FontReadException(result);
        }
    }
}
