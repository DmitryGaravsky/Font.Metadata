using System;

namespace Fonts.Metadata {
    /// <summary>Inclusive limits for one summary. External sources are processed in caller order.</summary>
    public sealed class FontLicenseReportOptions {
        /// <summary>Maximum number of document inputs visited. Default 16.</summary>
        public int MaxDocuments { get; init; } = 16;
        /// <summary>Maximum bytes admitted from a single document, including any BOM. Default 1 MiB.</summary>
        public int MaxDocumentBytes { get; init; } = 1_048_576;
        /// <summary>Maximum bytes admitted across all documents, including undecodable inputs. Default 4 MiB.</summary>
        public int MaxTotalDocumentBytes { get; init; } = 4_194_304;
        /// <summary>Maximum caller bindings interpreted per admitted document. Default 64.</summary>
        public int MaxBindingsPerDocument { get; init; } = 64;
        /// <summary>Maximum same-subject candidate pairs examined for potential conflicts. Default 16,384.</summary>
        public int MaxConflictComparisons { get; init; } = 16_384;
        /// <summary>Existing per-document recognition options, applied independently to each admitted source.</summary>
        public FontLicenseDocumentOptions DocumentOptions { get; init; } = new();
        /// <summary>Expression options for each name source and limits for XML expression probing.</summary>
        public FontSpdxOptions SpdxOptions { get; init; } = new();
        internal void Check() {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxDocuments);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxDocumentBytes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxTotalDocumentBytes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxBindingsPerDocument);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxConflictComparisons);
            ArgumentNullException.ThrowIfNull(DocumentOptions);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(DocumentOptions.MaxSourceCharacters);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(DocumentOptions.MaxEvidence);
            ArgumentNullException.ThrowIfNull(SpdxOptions);
            SpdxOptions.Check();
        }
    }
}
