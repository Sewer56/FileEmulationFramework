using Reloaded.Hooks.Definitions;
using Reloaded.Memory;

namespace FileEmulationFramework.Utilities;

/// <summary>
/// Skips hooks while a thread is starting or exiting. Running .NET code there can deadlock or crash.
/// </summary>
internal static unsafe class LoaderLockStub
{
    private const int StubSize = 64;
    private const int AllocationSize = 4096;

    private static byte* _nextStub;

    private static ReadOnlySpan<byte> CodeX64 => new byte[]
    {
        0x65, 0x48, 0x8B, 0x04, 0x25, 0x60, 0x00, 0x00, 0x00, // mov rax, [gs:0x60]   ; PEB
        0x48, 0x8B, 0x80, 0x10, 0x01, 0x00, 0x00,             // mov rax, [rax+0x110] ; LoaderLock
        0x48, 0x8B, 0x40, 0x10,                               // mov rax, [rax+0x10]  ; OwningThread
        0x65, 0x3B, 0x04, 0x25, 0x48, 0x00, 0x00, 0x00,       // cmp eax, [gs:0x48]   ; Current Thread ID
        0x74, 0x0C,                                           // je original
        0x48, 0xB8, 0, 0, 0, 0, 0, 0, 0, 0,                   // mov rax, hook
        0xFF, 0xE0,                                           // jmp rax
        0x48, 0xB8, 0, 0, 0, 0, 0, 0, 0, 0,                   // original: mov rax, original
        0xFF, 0xE0                                            // jmp rax
    };

    private static ReadOnlySpan<byte> CodeX86 => new byte[]
    {
        0x64, 0xA1, 0x30, 0x00, 0x00, 0x00,                   // mov eax, [fs:0x30]   ; PEB
        0x8B, 0x80, 0xA0, 0x00, 0x00, 0x00,                   // mov eax, [eax+0xA0]  ; LoaderLock
        0x8B, 0x40, 0x0C,                                     // mov eax, [eax+0x0C]  ; OwningThread
        0x64, 0x3B, 0x05, 0x24, 0x00, 0x00, 0x00,             // cmp eax, [fs:0x24]   ; Current Thread ID
        0x74, 0x07,                                           // je original
        0xB8, 0, 0, 0, 0,                                     // mov eax, hook
        0xFF, 0xE0,                                           // jmp eax
        0xB8, 0, 0, 0, 0,                                     // original: mov eax, original
        0xFF, 0xE0                                            // jmp eax
    };

    /// <summary>
    /// Creates a hook which is skipped if the thread holds the loader lock.
    /// </summary>
    /// <param name="function">The function to hook.</param>
    /// <param name="hooks">The hooks library.</param>
    /// <param name="methodName">Name of the method in <see cref="FileAccessServer"/>.</param>
    public static IHook<T> HookOutsideLoaderLock<T>(this IFunction<T> function, IReloadedHooks hooks, string methodName)
    {
        if (_nextStub == null)
            _nextStub = (byte*)Memory.Instance.Allocate(AllocationSize).Address;

        var stub = _nextStub;
        _nextStub += StubSize;

        var is64Bit = IntPtr.Size == 8;
        var code = is64Bit ? CodeX64 : CodeX86;
        code.CopyTo(new Span<byte>(stub, StubSize));

        *(nint*)(stub + (is64Bit ? 32 : 25)) = (nint)hooks.Utilities.GetFunctionPointer(typeof(FileAccessServer), methodName);
        var hook = function.Hook(stub);
        *(nint*)(stub + (is64Bit ? 44 : 32)) = hook.OriginalFunctionAddress;
        return hook;
    }
}
