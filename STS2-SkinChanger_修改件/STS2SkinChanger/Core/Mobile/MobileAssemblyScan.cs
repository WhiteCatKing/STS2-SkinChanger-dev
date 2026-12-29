using System.Reflection.PortableExecutable;

namespace STS2SkinChanger.Catalog;

// Large skin DLLs may contain embedded art. Metadata scans need only a few sections.
// Default keeps the stream open for lazy method-body access until the reader is disposed.
internal static class MobileAssemblyScan
{
    internal static bool Enabled { get; set; }

    internal static PEStreamOptions Options(Stream stream) =>
        Enabled && stream.CanSeek && stream.Length >= 1024 * 1024
            ? PEStreamOptions.Default : PEStreamOptions.PrefetchEntireImage;
}
