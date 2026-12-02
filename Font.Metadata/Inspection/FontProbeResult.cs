namespace Fonts.Metadata {
    /// <summary>Describes a probe at the start of a span or at a stream position.</summary>
    public readonly struct FontProbeResult {
        /// <summary>The outcome of the probe.</summary>
        public FontProbeStatus Status { get; }
        /// <summary>The recognized container format, or <see cref="FontFormat.Unknown"/>.</summary>
        public FontFormat Format { get; }
        /// <summary>The complete flavor field if available for SFNT, WOFF or WOFF2, otherwise null.</summary>
        public uint? SfntFlavor { get; }
        /// <summary>The number of bytes to inspect for a candidate, otherwise zero. TTC and OTC use the entire available range.</summary>
        public int Length { get; }
        /// <summary>The declared table count if available for SFNT, WOFF or WOFF2 (global directory), otherwise zero.</summary>
        public int TableCount { get; }
        /// <summary>Observations from a candidate probe.</summary>
        public FontProbeFacts Facts { get; }
        /// <summary>A <see cref="FontDiagnosticCodes"/> constant for a rejection, otherwise null.</summary>
        public string? DiagnosticCode { get; }
        /// <summary>The location of a rejection relative to the probe origin, when available.</summary>
        public int? ByteOffset { get; }
        /// <summary>The zero-based SFNT directory entry involved in a rejection, when applicable.</summary>
        public int? TableIndex { get; }
        /// <summary>Whether all three SFNT search fields match the declared table count. Null without a complete standalone SFNT header.</summary>
        public bool? SfntSearchFieldsMatch { get; }
        /// <summary>Whether the SFNT header and declared directory records fit. Null without a standalone SFNT table count.</summary>
        public bool? SfntDirectoryFits { get; }
        /// <summary>The complete length field of WOFF, WOFF2 or EOT, when available, including on rejection.</summary>
        public uint? DeclaredContainerLength { get; }
        /// <summary>Facts available after recognizing EOT magic. Null for other or unrecognized containers.</summary>
        public FontEotProbeFacts? EotFacts { get; }
        internal FontProbeResult(FontProbeStatus status, FontFormat format, uint? sfntFlavor = null, int length = 0,
            int tableCount = 0, FontProbeFacts facts = FontProbeFacts.None, string? diagnosticCode = null,
            int? byteOffset = null, int? tableIndex = null, bool? sfntSearchFieldsMatch = null,
            bool? sfntDirectoryFits = null, uint? declaredContainerLength = null, FontEotProbeFacts? eotFacts = null) {
            Status = status;
            Format = format;
            SfntFlavor = sfntFlavor;
            Length = length;
            TableCount = tableCount;
            Facts = facts;
            DiagnosticCode = diagnosticCode;
            ByteOffset = byteOffset;
            TableIndex = tableIndex;
            SfntSearchFieldsMatch = sfntSearchFieldsMatch;
            SfntDirectoryFits = sfntDirectoryFits;
            DeclaredContainerLength = declaredContainerLength;
            EotFacts = eotFacts;
        }
    }
}
