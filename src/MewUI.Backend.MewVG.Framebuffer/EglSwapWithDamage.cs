using System.Runtime.InteropServices;

using Aprillz.MewUI.Native;

namespace Aprillz.MewUI.Rendering.OpenGL;

/// <summary>
/// <c>eglSwapBuffersWithDamageKHR</c>, resolved from the driver once per process. Presenting with the rectangles
/// this frame changed lets the compositor touch only those instead of the whole display, which is what matters on
/// a phone: it does not change what this process draws, only what the system has to re-composite afterwards.
/// </summary>
/// <remarks>
/// The entry point is optional - <c>EGL_KHR_swap_buffers_with_damage</c>, or the same thing under the EXT name - so
/// every caller falls back to <c>eglSwapBuffers</c> when the driver has neither. Reporting damage is only correct
/// when the buffer being presented holds a complete frame: a caller that leaves parts of it untouched must pass the
/// whole surface instead of a few rectangles.
/// </remarks>
internal static unsafe class EglSwapWithDamage
{
    private delegate bool SwapBuffersWithDamage(nint dpy, nint surface, int* rects, int nRects);

    private static SwapBuffersWithDamage? _swap;
    private static int[] _rects = [];
    private static bool _resolved;

    /// <summary>
    /// Presents <paramref name="surface"/> with <paramref name="areas"/> as damage. Returns false when the driver has
    /// no damage swap or nothing was reported, in which case the caller swaps the whole surface itself.
    /// </summary>
    internal static bool TrySwap(nint dpy, nint surface, IReadOnlyList<PixelArea>? areas, out bool swapped)
    {
        swapped = false;
        if (surface == 0 || areas is not { Count: > 0 } || Resolve(dpy) is not { } swap)
        {
            return false;
        }

        int count = areas.Count;
        if (_rects.Length < count * 4)
        {
            _rects = new int[count * 4];
        }

        for (int index = 0; index < count; index++)
        {
            var area = areas[index];
            int offset = index * 4;
            _rects[offset + 0] = area.X;
            _rects[offset + 1] = area.Y;
            _rects[offset + 2] = area.Width;
            _rects[offset + 3] = area.Height;
        }

        fixed (int* rects = _rects)
        {
            swapped = swap(dpy, surface, rects, count);
        }

        return true;
    }

    private static SwapBuffersWithDamage? Resolve(nint dpy)
    {
        if (_resolved)
        {
            return _swap;
        }

        _resolved = true;

        (string Extension, string EntryPoint)[] candidates =
        [
            ("EGL_KHR_swap_buffers_with_damage", "eglSwapBuffersWithDamageKHR"),
            ("EGL_EXT_swap_buffers_with_damage", "eglSwapBuffersWithDamageEXT"),
        ];

        foreach (var (extension, entryPoint) in candidates)
        {
            if (!LibEgl.HasExtension(dpy, extension))
            {
                continue;
            }

            nint address = LibEgl.eglGetProcAddress(entryPoint);
            if (address == 0)
            {
                continue;
            }

            _swap = Marshal.GetDelegateForFunctionPointer<SwapBuffersWithDamage>(address);
            Console.Error.WriteLine($"[MewUI] present: {entryPoint} ({extension})");
            break;
        }

        return _swap;
    }
}
