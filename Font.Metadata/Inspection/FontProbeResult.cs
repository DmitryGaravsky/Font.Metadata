namespace Fonts.Metadata {
    /// <summary>Describes a probe of the start of an input span.</summary>
    public readonly struct FontProbeResult {
        /// <summary>The outcome of the probe.</summary>
        public FontProbeStatus Status { get; }
        /// <summary>The recognized container format, or <see cref="FontFormat.Unknown"/>.</summary>
        public FontFormat Format { get; }
        /// <summary>The complete flavor field if available for SFNT, WOFF or WOFF2, otherwise null.</summary>
        public uint? SfntFlavor { get; }
        /// <summary>The number of leading bytes to inspect for a candidate, otherwise zero. TTC and OTC use the entire input span.</summary>
        public int Length { get; }
        /// <summary>The declared table count if available for SFNT, WOFF or WOFF2 (global directory), otherwise zero.</summary>
        public int TableCount { get; }
        /// <summary>Observations from a candidate probe.</summary>
        public FontProbeFacts Facts { get; }
        /// <summary>A <see cref="FontDiagnosticCodes"/> constant for a rejection, otherwise null.</summary>
        public string? DiagnosticCode { get; }
        /// <summary>The location of a rejection relative to the input span, otherwise null.</summary>
        public int? ByteOffset { get; }
        /// <summary>The zero-based SFNT directory entry involved in a rejection, when applicable.</summary>
        public int? TableIndex { get; }
        internal FontProbeResult(FontProbeStatus status, FontFormat format, uint? sfntFlavor = null, int length = 0,
            int tableCount = 0, FontProbeFacts facts = FontProbeFacts.None, string? diagnosticCode = null,
            int? byteOffset = null, int? tableIndex = null) {
            Status = status;
            Format = format;
            SfntFlavor = sfntFlavor;
            Length = length;
            TableCount = tableCount;
            Facts = facts;
            DiagnosticCode = diagnosticCode;
            ByteOffset = byteOffset;
            TableIndex = tableIndex;
        }
    }
}
