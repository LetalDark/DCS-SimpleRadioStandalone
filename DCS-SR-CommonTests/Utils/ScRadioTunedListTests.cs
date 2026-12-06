using System.Collections.Generic;
using System.Linq;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Network.DCS.Models.DCSState;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Singletons;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

// SC-Radio: la lista de jugadores que abre el contador de gente de una radio. Las filas y el numero del contador salen de la
// misma lista (ScRadioTunedList): se prueba con las radios reales del cliente. Nombres inventados.
[TestClass]
public class ScRadioTunedListTests
{
    private const double Freq1 = 251000000;
    private const double Freq2 = 124000000;
    private const uint UnitId = 100000001;
    private const string Self = "tu-guid";

    // un cliente con una radio sintonizada en 'freq' (o apagada, que el servidor ve como DISABLED)
    private static KeyValuePair<string, SRClientBase> Client(string guid, string name, double freq, bool off = false,
        int coalition = 0, bool noRadioInfo = false)
    {
        var info = new DCSPlayerRadioInfo { unitId = 1, selected = 1 };
        info.radios[0] = new DCSRadio { modulation = Modulation.INTERCOM, name = "Intercom" };
        info.radios[1] = new DCSRadio { modulation = Modulation.AM, freq = freq, name = "R1", scRadioOff = off };
        var client = new SRClientBase
        {
            ClientGuid = guid,
            Name = name,
            Coalition = coalition,
            RadioInfo = noRadioInfo ? null : info.ConvertToRadioBase()
        };
        return new KeyValuePair<string, SRClientBase>(guid, client);
    }

    private static List<string> Others(IEnumerable<KeyValuePair<string, SRClientBase>> clients, double freq = Freq1,
        bool global = false, bool coalitionSecurity = false, int mySide = 0) =>
        ScRadioTunedList.OthersOnFreq(clients, Self, freq, Modulation.AM, global, coalitionSecurity, mySide, UnitId);

    // --------------------------------------------------------- quien entra

    [TestMethod]
    public void Otra_frecuencia_queda_fuera_y_la_misma_entra()
    {
        var clients = new[]
        {
            Client(Self, "Zeta", Freq1), Client("a", "Alfa", Freq1), Client("b", "Bravo", Freq2), Client("c", "Cobalto", Freq1)
        };

        CollectionAssert.AreEquivalent(new[] { "a", "c" }, Others(clients));
        CollectionAssert.AreEquivalent(new[] { "b" }, Others(clients, Freq2));
    }

    [TestMethod]
    public void Tu_no_estas_entre_los_demas()
    {
        Assert.AreEqual(0, Others(new[] { Client(Self, "Zeta", Freq1) }).Count);
    }

    [TestMethod]
    public void Sin_datos_de_radio_o_con_la_radio_apagada_no_entra()
    {
        var clients = new[]
        {
            Client("a", "Alfa", Freq1, noRadioInfo: true), Client("b", "Bravo", Freq1, off: true), Client("c", "Cobalto", Freq1)
        };

        CollectionAssert.AreEqual(new[] { "c" }, Others(clients));
    }

    [TestMethod]
    public void Con_seguridad_de_coalicion_solo_entra_la_tuya_salvo_en_frecuencia_global()
    {
        var clients = new[]
        {
            Client("a", "Alfa", Freq1, coalition: 1), Client("b", "Bravo", Freq1, coalition: 2)
        };

        CollectionAssert.AreEqual(new[] { "a" }, Others(clients, coalitionSecurity: true, mySide: 1));
        CollectionAssert.AreEquivalent(new[] { "a", "b" }, Others(clients, global: true, coalitionSecurity: true, mySide: 1));
        CollectionAssert.AreEquivalent(new[] { "a", "b" }, Others(clients, coalitionSecurity: false, mySide: 1));
    }

    // --------------------------------------------------------- las filas

    [TestMethod]
    public void Las_filas_son_tu_primero_y_los_demas()
    {
        var rows = ScRadioTunedList.Rows(false, true, true, Self, new[] { "b", "a" });

        CollectionAssert.AreEqual(new[] { Self, "b", "a" }, rows);
    }

    [TestMethod]
    public void Solo_tu_en_la_frecuencia_es_una_fila()
    {
        CollectionAssert.AreEqual(new[] { Self }, ScRadioTunedList.Rows(false, true, true, Self, new string[0]));
    }

    [TestMethod]
    public void Radio_apagada_sin_conexion_o_servidor_sin_contador_no_hay_lista()
    {
        var others = new[] { "a", "b" };

        Assert.AreEqual(0, ScRadioTunedList.Rows(true, true, true, Self, others).Count);
        Assert.AreEqual(0, ScRadioTunedList.Rows(false, false, true, Self, others).Count);
        Assert.AreEqual(0, ScRadioTunedList.Rows(false, true, false, Self, others).Count);
    }

    // El contador y la lista salen de lo mismo: en cualquier combinacion el numero de filas es el del contador.
    [TestMethod]
    public void Filas_y_contador_coinciden_siempre()
    {
        var sets = new[]
        {
            new string[0], new[] { "a" }, new[] { "a", "b", "c" }, new[] { "a", "a", "b" }, new[] { Self, "a" }
        };

        foreach (var off in new[] { false, true })
        foreach (var connected in new[] { false, true })
        foreach (var shows in new[] { false, true })
        foreach (var others in sets)
        {
            var rows = ScRadioTunedList.Rows(off, connected, shows, Self, others);
            var distinct = others.Where(g => g != Self).Distinct().Count();
            Assert.AreEqual(ScRadioPower.TunedCountShown(off, connected, shows, distinct), rows.Count,
                $"off={off} conectado={connected} contador={shows} otros={others.Length}");
            Assert.AreEqual(rows.Count, rows.Distinct().Count(), "ninguna fila repetida");
        }
    }

    [TestMethod]
    public void El_contador_del_cliente_con_clientes_reales_es_el_de_las_filas()
    {
        var clients = new[]
        {
            Client(Self, "Zeta", Freq1), Client("a", "Alfa", Freq1), Client("b", "Bravo", Freq2), Client("c", "Cobalto", Freq1)
        };

        var rows = ScRadioTunedList.Rows(false, true, true, Self, Others(clients));

        Assert.AreEqual(3, rows.Count); // tu + Alfa + Cobalto
        Assert.AreEqual(Self, rows[0]);
        Assert.IsFalse(rows.Contains("b"));
        Assert.AreEqual(ScRadioPower.TunedCountShown(false, true, true, Others(clients).Count), rows.Count);
    }

    // --------------------------------------------------------- el silencio es uno solo

    // El altavoz de las dos listas lee y escribe Muted del cliente compartido (ConnectedClientsSingleton), no una copia.
    [TestMethod]
    public void El_silencio_es_el_Muted_del_cliente_compartido()
    {
        var singleton = ConnectedClientsSingleton.Instance;
        singleton.Clear();
        try
        {
            var client = Client("x", "Xenon", Freq1).Value;
            singleton["x"] = client;

            Assert.IsFalse(singleton["x"].Muted);
            client.Muted = true; // lo que hace una lista al pulsar el altavoz
            Assert.IsTrue(singleton["x"].Muted); // lo que lee la otra
        }
        finally
        {
            singleton.Clear();
        }
    }

    [TestMethod]
    public void Las_dos_listas_son_el_mismo_control_y_un_solo_sitio_cambia_el_silencio()
    {
        var list = System.IO.File.ReadAllText(Find("DCS-SR-Client/UI/ClientWindow/AwacsRadioOverlayWindow/ScRadioClientList.xaml.cs"));
        var group = System.IO.File.ReadAllText(Find("DCS-SR-Client/UI/ClientWindow/AwacsRadioOverlayWindow/AwacsRadioControlGroup.xaml.cs"));

        StringAssert.Contains(group, "new ScRadioClientList()");
        Assert.AreEqual(1, System.Text.RegularExpressions.Regex.Matches(list, @"\.Muted = ").Count,
            "un solo sitio cambia el silencio de un cliente");
        Assert.IsFalse(group.Contains("client.Muted"), "la ventanita de la radio no lleva su propio silencio");
    }

    // La cuenta de siempre (ClientsOnFreq: DCS y overlay clasico) y el contador del panel salen de la misma logica.
    [TestMethod]
    public void ClientsOnFreq_y_el_panel_no_tienen_cada_uno_su_bucle()
    {
        var code = System.IO.File.ReadAllText(Find("DCS-SR-Client/Singletons/ClientStateSingleton.cs"));

        Assert.AreEqual(0, System.Text.RegularExpressions.Regex.Matches(code, "CanHearTransmission").Count);
        Assert.AreEqual(1, System.Text.RegularExpressions.Regex.Matches(code, @"ScRadioTunedList\.OthersOnFreq").Count);
        StringAssert.Contains(code, "return ScRadioTunedRows(radio).Count;");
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
