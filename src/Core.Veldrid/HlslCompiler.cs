using System;
using System.Runtime.InteropServices;
using System.Text;

namespace UAlbion.Core.Veldrid;

/// <summary>
/// Compiles HLSL in the same way as Veldrid does it for Direct3D 11. Veldrid never gives the result back, so the big shaders
/// took more than ten seconds at every start. With this the result can be kept on the disk, see <see cref="ShaderCache"/>.
/// </summary>
static unsafe class HlslCompiler
{
    const uint OptimizationLevel3 = 1 << 15; // The same as Veldrid

    [DllImport("d3dcompiler_47.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32 | DllImportSearchPath.AssemblyDirectory)]
    static extern int D3DCompile(
        byte* source, nuint length, byte* sourceName, void* defines, void* include,
        byte* entryPoint, byte* target, uint flags1, uint flags2, void** code, void** errors);

    /// <summary>The byte code, or null if it didn't work. Then Veldrid has to try it and can tell what is wrong.</summary>
    public static byte[] Compile(byte[] source, string entryPoint, bool isVertexShader)
    {
        var entry = Encoding.ASCII.GetBytes(entryPoint + '\0');
        var target = Encoding.ASCII.GetBytes((isVertexShader ? "vs_5_0" : "ps_5_0") + '\0');
        void* code = null;
        void* errors = null;
        try
        {
            int result;
            fixed (byte* sourcePointer = source)
            fixed (byte* entryPointer = entry)
            fixed (byte* targetPointer = target)
            {
                result = D3DCompile(sourcePointer, (nuint)source.Length, null, null, null,
                    entryPointer, targetPointer, OptimizationLevel3, 0, &code, &errors);
            }

            if (result < 0 || code == null)
                return null;

            // ID3DBlob: QueryInterface, AddRef, Release, GetBufferPointer, GetBufferSize
            var methods = *(void***)code;
            var data = ((delegate* unmanaged[Stdcall]<void*, byte*>)methods[3])(code);
            var size = ((delegate* unmanaged[Stdcall]<void*, nuint>)methods[4])(code);
            var bytes = new ReadOnlySpan<byte>(data, checked((int)size)).ToArray();
            return IsValid(bytes) ? bytes : null;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
        finally
        {
            Release(code);
            Release(errors);
        }
    }

    static void Release(void* blob)
    {
        if (blob != null)
            ((delegate* unmanaged[Stdcall]<void*, uint>)(*(void***)blob)[2])(blob);
    }

    /// <summary>Starts with "DXBC" and has the length that is written in it, so the file isn't cut off</summary>
    public static bool IsValid(ReadOnlySpan<byte> bytes) =>
        bytes.Length > 32
        && bytes[..4].SequenceEqual("DXBC"u8)
        && BitConverter.ToInt32(bytes[24..28]) == bytes.Length;
}
