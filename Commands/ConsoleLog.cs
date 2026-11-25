using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;

namespace PayrollEngine.PayrollConsole.Commands;

/// <summary>
/// Default location of the console log file.
/// The default is a fixed folder of the current user:
/// <c>&lt;LocalApplicationData&gt;/PayrollEngine/Console/logs/log-.log</c>.
/// A file sink with a configured <c>path</c> keeps that path, with the same meaning as before (a relative path
/// is relative to the working directory).
/// </summary>
public static class ConsoleLog
{
    private const string WriteToKey = "Serilog:WriteTo:";
    private static readonly Regex SinkName = new("^(?<sink>Serilog:WriteTo:.+):Name$", RegexOptions.IgnoreCase);

    /// <summary>
    /// The log file of the running console (today's file of the rolling file sink), null without file log
    /// </summary>
    public static string CurrentFile { get; internal set; }

    /// <summary>
    /// Default log folder of the current user
    /// </summary>
    public static string DefaultDirectory() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify), "PayrollEngine", "Console", "logs");

    /// <summary>
    /// Default path pattern of the rolling log file
    /// </summary>
    public static string DefaultPath() =>
        Path.Combine(DefaultDirectory(), "log-.log");

    /// <summary>
    /// Complete the configuration of the file log sinks: a sink without <c>path</c> gets the default path.
    /// When the default folder cannot be created a warning is written and the console runs without file log.
    /// </summary>
    /// <param name="configuration">The program configuration</param>
    /// <param name="warnings">Receives the warning, default stderr</param>
    /// <param name="defaultPath">Default path pattern (tests), default <see cref="DefaultPath"/></param>
    /// <returns>The configuration to set up the logger with</returns>
    public static IConfiguration WithDefaultPath(IConfiguration configuration, TextWriter warnings = null,
        string defaultPath = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        warnings ??= Console.Error;
        defaultPath ??= DefaultPath();

        var values = configuration.AsEnumerable()
            .Where(x => x.Value != null)
            .ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase);

        var sinks = values
            .Where(x => string.Equals(x.Value, "File", StringComparison.OrdinalIgnoreCase))
            .Select(x => SinkName.Match(x.Key))
            .Where(x => x.Success)
            .Select(x => x.Groups["sink"].Value)
            .ToList();

        string current = null;
        var failed = new List<string>();
        foreach (var sink in sinks)
        {
            var pathKey = $"{sink}:Args:path";
            values.TryGetValue(pathKey, out var path);
            if (string.IsNullOrWhiteSpace(path))
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(defaultPath)!);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                                      NotSupportedException or ArgumentException)
                {
                    warnings.WriteLine(
                        $"Warning: the log folder '{Path.GetDirectoryName(defaultPath)}' cannot be created ({exception.Message}). " +
                        "The console runs without log file.");
                    failed.Add(sink);
                    continue;
                }
                path = defaultPath;
                values[pathKey] = path;
            }
            values.TryGetValue($"{sink}:Args:rollingInterval", out var interval);
            current ??= LogFile(path, interval, DateTime.Now);
        }

        foreach (var sink in failed)
        {
            RemoveWriteTo(values, sink);
        }

        CurrentFile = current;
        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    /// <summary>
    /// The file a rolling file sink writes at a time: the date of the rolling interval is inserted before
    /// the file extension (<c>logs/log-.log</c> becomes <c>logs/log-20261124.log</c> for a daily interval)
    /// </summary>
    /// <param name="path">Configured path pattern</param>
    /// <param name="rollingInterval">Serilog rolling interval name, default <c>Day</c></param>
    /// <param name="time">Time of the log entry</param>
    public static string LogFile(string path, string rollingInterval, DateTime time)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var format = (rollingInterval ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "infinite" => string.Empty,
            "year" => "yyyy",
            "month" => "yyyyMM",
            "hour" => "yyyyMMddHH",
            "minute" => "yyyyMMddHHmm",
            _ => "yyyyMMdd"
        };
        // environment variables (%NAME%) are resolved as the logger does; unknown names remain as written
        var full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path));
        var directory = Path.GetDirectoryName(full)!;
        var stamp = format.Length == 0 ? string.Empty : time.ToString(format, CultureInfo.InvariantCulture);
        var name = Path.GetFileNameWithoutExtension(full) + stamp + Path.GetExtension(full);
        return Path.Combine(directory, name);
    }

    /// <summary>
    /// Remove the top level entry of <c>Serilog:WriteTo</c> that holds a sink, and renumber the following entries
    /// </summary>
    private static void RemoveWriteTo(Dictionary<string, string> values, string sink)
    {
        var rest = sink[WriteToKey.Length..];
        var segment = rest.Split(':')[0];
        var prefix = WriteToKey + segment + ":";
        foreach (var key in values.Keys.Where(x => x.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            values.Remove(key);
        }
        if (!int.TryParse(segment, out var removed))
        {
            return;
        }
        var renumbered = new List<(string Old, string New, string Value)>();
        foreach (var pair in values)
        {
            if (!pair.Key.StartsWith(WriteToKey, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            var tail = pair.Key[WriteToKey.Length..];
            var parts = tail.Split(':', 2);
            if (parts.Length == 2 && int.TryParse(parts[0], out var index) && index > removed)
            {
                renumbered.Add((pair.Key, $"{WriteToKey}{index - 1}:{parts[1]}", pair.Value));
            }
        }
        foreach (var item in renumbered)
        {
            values.Remove(item.Old);
        }
        foreach (var item in renumbered)
        {
            values[item.New] = item.Value;
        }
    }
}
