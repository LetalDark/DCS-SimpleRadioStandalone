using System;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings.Setting;
using NLog;
using NLog.Config;
using NLog.Targets;
using NLog.Targets.Wrappers;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server.ConnectionLogging;

/// <summary>
///     Connects <see cref="ConnectionLogTracker" /> to the settings (CONNECTION_LOG_ENABLED and
///     CONNECTION_LOG_RETENTION) and to the NLog target that writes the daily connection log CSV, the same way the
///     transmission log does.
/// </summary>
internal sealed class ConnectionLogger
{
    internal const string LoggerName =
        "Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server.ConnectionLogging.ConnectionLog";

    private static readonly Logger Log = LogManager.GetLogger(LoggerName);
    private static readonly object ConfigLock = new();

    private readonly object _refreshLock = new();
    private readonly ServerSettingsStore _settings;
    private volatile bool _enabled;
    private FileTarget _fileTarget;

    public ConnectionLogger(ServerSettingsStore settings)
    {
        _settings = settings;
        Tracker = new ConnectionLogTracker(line => Log.Info(line), () => _enabled);
        RefreshSettings();
    }

    public ConnectionLogTracker Tracker { get; }

    /// <summary>Reads the settings again: turns the log on or off and applies a new retention.</summary>
    public void RefreshSettings()
    {
        try
        {
            lock (_refreshLock)
            {
                var enabled = _settings.GetGeneralSetting(ServerSettingsKeys.CONNECTION_LOG_ENABLED).BoolValue;

                if (enabled)
                {
                    var retention = _settings.GetGeneralSetting(ServerSettingsKeys.CONNECTION_LOG_RETENTION).IntValue;
                    EnsureTarget(retention);

                    if (_fileTarget != null && _fileTarget.MaxArchiveFiles != retention)
                    {
                        _fileTarget.MaxArchiveFiles = retention;
                        LogManager.ReconfigExistingLoggers();
                    }
                }

                if (enabled == _enabled) return;

                if (enabled)
                {
                    _enabled = true;
                    Tracker.Event("CONNECTION LOGGING ENABLED");
                }
                else
                {
                    Tracker.Event("CONNECTION LOGGING DISABLED");
                    _enabled = false;
                }
            }
        }
        catch (Exception ex)
        {
            // The log must never stop the server
            LogManager.GetCurrentClassLogger().Error(ex, "Unable to configure the connection log");
        }
    }

    private void EnsureTarget(int retention)
    {
        if (_fileTarget != null) return;

        lock (ConfigLock)
        {
            var config = LogManager.Configuration ?? new LoggingConfiguration();

            if (config.FindTargetByName(LoggingHelper.ConnectionTargetName) == null)
            {
                config = LoggingHelper.GenerateConnectionLoggingConfig(config, retention, LoggerName);
                LogManager.Configuration = config;
            }

            var wrapper = (WrapperTargetBase)LogManager.Configuration.FindTargetByName(
                LoggingHelper.ConnectionTargetName);
            _fileTarget = (FileTarget)wrapper.WrappedTarget;
        }
    }
}
