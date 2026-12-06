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
        Assert.AreEqual("Cifrado: SÍ", sc["OvEncStateOn"]);
        Assert.AreEqual("Cifrado: NO", sc["OvEncStateOff"]);
        Assert.AreEqual("Clave de cifrado", sc["OvEncKeyLabel"]);
        Assert.AreEqual("Clave {0}", sc["OvEncKeyText"]);
        Assert.AreEqual("Canal", sc["OvChanLabel"]);
        Assert.AreEqual("Crear", sc["OvChanCreate"]);
    }

    [TestMethod]
    public void Encryption_button_shows_the_state_with_its_own_keys_not_BtnEnable_or_the_action()
    {
        // BtnEnable/BtnDisable los sigue usando el overlay normal de DCS: no se traducen; el panel usa claves propias. El boton
        // muestra el ESTADO (Cifrado: SI / NO), como Simultanea, y no la accion (Encender / Apagar).
        Assert.IsFalse(ReadResx(@"Properties/Resources.es.resx").ContainsKey("BtnEnable"));
        Assert.IsFalse(ReadResx(@"Properties/Resources.es.resx").ContainsKey("BtnDisable"));
        var code = Read(GroupCode);
        StringAssert.DoesNotMatch(code, new Regex(@"Resources\.Btn(Enable|Disable)"));
        StringAssert.Contains(code, "radio.enc ? Properties.ScRadio.OvEncStateOn : Properties.ScRadio.OvEncStateOff");
        StringAssert.DoesNotMatch(Read(GroupXaml), new Regex(@"Content=""(Enable|Disable)"""));
        StringAssert.DoesNotMatch(code, new Regex(@"OvEncTurn(On|Off)"), "las claves de la accion (Encender / Apagar) ya no existen");
        Assert.IsFalse(ReadResx(@"Properties/ScRadio.es.resx").ContainsKey("OvEncTurnOn"));
        Assert.IsFalse(ReadResx(@"Properties/ScRadio.es.resx").ContainsKey("OvEncTurnOff"));
    }

    [TestMethod]
    public void Encryption_button_is_amber_when_encrypting_like_Simultaneous()
    {
        // la plantilla del boton pinta ambar cuando el texto es Orange (lo mismo que hace HandleSimultaneousStatus con ST)
        StringAssert.Contains(Read(GroupCode), "radio.enc ? Brushes.Orange : Brushes.White");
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
        foreach (var key in new[] { "OvEncStateOn", "OvEncStateOff", "OvEncKeyLabel", "OvEncKeyText", "OvChanLabel", "OvChanNone", "OvChanNoFile", "OvChanCreate", "OvChanPick", "OvPresetCreatedText" })
            Assert.IsTrue(used.Contains(key), "El panel no usa " + key);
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
        // el boton de cifrado, el de Crear y el texto de arriba miden lo que el display de clave / canal (84 px) y 10 px de alto como las flechas
        StringAssert.Matches(group, new Regex(@"Name=""EncryptionButton""\s+Width=""84""\s+Height=""10"""));
        StringAssert.Matches(group, new Regex(@"Name=""ChannelCreateButton""\s+Width=""84""\s+Height=""10"""));
        foreach (var key in new[] { "OverlayEncryptionTab", "OverlayChannelTab" })
            StringAssert.Matches(group, new Regex(@"Margin=""2,0,2,0""[^<>]*Resources\." + key, RegexOptions.Singleline));
    }

    [TestMethod]
    public void The_three_tabs_share_one_frame_and_Cif_and_Can_have_no_content_of_their_own()
    {
        var group = Read(GroupXaml);
        Assert.AreEqual(1, Regex.Matches(group, @"x:Name=""CardFrame""").Count, "un solo marco, que el code-behind pasa de pestana");
        // el punto, el volumen y ST estan una sola vez (en el marco) y las pestanas Cif. y Can. se cierran sin contenido
        foreach (var name in new[] { "RadioActive", "RadioVolume", "ToggleSimultaneousTransmissionButton", "RadioMetaData" })
            Assert.AreEqual(1, Regex.Matches(group, @"x:Name=""" + name + @"""").Count, name);
        StringAssert.Matches(group, new Regex(@"<TabItem Name=""EncryptionTab""[^>]*>\s*<TabItem.Header>.*?</TabItem.Header>\s*</TabItem>", RegexOptions.Singleline));
        StringAssert.Matches(group, new Regex(@"<TabItem Name=""ChannelTab""[^>]*>\s*<TabItem.Header>.*?</TabItem.Header>\s*</TabItem>", RegexOptions.Singleline));
        StringAssert.Contains(Read(GroupCode), "tab.Content = null");
    }

    [TestMethod]
    public void The_channel_tab_has_no_Reload_button_and_Create_only_shows_without_a_channels_file()
    {
        var group = Read(GroupXaml);
        StringAssert.DoesNotMatch(group, new Regex(@"OverlayPresetReload|ReloadButton|PresetChannelsView|<ComboBox|IntegerUpDown"));
        var code = Read(GroupCode);
        StringAssert.Contains(code, "ScChannelCount() == 0", "Crear solo sale cuando no hay canales");
        // la lista se vuelve a leer sola al entrar en la pestana y al abrir la rejilla (antes lo hacia Recargar)
        Assert.AreEqual(2, Regex.Matches(code, @"ScRadioReloadChannels\(\);").Count);
    }

    [TestMethod]
    public void Cif_and_Can_use_the_same_central_display_with_arrows_and_the_channel_grid_opens_from_the_name()
    {
        var group = Read(GroupXaml);
        foreach (var name in new[] { "ScCenter", "ScDisplay", "ScStepDown", "ScStepUp", "ScCount", "ScRowLabel" })
            StringAssert.Contains(group, @"x:Name=""" + name + @"""");
        StringAssert.Contains(group, "ScMfd.ArrowLeftButton");
        StringAssert.Contains(group, "ScMfd.ArrowRightButton");
        StringAssert.Contains(group, @"MouseLeftButtonDown=""ScDisplay_MouseLeftButtonDown""");
        StringAssert.Contains(Read(GroupCode), "ScRadioChannelPicker.Build(");
    }

    [TestMethod]
    public void The_counter_and_the_dot_sit_in_the_bottom_row_away_from_the_ON_OFF_button()
    {
        var group = Read(GroupXaml);
        // el contador y el punto van juntos en la fila de abajo (la de las flechas de abajo), despues de FreqRowDown, no en la del centro
        var bottom = group.IndexOf(@"x:Name=""FreqRowDown""", StringComparison.Ordinal);
        var tail = group.IndexOf(@"x:Name=""ScTailRow""", StringComparison.Ordinal);
        Assert.IsTrue(bottom > 0 && tail > bottom, "ScTailRow esta en la fila de abajo");
        Assert.IsTrue(group.IndexOf(@"x:Name=""ScCount""", StringComparison.Ordinal) > tail);
        Assert.IsTrue(group.IndexOf(@"x:Name=""RadioActive""", StringComparison.Ordinal) > tail);
        // la fila del centro ya no lleva ni el contador en el texto de la modulacion ni su manejador
        var code = Read(GroupCode);
        StringAssert.DoesNotMatch(code, new Regex(@"RadioMetaData\.Text \+= "" ?\S*"" \+ count"));
        StringAssert.DoesNotMatch(group, new Regex(@"RadioMetaData_Mouse"));
        // y el contador se pinta con las tres pestanas
        StringAssert.Contains(code, "ScRadioShowCount();");
    }
}
