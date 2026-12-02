using System;
using System.Collections.ObjectModel;
using System.Threading;

namespace Fonts.Metadata.Internal {
    internal static class ContainerParser {
        internal static FontInspectionResult Parse(ReadOnlySpan<byte> data, FontReadOptions options, CancellationToken token) {
            var context = new ReadingContext(options.Limits, token) {
                IncludeUnicodeCoverage = options.IncludeUnicodeCoverage,
                IncludeTableInventory = options.IncludeTableInventory,
                IncludeVariationAxes = options.IncludeVariationAxes
            };
            token.ThrowIfCancellationRequested();
            var format = SfntParser.Recognize(data, options.ExpectedFormat);
            if(format == FontFormat.Unknown)
                return NotRecognized();
            switch(format) {
                case FontFormat.Sfnt:
                case FontFormat.Collection:
                    var sfnt = new SfntParser(data, context, new SourceLocation(0, 0));
                    sfnt.Read(format);
                    break;
                case FontFormat.Woff:
                    WoffParser.Read(data, context);
                    break;
                case FontFormat.Woff2:
                    Woff2Parser.Read(data, context);
                    break;
                case FontFormat.Eot:
                    if(options.ExpectedFormat == FontFormat.Eot)
                        ReadExpectedEot(data, context);
                    else
                        EotParser.Read(data, context);
                    break;
            }
            token.ThrowIfCancellationRequested();
            context.FinishSectionDiagnostics();
            var status = context.GetStatus();
            var faceSnapshot = ResultList<FontMetadata.Face>.Snapshot(context.Faces);
            var eotStatus = format == FontFormat.Eot ? context.EotStatus : FontSectionStatus.Missing;
            var xml = context.XmlMetadata ?? UnreadXmlMetadata(format);
            var metadata = new FontMetadata(format, faceSnapshot, context.Eot, eotStatus, xml);
            var diagnostics = context.Diagnostics.Freeze();
            return new FontInspectionResult(status, metadata, diagnostics);
        }
        internal static FontInspectionResult NotRecognized() {
            return new FontInspectionResult(FontReadStatus.NotRecognized, null, ReadOnlyCollection<FontDiagnostic>.Empty);
        }
        static void ReadExpectedEot(ReadOnlySpan<byte> data, ReadingContext context) {
            if(data.Length < ContainerProbe.EotMinimumHeaderSize) {
                context.EotStatus = FontSectionStatus.Invalid;
                context.Error(FontDiagnosticCodes.InvalidEotHeader, ContainerMessages.EotHeader, data.Length);
                return;
            }
            if(!SfntParser.IsSupportedEotVersion(SfntParser.ReadEotVersion(data))) {
                context.EotStatus = FontSectionStatus.Unsupported;
                context.Error(FontDiagnosticCodes.UnsupportedFormat, ContainerMessages.EotVersion, SfntParser.EotVersionOffset,
                    category: FontDiagnosticCategory.UnsupportedFeature);
                return;
            }
            EotParser.Read(data, context);
        }
        internal static FontXmlMetadata? UnreadXmlMetadata(FontFormat format) {
            return format is FontFormat.Woff or FontFormat.Woff2 ? new FontXmlMetadata(FontSectionStatus.NotRead) : null;
        }
    }
}
