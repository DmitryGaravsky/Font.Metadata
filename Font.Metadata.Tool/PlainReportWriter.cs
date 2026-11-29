using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using Spdx.Expressions;

namespace Fonts.Metadata.Tool {
    internal sealed class PlainReportWriter : ReportWriter {
        const string SpdxNotice = "SPDX expressions are source evidence, not a license decision; references remain unresolved.";
        const string LicenseNotice = "License hints are evidence, not a license decision; empty hints do not prove absence of a license.";
        readonly SpdxLicenseRegistry? registry;
        readonly FontSpdxOptions spdxOptions = new();
        readonly StreamWriter writer;
        bool first = true;
        internal PlainReportWriter(Stream output, CommandOptions options, CancellationToken token, SpdxLicenseRegistry? registry = null) : base(options, token) {
            this.registry = registry;
            writer = new StreamWriter(output, new UTF8Encoding(false), leaveOpen: true);
        }
        internal static string Escape(string? value) {
            return JsonSerializer.Serialize(value);
        }
        internal override void Begin() {
            if(Options.AnalyzeLicenses)
                writer.WriteLine(LicenseNotice);
            if(Options.AnalyzeSpdx) {
                writer.WriteLine(SpdxNotice);
                writer.WriteLine($"SPDX catalogue: {Escape(registry!.Identity.LicenseListVersion)}; profile font-name13-v1 / SPDX-2.3.1");
            }
        }
        internal override void Write(SourceResult result) {
            Token.ThrowIfCancellationRequested();
            if(!first)
                writer.WriteLine();
            first = false;
            writer.WriteLine($"Source: {result.Source.Kind} {Escape(result.Source.Path)}");
            writer.WriteLine($"Status: {(result.Error == null ? ReportValues.Status(result.Inspection!.Status) : "ioError")}");
            if(result.Inspection?.Metadata is { } metadata)
                WriteMetadata(metadata);
            else
                writer.WriteLine("Metadata: null");
            if(result.Error != null) {
                writer.WriteLine($"Diagnostics:\n  error CLI_IO_ERROR (io): {Escape(result.Error)}");
            }
            else if(result.Inspection!.Diagnostics.Count == 0) {
                writer.WriteLine("Diagnostics: none");
            }
            else {
                writer.WriteLine("Diagnostics:");
                foreach(var diagnostic in result.Inspection.Diagnostics) {
                    Token.ThrowIfCancellationRequested();
                    writer.WriteLine($"  {ReportValues.Severity(diagnostic.Severity)} {diagnostic.Code} ({ReportValues.Category(diagnostic.Category)}): {Escape(diagnostic.Message)}");
                    if(diagnostic.LimitReason != null)
                        writer.WriteLine($"    Limit: {diagnostic.LimitReason}");
                    writer.WriteLine($"    Face={Number(diagnostic.FaceIndex)}, table={Escape(diagnostic.TableTag)}, byteOffset={Number(diagnostic.ByteOffset)}, tableByteOffset={Number(diagnostic.TableByteOffset)}");
                }
            }
            writer.Flush();
        }
        void WriteMetadata(FontMetadata metadata) {
            writer.WriteLine($"Format: {ReportValues.Format(metadata.Format)}");
            writer.WriteLine($"EOT header status: {ReportValues.Section(metadata.EotHeaderStatus)}");
            if(metadata.XmlMetadata is { } xml) {
                writer.WriteLine($"Extended XML metadata: {ReportValues.Section(xml.Status)}");
                writer.WriteLine($"  Verified XML bytes: {Number(xml.XmlBytes?.Count)}");
                foreach(var field in xml.Fields)
                    WriteXmlField(field, "  ");
            }
            if(metadata.Format == FontFormat.Eot) {
                if(metadata.Eot is not { } eot) {
                    writer.WriteLine("EOT header: null");
                }
                else {
                    writer.WriteLine("EOT header:");
                    writer.WriteLine($"  Format version: {Hex(eot.FormatVersion, 8)}");
                    writer.WriteLine($"  Flags: {Hex(eot.Flags, 8)}");
                    writer.WriteLine($"  Embedding permissions (raw): {Hex(eot.EmbeddingPermissions, 4)}");
                    writer.WriteLine($"  Family name: {Escape(eot.FamilyName)}");
                    writer.WriteLine($"  Style name: {Escape(eot.StyleName)}");
                    writer.WriteLine($"  Full name: {Escape(eot.FullName)}");
                    writer.WriteLine($"  Version: {Escape(eot.Version)}");
                    writer.WriteLine($"  EUDC code page: {Number(eot.EudcCodePage)}");
                    writer.WriteLine($"  EUDC flags: {Hex(eot.EudcFlags, 8)}");
                    writer.WriteLine($"  EUDC font data size: {Number(eot.EudcFontDataSize)}");
                }
            }
            foreach(var face in metadata.Faces) {
                Token.ThrowIfCancellationRequested();
                writer.WriteLine($"Face {Number(face.Index)}:");
                writer.WriteLine($"  Source: {ReportValues.Source(face.Source)}");
                writer.WriteLine($"  SFNT flavor: {Hex(face.SfntFlavor, 8)}");
                writer.WriteLine($"  Name table: {ReportValues.Section(face.NameTableStatus)}");
                writer.WriteLine($"  OS/2 table: {ReportValues.Section(face.Os2TableStatus)}");
                writer.WriteLine($"  head: {ReportValues.Section(face.HeadTableStatus)}");
                if(face.Head is { } head) {
                    writer.WriteLine($"    fontRevision={head.FontRevision}, created={head.Created}, modified={head.Modified}");
                    writer.WriteLine($"    unitsPerEm={head.UnitsPerEm}, flags={head.Flags}, macStyle={head.MacStyle}");
                }
                writer.WriteLine($"  maxp: {ReportValues.Section(face.MaxpTableStatus)}, glyphCount={Number(face.GlyphCount)}");
                if(face.TableInventory is { } inventory) {
                    writer.WriteLine($"  Table inventory: {ReportValues.Section(inventory.Status)}");
                    foreach(var entry in inventory.Entries) {
                        Token.ThrowIfCancellationRequested();
                        writer.WriteLine($"    {Escape(entry.Tag)} length={entry.Length}, storedLength={entry.StoredLength}, compressed={entry.IsCompressed}, transformed={entry.IsTransformed}, transformVersion={Number(entry.TransformVersion)}");
                    }
                }
                writer.WriteLine($"  Vendor ID: {Escape(face.VendorId)}");
                writer.WriteLine($"  Embedding permissions (raw): {Hex(face.EmbeddingPermissions, 4)}");
                foreach(var field in ReportValues.Preferred(face)) {
                    Token.ThrowIfCancellationRequested();
                    if(field.Value != null)
                        writer.WriteLine($"  {field.Label}: {Escape(field.Value)}");
                }
                if(face.UnicodeCoverage is { } coverage) {
                    writer.WriteLine($"  Unicode coverage: {ReportValues.Section(coverage.Status)} (platform {Number(coverage.PlatformId)}, encoding {Number(coverage.EncodingId)}, format {Number(coverage.Format)})");
                    foreach(var range in coverage.Ranges) {
                        Token.ThrowIfCancellationRequested();
                        writer.WriteLine($"    U+{range.Start:X4}..U+{range.End:X4}");
                    }
                    WriteSectionDiagnostics(coverage.Diagnostics);
                }
                if(GetReportedAxes(face) is { } axes) {
                    writer.WriteLine($"  Variation axes: {ReportValues.Section(axes.Status)}");
                    foreach(var axis in axes.Axes) {
                        Token.ThrowIfCancellationRequested();
                        writer.WriteLine(FormattableString.Invariant($"    [{axis.Index}] {Escape(axis.Tag)} min={axis.Minimum} default={axis.Default} max={axis.Maximum} flags={axis.Flags} nameId={axis.NameId}"));
                    }
                    WriteSectionDiagnostics(axes.Diagnostics);
                }
                if(Options.IncludeNameRecords) {
                    writer.WriteLine("  Name records:");
                    if(face.NameRecords.Count == 0)
                        writer.WriteLine("    none");
                    foreach(var record in face.NameRecords)
                        WriteRecord(record, "    ");
                }
                if(Options.AnalyzeLicenses) {
                    Token.ThrowIfCancellationRequested();
                    var analysis = FontLicenseAnalyzer.Analyze(face);
                    writer.WriteLine("  License analysis:");
                    writer.WriteLine($"    Source complete: {(analysis.IsSourceComplete ? "true" : "false")}");
                    if(analysis.Hints.Count == 0)
                        writer.WriteLine("    No recognized license hints");
                    foreach(var hint in analysis.Hints) {
                        Token.ThrowIfCancellationRequested();
                        writer.WriteLine($"    Hint: {ReportValues.IdentifierKind(hint.IdentifierKind)} {Escape(hint.Identifier)}, rule {hint.RuleId}");
                        WriteRecord(hint.SourceRecord, "      ");
                    }
                }
                if(Options.AnalyzeSpdx)
                    WriteSpdx(FontSpdxAnalyzer.Analyze(face, registry!, spdxOptions, Token));
            }
        }
        void WriteSectionDiagnostics(IReadOnlyList<FontDiagnostic> diagnostics) {
            foreach(var diagnostic in diagnostics) {
                Token.ThrowIfCancellationRequested();
                if(diagnostic.LimitReason != null)
                    writer.WriteLine($"    Limit: {diagnostic.LimitReason}");
                writer.WriteLine($"    {diagnostic.Code} at table offset {Number(diagnostic.TableByteOffset)}: {Escape(diagnostic.Message)}");
            }
        }
        void WriteSpdx(FontSpdxAnalysis analysis) {
            writer.WriteLine("  SPDX analysis:");
            writer.WriteLine($"    Source complete: {analysis.IsSourceComplete.ToString().ToLowerInvariant()}");
            writer.WriteLine($"    Analysis complete: {analysis.IsAnalysisComplete.ToString().ToLowerInvariant()}");
            writer.WriteLine($"    Adapter diagnostics truncated: {analysis.DiagnosticsTruncated.ToString().ToLowerInvariant()}");
            if(analysis.Declarations.Count == 0)
                writer.WriteLine("    No admitted SPDX declarations");
            foreach(var declaration in analysis.Declarations) {
                Token.ThrowIfCancellationRequested();
                writer.WriteLine($"    Expression: {Escape(declaration.ExpressionText)}, rule {declaration.RuleId}, parse {SpdxReportValues.Status(declaration.ParseResult.Status)}");
                writer.WriteLine($"      Source range (UTF-16): {Number(declaration.SourceStart)} + {Number(declaration.SourceLength)}");
                WriteRecord(declaration.SourceRecord, "      ");
                foreach(var diagnostic in declaration.ParseResult.Diagnostics)
                    WriteSpdxDiagnostic(diagnostic);
                if(declaration.ValidationResult is { } validation) {
                    writer.WriteLine($"      Identifier errors: {validation.HasIdentifierErrors.ToString().ToLowerInvariant()}, unresolved references: {validation.HasUnresolvedReferences.ToString().ToLowerInvariant()}, diagnostics truncated: {validation.DiagnosticsTruncated.ToString().ToLowerInvariant()}");
                    foreach(var diagnostic in validation.Diagnostics)
                        WriteSpdxDiagnostic(diagnostic);
                }
            }
            foreach(var diagnostic in analysis.Diagnostics) {
                Token.ThrowIfCancellationRequested();
                writer.WriteLine($"    {diagnostic.Code}: {Escape(diagnostic.Message)}");
                WriteRecord(diagnostic.SourceRecord, "      ");
            }
        }
        void WriteSpdxDiagnostic(SpdxDiagnostic diagnostic) {
            Token.ThrowIfCancellationRequested();
            writer.WriteLine($"      {SpdxReportValues.Severity(diagnostic.Severity)} {Escape(diagnostic.Code)} at {Number(diagnostic.Span.Start)} + {Number(diagnostic.Span.Length)}: {Escape(diagnostic.Message)}");
        }
        void WriteRecord(FontMetadata.NameRecord record, string indent) {
            Token.ThrowIfCancellationRequested();
            writer.WriteLine($"{indent}Source record: index={Number(record.Index)}, nameId={Number(record.NameId)}, platformId={Number(record.PlatformId)}, encodingId={Number(record.EncodingId)}, languageId={Number(record.LanguageId)}, languageTag={Escape(record.LanguageTag)}");
            writer.WriteLine($"{indent}Value: {Escape(record.Value)}");
        }
        void WriteXmlField(FontXmlMetadata.Field field, string indent) {
            Token.ThrowIfCancellationRequested();
            writer.WriteLine($"{indent}{field.Element}: id={Escape(field.Id)}, url={Escape(field.Url)}, name={Escape(field.Name)}, role={Escape(field.Role)}, dir={Escape(field.Direction)}");
            foreach(var text in field.Values) {
                Token.ThrowIfCancellationRequested();
                writer.WriteLine($"{indent}  Language={Escape(text.Language)}: {Escape(text.Value)}");
            }
            foreach(var credit in field.Credits)
                WriteXmlField(credit, indent + "  ");
        }
        static string Number(long? value) {
            return value?.ToString(CultureInfo.InvariantCulture) ?? "null";
        }
        static string Hex(uint? value, int digits) {
            return value.HasValue ? "0x" + value.Value.ToString(digits == 4 ? "X4" : "X8", CultureInfo.InvariantCulture) : "null";
        }
        internal override void End() {
            Token.ThrowIfCancellationRequested();
            writer.Flush();
        }
        public override void Dispose() {
            writer.Dispose();
        }
    }
}
