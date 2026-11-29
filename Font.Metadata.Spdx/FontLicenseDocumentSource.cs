using System.Collections.Generic;
using System.Collections.ObjectModel;
using Fonts.Metadata.Internal;

namespace Fonts.Metadata {
    /// <summary>Source availability and analysis of one explicitly supplied external document.</summary>
    public sealed class FontLicenseDocumentSource {
        internal FontLicenseDocumentSource(FontLicenseDocumentInput input, FontLicenseDocumentSourceStatus status,
            string? sha256, string? text, byte[]? undecodedBytes, List<FontLicenseDocumentBinding> bindings,
            List<FontLicenseDocumentFragment> evidence, bool complete, List<FontLicenseReportDiagnostic> diagnostics,
            FontLicenseDocumentDiagnostic? recognitionDiagnostic) {
            Identity = input.Identity;
            Kind = input.Kind;
            Status = status;
            Sha256 = sha256;
            Text = text;
            UndecodedBytes = undecodedBytes == null ? null : new ResultList<byte>(undecodedBytes);
            Bindings = ResultList<FontLicenseDocumentBinding>.Snapshot(bindings);
            Evidence = ResultList<FontLicenseDocumentFragment>.Snapshot(evidence);
            IsAnalysisComplete = complete;
            Diagnostics = ResultList<FontLicenseReportDiagnostic>.Snapshot(diagnostics);
            RecognitionDiagnostic = recognitionDiagnostic;
        }
        /// <summary>Original caller-supplied identity.</summary>
        public string Identity { get; }
        /// <summary>Original caller-supplied document role.</summary>
        public FontLicenseDocumentKind Kind { get; }
        /// <summary>Whether the original source and its UTF-8 decoding are available.</summary>
        public FontLicenseDocumentSourceStatus Status { get; }
        /// <summary>Lowercase SHA-256 of the complete admitted original bytes, including any BOM.</summary>
        public string? Sha256 { get; }
        /// <summary>Entire original decoded text, preserving any BOM and line endings.</summary>
        public string? Text { get; }
        /// <summary>Original admitted bytes when UTF-8 decoding failed.</summary>
        public IReadOnlyList<byte>? UndecodedBytes { get; }
        /// <summary>Caller associations retained within the binding limit, including invalid ranges.</summary>
        public IReadOnlyList<FontLicenseDocumentBinding> Bindings { get; }
        /// <summary>Recognized fragments and their applicable binding indexes.</summary>
        public IReadOnlyList<FontLicenseDocumentFragment> Evidence { get; }
        /// <summary>Whether analysis ran and finished within limits with verifiable binding ranges.</summary>
        public bool IsAnalysisComplete { get; }
        /// <summary>Source and binding diagnostics.</summary>
        public IReadOnlyList<FontLicenseReportDiagnostic> Diagnostics { get; }
        /// <summary>Work-limit diagnostic produced by the underlying document analyzer.</summary>
        public FontLicenseDocumentDiagnostic? RecognitionDiagnostic { get; }
    }
    /// <summary>A document finding linked to all caller bindings that cover its entire original fragment.</summary>
    public sealed class FontLicenseDocumentFragment {
        internal FontLicenseDocumentFragment(FontLicenseDocumentEvidence evidence, List<int> bindingIndexes) {
            Evidence = evidence;
            BindingIndexes = bindingIndexes.Count == 0 ? ReadOnlyCollection<int>.Empty : ResultList<int>.Snapshot(bindingIndexes);
        }
        /// <summary>Original document recognition result with UTF-16 coordinates and exact text.</summary>
        public FontLicenseDocumentEvidence Evidence { get; }
        /// <summary>Indexes into the document's bindings. An empty list leaves the relationship unknown.</summary>
        public IReadOnlyList<int> BindingIndexes { get; }
    }
}
