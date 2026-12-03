// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;

namespace DeviceCompanion
{
    // Linux x64 input_event: timeval (16), type (2), code (2), signed value (4).
    // This decoder is fed bytes, not native structures; fragmented reads are lossless.
    internal sealed class EvdevDecoder
    {
        internal const int RecordBytes = 24, MaximumFrameRecords = 4096, MaximumButtons = 256;
        private readonly byte[] partial = new byte[RecordBytes];
        private readonly MouseObservation[] buttons = new MouseObservation[MaximumButtons];
        private readonly Action<MouseObservation> emit;
        private readonly Action synchronize;
        private readonly bool verticalHighResolution, horizontalHighResolution;
        private int partialBytes, buttonCount, frameRecords;
        private long x, y, vertical, horizontal, generation;
        private bool dropping, relevant, verticalSeen, horizontalSeen;

        internal EvdevDecoder(bool verticalHighResolution, bool horizontalHighResolution,
            Action<MouseObservation> emit, Action synchronize)
        {
            this.verticalHighResolution = verticalHighResolution;
            this.horizontalHighResolution = horizontalHighResolution;
            this.emit = emit; this.synchronize = synchronize;
        }
        internal void Feed(ReadOnlySpan<byte> bytes)
        {
            long current = generation;
            while (!bytes.IsEmpty && current == generation)
            {
                if (partialBytes == 0 && bytes.Length >= RecordBytes)
                {
                    Accept(BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(16)),
                        BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(18)),
                        BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(20)));
                    bytes = bytes.Slice(RecordBytes);
                    continue;
                }
                int count = Math.Min(RecordBytes - partialBytes, bytes.Length);
                bytes.Slice(0, count).CopyTo(partial.AsSpan(partialBytes));
                partialBytes += count; bytes = bytes.Slice(count);
                if (partialBytes != RecordBytes) continue;
                partialBytes = 0;
                Accept(BinaryPrimitives.ReadUInt16LittleEndian(partial.AsSpan(16)),
                    BinaryPrimitives.ReadUInt16LittleEndian(partial.AsSpan(18)),
                    BinaryPrimitives.ReadInt32LittleEndian(partial.AsSpan(20)));
            }
        }
        internal void Reset(bool discardThroughBoundary = true)
        {
            generation++;
            if (!discardThroughBoundary) partialBytes = 0;
            ClearFrame(); dropping = discardThroughBoundary;
        }
        private void ClearFrame()
        {
            buttonCount = frameRecords = 0; x = y = vertical = horizontal = 0;
            relevant = verticalSeen = horizontalSeen = false;
        }
        private void LoseSynchronization()
        {
            ClearFrame(); dropping = true;
        }
        private void Accept(ushort type, ushort code, int value)
        {
            if (type == 0 && code == 3) { LoseSynchronization(); return; } // SYN_DROPPED
            if (dropping)
            {
                if (type == 0 && code == 0)
                {
                    dropping = false; ClearFrame();
                    long current = generation;
                    emit(new(MouseObservationKind.Discontinuity));
                    if (current == generation) synchronize();
                }
                return;
            }
            if (type == 0 && code == 0) { Flush(); return; }
            if (++frameRecords > MaximumFrameRecords) { LoseSynchronization(); return; }
            if (type == 1 && code >= 0x110 && code <= 0x114 && (value == 0 || value == 1))
            {
                if (buttonCount == buttons.Length) { LoseSynchronization(); return; }
                buttons[buttonCount++] = new(MouseObservationKind.Button, code - 0x110, value);
                relevant = true;
            }
            else if (type == 2)
            {
                switch (code)
                {
                    case 0: x += value; relevant = true; break;
                    case 1: y += value; relevant = true; break;
                    case 8 when !verticalHighResolution: vertical += (long)value * 120; verticalSeen = relevant = true; break;
                    case 11 when verticalHighResolution: vertical += value; verticalSeen = relevant = true; break;
                    case 6 when !horizontalHighResolution: horizontal += (long)value * 120; horizontalSeen = relevant = true; break;
                    case 12 when horizontalHighResolution: horizontal += value; horizontalSeen = relevant = true; break;
                }
            }
        }
        private void Flush()
        {
            if (!relevant) { ClearFrame(); return; }
            long current = generation;
            emit(new(MouseObservationKind.Report));
            for (int i = 0; i < buttonCount && current == generation; i++) emit(buttons[i]);
            if (current == generation && (x != 0 || y != 0)) emit(new(MouseObservationKind.RelativeMotion, X: x, Y: y));
            if (current == generation && verticalSeen) emit(new(MouseObservationKind.VerticalWheel, X: vertical));
            if (current == generation && horizontalSeen) emit(new(MouseObservationKind.HorizontalWheel, X: horizontal));
            if (current == generation) ClearFrame();
        }
    }
}
