using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Fonts.Metadata;
using Spdx.Expressions;

namespace FontScaExample {
    sealed class BomWriter(JsonSerializerOptions json) {
        const string FontRef = "font";
        const string Schema = "https://cyclonedx.org/schema/bom-1.6.schema.json";
        public object Create(string identity, string sha256, FontLicenseReport report) {
            var inspection = report.Inspection;
            var faces = report.NameSources.Select(CreateFace).ToArray();
            var faceRefs = faces.Select(face => face.BomRef).ToHashSet(StringComparer.Ordinal);
            var properties = new List<Property> {
                Pack("inspection", new {
                    inspection.Status, format = inspection.Metadata?.Format,
                    eotHeaderStatus = inspection.Metadata?.EotHeaderStatus, eot = inspection.Metadata?.Eot, inspection.Diagnostics,
                    report.IsSourceComplete, report.IsAnalysisComplete, report.RegistryIdentity,
                    report.Conflicts, reportDiagnostics = report.Diagnostics
                })
            };
            if(report.XmlSource is { } xml)
                properties.Add(Pack("woff-xml", new {
                    status = xml.Metadata.Status,
                    xml.IsAnalysisComplete,
                    xml.Diagnostic,
                    bytesBase64 = xml.Metadata.XmlBytes?.ToArray(),
                    xml.Metadata.Fields,
                    values = xml.Values.Select(value => new {
                        value.FieldIndex,
                        value.TextIndex,
                        value.Kind,
                        value.Value,
                        value.Language,
                        recognitions = value.Recognitions.Select(recognition => new {
                            recognition.RuleId,
                            recognition.Identifier,
                            recognition.IdentifierKind,
                            recognition.ExpressionStart,
                            expressionLength = recognition.ExpressionText?.Length,
                            recognition.ExpressionText,
                            expression = ExpressionDetails(recognition.ParseResult, recognition.ValidationResult)
                        })
                    })
                }));
            var font = new Component("file", FontRef, identity, properties) {
                Hashes = [new("SHA-256", sha256)],
                Evidence = new([new(identity)]),
                Components = faces
            };
            var components = new List<Component> { font };
            components.AddRange(report.Documents.Select((document, index) => CreateDocument(document, index, faceRefs)));
            return new Bom(Schema, "CycloneDX", "1.6", 1, components);
        }
        Component CreateFace(FontLicenseNameSource source, int sourceIndex) {
            var face = source.Face;
            var spdx = source.SpdxAnalysis;
            string faceRef = FaceRef(face.Source, face.Index);
            string? name = new[] { face.FullName, face.PostScriptName, face.FamilyName }
                .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
            var evidence = Pack("name-source", new {
                sourceIndex,
                face.Source,
                face.Index,
                face.FamilyName,
                face.SubfamilyName,
                face.NameTableStatus,
                face.Os2TableStatus,
                face.HeadTableStatus,
                face.MaxpTableStatus,
                nameSourceComplete = source.LicenseAnalysis.IsSourceComplete,
                spdx.IsAnalysisComplete,
                spdx.DiagnosticsTruncated,
                source.Records,
                hints = source.LicenseAnalysis.Hints.Select(hint => new {
                    hint.RuleId,
                    hint.Identifier,
                    hint.IdentifierKind,
                    recordIndex = hint.SourceRecord.Index
                }),
                declarations = spdx.Declarations.Select(declaration => new {
                    declaration.RuleId,
                    recordIndex = declaration.SourceRecord.Index,
                    declaration.SourceStart,
                    declaration.SourceLength,
                    declaration.ExpressionText,
                    expression = ExpressionDetails(declaration.ParseResult, declaration.ValidationResult)
                }),
                diagnostics = spdx.Diagnostics.Select(diagnostic => new {
                    diagnostic.Code,
                    diagnostic.Message,
                    recordIndex = diagnostic.SourceRecord.Index
                })
            });
            return new Component("data", faceRef, name ?? $"Face {face.Index} ({face.Source})", [evidence]) { Version = face.Version };
        }
        Component CreateDocument(FontLicenseDocumentSource source, int sourceIndex, HashSet<string> faceRefs) {
            var evidence = Pack("document-source", new {
                sourceIndex,
                source.Identity,
                source.Kind,
                source.Status,
                source.IsAnalysisComplete,
                source.Text,
                undecodedBase64 = source.UndecodedBytes?.ToArray(),
                bindings = source.Bindings.Select(binding => new {
                    binding.Scope,
                    binding.Section,
                    binding.Basis,
                    targetRef = TargetRef(binding.Scope, faceRefs)
                }),
                evidence = source.Evidence.Select(fragment => new {
                    fragment.BindingIndexes,
                    fragment.Evidence.Origin,
                    fragment.Evidence.Identifier,
                    fragment.Evidence.SourceStart,
                    fragment.Evidence.SourceLength,
                    fragment.Evidence.SourceText,
                    fragment.Evidence.ExpressionStart,
                    fragment.Evidence.ExpressionLength,
                    fragment.Evidence.ExpressionText,
                    expression = ExpressionDetails(fragment.Evidence.ParseResult, fragment.Evidence.ValidationResult)
                }),
                source.Diagnostics,
                source.RecognitionDiagnostic
            });
            return new Component("file", FormattableString.Invariant($"document:{sourceIndex}"), source.Identity, [evidence]) {
                Hashes = source.Sha256 is { } sha256 ? [new("SHA-256", sha256)] : null,
                Evidence = new([new(source.Identity)])
            };
        }
        Property Pack(string name, object value) {
            return new Property($"font-metadata:sca:v1:{name}", JsonSerializer.Serialize(value, json));
        }
        static string? TargetRef(FontLicenseScope scope, HashSet<string> faceRefs) {
            if(scope.Kind == FontLicenseScopeKind.Container)
                return FontRef;
            if(scope.FaceSource is { } source && scope.FaceIndex is { } index) {
                string faceRef = FaceRef(source, index);
                if(faceRefs.Contains(faceRef))
                    return faceRef;
            }
            return null;
        }
        static string FaceRef(FontFaceSource source, int index) {
            return FormattableString.Invariant($"font:face:{JsonNamingPolicy.CamelCase.ConvertName(source.ToString())}:{index}");
        }
        static object? ExpressionDetails(SpdxParseResult? parse, SpdxValidationResult? validation) {
            if(parse is null)
                return null;
            return new { parse.Status, parse.Diagnostics, validation };
        }
        sealed record Bom([property: JsonPropertyName("$schema")] string Schema, string BomFormat, string SpecVersion,
            int Version, IReadOnlyList<Component> Components);
        sealed record Component(string Type, [property: JsonPropertyName("bom-ref")] string BomRef, string Name,
            IReadOnlyList<Property> Properties) {
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public string? Version { get; init; }
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public Hash[]? Hashes { get; init; }
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public Component[]? Components { get; init; }
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public Evidence? Evidence { get; init; }
        }
        sealed record Hash(string Alg, string Content);
        sealed record Evidence(Occurrence[] Occurrences);
        sealed record Occurrence(string Location);
        sealed record Property(string Name, string Value);
    }
}
