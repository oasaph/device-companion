// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;

namespace DeviceCompanion
{
    internal readonly record struct HidReportSchema(ushort UsagePage, ushort Usage, byte ReportId,
        int InputPayloadBytes, int OutputPayloadBytes, int FeaturePayloadBytes);
    internal static class HidReportDescriptor
    {
        private struct Globals { internal uint Page, Size, Count; }
        internal static HidReportSchema Parse(ReadOnlySpan<byte> bytes)
        {
            if (bytes.IsEmpty || bytes.Length > 4096) throw Invalid();
            Span<Globals> stack = stackalloc Globals[32];
            Globals global = default;
            int sp = 0, depth = 0, applications = 0, usageCount = 0;
            uint usage = 0, applicationPage = 0, applicationUsage = 0;
            long input = 0, output = 0, feature = 0;
            for (int offset = 0; offset < bytes.Length;)
            {
                byte prefix = bytes[offset++];
                if (prefix == 0xfe)
                {
                    if (bytes.Length - offset < 2) throw Invalid();
                    int length = bytes[offset]; offset += 2;
                    if (length > bytes.Length - offset) throw Invalid();
                    offset += length; continue;
                }
                int size = prefix & 3; if (size == 3) size = 4;
                if (size > bytes.Length - offset) throw Invalid();
                uint value = 0;
                for (int i = 0; i < size; i++) value |= (uint)bytes[offset++] << (8 * i);
                int type = (prefix >> 2) & 3, tag = prefix >> 4;
                if (type == 1)
                {
                    switch (tag)
                    {
                        case 0: if (value > ushort.MaxValue) throw Invalid(); global.Page = value; break;
                        case 7: global.Size = value; break;
                        case 8: throw Invalid(); // This control schema has no numbered reports, even inside push/pop.
                        case 9: global.Count = value; break;
                        case 10: if (size != 0 || sp == stack.Length) throw Invalid(); stack[sp++] = global; break;
                        case 11: if (size != 0 || sp == 0) throw Invalid(); global = stack[--sp]; break;
                    }
                }
                else if (type == 2)
                {
                    if (tag == 0) { usage = size == 4 ? value : (global.Page << 16) | value; usageCount++; }
                    if (tag == 10) throw Invalid(); // Delimiter alternatives are ambiguous for the strict schema.
                }
                else if (type == 0)
                {
                    if (tag == 10)
                    {
                        if (depth == 0)
                        {
                            if (value != 1 || usageCount != 1 || ++applications != 1) throw Invalid();
                            applicationPage = usage >> 16; applicationUsage = usage & 0xffff;
                        }
                        else if (value == 1) throw Invalid();
                        if (++depth > 32) throw Invalid();
                    }
                    else if (tag == 12)
                    {
                        if (size != 0 || depth == 0) throw Invalid();
                        depth--;
                    }
                    else if (tag == 8 || tag == 9 || tag == 11)
                    {
                        if (depth == 0 || global.Size == 0 || global.Count == 0 || global.Size > 512 || global.Count > 512) throw Invalid();
                        long bits = checked((long)global.Size * global.Count);
                        if (tag == 8) input = checked(input + bits);
                        else if (tag == 9) output = checked(output + bits);
                        else feature = checked(feature + bits);
                        if (input > 512 || output > 512 || feature > 0) throw Invalid();
                    }
                    else throw Invalid();
                    usage = 0; usageCount = 0;
                }
                else throw Invalid();
            }
            if (depth != 0 || sp != 0 || applications != 1 || applicationPage != 0xff01 || applicationUsage != 0x10 || input != 512 || output != 512 || feature != 0)
                throw Invalid();
            return new HidReportSchema(0xff01, 0x10, 0, 64, 64, 0);
        }

        // HID++ receivers declare numbered reports (IDs 0x10/0x11) and a
        // vendor or consumer application. Collection usage and the largest
        // frame per direction are all the transport needs; unsupported report
        // kinds are ignored rather than treated as an error.
        internal static HidReportSchema ParseNumbered(ReadOnlySpan<byte> bytes)
        {
            if (bytes.IsEmpty || bytes.Length > 4096) throw Invalid();
            Span<Globals> stack = stackalloc Globals[32];
            Globals global = default;
            int sp = 0, depth = 0, applications = 0;
            uint usage = 0, usageCount = 0, applicationPage = 0, applicationUsage = 0;
            byte reportId = 0;
            var input = new System.Collections.Generic.Dictionary<byte, long>();
            var output = new System.Collections.Generic.Dictionary<byte, long>();
            for (int offset = 0; offset < bytes.Length;)
            {
                byte prefix = bytes[offset++];
                if (prefix == 0xfe)
                {
                    if (bytes.Length - offset < 2) throw Invalid();
                    int length = bytes[offset]; offset += 2;
                    if (length > bytes.Length - offset) throw Invalid();
                    offset += length; continue;
                }
                int size = prefix & 3; if (size == 3) size = 4;
                if (size > bytes.Length - offset) throw Invalid();
                uint value = 0;
                for (int i = 0; i < size; i++) value |= (uint)bytes[offset++] << (8 * i);
                int type = (prefix >> 2) & 3, tag = prefix >> 4;
                if (type == 1)
                {
                    switch (tag)
                    {
                        case 0: if (value > ushort.MaxValue) throw Invalid(); global.Page = value; break;
                        case 7: global.Size = value; break;
                        case 8:
                            if (value == 0 || value > 0xff) throw Invalid();
                            reportId = (byte)value; break;
                        case 9: global.Count = value; break;
                        case 10: if (size != 0 || sp == stack.Length) throw Invalid(); stack[sp++] = global; break;
                        case 11: if (size != 0 || sp == 0) throw Invalid(); global = stack[--sp]; break;
                    }
                }
                else if (type == 2)
                {
                    if (tag == 0) { usage = size == 4 ? value : (global.Page << 16) | value; usageCount++; }
                }
                else if (type == 0)
                {
                    if (tag == 10)
                    {
                        if (depth == 0)
                        {
                            if (value != 1 || usageCount != 1 || ++applications != 1) throw Invalid();
                            applicationPage = usage >> 16; applicationUsage = usage & 0xffff;
                        }
                        if (++depth > 32) throw Invalid();
                    }
                    else if (tag == 12)
                    {
                        if (size != 0 || depth == 0) throw Invalid();
                        depth--;
                    }
                    else if (tag == 8 || tag == 9 || tag == 11)
                    {
                        if (depth == 0 || global.Size == 0 || global.Count == 0 || global.Size > 512 || global.Count > 512) throw Invalid();
                        long bits = checked((long)global.Size * global.Count);
                        var target = tag == 8 ? input : tag == 9 ? output : null;
                        if (target != null && reportId != 0)
                            target[reportId] = (target.TryGetValue(reportId, out long current) ? current : 0) + bits;
                        if (bits > 8192) throw Invalid();
                    }
                    usage = 0; usageCount = 0;
                }
            }
            if (depth != 0 || sp != 0 || applications != 1 || reportId == 0 ||
                (applicationPage != 0x000c || applicationUsage != 0x0001) &&
                (applicationPage != 0xff43 || applicationUsage != 0x0202)) throw Invalid();
            int inputBytes = Bytes(input), outputBytes = Bytes(output);
            if (inputBytes < 6 || outputBytes < 3) throw Invalid();
            return new HidReportSchema((ushort)applicationPage, (ushort)applicationUsage, HeadsetDefinition.QueryReportId,
                inputBytes, outputBytes, 0);
        }
        private static int Bytes(System.Collections.Generic.Dictionary<byte, long> frames)
        {
            int largest = 0;
            foreach (long bits in frames.Values)
                largest = Math.Max(largest, (int)((bits + 7) / 8));
            return largest;
        }
        private static InvalidDataException Invalid() => new InvalidDataException(L.Get("Device.UnsupportedCollection"));
    }
}
