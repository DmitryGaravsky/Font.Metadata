using System;

namespace Fonts.Metadata {
    /// <summary>Observations about a candidate's SFNT directory or WOFF/WOFF2 header.</summary>
    [Flags]
    public enum FontProbeFacts {
        /// <summary>No observed flags.</summary>
        None = 0,
        /// <summary>The SFNT directory has a nonempty name table entry.</summary>
        NameTable = 1 << 0,
        /// <summary>The SFNT directory has a nonempty head table entry.</summary>
        HeadTable = 1 << 1,
        /// <summary>The SFNT directory has a nonempty glyf, CFF or CFF2 table entry.</summary>
        OutlineTable = 1 << 2,
        /// <summary>The SFNT directory has at least one zero-length entry.</summary>
        EmptyTable = 1 << 3,
        /// <summary>SFNT directory tags are not strictly increasing, including when tags are duplicated.</summary>
        UnorderedTags = 1 << 4,
        /// <summary>The WOFF or WOFF2 reserved header field is nonzero.</summary>
        NonzeroReserved = 1 << 5,
    }
}
