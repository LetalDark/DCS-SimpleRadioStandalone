using System;
using System.Threading;
using System.Threading.Tasks;
using NLog;
using LogManager = NLog.LogManager;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server;

/// <summary>
///     What nobody catches is written to the server log, which would otherwise say nothing about why the process
///     ended. Also the thread the console server starts on.
/// </summary>
public static class ProcessFailures
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
    private static readonly LogThrottle Unobserved = new(60_000);
    private static int _listening;

    public static void WriteToTheLog()
    {
        if (Interlocked.Exchange(ref _listening, 1) != 0) return;

        AppDomain.CurrentDomain.UnhandledException += (_, e) => Unhandled(e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) => UnobservedTask(e.Exception);
    }

    internal static void Unhandled(object failure)
    {
        var exception = failure as Exception;
        Logger.Fatal(exception, "Unhandled exception, the server is closing: " + (exception?.Message ?? failure));
        // the log is written asynchronously and the process is about to end
        LogManager.Flush(TimeSpan.FromSeconds(5));
    }

    internal static void UnobservedTask(Exception failure)
    {
        Unobserved.Write(text => Logger.Error(failure, text),
            "Unobserved exception in a background task: " + failure.Message);
    }

    /// <summary>
    ///     In the background, as the server's other threads: a start that hangs must not keep the process alive once
    ///     it has been asked to stop.
    /// </summary>
    public static Thread StartInBackground(Action start)
    {
        var thread = new Thread(() => start()) { IsBackground = true };
        thread.Start();
        return thread;
    }
}
