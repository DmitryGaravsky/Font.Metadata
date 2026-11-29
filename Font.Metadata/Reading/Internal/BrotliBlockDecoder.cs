using System;
using System.Buffers;
using System.IO;
using System.IO.Compression;

namespace Fonts.Metadata.Internal {
    internal static class BrotliBlockDecoder {
        internal delegate void ReceiveChunk(ReadOnlySpan<byte> bytes, long offset);
        internal static void Decode(ReadOnlySpan<byte> input, long expected, ReadingContext context,
            DecodeBudget budget, ReceiveChunk receive, bool probeDeclaredLength = false) {
            var decoder = new BrotliDecoder();
            try {
                var scratch = new byte[ReadingContext.CopyChunkSize];
                int source = 0;
                long produced = 0;
                while(true) {
                    context.CheckCancellation();
                    int inputLength = Math.Min(ReadingContext.CopyChunkSize, input.Length - source);
                    int outputLength = budget.OutputSize(scratch.Length);
                    if(probeDeclaredLength)
                        outputLength = (int)Math.Min(outputLength, expected - produced + 1);
                    long remaining = budget.Remaining;
                    var status = decoder.Decompress(input.Slice(source, inputLength), scratch.AsSpan(0, outputLength),
                        out int consumed, out int written);
                    source += consumed;
                    int usable = (int)Math.Min(written, remaining);
                    receive(scratch.AsSpan(0, usable), produced);
                    produced += written;
                    budget.Charge(written);
                    if(produced > expected)
                        throw new InvalidDataException(ContainerMessages.Compression);
                    if(status == OperationStatus.Done) {
                        if(source != input.Length || produced != expected)
                            throw new InvalidDataException(ContainerMessages.Compression);
                        return;
                    }
                    if(status == OperationStatus.InvalidData || (consumed == 0 && written == 0) ||
                        (status == OperationStatus.NeedMoreData && source == input.Length))
                        throw new InvalidDataException(ContainerMessages.Compression);
                }
            }
            finally {
                decoder.Dispose();
            }
        }
    }
}
