using System;
using System.IO;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Settings;

// SC-Radio: Ajustes en modo oscuro por defecto. Version 2 de global.cfg: una sola vez pone DarkMode=true; despues se
// respeta lo que elija cada uno. GlobalSettingsStore es un singleton de constructor privado: se crea una instancia
// aparte por reflexion, con `Path` apuntando a una carpeta temporal (sin tocar `Instance`).
[TestClass]
public class ScRadioDarkModeMigrationTests
{
    private string _dir;
    private string _previousPath;

    [TestInitialize]
    public void Setup()
    {
        _dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "scradio-darkmode-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _previousPath = GlobalSettingsStore.Path;
        GlobalSettingsStore.Path = _dir + "\\";
    }

    [TestCleanup]
    public void Cleanup()
    {
        GlobalSettingsStore.Path = _previousPath;
        try
        {
            Directory.Delete(_dir, true);
        }
        catch (IOException)
        {
        }
    }

    private void WriteConfig(string clientSettings) =>
        File.WriteAllText(System.IO.Path.Combine(_dir, "global.cfg"), "[Client Settings]\r\n" + clientSettings);

    private static GlobalSettingsStore Open() =>
        (GlobalSettingsStore)Activator.CreateInstance(typeof(GlobalSettingsStore), true);

    private string SavedFile() => File.ReadAllText(System.IO.Path.Combine(_dir, "global.cfg"));

    [TestMethod]
    public void Version1_with_light_becomes_dark_and_moves_to_version2()
    {
        WriteConfig("Version=1\r\nDarkMode=false\r\n");

        var store = Open();

        Assert.IsTrue(store.GetClientSettingBool(GlobalSettingsKeys.DarkMode));
        Assert.AreEqual(2, store.GetClientSettingInt(GlobalSettingsKeys.Version));
        StringAssert.Contains(SavedFile(), "DarkMode=True");
        StringAssert.Contains(SavedFile(), "Version=2");
    }

    [TestMethod]
    public void Version1_without_the_key_is_dark()
    {
        WriteConfig("Version=1\r\n");

        var store = Open();

        Assert.IsTrue(store.GetClientSettingBool(GlobalSettingsKeys.DarkMode));
        Assert.AreEqual(2, store.GetClientSettingInt(GlobalSettingsKeys.Version));
    }

    [TestMethod]
    public void Version0_goes_through_both_steps_and_is_dark()
    {
        WriteConfig("DarkMode=false\r\n");

        var store = Open();

        Assert.IsTrue(store.GetClientSettingBool(GlobalSettingsKeys.DarkMode));
        Assert.AreEqual(2, store.GetClientSettingInt(GlobalSettingsKeys.Version));
    }

    [TestMethod]
    public void Version2_with_light_is_respected()
    {
        WriteConfig("Version=2\r\nDarkMode=false\r\n");

        var store = Open();

        Assert.IsFalse(store.GetClientSettingBool(GlobalSettingsKeys.DarkMode));
        Assert.AreEqual(2, store.GetClientSettingInt(GlobalSettingsKeys.Version));
    }

    [TestMethod]
    public void Version2_with_dark_stays_dark()
    {
        WriteConfig("Version=2\r\nDarkMode=true\r\n");

        Assert.IsTrue(Open().GetClientSettingBool(GlobalSettingsKeys.DarkMode));
    }

    [TestMethod]
    public void The_migration_runs_only_once()
    {
        WriteConfig("Version=1\r\nDarkMode=false\r\n");
        var first = Open();
        Assert.IsTrue(first.GetClientSettingBool(GlobalSettingsKeys.DarkMode));

        // el usuario pasa a claro y reabre SC-Radio
        first.SetClientSetting(GlobalSettingsKeys.DarkMode, false);
        var reopened = Open();

        Assert.IsFalse(reopened.GetClientSettingBool(GlobalSettingsKeys.DarkMode));
    }

    [TestMethod]
    public void New_file_starts_dark_at_version2()
    {
        // sin global.cfg
        var store = Open();

        Assert.IsTrue(store.GetClientSettingBool(GlobalSettingsKeys.DarkMode));
        Assert.AreEqual(2, store.GetClientSettingInt(GlobalSettingsKeys.Version));
        Assert.IsTrue(File.Exists(System.IO.Path.Combine(_dir, "global.cfg")));
    }
}
