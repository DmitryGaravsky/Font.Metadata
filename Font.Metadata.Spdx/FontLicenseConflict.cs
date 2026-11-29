namespace Fonts.Metadata {
    /// <summary>Collection containing a declaration referenced by a potential conflict.</summary>
    public enum FontLicenseEvidenceKind {
        /// <summary>A hint in a name source's legacy license analysis.</summary>
        NameHint,
        /// <summary>A declaration in a name source's SPDX analysis.</summary>
        NameDeclaration,
        /// <summary>A recognition of a value in the container XML source.</summary>
        Xml,
        /// <summary>A fragment in an external document source.</summary>
        Document
    }
    /// <summary>One of the original declarations and its comparable subject.</summary>
    public sealed class FontLicenseEvidenceLocation {
        internal FontLicenseEvidenceLocation(FontLicenseEvidenceKind kind, int sourceIndex, int evidenceIndex,
            FontLicenseScope scope, int? recognitionIndex = null, int? bindingIndex = null) {
            Kind = kind;
            SourceIndex = sourceIndex;
            EvidenceIndex = evidenceIndex;
            Scope = scope;
            RecognitionIndex = recognitionIndex;
            BindingIndex = bindingIndex;
        }
        /// <summary>Collection in which to find the declaration.</summary>
        public FontLicenseEvidenceKind Kind { get; }
        /// <summary>Index into name sources or documents, or zero for the single XML source.</summary>
        public int SourceIndex { get; }
        /// <summary>Index into the specific hint, declaration, XML value, or document evidence collection.</summary>
        public int EvidenceIndex { get; }
        /// <summary>Index into an XML value's recognitions, when applicable.</summary>
        public int? RecognitionIndex { get; }
        /// <summary>Index into the document's bindings, when applicable.</summary>
        public int? BindingIndex { get; }
        /// <summary>Original subject supplied by the source or caller.</summary>
        public FontLicenseScope Scope { get; }
    }
    /// <summary>Potential disagreement between two comparable declarations with disjoint recognized alternatives.</summary>
    public sealed class FontLicenseConflict {
        internal FontLicenseConflict(FontLicenseEvidenceLocation first, FontLicenseEvidenceLocation second) {
            First = first;
            Second = second;
        }
        /// <summary>Earlier recognized declaration.</summary>
        public FontLicenseEvidenceLocation First { get; }
        /// <summary>Later recognized declaration.</summary>
        public FontLicenseEvidenceLocation Second { get; }
    }
}
