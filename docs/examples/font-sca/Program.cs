using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using FontScaExample;
using Fonts.Metadata;
using Spdx.Expressions;

var json = new JsonSerializerOptions(JsonSerializerDefaults.Web) {
    WriteIndented = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
};
if(args.Length is < 1 or > 2) {
    Console.Error.WriteLine("Usage: FontSca <font-file> [evidence-manifest.json]");
    return 2;
}
try {
    var fontPath = args[0];
    string? manifestPath = args.Length == 2 ? Path.GetFullPath(args[1]) : null;
    var manifest = new EvidenceManifest();
    if(manifestPath is not null) {
        using(var manifestFile = File.OpenRead(manifestPath)) {
            manifest = await JsonSerializer.DeserializeAsync<EvidenceManifest>(manifestFile, json)
                ?? throw new JsonException("Expected an evidence manifest object.");
        }
    }
    var reportOptions = new FontLicenseReportOptions();
    var documents = await manifest.ReadDocumentsAsync(manifestPath, reportOptions);
    FontInspectionResult inspection;
    string sha256;
    using(var file = new FileStream(fontPath, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, useAsync: true)) {
        sha256 = Convert.ToHexStringLower(await SHA256.HashDataAsync(file));
        file.Position = 0;
        inspection = await FontMetadataReader.InspectAsync(file);
    }
    var report = FontLicenseReportAnalyzer.Analyze(inspection, SpdxLicenseRegistry.Default, documents, reportOptions);
    var bom = new BomWriter(json).Create(manifest.FontIdentity ?? fontPath, sha256, report);
    await JsonSerializer.SerializeAsync(Console.OpenStandardOutput(), bom, json);
    return 0;
}
catch(Exception error) when(error is IOException or UnauthorizedAccessException or JsonException or ArgumentException) {
    Console.Error.WriteLine(error.Message);
    return 2;
}
