using System;

namespace Fonts.Metadata {
    /// <summary>The subject identified for an item of evidence in a single inspection.</summary>
    public enum FontLicenseScopeKind {
        /// <summary>The relationship to the inspected font is unknown.</summary>
        Unknown,
        /// <summary>The inspected container as a whole.</summary>
        Container,
        /// <summary>An original face index within a specific face source.</summary>
        Face,
        /// <summary>A family identified explicitly by the caller.</summary>
        Family
    }
    /// <summary>Explicit subject of a source or document section.</summary>
    public sealed record FontLicenseScope {
        FontLicenseScope(FontLicenseScopeKind kind, FontFaceSource? faceSource = null, int? faceIndex = null, string? familyName = null) {
            Kind = kind;
            FaceSource = faceSource;
            FaceIndex = faceIndex;
            FamilyName = familyName;
        }
        /// <summary>Unestablished relationship to the inspected container.</summary>
        public static FontLicenseScope Unknown { get; } = new(FontLicenseScopeKind.Unknown);
        /// <summary>Scope of the entire inspected container.</summary>
        public static FontLicenseScope Container { get; } = new(FontLicenseScopeKind.Container);
        /// <summary>Scope of an original face index, including the EOT payload discriminator.</summary>
        public static FontLicenseScope ForFace(FontFaceSource source, int index) {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            if(!Enum.IsDefined(source))
                throw new ArgumentOutOfRangeException(nameof(source));
            return new FontLicenseScope(FontLicenseScopeKind.Face, source, index);
        }
        /// <summary>Scope of a caller-identified family. Names compare ordinally in the report.</summary>
        public static FontLicenseScope ForFamily(string familyName) {
            ArgumentException.ThrowIfNullOrWhiteSpace(familyName);
            return new FontLicenseScope(FontLicenseScopeKind.Family, familyName: familyName);
        }
        /// <summary>Type of subject.</summary>
        public FontLicenseScopeKind Kind { get; }
        /// <summary>Original face source for a face scope.</summary>
        public FontFaceSource? FaceSource { get; }
        /// <summary>Original face index for a face scope.</summary>
        public int? FaceIndex { get; }
        /// <summary>Caller-supplied family name for a family scope.</summary>
        public string? FamilyName { get; }
    }
    /// <summary>Zero-based half-open range measured in UTF-16 code units, including any leading BOM.</summary>
    public readonly record struct FontLicenseTextRange {
        /// <summary>Creates a nonnegative, representable UTF-16 range.</summary>
        public FontLicenseTextRange(int start, int length) {
            ArgumentOutOfRangeException.ThrowIfNegative(start);
            ArgumentOutOfRangeException.ThrowIfNegative(length);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(length, int.MaxValue - start);
            Start = start;
            Length = length;
        }
        /// <summary>Zero-based start offset.</summary>
        public int Start { get; }
        /// <summary>Number of UTF-16 code units.</summary>
        public int Length { get; }
        internal int End { get { return Start + Length; } }
    }
    /// <summary>A caller-provided association between part or all of a document and a subject.</summary>
    public sealed class FontLicenseDocumentBinding {
        /// <summary>Creates a binding. Null section applies the binding to the whole document.</summary>
        public FontLicenseDocumentBinding(FontLicenseScope scope, FontLicenseTextRange? section = null, string? basis = null) {
            ArgumentNullException.ThrowIfNull(scope);
            Scope = scope;
            Section = section;
            Basis = basis;
        }
        /// <summary>Subject identified by the caller, which may be unknown.</summary>
        public FontLicenseScope Scope { get; }
        /// <summary>Original UTF-16 section range, or null for the whole document.</summary>
        public FontLicenseTextRange? Section { get; }
        /// <summary>Optional caller-supplied explanation or reference for the association.</summary>
        public string? Basis { get; }
    }
}
