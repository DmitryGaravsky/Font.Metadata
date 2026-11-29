using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Json;
using Spdx.Expressions;

namespace Fonts.Metadata.Tool {
    internal sealed partial class JsonReportWriter {
        void WriteLicenseEvidence(FontLicenseReport report) {
            writer.WriteStartObject("licenseEvidence");
            writer.WriteBoolean("isSourceComplete", report.IsSourceComplete);
            writer.WriteBoolean("isAnalysisComplete", report.IsAnalysisComplete);
            SpdxJson.WriteRegistry(writer, report.RegistryIdentity);
            writer.WriteStartArray("nameSources");
            foreach(var source in report.NameSources) {
                Checkpoint();
                writer.WriteStartObject();
                writer.WriteNumber("faceIndex", source.Face.Index);
                writer.WriteString("faceSource", ReportValues.Source(source.Face.Source));
                writer.WriteString("sourceStatus", ReportValues.Section(source.Face.NameTableStatus));
                writer.WriteStartArray("records");
                foreach(var record in source.Records)
                    WriteRecord(record);
                writer.WriteEndArray();
                writer.WriteStartArray("hints");
                foreach(var hint in source.LicenseAnalysis.Hints) {
                    Checkpoint();
                    writer.WriteStartObject();
                    writer.WriteString("identifier", hint.Identifier);
                    writer.WriteString("identifierKind", ReportValues.IdentifierKind(hint.IdentifierKind));
                    writer.WriteString("ruleId", hint.RuleId);
                    writer.WriteNumber("recordIndex", hint.SourceRecord.Index);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                WriteSpdx(source.SpdxAnalysis);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            if(report.XmlSource is { } xml)
                WriteLicenseXml(xml);
            else
                writer.WriteNull("xmlSource");
            writer.WriteStartArray("documents");
            foreach(var document in report.Documents)
                WriteLicenseDocument(document);
            writer.WriteEndArray();
            writer.WriteStartArray("conflicts");
            foreach(var conflict in report.Conflicts) {
                Checkpoint();
                writer.WriteStartObject();
                WriteEvidenceLocation("first", conflict.First);
                WriteEvidenceLocation("second", conflict.Second);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            WriteLicenseDiagnostics(report.Diagnostics);
            writer.WriteEndObject();
        }
        void WriteLicenseXml(FontLicenseXmlSource source) {
            writer.WriteStartObject("xmlSource");
            writer.WriteString("sourceStatus", ReportValues.Section(source.Metadata.Status));
            writer.WriteBoolean("isAnalysisComplete", source.IsAnalysisComplete);
            writer.WriteStartArray("values");
            foreach(var value in source.Values) {
                Checkpoint();
                writer.WriteStartObject();
                writer.WriteNumber("fieldIndex", value.FieldIndex);
                writer.WriteString("kind", EnumText(value.Kind));
                Number("textIndex", value.TextIndex);
                writer.WriteString("value", value.Value);
                writer.WriteString("language", value.Language);
                writer.WriteStartArray("recognitions");
                foreach(var recognition in value.Recognitions) {
                    Checkpoint();
                    writer.WriteStartObject();
                    writer.WriteString("ruleId", recognition.RuleId);
                    writer.WriteString("identifier", recognition.Identifier);
                    writer.WriteString("identifierKind", recognition.IdentifierKind is { } kind ? ReportValues.IdentifierKind(kind) : null);
                    Number("expressionStart", recognition.ExpressionStart);
                    Number("expressionLength", recognition.ExpressionText?.Length);
                    writer.WriteString("expressionText", recognition.ExpressionText);
                    writer.WriteString("parseStatus", recognition.ParseResult is { } parsed ? SpdxReportValues.Status(parsed.Status) : null);
                    SpdxJson.WriteDiagnostics(writer, "parseDiagnostics",
                        recognition.ParseResult?.Diagnostics ?? ReadOnlyCollection<SpdxDiagnostic>.Empty, Checkpoint);
                    writer.WritePropertyName("validation");
                    if(recognition.ValidationResult is { } validation)
                        SpdxJson.WriteValidation(writer, validation, Checkpoint);
                    else
                        writer.WriteNullValue();
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            WriteLicenseDiagnostics(source.Diagnostic is { } diagnostic ? [diagnostic] : []);
            writer.WriteEndObject();
        }
        void WriteLicenseDocument(FontLicenseDocumentSource source) {
            Checkpoint();
            writer.WriteStartObject();
            writer.WriteString("identity", source.Identity);
            writer.WriteString("kind", EnumText(source.Kind));
            writer.WriteString("sourceStatus", EnumText(source.Status));
            writer.WriteBoolean("isAnalysisComplete", source.IsAnalysisComplete);
            writer.WriteString("sha256", source.Sha256);
            writer.WriteString("text", source.Text);
            if(source.UndecodedBytes is { } bytes)
                writer.WriteBase64String("undecodedBase64", bytes.ToArray());
            else
                writer.WriteNull("undecodedBase64");
            writer.WriteStartArray("bindings");
            foreach(var binding in source.Bindings) {
                Checkpoint();
                writer.WriteStartObject();
                WriteScope(binding.Scope);
                writer.WriteString("basis", binding.Basis);
                if(binding.Section is { } section) {
                    writer.WriteStartObject("section");
                    writer.WriteNumber("start", section.Start);
                    writer.WriteNumber("length", section.Length);
                    writer.WriteEndObject();
                }
                else
                    writer.WriteNull("section");
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteStartArray("evidence");
            foreach(var fragment in source.Evidence) {
                Checkpoint();
                writer.WriteStartObject();
                writer.WritePropertyName("fragment");
                LicenseDocumentReport.WriteEvidence(writer, fragment.Evidence, Checkpoint);
                writer.WriteStartArray("bindingIndexes");
                foreach(int binding in fragment.BindingIndexes)
                    writer.WriteNumberValue(binding);
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            WriteLicenseDiagnostics(source.Diagnostics);
            if(source.RecognitionDiagnostic is { } diagnostic) {
                writer.WriteStartObject("recognitionDiagnostic");
                writer.WriteString("code", diagnostic.Code);
                writer.WriteString("message", diagnostic.Message);
                Number("sourceStart", diagnostic.SourceStart);
                Number("sourceLength", diagnostic.SourceLength);
                writer.WriteEndObject();
            }
            else
                writer.WriteNull("recognitionDiagnostic");
            writer.WriteEndObject();
        }
        void WriteLicenseDiagnostics(IReadOnlyList<FontLicenseReportDiagnostic> diagnostics) {
            writer.WriteStartArray("diagnostics");
            foreach(var diagnostic in diagnostics) {
                Checkpoint();
                writer.WriteStartObject();
                writer.WriteString("code", diagnostic.Code);
                writer.WriteString("message", diagnostic.Message);
                Number("bindingIndex", diagnostic.BindingIndex);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }
        void WriteEvidenceLocation(string key, FontLicenseEvidenceLocation location) {
            writer.WriteStartObject(key);
            writer.WriteString("kind", EnumText(location.Kind));
            writer.WriteNumber("sourceIndex", location.SourceIndex);
            writer.WriteNumber("evidenceIndex", location.EvidenceIndex);
            Number("recognitionIndex", location.RecognitionIndex);
            Number("bindingIndex", location.BindingIndex);
            WriteScope(location.Scope);
            writer.WriteEndObject();
        }
        void WriteScope(FontLicenseScope scope) {
            writer.WriteStartObject("scope");
            writer.WriteString("kind", EnumText(scope.Kind));
            writer.WriteString("faceSource", scope.FaceSource is { } face ? ReportValues.Source(face) : null);
            Number("faceIndex", scope.FaceIndex);
            writer.WriteString("familyName", scope.FamilyName);
            writer.WriteEndObject();
        }
        static string EnumText<T>(T value) where T : struct, Enum {
            return JsonNamingPolicy.CamelCase.ConvertName(value.ToString());
        }
    }
}
