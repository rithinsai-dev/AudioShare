using System;
using System.Diagnostics;
using System.IO;

namespace AudioShare
{
    /// <summary>
    /// Timestamped file logger for diagnosing audio issues.
    /// Both methods carry [Conditional("DEBUG")] — the compiler removes every
    /// call site in a Release build, so there is zero file-write overhead on
    /// the production audio path.
    /// </summary>
    public static class DiagLog
    {
        public static readonly string FilePath =
            Path.Combine(Path.GetTempPath(), "audioshare-diag.log");

        [Conditional("DEBUG")]
        public static void Write(string message)
        {
            try
            {
                File.AppendAllText(FilePath,
                    $"{DateTime.Now:HH:mm:ss.fff}  {message}{Environment.NewLine}");
            }
            catch
            {
                // never let logging break audio
            }
        }

        [Conditional("DEBUG")]
        public static void Clear()
        {
            try { File.Delete(FilePath); } catch { }
        }
    }
}
