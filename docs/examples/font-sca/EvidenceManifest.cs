using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Fonts.Metadata;

namespace FontScaExample {
    sealed record EvidenceManifest {
        public string? FontIdentity { get; init; }
        public DocumentSpec[] Documents { get; init; } = [];
        public async Task<IReadOnlyList<FontLicenseDocumentInput>> ReadDocumentsAsync(string? manifestPath,
            FontLicenseReportOptions options) {
            if(FontIdentity is not null && string.IsNullOrWhiteSpace(FontIdentity))
                throw new JsonException("Font identity must contain text.");
            if(Documents is null || Documents.Length > options.MaxDocuments)
                throw new JsonException($"Supply an array of up to {options.MaxDocuments} documents.");
            var inputs = new List<FontLicenseDocumentInput>(Documents.Length);
            var identities = new HashSet<string>(StringComparer.Ordinal);
            var basePath = manifestPath is null ? Directory.GetCurrentDirectory() : Path.GetDirectoryName(manifestPath)!;
            foreach(var document in Documents) {
                if(document is null || string.IsNullOrWhiteSpace(document.Path) || document.Bindings is null)
                    throw new JsonException("Each document needs a path and a bindings array if bindings are supplied.");
                string identity = document.Identity ?? document.Path;
                if(string.IsNullOrWhiteSpace(identity) || !identities.Add(identity))
                    throw new JsonException("Document identities must contain text and be unique.");
                if(document.Bindings.Length > options.MaxBindingsPerDocument)
                    throw new JsonException($"Supply up to {options.MaxBindingsPerDocument} bindings per document.");
                var bindings = Array.ConvertAll(document.Bindings, binding => binding?.ToBinding()
                    ?? throw new JsonException("Expected a document binding object."));
                string path = Path.GetFullPath(document.Path, basePath);
                inputs.Add(await ReadDocumentAsync(path, identity, document.Kind, bindings, options.MaxDocumentBytes));
            }
            return inputs;
        }
        static async Task<FontLicenseDocumentInput> ReadDocumentAsync(string path, string identity, FontLicenseDocumentKind kind,
            FontLicenseDocumentBinding[] bindings, int maxBytes) {
            try {
                using(var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, useAsync: true)) {
                    long length = file.Length;
                    if(length > maxBytes)
                        return FontLicenseDocumentInput.Unavailable(identity, kind, FontLicenseDocumentSourceStatus.LimitExceeded,
                            $"Document exceeds the {maxBytes}-byte input limit.", bindings);
                    var bytes = new byte[(int)length];
                    await file.ReadExactlyAsync(bytes);
                    return new FontLicenseDocumentInput(identity, kind, bytes, bindings);
                }
            }
            catch(Exception error) when(error is IOException or UnauthorizedAccessException) {
                return FontLicenseDocumentInput.Unavailable(identity, kind, FontLicenseDocumentSourceStatus.IoError, error.Message, bindings);
            }
        }
    }
    sealed record DocumentSpec {
        public required string Path { get; init; }
        public string? Identity { get; init; }
        public required FontLicenseDocumentKind Kind { get; init; }
        public BindingSpec[] Bindings { get; init; } = [];
    }
    sealed record BindingSpec {
        public required FontLicenseScopeKind Scope { get; init; }
        public FontFaceSource? FaceSource { get; init; }
        public int? FaceIndex { get; init; }
        public string? FamilyName { get; init; }
        public SectionSpec? Section { get; init; }
        public string? Basis { get; init; }
        public FontLicenseDocumentBinding ToBinding() {
            var subject = Scope switch {
                FontLicenseScopeKind.Unknown when FaceSource is null && FaceIndex is null && FamilyName is null => FontLicenseScope.Unknown,
                FontLicenseScopeKind.Container when FaceSource is null && FaceIndex is null && FamilyName is null => FontLicenseScope.Container,
                FontLicenseScopeKind.Face when FaceSource is { } source && FaceIndex is { } index && FamilyName is null =>
                    FontLicenseScope.ForFace(source, index),
                FontLicenseScopeKind.Family when FamilyName is { } family && FaceSource is null && FaceIndex is null =>
                    FontLicenseScope.ForFamily(family),
                _ => throw new JsonException("A face binding needs faceSource and faceIndex and a family binding needs familyName.")
            };
            FontLicenseTextRange? range = Section is { } section ? new FontLicenseTextRange(section.Start, section.Length) : null;
            return new FontLicenseDocumentBinding(subject, range, Basis);
        }
    }
    sealed record SectionSpec {
        public required int Start { get; init; }
        public required int Length { get; init; }
    }
}
