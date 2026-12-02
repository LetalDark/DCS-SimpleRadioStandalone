using System.IO;
using System.Text.Json;
using System;
using System.Collections.Generic;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings.Setting;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Network;

// Every password in this file is made up for the test
[TestClass]
public class EamPasswordChangeTests
{
    private string _dir;
    private string _previousCfg;

    [TestInitialize]
    public void Setup()
    {
        _previousCfg = ServerSettingsStore.CFG_FILE_NAME;
        _dir = Path.Combine(Path.GetTempPath(), "srs-eam-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        ServerSettingsStore.CFG_FILE_NAME = Path.Combine(_dir, "server.cfg");
    }

    [TestCleanup]
    public void Cleanup()
    {
        ServerSettingsStore.CFG_FILE_NAME = _previousCfg;
        try
        {
            Directory.Delete(_dir, true);
        }
        catch (IOException)
        {
            // temp folder, the OS cleans it
        }
    }

    private static string Blue(ServerSettingsStore s) =>
        s.GetExternalAWACSModeSetting(ServerSettingsKeys.EXTERNAL_AWACS_MODE_BLUE_PASSWORD).StringValue;

    private static string Red(ServerSettingsStore s) =>
        s.GetExternalAWACSModeSetting(ServerSettingsKeys.EXTERNAL_AWACS_MODE_RED_PASSWORD).StringValue;

    private static ServerSettingsStore StoreWith(string blue, string red)
    {
        var store = new ServerSettingsStore();
        Assert.IsTrue(store.SetExternalAWACSModePasswords(blue, red));
        return store;
    }

    private static string Json(EamPasswordChange.Result result) => JsonSerializer.Serialize(result.Data);

    [TestMethod]
    public void ChangesBothAndPersistsToTheFile()
    {
        var store = StoreWith("old-blue", "old-red");

        var result = EamPasswordChange.Apply(store, "{\"blue\":\"new-blue\",\"red\":\"new-red\"}");

        Assert.AreEqual(200, result.StatusCode);
        Assert.AreEqual("new-blue", Blue(store));
        Assert.AreEqual("new-red", Red(store));

        // a restarted server reads the same values
        var reloaded = new ServerSettingsStore();
        Assert.AreEqual("new-blue", Blue(reloaded));
        Assert.AreEqual("new-red", Red(reloaded));
    }

    [TestMethod]
    public void SpanishNamesAreAccepted()
    {
        var store = StoreWith("old-blue", "old-red");

        var result = EamPasswordChange.Apply(store, "{\"azul\":\"nueva-azul\",\"roja\":\"nueva-roja\"}");

        Assert.AreEqual(200, result.StatusCode);
        Assert.AreEqual("nueva-azul", Blue(store));
        Assert.AreEqual("nueva-roja", Red(store));
    }

    [TestMethod]
    public void NamesAreCaseInsensitive()
    {
        var store = StoreWith("old-blue", "");

        var result = EamPasswordChange.Apply(store, "{\"Azul\":\"nueva-azul\"}");

        Assert.AreEqual(200, result.StatusCode);
        Assert.AreEqual("nueva-azul", Blue(store));
    }

    [TestMethod]
    public void OnlyTheSentOneChanges()
    {
        var store = StoreWith("old-blue", "old-red");

        Assert.AreEqual(200, EamPasswordChange.Apply(store, "{\"azul\":\"new-blue\"}").StatusCode);
        Assert.AreEqual("new-blue", Blue(store));
        Assert.AreEqual("old-red", Red(store));

        Assert.AreEqual(200, EamPasswordChange.Apply(store, "{\"roja\":\"new-red\"}").StatusCode);
        Assert.AreEqual("new-blue", Blue(store));
        Assert.AreEqual("new-red", Red(store));
    }

    [TestMethod]
    public void RedCanBeTurnedOffButBlueCannotBeEmpty()
    {
        var store = StoreWith("old-blue", "old-red");

        Assert.AreEqual(200, EamPasswordChange.Apply(store, "{\"roja\":\"\"}").StatusCode);
        Assert.AreEqual("", Red(store));

        var result = EamPasswordChange.Apply(store, "{\"azul\":\"\"}");
        Assert.AreEqual(400, result.StatusCode);
        Assert.AreEqual("old-blue", Blue(store));
    }

    [TestMethod]
    public void ReportsWhatChanged()
    {
        var store = StoreWith("same-blue", "old-red");

        var result = EamPasswordChange.Apply(store, "{\"azul\":\"same-blue\",\"roja\":\"new-red\"}");

        Assert.AreEqual(200, result.StatusCode);
        Assert.AreEqual("{\"BlueChanged\":false,\"RedChanged\":true}", Json(result));
    }

    [TestMethod]
    public void InvalidBodiesAreRejectedAndNothingChanges()
    {
        var bodies = new[]
        {
            null, "", "   ", "not json", "{", "[]", "\"text\"", "null", "{}", "{\"unrelated\":\"x\"}",
            "{\"azul\":5}", "{\"azul\":null,\"roja\":null}", "{\"azul\":[\"x\"]}", "{\"azul\":{\"a\":1}}",
            "{\"azul\":\"a\",\"blue\":\"b\"}", "{\"roja\":\"a\",\"red\":\"b\"}",
        };

        foreach (var body in bodies)
        {
            var store = StoreWith("old-blue", "old-red");

            var result = EamPasswordChange.Apply(store, body);

            Assert.AreEqual(400, result.StatusCode, $"body: {body}");
            Assert.AreEqual("old-blue", Blue(store), $"body: {body}");
            Assert.AreEqual("old-red", Red(store), $"body: {body}");
        }
    }

    [TestMethod]
    public void InvalidPasswordsAreRejectedAndNothingChanges()
    {
        var invalid = new[]
        {
            " leading", "trailing ", " ", "has,comma", "{0}", "{a b}", "\"ab", "ab\"", "\"ab\"", "tab\there", "new\nline", "x" + new string('y', 128),
        };

        foreach (var password in invalid)
        {
            var store = StoreWith("old-blue", "old-red");
            var body = JsonSerializer.Serialize(new { azul = password, roja = "valid-red" });

            var result = EamPasswordChange.Apply(store, body);

            Assert.AreEqual(400, result.StatusCode, $"password: {password}");
            Assert.AreEqual("old-blue", Blue(store), $"password: {password}");
            // an invalid blue stops the whole change, red is not applied half way
            Assert.AreEqual("old-red", Red(store), $"password: {password}");
        }
    }

    [TestMethod]
    public void InvalidRedStopsTheBlueToo()
    {
        var store = StoreWith("old-blue", "old-red");

        var result = EamPasswordChange.Apply(store, "{\"azul\":\"new-blue\",\"roja\":\"bad,red\"}");

        Assert.AreEqual(400, result.StatusCode);
        Assert.AreEqual("old-blue", Blue(store));
        Assert.AreEqual("old-red", Red(store));
    }

    [TestMethod]
    public void BlueAndRedCannotBeTheSame()
    {
        var store = StoreWith("old-blue", "old-red");

        Assert.AreEqual(400, EamPasswordChange.Apply(store, "{\"azul\":\"same\",\"roja\":\"same\"}").StatusCode);
        // also against the one that is not sent
        Assert.AreEqual(400, EamPasswordChange.Apply(store, "{\"azul\":\"old-red\"}").StatusCode);
        Assert.AreEqual(400, EamPasswordChange.Apply(store, "{\"roja\":\"old-blue\"}").StatusCode);

        Assert.AreEqual("old-blue", Blue(store));
        Assert.AreEqual("old-red", Red(store));
    }

    [TestMethod]
    public void AcceptsAccentsAndSymbolsAndKeepsThemAcrossRestart()
    {
        var passwords = new[]
        {
            "contraseña-ñ-é", "with space inside", "a;b", "a#b", "a=b", "a[b]", "a\"b", "a\"b\"c", "a'b", "a'b'c", "a\\b", "{ab", "ab}", "{a}b", "'ab'", "[ab]", "#ab", ";ab", "=ab", "ab#", "a #b", "a ;b",
            "${date}", "日本語", "a:b", "a//b", "a%b", "a&b", "a<b>", "a|b", "a`b", "a~b", "a!b", "a@b", "a$b", "a^b", "a*b", "a(b)", "a{b}", "a?b", "a+b", "a-b", "a_b", "a.b",
        };
        var failures = new List<string>();

        foreach (var password in passwords)
        {
            try
            {
                var store = StoreWith("old-blue", "");

                var body = JsonSerializer.Serialize(new { azul = password });
                var result = EamPasswordChange.Apply(store, body);

                if (result.StatusCode != 200) failures.Add($"status {result.StatusCode}: {JsonSerializer.Serialize(password)}");
                else if (Blue(store) != password) failures.Add($"memory: {password} -> {Blue(store)}");
                else if (Blue(new ServerSettingsStore()) != password)
                    failures.Add($"file: {password} -> {Blue(new ServerSettingsStore())}");
            }
            catch (Exception e)
            {
                failures.Add($"{e.GetType().Name}: {JsonSerializer.Serialize(password)}");
            }
        }

        Assert.AreEqual(0, failures.Count, string.Join(" | ", failures));
    }

    [TestMethod]
    public void ResponseNeverCarriesAPassword()
    {
        var store = StoreWith("old-blue", "old-red");

        var ok = EamPasswordChange.Apply(store, "{\"azul\":\"secret-new-blue\",\"roja\":\"secret-new-red\"}");
        var bad = EamPasswordChange.Apply(store, "{\"azul\":\"secret-bad,comma\"}");
        var same = EamPasswordChange.Apply(store, "{\"azul\":\"secret-new-red\"}");

        foreach (var result in new[] { ok, bad, same })
        {
            var text = Json(result);
            Assert.IsFalse(text.Contains("secret"), text);
            Assert.IsFalse(text.Contains("old-"), text);
        }
    }

    [TestMethod]
    public void WhenTheFileCannotBeWrittenItIsAnErrorButMemoryChanged()
    {
        var store = StoreWith("old-blue", "old-red");
        ServerSettingsStore.CFG_FILE_NAME = Path.Combine(_dir, "missing-folder", "server.cfg");

        var result = EamPasswordChange.Apply(store, "{\"azul\":\"new-blue\"}");

        Assert.AreEqual(500, result.StatusCode);
        Assert.AreEqual("new-blue", Blue(store));
    }

    [TestMethod]
    public void SettingsDumpMasksPasswordsAndApiKey()
    {
        var store = StoreWith("secret-blue", "secret-red");
        store.SetServerSetting(ServerSettingsKeys.HTTP_SERVER_API_KEY, "secret-api-key");
        store.SetServerSetting(ServerSettingsKeys.HTTP_SERVER_PORT, "8080");
        store.SetGeneralSetting(ServerSettingsKeys.EXTERNAL_AWACS_MODE, true);

        var dump = store.GetAllSettings();
        var text = string.Join("\n", dump);

        Assert.IsFalse(text.Contains("secret"), text);
        CollectionAssert.Contains(dump, "EXTERNAL_AWACS_MODE_BLUE_PASSWORD = ********");
        CollectionAssert.Contains(dump, "EXTERNAL_AWACS_MODE_RED_PASSWORD = ********");
        CollectionAssert.Contains(dump, "HTTP_SERVER_API_KEY = ********");
        // what is not secret still shows
        CollectionAssert.Contains(dump, "HTTP_SERVER_PORT = 8080");
        CollectionAssert.Contains(dump, "EXTERNAL_AWACS_MODE = True");
    }

    [TestMethod]
    public void SettingsDumpShowsAnEmptyPasswordAsEmpty()
    {
        var store = StoreWith("secret-blue", "");

        var dump = store.GetAllSettings();

        CollectionAssert.Contains(dump, "EXTERNAL_AWACS_MODE_RED_PASSWORD = ");
    }
}
