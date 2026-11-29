using System;
using System.Collections.Generic;
using System.Threading;
using Spdx.Expressions;

namespace Fonts.Metadata {
    internal static class FontLicenseConflictFinder {
        const string ComparisonLimitMessage = "The conflict comparison limit omitted subsequent comparisons.";
        sealed record Candidate(FontLicenseEvidenceLocation Location, int OriginalIndex, HashSet<string> Alternatives, bool IsExplicitDocumentDeclaration);
        internal static List<FontLicenseConflict> Find(FontInspectionResult inspection, SpdxLicenseRegistry registry,
            List<FontLicenseNameSource> names, FontLicenseXmlSource? xml, List<FontLicenseDocumentSource> documents,
            int maxComparisons, List<FontLicenseReportDiagnostic> diagnostics, CancellationToken token) {
            var subjects = new Dictionary<FontLicenseScope, List<Candidate>>();
            var conflicts = new List<FontLicenseConflict>();
            FontLicenseScope? singleFace = null;
            // A partially read collection or an EOT payload cannot establish this equivalence.
            if(inspection.Status == FontReadStatus.Complete && names.Count == 1 && names[0].Face.Source == FontFaceSource.Container)
                singleFace = FontLicenseScope.ForFace(names[0].Face.Source, names[0].Face.Index);
            for(int source = 0; source < names.Count; source++) {
                var name = names[source];
                var scope = FontLicenseScope.ForFace(name.Face.Source, name.Face.Index);
                var declared = new HashSet<int>();
                for(int item = 0; item < name.SpdxAnalysis.Declarations.Count; item++) {
                    token.ThrowIfCancellationRequested();
                    var declaration = name.SpdxAnalysis.Declarations[item];
                    int index = declaration.SourceRecord.Index;
                    declared.Add(index);
                    Add(new FontLicenseEvidenceLocation(FontLicenseEvidenceKind.NameDeclaration, source, item, scope), index,
                        GetAlternatives(declaration.ParseResult, declaration.ValidationResult, token));
                }
                for(int item = 0; item < name.LicenseAnalysis.Hints.Count; item++) {
                    token.ThrowIfCancellationRequested();
                    var hint = name.LicenseAnalysis.Hints[item];
                    int index = hint.SourceRecord.Index;
                    if(hint.IdentifierKind == FontLicenseIdentifierKind.Spdx && !declared.Contains(index))
                        AddIdentifier(new FontLicenseEvidenceLocation(FontLicenseEvidenceKind.NameHint, source, item, scope), index, hint.Identifier);
                }
            }
            if(xml != null) {
                for(int item = 0; item < xml.Values.Count; item++) {
                    token.ThrowIfCancellationRequested();
                    var value = xml.Values[item];
                    for(int match = 0; match < value.Recognitions.Count; match++) {
                        var recognition = value.Recognitions[match];
                        var location = new FontLicenseEvidenceLocation(FontLicenseEvidenceKind.Xml, 0, item, FontLicenseScope.Container, match);
                        if(recognition.IdentifierKind == FontLicenseIdentifierKind.Spdx)
                            AddIdentifier(location, item, recognition.Identifier!);
                        else
                            Add(location, item, GetAlternatives(recognition.ParseResult, recognition.ValidationResult, token));
                    }
                }
            }
            for(int source = 0; source < documents.Count; source++) {
                var document = documents[source];
                for(int item = 0; item < document.Evidence.Count; item++) {
                    token.ThrowIfCancellationRequested();
                    var fragment = document.Evidence[item];
                    var evidence = fragment.Evidence;
                    HashSet<string>? alternatives = evidence.Identifier is { } id ?
                        Single(id) : GetAlternatives(evidence.ParseResult, evidence.ValidationResult, token);
                    if(alternatives == null)
                        continue;
                    var seen = new HashSet<FontLicenseScope>();
                    foreach(int binding in fragment.BindingIndexes) {
                        var scope = document.Bindings[binding].Scope;
                        if(seen.Add(Subject(scope)))
                            Add(new FontLicenseEvidenceLocation(FontLicenseEvidenceKind.Document, source, item, scope, bindingIndex: binding),
                                item, alternatives, evidence.Origin == FontLicenseDocumentOrigin.SpdxDeclaration);
                    }
                }
            }
            int comparisons = 0;
            foreach(var group in subjects.Values) {
                for(int right = 1; right < group.Count; right++) {
                    var second = group[right];
                    for(int left = 0; left < right; left++) {
                        token.ThrowIfCancellationRequested();
                        if(comparisons == maxComparisons) {
                            diagnostics.Add(new FontLicenseReportDiagnostic("FLR_CONFLICT_COMPARISON_LIMIT", ComparisonLimitMessage));
                            return conflicts;
                        }
                        comparisons++;
                        var first = group[left];
                        if(!SameOrigin(first, second) && !first.Alternatives.Overlaps(second.Alternatives))
                            conflicts.Add(new FontLicenseConflict(first.Location, second.Location));
                    }
                }
            }
            return conflicts;
            FontLicenseScope Subject(FontLicenseScope scope) {
                return scope.Kind == FontLicenseScopeKind.Container && singleFace != null ? singleFace : scope;
            }
            HashSet<string>? Single(string identifier) {
                if(registry.TryGetLicense(identifier, out var license) && !license.IsDeprecated)
                    return new HashSet<string>(StringComparer.OrdinalIgnoreCase) { identifier };
                return null;
            }
            void AddIdentifier(FontLicenseEvidenceLocation location, int index, string identifier) {
                Add(location, index, Single(identifier));
            }
            void Add(FontLicenseEvidenceLocation location, int index, HashSet<string>? alternatives, bool isExplicitDocumentDeclaration = false) {
                if(location.Scope.Kind == FontLicenseScopeKind.Unknown || alternatives == null)
                    return;
                var subject = Subject(location.Scope);
                if(!subjects.TryGetValue(subject, out var group)) {
                    group = new List<Candidate>();
                    subjects.Add(subject, group);
                }
                group.Add(new Candidate(location, index, alternatives, isExplicitDocumentDeclaration));
            }
        }
        static bool SameOrigin(Candidate first, Candidate second) {
            var left = first.Location;
            var right = second.Location;
            if(left.SourceIndex != right.SourceIndex)
                return false;
            if(left.Kind == FontLicenseEvidenceKind.Document && right.Kind == FontLicenseEvidenceKind.Document)
                return first.OriginalIndex == second.OriginalIndex ||
                    !first.IsExplicitDocumentDeclaration || !second.IsExplicitDocumentDeclaration;
            if(first.OriginalIndex != second.OriginalIndex)
                return false;
            if(left.Kind == FontLicenseEvidenceKind.Xml || right.Kind == FontLicenseEvidenceKind.Xml)
                return left.Kind == right.Kind;
            return left.Kind != FontLicenseEvidenceKind.Document && right.Kind != FontLicenseEvidenceKind.Document;
        }
        static HashSet<string>? GetAlternatives(SpdxParseResult? parse, SpdxValidationResult? validation, CancellationToken token) {
            if(parse?.Expression is not { } expression || validation == null || validation.HasIdentifierErrors || validation.HasUnresolvedReferences)
                return null;
            // Compare only single licenses or choices of single licenses. Preserve all original ASTs in the report.
            foreach(var node in expression.Root.EnumerateNodes(token)) {
                if(node is not (SpdxLicenseExpression { OrLater: false } or SpdxOrExpression or SpdxGroupExpression))
                    return null;
            }
            var alternatives = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var occurrence in validation.IdentifierOccurrences) {
                if(occurrence.IsDeprecated != false || occurrence.CanonicalIdentifier is not { } id)
                    return null;
                alternatives.Add(id);
            }
            return alternatives;
        }
    }
}
