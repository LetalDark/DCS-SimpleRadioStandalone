using System;
using System.IO;
using System.Runtime.CompilerServices;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Network.DCS.Models.DCSState;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

// SC-Radio: al apagar la radio seleccionada, la seleccion pasa sola a la radio encendida contigua (circular, con empate la
// siguiente, nunca el intercom); si se estaba hablando, la transmision se corta hasta soltar y volver a pulsar el PTT.
[TestClass]
public class ScRadioSelectAfterOffTests
{
    // intercom + n radios reales; "on" lista las encendidas (las demas, apagadas)
    private static DCSRadio[] Radios(int n, params int[] on)
    {
        var radios = new DCSRadio[n + 1];
        radios[0] = new DCSRadio { modulation = Modulation.INTERCOM };
        for (var i = 1; i <= n; i++)
            radios[i] = new DCSRadio { modulation = Modulation.AM, scRadioOff = Array.IndexOf(on, i) < 0 };
        return radios;
    }

    [TestMethod]
    public void Turning_off_one_moves_to_the_next_when_both_neighbours_are_equally_close()
    {
        // apagar 1 con 2 encendida -> 2
        Assert.AreEqual(2, ScRadioPower.NextSelectionAfterOff(1, Radios(4, 2)));
        // apagar 3 con 2 y 4 encendidas -> 4 (empate: la siguiente)
        Assert.AreEqual(4, ScRadioPower.NextSelectionAfterOff(3, Radios(5, 2, 4)));
    }

    [TestMethod]
    public void The_nearest_on_radio_wins_on_either_side()
    {
        // 3 apagada, 1 y 5 encendidas: la 1 esta a 2 pasos, la 5 a 2: empate -> la siguiente (5)
        Assert.AreEqual(5, ScRadioPower.NextSelectionAfterOff(3, Radios(5, 1, 5)));
        // 4 apagada, 1 y 3 encendidas: la 3 esta a 1 paso
        Assert.AreEqual(3, ScRadioPower.NextSelectionAfterOff(4, Radios(5, 1, 3)));
        // 2 apagada, 1 a un paso y 5 a dos: gana la 1
        Assert.AreEqual(1, ScRadioPower.NextSelectionAfterOff(2, Radios(5, 1, 5)));
    }

    [TestMethod]
    public void The_order_wraps_around_the_panel_in_both_directions()
    {
        // desde la ultima, la siguiente es la primera
        Assert.AreEqual(1, ScRadioPower.NextSelectionAfterOff(5, Radios(5, 1)));
        // desde la primera, la anterior es la ultima (a un paso por la vuelta, la 3 esta a dos)
        Assert.AreEqual(5, ScRadioPower.NextSelectionAfterOff(1, Radios(5, 3, 5)));
        // empate a dos pasos pasando por la vuelta: apagar 6 con 2 (siguiente, por la vuelta) y 4 (anterior): gana la 2
        Assert.AreEqual(2, ScRadioPower.NextSelectionAfterOff(6, Radios(6, 2, 4)));
    }

    [TestMethod]
    public void Radios_that_do_not_exist_are_not_part_of_the_ring()
    {
        var radios = Radios(5, 5);
        radios[3].modulation = Modulation.DISABLED; // no existe: no cuenta como paso
        radios[4].modulation = Modulation.DISABLED;
        // el panel es 1, 2, 5: apagar 2 -> la siguiente es la 5 y la anterior la 1 (empate: la siguiente)
        radios[1].scRadioOff = false;
        radios[2].scRadioOff = true;
        Assert.AreEqual(5, ScRadioPower.NextSelectionAfterOff(2, radios));
    }

    [TestMethod]
    public void It_never_returns_the_intercom_and_gives_nothing_when_no_radio_is_on()
    {
        var radios = Radios(3, 2);
        Assert.AreEqual(2, ScRadioPower.NextSelectionAfterOff(1, radios));
        Assert.AreEqual(2, ScRadioPower.NextSelectionAfterOff(3, radios));

        // sin ninguna radio real encendida: no hay a donde saltar (y el intercom no se ofrece)
        Assert.AreEqual(-1, ScRadioPower.NextSelectionAfterOff(1, Radios(3)));
        Assert.AreEqual(-1, ScRadioPower.NextSelectionAfterOff(0, Radios(3, 1, 2, 3)));
        Assert.AreEqual(-1, ScRadioPower.NextSelectionAfterOff(1, null));
        Assert.AreEqual(-1, ScRadioPower.NextSelectionAfterOff(9, Radios(3, 1)));
    }

    [TestMethod]
    public void The_new_selection_is_one_the_radio_memory_can_remember()
    {
        var radios = Radios(4, 3);
        radios[1].scRadioOff = true;
        var next = ScRadioPower.NextSelectionAfterOff(1, Radios(4, 3));
        Assert.AreEqual(3, next);
        Assert.IsTrue(ScRadioRadioMemory.CanRememberSelection(next, radios.Length, i => (int)radios[i].modulation));
    }

    // ---------------------------------------------------------------- corte del PTT

    [TestMethod]
    public void The_cut_needs_the_ptt_to_be_held_and_ends_when_it_is_released()
    {
        var cut = new ScRadioPttCut();

        // sin PTT pulsado no hay corte: la siguiente pulsacion habla normal
        cut.CutIfTransmitting();
        Assert.IsFalse(cut.IsCut);

        // hablando: el salto corta, y sigue cortado mientras se mantiene el PTT
        cut.SetPttHeld(true);
        cut.CutIfTransmitting();
        Assert.IsTrue(cut.IsCut);
        cut.SetPttHeld(true);
        Assert.IsTrue(cut.IsCut);

        // soltar y volver a pulsar: habla por la radio nueva
        cut.SetPttHeld(false);
        Assert.IsFalse(cut.IsCut);
        cut.SetPttHeld(true);
        Assert.IsFalse(cut.IsCut);
    }

    // ---------------------------------------------------------------- cableado del codigo real

    [TestMethod]
    public void The_real_code_jumps_only_for_the_selected_radio_and_cuts_the_ptt()
    {
        var helper = File.ReadAllText(Repo("DCS-SR-Client/Utils/RadioHelper.cs"));
        var power = Between(helper, "public static bool ScRadioTogglePower(int radioId)", "public static bool ScRadioToggleSelectedPower");

        // solo al apagar y solo si era la seleccionada; despues de soltar la fijada (el salto no pasa por SelectRadio)
        StringAssert.Contains(power, "if (radio.scRadioOff && info.IsCurrent() && info.selected == radioId)");
        StringAssert.Contains(power, "ScRadioPower.NextSelectionAfterOff(radioId, info.radios)");
        StringAssert.Contains(power, "info.selected = (short)next;");
        StringAssert.Contains(power, "ScRadioPttCut.Instance.CutIfTransmitting();");
        Assert.IsFalse(power.Contains("SelectRadio("), "el salto no puede rechazarlo la fijada");
        Assert.IsTrue(power.IndexOf("ReleaseIfOff", StringComparison.Ordinal) < power.IndexOf("NextSelectionAfterOff", StringComparison.Ordinal));
        Assert.IsTrue(power.IndexOf("if (next > 0)", StringComparison.Ordinal) > 0, "nunca al intercom ni a -1");

        // elegir con teclas una apagada sigue igual: SelectRadio no mira la apagada
        var select = Between(helper, "private static bool SelectRadio(int radioId, bool notify)", "public static DCSRadio GetRadio");
        Assert.IsFalse(select.Contains("scRadioOff"));
        Assert.IsFalse(select.Contains("NextSelectionAfterOff"));

        var audio = File.ReadAllText(Repo("DCS-SR-Client/Audio/Managers/UDPClientAudioProcessor.cs"));
        StringAssert.Contains(audio, "ScRadioPttCut.Instance.SetPttHeld(ptt);");
        StringAssert.Contains(audio, "if (ScRadioPttCut.Instance.IsCut)");
        var pressed = Between(audio, "private List<DCSRadio> PTTPressed(out int sendingOn, bool voice)", "//TODO add support for HotMic");
        StringAssert.Contains(pressed, "ScRadioPower.FilterTransmitting");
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
