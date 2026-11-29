namespace Fonts.Metadata {
    /// <summary>Stable diagnostic identifiers. Message text is not a machine-readable contract.</summary>
    public static partial class FontDiagnosticCodes {
        /// <summary>Malformed head structure or signature.</summary>
        public const string InvalidHeadTable = "FM_INVALID_HEAD_TABLE";
        /// <summary>Readable but nonconforming head field.</summary>
        public const string NonConformantHead = "FM_NONCONFORMANT_HEAD";
        /// <summary>Malformed maxp structure.</summary>
        public const string InvalidMaxpTable = "FM_INVALID_MAXP_TABLE";
        /// <summary>A container header or block layout is invalid.</summary>
        public const string InvalidContainer = "FM_INVALID_CONTAINER";
        /// <summary>A compressed stream is invalid, truncated or has excess input/output.</summary>
        public const string InvalidCompressedData = "FM_INVALID_COMPRESSED_DATA";
        /// <summary>Extended WOFF XML is not readable as a supported metadata document.</summary>
        public const string InvalidXmlMetadata = "FM_INVALID_XML_METADATA";
        /// <summary>An EOT header field, framing or root checksum is invalid.</summary>
        public const string InvalidEotHeader = "FM_INVALID_EOT_HEADER";
        /// <summary>A table transform version is unsupported.</summary>
        public const string UnsupportedTransform = "FM_UNSUPPORTED_TRANSFORM";
        /// <summary>EOT payload processing flags are unsupported.</summary>
        public const string UnsupportedFlags = "FM_UNSUPPORTED_FLAGS";
        /// <summary>A nonconforming container field was safely accepted.</summary>
        public const string NonConformantContainer = "FM_NONCONFORMANT_CONTAINER";
        /// <summary>An SFNT directory or table range is invalid.</summary>
        public const string InvalidDirectory = "FM_INVALID_DIRECTORY";
        /// <summary>A TTC header or face directory reference is invalid.</summary>
        public const string InvalidCollection = "FM_INVALID_COLLECTION";
        /// <summary>A name structure, string or language tag is invalid.</summary>
        public const string InvalidNameTable = "FM_INVALID_NAME_TABLE";
        /// <summary>An OS/2 metadata field is invalid or truncated.</summary>
        public const string InvalidOs2Table = "FM_INVALID_OS2_TABLE";
        /// <summary>A recognized container or SFNT flavor is not supported.</summary>
        public const string UnsupportedFormat = "FM_UNSUPPORTED_FORMAT";
        /// <summary>A table or collection version is not supported.</summary>
        public const string UnsupportedTableVersion = "FM_UNSUPPORTED_TABLE_VERSION";
        /// <summary>A record uses an unsupported platform or encoding.</summary>
        public const string UnsupportedEncoding = "FM_UNSUPPORTED_ENCODING";
        /// <summary>A configured processing limit was reached.</summary>
        public const string LimitExceeded = "FM_LIMIT_EXCEEDED";
        /// <summary>Unsorted records or unaligned offsets were safely accepted.</summary>
        public const string NonConformantDirectory = "FM_NONCONFORMANT_DIRECTORY";
        /// <summary>Additional diagnostics were suppressed by the configured limit.</summary>
        public const string DiagnosticsTruncated = "FM_DIAGNOSTICS_TRUNCATED";
    }
}
