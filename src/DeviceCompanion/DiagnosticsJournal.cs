// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;

namespace DeviceCompanion
{
    // Bounded append-only session journal. A marker file is present while a session
    // runs and removed on a clean exit, so the next start can classify an abnormal
    // end. The file holds exactly the exported event fields: no display text, no
    // messages, no paths.
    internal sealed class DiagnosticsJournal : IDisposable
    {
        private const int PreviousEntries = 100;
        private const int PreviousBytes = 64 * 1024;
        private static readonly DataContractJsonSerializer EventSerializer = new DataContractJsonSerializer(typeof(DiagnosticEvent));
        private readonly object gate = new object();
        private readonly string directory, marker, sessionPath;
        private FileStream stream;
        private StreamWriter writer;
        private int failures;
        private bool disposed;

        internal int Failures => Volatile.Read(ref failures);
        internal PreviousSessionReport PreviousSession { get; private set; }

        private DiagnosticsJournal(string directory)
        {
            this.directory = directory;
            marker = Path.Combine(directory, ".session-open");
            sessionPath = Path.Combine(directory, "session.jsonl");
        }

        internal static DiagnosticsJournal Open(string dataDirectory)
        {
            var journal = new DiagnosticsJournal(Path.Combine(dataDirectory ?? string.Empty, "diagnostics"));
            try
            {
                Directory.CreateDirectory(journal.directory);
                // The marker's presence before this session proves the previous one died.
                bool clean = !File.Exists(journal.marker);
                string previous = Path.Combine(journal.directory, "previous.jsonl");
                if (File.Exists(previous)) File.Delete(previous);
                if (File.Exists(journal.sessionPath)) File.Move(journal.sessionPath, previous);
                if (File.Exists(previous)) journal.PreviousSession = ReadPrevious(previous, clean);
                using (new FileStream(journal.marker, FileMode.Create, FileAccess.Write, FileShare.None)) { }
                journal.stream = new FileStream(journal.sessionPath, FileMode.Create, FileAccess.Write, FileShare.Read);
                journal.writer = new StreamWriter(journal.stream, new UTF8Encoding(false));
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                error is System.Security.SecurityException || error is ArgumentException || error is NotSupportedException)
            {
                journal.failures++;
                journal.writer = null;
                if (journal.stream != null) { try { journal.stream.Dispose(); } catch (IOException) { } journal.stream = null; }
            }
            return journal;
        }

        internal void Append(DiagnosticEvent item)
        {
            if (item == null) return;
            lock (gate)
            {
                if (disposed || writer == null) return;
                try
                {
                    using (var buffer = new MemoryStream())
                    {
                        EventSerializer.WriteObject(buffer, item);
                        writer.WriteLine(Encoding.UTF8.GetString(buffer.ToArray()));
                    }
                    writer.Flush();
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                    error is ObjectDisposedException || error is SerializationException)
                {
                    Interlocked.Increment(ref failures);
                    writer = null;
                }
            }
        }

        internal void MarkCleanExit()
        {
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
                try
                {
                    writer?.Flush();
                    writer?.Dispose();
                }
                catch (Exception error) when (error is IOException || error is ObjectDisposedException) { Interlocked.Increment(ref failures); }
                writer = null;
                stream = null;
                try { if (File.Exists(marker)) File.Delete(marker); }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { Interlocked.Increment(ref failures); }
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
                try { writer?.Dispose(); }
                catch (IOException) { }
                writer = null;
                stream = null;
            }
        }

        // The tail of the previous file, at most its last entries within the byte
        // cap; a partially written leading line fails the parse and is skipped.
        private static PreviousSessionReport ReadPrevious(string path, bool clean)
        {
            var report = new PreviousSessionReport { CleanExit = clean, Timeline = new List<DiagnosticEvent>() };
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                long start = Math.Max(0, stream.Length - PreviousBytes);
                stream.Seek(start, SeekOrigin.Begin);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                var window = new Queue<DiagnosticEvent>();
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (!TryParse(line, out DiagnosticEvent item)) continue;
                    window.Enqueue(item);
                    while (window.Count > PreviousEntries) window.Dequeue();
                }
                report.Timeline.AddRange(window);
                if (report.Timeline.Count != 0)
                {
                    report.StartedUtc = report.Timeline[0].Utc;
                    report.EndedUtc = report.Timeline[report.Timeline.Count - 1].Utc;
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is SerializationException) { }
            return report;
        }

        private static bool TryParse(string line, out DiagnosticEvent item)
        {
            item = null;
            if (string.IsNullOrWhiteSpace(line)) return false;
            try
            {
                using var stream = new MemoryStream(Encoding.UTF8.GetBytes(line));
                item = EventSerializer.ReadObject(stream) as DiagnosticEvent;
                return item != null && item.Utc != DateTime.MinValue;
            }
            catch (Exception error) when (error is SerializationException || error is System.Xml.XmlException ||
                error is FormatException || error is ArgumentException || error is InvalidOperationException)
            {
                item = null;
                return false;
            }
        }
    }
}
