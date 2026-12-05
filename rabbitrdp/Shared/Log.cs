namespace Rdp.Shared;

/// <summary>Session log: file next to the exe (logs\{prefix}-*.log).</summary>
internal static class Log
{
    private static readonly object Sync = new();
    private static string? _path;

    public static string FilePath => _path ?? "(not initialized)";

    private static readonly string[] LevelNames = ["TRACE", "DEBUG", "INFO", "WARN", "ERROR", "FATAL"];

    public static void Init(string filePrefix = "superrdp")
    {
        try
        {
            var dir = Path.Combine(AppContext.BaseDirectory, "logs");
            Directory.CreateDirectory(dir);
            _path = Path.Combine(dir, $"{filePrefix}-{DateTime.Now:yyyyMMdd-HHmmss}.log");
            File.WriteAllText(_path, "");
        }
        catch
        {
            _path = null;
        }
    }

    public static void Write(int level, string message)
    {
        var name = (level >= 0 && level < LevelNames.Length) ? LevelNames[level] : "INFO";
        WriteRaw(name, message);
    }

    public static void WriteRaw(string level, string message)
    {
        if (_path is null)
            return;

        var line = $"[{DateTime.Now:HH:mm:ss.fff}] [{level}] {message}{Environment.NewLine}";
        try
        {
            lock (Sync)
                File.AppendAllText(_path, line);
        }
        catch
        {
            // never let logging break the session
        }
    }

    public static int ParseLevel(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "trace" => 0,
        "debug" => 1,
        "warn" or "warning" => 3,
        "error" => 4,
        "fatal" => 5,
        _ => 2,
    };
}
