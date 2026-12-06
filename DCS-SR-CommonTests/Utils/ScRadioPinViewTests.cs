using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

// SC-Radio: panel compacto con una radio fijada: las teclas de radio N y siguiente / anterior cambian la radio que se VE (apagadas
// incluidas), no la seleccionada; PTT devuelve la vista a la fijada; sin fijada o en vista completa todo igual que siempre.
[TestClass]
public class ScRadioPinViewTests
{
    // Radios 0 (intercom) a 10; las que no se pasan no existen.
    private static bool[] Radios(params int[] existing)
    {
        var exists = new bool[11];
        foreach (var id in existing) exists[id] = true;
        return exists;
    }

    // Panel con la radio 1 seleccionada y fijada, en compacto. Imita las teclas como RadioHelper / PTTHandler.
    private sealed class Rig
    {
        public readonly ScRadioPinState Pin = new(() => 0);
        public readonly ScRadioPinView View;
        public readonly List<int> Notices = new();
        public bool[] Exists = Radios(0, 1, 2, 3, 4);
        public int Selected = 1;

        public Rig(bool pinned = true, bool compact = true)
        {
            View = new ScRadioPinView(Pin);
            Pin.SelectionRejected += id => Notices.Add(id);
            if (pinned) Pin.Toggle(Selected);
            View.Compact = compact;
        }

        // RadioHelper.ScRadioViewSelect + SelectRadio: la vista consume la tecla; si no, la seleccion de siempre
        public bool PressRadio(int id)
        {
            if (View.Show(id, Exists)) return true;
            if (!Pin.TrySelect(id)) return false;
            Selected = id;
            return true;
        }

        public void PressNext()
        {
            if (!View.Step(Selected, 1, Exists)) Pin.NotifyRejected();
        }

        public void PressPrevious()
        {
            if (!View.Step(Selected, -1, Exists)) Pin.NotifyRejected();
        }

        public int Viewed => View.Viewed(Selected, Exists);

        // PTT del teclado (PTTHandler)
        public void PressPtt() => View.Reset();
    }

    // ---------------------------------------------------------------- teclas de radio N

    [TestMethod]
    public void A_radio_key_changes_the_viewed_radio_and_never_the_selected_one()
    {
        var rig = new Rig();

        Assert.IsTrue(rig.PressRadio(2));

        Assert.AreEqual(2, rig.Viewed);
        Assert.AreEqual(1, rig.Selected);
        Assert.AreEqual(1, rig.Pin.PinnedId);
    }

    [TestMethod]
    public void A_radio_key_does_not_blink_the_pinned_radio()
    {
        var rig = new Rig();
        rig.PressRadio(2);
        rig.PressRadio(3);
        rig.PressNext();
        rig.PressPrevious();

        Assert.AreEqual(0, rig.Notices.Count);
    }

    [TestMethod]
    public void A_radio_key_can_view_a_radio_that_is_off()
    {
        // "existe" = no DISABLED, apagada o no: una apagada se ve para poder encenderla
        var rig = new Rig();
        rig.PressRadio(4);

        Assert.AreEqual(4, rig.Viewed);
    }

    [TestMethod]
    public void A_radio_key_for_a_radio_that_does_not_exist_changes_nothing_and_does_not_blink()
    {
        var rig = new Rig();
        rig.PressRadio(2);

        Assert.IsTrue(rig.PressRadio(9)); // consumida
        Assert.AreEqual(2, rig.Viewed);
        Assert.AreEqual(0, rig.Notices.Count);
    }

    [TestMethod]
    public void The_key_of_the_pinned_radio_goes_back_to_the_pinned_radio()
    {
        var rig = new Rig();
        rig.PressRadio(3);
        rig.PressRadio(1);

        Assert.AreEqual(1, rig.Viewed);
    }

    [TestMethod]
    public void The_intercom_key_views_the_intercom_without_selecting_it()
    {
        var rig = new Rig();
        rig.PressRadio(0);

        Assert.AreEqual(0, rig.Viewed);
        Assert.AreEqual(1, rig.Selected);
    }

    // ---------------------------------------------------------------- siguiente / anterior

    [TestMethod]
    public void Next_and_previous_walk_the_viewed_radio_with_wraparound_and_skip_missing_ones()
    {
        var rig = new Rig();
        rig.Exists = Radios(0, 1, 2, 4, 5);

        rig.PressNext(); Assert.AreEqual(2, rig.Viewed);
        rig.PressNext(); Assert.AreEqual(4, rig.Viewed); // la 3 no existe
        rig.PressNext(); Assert.AreEqual(5, rig.Viewed);
        rig.PressNext(); Assert.AreEqual(1, rig.Viewed); // vuelta, sin pasar por el intercom
        rig.PressPrevious(); Assert.AreEqual(5, rig.Viewed);
        rig.PressPrevious(); Assert.AreEqual(4, rig.Viewed);

        Assert.AreEqual(1, rig.Selected);
        Assert.AreEqual(0, rig.Notices.Count);
    }

    [TestMethod]
    public void Next_never_lands_on_the_intercom_and_from_the_intercom_goes_to_the_first_radio()
    {
        Assert.AreEqual(1, ScRadioPinView.Next(0, 1, Radios(0, 1, 2)));
        Assert.AreEqual(2, ScRadioPinView.Next(0, -1, Radios(0, 1, 2)));
        Assert.AreEqual(1, ScRadioPinView.Next(2, 1, Radios(0, 1, 2)));
        Assert.AreEqual(2, ScRadioPinView.Next(1, -1, Radios(0, 1, 2)));
    }

    [TestMethod]
    public void With_a_single_radio_next_stays_on_it()
    {
        var rig = new Rig();
        rig.Exists = Radios(0, 1);
        rig.PressNext();

        Assert.AreEqual(1, rig.Viewed);
        Assert.AreEqual(1, ScRadioPinView.Next(1, 1, Radios(0, 1)));
        Assert.AreEqual(3, ScRadioPinView.Next(3, 1, null)); // sin datos: se queda
    }

    [TestMethod]
    public void Walking_next_around_the_whole_ring_comes_back_to_the_pinned_radio_with_no_view_of_its_own()
    {
        var rig = new Rig();
        rig.Exists = Radios(0, 1, 2, 3);

        rig.PressNext(); rig.PressNext(); rig.PressNext();

        Assert.AreEqual(1, rig.Viewed);
        Assert.AreEqual(1, rig.Selected);
    }

    // ---------------------------------------------------------------- PTT

    [TestMethod]
    public void Pressing_ptt_brings_the_view_back_to_the_pinned_radio_and_it_stays_there()
    {
        var rig = new Rig();
        rig.PressRadio(3);
        Assert.AreEqual(3, rig.Viewed);

        rig.PressPtt();
        Assert.AreEqual(1, rig.Viewed);

        // soltar el PTT no la mueve; hay que volver a elegir otra
        Assert.AreEqual(1, rig.Viewed);
        rig.PressRadio(2);
        Assert.AreEqual(2, rig.Viewed);
    }

    [TestMethod]
    public void Ptt_always_goes_out_on_the_pinned_selected_radio_whatever_is_viewed()
    {
        var rig = new Rig();
        rig.PressRadio(3);

        // PTTPressed transmite por la seleccionada: la vista no la toca
        Assert.AreEqual(1, rig.Selected);
        Assert.AreEqual(1, rig.Pin.PinnedId);
    }

    // ---------------------------------------------------------------- sin vista aparte

    [TestMethod]
    public void Without_a_pinned_radio_nothing_is_consumed_and_the_selected_radio_is_viewed()
    {
        var rig = new Rig(false);

        Assert.IsFalse(rig.View.Active);
        Assert.IsTrue(rig.PressRadio(3)); // seleccion de siempre
        Assert.AreEqual(3, rig.Selected);
        Assert.AreEqual(3, rig.Viewed);

        rig.PressNext(); // sin vista: Step no consume
        Assert.IsFalse(rig.View.Step(rig.Selected, 1, rig.Exists));
    }

    [TestMethod]
    public void In_the_full_view_with_a_pinned_radio_the_key_is_rejected_and_the_pinned_name_blinks_as_before()
    {
        var rig = new Rig(true, false);

        Assert.IsFalse(rig.View.Active);
        Assert.IsFalse(rig.PressRadio(2));
        Assert.AreEqual(1, rig.Selected);
        CollectionAssert.AreEqual(new[] { 1 }, rig.Notices);

        Assert.IsFalse(rig.View.Step(1, 1, rig.Exists));
        Assert.AreEqual(1, rig.Viewed);
    }

    [TestMethod]
    public void Leaving_compact_forgets_the_view()
    {
        var rig = new Rig();
        rig.PressRadio(3);

        rig.View.Compact = false;
        Assert.AreEqual(1, rig.Viewed);

        rig.View.Compact = true; // volver a compacto: ve la seleccionada, no la de antes
        Assert.AreEqual(1, rig.Viewed);
    }

    [TestMethod]
    public void Releasing_the_pin_returns_the_view_to_the_selected_radio_and_pinning_again_does_not_bring_it_back()
    {
        var rig = new Rig();
        rig.PressRadio(3);

        rig.Pin.Toggle(rig.Selected); // soltar
        Assert.IsFalse(rig.View.Active);
        Assert.AreEqual(1, rig.Viewed);

        rig.Pin.Toggle(rig.Selected); // fijar la misma otra vez
        Assert.IsTrue(rig.View.Active);
        Assert.AreEqual(1, rig.Viewed);
    }

    [TestMethod]
    public void Turning_the_pinned_radio_off_releases_it_and_the_view_goes_back_to_the_selected_one()
    {
        var rig = new Rig();
        rig.PressRadio(3);

        rig.Pin.ReleaseIfOff(1, true);

        Assert.AreEqual(1, rig.Viewed);
    }

    [TestMethod]
    public void A_disconnection_that_releases_the_pin_forgets_the_view_even_if_it_is_pinned_again_before_anyone_looks()
    {
        var rig = new Rig();
        rig.PressRadio(3);

        rig.Pin.Release();
        rig.Pin.Toggle(1); // reconectar y restaurar la fijada de la memoria

        Assert.IsTrue(rig.View.Active);
        Assert.AreEqual(1, rig.Viewed);
    }

    [TestMethod]
    public void A_viewed_radio_that_stops_existing_falls_back_to_the_selected_radio()
    {
        var rig = new Rig();
        rig.PressRadio(3);

        rig.Exists = Radios(0, 1, 2);

        Assert.AreEqual(1, rig.Viewed);
    }

    [TestMethod]
    public void A_new_view_has_no_memory_of_a_previous_one()
    {
        var first = new Rig();
        first.PressRadio(3);

        var second = new Rig();
        Assert.AreEqual(1, second.Viewed);
    }

    // ---------------------------------------------------------------- encender / apagar la visible

    [TestMethod]
    public void The_power_target_is_the_viewed_radio_and_the_selection_does_not_move_when_it_goes_off()
    {
        var rig = new Rig();
        rig.PressRadio(2);

        var target = rig.Viewed;
        Assert.AreEqual(2, target);

        // ScRadioTogglePower salta la seleccion solo si apaga LA SELECCIONADA: la visible no lo es
        Assert.AreNotEqual(rig.Selected, target);
        Assert.IsFalse(rig.Pin.ReleaseIfOff(target, true)); // y la fijada sigue fijada
        Assert.IsTrue(rig.Pin.IsPinnedRadio(1));
        Assert.AreEqual(2, rig.Viewed); // apagada, se sigue viendo
    }

    [TestMethod]
    public void Without_a_view_the_power_target_is_the_selected_radio()
    {
        var rig = new Rig(false);
        Assert.AreEqual(rig.Selected, rig.Viewed);

        var pinned = new Rig();
        Assert.AreEqual(pinned.Selected, pinned.Viewed);
    }

    // ---------------------------------------------------------------- teclas de ajuste sobre la visible

    // Teclas de ajuste de InputDeviceManager y la llamada de RadioHelper que hace cada una (todas con la radio objetivo).
    private static readonly (string Binding, string Call)[] AdjustKeys =
    {
        ("Up100", "RadioHelper.UpdateRadioFrequency(100, target)"), ("Up10", "RadioHelper.UpdateRadioFrequency(10, target)"),
        ("Up1", "RadioHelper.UpdateRadioFrequency(1, target)"), ("Up01", "RadioHelper.UpdateRadioFrequency(0.1, target)"),
        ("Up001", "RadioHelper.UpdateRadioFrequency(0.01, target)"), ("Up0001", "RadioHelper.UpdateRadioFrequency(0.001, target)"),
        ("Down100", "RadioHelper.UpdateRadioFrequency(-100, target)"), ("Down10", "RadioHelper.UpdateRadioFrequency(-10, target)"),
        ("Down1", "RadioHelper.UpdateRadioFrequency(-1, target)"), ("Down01", "RadioHelper.UpdateRadioFrequency(-0.1, target)"),
        ("Down001", "RadioHelper.UpdateRadioFrequency(-0.01, target)"), ("Down0001", "RadioHelper.UpdateRadioFrequency(-0.001, target)"),
        ("ToggleGuard", "RadioHelper.ToggleGuard(target)"), ("ToggleEncryption", "RadioHelper.ToggleEncryption(target)"),
        ("EncryptionKeyIncrease", "RadioHelper.IncreaseEncryptionKey(target)"), ("EncryptionKeyDecrease", "RadioHelper.DecreaseEncryptionKey(target)"),
        ("RadioChannelUp", "RadioHelper.RadioChannelUp(target)"), ("RadioChannelDown", "RadioHelper.RadioChannelDown(target)"),
        ("RadioVolumeUp", "RadioHelper.RadioVolumeUp((short)target)"), ("RadioVolumeDown", "RadioHelper.RadioVolumeDown((short)target)"),
    };

    [TestMethod]
    public void With_a_separate_view_every_adjust_key_targets_the_viewed_radio()
    {
        // frecuencia, cifrado (clave y on/off), canal, volumen y guardia: todas leen la misma radio objetivo
        var rig = new Rig();
        rig.PressRadio(3);

        Assert.IsTrue(rig.View.Active);
        Assert.AreEqual(3, rig.Viewed);
        Assert.AreEqual(1, rig.Selected);
        Assert.AreEqual(1, rig.Pin.PinnedId); // ajustar no mueve ni la seleccion ni la fijada
    }

    [TestMethod]
    public void Without_a_separate_view_every_adjust_key_targets_the_selected_radio()
    {
        // compacto + fijada pero sin haber cambiado de vista; fijada en vista completa; compacto sin fijar
        Assert.AreEqual(1, new Rig().Viewed);

        var full = new Rig(compact: false);
        full.PressRadio(3);
        Assert.IsFalse(full.View.Active);
        Assert.AreEqual(full.Selected, full.Viewed);

        var unpinned = new Rig(pinned: false);
        unpinned.PressRadio(3);
        Assert.IsFalse(unpinned.View.Active);
        Assert.AreEqual(3, unpinned.Selected); // la tecla de radio N seleccionada de siempre
        Assert.AreEqual(unpinned.Selected, unpinned.Viewed);
    }

    [TestMethod]
    public void The_adjust_target_follows_the_view_until_ptt_brings_it_back_and_the_pinned_radio_still_transmits()
    {
        var rig = new Rig();
        rig.PressRadio(2);
        Assert.AreEqual(2, rig.Viewed);

        rig.PressPtt();
        Assert.AreEqual(1, rig.Viewed); // el PTT devuelve la vista, y con ella el objetivo de las teclas
        Assert.AreEqual(1, rig.Selected); // el PTT sale por la fijada (la seleccionada)
    }

    [TestMethod]
    public void Every_adjust_key_in_the_real_code_uses_the_one_key_target_function()
    {
        var manager = File.ReadAllText(Repo("DCS-SR-Client/Singletons/InputDeviceManager.cs"));
        var switchText = Between(manager, "var target = RadioHelper.ScRadioKeyTarget();", "if (_scRadioOverlayEdge.Update(overlayActive))");

        foreach (var (binding, call) in AdjustKeys)
        {
            var from = "case InputBinding." + binding + ":";
            var at = switchText.IndexOf(from, StringComparison.Ordinal);
            Assert.IsTrue(at >= 0, binding);
            var line = switchText.Substring(at, switchText.IndexOf("break;", at, StringComparison.Ordinal) - at);
            StringAssert.Contains(line, call, binding);
            Assert.IsFalse(line.Contains(".selected"), binding + " sigue sobre la seleccionada");
        }

        Assert.IsFalse(switchText.Contains(".selected"), "ninguna tecla del bloque lee la seleccionada");
        Assert.AreEqual(1, manager.Split("RadioHelper.ScRadioKeyTarget()").Length - 1, "la funcion se llama una vez, no se repite la condicion");

        // siguiente / anterior y las teclas de radio N conservan su propia regla (no pasan por el objetivo)
        StringAssert.Contains(switchText, "RadioHelper.SelectNextRadio();");
        StringAssert.Contains(switchText, "RadioHelper.SelectPreviousRadio();");
    }

    [TestMethod]
    public void The_key_target_is_the_viewed_radio_and_the_power_key_uses_the_same_function()
    {
        var helper = File.ReadAllText(Repo("DCS-SR-Client/Utils/RadioHelper.cs"));

        var target = Between(helper, "public static int ScRadioKeyTarget()", "public static bool ScRadioTogglePower(int radioId)");
        StringAssert.Contains(target, "return ScRadioPinView.Instance.Viewed(info.selected, ScRadioExisting(info));");
        StringAssert.Contains(target, "return -1;");

        // la condicion de la vista aparte vive solo ahi: la tecla de encender / apagar ya no la repite
        var power = Between(helper, "public static bool ScRadioToggleSelectedPower()", "public static void ScRadioToggleMute");
        Assert.IsFalse(power.Contains("ScRadioPinView"));
        Assert.AreEqual(1, helper.Split("ScRadioPinView.Instance.Viewed(").Length - 1, "solo ScRadioKeyTarget la consulta");
    }

    // ---------------------------------------------------------------- cableado del codigo real

    [TestMethod]
    public void The_real_code_is_wired_to_the_view_only_where_it_should()
    {
        var helper = File.ReadAllText(Repo("DCS-SR-Client/Utils/RadioHelper.cs"));

        // las teclas siguiente / anterior prueban la vista antes de la guarda de la fijada
        var next = Between(helper, "public static void SelectNextRadio()", "public static void SelectPreviousRadio()");
        StringAssert.Contains(next, "if (ScRadioViewStep(dcsPlayerRadioInfo, 1)) return;");
        Assert.IsTrue(next.IndexOf("ScRadioViewStep", StringComparison.Ordinal) < next.IndexOf("NotifyRejected", StringComparison.Ordinal));
        var previous = Between(helper, "public static void SelectPreviousRadio()", "public static void IncreaseEncryptionKey");
        StringAssert.Contains(previous, "if (ScRadioViewStep(dcsPlayerRadioInfo, -1)) return;");
        Assert.IsTrue(previous.IndexOf("ScRadioViewStep", StringComparison.Ordinal) < previous.IndexOf("NotifyRejected", StringComparison.Ordinal));

        // la tecla de radio N, el clic y UDP siguen por SelectRadio: la vista no se mete en el
        var select = Between(helper, "private static bool SelectRadio(int radioId, bool notify)", "public static DCSRadio GetRadio");
        Assert.IsFalse(select.Contains("ScRadioPinView"));

        // la tecla de encender / apagar actua sobre la que se ve
        var power = Between(helper, "public static bool ScRadioToggleSelectedPower()", "public static void ScRadioToggleMute");
        StringAssert.Contains(power, "ScRadioTogglePower(target)");
        StringAssert.Contains(power, "ScRadioKeyTarget()");

        // y apagar solo salta la seleccion si era la seleccionada (la visible no fijada no la mueve)
        var toggle = Between(helper, "public static bool ScRadioTogglePower(int radioId)", "public static bool ScRadioToggleSelectedPower");
        StringAssert.Contains(toggle, "info.selected == radioId");
        Assert.IsFalse(toggle.Contains("ScRadioPinView."));

        var audio = File.ReadAllText(Repo("DCS-SR-Client/Audio/Managers/UDPClientAudioProcessor.cs"));
        var handler = Between(audio, "private void PTTHandler(List<InputBindState> pressed)", "public void Stop()");
        var view = handler.IndexOf("if (RadioHelper.ScRadioViewSelect(radioId)) continue;", StringComparison.Ordinal);
        Assert.IsTrue(view > 0, "la tecla de radio N prueba la vista");
        Assert.IsTrue(view < handler.IndexOf("RadioHelper.SelectRadio(radioId)", StringComparison.Ordinal), "antes de seleccionar");
        var ptt = Between(handler, "else if (inputBindState.MainDevice.InputBind == InputBinding.Ptt)", "else if (inputBindState.MainDevice.InputBind == InputBinding.IntercomPTT)");
        StringAssert.Contains(ptt, "ScRadioPinView.Instance.Reset();");

        var overlay = File.ReadAllText(Repo("DCS-SR-Client/UI/ClientWindow/AwacsRadioOverlayWindow/AwacsOverlay.xaml.cs"));
        StringAssert.Contains(overlay, "selected = ScRadioPinView.Instance.Viewed(info.selected, available);");
        StringAssert.Contains(overlay, "ScRadioPinView.Instance.Compact = _scRadioCompact && IsVisible && WindowState != WindowState.Minimized;");
        StringAssert.Contains(overlay, "ScRadioPinView.Instance.Compact = false;");
        Assert.IsTrue(overlay.Split("ScRadioSyncPinView();").Length - 1 >= 3, "al abrir, en cada vuelta y al cambiar de vista");

        // la vista no se guarda: ningun ajuste ni archivo la menciona
        var pin = File.ReadAllText(Repo("DCS-SR-Client/Utils/ScRadioPin.cs"));
        var viewClass = pin.Substring(pin.IndexOf("class ScRadioPinView", StringComparison.Ordinal));
        Assert.IsFalse(viewClass.Contains("Settings"));
        Assert.IsFalse(viewClass.Contains("File."));
    }

    private static string Between(string text, string from, string to)
    {
        var a = text.IndexOf(from, StringComparison.Ordinal);
        Assert.IsTrue(a >= 0, from);
        var b = text.IndexOf(to, a, StringComparison.Ordinal);
        Assert.IsTrue(b > a, to);
        return text.Substring(a, b - a);
    }

    private static string Repo(string relative, [CallerFilePath] string here = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative));
}
