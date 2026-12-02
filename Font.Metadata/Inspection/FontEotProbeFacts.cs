namespace Fonts.Metadata {
    /// <summary>Header observations from an input with EOT magic, including when the probe rejects it.</summary>
    public readonly struct FontEotProbeFacts {
        /// <summary>The EOT header version as declared on disk.</summary>
        public uint Version { get; }
        /// <summary>Whether the declared EOT version is supported.</summary>
        public bool IsVersionSupported { get; }
        /// <summary>Whether the 82-byte prefix through Padding1 is available.</summary>
        public bool HasCompletePrefix { get; }
        /// <summary>The declared size of the font payload.</summary>
        public uint FontDataSize { get; }
        /// <summary>Whether the declared container length accommodates the prefix and a positive declared payload size.</summary>
        /// <remarks>This check uses only declared sizes and is independent of the available bytes and version.</remarks>
        public bool DeclaredSizesFit { get; }
        internal FontEotProbeFacts(uint version, bool isVersionSupported, bool hasCompletePrefix, uint fontDataSize, bool declaredSizesFit) {
            Version = version;
            IsVersionSupported = isVersionSupported;
            HasCompletePrefix = hasCompletePrefix;
            FontDataSize = fontDataSize;
            DeclaredSizesFit = declaredSizesFit;
        }
    }
}
