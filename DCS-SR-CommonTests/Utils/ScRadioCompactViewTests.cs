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

    #region linea de quien habla

    // Medida de prueba: un caracter = 1 de ancho.
    private static double Chars(string text) => text.Length;

    private static List<string> Names(ScRadioCompactView.Radio[] radios, int shown)
    {
        var ids = ScRadioCompactView.TalkingIds(radios, shown);
        return ids.ConvertAll(id => ScRadioCompactView.DisplayName(radios[id], id));
    }

    private static string Line(ScRadioCompactView.Radio[] radios, int shown, double width = 100)
    {
        return ScRadioCompactView.FitTalking(Names(radios, shown), width, Chars);
    }

    [TestMethod]
    public void Nobody_talking_gives_empty_line()
    {
        Assert.AreEqual("", Line(Radios(), 1));
        Assert.AreEqual("", ScRadioCompactView.FitTalking(null, 100, Chars));
        Assert.AreEqual(0, ScRadioCompactView.TalkingIds(null, 1).Count);
    }

    [TestMethod]
    public void One_other_radio_receiving_gives_just_its_name_without_any_prefix()
    {
        Assert.AreEqual("FLOTAS", Line(Radios((3, "Flotas", true)), 1));
    }

    [TestMethod]
    public void Two_that_fit_are_joined_with_a_middle_dot()
    {
        var names = new List<string> { "FLOTAS", "NAVES" };
        Assert.AreEqual("FLOTAS \u00B7 NAVES", ScRadioCompactView.FitTalking(names, 100, Chars));
        // justo al limite (6 + 3 + 5 = 14)
        Assert.AreEqual("FLOTAS \u00B7 NAVES", ScRadioCompactView.FitTalking(names, 14, Chars));
    }

    [TestMethod]
    public void Several_that_do_not_fit_show_the_first_ones_and_plus_n()
    {
        var names = new List<string> { "FLOTAS", "NAVES", "MANDO", "TIERRA" };
        // todo: 6+3+5+3+5+3+6 = 31 -> con 20 caben 2 y "+2": "FLOTAS . NAVES +2" = 17
        Assert.AreEqual("FLOTAS \u00B7 NAVES +2", ScRadioCompactView.FitTalking(names, 20, Chars));
        // con 16 solo cabe el primero y "+3": "FLOTAS +3"
        Assert.AreEqual("FLOTAS +3", ScRadioCompactView.FitTalking(names, 16, Chars));
        // con 30 caben tres y "+1": 6+3+5+3+5+3 = 25
        Assert.AreEqual("FLOTAS \u00B7 NAVES \u00B7 MANDO +1", ScRadioCompactView.FitTalking(names, 30, Chars));
    }

    [TestMethod]
    public void Long_name_plus_one_keeps_the_first_that_arrived_whole()
    {
        var names = new List<string> { "EQUIPO-TERRESTRE", "NAVES" };
        Assert.AreEqual("EQUIPO-TERRESTRE +1", ScRadioCompactView.FitTalking(names, 20, Chars));
    }

    [TestMethod]
    public void A_name_too_long_for_the_width_is_never_cut_in_half_by_the_function()
    {
        var names = new List<string> { "UN-NOMBRE-ABSURDAMENTE-LARGO", "NAVES" };
        Assert.AreEqual("UN-NOMBRE-ABSURDAMENTE-LARGO +1", ScRadioCompactView.FitTalking(names, 10, Chars));
        Assert.AreEqual("UN-NOMBRE-ABSURDAMENTE-LARGO",
            ScRadioCompactView.FitTalking(new List<string> { "UN-NOMBRE-ABSURDAMENTE-LARGO" }, 10, Chars));
    }

    [TestMethod]
    public void Always_one_line_never_a_line_break()
    {
        var names = new List<string>();
        for (var i = 0; i < 9; i++) names.Add("RADIO-" + i);
        for (var width = 5; width < 120; width += 5)
            Assert.IsFalse(ScRadioCompactView.FitTalking(names, width, Chars).Contains('\n'));
    }

    [TestMethod]
    public void Radios_are_listed_in_radio_order_when_there_is_no_arrival_order()
    {
        var radios = Radios((5, "Naves", true), (2, "Flotas", true), (4, "Otra", false));
        Assert.AreEqual("FLOTAS \u00B7 NAVES", Line(radios, 1));
    }

    [TestMethod]
    public void The_shown_radio_never_appears_in_the_line()
    {
        // se recibe por la mostrada (la tarjeta ya lo enseña) y por otra
        var radios = Radios((1, "Mando", true), (2, "Flotas", true));
        Assert.AreEqual("FLOTAS", Line(radios, 1));
        // solo por la mostrada: sin linea
        Assert.AreEqual("", Line(Radios((1, "Mando", true)), 1));
    }

    [TestMethod]
    public void Radios_that_do_not_exist_are_ignored_and_blank_names_get_a_fallback()
    {
        var radios = Radios((2, "  ", true), (3, "Fantasma", true));
        radios[3] = new ScRadioCompactView.Radio("Fantasma", false, true); // apagada
        Assert.AreEqual("RADIO 2", Line(radios, 1));
    }

    [TestMethod]
    public void Radio_with_volume_at_zero_never_appears_even_if_it_is_receiving()
    {
        var radios = Radios((2, "Flotas", true), (3, "Naves", true));
        radios[2] = radios[2] with { Volume = 0f };
        Assert.AreEqual("NAVES", Line(radios, 1));

        // solo hay una y esta al 0 %: sin linea
        radios[3] = radios[3] with { Volume = 0f };
        Assert.AreEqual("", Line(radios, 1));

        // el control enseña un entero: 0,3 % se ve como 0 %
        radios[3] = radios[3] with { Volume = 0.003f };
        Assert.AreEqual("", Line(radios, 1));

        // al subir un poco el volumen, vuelve a salir (1 %)
        radios[3] = radios[3] with { Volume = 0.01f };
        Assert.AreEqual("NAVES", Line(radios, 1));
    }

    [TestMethod]
    public void Volume_zero_on_the_intercom_is_ignored_too()
    {
        var radios = Radios((0, "Intercom", true));
        radios[0] = radios[0] with { Volume = 0f };
        Assert.AreEqual("", Line(radios, 2));
    }

    [TestMethod]
    public void Intercom_receiving_counts_when_it_is_not_the_shown_one()
    {
        var radios = Radios((0, "Intercom", true));
        Assert.AreEqual("INTERCOM", Line(radios, 2));
        Assert.AreEqual("", Line(radios, 0));
    }

    [TestMethod]
    public void Line_appears_and_disappears_as_reception_changes()
    {
        var radios = Radios((2, "Flotas", true));
        Assert.AreEqual("FLOTAS", Line(radios, 1));
        radios[2] = radios[2] with { Receiving = false };
        Assert.AreEqual("", Line(radios, 1));
        // al cambiar la radio mostrada a la 2, ya no es "otra"
        radios[2] = radios[2] with { Receiving = true };
        Assert.AreEqual("", Line(radios, 2));
    }

    [TestMethod]
    public void Arrival_order_keeps_who_came_first_and_appends_newcomers()
    {
        // llega la 5, despues la 2 (aunque el id menor sea la 2)
        var order = ScRadioCompactView.ArrivalOrder(null, new List<int> { 5 });
        CollectionAssert.AreEqual(new[] { 5 }, order);
        order = ScRadioCompactView.ArrivalOrder(order, new List<int> { 2, 5 });
        CollectionAssert.AreEqual(new[] { 5, 2 }, order);
        // llegan dos a la vez: por id, detras de las que estaban
        order = ScRadioCompactView.ArrivalOrder(order, new List<int> { 2, 3, 4, 5 });
        CollectionAssert.AreEqual(new[] { 5, 2, 3, 4 }, order);
        // la primera deja de recibir: la siguiente pasa a ser la primera
        order = ScRadioCompactView.ArrivalOrder(order, new List<int> { 2, 3, 4 });
        CollectionAssert.AreEqual(new[] { 2, 3, 4 }, order);
        // vuelve la 5: va la ultima
        order = ScRadioCompactView.ArrivalOrder(order, new List<int> { 2, 3, 4, 5 });
        CollectionAssert.AreEqual(new[] { 2, 3, 4, 5 }, order);
        // nadie
        Assert.AreEqual(0, ScRadioCompactView.ArrivalOrder(order, new List<int>()).Count);
    }

    [TestMethod]
    public void The_first_that_arrived_is_the_one_kept_when_there_is_no_room()
    {
        var radios = Radios((2, "Flotas", true), (7, "Equipo-terrestre", true));
        var order = ScRadioCompactView.ArrivalOrder(new List<int> { 7 }, ScRadioCompactView.TalkingIds(radios, 1));
        var names = order.ConvertAll(id => ScRadioCompactView.DisplayName(radios[id], id));
        Assert.AreEqual("EQUIPO-TERRESTRE +1", ScRadioCompactView.FitTalking(names, 20, Chars));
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
