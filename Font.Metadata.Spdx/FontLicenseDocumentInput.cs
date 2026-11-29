using System;
using System.Collections.Generic;
using Fonts.Metadata.Internal;

namespace Fonts.Metadata {
    /// <summary>Role supplied by the caller for an external document.</summary>
    public enum FontLicenseDocumentKind {
        /// <summary>A LICENSE or equivalent document.</summary>
        License,
        /// <summary>A NOTICE or equivalent document.</summary>
        Notice
    }
    /// <summary>Availability of the original external document and its decoded UTF-16 text.</summary>
    public enum FontLicenseDocumentSourceStatus {
        /// <summary>Original bytes were available and their UTF-8 text was decoded.</summary>
        Complete,
        /// <summary>Original bytes were available but could not be decoded as UTF-8.</summary>
        InvalidUtf8,
        /// <summary>The source exceeded a byte limit.</summary>
        LimitExceeded,
        /// <summary>The caller reported a source I/O error.</summary>
        IoError
    }
    /// <summary>One explicitly supplied external document or an unavailable document with a known identity.</summary>
    public sealed class FontLicenseDocumentInput {
        /// <summary>Creates a document input. The caller must keep the borrowed byte memory stable through analysis.</summary>
        public FontLicenseDocumentInput(string identity, FontLicenseDocumentKind kind, ReadOnlyMemory<byte> bytes,
            params FontLicenseDocumentBinding[] bindings)
            : this(identity, kind, bytes, FontLicenseDocumentSourceStatus.Complete, null, bindings) {
        }
        FontLicenseDocumentInput(string identity, FontLicenseDocumentKind kind, ReadOnlyMemory<byte> bytes,
            FontLicenseDocumentSourceStatus status, string? message, FontLicenseDocumentBinding[] bindings) {
            ArgumentException.ThrowIfNullOrWhiteSpace(identity);
            if(!Enum.IsDefined(kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            ArgumentNullException.ThrowIfNull(bindings);
            var snapshot = (FontLicenseDocumentBinding[])bindings.Clone();
            foreach(var binding in snapshot)
                ArgumentNullException.ThrowIfNull(binding);
            Identity = identity;
            Kind = kind;
            Bindings = new ResultList<FontLicenseDocumentBinding>(snapshot);
            Bytes = bytes;
            Status = status;
            Message = message;
        }
        /// <summary>Represents a document whose bytes could not be acquired because of I/O or a byte limit.</summary>
        public static FontLicenseDocumentInput Unavailable(string identity, FontLicenseDocumentKind kind,
            FontLicenseDocumentSourceStatus status, string message, params FontLicenseDocumentBinding[] bindings) {
            if(status is not (FontLicenseDocumentSourceStatus.IoError or FontLicenseDocumentSourceStatus.LimitExceeded))
                throw new ArgumentOutOfRangeException(nameof(status));
            ArgumentException.ThrowIfNullOrWhiteSpace(message);
            return new FontLicenseDocumentInput(identity, kind, default, status, message, bindings);
        }
        /// <summary>Caller-supplied source identity, such as an archive member path.</summary>
        public string Identity { get; }
        /// <summary>Caller-supplied document role.</summary>
        public FontLicenseDocumentKind Kind { get; }
        /// <summary>Explicit associations. An empty collection leaves the relationship unknown.</summary>
        public IReadOnlyList<FontLicenseDocumentBinding> Bindings { get; }
        internal ReadOnlyMemory<byte> Bytes { get; }
        internal FontLicenseDocumentSourceStatus Status { get; }
        internal string? Message { get; }
    }
}
