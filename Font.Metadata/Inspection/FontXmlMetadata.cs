using System.Collections.Generic;
using System.Collections.ObjectModel;
using Fonts.Metadata.Internal;

namespace Fonts.Metadata {
    /// <summary>One WOFF or WOFF2 extended metadata block, shared by every face in the container.</summary>
    public sealed class FontXmlMetadata {
        internal FontXmlMetadata(FontSectionStatus status, byte[]? bytes = null, List<Field>? fields = null) {
            Status = status;
            XmlBytes = bytes == null ? null : new ResultList<byte>(bytes);
            Fields = fields == null ? ReadOnlyCollection<Field>.Empty : ResultList<Field>.Snapshot(fields);
        }
        /// <summary>Completeness of extraction. Verified bytes can be available when XML extraction fails.</summary>
        public FontSectionStatus Status { get; }
        /// <summary>Exact decompressed bytes, or null when the compressed block could not be verified.</summary>
        public IReadOnlyList<byte>? XmlBytes { get; }
        /// <summary>Recognized top-level fields in document order, including repeated elements.</summary>
        public IReadOnlyList<Field> Fields { get; }
        /// <summary>A recognized element and its source attributes and values.</summary>
        public sealed class Field {
            internal Field(string element, string? id, string? url, string? name, string? role, string? direction,
                List<Text> values, List<Field> credits) {
                Element = element;
                Id = id;
                Url = url;
                Name = name;
                Role = role;
                Direction = direction;
                Values = ResultList<Text>.Snapshot(values);
                Credits = ResultList<Field>.Snapshot(credits);
            }
            /// <summary>Case-sensitive WOFF element name.</summary>
            public string Element { get; }
            /// <summary>Publisher-supplied id attribute, when present.</summary>
            public string? Id { get; }
            /// <summary>URL attribute as text, when present.</summary>
            public string? Url { get; }
            /// <summary>Name attribute, when present.</summary>
            public string? Name { get; }
            /// <summary>Role attribute, when present.</summary>
            public string? Role { get; }
            /// <summary>Text direction attribute, when present.</summary>
            public string? Direction { get; }
            /// <summary>Direct localized text children in document order, including repetitions.</summary>
            public IReadOnlyList<Text> Values { get; }
            /// <summary>Direct credit children of a credits element, in document order.</summary>
            public IReadOnlyList<Field> Credits { get; }
        }
        /// <summary>One localized text occurrence.</summary>
        public sealed class Text {
            internal Text(string? language, string value) {
                Language = language;
                Value = value;
            }
            /// <summary>Explicit xml:lang or legacy lang value. Null when neither attribute occurs.</summary>
            public string? Language { get; }
            /// <summary>XML character data, including inline descendants, in document order.</summary>
            public string Value { get; }
        }
    }
}
