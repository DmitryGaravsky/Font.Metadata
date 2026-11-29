using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Spdx.Expressions;

namespace Fonts.Metadata {
    /// <summary>Combines already-inspected font evidence and explicitly supplied documents without performing I/O.</summary>
    public static class FontLicenseReportAnalyzer {
        const string DocumentCountMessage = "The document count limit omitted subsequent input sources.";
        const string DocumentBytesMessage = "The document exceeds the per-document byte limit.";
        const string TotalBytesMessage = "The document exceeds the remaining aggregate document byte budget.";
        const string BindingCountMessage = "The document binding limit omitted subsequent bindings.";
        const string BindingRangeMessage = "The binding section falls outside the decoded document.";
        const string EncodingMessage = "The document contains invalid UTF-8.";
        static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        /// <summary>Analyzes name, XML, and external evidence using the caller's explicit registry and document bindings.</summary>
        /// <remarks>The supplied list and byte memory must remain stable for the duration of the call.</remarks>
        /// <exception cref="ArgumentNullException">A required argument, nested option, or visited document is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">An option limit is outside its documented range.</exception>
        /// <exception cref="OperationCanceledException">Cancellation was requested.</exception>
        public static FontLicenseReport Analyze(FontInspectionResult inspection, SpdxLicenseRegistry registry,
            IReadOnlyList<FontLicenseDocumentInput>? documents = null, FontLicenseReportOptions? options = null,
            CancellationToken cancellationToken = default) {
            ArgumentNullException.ThrowIfNull(inspection);
            ArgumentNullException.ThrowIfNull(registry);
            options ??= new FontLicenseReportOptions();
            options.Check();
            cancellationToken.ThrowIfCancellationRequested();
            var names = new List<FontLicenseNameSource>();
            var sources = new List<FontLicenseDocumentSource>();
            var diagnostics = new List<FontLicenseReportDiagnostic>();
            bool sourceComplete = inspection.Status == FontReadStatus.Complete;
            bool analysisComplete = true;
            foreach(var face in inspection.Faces) {
                cancellationToken.ThrowIfCancellationRequested();
                var records = new List<FontMetadata.NameRecord>();
                foreach(var record in face.NameRecords) {
                    cancellationToken.ThrowIfCancellationRequested();
                    if(record.NameId is 13 or 14)
                        records.Add(record);
                }
                var hints = FontLicenseAnalyzer.Analyze(face, cancellationToken);
                var spdx = FontSpdxAnalyzer.Analyze(face, registry, options.SpdxOptions, cancellationToken);
                names.Add(new FontLicenseNameSource(face, records, hints, spdx));
                analysisComplete &= spdx.IsAnalysisComplete;
            }
            FontLicenseXmlSource? xml = null;
            if(inspection.Metadata?.XmlMetadata is { } metadata) {
                xml = FontLicenseXmlAnalyzer.Analyze(metadata, registry, options.SpdxOptions, cancellationToken);
                analysisComplete &= xml.IsAnalysisComplete;
            }
            if(documents != null) {
                int count = Math.Min(documents.Count, options.MaxDocuments);
                if(count < documents.Count) {
                    sourceComplete = analysisComplete = false;
                    diagnostics.Add(new FontLicenseReportDiagnostic("FLR_DOCUMENT_COUNT_LIMIT", DocumentCountMessage));
                }
                int remaining = options.MaxTotalDocumentBytes;
                for(int index = 0; index < count; index++) {
                    cancellationToken.ThrowIfCancellationRequested();
                    var document = documents[index];
                    ArgumentNullException.ThrowIfNull(document);
                    var source = AnalyzeDocument(document, registry, options, ref remaining, cancellationToken);
                    sources.Add(source);
                    sourceComplete &= source.Status == FontLicenseDocumentSourceStatus.Complete;
                    analysisComplete &= source.IsAnalysisComplete;
                }
            }
            var conflicts = FontLicenseConflictFinder.Find(inspection, registry, names, xml, sources, options.MaxConflictComparisons,
                diagnostics, cancellationToken);
            analysisComplete &= diagnostics.Count == 0;
            cancellationToken.ThrowIfCancellationRequested();
            return new FontLicenseReport(inspection, registry.Identity, names, xml, sources, conflicts, diagnostics, sourceComplete, analysisComplete);
        }
        static FontLicenseDocumentSource AnalyzeDocument(FontLicenseDocumentInput input, SpdxLicenseRegistry registry,
            FontLicenseReportOptions options, ref int remaining, CancellationToken token) {
            var diagnostics = new List<FontLicenseReportDiagnostic>();
            var bindings = new List<FontLicenseDocumentBinding>();
            var evidence = new List<FontLicenseDocumentFragment>();
            int bindingCount = Math.Min(input.Bindings.Count, options.MaxBindingsPerDocument);
            if(bindingCount < input.Bindings.Count)
                diagnostics.Add(new FontLicenseReportDiagnostic("FLR_BINDING_COUNT_LIMIT", BindingCountMessage));
            for(int index = 0; index < bindingCount; index++)
                bindings.Add(input.Bindings[index]);
            if(input.Status != FontLicenseDocumentSourceStatus.Complete) {
                string code = input.Status == FontLicenseDocumentSourceStatus.IoError ? "FLR_DOCUMENT_IO" : "FLR_DOCUMENT_INPUT_LIMIT";
                diagnostics.Add(new FontLicenseReportDiagnostic(code, input.Message!));
                return Unavailable(input.Status);
            }
            var bytes = input.Bytes.Span;
            if(bytes.Length > options.MaxDocumentBytes || bytes.Length > remaining) {
                bool perDocument = bytes.Length > options.MaxDocumentBytes;
                diagnostics.Add(perDocument ? new FontLicenseReportDiagnostic("FLR_DOCUMENT_BYTE_LIMIT", DocumentBytesMessage) :
                    new FontLicenseReportDiagnostic("FLR_TOTAL_DOCUMENT_BYTE_LIMIT", TotalBytesMessage));
                return Unavailable(FontLicenseDocumentSourceStatus.LimitExceeded);
            }
            remaining -= bytes.Length;
            string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
            string text;
            try {
                // Preserve a UTF-8 BOM as U+FEFF so evidence offsets round-trip through the decoded text.
                text = StrictUtf8.GetString(bytes);
            }
            catch(DecoderFallbackException) {
                diagnostics.Add(new FontLicenseReportDiagnostic("FLR_DOCUMENT_INVALID_UTF8", EncodingMessage));
                return new FontLicenseDocumentSource(input, FontLicenseDocumentSourceStatus.InvalidUtf8, hash, null, bytes.ToArray(),
                    bindings, evidence, false, diagnostics, null);
            }
            var valid = new bool[bindings.Count];
            for(int index = 0; index < bindings.Count; index++) {
                token.ThrowIfCancellationRequested();
                valid[index] = bindings[index].Section is not { } range || range.End <= text.Length;
                if(!valid[index])
                    diagnostics.Add(new FontLicenseReportDiagnostic("FLR_BINDING_RANGE", BindingRangeMessage, index));
            }
            var analysis = FontLicenseDocumentAnalyzer.Analyze(text, registry, options.DocumentOptions, token);
            foreach(var item in analysis.Evidence) {
                token.ThrowIfCancellationRequested();
                var matched = new List<int>();
                int end = item.SourceStart + item.SourceLength;
                for(int index = 0; index < bindings.Count; index++) {
                    if(valid[index] && (bindings[index].Section is not { } range ||
                        item.SourceStart >= range.Start && end <= range.End))
                        matched.Add(index);
                }
                evidence.Add(new FontLicenseDocumentFragment(item, matched));
            }
            return new FontLicenseDocumentSource(input, FontLicenseDocumentSourceStatus.Complete, hash, text, null, bindings,
                evidence, analysis.IsAnalysisComplete && diagnostics.Count == 0, diagnostics, analysis.Diagnostic);
            FontLicenseDocumentSource Unavailable(FontLicenseDocumentSourceStatus status) {
                return new FontLicenseDocumentSource(input, status, null, null, null, bindings, evidence, false, diagnostics, null);
            }
        }
    }
}
