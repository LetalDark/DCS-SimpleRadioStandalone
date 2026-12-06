using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Network.DCS.Models.DCSState;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

// SC-Radio: boton ON/OFF de cada radio. Una radio apagada no recibe ni transmite y el servidor la ve como DISABLED; la radio
// local conserva su modulacion. Se prueba con las clases reales de radio del cliente (DCSRadio, DCSPlayerRadioInfo).
[TestClass]
public class ScRadioPowerTests
{
    private const double Freq1 = 251000000;
    private const double Freq2 = 124000000;
    private const uint UnitId = 100000001;

    // intercom (0) y tres radios: 1 en 251 AM, 2 en 124 AM, 3 en 251 AM (misma frecuencia que la 1)
    private static DCSPlayerRadioInfo Info()
    {
        var info = new DCSPlayerRadioInfo { unitId = UnitId, selected = 1 };
        info.radios[0] = new DCSRadio { modulation = Modulation.INTERCOM, name = "Intercom" };
        info.radios[1] = new DCSRadio { modulation = Modulation.AM, freq = Freq1, name = "R1" };
        info.radios[2] = new DCSRadio { modulation = Modulation.AM, freq = Freq2, name = "R2" };
        info.radios[3] = new DCSRadio { modulation = Modulation.AM, freq = Freq1, name = "R3" };
        return info;
    }

    private static DCSRadio Hear(DCSPlayerRadioInfo info, double freq, out int receivedOn)
    {
        var radio = info.CanHearTransmission(freq, Modulation.AM, 0, false, 0, new List<int>(), out var state,
            out _);
        receivedOn = state?.ReceivedOn ?? -1;
        return radio;
    }

    // --------------------------------------------------------- lo que ve el servidor

    [TestMethod]
    public void An_off_radio_is_sent_to_the_server_as_DISABLED_and_the_others_are_not()
    {
        var info = Info();
        info.radios[2].scRadioOff = true;

        var sent = info.ConvertToRadioBase();

        Assert.AreEqual(Modulation.DISABLED, sent.radios[2].modulation);
        Assert.AreEqual(Modulation.INTERCOM, sent.radios[0].modulation);
        Assert.AreEqual(Modulation.AM, sent.radios[1].modulation);
        Assert.AreEqual(Modulation.AM, sent.radios[3].modulation);
    }

    [TestMethod]
    public void Turning_a_radio_off_does_not_touch_the_local_modulation()
    {
        var info = Info();
        info.radios[2].scRadioOff = true;

        info.ConvertToRadioBase();

        Assert.AreEqual(Modulation.AM, info.radios[2].modulation); // si no, el bucle EAM la pisaria y el panel la ocultaria
    }

    [TestMethod]
    public void The_server_does_not_deliver_voice_to_an_off_radio()
    {
        var info = Info();
        var onServer = info.ConvertToRadioBase();
        Assert.IsNotNull(onServer.CanHearTransmission(Freq2, Modulation.AM, 0, false, 0, new List<int>(), out _, out _));

        info.radios[2].scRadioOff = true;
        onServer = info.ConvertToRadioBase();
        Assert.IsNull(onServer.CanHearTransmission(Freq2, Modulation.AM, 0, false, 0, new List<int>(), out _, out _));
    }

    [TestMethod]
    public void Turning_a_radio_on_again_sends_its_real_modulation()
    {
        var info = Info();
        info.radios[1].scRadioOff = true;
        Assert.AreEqual(Modulation.DISABLED, info.ConvertToRadioBase().radios[1].modulation);

        info.radios[1].scRadioOff = false;
        Assert.AreEqual(Modulation.AM, info.ConvertToRadioBase().radios[1].modulation);
    }

    [TestMethod]
    public void The_off_state_never_leaves_the_client()
    {
        var radio = new DCSRadio { modulation = Modulation.AM, freq = Freq1, scRadioOff = true };

        var json = JsonSerializer.Serialize(radio, new JsonSerializerOptions { IncludeFields = true });

        Assert.IsFalse(json.Contains("scRadioOff"), json);
        Assert.IsTrue(radio.DeepClone().scRadioOff);
    }

    // ---------------------------------------------------------------- recibir

    [TestMethod]
    public void An_off_radio_does_not_receive()
    {
        var info = Info();
        info.radios[2].scRadioOff = true;

        Assert.IsNull(Hear(info, Freq2, out _));
    }

    [TestMethod]
    public void Another_radio_on_the_same_frequency_still_receives_when_one_is_off()
    {
        var info = Info();
        Assert.AreEqual(1, Hear(info, Freq1, out var first) == null ? -1 : first); // sin apagar, la primera

        info.radios[1].scRadioOff = true;

        var radio = Hear(info, Freq1, out var receivedOn);
        Assert.IsNotNull(radio);
        Assert.AreEqual(3, receivedOn);
    }

    [TestMethod]
    public void An_off_radio_does_not_receive_on_its_guard_frequency_either()
    {
        var info = Info();
        info.radios[2].secFreq = 243000000;
        Assert.IsNotNull(Hear(info, 243000000, out _));

        info.radios[2].scRadioOff = true;

        Assert.IsNull(Hear(info, 243000000, out _));
    }

    [TestMethod]
    public void An_off_intercom_does_not_receive()
    {
        var info = Info();
        var heard = info.CanHearTransmission(0, Modulation.INTERCOM, 0, false, UnitId, new List<int>(), out _, out _);
        Assert.IsNotNull(heard);

        info.radios[0].scRadioOff = true;

        heard = info.CanHearTransmission(0, Modulation.INTERCOM, 0, false, UnitId, new List<int>(), out _, out _);
        Assert.IsNull(heard);
    }

    // --------------------------------------------------------------- transmitir

    [TestMethod]
    public void The_selected_radio_off_sends_no_voice()
    {
        var info = Info();
        info.radios[1].scRadioOff = true;
        var sendingOn = 1;

        var kept = ScRadioPower.FilterTransmitting(new List<DCSRadio> { info.radios[1] }, info.radios, ref sendingOn);

        Assert.AreEqual(0, kept.Count);
        Assert.AreEqual(-1, sendingOn);
    }

    [TestMethod]
    public void The_intercom_off_sends_no_voice()
    {
        var info = Info();
        info.radios[0].scRadioOff = true;
        var sendingOn = 0;

        var kept = ScRadioPower.FilterTransmitting(new List<DCSRadio> { info.radios[0] }, info.radios, ref sendingOn);

        Assert.AreEqual(0, kept.Count);
        Assert.AreEqual(-1, sendingOn);
    }

    [TestMethod]
    public void A_simultaneous_radio_that_is_off_is_left_out_of_the_transmission()
    {
        var info = Info();
        info.radios[2].scRadioOff = true;
        var sendingOn = 1;

        var kept = ScRadioPower.FilterTransmitting(new List<DCSRadio> { info.radios[1], info.radios[2], info.radios[3] },
            info.radios, ref sendingOn);

        CollectionAssert.AreEqual(new[] { info.radios[1], info.radios[3] }, kept);
        Assert.AreEqual(1, sendingOn); // la seleccionada sigue siendo la que se marca
    }

    [TestMethod]
    public void When_the_selected_radio_is_off_the_simultaneous_ones_that_are_on_still_go_out()
    {
        var info = Info();
        info.radios[1].scRadioOff = true;
        var sendingOn = 1;

        var kept = ScRadioPower.FilterTransmitting(new List<DCSRadio> { info.radios[1], info.radios[2], info.radios[3] },
            info.radios, ref sendingOn);

        CollectionAssert.AreEqual(new[] { info.radios[2], info.radios[3] }, kept);
        Assert.AreEqual(2, sendingOn); // pasa a la primera que queda
    }

    [TestMethod]
    public void All_simultaneous_radios_off_sends_nothing()
    {
        var info = Info();
        foreach (var radio in info.radios) radio.scRadioOff = true;
        var sendingOn = 1;

        var kept = ScRadioPower.FilterTransmitting(new List<DCSRadio> { info.radios[1], info.radios[2] }, info.radios,
            ref sendingOn);

        Assert.AreEqual(0, kept.Count);
    }

    [TestMethod]
    public void With_everything_on_the_filter_changes_nothing()
    {
        var info = Info();
        var list = new List<DCSRadio> { info.radios[1], info.radios[3] };
        var sendingOn = 3;

        var kept = ScRadioPower.FilterTransmitting(list, info.radios, ref sendingOn);

        Assert.AreSame(list, kept);
        Assert.AreEqual(3, sendingOn);
    }

    [TestMethod]
    public void An_empty_list_stays_empty()
    {
        var info = Info();
        var sendingOn = -1;

        var kept = ScRadioPower.FilterTransmitting(new List<DCSRadio>(), info.radios, ref sendingOn);

        Assert.AreEqual(0, kept.Count);
        Assert.AreEqual(-1, sendingOn);
    }

    // ----------------------------------------------------- cuando se puede apagar

    [TestMethod]
    public void An_ordinary_radio_can_be_switched_off_while_another_stays_on()
    {
        Assert.IsTrue(ScRadioPower.CanSwitchOff(2, Modulation.AM, onCount: 2));
        Assert.IsTrue(ScRadioPower.CanToggle(false, 2, Modulation.AM, 3));
    }

    [TestMethod]
    public void The_selected_and_the_pinned_radio_CAN_be_switched_off_while_another_stays_on()
    {
        // la regla ya no mira cual es la seleccionada ni la fijada: solo cuantas quedan encendidas
        Assert.IsTrue(ScRadioPower.CanSwitchOff(1, Modulation.AM, onCount: 2));
        Assert.IsTrue(ScRadioPower.CanToggle(false, 3, Modulation.AM, 2));
    }

    [TestMethod]
    public void The_last_radio_on_cannot_be_switched_off()
    {
        Assert.IsFalse(ScRadioPower.CanSwitchOff(1, Modulation.AM, onCount: 1));
        Assert.IsFalse(ScRadioPower.CanToggle(false, 1, Modulation.AM, 1));
        Assert.IsFalse(ScRadioPower.CanToggle(false, 1, Modulation.AM, 0));
    }

    [TestMethod]
    public void The_intercom_and_missing_radios_have_no_button()
    {
        Assert.IsFalse(ScRadioPower.CanToggle(false, 0, Modulation.INTERCOM, 3));
        Assert.IsFalse(ScRadioPower.CanToggle(true, 0, Modulation.INTERCOM, 3));
        Assert.IsFalse(ScRadioPower.CanToggle(false, 4, Modulation.DISABLED, 3));
        Assert.IsFalse(ScRadioPower.CanToggle(true, 4, Modulation.DISABLED, 3));
    }

    [TestMethod]
    public void A_radio_that_is_off_can_always_be_switched_on()
    {
        Assert.IsTrue(ScRadioPower.CanToggle(true, 2, Modulation.AM, 0));
        Assert.IsTrue(ScRadioPower.CanToggle(true, 2, Modulation.AM, 1));
        Assert.IsTrue(ScRadioPower.CanToggle(true, 2, Modulation.AM, 5));
    }

    [TestMethod]
    public void Only_real_radios_that_are_on_are_counted_and_the_intercom_is_not()
    {
        var info = Info(); // intercom + 3 radios, todas encendidas
        Assert.AreEqual(3, ScRadioPower.CountOn(info.radios));

        info.radios[2].scRadioOff = true;
        Assert.AreEqual(2, ScRadioPower.CountOn(info.radios));

        info.radios[0].scRadioOff = true; // el intercom no cuenta ni apagado ni encendido
        Assert.AreEqual(2, ScRadioPower.CountOn(info.radios));

        info.radios[1].scRadioOff = true;
        info.radios[3].scRadioOff = true;
        Assert.AreEqual(0, ScRadioPower.CountOn(info.radios));
        Assert.AreEqual(0, ScRadioPower.CountOn(null));
    }

    [TestMethod]
    public void Switching_off_one_by_one_stops_at_the_last_radio_on()
    {
        var info = Info();
        var switchedOff = 0;
        for (var id = 1; id <= 3; id++)
        {
            var radio = info.radios[id];
            if (!ScRadioPower.CanToggle(radio.scRadioOff, id, radio.modulation, ScRadioPower.CountOn(info.radios))) continue;
            radio.scRadioOff = true;
            switchedOff++;
        }

        Assert.AreEqual(2, switchedOff);
        Assert.AreEqual(1, ScRadioPower.CountOn(info.radios));
        Assert.IsFalse(info.radios[3].scRadioOff); // la ultima en intentarse es la que queda

        // y la que queda no se apaga, sea la que sea
        Assert.IsFalse(ScRadioPower.CanToggle(false, 3, Modulation.AM, ScRadioPower.CountOn(info.radios)));
    }

    [TestMethod]
    public void The_selected_radio_off_stays_selected_and_off_and_sends_no_voice()
    {
        // elegir una radio apagada no la enciende (SelectRadio solo cambia `selected`) y la voz no sale
        var info = Info();
        info.radios[2].scRadioOff = true;
        info.selected = 2;

        Assert.IsTrue(info.radios[2].scRadioOff);
        var sendingOn = 2;
        var kept = ScRadioPower.FilterTransmitting(new List<DCSRadio> { info.radios[2] }, info.radios, ref sendingOn);
        Assert.AreEqual(0, kept.Count);
        Assert.AreEqual(-1, sendingOn);
        Assert.IsNull(Hear(info, Freq2, out _)); // y tampoco recibe
    }

    [TestMethod]
    public void The_button_texts_are_only_ON_and_OFF()
    {
        Assert.AreEqual("ON", Same(ScRadioPower.OnText));
        Assert.AreEqual("OFF", Same(ScRadioPower.OffText));
        var opacity = Same(ScRadioPower.OffOpacity);
        Assert.IsTrue(opacity > 0 && opacity < 1);
    }

    private static T Same<T>(T value) => value; // evita que el analizador de pruebas tome una constante por un valor fijo

    // ---------------------------------------------- el panel y sus piezas (texto del codigo)

    [TestMethod]
    public void The_panel_button_exists_with_the_ST_style_and_no_visible_text_besides_ON()
    {
        var xaml = System.IO.File.ReadAllText(Find(@"DCS-SR-Client\UI\ClientWindow\AwacsRadioOverlayWindow\AwacsRadioControlGroup.xaml"));

        StringAssert.Contains(xaml, "x:Name=\"PowerButton\"");
        StringAssert.Contains(xaml, "Content=\"ON\"");
        var start = xaml.IndexOf("x:Name=\"PowerButton\"", System.StringComparison.Ordinal);
        var end = xaml.IndexOf("/>", start, System.StringComparison.Ordinal);
        var button = xaml.Substring(start, end - start);
        StringAssert.Contains(button, "Style=\"{StaticResource ScMfd.Button}\"");
        StringAssert.Contains(button, "FontSize=\"9\"");
        Assert.IsFalse(button.Contains("ToolTip"), "el unico texto visible es ON/OFF");
    }

    // Contador de gente de cada radio del panel: los demas en la frecuencia mas tu.
    [TestMethod]
    public void Contador_Solo_MuestraUno()
    {
        Assert.AreEqual(1, ScRadioPower.TunedCountShown(false, true, true, 0));
    }

    [TestMethod]
    public void Contador_ConOtro_MuestraDos()
    {
        Assert.AreEqual(2, ScRadioPower.TunedCountShown(false, true, true, 1));
        Assert.AreEqual(5, ScRadioPower.TunedCountShown(false, true, true, 4));
    }

    [TestMethod]
    public void Contador_RadioApagada_SinContador()
    {
        Assert.AreEqual(0, ScRadioPower.TunedCountShown(true, true, true, 0));
        Assert.AreEqual(0, ScRadioPower.TunedCountShown(true, true, true, 3));
    }

    [TestMethod]
    public void Contador_SinConexion_SinContador()
    {
        Assert.AreEqual(0, ScRadioPower.TunedCountShown(false, false, true, 0));
        Assert.AreEqual(0, ScRadioPower.TunedCountShown(false, false, true, 3));
    }

    [TestMethod]
    public void Contador_ServidorLoDesactiva_SinContador()
    {
        Assert.AreEqual(0, ScRadioPower.TunedCountShown(false, true, false, 3));
    }

    // Las tres pestanas leen el mismo numero: ninguna llama a ClientsOnFreq por su cuenta.
    [TestMethod]
    public void Contador_LasPestanasUsanElMismoCalculo()
    {
        var code = System.IO.File.ReadAllText(Find("DCS-SR-Client/UI/ClientWindow/AwacsRadioOverlayWindow/AwacsRadioControlGroup.xaml.cs"));
        Assert.IsFalse(code.Contains("ClientsOnFreq"), "el panel no debe contar por su cuenta");
        Assert.AreEqual(1, System.Text.RegularExpressions.Regex.Matches(code, "ScRadioTunedCountShown").Count,
            "un solo sitio pinta el contador de las tres pestanas (ScRadioShowCount)");
    }

    private static string Find(string relative)
    {
        var dir = new System.IO.DirectoryInfo(System.AppContext.BaseDirectory);
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, relative)))
            dir = dir.Parent;
        Assert.IsNotNull(dir, "no se encuentra " + relative);
        return System.IO.Path.Combine(dir.FullName, relative);
    }
}
