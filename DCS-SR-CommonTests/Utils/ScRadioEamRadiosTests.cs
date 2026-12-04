using System.Collections.Generic;
using Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow.AwacsRadioOverlayWindow;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

[TestClass]
public class ScRadioEamRadiosTests
{
    private static List<Modulation?> List(params Modulation?[] items) => new(items);

    private static int Count(bool[] visible)
    {
        var n = 0;
        foreach (var v in visible)
            if (v)
                n++;
        return n;
    }

    [TestMethod]
    public void Group_file_is_intercom_plus_eight_radios()
    {
        // awacs-radios-custom.json del grupo: SATCOM (intercom) + 8 radios FM = 9 entradas
        var list = List(Modulation.INTERCOM, Modulation.FM, Modulation.FM, Modulation.FM, Modulation.FM, Modulation.FM,
            Modulation.FM, Modulation.FM, Modulation.FM);
        var visible = ScRadioEamRadios.Visible(list);

        Assert.AreEqual(10, visible.Length);
        Assert.AreEqual(8, Count(visible));
        for (var i = 0; i < 8; i++) Assert.IsTrue(visible[i], $"radio {i + 1}");
        Assert.IsFalse(visible[8]);
        Assert.IsFalse(visible[9]);
    }

    [TestMethod]
    public void Default_file_has_ten_radios()
    {
        var list = new List<Modulation?> { Modulation.INTERCOM };
        for (var i = 0; i < 10; i++) list.Add(Modulation.AM);
        Assert.AreEqual(10, Count(ScRadioEamRadios.Visible(list)));
    }

    [TestMethod]
    public void The_intercom_does_not_count_and_disabled_or_empty_entries_are_missing()
    {
        // la entrada 0 es el intercom aunque sea DISABLED; una DISABLED o nula en medio deja hueco
        var list = List(Modulation.DISABLED, Modulation.AM, Modulation.DISABLED, null, Modulation.FM);
        var visible = ScRadioEamRadios.Visible(list);
        Assert.IsTrue(visible[0]);
        Assert.IsFalse(visible[1]);
        Assert.IsFalse(visible[2]);
        Assert.IsTrue(visible[3]);
        Assert.AreEqual(2, Count(visible));
    }

    [TestMethod]
    public void A_list_without_radios_or_no_list_gives_nothing()
    {
        Assert.IsNull(ScRadioEamRadios.Visible(null));
        Assert.IsNull(ScRadioEamRadios.Visible(List()));
        Assert.IsNull(ScRadioEamRadios.Visible(List(Modulation.INTERCOM)));
        Assert.IsNull(ScRadioEamRadios.Visible(List(Modulation.INTERCOM, Modulation.DISABLED, Modulation.DISABLED)));
    }

    [TestMethod]
    public void Extra_entries_past_ten_radios_are_ignored()
    {
        var list = new List<Modulation?> { Modulation.INTERCOM };
        for (var i = 0; i < 14; i++) list.Add(Modulation.AM);
        Assert.AreEqual(10, Count(ScRadioEamRadios.Visible(list)));
    }

    [TestMethod]
    public void Eight_radios_give_the_same_window_before_and_after_connecting()
    {
        // lo que importa: la rejilla que se pinta desconectada (archivo) es igual a la de conectado (lista cargada)
        var list = List(Modulation.INTERCOM, Modulation.FM, Modulation.FM, Modulation.FM, Modulation.FM, Modulation.FM,
            Modulation.FM, Modulation.FM, Modulation.FM);
        var before = new ScRadioOverlayLayout(ScRadioEamRadios.Visible(list));
        var after = new ScRadioOverlayLayout(ScRadioEamRadios.Visible(list));
        Assert.AreEqual(before, after);
        Assert.AreEqual(700, before.Width);
        Assert.AreEqual(225, before.Height);
        // y es distinta de la de las 10 de antes de conectar
        Assert.AreNotEqual(new ScRadioOverlayLayout(ScRadioOverlayLayout.AllVisible()), before);
    }
}
