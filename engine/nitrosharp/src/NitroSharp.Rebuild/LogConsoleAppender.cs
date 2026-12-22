using System;
#if TYN_ANDROID
using System.Runtime.InteropServices;
using System.Text;
#endif
using ZeroLog;
using ZeroLog.Appenders;
using ZeroLog.Formatting;

namespace NitroSharp;

internal sealed class LogConsoleAppender : StreamAppender
{
    private LogLevel _lastLoggedLevel = LogLevel.None;

    public LogConsoleAppender()
    {
        Stream = Console.OpenStandardOutput();
        Encoding = Console.OutputEncoding;
    }

    public override void WriteMessage(LoggedMessage message)
    {
#if TYN_ANDROID
        WriteAndroidLog(message);
#endif
        UpdateConsoleColor(message);
        base.WriteMessage(message);
    }

#if TYN_ANDROID
    [DllImport("liblog.so", EntryPoint = "__android_log_write")]
    private static extern int AndroidLogWrite(
        int level,
        string tag,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string text);

    private static void WriteAndroidLog(LoggedMessage message)
    {
        int? priority = message.Level switch
        {
            LogLevel.Info => 4,
            LogLevel.Warn => 5,
            LogLevel.Error => 6,
            LogLevel.Fatal => 7,
            _ => null
        };
        if (priority is not { } level)
        {
            return;
        }
        string tag = message.Level switch
        {
            LogLevel.Info => "INF",
            LogLevel.Warn => "WRN",
            LogLevel.Error => "ERR",
            LogLevel.Fatal => "CRI",
            _ => "LOG"
        };
        var builder = new StringBuilder();
        builder.Append('[').Append(tag).Append("] ").Append(message.Message);
        if (message.Exception is { } exception)
        {
            builder.Append('\n').Append(exception);
        }
        _ = AndroidLogWrite(level, "TYN-N2", builder.ToString());
    }
#endif

    private void UpdateConsoleColor(LoggedMessage message)
    {
        if (message.Level == _lastLoggedLevel) { return; }

        if (_lastLoggedLevel != LogLevel.None)
        {
            Flush();
        }

        _lastLoggedLevel = message.Level;
        Console.ForegroundColor = message.Level switch
        {
            LogLevel.Debug or LogLevel.Trace => ConsoleColor.Gray,
            LogLevel.Info => ConsoleColor.Green,
            LogLevel.Warn => ConsoleColor.Yellow,
            LogLevel.Error => ConsoleColor.Red,
            LogLevel.Fatal => ConsoleColor.Magenta,
            _ => ConsoleColor.White
        };
    }
}
