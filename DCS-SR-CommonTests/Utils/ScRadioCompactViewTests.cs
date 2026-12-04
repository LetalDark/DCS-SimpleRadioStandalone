using System.Collections.Generic;
using Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow.AwacsRadioOverlayWindow;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

[TestClass]
public class ScRadioCompactViewTests
{
    // ids 0..10 (0 = intercom); true = existe y no esta apagada
    private static bool[] Available(params int[] ids)
    {
        var available = new bool[11];
        foreach (var id in ids) available[id] = true;
        return available;
    }

    private static ScRadioCompactView.Radio[] Radios(params (int Id, string Name, bool Receiving)[] receiving)
    {
        var radios = new ScRadioCompactView.Radio[11];
        for (var id = 0; id < radios.Length; id++)
            radios[id] = new ScRadioCompactView.Radio("R" + id, true, false);
        foreach (var (id, name, rx) in receiving) radios[id] = new ScRadioCompactView.Radio(name, true, rx);
        return radios;
    }

    private const string Format = "Hablan en {0}";

    #region radio mostrada

    [TestMethod]
    public void Shows_the_selected_radio_and_follows_it_when_selection_changes()
    {
        var available = Available(0, 1, 2, 3, 4);
        var shown = ScRadioCompactView.DefaultShown;

        shown = ScRadioCompactView.ChooseShown(1, shown, available);
        Assert.AreEqual(1, shown);
        shown = ScRadioCompactView.ChooseShown(3, shown, available); // atajo de seleccionar radio 3
        Assert.AreEqual(3, shown);
        shown = ScRadioCompactView.ChooseShown(2, shown, available); // clic en la radio 2
        Assert.AreEqual(2, shown);
    }

    [TestMethod]
    public void Intercom_is_shown_only_when_it_is_the_selected_radio()
    {
        var available = Available(0, 1, 2);
        Assert.AreEqual(0, ScRadioCompactView.ChooseShown(0, 2, available));
        // al dejar de estar seleccionado, vuelve a una radio
        Assert.AreEqual(2, ScRadioCompactView.ChooseShown(2, 0, available));
        // sin seleccion valida y con el intercom como "ultima mostrada" mientras ya no es la seleccionada
        Assert.AreEqual(0, ScRadioCompactView.ChooseShown(7, 0, available)); // la ultima sigue existiendo
    }

    [TestMethod]
    public void Selected_radio_that_does_not_exist_keeps_the_last_shown()
    {
        var available = Available(1, 2, 5);
        Assert.AreEqual(2, ScRadioCompactView.ChooseShown(4, 2, available)); // la 4 esta apagada
        Assert.AreEqual(2, ScRadioCompactView.ChooseShown(-1, 2, available));
        Assert.AreEqual(2, ScRadioCompactView.ChooseShown(99, 2, available));
    }

    [TestMethod]
    public void Falls_to_first_real_radio_when_last_shown_is_gone()
    {
        var available = Available(0, 3, 6);
        Assert.AreEqual(3, ScRadioCompactView.ChooseShown(9, 1, available)); // ni la seleccionada ni la ultima existen
    }

    [TestMethod]
    public void Without_data_keeps_the_last_shown_or_radio_1()
    {
        Assert.AreEqual(4, ScRadioCompactView.ChooseShown(3, 4, null)); // desconectado
        Assert.AreEqual(4, ScRadioCompactView.ChooseShown(3, 4, new bool[0]));
        Assert.AreEqual(1, ScRadioCompactView.ChooseShown(-1, -1, null));
        Assert.AreEqual(1, ScRadioCompactView.ChooseShown(-1, ScRadioCompactView.DefaultShown, null));
    }

    [TestMethod]
    public void No_radio_at_all_keeps_the_last_shown()
    {
        Assert.AreEqual(3, ScRadioCompactView.ChooseShown(0, 3, Available()));
    }

    #endregion

    #region linea "Hablan en"

    [TestMethod]
    public void Nobody_talking_gives_empty_line()
    {
        Assert.AreEqual("", ScRadioCompactView.TalkingLine(Radios(), 1, Format));
        Assert.AreEqual("", ScRadioCompactView.TalkingLine(null, 1, Format));
    }

    [TestMethod]
    public void One_other_radio_receiving_gives_its_name()
    {
        var radios = Radios((3, "Flotas", true));
        Assert.AreEqual("Hablan en FLOTAS", ScRadioCompactView.TalkingLine(radios, 1, Format));
    }

    [TestMethod]
    public void Several_radios_are_listed_in_radio_order()
    {
        var radios = Radios((5, "Naves", true), (2, "Flotas", true), (4, "Otra", false));
        Assert.AreEqual("Hablan en FLOTAS, NAVES", ScRadioCompactView.TalkingLine(radios, 1, Format));
    }

    [TestMethod]
    public void The_shown_radio_never_appears_in_the_line()
    {
        // se recibe por la mostrada (la tarjeta ya lo enseña) y por otra
        var radios = Radios((1, "Mando", true), (2, "Flotas", true));
        Assert.AreEqual("Hablan en FLOTAS", ScRadioCompactView.TalkingLine(radios, 1, Format));
        // solo por la mostrada: sin linea
        Assert.AreEqual("", ScRadioCompactView.TalkingLine(Radios((1, "Mando", true)), 1, Format));
    }

    [TestMethod]
    public void Radios_that_do_not_exist_are_ignored_and_blank_names_get_a_fallback()
    {
        var radios = Radios((2, "  ", true), (3, "Fantasma", true));
        radios[3] = new ScRadioCompactView.Radio("Fantasma", false, true); // apagada
        Assert.AreEqual("Hablan en RADIO 2", ScRadioCompactView.TalkingLine(radios, 1, Format));
    }

    [TestMethod]
    public void Radio_with_volume_at_zero_never_appears_even_if_it_is_receiving()
    {
        var radios = Radios((2, "Flotas", true), (3, "Naves", true));
        radios[2] = radios[2] with { Volume = 0f };
        Assert.AreEqual("Hablan en NAVES", ScRadioCompactView.TalkingLine(radios, 1, Format));

        // solo hay una y esta al 0 %: sin linea
        radios[3] = radios[3] with { Volume = 0f };
        Assert.AreEqual("", ScRadioCompactView.TalkingLine(radios, 1, Format));

        // el control enseña un entero: 0,3 % se ve como 0 %
        radios[3] = radios[3] with { Volume = 0.003f };
        Assert.AreEqual("", ScRadioCompactView.TalkingLine(radios, 1, Format));

        // al subir un poco el volumen, vuelve a salir (1 %)
        radios[3] = radios[3] with { Volume = 0.01f };
        Assert.AreEqual("Hablan en NAVES", ScRadioCompactView.TalkingLine(radios, 1, Format));
    }

    [TestMethod]
    public void Volume_zero_on_the_intercom_is_ignored_too()
    {
        var radios = Radios((0, "Intercom", true));
        radios[0] = radios[0] with { Volume = 0f };
        Assert.AreEqual("", ScRadioCompactView.TalkingLine(radios, 2, Format));
    }

    [TestMethod]
    public void Intercom_receiving_counts_when_it_is_not_the_shown_one()
    {
        var radios = Radios((0, "Intercom", true));
        Assert.AreEqual("Hablan en INTERCOM", ScRadioCompactView.TalkingLine(radios, 2, Format));
        Assert.AreEqual("", ScRadioCompactView.TalkingLine(radios, 0, Format));
    }

    [TestMethod]
    public void Line_appears_and_disappears_as_reception_changes()
    {
        var radios = Radios((2, "Flotas", true));
        Assert.AreEqual("Hablan en FLOTAS", ScRadioCompactView.TalkingLine(radios, 1, Format));
        radios[2] = radios[2] with { Receiving = false };
        Assert.AreEqual("", ScRadioCompactView.TalkingLine(radios, 1, Format));
        // al cambiar la radio mostrada a la 2, ya no es "otra"
        radios[2] = radios[2] with { Receiving = true };
        Assert.AreEqual("", ScRadioCompactView.TalkingLine(radios, 2, Format));
    }

    #endregion

    #region modo recordado

    private sealed class FakeStore
    {
        public bool Value;
        public int Writes;

        public ScRadioCompactMode Open()
        {
            return new ScRadioCompactMode(() => Value, v =>
            {
                Value = v;
                Writes++;
            });
        }
    }

    [TestMethod]
    public void Starts_full_toggles_and_is_remembered_when_reopened()
    {
        var store = new FakeStore();
        var mode = store.Open();
        Assert.IsFalse(mode.IsCompact); // arranca completo

        Assert.IsTrue(mode.Toggle());
        Assert.IsTrue(mode.IsCompact);
        Assert.AreEqual(1, store.Writes);

        // "reabrir": un panel nuevo sobre el mismo ajuste
        Assert.IsTrue(store.Open().IsCompact);

        Assert.IsFalse(mode.Toggle());
        Assert.IsFalse(store.Open().IsCompact);
    }

    #endregion

    #region medidas de la ventana

    [TestMethod]
    public void Compact_layout_has_fixed_size_and_reserves_the_line()
    {
        foreach (var id in new[] { 0, 1, 5, 10 })
        {
            var layout = ScRadioOverlayLayout.ForCompact(id);
            Assert.IsTrue(layout.IsCompact);
            Assert.AreEqual(id, layout.CompactShownId);
            // la radio: ancho fijo y la celda de 85 de la vista completa; el intercom: su tira de 310 x 35
            Assert.AreEqual(id == 0 ? ScRadioOverlayLayout.CompactIntercomWidth : ScRadioOverlayLayout.CompactWidth, layout.Width);
            Assert.AreEqual(20 + (id == 0 ? 35 : 85) + ScRadioOverlayLayout.CompactLineHeight, layout.Height);
            Assert.AreEqual(1, layout.Columns);
            Assert.AreEqual(1, layout.Rows);
        }
    }

    [TestMethod]
    public void Window_does_not_jump_between_radios_or_with_the_line()
    {
        // mismo tamano para cualquier radio mostrada (el alto de la linea va siempre reservado); el intercom tiene el suyo
        var one = ScRadioOverlayLayout.ForCompact(1);
        var intercom = ScRadioOverlayLayout.ForCompact(0);
        Assert.AreEqual(one.Width, ScRadioOverlayLayout.ForCompact(10).Width);
        Assert.AreEqual(one.Height, ScRadioOverlayLayout.ForCompact(10).Height);
        Assert.AreEqual(185, one.Width);
        Assert.AreEqual(122, one.Height);
        // la radio se ensancha a la columna menos 3 px, como en la vista completa
        Assert.AreEqual(182, one.RadioWidth);
        Assert.AreEqual(310, intercom.Width);
        Assert.AreEqual(72, intercom.Height);
        // una sola celda visible, la mostrada
        Assert.AreEqual(1, one.Count);
        Assert.IsTrue(one.Visible[0]);
        Assert.AreEqual(1, System.Linq.Enumerable.Count(one.Visible, v => v));
        Assert.AreEqual(0, System.Linq.Enumerable.Count(intercom.Visible, v => v));
    }

    [TestMethod]
    public void Compact_layouts_differ_by_radio_and_from_full_layout()
    {
        Assert.AreEqual(ScRadioOverlayLayout.ForCompact(3), ScRadioOverlayLayout.ForCompact(3));
        Assert.AreNotEqual(ScRadioOverlayLayout.ForCompact(3), ScRadioOverlayLayout.ForCompact(4));
        Assert.AreNotEqual(ScRadioOverlayLayout.ForCompact(0), ScRadioOverlayLayout.ForCompact(3));
        var full = new ScRadioOverlayLayout(ScRadioOverlayLayout.AllVisible());
        Assert.AreNotEqual(full, ScRadioOverlayLayout.ForCompact(1));
        // la vista completa sigue como antes: 10 radios = 815 x 225
        Assert.IsFalse(full.IsCompact);
        Assert.AreEqual(815, full.Width);
        Assert.AreEqual(225, full.Height);
    }

    #endregion
}
