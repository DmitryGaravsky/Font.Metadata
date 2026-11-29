using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Fonts.Metadata.Tool {
    internal sealed record LicenseDocumentArgument(string Path, FontLicenseDocumentKind Kind, FontLicenseDocumentBinding Binding) {
        internal static bool TryParse(string role, string scopeText, string rangeText, string path, out LicenseDocumentArgument? argument) {
            argument = null;
            if(role is not ("license" or "notice") || string.IsNullOrWhiteSpace(path) || path.Contains('\0') ||
                !TryParseScope(scopeText, out var scope))
                return false;
            FontLicenseTextRange? range = null;
            if(rangeText != "all") {
                int separator = rangeText.IndexOf(':');
                if(separator <= 0 || !TryNonnegative(rangeText.AsSpan(0, separator), out int start) ||
                    !TryNonnegative(rangeText.AsSpan(separator + 1), out int length) || length > int.MaxValue - start)
                    return false;
                range = new FontLicenseTextRange(start, length);
            }
            var kind = role == "license" ? FontLicenseDocumentKind.License : FontLicenseDocumentKind.Notice;
            argument = new LicenseDocumentArgument(path, kind, new FontLicenseDocumentBinding(scope!, range));
            return true;
        }
        static bool TryParseScope(string value, out FontLicenseScope? scope) {
            scope = value switch {
                "unknown" => FontLicenseScope.Unknown,
                "container" => FontLicenseScope.Container,
                _ => null
            };
            if(scope != null)
                return true;
            const string familyPrefix = "family:", facePrefix = "face:";
            if(value.StartsWith(familyPrefix, StringComparison.Ordinal) &&
                !string.IsNullOrWhiteSpace(value[familyPrefix.Length..]) && !value.Contains('\0')) {
                scope = FontLicenseScope.ForFamily(value[familyPrefix.Length..]);
                return true;
            }
            if(!value.StartsWith(facePrefix, StringComparison.Ordinal))
                return false;
            int separator = value.IndexOf(':', facePrefix.Length);
            if(separator < 0 || !TryNonnegative(value.AsSpan(separator + 1), out int index))
                return false;
            FontFaceSource? source = value[facePrefix.Length..separator] switch {
                "container" => FontFaceSource.Container,
                "eotMain" => FontFaceSource.EotMain,
                "eotEudc" => FontFaceSource.EotEudc,
                _ => null
            };
            if(source is not { } faceSource)
                return false;
            scope = FontLicenseScope.ForFace(faceSource, index);
            return true;
        }
        static bool TryNonnegative(ReadOnlySpan<char> value, out int number) {
            number = 0;
            if(value.IsEmpty)
                return false;
            foreach(char character in value) {
                if(character is < '0' or > '9')
                    return false;
            }
            return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number);
        }
        internal static async Task<IReadOnlyList<FontLicenseDocumentInput>> AcquireAsync(IReadOnlyList<LicenseDocumentArgument> arguments,
            FontLicenseReportOptions options, CancellationToken token) {
            if(arguments.Count == 0)
                return ReadOnlyCollection<FontLicenseDocumentInput>.Empty;
            var bindingsBySource = new Dictionary<(string Path, FontLicenseDocumentKind Kind), List<FontLicenseDocumentBinding>>();
            var sources = new List<(string Path, FontLicenseDocumentKind Kind)>();
            foreach(var argument in arguments) {
                token.ThrowIfCancellationRequested();
                var key = (argument.Path, argument.Kind);
                if(!bindingsBySource.TryGetValue(key, out var bindings)) {
                    if(sources.Count > options.MaxDocuments)
                        continue;
                    bindings = new List<FontLicenseDocumentBinding>();
                    bindingsBySource.Add(key, bindings);
                    sources.Add(key);
                }
                if(bindings.Count <= options.MaxBindingsPerDocument)
                    bindings.Add(argument.Binding);
            }
            var documents = new List<FontLicenseDocumentInput>();
            int remaining = options.MaxTotalDocumentBytes;
            var buffer = new byte[Math.Min(options.MaxDocumentBytes, remaining) + 1];
            for(int index = 0; index < sources.Count; index++) {
                token.ThrowIfCancellationRequested();
                var (path, kind) = sources[index];
                var bindings = bindingsBySource[sources[index]].ToArray();
                if(index == options.MaxDocuments) {
                    // The analyzer observes the extra identity and reports its count limit without acquiring this source.
                    documents.Add(new FontLicenseDocumentInput(path, kind, ReadOnlyMemory<byte>.Empty, bindings));
                    break;
                }
                int limit = Math.Min(options.MaxDocumentBytes, remaining);
                int count;
                try {
                    count = await LicenseDocumentCommand.ReadAsync(path, buffer.AsMemory(0, limit + 1), token);
                }
                catch(Exception exception)
                    when(exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) {
                    documents.Add(FontLicenseDocumentInput.Unavailable(path, kind, FontLicenseDocumentSourceStatus.IoError,
                        exception.Message, bindings));
                    continue;
                }
                if(count > limit) {
                    string message = limit == options.MaxDocumentBytes ? "The document exceeds the per-document byte limit." :
                        "The document exceeds the remaining aggregate document byte budget.";
                    documents.Add(FontLicenseDocumentInput.Unavailable(path, kind, FontLicenseDocumentSourceStatus.LimitExceeded,
                        message, bindings));
                    continue;
                }
                remaining -= count;
                var bytes = buffer.AsSpan(0, count).ToArray();
                documents.Add(new FontLicenseDocumentInput(path, kind, bytes, bindings));
            }
            return documents;
        }
    }
}
