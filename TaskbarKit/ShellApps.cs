using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace TaskbarKit;

/// <summary>An app from the Start menu's list: its name and what to hand ShellExecute to start it.</summary>
internal sealed record ShellApp(string Name, string Target);

/// <summary>
/// What a launcher needs to ask the Windows shell: which apps the Start menu
/// lists, and the icon, the name and the identity of anything that can be
/// started.
///
/// A target is a full path (an exe, a shortcut, any file or folder), an app
/// from the Start menu written as "shell:AppsFolder\" and its app ID, or a
/// URL. Everything here asks the shell from outside, the way Explorer's own
/// windows do, and holds on to nothing between calls: every shell object is
/// let go of before the method returns. Nothing throws; a failure is written
/// to the log and the answer is null or empty.
/// </summary>
internal static unsafe class ShellApps
{
    public const string AppsFolderPrefix = @"shell:AppsFolder\";

    private const string AppsFolder = "shell:AppsFolder";

    // The forms of an item's name: as Explorer shows it, and as its folder
    // would take it back. For an app in the Start menu's list the second is
    // its app ID.
    private const uint SIGDN_NORMALDISPLAY = 0;
    private const uint SIGDN_PARENTRELATIVEPARSING = 0x80018001;

    // The icon, never a thumbnail of the contents: a picture file should look
    // like a picture file, not like the picture.
    private const int SIIGBF_ICONONLY = 0x4;

    // The scheme is a protocol ("https"), not a file type or a program's name.
    private const uint ASSOCF_IS_PROTOCOL = 0x1000;
    private const int ASSOCSTR_EXECUTABLE = 2;
    private const int ASSOCSTR_FRIENDLYAPPNAME = 4;
    private const int ASSOCSTR_APPID = 21;

    // A property value that is text.
    private const ushort VT_LPWSTR = 31;

    // Windows Installer's word for "installed on this PC".
    private const int INSTALLSTATE_LOCAL = 3;

    private static readonly Guid EnumItemsHandler = new("94F60519-2850-4924-AA5A-D15E84868039");

    // System.AppUserModel.ID: the app ID a shortcut gives the windows it opens.
    private static readonly PropertyKey AppIdKey = new(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);

    // System.Link.TargetParsingPath: where a shortcut points.
    private static readonly PropertyKey LinkTargetKey = new(new Guid("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"), 2);
    private static readonly PropertyKey LinkArgumentsKey = new(new Guid("436F2667-14E2-4FEB-B30A-146C53B5B674"), 100);

    /// <summary>
    /// Every app in shell:AppsFolder, which is what Start's "All apps" lists,
    /// Store apps and desktop apps alike, sorted by name. <see cref="ShellApp.Target"/>
    /// is <see cref="AppsFolderPrefix"/> and the app's ID. Empty when the shell
    /// won't say. The shell takes its time over this, about 170 ms for 300
    /// apps however it is asked, so call it off the UI thread.
    /// </summary>
    public static IReadOnlyList<ShellApp> StartApps()
    {
        var apps = new List<ShellApp>();
        try
        {
            var folder = ItemOf(AppsFolder);
            if (folder == null)
                return apps;

            try
            {
                var handler = EnumItemsHandler;
                var iid = typeof(IEnumShellItems).GUID;
                if (folder.BindToHandler(0, ref handler, ref iid, out var items) != 0 || items == null)
                    return apps;

                try
                {
                    // Nearly all the time goes on the first of these: the shell
                    // puts the whole list together before it hands over one
                    // app. The names then cost next to nothing.
                    while (items.Next(1, out var app, out uint fetched) == 0 && fetched == 1 && app != null)
                    {
                        try
                        {
                            string? name = NameOf(app, SIGDN_NORMALDISPLAY);
                            string? id = NameOf(app, SIGDN_PARENTRELATIVEPARSING);
                            if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(id))
                                apps.Add(new ShellApp(name, AppsFolderPrefix + id));
                        }
                        finally
                        {
                            Release(app);
                        }
                    }
                }
                finally
                {
                    Release(items);
                }
            }
            finally
            {
                Release(folder);
            }

            apps.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return apps;
        }
        catch (Exception ex)
        {
            Log.Error("Listing the Start menu's apps failed", ex);
            return [];
        }
    }

    /// <summary>
    /// The icon the shell shows for a file, a folder, a shortcut or
    /// "shell:AppsFolder\id": 32-bit with real transparency, exactly
    /// <paramref name="size"/> pixels each way. The caller owns it. Null when
    /// the shell has none, and for a URL, which <see cref="IconForUrl"/> takes.
    /// Works from a thread-pool thread and from the UI thread.
    /// </summary>
    public static Bitmap? Icon(string target, int size)
    {
        if (size <= 0 || string.IsNullOrWhiteSpace(target) || IsUrl(target))
            return null;

        try
        {
            var item = ItemOf(target);
            if (item == null)
                return null;

            try
            {
                // The item seen another way: one object, let go of once.
                if (item is not IShellItemImageFactory factory
                    || factory.GetImage(new SIZE { Width = size, Height = size }, SIIGBF_ICONONLY, out nint image) != 0
                    || image == 0)
                {
                    return null;
                }

                try
                {
                    return FromShellBitmap(image, size);
                }
                finally
                {
                    DeleteObject(image);
                }
            }
            finally
            {
                Release(item);
            }
        }
        catch (Exception ex)
        {
            Log.Error("Reading an icon from the shell failed", ex);
            return null;
        }
    }

    /// <summary>
    /// The icon of the app that opens a URL's scheme: the default browser for
    /// https, and for any other scheme whichever app registered it. Null when
    /// no app can be found for it.
    /// </summary>
    public static Bitmap? IconForUrl(string url, int size)
    {
        if (size <= 0 || !IsUrl(url))
            return null;

        try
        {
            string scheme = url[..url.IndexOf(':')];

            // A Store app that handles the scheme is known only by its app
            // ID; Windows names no exe for it. A desktop app can have an app
            // ID too, but one the Start menu may not list, so its exe comes
            // next.
            if (Association(scheme, ASSOCSTR_APPID) is { } appId
                && Icon(AppsFolderPrefix + appId, size) is { } fromAppId)
            {
                return fromAppId;
            }

            if (Association(scheme, ASSOCSTR_EXECUTABLE) is { } exe
                && File.Exists(exe)
                && Icon(exe, size) is { } fromExe)
            {
                return fromExe;
            }

            // Last, the handler's name, looked up among the Start menu's apps.
            if (Association(scheme, ASSOCSTR_FRIENDLYAPPNAME) is { } name)
            {
                foreach (var app in StartApps())
                {
                    if (string.Equals(app.Name, name, StringComparison.CurrentCultureIgnoreCase))
                        return Icon(app.Target, size);
                }
            }

            return null;
        }
        catch (Exception ex)
        {
            Log.Error("Finding the app that opens a link failed", ex);
            return null;
        }
    }

    /// <summary>
    /// The name to show for a target: an app's name, an exe's description from
    /// its version information, a shortcut's name, a folder's name, or a
    /// file's name without its extension. Null for a URL and for anything the
    /// shell can't find.
    /// </summary>
    public static string? NameOf(string target)
    {
        if (string.IsNullOrWhiteSpace(target) || IsUrl(target))
            return null;

        try
        {
            bool file = !IsStartApp(target) && File.Exists(target);

            // An exe's file name is often short for the app ("mspaint"); its
            // description is what the taskbar and Task Manager call it.
            if (file && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                string? description = FileVersionInfo.GetVersionInfo(target).FileDescription?.Trim();
                if (!string.IsNullOrEmpty(description))
                    return description;
            }

            var item = ItemOf(target);
            if (item == null)
                return null;

            try
            {
                string? name = NameOf(item, SIGDN_NORMALDISPLAY);

                // The shell shows or hides extensions as the user has set it
                // to; here the answer should not depend on that.
                string extension = file ? Path.GetExtension(target) : "";
                if (name != null && extension.Length > 1 && name.Length > extension.Length
                    && name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                {
                    name = name[..^extension.Length];
                }

                return string.IsNullOrEmpty(name) ? null : name;
            }
            finally
            {
                Release(item);
            }
        }
        catch (Exception ex)
        {
            Log.Error("Reading a name from the shell failed", ex);
            return null;
        }
    }

    /// <summary>
    /// What a running copy of the target can be recognised by: the exe it
    /// runs, and the app ID the taskbar groups its windows under. Either can
    /// be missing. A Store app has only the ID; a desktop app from the Start
    /// menu has the ID and, where the ID or its shortcut names one, the exe; a
    /// shortcut has the exe it points to and the ID it carries, if any; an exe
    /// has itself. A URL, a folder or a document has neither.
    /// </summary>
    public static (string? ExePath, string? AppId) Identify(string target)
    {
        if (string.IsNullOrWhiteSpace(target) || IsUrl(target))
            return (null, null);

        try
        {
            if (IsStartApp(target))
            {
                string appId = target[AppsFolderPrefix.Length..];
                if (appId.Length == 0)
                    return (null, null);

                // Many desktop apps have their exe's path for an ID. The rest
                // are listed through a shortcut, which says where it points.
                string? exe = AppMatch.ExePathOf(appId);
                if (exe == null || !File.Exists(exe))
                {
                    // An installer's icon holder is never what runs, and from
                    // here there is no shortcut file to ask for the real exe.
                    string? linked = ExeOnly(Property(target, LinkTargetKey));
                    exe = linked != null && !IsIconHolder(linked) ? linked : exe;
                }

                return (exe, appId);
            }

            if (target.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                return ReadShortcut(target);

            if (target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                return (Path.GetFullPath(target), null);

            return (null, null);
        }
        catch (Exception ex)
        {
            Log.Error("Working out what a target runs failed", ex);
            return (null, null);
        }
    }

    /// <summary>True for a shortcut, or an entry of Start's made from one, that starts its program with arguments.</summary>
    public static bool HasArguments(string target)
    {
        try
        {
            if (IsStartApp(target))
                return !string.IsNullOrWhiteSpace(Property(target, LinkArgumentsKey));
            if (!target.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                return false;

            object link = new ShellLinkCom();
            try
            {
                var buffer = new char[1024];
                return link is IPersistFile persist && persist.Load(target, 0) == 0
                    && link is IShellLinkW shortcut && shortcut.GetArguments(buffer, buffer.Length) == 0
                    && buffer[0] != '\0';
            }
            finally
            {
                Release(link);
            }
        }
        catch (Exception ex)
        {
            Log.Error("Reading a shortcut's arguments failed", ex);
            return false;
        }
    }

    /// <summary>
    /// True for a URL with a scheme, such as "https://…", "steam://…" or
    /// "ms-settings:…", and false for a path or a "shell:" name. A single
    /// letter before the colon is a drive, not a scheme.
    /// </summary>
    public static bool IsUrl(string target)
    {
        if (string.IsNullOrEmpty(target))
            return false;

        int colon = target.IndexOf(':');
        if (colon < 2 || !char.IsAsciiLetter(target[0]))
            return false;

        for (int i = 1; i < colon; i++)
        {
            char c = target[i];
            if (!char.IsAsciiLetterOrDigit(c) && c != '+' && c != '-' && c != '.')
                return false;
        }

        return !target.AsSpan(0, colon).Equals("shell", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsStartApp(string target) =>
        target.StartsWith(AppsFolderPrefix, StringComparison.OrdinalIgnoreCase);

    // A shortcut can point at a folder or a document, which no running app is
    // recognised by. Only an exe counts.
    private static string? ExeOnly(string? path) =>
        path != null && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && Path.IsPathFullyQualified(path)
            ? path
            : null;

    // Where a shortcut file points and the app ID it carries, read from the
    // file itself. Nothing is searched for and the file is not changed, as
    // "resolving" a shortcut whose target has moved would do. The shell's
    // properties for the file say the same, but take fifteen times as long.
    private static (string? ExePath, string? AppId) ReadShortcut(string file)
    {
        object link = new ShellLinkCom();
        try
        {
            if (link is not IPersistFile persist || persist.Load(file, 0) != 0)
                return (null, null);

            string? exe = null;
            var buffer = new char[1024];
            if (link is IShellLinkW shortcut && shortcut.GetPath(buffer, buffer.Length, 0, 0) == 0)
            {
                int end = Array.IndexOf(buffer, '\0');
                exe = ExeOnly(new string(buffer, 0, end < 0 ? buffer.Length : end));
            }

            if (exe != null && IsIconHolder(exe))
                exe = ExeOnly(InstalledTarget(file));

            string? appId = null;
            var key = AppIdKey;
            if (link is IPropertyStore properties && properties.GetValue(ref key, out var value) == 0)
            {
                try
                {
                    if (value.Type == VT_LPWSTR && value.Pointer != 0)
                        appId = Marshal.PtrToStringUni(value.Pointer);
                }
                finally
                {
                    PropVariantClear(ref value);
                }
            }

            return (exe, string.IsNullOrWhiteSpace(appId) ? null : appId);
        }
        finally
        {
            Release(link);
        }
    }

    // A shortcut made by a Windows Installer package can name the product
    // instead of the exe. Asked for its path, it gives a small exe under
    // Windows\Installer that holds nothing but the icon.
    private static bool IsIconHolder(string path) =>
        path.StartsWith(
            Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Installer") + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);

    // The exe such a shortcut really starts, which Windows Installer knows.
    // Only asked for those shortcuts, so its library is not loaded otherwise.
    private static string? InstalledTarget(string shortcut)
    {
        // Each is a GUID in braces, 38 characters and a closing zero.
        var product = new char[39];
        var feature = new char[39];
        var component = new char[39];
        if (MsiGetShortcutTargetW(shortcut, product, feature, component) != 0)
            return null;

        var path = new char[1024];
        uint length = (uint)path.Length;
        int state = MsiGetComponentPathW(new string(product, 0, 38), new string(component, 0, 38), path, ref length);
        return state == INSTALLSTATE_LOCAL && length > 0 && length < path.Length ? new string(path, 0, (int)length) : null;
    }

    // The shell's object for a path or a "shell:" name; null when there is no
    // such thing. The caller lets go of it.
    private static IShellItem2? ItemOf(string target)
    {
        var iid = typeof(IShellItem2).GUID;
        return SHCreateItemFromParsingName(target, 0, ref iid, out var item) == 0 ? item : null;
    }

    private static string? NameOf(IShellItem2 item, uint form)
    {
        if (item.GetDisplayName(form, out nint text) != 0 || text == 0)
            return null;

        try
        {
            return Marshal.PtrToStringUni(text);
        }
        finally
        {
            Marshal.FreeCoTaskMem(text);
        }
    }

    // One text property of a target, or null when it has none.
    private static string? Property(string target, PropertyKey key)
    {
        var item = ItemOf(target);
        if (item == null)
            return null;

        try
        {
            if (item.GetString(ref key, out nint text) != 0 || text == 0)
                return null;

            try
            {
                string? value = Marshal.PtrToStringUni(text);
                return string.IsNullOrWhiteSpace(value) ? null : value;
            }
            finally
            {
                Marshal.FreeCoTaskMem(text);
            }
        }
        finally
        {
            Release(item);
        }
    }

    // What Windows has on record for a URL scheme: the app's ID, its exe or
    // its name.
    private static string? Association(string scheme, int what)
    {
        var buffer = new char[1024];
        uint length = (uint)buffer.Length;
        if (AssocQueryStringW(ASSOCF_IS_PROTOCOL, what, scheme, null, buffer, ref length) != 0 || length <= 1)
            return null;

        // The length counts the closing zero.
        return new string(buffer, 0, (int)length - 1);
    }

    // The shell hands over a GDI bitmap whose colours are already multiplied
    // by their alpha. GDI+ wants them unmultiplied, and its own conversion
    // from a GDI bitmap throws the alpha away, so the pixels are copied out
    // and put right here.
    private static Bitmap? FromShellBitmap(nint image, int size)
    {
        BITMAP info = default;
        if (GetObjectW(image, sizeof(BITMAP), &info) == 0 || info.bmWidth <= 0 || info.bmHeight == 0)
            return null;

        int width = info.bmWidth, height = Math.Abs(info.bmHeight);
        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        bool read;
        try
        {
            var bits = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                // A negative height asks for the top row first, which is how
                // GDI+ keeps its rows, whichever way up the shell's bitmap is.
                var header = new BITMAPINFO
                {
                    biSize = 40,
                    biWidth = width,
                    biHeight = -height,
                    biPlanes = 1,
                    biBitCount = 32,
                };

                nint dc = CreateCompatibleDC(0);
                int rows;
                try
                {
                    rows = GetDIBits(dc, image, 0, (uint)height, bits.Scan0, &header, 0);
                }
                finally
                {
                    DeleteDC(dc);
                }

                read = rows == height;
                if (read)
                    Unmultiply((uint*)bits.Scan0, width * height);
            }
            finally
            {
                bitmap.UnlockBits(bits);
            }

            if (!read)
            {
                bitmap.Dispose();
                return null;
            }

            if (width == size && height == size)
                return bitmap;

            var fitted = Fit(bitmap, size);
            bitmap.Dispose();
            return fitted;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    private static void Unmultiply(uint* pixels, int count)
    {
        // An old icon with no alpha channel comes with every alpha byte zero.
        // Read as alpha that would be an empty picture, so it is taken as solid.
        bool hasAlpha = false;
        for (int i = 0; i < count && !hasAlpha; i++)
            hasAlpha = pixels[i] >> 24 != 0;

        if (!hasAlpha)
        {
            for (int i = 0; i < count; i++)
                pixels[i] |= 0xFF000000;
            return;
        }

        for (int i = 0; i < count; i++)
        {
            uint pixel = pixels[i];
            uint alpha = pixel >> 24;
            if (alpha == 255)
                continue;

            if (alpha == 0)
            {
                pixels[i] = 0;
                continue;
            }

            uint red = Math.Min(255, (((pixel >> 16) & 255) * 255 + alpha / 2) / alpha);
            uint green = Math.Min(255, (((pixel >> 8) & 255) * 255 + alpha / 2) / alpha);
            uint blue = Math.Min(255, ((pixel & 255) * 255 + alpha / 2) / alpha);
            pixels[i] = alpha << 24 | red << 16 | green << 8 | blue;
        }
    }

    // The shell may answer with another size than it was asked for. The
    // picture is scaled to fit the square, keeping its shape.
    private static Bitmap Fit(Bitmap source, int size)
    {
        double scale = Math.Min((double)size / source.Width, (double)size / source.Height);
        int width = Math.Max(1, (int)Math.Round(source.Width * scale));
        int height = Math.Max(1, (int)Math.Round(source.Height * scale));

        var fitted = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        try
        {
            using var graphics = Graphics.FromImage(fitted);
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

            // Without this the scaler blends the edge pixels with nothing, and
            // a picture that reaches its edge gets a faint border.
            using var edges = new ImageAttributes();
            edges.SetWrapMode(WrapMode.TileFlipXY);
            graphics.DrawImage(source,
                new Rectangle((size - width) / 2, (size - height) / 2, width, height),
                0, 0, source.Width, source.Height, GraphicsUnit.Pixel, edges);
            return fitted;
        }
        catch
        {
            fitted.Dispose();
            throw;
        }
    }

    // Each of these is an open handle until it is let go of, and the garbage
    // collector can take hours to get round to it in this app.
    private static void Release(object? instance)
    {
        try
        {
            if (instance != null && Marshal.IsComObject(instance))
                Marshal.ReleaseComObject(instance);
        }
        catch
        {
            // Letting go is tidying up; nothing depends on it having worked.
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey(Guid set, uint id)
    {
        public Guid Set = set;
        public uint Id = id;
    }

    // A property's value, as far as text goes: its type, and for text a
    // pointer to it.
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropertyValue
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public nint Pointer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int Width;
        public int Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public ushort bmPlanes;
        public ushort bmBitsPixel;
        public nint bmBits;
    }

    // The header, and room for the three colour masks some formats write
    // after it. None are written for the plain 32-bit format asked for here.
    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
        public fixed uint masks[3];
    }

    /// <summary>An item in the shell's namespace: its names, its properties and what is inside it.</summary>
    [ComImport, Guid("7E9FB0D3-919F-4307-AB2E-9B1860310C93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem2
    {
        // IShellItem
        [PreserveSig] int BindToHandler(nint bindContext, ref Guid handler, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IEnumShellItems? result);
        [PreserveSig] int GetParent(out nint parent);
        [PreserveSig] int GetDisplayName(uint form, out nint name);
        [PreserveSig] int GetAttributes(uint mask, out uint attributes);
        [PreserveSig] int Compare(nint other, uint hint, out int order);

        // IShellItem2. Only GetString is used; the others hold its place.
        [PreserveSig] int GetPropertyStore(int flags, ref Guid iid, out nint store);
        [PreserveSig] int GetPropertyStoreWithCreateObject(int flags, nint createObject, ref Guid iid, out nint store);
        [PreserveSig] int GetPropertyStoreForKeys(nint keys, uint count, int flags, ref Guid iid, out nint store);
        [PreserveSig] int GetPropertyDescriptionList(ref PropertyKey key, ref Guid iid, out nint list);
        [PreserveSig] int Update(nint bindContext);
        [PreserveSig] int GetProperty(ref PropertyKey key, nint value);
        [PreserveSig] int GetCLSID(ref PropertyKey key, out Guid value);
        [PreserveSig] int GetFileTime(ref PropertyKey key, out long value);
        [PreserveSig] int GetInt32(ref PropertyKey key, out int value);
        [PreserveSig] int GetString(ref PropertyKey key, out nint value);
    }

    /// <summary>The items in a shell folder, one after another.</summary>
    [ComImport, Guid("70629033-E363-4A28-A567-0DB78006E6D7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumShellItems
    {
        [PreserveSig] int Next(uint count, [MarshalAs(UnmanagedType.Interface)] out IShellItem2? item, out uint fetched);
    }

    /// <summary>A shell item, as far as asking for its picture goes.</summary>
    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SIZE size, int flags, out nint bitmap);
    }

    /// <summary>A shortcut file, opened by asking for <see cref="IPersistFile"/> and loading it.</summary>
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLinkCom
    {
    }

    // Only the leading part of the vtable is declared; nothing past GetPath is used.
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        // Without LPArray a char[] in a COM call is passed as a SAFEARRAY, which this is not.
        [PreserveSig] int GetPath([Out, MarshalAs(UnmanagedType.LPArray)] char[] path, int size, nint findData, uint flags);

        // Only here to keep the last one in its place.
        [PreserveSig] int GetIDList(out nint list);
        [PreserveSig] int SetIDList(nint list);
        [PreserveSig] int GetDescription(nint text, int size);
        [PreserveSig] int SetDescription(nint text);
        [PreserveSig] int GetWorkingDirectory(nint text, int size);
        [PreserveSig] int SetWorkingDirectory(nint text);

        [PreserveSig] int GetArguments([Out, MarshalAs(UnmanagedType.LPArray)] char[] arguments, int size);
    }

    [ComImport, Guid("0000010B-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        [PreserveSig] int GetClassID(out Guid id);
        [PreserveSig] int IsDirty();
        [PreserveSig] int Load([MarshalAs(UnmanagedType.LPWStr)] string file, uint mode);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropertyValue value);
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropertyValue value);

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern uint MsiGetShortcutTargetW(string shortcut, [Out] char[] product, [Out] char[] feature, [Out] char[] component);

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern int MsiGetComponentPathW(string product, string component, [Out] char[] path, ref uint length);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string name, nint bindContext, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItem2? item);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int AssocQueryStringW(uint flags, int what, string association, string? extra, [Out] char[] result, ref uint length);

    [DllImport("gdi32.dll")]
    private static extern int GetObjectW(nint handle, int size, void* info);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(nint dc, nint bitmap, uint start, uint lines, nint bits, BITMAPINFO* info, uint usage);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint dc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(nint dc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint handle);
}
