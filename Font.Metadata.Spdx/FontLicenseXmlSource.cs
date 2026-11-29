using System.Collections.Generic;
using Fonts.Metadata.Internal;
using Spdx.Expressions;

namespace Fonts.Metadata {
    /// <summary>License values from one WOFF XML block. Its scope is the inspected container.</summary>
    public sealed class FontLicenseXmlSource {
        internal FontLicenseXmlSource(FontXmlMetadata metadata, List<FontLicenseXmlValue> values,
            bool complete, FontLicenseReportDiagnostic? diagnostic) {
            Metadata = metadata;
            Values = ResultList<FontLicenseXmlValue>.Snapshot(values);
            IsAnalysisComplete = complete;
            Diagnostic = diagnostic;
        }
        /// <summary>The original XML result, including its source status and any verified bytes.</summary>
        public FontXmlMetadata Metadata { get; }
        /// <summary>Available license values, including values with no recognition.</summary>
        public IReadOnlyList<FontLicenseXmlValue> Values { get; }
        /// <summary>Whether recognition completed within its limits on the extracted values.</summary>
        public bool IsAnalysisComplete { get; }
        /// <summary>The first recognition limit, when one was reached.</summary>
        public FontLicenseReportDiagnostic? Diagnostic { get; }
    }
    /// <summary>Part of a top-level WOFF license element.</summary>
    public enum FontLicenseXmlValueKind {
        /// <summary>The id attribute.</summary>
        Id,
        /// <summary>The url attribute.</summary>
        Url,
        /// <summary>A direct localized text child.</summary>
        Text
    }
    /// <summary>One XML license value with its locator in the original parsed block.</summary>
    public sealed class FontLicenseXmlValue {
        internal FontLicenseXmlValue(int fieldIndex, FontLicenseXmlValueKind kind, int? textIndex,
            string value, string? language, List<FontLicenseXmlRecognition> recognitions) {
            FieldIndex = fieldIndex;
            Kind = kind;
            TextIndex = textIndex;
            Value = value;
            Language = language;
            Recognitions = ResultList<FontLicenseXmlRecognition>.Snapshot(recognitions);
        }
        /// <summary>Zero-based index in <see cref="FontXmlMetadata.Fields"/>, including other recognized element types.</summary>
        public int FieldIndex { get; }
        /// <summary>Source attribute or child element.</summary>
        public FontLicenseXmlValueKind Kind { get; }
        /// <summary>Zero-based index into the field's direct text values, or null for an attribute.</summary>
        public int? TextIndex { get; }
        /// <summary>Original decoded attribute or XML character data.</summary>
        public string Value { get; }
        /// <summary>Language recorded for this text occurrence, when present.</summary>
        public string? Language { get; }
        /// <summary>Recognitions associated with this value, in recognition order.</summary>
        public IReadOnlyList<FontLicenseXmlRecognition> Recognitions { get; }
    }
    /// <summary>An independent recognition associated with one XML license value.</summary>
    public sealed class FontLicenseXmlRecognition {
        internal FontLicenseXmlRecognition(string rule, string? identifier = null, FontLicenseIdentifierKind? kind = null,
            int? expressionStart = null, string? expressionText = null, SpdxParseResult? parse = null, SpdxValidationResult? validation = null) {
            RuleId = rule;
            Identifier = identifier;
            IdentifierKind = kind;
            ExpressionStart = expressionStart;
            ExpressionText = expressionText;
            ParseResult = parse;
            ValidationResult = validation;
        }
        /// <summary>Recognition rule, including FXL001 for supported publisher IDs and FXL002/FXL003 for explicit/bare SPDX.</summary>
        public string RuleId { get; }
        /// <summary>Individual recognized identifier or family for finite-rule matches.</summary>
        public string? Identifier { get; }
        /// <summary>Whether the identifier is precise or identifies a family.</summary>
        public FontLicenseIdentifierKind? IdentifierKind { get; }
        /// <summary>UTF-16 start within the decoded value for SPDX attempts.</summary>
        public int? ExpressionStart { get; }
        /// <summary>Exact SPDX parser input. Native spans are relative to this substring.</summary>
        public string? ExpressionText { get; }
        /// <summary>Native parser outcome for an SPDX attempt.</summary>
        public SpdxParseResult? ParseResult { get; }
        /// <summary>Native validation outcome for a parsed expression.</summary>
        public SpdxValidationResult? ValidationResult { get; }
    }
}
