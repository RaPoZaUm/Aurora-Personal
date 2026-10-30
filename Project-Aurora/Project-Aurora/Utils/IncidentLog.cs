using System;
using System.IO;

namespace AuroraRgb.Utils;

/// <summary>
/// Personal build: writes incidents (crashes, lighting-loop freezes) straight to
/// %AppData%\Aurora\Logs\Incidents.log. The normal log groups repeated messages before writing them,
/// so a crash logged seconds before Aurora is closed or restarted can be lost; this file is written at once.
/// </summary>
public static class IncidentLog
{
    private static readonly object WriteLock = new();

    public static string FilePath => Path.Combine(Global.LogsDirectory, "Incidents.log");

    public static void Write(string message, Exception? exception = null)
    {
        try
        {
            var text = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [pid {Environment.ProcessId}] {message}" +
                       (exception == null ? "" : Environment.NewLine + exception) + Environment.NewLine;
            lock (WriteLock)
            {
                Directory.CreateDirectory(Global.LogsDirectory);
                File.AppendAllText(FilePath, text);
            }
        }
        catch (Exception)
        {
            // never let incident logging cause a crash of its own
        }
    }
}
