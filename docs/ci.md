# Continuous integration

[The workflow](../.github/workflows/ci.yml) runs on pushes to `main`, pull requests and manual dispatch. Pull requests verify Ubuntu and Windows. Pushes to `main` and manual runs also verify macOS. Feature-branch pushes do not start a separate run, avoiding duplicate checks for an open pull request. Branches without a pull request can be checked through manual dispatch. Publishing a GitHub Release starts the separate [release workflow](../.github/workflows/release.yml).

Each job installs the .NET SDK specified in global.json, then runs the same [verification script](../eng/verify.ps1) used locally:

```text
Markdown checks and offline release-script tests
    ↓
Restore → Release build → NUnit tests → whitespace check
    ↓
Pack → isolated consumer and examples → installed and portable tool checks
    ↓
Upload reports and packages
```

The reader, adapter, tool and three test projects use net10.0 on every runner. Each job has a timeout and failures in one operating system do not cancel the others.

TRX reports are uploaded even when a later check fails. Local development packages are uploaded from the successful Linux job. Temporary caches and installed tools are not uploaded.

The CI workflow requires only repository read permission and does not use publication credentials. Publishing a GitHub Release starts a separate workflow that verifies the tagged commit on all three operating systems. The NuGet job publishes the verified Linux packages, then the final job attaches the packages, portable ZIP and checksums to the existing release. See [Releases](release.md) for triggers, authentication and recovery.

Hosted results must be established from a retained workflow run for the relevant revision. Local verification and the presence of a workflow do not establish that a hosted runner job has passed.

## Documentation checks

Before restore, verification runs the [link checker tests](../eng/test-docs.ps1) and [checks repository Markdown](../eng/verify-docs.ps1). Run `pwsh -File eng/verify-docs.ps1` from the repository root for a focused check. Git supplies tracked paths and new, non-ignored files in the working tree. Include new targets in the change so CI sees them too.

The checker uses the Markdown parser bundled with PowerShell. It checks relative links and images, including reference links, against case-sensitive file and directory names. For Markdown targets it checks fragments against heading IDs generated in GitHub mode, including repeated headings. A directory fragment uses its `README.md` when present. Failures identify the source file, line and destination. The checker skips code samples, links written in raw HTML, fragments inside other file formats and external URLs. Use Markdown headings for link targets because custom HTML anchors are not indexed. No network access is needed.

After packing, [example verification](../eng/verify-examples.ps1) compiles each Markdown fence labeled `csharp`, `cs` or `c#` as a separate .NET 10 console program. It uses the candidate reader and SPDX adapter from the isolated local feed. Compiler diagnostics point to the Markdown source. The programs are compiled with nullable checks and warnings as errors. Their sample inputs are illustrative and CI does not run these programs.

The same step builds and runs a copy of the [CycloneDX example](examples/font-sca/README.md). Verification sets both package references in the copy to the version under test and checks the resolved versions and SHA-512 hashes against the local packages. The offline run checks the BOM header, input hashes, partial recovery, original face and record identities, and the link from document evidence to the recovered face. Full CycloneDX schema validation and the PDFBox reproduction are separate manual checks.

Package verification also checks rewritten README links and validates the documented CLI JSON reports against the local schema. The [documentation review](../CONTRIBUTING.md#formatting-and-documentation) still covers API descriptions, version claims and example behavior.

Workflow action usage follows the maintainers' documentation: [checkout](https://github.com/actions/checkout), [setup-dotnet](https://github.com/actions/setup-dotnet), [upload-artifact](https://github.com/actions/upload-artifact).

## Published SPDX dependency

Local, build/test CI and release verification restore the exact Spdx.Expressions 1.2.0 package from nuget.org through the repository configuration. Package acceptance uses the restored artifact in a closed local feed with fresh consumer caches and checks DLL identity, notices, installed-tool behavior and the portable payload. See [dependency verification](spdx.md#build-and-verification).
