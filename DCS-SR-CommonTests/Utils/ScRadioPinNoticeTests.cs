using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Network.DCS.Models.DCSState;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

// SC-Radio: con una radio fijada, una seleccion rechazada avisa (parpadeo del nombre de la fijada), y apagar la fijada la suelta.
[TestClass]
public class ScRadioPinNoticeTests
{
    // Estado fijado con reloj de mano y un contador de avisos.
    private sealed class Rig
    {
        public long Now;
        public readonly List<int> Notices = new();
        public readonly ScRadioPinState Pin;

        public Rig()
        {
            Pin = new ScRadioPinState(() => Now);
            Pin.SelectionRejected += id => Notices.Add(id);
        }
    }

    // ---------------------------------------------------------------- aviso al rechazar

    [TestMethod]
    public void A_rejected_selection_raises_the_notice_with_the_pinned_radio()
    {
        var rig = new Rig();
        rig.Pin.Toggle(4);

        Assert.IsFalse(rig.Pin.TrySelect(7));

        CollectionAssert.AreEqual(new[] { 4 }, rig.Notices);
        Assert.IsTrue(rig.Pin.IsPinnedRadio(4)); // sigue fijada
    }

    [TestMethod]
    public void Every_kind_of_selection_is_rejected_with_a_notice_the_intercom_included()
    {
        // tecla de radio N, clic en el panel, intercom: todas pasan por TrySelect
        for (var id = 0; id <= 10; id++)
        {
            if (id == 4) continue;

            var rig = new Rig();
            rig.Pin.Toggle(4);
            Assert.IsFalse(rig.Pin.TrySelect(id), "radio " + id);
            CollectionAssert.AreEqual(new[] { 4 }, rig.Notices, "radio " + id);
        }
    }

    [TestMethod]
    public void The_pinned_intercom_is_the_one_that_blinks()
    {
        var rig = new Rig();
        rig.Pin.Toggle(0);

        Assert.IsFalse(rig.Pin.TrySelect(3));

        CollectionAssert.AreEqual(new[] { 0 }, rig.Notices);
    }

    [TestMethod]
    public void No_notice_when_the_selection_is_allowed()
    {
        var rig = new Rig();

        Assert.IsTrue(rig.Pin.TrySelect(3)); // nada fijado

        rig.Pin.Toggle(3);
        rig.Now += 5000;
        Assert.IsTrue(rig.Pin.TrySelect(3)); // la propia fijada: no cambia nada

        rig.Pin.Toggle(3); // suelta
        Assert.IsTrue(rig.Pin.TrySelect(6));

        Assert.AreEqual(0, rig.Notices.Count);
    }

    [TestMethod]
    public void Next_and_previous_notify_once_and_only_when_a_radio_is_pinned()
    {
        var rig = new Rig();
        rig.Pin.NotifyRejected(); // sin fijada: nada
        Assert.AreEqual(0, rig.Notices.Count);

        rig.Pin.Toggle(2);
        rig.Pin.NotifyRejected();
        CollectionAssert.AreEqual(new[] { 2 }, rig.Notices);
    }

    [TestMethod]
    public void A_key_held_down_blinks_once_and_a_new_press_blinks_again()
    {
        var rig = new Rig();
        rig.Pin.Toggle(4);

        // el sondeo de teclas repite cada ~40 ms mientras se mantiene
        for (var i = 0; i < 50; i++)
        {
            rig.Pin.TrySelect(7);
            rig.Now += 40;
        }

        Assert.AreEqual(1, rig.Notices.Count, "mantener la tecla (2 s) es una sola pulsacion");

        rig.Now += 500; // se suelta y se vuelve a pulsar
        rig.Pin.TrySelect(7);
        Assert.AreEqual(2, rig.Notices.Count);
    }

    [TestMethod]
    public void A_notice_from_a_released_pin_is_not_raised()
    {
        var rig = new Rig();
        rig.Pin.Toggle(4);
        rig.Pin.Toggle(4); // suelta

        rig.Pin.NotifyRejected();

        Assert.AreEqual(0, rig.Notices.Count);
    }

    // ---------------------------------------------------------------- calendario del parpadeo

    [TestMethod]
    public void The_blink_is_two_flashes_in_about_nine_tenths_of_a_second()
    {
        var steps = ScRadioPinBlink.Steps();

        Assert.AreEqual(2, ScRadioPinBlink.Blinks);
        Assert.AreEqual(900, ScRadioPinBlink.TotalMs);
        CollectionAssert.AreEqual(
            new[] { (0, true), (225, false), (450, true), (675, false) },
            steps.ToArray());
        Assert.AreEqual(2, steps.Count(s => s.On));
        Assert.IsFalse(steps.Last().On, "acaba apagado");
    }

    // ---------------------------------------------------------------- apagar la fijada la suelta

    [TestMethod]
    public void Switching_off_the_pinned_radio_releases_it()
    {
        var pin = new ScRadioPinState();
        pin.Toggle(3);

        Assert.IsTrue(pin.ReleaseIfOff(3, true));

        Assert.IsFalse(pin.IsPinned);
        Assert.IsTrue(pin.AllowsSelect(5)); // y se puede elegir otra
    }

    [TestMethod]
    public void Switching_off_or_on_another_radio_keeps_the_pin()
    {
        var pin = new ScRadioPinState();
        pin.Toggle(3);

        Assert.IsFalse(pin.ReleaseIfOff(5, true));  // otra radio apagada
        Assert.IsFalse(pin.ReleaseIfOff(3, false)); // la fijada encendida (se enciende)
        Assert.IsFalse(pin.ReleaseIfOff(-1, true));
        Assert.IsTrue(pin.IsPinnedRadio(3));

        pin.Release();
        Assert.IsFalse(pin.ReleaseIfOff(3, true)); // sin fijada no hace nada
    }

    // La orden del boton / tecla sobre radios reales: apagar la fijada la deja seleccionada, apagada y suelta.
    [TestMethod]
    public void The_power_toggle_on_the_pinned_radio_leaves_it_selected_off_and_released()
    {
        var radios = new[]
        {
            new DCSRadio { modulation = Modulation.INTERCOM },
            new DCSRadio { modulation = Modulation.AM },
            new DCSRadio { modulation = Modulation.FM },
            new DCSRadio { modulation = Modulation.AM }
        };
        var pin = new ScRadioPinState();
        var selected = 2;
        pin.Toggle(selected);

        // lo mismo que RadioHelper.ScRadioTogglePower(2)
        Assert.IsTrue(ScRadioPower.CanToggle(radios[2].scRadioOff, 2, radios[2].modulation, ScRadioPower.CountOn(radios)));
        radios[2].scRadioOff = !radios[2].scRadioOff;
        pin.ReleaseIfOff(2, radios[2].scRadioOff);

        Assert.IsTrue(radios[2].scRadioOff);
        Assert.AreEqual(2, selected);
        Assert.IsFalse(pin.IsPinned);

        // encenderla otra vez no la vuelve a fijar
        radios[2].scRadioOff = false;
        pin.ReleaseIfOff(2, radios[2].scRadioOff);
        Assert.IsFalse(pin.IsPinned);
    }

    // ---------------------------------------------------------------- restaurar la memoria

    private static readonly ScRadioDefinition Def = new("Global", (int)Modulation.FM, 101000000, 101999999, 1, 1);

    private static readonly IReadOnlyList<ScRadioChannel> Channels = new[] { new ScRadioChannel(1, 101000000, "1: Radio") };

    private static ScRadioLiveRadio Live(int index, bool off) =>
        new(index, Def, 101000000, 1, false, 1, 1f, false, 1, 1, Channels, off);

    // Imita ScRadioRadioMemoryRadios en una vuelta de restauracion: RestoreSelection (fija la recordada), RestoreOff (apaga las
    // recordadas apagadas) y ReleasePinIfOff despues de cada una. Devuelve el estado final.
    private static (ScRadioPinState Pin, bool SelectedOff, int Selected) Restore(bool savedPinned, bool savedOff, bool selectionBeforeOff)
    {
        var entry = ScRadioRadioMemory.Capture(Live(3, savedOff), null);
        var file = new ScRadioRadioFile { Selected = 3, Pinned = savedPinned };
        file.Radios.Add(entry);

        var pin = new ScRadioPinState();
        var live = Live(3, false); // las radios arrancan encendidas tras resetearse
        var off = false;
        var selected = 1;

        void RestoreSelection()
        {
            var plan = ScRadioRadioMemory.PlanSelection(file, entry, live, (int)Modulation.INTERCOM, pin.IsPinned);
            if (!plan.Apply) return;
            selected = plan.Selected;
            if (plan.Pin && !pin.IsPinned) pin.Toggle(plan.Selected);
            pin.ReleaseIfOff(3, off);
        }

        void RestoreOff()
        {
            if (ScRadioRadioMemory.PlanOff(entry, live, selected, pin.PinnedId)) off = true;
            pin.ReleaseIfOff(3, off);
        }

        if (selectionBeforeOff)
        {
            RestoreSelection();
            RestoreOff();
        }
        else
        {
            RestoreOff(); // sin conexion todavia: se apaga primero y la seleccionada llega en una vuelta posterior
            RestoreSelection();
        }

        return (pin, off, selected);
    }

    [TestMethod]
    public void Restoring_a_pinned_and_off_radio_leaves_it_selected_off_and_released_in_either_order()
    {
        foreach (var selectionFirst in new[] { true, false })
        {
            var (pin, off, selected) = Restore(savedPinned: true, savedOff: true, selectionFirst);

            Assert.IsFalse(pin.IsPinned, "orden " + selectionFirst);
            Assert.IsTrue(off, "orden " + selectionFirst);
            Assert.AreEqual(3, selected, "orden " + selectionFirst);
        }
    }

    [TestMethod]
    public void Restoring_a_pinned_radio_that_is_on_keeps_it_pinned()
    {
        foreach (var selectionFirst in new[] { true, false })
        {
            var (pin, off, selected) = Restore(savedPinned: true, savedOff: false, selectionFirst);

            Assert.IsTrue(pin.IsPinnedRadio(3), "orden " + selectionFirst);
            Assert.IsFalse(off, "orden " + selectionFirst);
            Assert.AreEqual(3, selected, "orden " + selectionFirst);
        }
    }

    [TestMethod]
    public void Restoring_an_unpinned_off_radio_stays_unpinned()
    {
        var (pin, off, selected) = Restore(savedPinned: false, savedOff: true, true);

        Assert.IsFalse(pin.IsPinned);
        Assert.IsTrue(off);
        Assert.AreEqual(3, selected);
    }

    // ---------------------------------------------------------------- el codigo real (por texto)

    [TestMethod]
    public void The_helper_the_panel_and_the_memory_use_the_pin_rules()
    {
        var helper = File.ReadAllText(Repo("DCS-SR-Client/Utils/RadioHelper.cs"));

        // clic en el panel / tecla de radio N / UDP: SelectRadio avisa; las pruebas de siguiente/anterior no avisan cada vez
        var select = Between(helper, "private static bool SelectRadio(int radioId, bool notify)", "public static DCSRadio GetRadio");
        StringAssert.Contains(select, "ScRadioPinState.Instance.TrySelect(radioId)");
        StringAssert.Contains(helper, "public static bool SelectRadio(int radioId) => SelectRadio(radioId, true);");

        foreach (var (name, next) in new[] { ("SelectNextRadio", "SelectPreviousRadio"), ("SelectPreviousRadio", "IncreaseEncryptionKey") })
        {
            var step = Between(helper, "public static void " + name + "()", "public static void " + next + "(");
            StringAssert.Contains(step, "ScRadioPinState.Instance.NotifyRejected();", name);
            StringAssert.Contains(step, "SelectRadio(i, false)", name);
            Assert.IsFalse(step.Contains("SelectRadio(i))"), name + " no avisa radio por radio");
        }

        // apagar (y solo apagar) la radio fijada la suelta
        var power = Between(helper, "public static bool ScRadioTogglePower(int radioId)", "public static bool ScRadioToggleSelectedPower");
        StringAssert.Contains(power, "radio.scRadioOff = !radio.scRadioOff;");
        StringAssert.Contains(power, "ScRadioPinState.Instance.ReleaseIfOff(radioId, radio.scRadioOff);");
        Assert.IsTrue(power.IndexOf("!radio.scRadioOff", StringComparison.Ordinal) < power.IndexOf("ReleaseIfOff", StringComparison.Ordinal));

        var memory = File.ReadAllText(Repo("DCS-SR-Client/Utils/ScRadioRadioMemoryRadios.cs"));
        StringAssert.Contains(Between(memory, "private void RestoreSelection", "private void RestoreOff"), "ReleasePinIfOff(info);");
        StringAssert.Contains(Between(memory, "private void RestoreOff", "private static void ReleasePinIfOff"), "ReleasePinIfOff(info);");
        StringAssert.Contains(memory, "ScRadioPinState.Instance.ReleaseIfOff(pinned, off);");
    }

    [TestMethod]
    public void Both_kinds_of_card_blink_their_own_label_on_the_ui_thread()
    {
        foreach (var file in new[] { "AwacsRadioControlGroup.xaml.cs", "AwacsIntercomControlGroup.xaml.cs" })
        {
            var code = File.ReadAllText(Repo("DCS-SR-Client/UI/ClientWindow/AwacsRadioOverlayWindow/" + file));

            StringAssert.Contains(code, "SelectionRejected += ScRadioStartPinBlink;", file);
            StringAssert.Contains(code, "SelectionRejected -= ScRadioStartPinBlink;", file);
            StringAssert.Contains(code, "if (pinnedId != RadioId) return;", file);
            StringAssert.Contains(code, "Dispatcher.BeginInvoke", file);
            StringAssert.Contains(code, "ScRadioPinColor.Blink(RadioLabel)", file);
        }

        var intercom = File.ReadAllText(Repo("DCS-SR-Client/UI/ClientWindow/AwacsRadioOverlayWindow/AwacsIntercomControlGroup.xaml.cs"));
        StringAssert.Contains(intercom, "ScRadioPinState.Instance.TrySelect(RadioId)");

        var color = File.ReadAllText(Repo("DCS-SR-Client/UI/ClientWindow/AwacsRadioOverlayWindow/ScRadioPinColor.cs"));
        StringAssert.Contains(color, "BeginAnimation(TextBlock.BackgroundProperty");
        StringAssert.Contains(color, "BeginAnimation(TextBlock.ForegroundProperty");
        StringAssert.Contains(color, "ScRadioPinBlink.Steps()");
        StringAssert.Contains(color, "FillBehavior.Stop"); // al acabar queda como estaba, sin valores locales nuevos
    }

    [TestMethod]
    public void The_pin_comment_no_longer_says_it_is_not_saved()
    {
        var pin = File.ReadAllText(Repo("DCS-SR-Client/Utils/ScRadioPin.cs"));

        Assert.IsFalse(pin.Contains("No se guarda"));
        StringAssert.Contains(pin, "Si se guarda");
    }

    private static string Between(string text, string from, string to)
    {
        var a = text.IndexOf(from, StringComparison.Ordinal);
        Assert.IsTrue(a >= 0, from);
        var b = text.IndexOf(to, a + from.Length, StringComparison.Ordinal);
        Assert.IsTrue(b > a, to);
        return text.Substring(a, b - a);
    }

    private static string Repo(string relative, [CallerFilePath] string here = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative));
}
