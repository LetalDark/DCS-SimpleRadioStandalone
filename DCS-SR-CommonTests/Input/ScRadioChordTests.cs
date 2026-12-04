using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings.Input;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Input;

// SC-Radio: atajos con combinacion de la pestana Controles ("Alt + 1" en una fila; por dentro, accion + "Modifier").
[TestClass]
public class ScRadioChordTests
{
    private static readonly Guid KeyboardGuid = new("11111111-0000-0000-0000-000000000001");
    private static readonly Guid JoystickGuid = new("22222222-0000-0000-0000-000000000002");
    private static readonly Guid JoystickTwoGuid = new("33333333-0000-0000-0000-000000000003");

    // Indices de ejemplo dentro de la lista de teclas (no importa cuales: solo que son distintos)
    private const int Alt = 56, Ctrl = 29, One = 2, Space = 57;

    private static ScRadioPressedInput Key(int index, bool modifier = false)
    {
        return new ScRadioPressedInput
        {
            Input = new InputDevice
                { DeviceName = "Teclado", Button = index, InstanceGuid = KeyboardGuid, ButtonValue = 1 },
            ModifierLike = modifier
        };
    }

    private static ScRadioPressedInput Joy(int button, Guid? guid = null, int value = 1)
    {
        return new ScRadioPressedInput
        {
            Input = new InputDevice
            {
                DeviceName = "Joystick", Button = button, InstanceGuid = guid ?? JoystickGuid, ButtonValue = value
            }
        };
    }

    private static ScRadioChordCapture Start(params ScRadioPressedInput[] heldAtStart)
    {
        return new ScRadioChordCapture(heldAtStart);
    }

    private static bool Tick(ScRadioChordCapture c, params ScRadioPressedInput[] pressed)
    {
        return c.Update(pressed);
    }

    private static List<int> Buttons(ScRadioChordCapture c)
    {
        return c.Result.Select(d => d.Button).ToList();
    }

    // ---- captura ----

    [TestMethod]
    public void UnaTecla_SeGuardaAlSoltar()
    {
        var c = Start();
        Assert.IsFalse(Tick(c));
        Assert.IsFalse(Tick(c, Key(One)), "mientras se mantiene no se guarda");
        Assert.IsFalse(Tick(c, Key(One)));
        Assert.IsTrue(Tick(c), "al soltar, si");
        CollectionAssert.AreEqual(new[] { One }, Buttons(c));
    }

    [TestMethod]
    public void Combinacion_PrimeroLoQueSeMantiene()
    {
        var c = Start();
        Tick(c, Key(Alt, true));
        Assert.IsFalse(Tick(c, Key(Alt, true), Key(One)));
        Assert.IsFalse(Tick(c, Key(Alt, true)), "soltar solo una no acaba");
        Assert.IsTrue(Tick(c));
        CollectionAssert.AreEqual(new[] { Alt, One }, Buttons(c));
    }

    [TestMethod]
    public void Combinacion_SoltarLaAccionYDespuesElModificadorTambienVale()
    {
        var c = Start();
        Tick(c, Key(Alt, true));
        Tick(c, Key(Alt, true), Key(One));
        Tick(c, Key(Alt, true)); // se suelta el 1 y se sigue manteniendo Alt
        Assert.IsTrue(Tick(c));
        CollectionAssert.AreEqual(new[] { Alt, One }, Buttons(c));
    }

    [TestMethod]
    public void MismoSondeo_ElModificadorVaPrimero()
    {
        var c = Start();
        // el 1 se lee antes que Alt, pero Alt es un modificador
        Tick(c, Key(One), Key(Alt, true));
        Assert.IsTrue(Tick(c));
        CollectionAssert.AreEqual(new[] { Alt, One }, Buttons(c));
    }

    [TestMethod]
    public void MismoSondeo_SinModificadorSeRespetaElOrdenDeLectura()
    {
        var c = Start();
        Tick(c, Key(One), Key(5));
        Tick(c);
        CollectionAssert.AreEqual(new[] { One, 5 }, Buttons(c));
    }

    [TestMethod]
    public void AparatosDistintos_JoystickYTeclado()
    {
        var c = Start();
        Tick(c, Joy(4)); // Joystick boton 5 (indice 4)
        Tick(c, Joy(4), Key(One));
        Assert.IsFalse(Tick(c, Key(One)));
        Assert.IsTrue(Tick(c));

        Assert.AreEqual(2, c.Result.Count);
        Assert.AreEqual(JoystickGuid, c.Result[0].InstanceGuid);
        Assert.AreEqual(KeyboardGuid, c.Result[1].InstanceGuid);

        var plan = ScRadioChord.Plan(InputBinding.Switch1, c.Result);
        Assert.AreEqual(KeyboardGuid, plan.Main.InstanceGuid, "la accion es la ultima pulsada");
        Assert.AreEqual(JoystickGuid, plan.Modifier.InstanceGuid, "lo que se mantiene es el modificador");
    }

    [TestMethod]
    public void LoQueYaEstabaPulsadoNoCuentaHastaQueSeSuelta()
    {
        // el clic en "Asignar" con la barra espaciadora, o una tecla atascada
        var c = Start(Key(Space));
        Assert.IsFalse(Tick(c, Key(Space)));
        Assert.IsFalse(Tick(c), "soltar lo de antes no es un atajo");
        Assert.IsFalse(c.IsDone);
        Assert.AreEqual(0, c.Result.Count);

        Tick(c, Key(One));
        Assert.IsTrue(Tick(c));
        CollectionAssert.AreEqual(new[] { One }, Buttons(c));
    }

    [TestMethod]
    public void LoQueSigueAtascadoNoImpideAcabar()
    {
        // la tecla de antes sigue pulsada todo el rato: no cuenta ni retrasa el final
        var c = Start(Key(Space));
        Assert.IsFalse(Tick(c, Key(Space), Key(One)));
        Assert.IsTrue(Tick(c, Key(Space)));
        CollectionAssert.AreEqual(new[] { One }, Buttons(c));
    }

    [TestMethod]
    public void UnaTeclaDeAntesPuedeVolverAPulsarse()
    {
        var c = Start(Key(Space));
        Tick(c); // se suelta
        Tick(c, Key(Space)); // y ahora si es una pulsacion nueva
        Assert.IsTrue(Tick(c));
        CollectionAssert.AreEqual(new[] { Space }, Buttons(c));
    }

    [TestMethod]
    public void UnaTerceraEntradaSeIgnora()
    {
        var c = Start();
        Tick(c, Key(Alt, true));
        Tick(c, Key(Alt, true), Key(Ctrl, true));
        Tick(c, Key(Alt, true), Key(Ctrl, true), Key(One));
        Assert.IsFalse(Tick(c, Key(One)), "sigue pulsada la tercera");
        Assert.IsTrue(Tick(c));
        CollectionAssert.AreEqual(new[] { Alt, Ctrl }, Buttons(c));
    }

    [TestMethod]
    public void PulsacionesSeparadasSeQuedanConLaPrimera()
    {
        var c = Start();
        Tick(c, Key(Alt, true));
        Assert.IsTrue(Tick(c), "se solto todo: es solo Alt");
        Tick(c, Key(One));
        CollectionAssert.AreEqual(new[] { Alt }, Buttons(c));
        Assert.IsTrue(c.IsDone);
    }

    [TestMethod]
    public void SetaMantieneElPrimerValor()
    {
        var c = Start();
        Tick(c, Joy(128, value: 9000));
        Tick(c, Joy(128, value: 4500));
        Assert.IsTrue(Tick(c));
        Assert.AreEqual(9000, c.Result[0].ButtonValue);
    }

    // ---- que se guarda ----

    [TestMethod]
    public void UnaSolaEntrada_SoloAccion()
    {
        var plan = ScRadioChord.Plan(InputBinding.Switch1, new[] { Key(One).Input });
        Assert.AreEqual(InputBinding.Switch1, plan.Main.InputBind);
        Assert.AreEqual(One, plan.Main.Button);
        Assert.IsNull(plan.Modifier, "hay que borrar el modificador anterior");
    }

    [TestMethod]
    public void DosEntradas_ModificadorMasCien()
    {
        var plan = ScRadioChord.Plan(InputBinding.Switch1, new[] { Key(Alt, true).Input, Key(One).Input });
        Assert.AreEqual(InputBinding.Switch1, plan.Main.InputBind);
        Assert.AreEqual(One, plan.Main.Button);
        Assert.AreEqual(InputBinding.ModifierSwitch1, plan.Modifier.InputBind);
        Assert.AreEqual(Alt, plan.Modifier.Button);
        Assert.AreEqual(101 + 100, (int)plan.Modifier.InputBind);
    }

    [TestMethod]
    public void ElModificadorDeCadaAccionEsSuNumeroMasCien()
    {
        foreach (var b in new[]
                 {
                     InputBinding.Intercom, InputBinding.Switch10, InputBinding.Up100, InputBinding.AwacsOverlayToggle,
                     InputBinding.ScRadioCompactToggle, InputBinding.ScRadioPinToggle, InputBinding.RadioVolumeDown
                 })
            Assert.AreEqual((int)b + 100, (int)ScRadioChord.ModifierOf(b));
        Assert.AreEqual(InputBinding.ModifierScRadioPinToggle, ScRadioChord.ModifierOf(InputBinding.ScRadioPinToggle));
    }

    [TestMethod]
    public void PlanDeUnAtajoVacioFalla()
    {
        Assert.ThrowsExactly<ArgumentException>(() => ScRadioChord.Plan(InputBinding.Switch1, new List<InputDevice>()));
    }

    // ---- bindings guardados antes (con "Modifier") ----

    private static Dictionary<InputBinding, InputDevice> Profile(params (InputBinding, InputDevice)[] items)
    {
        return items.ToDictionary(i => i.Item1, i => i.Item2);
    }

    [TestMethod]
    public void BindingAntiguoConModifier_SeMuestraJuntoYEnOrden()
    {
        // asignado con la pantalla de antes: accion = 1, "Switch1 Modifier" = Alt
        var profile = Profile((InputBinding.Switch1, Key(One).Input), (InputBinding.ModifierSwitch1, Key(Alt).Input));
        var chord = ScRadioChord.FromProfile(profile, InputBinding.Switch1);
        CollectionAssert.AreEqual(new[] { Alt, One }, chord.Select(d => d.Button).ToArray());
    }

    [TestMethod]
    public void BindingAntiguoSinModifier_UnaEntrada()
    {
        var profile = Profile((InputBinding.Switch1, Key(One).Input));
        CollectionAssert.AreEqual(new[] { One },
            ScRadioChord.FromProfile(profile, InputBinding.Switch1).Select(d => d.Button).ToArray());
    }

    [TestMethod]
    public void ModifierSinAccion_NoSeMuestra()
    {
        // sin la accion no hace nada (el sondeo lo ignora): sin asignar
        var profile = Profile((InputBinding.ModifierSwitch1, Key(Alt).Input));
        Assert.AreEqual(0, ScRadioChord.FromProfile(profile, InputBinding.Switch1).Count);
        Assert.AreEqual(0, ScRadioChord.FromProfile(Profile(), InputBinding.Switch1).Count);
        Assert.AreEqual(0, ScRadioChord.FromProfile(null, InputBinding.Switch1).Count);
    }

    [TestMethod]
    public void ModifierDeOtraAccion_NoSeMezcla()
    {
        var profile = Profile((InputBinding.Switch1, Key(One).Input), (InputBinding.ModifierSwitch2, Key(Alt).Input));
        Assert.AreEqual(1, ScRadioChord.FromProfile(profile, InputBinding.Switch1).Count);
    }

    [TestMethod]
    public void GuardarYVolverALeer_DaElMismoAtajo()
    {
        var chord = new[] { Joy(4).Input, Key(One).Input };
        var plan = ScRadioChord.Plan(InputBinding.NextRadio, chord);
        var profile = Profile((plan.Main.InputBind, plan.Main), (plan.Modifier.InputBind, plan.Modifier));

        var back = ScRadioChord.FromProfile(profile, InputBinding.NextRadio);
        Assert.AreEqual(2, back.Count);
        Assert.IsTrue(back[0].IsSameBind(chord[0]));
        Assert.IsTrue(back[1].IsSameBind(chord[1]));
    }

    // ---- texto ----

    [TestMethod]
    public void TextoDeLaCombinacion()
    {
        Assert.AreEqual("Alt + 1", ScRadioChord.JoinButtons(new[] { "Alt", "1" }));
        Assert.AreEqual("1", ScRadioChord.JoinButtons(new[] { "1" }));
        Assert.AreEqual("Botón 5 + 1", ScRadioChord.JoinButtons(new[] { "Botón 5", "1" }));
    }

    [TestMethod]
    public void Dispositivo_UnoSoloSiEsElMismo()
    {
        Assert.AreEqual("Teclado", ScRadioChord.JoinDevices(new[] { (KeyboardGuid, "Teclado"), (KeyboardGuid, "Teclado") }));
        Assert.AreEqual("Joystick + Teclado",
            ScRadioChord.JoinDevices(new[] { (JoystickGuid, "Joystick"), (KeyboardGuid, "Teclado") }));
    }

    [TestMethod]
    public void Dispositivo_DosJoysticksIgualesSeVenLosDos()
    {
        Assert.AreEqual("Joystick + Joystick",
            ScRadioChord.JoinDevices(new[] { (JoystickGuid, "Joystick"), (JoystickTwoGuid, "Joystick") }));
    }

    // ---- castellano ----

    private static string ClientFile(string relative, [CallerFilePath] string here = "")
    {
        return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "DCS-SR-Client", relative));
    }

    private static HashSet<string> ResxKeys(string file)
    {
        return XDocument.Load(ClientFile("Properties/" + file)).Root!.Elements("data")
            .Select(d => (string)d.Attribute("name")!).ToHashSet();
    }

    [TestMethod]
    public void LaPestanaNoUsaTextosEnIngles()
    {
        foreach (var xaml in new[]
                 {
                     "UI/ClientWindow/InputSettingsControl/InputSettings.xaml",
                     "UI/ClientWindow/InputSettingsControl/InputBindingControl.xaml"
                 })
        {
            var text = File.ReadAllText(ClientFile(xaml));
            Assert.IsFalse(Regex.IsMatch(text, @"p:Resources\.\w+"),
                $"{xaml} usa Properties.Resources (ingles): los textos de Controles van en ScRadio.es.resx");
        }

        var main = File.ReadAllText(ClientFile("UI/ClientWindow/MainWindow.xaml"));
        Assert.IsFalse(Regex.IsMatch(main, @"p:Resources\.Controls(Tab|Header)"));
    }

    [TestMethod]
    public void TodasLasClavesDeLaPestanaExistenEnCastellano()
    {
        var es = ResxKeys("ScRadio.es.resx");
        var used = new HashSet<string>();
        foreach (var xaml in new[]
                 {
                     "UI/ClientWindow/InputSettingsControl/InputSettings.xaml",
                     "UI/ClientWindow/InputSettingsControl/InputBindingControl.xaml",
                     "UI/ClientWindow/MainWindow.xaml"
                 })
            foreach (Match m in Regex.Matches(File.ReadAllText(ClientFile(xaml)), @"p:ScRadio\.(\w+)"))
                used.Add(m.Groups[1].Value);

        Assert.IsTrue(used.Contains("CtlSet") && used.Contains("CtlClear") && used.Contains("CtlPtt"));
        foreach (var key in used)
            Assert.IsTrue(es.Contains(key), $"ScRadio.es.resx no tiene {key}");
    }

    [TestMethod]
    public void NoQuedanFilasDeModifier()
    {
        var text = File.ReadAllText(ClientFile("UI/ClientWindow/InputSettingsControl/InputBindingControl.xaml"));
        Assert.IsFalse(text.Contains("x:Name=\"Modifier"), "cada accion es una sola fila");
        Assert.IsFalse(Regex.IsMatch(text, @"Grid\.Row=""1"""));
    }

    [TestMethod]
    public void NombresEnCastellanoSinRestosDeIngles()
    {
        var es = XDocument.Load(ClientFile("Properties/ScRadio.es.resx")).Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string)d.Element("value")!);

        Assert.AreEqual("Activar/desactivar frecuencia de guardia", es["CtlToggleGuard"]);
        Assert.AreEqual("Mando Xbox", es["XboxDevice"]);
        Assert.AreEqual("Ctrl", es["KeyCtrl"]);
        Assert.AreEqual("Alt", es["KeyAlt"]);
        Assert.AreEqual("Mayús", es["KeyShift"]);

        foreach (var key in es.Keys.Where(k => k.StartsWith("Ctl") || k.StartsWith("Key") || k == "XboxDevice"))
            Assert.IsFalse(Regex.IsMatch(es[key], @"(Guard|Toggle|Up|Down|Set|Clear|Device|Button|None)"),
                $"{key}: queda inglés en \"{es[key]}\"");
    }
}
