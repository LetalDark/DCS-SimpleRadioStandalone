using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Input;

// SC-Radio: tecla "Encender/apagar radio" (InputBinding.ScRadioPowerToggle). Su valor va al final del enum: las teclas que
// la gente ya tiene guardadas (se guardan por NOMBRE, pero el numero tambien cuenta: la ultima accion de la rejilla de
// sondeo y el +100 del modificador) no se mueven. Y en Controles va justo encima de "Fijar radio".
[TestClass]
public class ScRadioPowerKeyTests
{
    // Todos los valores del enum antes de la tecla nueva (sc.15): ninguno puede cambiar.
    private static readonly (string Name, int Value)[] Before =
    {
        ("Intercom", 100), ("ModifierIntercom", 200), ("Switch1", 101), ("ModifierSwitch1", 201), ("Switch2", 102), ("ModifierSwitch2", 202), ("Switch3", 103), ("ModifierSwitch3", 203), ("Switch4", 104), ("ModifierSwitch4", 204), ("Switch5", 105), ("ModifierSwitch5", 205), ("Switch6", 106), ("ModifierSwitch6", 206), ("Switch7", 107), ("ModifierSwitch7", 207), ("Switch8", 108), ("ModifierSwitch8", 208), ("Switch9", 109), ("ModifierSwitch9", 209), ("Switch10", 110), ("ModifierSwitch10", 210), ("Ptt", 111), ("ModifierPtt", 211), ("OverlayToggle", 112), ("ModifierOverlayToggle", 212), ("Up100", 113), ("ModifierUp100", 213), ("Up10", 114), ("ModifierUp10", 214), ("Up1", 115), ("ModifierUp1", 215), ("Up01", 116), ("ModifierUp01", 216), ("Up001", 117), ("ModifierUp001", 217), ("Up0001", 118), ("ModifierUp0001", 218), ("Down100", 119), ("ModifierDown100", 219), ("Down10", 120), ("ModifierDown10", 220), ("Down1", 121), ("ModifierDown1", 221), ("Down01", 122), ("ModifierDown01", 222), ("Down001", 123), ("ModifierDown001", 223), ("Down0001", 124), ("ModifierDown0001", 224), ("NextRadio", 125), ("ModifierNextRadio", 225), ("PreviousRadio", 126), ("ModifierPreviousRadio", 226), ("ToggleGuard", 127), ("ModifierToggleGuard", 227), ("ToggleEncryption", 128), ("ModifierToggleEncryption", 228), ("EncryptionKeyIncrease", 129), ("ModifierEncryptionKeyIncrease", 229), ("EncryptionKeyDecrease", 130), ("ModifierEncryptionEncryptionKeyDecrease", 230), ("RadioChannelUp", 131), ("ModifierRadioChannelUp", 231), ("RadioChannelDown", 132), ("ModifierRadioChannelDown", 232), ("TransponderIDENT", 133), ("ModifierTransponderIDENT", 233), ("RadioVolumeUp", 134), ("ModifierRadioVolumeUp", 234), ("RadioVolumeDown", 135), ("ModifierRadioVolumeDown", 235), ("IntercomPTT", 136), ("ModifierIntercomPTT", 236), ("AwacsOverlayToggle", 137), ("ModifierAwacsOverlayToggle", 237), ("TransponderPowerToggle", 138), ("ModifierTransponderPowerToggle", 238), ("ScRadioCompactToggle", 139), ("ModifierScRadioCompactToggle", 239), ("ScRadioPinToggle", 140), ("ModifierScRadioPinToggle", 240)
    };

    [TestMethod]
    public void Every_binding_that_already_existed_keeps_its_number()
    {
        foreach (var (name, value) in Before)
        {
            Assert.IsTrue(Enum.TryParse<InputBinding>(name, out var parsed), name + " ya no existe");
            Assert.AreEqual(value, (int)parsed, name);
        }
    }

    [TestMethod]
    public void The_new_key_goes_at_the_end_with_its_modifier_a_hundred_above()
    {
        Assert.AreEqual(141, (int)InputBinding.ScRadioPowerToggle);
        Assert.AreEqual(241, (int)InputBinding.ModifierScRadioPowerToggle);

        var known = Before.Select(b => b.Value).ToHashSet();
        Assert.IsFalse(known.Contains(141) || known.Contains(241), "el numero nuevo ya lo usaba otra accion");

        // lo unico nuevo en el enum son estas dos
        var added = Enum.GetNames<InputBinding>().Except(Before.Select(b => b.Name)).OrderBy(n => n).ToArray();
        CollectionAssert.AreEqual(new[] { "ModifierScRadioPowerToggle", "ScRadioPowerToggle" }, added);

        // y no hay dos acciones con el mismo numero
        var values = Enum.GetValues<InputBinding>().Select(v => (int)v).ToList();
        Assert.AreEqual(values.Count, values.Distinct().Count());
        Assert.AreEqual(241, values.Max());
    }

    // ---- una configuracion de teclas de antes carga igual ----

    [TestMethod]
    public void A_key_profile_saved_before_loads_exactly_the_same_and_the_new_key_is_empty()
    {
        var dir = Path.Combine(Path.GetTempPath(), "scradio-teclas-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var previous = GlobalSettingsStore.Path;
        try
        {
            GlobalSettingsStore.Path = dir + "\\";
            const string guid = "11111111-2222-3333-4444-555555555555";
            File.WriteAllText(Path.Combine(dir, "default.cfg"),
                "[Switch3]\r\nname=Teclado\r\nbutton=4\r\nvalue=1\r\nguid=" + guid + "\r\n"
                + "[ModifierSwitch3]\r\nname=Teclado\r\nbutton=56\r\nvalue=1\r\nguid=" + guid + "\r\n"
                + "[ScRadioPinToggle]\r\nname=Mando\r\nbutton=7\r\nvalue=1\r\nguid=" + guid + "\r\n"
                + "[ScRadioCompactToggle]\r\nname=Teclado\r\nbutton=30\r\nvalue=1\r\nguid=" + guid + "\r\n"
                + "[Ptt]\r\nname=Raton\r\nbutton=3\r\nvalue=1\r\nguid=" + guid + "\r\n");

            var global = (GlobalSettingsStore)Activator.CreateInstance(typeof(GlobalSettingsStore), true);
            var profile = global.ProfileSettingsStore.GetCurrentInputProfile();

            Assert.AreEqual(5, profile.Count);
            Assert.AreEqual(4, profile[InputBinding.Switch3].Button);
            Assert.AreEqual(InputBinding.Switch3, profile[InputBinding.Switch3].InputBind);
            Assert.AreEqual(56, profile[InputBinding.ModifierSwitch3].Button);
            Assert.AreEqual(7, profile[InputBinding.ScRadioPinToggle].Button);
            Assert.AreEqual("Mando", profile[InputBinding.ScRadioPinToggle].DeviceName);
            Assert.AreEqual(30, profile[InputBinding.ScRadioCompactToggle].Button);
            Assert.AreEqual(3, profile[InputBinding.Ptt].Button);
            Assert.IsFalse(profile.ContainsKey(InputBinding.ScRadioPowerToggle), "la tecla nueva arranca sin asignar");
        }
        finally
        {
            GlobalSettingsStore.Path = previous;
            try
            {
                Directory.Delete(dir, true);
            }
            catch (IOException)
            {
            }
        }
    }

    [TestMethod]
    public void A_key_assigned_to_the_new_action_is_saved_by_name_and_read_back()
    {
        var dir = Path.Combine(Path.GetTempPath(), "scradio-teclas-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var previous = GlobalSettingsStore.Path;
        try
        {
            GlobalSettingsStore.Path = dir + "\\";
            var global = (GlobalSettingsStore)Activator.CreateInstance(typeof(GlobalSettingsStore), true);
            global.ProfileSettingsStore.SetControlSetting(new Ciribob.DCS.SimpleRadio.Standalone.Common.Settings.Input.InputDevice
            {
                DeviceName = "Teclado",
                Button = 25,
                InstanceGuid = Guid.Parse("11111111-2222-3333-4444-555555555555"),
                ButtonValue = 1,
                InputBind = InputBinding.ScRadioPowerToggle
            });

            StringAssert.Contains(File.ReadAllText(Path.Combine(dir, "default.cfg")), "[ScRadioPowerToggle]");

            var again = (GlobalSettingsStore)Activator.CreateInstance(typeof(GlobalSettingsStore), true);
            var profile = again.ProfileSettingsStore.GetCurrentInputProfile();
            Assert.AreEqual(25, profile[InputBinding.ScRadioPowerToggle].Button);
        }
        finally
        {
            GlobalSettingsStore.Path = previous;
            try
            {
                Directory.Delete(dir, true);
            }
            catch (IOException)
            {
            }
        }
    }

    // ---- Controles: texto en castellano, justo encima de "Fijar radio" ----

    [TestMethod]
    public void The_text_is_Spanish_and_the_row_is_right_above_Fijar_radio()
    {
        var es = Resx("ScRadio.es.resx");
        Assert.AreEqual("Encender/apagar radio", es["PowerToggle"]);
        Assert.AreEqual("Fijar radio", es["PinToggle"]);

        StringAssert.Contains(File.ReadAllText(Repo("DCS-SR-Client/Properties/ScRadio.Designer.cs")),
            "PowerToggle => GetEs(nameof(PowerToggle))"); // solo castellano, como "Fijar radio"

        var rows = XDocument.Load(Repo("DCS-SR-Client/UI/ClientWindow/InputSettingsControl/InputSettings.xaml"))
            .Descendants()
            .Where(e => e.Name.LocalName == "InputBindingControl")
            .Select(e => (string)e.Attributes().First(a => a.Name.LocalName == "ControlInputBinding"))
            .ToList();

        var power = rows.IndexOf("ScRadioPowerToggle");
        Assert.IsTrue(power > 0, "falta la fila en Controles");
        Assert.AreEqual("ScRadioPinToggle", rows[power + 1], "justo encima de Fijar radio");
        Assert.AreEqual(1, rows.Count(r => r == "ScRadioPowerToggle"));
    }

    // ---- elegir una radio apagada: ni la encienden las teclas ni el sincronizador (el codigo real, por texto) ----

    [TestMethod]
    public void Choosing_a_radio_never_switches_it_on()
    {
        var helper = File.ReadAllText(Repo("DCS-SR-Client/Utils/RadioHelper.cs"));
        var select = Between(helper, "public static bool SelectRadio(int radioId)", "public static DCSRadio GetRadio");
        Assert.IsFalse(select.Contains("scRadioOff"), "SelectRadio no debe mirar ni tocar el ON/OFF");

        var step = Between(helper, "public static void SelectNextRadio()", "public static void IncreaseEncryptionKey");
        Assert.IsFalse(step.Contains("scRadioOff"), "anterior/siguiente tampoco");

        var sync = File.ReadAllText(Repo("DCS-SR-Client/Network/DCS/DCSRadioSyncHandler.cs"));
        Assert.IsFalse(sync.Contains("scRadioOff = false"), "el sincronizador no enciende la seleccionada");

        var memory = File.ReadAllText(Repo("DCS-SR-Client/Utils/ScRadioRadioMemoryRadios.cs"));
        Assert.IsFalse(Between(memory, "private void RestoreSelection", "private void RestoreOff").Contains("scRadioOff"),
            "restaurar la seleccionada no la enciende");
    }

    [TestMethod]
    public void The_key_toggles_the_selected_radio_once_per_press_and_the_keyboard_cut_applies_to_it()
    {
        var manager = File.ReadAllText(Repo("DCS-SR-Client/Singletons/InputDeviceManager.cs"));
        StringAssert.Contains(manager, "if (powerActive && !_scRadioPowerWasActive) RadioHelper.ScRadioToggleSelectedPower();");
        StringAssert.Contains(manager, "i <= (int)InputBinding.ScRadioPowerToggle; i++)"); // entra en la lista de teclas sondeadas

        // el corte de teclado mientras se escribe la clave esta en GetButtonState, por el que pasan todas las teclas
        var partial = File.ReadAllText(Repo("DCS-SR-Client/Singletons/InputDeviceManager.cs"));
        StringAssert.Contains(partial, "ScRadioKeyboardSuspended");

        var helper = File.ReadAllText(Repo("DCS-SR-Client/Utils/RadioHelper.cs"));
        StringAssert.Contains(Between(helper, "public static bool ScRadioToggleSelectedPower()", "public static void ScRadioToggleMute"),
            "ScRadioTogglePower(ScRadioPinView.Instance.Viewed(info.selected,"); // la seleccionada; con compacto + fijada, la que se ve
    }

    private static string Between(string text, string from, string to)
    {
        var a = text.IndexOf(from, StringComparison.Ordinal);
        Assert.IsTrue(a >= 0, from);
        var b = text.IndexOf(to, a, StringComparison.Ordinal);
        Assert.IsTrue(b > a, to);
        return text.Substring(a, b - a);
    }

    private static System.Collections.Generic.Dictionary<string, string> Resx(string file)
    {
        var doc = XDocument.Load(Repo("DCS-SR-Client/Properties/" + file));
        return doc.Root!.Elements("data").ToDictionary(d => (string)d.Attribute("name")!, d => (string)d.Element("value")!);
    }

    private static string Repo(string relative, [CallerFilePath] string here = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative));
}
