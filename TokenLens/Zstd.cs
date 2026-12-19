using System;
using System.Buffers;
using System.IO;
using System.Runtime.InteropServices;

namespace TokenLens;

internal static unsafe class Zstd
{
    private const string Library = @"C:\Program Files\Git\mingw64\bin\libzstd.dll";
    internal static readonly bool Available=File.Exists(Library);
    private const DllImportSearchPath Search =
        DllImportSearchPath.System32 | DllImportSearchPath.UseDllDirectoryForDependencies;
    private const int Chunk = 128 * 1024;

    [StructLayout(LayoutKind.Sequential)]
    private struct Buffer
    {
        public byte* Data;
        public nuint Size;
        public nuint Position;
    }

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Search)]
    private static extern IntPtr ZSTD_createDStream();
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Search)]
    private static extern nuint ZSTD_initDStream(IntPtr stream);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Search)]
    private static extern nuint ZSTD_decompressStream(IntPtr stream, ref Buffer output, ref Buffer input);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Search)]
    private static extern nuint ZSTD_freeDStream(IntPtr stream);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Search)]
    private static extern uint ZSTD_isError(nuint result);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(Search)]
    private static extern IntPtr ZSTD_getErrorName(nuint result);

    private static nuint Check(nuint result)
    {
        if (ZSTD_isError(result) != 0)
            throw new InvalidDataException(Marshal.PtrToStringUTF8(ZSTD_getErrorName(result)));
        return result;
    }

    // The caller owns the stream. The callback must consume each block before returning.
    public static void Read(Stream input, Action<byte[], int> onBlock)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(onBlock);
        IntPtr stream = ZSTD_createDStream();
        if (stream == IntPtr.Zero) throw new OutOfMemoryException();
        byte[]? source = null, target = null;
        try
        {
            nuint remaining = Check(ZSTD_initDStream(stream));
            source = ArrayPool<byte>.Shared.Rent(Chunk);
            target = ArrayPool<byte>.Shared.Rent(Chunk);
            int count;
            while ((count = input.Read(source, 0, Chunk)) > 0)
            {
                fixed (byte* src = source, dst = target)
                {
                    var from = new Buffer { Data = src, Size = (nuint)count };
                    // Continue on the same context across concatenated frames. A full
                    // output block may also require draining with no input left.
                    while (true)
                    {
                        var to = new Buffer { Data = dst, Size = Chunk };
                        nuint previous = from.Position;
                        remaining = Check(ZSTD_decompressStream(stream, ref to, ref from));
                        if (to.Position != 0) onBlock(target, (int)to.Position);
                        if (from.Position == from.Size && (remaining == 0 || to.Position < to.Size)) break;
                        if (previous == from.Position && to.Position == 0)
                            throw new InvalidDataException("Zstandard decoder stalled.");
                    }
                }
            }
            if (remaining != 0) throw new InvalidDataException("Truncated Zstandard frame.");
        }
        finally
        {
            ZSTD_freeDStream(stream);
            if (source != null) ArrayPool<byte>.Shared.Return(source, clearArray: true);
            if (target != null) ArrayPool<byte>.Shared.Return(target, clearArray: true);
        }
    }
}
