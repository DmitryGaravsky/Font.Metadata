using System.Collections.Generic;
using Fonts.Metadata.Internal;
using Spdx.Expressions;

namespace Fonts.Metadata {
    /// <summary>Source-preserving license evidence for one inspected font and explicitly supplied documents.</summary>
    public sealed class FontLicenseReport {
        internal FontLicenseReport(FontInspectionResult inspection, SpdxRegistryIdentity registry,
            List<FontLicenseNameSource> names, FontLicenseXmlSource? xml, List<FontLicenseDocumentSource> documents,
            List<FontLicenseConflict> conflicts, List<FontLicenseReportDiagnostic> diagnostics, bool sourceComplete, bool analysisComplete) {
            Inspection = inspection;
            RegistryIdentity = registry;
            NameSources = ResultList<FontLicenseNameSource>.Snapshot(names);
            XmlSource = xml;
            Documents = ResultList<FontLicenseDocumentSource>.Snapshot(documents);
            Conflicts = ResultList<FontLicenseConflict>.Snapshot(conflicts);
            Diagnostics = ResultList<FontLicenseReportDiagnostic>.Snapshot(diagnostics);
            IsSourceComplete = sourceComplete;
            IsAnalysisComplete = analysisComplete;
        }
        /// <summary>The original inspection, including read status and diagnostics.</summary>
        public FontInspectionResult Inspection { get; }
        /// <summary>Registry used for expression validation.</summary>
        public SpdxRegistryIdentity RegistryIdentity { get; }
        /// <summary>One name source per available face entry, in inspection order.</summary>
        public IReadOnlyList<FontLicenseNameSource> NameSources { get; }
        /// <summary>One WOFF XML source for the entire container when its section status is available.</summary>
        public FontLicenseXmlSource? XmlSource { get; }
        /// <summary>Visited external inputs in caller order. One source entry per visited input.</summary>
        public IReadOnlyList<FontLicenseDocumentSource> Documents { get; }
        /// <summary>Pairs of recognized declarations with disjoint SPDX alternatives on comparable subjects.</summary>
        public IReadOnlyList<FontLicenseConflict> Conflicts { get; }
        /// <summary>Summary-level limits. Source-specific diagnostics are retained with their source.</summary>
        public IReadOnlyList<FontLicenseReportDiagnostic> Diagnostics { get; }
        /// <summary>Whether the inspection and acquisition of the requested document sources completed.</summary>
        public bool IsSourceComplete { get; }
        /// <summary>Whether analysis of the available sources and applicable comparisons completed within budget.</summary>
        public bool IsAnalysisComplete { get; }
    }
    /// <summary>License-related decoded name records and their existing independent analyses.</summary>
    public sealed class FontLicenseNameSource {
        internal FontLicenseNameSource(FontMetadata.Face face, List<FontMetadata.NameRecord> records,
            FontLicenseAnalysis hints, FontSpdxAnalysis spdx) {
            Face = face;
            Records = ResultList<FontMetadata.NameRecord>.Snapshot(records);
            LicenseAnalysis = hints;
            SpdxAnalysis = spdx;
        }
        /// <summary>The original face, including its collection index, source and name-table status.</summary>
        public FontMetadata.Face Face { get; }
        /// <summary>Every available ID 13 or 14 record, including unrecognized and repeated values.</summary>
        public IReadOnlyList<FontMetadata.NameRecord> Records { get; }
        /// <summary>Legacy finite-rule hints, linked to their original records.</summary>
        public FontLicenseAnalysis LicenseAnalysis { get; }
        /// <summary>SPDX declaration attempts and adapter diagnostics, linked to their original records.</summary>
        public FontSpdxAnalysis SpdxAnalysis { get; }
    }
    /// <summary>A stable diagnostic raised by acquisition, binding, or summary work limits.</summary>
    public sealed class FontLicenseReportDiagnostic {
        internal FontLicenseReportDiagnostic(string code, string message, int? bindingIndex = null) {
            Code = code;
            Message = message;
            BindingIndex = bindingIndex;
        }
        /// <summary>Machine-readable identifier.</summary>
        public string Code { get; }
        /// <summary>English display text.</summary>
        public string Message { get; }
        /// <summary>Zero-based index into the source bindings when the diagnostic concerns one binding.</summary>
        public int? BindingIndex { get; }
    }
}
