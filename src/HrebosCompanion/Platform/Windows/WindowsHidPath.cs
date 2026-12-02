using System;
using System.Globalization;

namespace Hrebos
{
    internal static class WindowsHidPath
    {
        // Raw Input names mouse-class interfaces; HidD enumeration names HID interfaces.
        // Only translate the interface class suffix, retaining the complete collection instance.
        internal static string InputCollectionPath(string path)
        {
            const string mouseClass = "#{378de44c-56ef-11d1-bc8c-00a0c91405dd}";
            const string hidClass = "#{4d1e55b2-f16f-11cf-88cb-001111000030}";
            if (path != null && path.EndsWith(mouseClass, StringComparison.OrdinalIgnoreCase) &&
                TryParse(path, out _, out _, out _))
                return string.Concat(path.AsSpan(0, path.Length - mouseClass.Length), hidClass);
            return path;
        }

        internal static bool TryParse(string path, out ushort vendor, out ushort product, out int interfaceNumber)
        {
            vendor = product = 0; interfaceNumber = -1;
            if (String.IsNullOrEmpty(path) || !path.StartsWith(@"\\?\hid#", StringComparison.OrdinalIgnoreCase)) return false;
            int end = path.IndexOf('#', 8);
            if (end <= 8 || end == path.Length - 1) return false;
            ReadOnlySpan<char> hardware = path.AsSpan(8, end - 8);
            bool hasVendor = false, hasProduct = false, hasInterface = false;
            while (!hardware.IsEmpty)
            {
                int separator = hardware.IndexOf('&');
                ReadOnlySpan<char> token = separator < 0 ? hardware : hardware.Slice(0, separator);
                if (token.IsEmpty) return false;
                if (token.StartsWith("vid_", StringComparison.OrdinalIgnoreCase))
                {
                    if (hasVendor || token.Length != 8 || !ushort.TryParse(token.Slice(4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out vendor)) return false;
                    hasVendor = true;
                }
                else if (token.StartsWith("pid_", StringComparison.OrdinalIgnoreCase))
                {
                    if (hasProduct || token.Length != 8 || !ushort.TryParse(token.Slice(4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out product)) return false;
                    hasProduct = true;
                }
                else if (token.StartsWith("mi_", StringComparison.OrdinalIgnoreCase))
                {
                    if (hasInterface || token.Length != 5 || !int.TryParse(token.Slice(3), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out interfaceNumber)) return false;
                    hasInterface = true;
                }
                if (separator < 0) break;
                hardware = hardware.Slice(separator + 1);
                if (hardware.IsEmpty) return false;
            }
            return hasVendor && hasProduct && hasInterface;
        }
    }
}
