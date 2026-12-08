using System.Runtime.InteropServices;

namespace Aprillz.MewUI;

/// <summary>
/// Maps the Linux shared-object names this backend and its dependencies import onto the names Android
/// exports. Android ships <c>libEGL.so</c> and <c>libGLESv2.so</c> without the version suffix, and the text
/// stack's libraries are not on the platform at all: they are expected to arrive with the app
/// (<c>AndroidNativeLibrary</c>) or the import fails, which the font layer treats as "no FreeType".
/// </summary>
internal static class AndroidSonames
{
    private static readonly Dictionary<string, string[]> Map = new(StringComparer.Ordinal)
    {
        ["libEGL.so.1"] = ["libEGL", "libEGL.so"],
        ["libEGL.so"] = ["libEGL"],
        ["libGLESv2.so.2"] = ["libGLESv2", "libGLESv2.so"],
        ["libGLESv2.so"] = ["libGLESv2"],
        ["libfreetype.so.6"] = ["libfreetype", "libfreetype.so"],
        ["libfreetype.so"] = ["libfreetype"],
        ["libharfbuzz.so.0"] = ["libharfbuzz", "libharfbuzz.so"],
        ["libharfbuzz.so"] = ["libharfbuzz"],
        ["libfontconfig.so.1"] = ["libfontconfig", "libfontconfig.so"],
        ["libfontconfig.so"] = ["libfontconfig"],
        ["libc"] = ["libc"],
    };

    private static bool _installed;

    public static void Install()
    {
        if (_installed)
        {
            return;
        }

        _installed = true;
        foreach (var assembly in Assemblies())
        {
            try
            {
                NativeLibrary.SetDllImportResolver(assembly, Resolve);
            }
            catch (InvalidOperationException)
            {
                // Another resolver is already installed for this assembly; theirs wins.
            }
        }
    }

    private static IEnumerable<System.Reflection.Assembly> Assemblies()
    {
        yield return typeof(AndroidSonames).Assembly;
    }

    private static nint Resolve(string libraryName, System.Reflection.Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!Map.TryGetValue(libraryName, out var candidates))
        {
            return 0;
        }

        foreach (var candidate in candidates)
        {
            if (NativeLibrary.TryLoad(candidate, assembly, searchPath, out var handle))
            {
                return handle;
            }
        }

        return 0;
    }
}
