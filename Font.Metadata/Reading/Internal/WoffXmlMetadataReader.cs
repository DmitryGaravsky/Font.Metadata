using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml;

namespace Fonts.Metadata.Internal {
    internal static class WoffXmlMetadataReader {
        // Both WOFF headers use the same optional metadata and private block field layouts.
        // https://www.w3.org/TR/WOFF/#Metadata and https://www.w3.org/TR/WOFF2/#Metadata
        const int FileLengthOffset = 8, BlockLengthField = 4, XmlLengthField = 8;
        const string InvalidXml = "The extended metadata is not a readable UTF-8 WOFF metadata document.";
        const string XmlTooDeep = "The extended metadata exceeds the configured XML element depth.";
        const string XmlNamespace = "http://www.w3.org/XML/1998/namespace";
        static readonly UTF8Encoding strictUtf8 = new UTF8Encoding(false, true);
        internal static void MarkMissing(ReadOnlySpan<byte> data, int header, ReadingContext context) {
            if(MetadataTables.U32(data, header) == 0 &&
                MetadataTables.U32(data, header + BlockLengthField) == 0 && MetadataTables.U32(data, header + XmlLengthField) == 0)
                context.XmlMetadata = new FontXmlMetadata(FontSectionStatus.Missing);
        }
        internal static void Read(ReadOnlySpan<byte> data, int header, int privateHeader, long precedingEnd,
            bool brotli, ReadingContext context) {
            if(context.XmlMetadata is { Status: FontSectionStatus.Missing })
                return;
            long start = MetadataTables.U32(data, header);
            long length = MetadataTables.U32(data, header + BlockLengthField);
            long original = MetadataTables.U32(data, header + XmlLengthField);
            long privateStart = MetadataTables.U32(data, privateHeader);
            long privateLength = MetadataTables.U32(data, privateHeader + BlockLengthField);
            long size = Math.Min(data.Length, (long)MetadataTables.U32(data, FileLengthOffset));
            // An optional block cannot claim bytes from the font data, its padding, or private data.
            if(start == 0 || length == 0 || original == 0 || start != ContainerLayout.Align(precedingEnd) ||
                !ContainerLayout.InBounds(start, length, size) ||
                (privateStart != 0 && privateLength > 0 && privateStart < start + length) ||
                !ContainerLayout.IsZero(data.Slice((int)precedingEnd, (int)(start - precedingEnd)), context)) {
                context.XmlMetadata = new FontXmlMetadata(FontSectionStatus.Invalid);
                context.Error(FontDiagnosticCodes.InvalidContainer, ContainerMessages.Range, header);
                return;
            }
            byte[]? verified = null;
            try {
                if(original > context.Limits.MaxXmlMetadataBytes)
                    throw new DecodeLimitException(nameof(FontReadLimits.MaxXmlMetadataBytes));
                var input = data.Slice((int)start, (int)length);
                var budget = new DecodeBudget(context, input.Length);
                budget.CheckDeclared(original);
                using(var output = new DecodedBuffer(context, (int)original)) {
                    if(brotli) {
                        BrotliBlockDecoder.Decode(input, original, context, budget, (chunk, offset) => {
                            if(chunk.Length <= output.Bytes.Length - offset)
                                chunk.CopyTo(output.Bytes.AsSpan((int)offset));
                        }, probeDeclaredLength: true);
                    }
                    else {
                        using(var compressed = new DecodedBuffer(context, input.Length)) {
                            ContainerLayout.Copy(input, compressed.Bytes, context);
                            ZlibTableDecoder.Decode(compressed.Bytes, output.Bytes, context, budget, probeDeclaredLength: true);
                        }
                    }
                    verified = output.Bytes;
                    context.HasUsableMetadata = true;
                    var fields = Extract(verified, context);
                    context.XmlMetadata = new FontXmlMetadata(FontSectionStatus.Complete, verified, fields);
                }
            }
            catch(DecodeLimitException ex) {
                context.XmlMetadata = new FontXmlMetadata(FontSectionStatus.NotRead, verified);
                string message = ex.Reason == nameof(FontReadLimits.MaxXmlDepth) ? XmlTooDeep : ContainerMessages.Limit;
                context.Error(FontDiagnosticCodes.LimitExceeded, message, start,
                    category: FontDiagnosticCategory.LimitExceeded, limitReason: ex.Reason);
            }
            catch(InvalidDataException) {
                context.XmlMetadata = new FontXmlMetadata(FontSectionStatus.Invalid);
                context.Error(FontDiagnosticCodes.InvalidCompressedData, ContainerMessages.Compression, start);
            }
            catch(Exception ex) when(ex is XmlException or DecoderFallbackException) {
                context.XmlMetadata = new FontXmlMetadata(FontSectionStatus.Invalid, verified);
                context.Error(FontDiagnosticCodes.InvalidXmlMetadata, InvalidXml, start);
            }
        }
        static List<FontXmlMetadata.Field> Extract(byte[] bytes, ReadingContext context) {
            int start = bytes.AsSpan().StartsWith("\uFEFF"u8) ? 3 : 0;
            using(var stream = new MemoryStream(bytes, start, bytes.Length - start, writable: false)) {
                using(var text = new XmlInput(stream, context)) {
                    var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
                    using(var reader = XmlReader.Create(text, settings)) {
                        var fields = new List<FontXmlMetadata.Field>();
                        while(ReadNode(reader, context)) {
                            if(reader.NodeType == XmlNodeType.XmlDeclaration && reader.GetAttribute("encoding") is { } encoding &&
                                !encoding.Equals("UTF-8", StringComparison.OrdinalIgnoreCase))
                                throw new XmlException(InvalidXml);
                            if(reader.NodeType != XmlNodeType.Element)
                                continue;
                            if(reader.Depth == 0 && (!IsElement(reader, "metadata") || reader.GetAttribute("version") != "1.0"))
                                throw new XmlException(InvalidXml);
                            if(reader.Depth == 1 && reader.NamespaceURI.Length == 0 &&
                                reader.LocalName is "uniqueid" or "vendor" or "credits" or "description" or "license" or
                                    "copyright" or "trademark" or "licensee")
                                fields.Add(ReadField(reader, context));
                        }
                        return fields;
                    }
                }
            }
        }
        static FontXmlMetadata.Field ReadField(XmlReader reader, ReadingContext context) {
            string element = reader.LocalName;
            string? id = reader.GetAttribute("id"), url = reader.GetAttribute("url"), name = reader.GetAttribute("name");
            string? role = reader.GetAttribute("role"), direction = reader.GetAttribute("dir");
            var values = new List<FontXmlMetadata.Text>();
            var credits = new List<FontXmlMetadata.Field>();
            int depth = reader.Depth;
            if(!reader.IsEmptyElement) {
                while(ReadNode(reader, context) && reader.Depth > depth) {
                    if(reader.Depth != depth + 1)
                        continue;
                    if(element == "credits" && IsElement(reader, "credit"))
                        credits.Add(ReadField(reader, context));
                    else if(element is "description" or "license" or "copyright" or "trademark" && IsElement(reader, "text"))
                        values.Add(ReadText(reader, context));
                }
            }
            return new FontXmlMetadata.Field(element, id, url, name, role, direction, values, credits);
        }
        static FontXmlMetadata.Text ReadText(XmlReader reader, ReadingContext context) {
            string? language = reader.GetAttribute("lang", XmlNamespace) ?? reader.GetAttribute("lang");
            var value = new StringBuilder();
            int depth = reader.Depth;
            if(!reader.IsEmptyElement) {
                while(ReadNode(reader, context) && reader.Depth > depth) {
                    if(reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
                        value.Append(reader.Value);
                }
            }
            return new FontXmlMetadata.Text(language, value.ToString());
        }
        static bool ReadNode(XmlReader reader, ReadingContext context) {
            context.CheckCancellation();
            bool read = reader.Read();
            if(read && reader.NodeType == XmlNodeType.Element && reader.Depth >= context.Limits.MaxXmlDepth)
                throw new DecodeLimitException(nameof(FontReadLimits.MaxXmlDepth));
            return read;
        }
        static bool IsElement(XmlReader reader, string localName) {
            return reader.NodeType == XmlNodeType.Element && reader.LocalName == localName && reader.NamespaceURI.Length == 0;
        }
        sealed class XmlInput(Stream stream, ReadingContext context)
            : StreamReader(stream, strictUtf8, detectEncodingFromByteOrderMarks: false) {
            public override int Read(char[] buffer, int index, int count) {
                context.CheckCancellation();
                return base.Read(buffer, index, Math.Min(count, ReadingContext.CopyChunkSize));
            }
        }
    }
}
