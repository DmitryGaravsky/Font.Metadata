using System;
using System.Collections.Generic;
using System.Threading;
using Fonts.Metadata.Internal;
using Spdx.Expressions;

namespace Fonts.Metadata {
    internal static class FontLicenseXmlAnalyzer {
        const string ValueLimitMessage = "The XML analysis value limit omitted recognition for this and subsequent values.";
        const string CharacterLimitMessage = "The XML analysis character limit omitted recognition for this and subsequent values.";
        const string DeclarationLimitMessage = "The XML declaration limit omitted this SPDX attempt and subsequent recognition.";
        const string ParseLimitMessage = "An XML SPDX probe reached a parser limit.";
        internal static FontLicenseXmlSource Analyze(FontXmlMetadata metadata, SpdxLicenseRegistry registry, FontSpdxOptions options,
            CancellationToken token) {
            var values = new List<FontLicenseXmlValue>();
            FontLicenseReportDiagnostic? diagnostic = null;
            int characters = 0, declarations = 0;
            bool stop = false;
            for(int fieldIndex = 0; fieldIndex < metadata.Fields.Count; fieldIndex++) {
                token.ThrowIfCancellationRequested();
                var field = metadata.Fields[fieldIndex];
                if(field.Element != "license")
                    continue;
                if(field.Id is { } id)
                    Add(fieldIndex, FontLicenseXmlValueKind.Id, id);
                if(field.Url is { } url)
                    Add(fieldIndex, FontLicenseXmlValueKind.Url, url);
                for(int textIndex = 0; textIndex < field.Values.Count; textIndex++) {
                    var text = field.Values[textIndex];
                    Add(fieldIndex, FontLicenseXmlValueKind.Text, text.Value, textIndex, text.Language);
                }
            }
            return new FontLicenseXmlSource(metadata, values, diagnostic == null, diagnostic);
            void Add(int fieldIndex, FontLicenseXmlValueKind kind, string value, int? textIndex = null, string? language = null) {
                token.ThrowIfCancellationRequested();
                var recognitions = new List<FontLicenseXmlRecognition>();
                if(!stop) {
                    if(values.Count == options.MaxSourceRecords)
                        Stop("FLR_XML_VALUE_LIMIT", ValueLimitMessage);
                    else if(value.Length > options.MaxTotalSourceCharacters - characters)
                        Stop("FLR_XML_CHARACTER_LIMIT", CharacterLimitMessage);
                    else {
                        characters += value.Length;
                        Recognize(kind, value, recognitions);
                    }
                }
                values.Add(new FontLicenseXmlValue(fieldIndex, kind, textIndex, value, language, recognitions));
            }
            void Recognize(FontLicenseXmlValueKind kind, string value, List<FontLicenseXmlRecognition> found) {
                if(kind == FontLicenseXmlValueKind.Url) {
                    if(LicenseUrls.Match(value) is { } url)
                        AddMatch(found, url);
                    else if(value is "https://openfontlicense.org" or "https://openfontlicense.org/")
                        found.Add(new FontLicenseXmlRecognition("FXL004", "OFL", FontLicenseIdentifierKind.Family));
                    return;
                }
                if(kind == FontLicenseXmlValueKind.Id && value is "org.sil.ofl.1.1" or "org.openfontlicense.1.1") {
                    found.Add(new FontLicenseXmlRecognition("FXL001", "OFL-1.1", FontLicenseIdentifierKind.Spdx));
                    return;
                }
                if(FontSpdxAnalyzer.TryGetExpression(value, token, out int start, out int end, out bool explicitAnnotation)) {
                    string expression = value[start..end];
                    var parsed = FontSpdxAnalyzer.Parse(expression, registry, options, token, out var validation);
                    if(parsed.Status == SpdxParseStatus.LimitExceeded)
                        diagnostic ??= new FontLicenseReportDiagnostic("FLR_XML_PARSE_LIMIT", ParseLimitMessage);
                    if(explicitAnnotation || FontSpdxAnalyzer.AdmitBare(validation, token)) {
                        if(declarations == options.MaxDeclarations) {
                            Stop("FLR_XML_DECLARATION_LIMIT", DeclarationLimitMessage);
                            return;
                        }
                        declarations++;
                        string rule = explicitAnnotation ? "FXL002" : "FXL003";
                        found.Add(new FontLicenseXmlRecognition(rule, expressionStart: start, expressionText: expression,
                            parse: parsed, validation: validation));
                        return;
                    }
                }
                if(kind == FontLicenseXmlValueKind.Text) {
                    foreach(var match in LicenseText.MatchRecord(value))
                        AddMatch(found, match);
                }
            }
            void Stop(string code, string message) {
                diagnostic ??= new FontLicenseReportDiagnostic(code, message);
                stop = true;
            }
        }
        static void AddMatch(List<FontLicenseXmlRecognition> found, LicenseRules.Match match) {
            found.Add(new FontLicenseXmlRecognition(LicenseRules.GetRuleId(match.Rule), match.Identifier, match.Kind));
        }
    }
}
