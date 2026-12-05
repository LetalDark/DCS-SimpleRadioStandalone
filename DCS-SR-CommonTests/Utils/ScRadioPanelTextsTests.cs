using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

// SC-Radio: las pestanas de cifrado y canal de cada radio del panel van en castellano (decision del usuario). Estos tests
// leen los archivos del repo (XAML, .cs y .resx), como ScRadioSettingsTextsTests.
[TestClass]
public class ScRadioPanelTextsTests
{
    private const string GroupXaml = @"UI/ClientWindow/AwacsRadioOverlayWindow/AwacsRadioControlGroup.xaml";
    private const string GroupCode = @"UI/ClientWindow/AwacsRadioOverlayWindow/AwacsRadioControlGroup.xaml.cs";
    private const string PresetsXaml = @"UI/ClientWindow/RadioOverlayWindow/PresetChannels/PresetChannelsView.xaml";
    private const string PresetsCode = @"UI/ClientWindow/RadioOverlayWindow/PresetChannels/PresetChannelsViewModel.cs";

    private static string ClientDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DCS-SR-Client", "Properties", "Resources.resx")))
                return Path.Combine(dir.FullName, "DCS-SR-Client");
            dir = dir.Parent;
        }

        throw new InvalidOperationException("No se encuentra la carpeta DCS-SR-Client del repo");
    }

    private static string Read(string relative)
    {
        return File.ReadAllText(Path.Combine(ClientDir(), relative));
    }

    private static Dictionary<string, string> ReadResx(string relative)
    {
        var doc = XDocument.Load(Path.Combine(ClientDir(), relative));
        return doc.Root!.Elements("data").ToDictionary(e => (string)e.Attribute("name")!, e => (string)e.Element("value") ?? "");
    }

    [TestMethod]
    public void Tabs_and_buttons_have_the_agreed_Spanish_text()
    {
        var es = ReadResx(@"Properties/Resources.es.resx");
        Assert.AreEqual("Cif.", es["OverlayEncryptionTab"]);
        Assert.AreEqual("Can.", es["OverlayChannelTab"]);
        Assert.AreEqual("Clave de cifrado", es["OverlayEncryptionKey"]);
        Assert.AreEqual("Recargar", es["OverlayPresetReload"]);
        Assert.AreEqual("Crear", es["OverlayPresetCreate"]);
        var sc = ReadResx(@"Properties/ScRadio.es.resx");
        Assert.AreEqual("Encender", sc["OvEncTurnOn"]);
        Assert.AreEqual("Apagar", sc["OvEncTurnOff"]);
    }

    [TestMethod]
    public void Encryption_button_shows_the_action_with_its_own_keys_not_BtnEnable_or_the_state()
    {
        // BtnEnable/BtnDisable los sigue usando el overlay normal de DCS: no se traducen; el panel usa claves propias (accion: cifrado apagado = Encender, encendido = Apagar).
        Assert.IsFalse(ReadResx(@"Properties/Resources.es.resx").ContainsKey("BtnEnable"));
        Assert.IsFalse(ReadResx(@"Properties/Resources.es.resx").ContainsKey("BtnDisable"));
        var code = Read(GroupCode);
        StringAssert.DoesNotMatch(code, new Regex(@"Resources\.Btn(Enable|Disable)"));
        StringAssert.Contains(code, "currentRadio.enc ? Properties.ScRadio.OvEncTurnOff : Properties.ScRadio.OvEncTurnOn");
        StringAssert.DoesNotMatch(Read(GroupXaml), new Regex(@"Content=""(Enable|Disable)"""));
        StringAssert.DoesNotMatch(code, new Regex(@"OvEnc(On|Off)"), "las claves viejas Si/No (estado) ya no existen");
    }

    [TestMethod]
    public void Every_ScRadio_key_used_in_the_panel_has_Spanish_text_and_a_property()
    {
        var es = ReadResx(@"Properties/ScRadio.es.resx");
        var designer = Read(@"Properties/ScRadio.Designer.cs");
        var used = new HashSet<string>();
        foreach (var f in new[] { GroupXaml, GroupCode, PresetsXaml, PresetsCode })
            foreach (Match m in Regex.Matches(Read(f), @"ScRadio\.(Ov\w+)"))
                used.Add(m.Groups[1].Value);
        Assert.IsTrue(used.Contains("OvEncTurnOn") && used.Contains("OvEncTurnOff") && used.Contains("OvPresetCreatedText"));
        foreach (var k in used)
        {
            Assert.IsTrue(es.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v), "Sin texto en ScRadio.es.resx: " + k);
            StringAssert.Contains(designer, " " + k, "Sin propiedad en ScRadio.Designer.cs: " + k);
        }
    }

    [TestMethod]
    public void Created_presets_message_is_Spanish_and_takes_the_path()
    {
        var es = ReadResx(@"Properties/ScRadio.es.resx");
        StringAssert.Contains(es["OvPresetCreatedText"], "{0}");
        StringAssert.Contains(es["OvPresetCreatedText"], "¿Abrirlo?");
        StringAssert.DoesNotMatch(Read(PresetsCode), new Regex(@"Created presets file|Created Preset File"));
    }

    [TestMethod]
    public void Spanish_labels_keep_room_in_the_buttons_and_tab_row()
    {
        // Medido con el control real (arnes): "Recargar" mide ~49 px y el boton de 50 solo deja 46; con EQUIPO-TERRESTRE a 160 px las
        // pestanas Cif. y Can. con margen 3 pasaban a una segunda fila (con margen 2 caben).
        var presets = Read(PresetsXaml);
        Assert.AreEqual(2, Regex.Matches(presets, @"Width=""56""").Count, "Reload y Create miden 56 px");
        var group = Read(GroupXaml);
        // "Encender" mide ~51 px: el boton de cifrado (Cif.) pasa de 50 a 58 px (hueco 54)
        StringAssert.Matches(group, new Regex(@"Name=""EncryptionButton""\s+Width=""58"""));
        foreach (var key in new[] { "OverlayEncryptionTab", "OverlayChannelTab" })
            StringAssert.Matches(group, new Regex(@"Margin=""2,0,2,0""[^<>]*Resources\." + key, RegexOptions.Singleline));
    }
}
