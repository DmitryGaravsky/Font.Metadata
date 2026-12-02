using System;

namespace Fonts.Metadata {
    /// <summary>Immutable reader settings. Each operation has independent mutable processing state.</summary>
    public sealed class FontReadOptions {
        /// <summary>The supported container format whose signature the reader must match, or null for automatic recognition.</summary>
        /// <remarks>Inspection returns NotRecognized on a signature mismatch. Unknown and undefined values are invalid arguments.</remarks>
        public FontFormat? ExpectedFormat { get; init; }
        /// <summary>Include validated table directory declarations in source order for each face.</summary>
        public bool IncludeTableInventory { get; init; }
        /// <summary>Resource limits, shared safely because their properties are init-only.</summary>
        public FontReadLimits Limits { get; init; } = new FontReadLimits();
        /// <summary>Read Unicode scalar ranges from a supported cmap subtable for each face.</summary>
        public bool IncludeUnicodeCoverage { get; init; }
        /// <summary>Read design axes from the fvar table of each face.</summary>
        public bool IncludeVariationAxes { get; init; }
        internal FontReadLimits Validate() {
            if(ExpectedFormat is FontFormat expected)
                FontMetadataReader.ValidateExpectedFormat(expected, nameof(ExpectedFormat));
            ArgumentNullException.ThrowIfNull(Limits);
            Limits.Validate();
            return Limits;
        }
    }
}
