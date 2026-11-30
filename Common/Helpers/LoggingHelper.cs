using NLog;
using NLog.Config;
using NLog.Targets;
using NLog.Targets.Wrappers;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;

public static class LoggingHelper
{
    public static LoggingConfiguration GenerateTransmissionLoggingConfig(LoggingConfiguration config, int archiveFiles)
    {
        var transmissionFileTarget = new FileTarget
        {
            FileName = @"${date:format=yyyy-MM-dd}-transmissionlog.csv",
            ArchiveOldFileOnStartup = true,
            ArchiveFileName = @"${basedir}/TransmissionLogArchive/transmissionlog.old.csv",
            MaxArchiveFiles = archiveFiles,
            ArchiveEvery = FileArchivePeriod.Day,
            Layout = @"${longdate}, ${message}"
        };


        var transmissionWrapper =
            new AsyncTargetWrapper(transmissionFileTarget, 5000, AsyncTargetWrapperOverflowAction.Discard);

        config.AddTarget("asyncTransmissionFileTarget", transmissionWrapper);


        var transmissionRule = new LoggingRule(
            "Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server.TransmissionLogging.TransmissionLoggingQueue",
            LogLevel.Info,
            transmissionWrapper
        );
        transmissionRule.Final = true;

        config.LoggingRules.Add(transmissionRule);

        return config;
    }

    public const string ConnectionTargetName = "asyncConnectionFileTarget";

    /// <summary>
    ///     Target and rule for the daily connection log (yyyy-MM-dd-connectionlog.csv), laid out like the
    ///     transmission log. The rule goes first and is final, so those lines (names, IPs) do not also end up in
    ///     serverlog.txt.
    /// </summary>
    public static LoggingConfiguration GenerateConnectionLoggingConfig(LoggingConfiguration config, int archiveFiles,
        string loggerName)
    {
        var connectionFileTarget = new FileTarget
        {
            FileName = @"${date:format=yyyy-MM-dd}-connectionlog.csv",
            ArchiveOldFileOnStartup = true,
            ArchiveFileName = @"${basedir}/ConnectionLogArchive/connectionlog.old.csv",
            MaxArchiveFiles = archiveFiles,
            ArchiveEvery = FileArchivePeriod.Day,
            Layout = @"${longdate}, ${message}"
        };

        var connectionWrapper =
            new AsyncTargetWrapper(connectionFileTarget, 5000, AsyncTargetWrapperOverflowAction.Discard);

        config.AddTarget(ConnectionTargetName, connectionWrapper);

        var connectionRule = new LoggingRule(loggerName, LogLevel.Info, connectionWrapper);
        connectionRule.Final = true;

        config.LoggingRules.Insert(0, connectionRule);

        return config;
    }
}