namespace Fonts.Metadata {
    /// <summary>Outcome of a leading font container probe.</summary>
    public enum FontProbeStatus {
        /// <summary>The input has no recognized signature.</summary>
        NotRecognized,
        /// <summary>A recognized container failed a structural check or exceeded the table limit.</summary>
        Rejected,
        /// <summary>The container passed the probe checks and provides a length for inspection.</summary>
        Candidate,
    }
}
