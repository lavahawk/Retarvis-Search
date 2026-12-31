using System;
using System.Linq;
using System.Runtime.InteropServices;
using Accessibility;

namespace EverythingToolbar.Retarvis
{
    /// <summary>Reads another program's open menu, the way a screen reader does.</summary>
    public static class MenuLines
    {
        private const int Line = 12; // ROLE_SYSTEM_MENUITEM
        private const int Off = 1; // STATE_SYSTEM_UNAVAILABLE

        // The menus of the languages Windows is most used in. Others are known by the shortcut, where it is shown.
        private static readonly string[] Words =
        [
            "copy", "kopieren", "copier", "copiar", "copia", "kopi\u00ebren", "kopiuj", "kopiera", "kopier", "kopyala",
            "\u043a\u043e\u043f\u0438\u0440\u043e\u0432\u0430\u0442\u044c", "\u30b3\u30d4\u30fc", "\u590d\u5236", "\u8907\u88fd", "\ubcf5\uc0ac",
        ];

        /// <summary>Whether something can be copied, so is selected; null when the menu shows no lines (yet).</summary>
        public static bool? Copy(IntPtr menu)
        {
            try
            {
                var kind = typeof(IAccessible).GUID;
                if (AccessibleObjectFromWindow(menu, 0xFFFFFFFC, ref kind, out var top) != 0 || top == null)
                    return null;
                var lines = 0;
                var found = Look(top, 0, ref lines);
                return lines == 0 ? null : found;
            }
            // NullReference is how .NET passes on E_POINTER, which Firefox answers until its menu is ready.
            catch (Exception e) when (e is COMException or NullReferenceException or InvalidCastException or ArgumentException or NotImplementedException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static bool Look(IAccessible from, int depth, ref int lines)
        {
            var parts = new object?[Math.Clamp(from.accChildCount, 0, 200)];
            if (parts.Length == 0 || AccessibleChildren(from, 0, parts.Length, parts, out var count) < 0)
                return false;
            foreach (var part in parts.Take(count))
            {
                if (part == null)
                    continue;
                var inner = part as IAccessible;
                var (of, id) = inner != null ? (inner, (object)0) : (from, part);
                try
                {
                    if (of.get_accRole(id) is Line)
                    {
                        lines++;
                        if ((Convert.ToInt32(of.get_accState(id)) & Off) == 0 && IsCopy(of.get_accName(id) ?? ""))
                            return true;
                    }
                    else if (inner != null && depth < 4 && Look(inner, depth + 1, ref lines))
                        return true;
                }
                catch (Exception e) when (e is COMException or NullReferenceException or NotImplementedException or ArgumentException)
                {
                    // a line that went away
                }
            }

            return false;
        }

        /// <summary>"Copy", "&amp;Copy\tCtrl+C", "Copy Ctrl+C", and not "Copy link".</summary>
        public static bool IsCopy(string name)
        {
            name = name.Replace("&", "").Replace('\t', ' ').Trim();
            if (name.EndsWith("Ctrl+C", StringComparison.OrdinalIgnoreCase))
                return true;
            var at = name.IndexOf('('); // Japanese and Chinese menus: a letter to press in brackets
            return Words.Contains((at > 0 ? name[..at] : name).Trim().ToLowerInvariant());
        }

        [DllImport("oleacc.dll")]
        private static extern int AccessibleObjectFromWindow(
            IntPtr window,
            uint part,
            ref Guid kind,
            [MarshalAs(UnmanagedType.Interface)] out IAccessible? found
        );

        [DllImport("oleacc.dll")]
        private static extern int AccessibleChildren(
            IAccessible from,
            int first,
            int count,
            [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] object?[] children,
            out int got
        );
    }
}
