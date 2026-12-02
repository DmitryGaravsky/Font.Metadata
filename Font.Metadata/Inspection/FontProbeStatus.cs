namespace Fonts.Metadata {
    /// <summary>Outcome of a leading font container probe.</summary>
    public enum FontProbeStatus {
        /// <summary>The input has no recognized signature or does not match the expected format.</summary>
        NotRecognized,
        /// <summary>A recognized container failed a structural check or exceeded a probe limit.</summary>
        Rejected,
        /// <summary>The container passed the probe checks and provides a length for inspection.</summary>
        Candidate,
    }
}
