using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

// SC-Radio: la pestana Ajustes va en castellano. Estos tests leen los archivos del repo (XAML y .resx) y comprueban que
// ningun texto usado se queda sin traducir.
[TestClass]
public class ScRadioSettingsTextsTests
{
    private static readonly string[] SettingsXaml =
    {
        @"UI/ClientWindow/ClientSettingsControl/ClientSettings.xaml",
        @"UI/ClientWindow/ClientSettingsControl/SettingsToggleControl.xaml",
        @"UI/ClientWindow/ClientSettingsControl/RadioChannelConfigUI.xaml",
        @"UI/ClientWindow/InputProfileWindow/InputProfileWindow.xaml"
    };

    private static string ClientDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "DCS-SR-Client", "Properties", "Resources.resx");
            if (File.Exists(candidate)) return Path.Combine(dir.FullName, "DCS-SR-Client");
            dir = dir.Parent;
        }

        throw new InvalidOperationException("No se encuentra la carpeta DCS-SR-Client del repo");
    }

    private static Dictionary<string, string> ReadResx(string relative)
    {
        var doc = XDocument.Load(Path.Combine(ClientDir(), relative));
        return doc.Root!.Elements("data").ToDictionary(
            e => (string)e.Attribute("name")!,
            e => (string)e.Element("value") ?? "");
    }

    private static string ReadXaml(string relative)
    {
        return File.ReadAllText(Path.Combine(ClientDir(), relative));
    }

    private static HashSet<string> Used(string pattern, params string[] files)
    {
        var used = new HashSet<string>();
        foreach (var f in files)
            foreach (Match m in Regex.Matches(ReadXaml(f), pattern))
                used.Add(m.Groups[1].Value);
        return used;
    }

    [TestMethod]
    public void Every_Resources_key_used_in_ClientSettings_has_a_Spanish_text()
    {
        var es = ReadResx(@"Properties/Resources.es.resx");
        var used = Used(@"p:Resources\.(\w+)", SettingsXaml[0]);
        Assert.IsTrue(used.Count > 100, "ClientSettings.xaml deberia usar mas de 100 claves, usa " + used.Count);
        var missing = used.Where(k => !es.TryGetValue(k, out var v) || string.IsNullOrWhiteSpace(v)).ToList();
        Assert.AreEqual(0, missing.Count, "Sin traducir en Resources.es.resx: " + string.Join(", ", missing));
    }

    [TestMethod]
    public void Resources_es_has_no_orphan_keys()
    {
        var en = ReadResx(@"Properties/Resources.resx");
        var es = ReadResx(@"Properties/Resources.es.resx");
        var orphans = es.Keys.Where(k => !en.ContainsKey(k)).ToList();
        Assert.AreEqual(0, orphans.Count, "Claves que no existen en Resources.resx: " + string.Join(", ", orphans));
    }

    [TestMethod]
    public void Spanish_texts_are_not_the_English_ones_and_do_not_say_SRS()
    {
        var en = ReadResx(@"Properties/Resources.resx");
        var es = ReadResx(@"Properties/Resources.es.resx");
        foreach (var (key, text) in es)
        {
            if (Regex.IsMatch(en[key], "[A-Za-z]"))
                Assert.AreNotEqual(en[key], text, "Sigue en ingles: " + key);
            Assert.IsFalse(Regex.IsMatch(text, @"\bSRS\b|SimpleRadio", RegexOptions.IgnoreCase),
                "Dice SRS en vez de SC-Radio: " + key);
        }
    }

    [TestMethod]
    public void Every_ScRadio_key_used_in_settings_xaml_has_a_Spanish_text()
    {
        var es = ReadResx(@"Properties/ScRadio.es.resx");
        var used = Used(@"p:ScRadio\.(\w+)", SettingsXaml);
        Assert.IsTrue(used.Count >= 8, "Esperaba las claves de On/Off, izq./dcha. y el perfil");
        var missing = used.Where(k => !es.TryGetValue(k, out var v) || string.IsNullOrWhiteSpace(v)).ToList();
        Assert.AreEqual(0, missing.Count, "Sin traducir en ScRadio.es.resx: " + string.Join(", ", missing));
    }

    [TestMethod]
    public void Toggle_says_Si_and_No_and_the_restart_text_is_the_agreed_one()
    {
        var es = ReadResx(@"Properties/ScRadio.es.resx");
        Assert.AreEqual("Sí", es["SetToggleOn"]);
        Assert.AreEqual("No", es["SetToggleOff"]);
        StringAssert.StartsWith(es["SetRestartText"], "Reinicia SC-Radio para aplicar este cambio.");
    }

    [TestMethod]
    public void Settings_rows_that_only_serve_DCS_are_hidden_not_deleted()
    {
        var xaml = ReadXaml(SettingsXaml[0]);
        foreach (var key in new[]
                 {
                     "RefocusDCS", "SetSRSPath", "VAICOMTXInhibitEnabled", "AutoSelectInputProfile", "AllowDCSPTT",
                     "AlwaysAllowHotas", "InstructorMode", "AutoConnectHeader", "VOXHeader"
                 })
        {
            var m = Regex.Match(xaml, @"<(Label|GroupBox)[^<>]*Resources\." + key + @"\}""[^<>]*>", RegexOptions.Singleline);
            Assert.IsTrue(m.Success, "Ya no esta en el XAML (se oculta, no se borra): " + key);
            StringAssert.Contains(m.Value, "Visibility=\"Collapsed\"", "Deberia estar oculto: " + key);
        }
    }
}
