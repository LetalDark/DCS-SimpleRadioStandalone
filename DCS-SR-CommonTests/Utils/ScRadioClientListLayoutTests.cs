using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

// SC-Radio: lista "Jugadores conectados" del panel AWACS: tu fila primero y el resto alfabetico, y el pie "N mas abajo".
// Los nombres son inventados.
[TestClass]
public class ScRadioClientListLayoutTests
{
    private record Row(string Guid, string Name, bool IsSelf);

    private static string[] Ordered(params Row[] rows)
    {
        return ScRadioClientListLayout.Order(rows, r => r.Name, r => r.IsSelf, r => r.Guid).Select(r => r.Name).ToArray();
    }

    [TestMethod]
    public void Your_row_is_first_even_if_alphabetically_last()
    {
        var order = Ordered(
            new Row("g1", "Alfa", false), new Row("g2", "Zulu", true), new Row("g3", "Bravo", false));
        CollectionAssert.AreEqual(new[] { "Zulu", "Alfa", "Bravo" }, order);
    }

    [TestMethod]
    public void Your_row_is_first_even_with_the_same_nick_as_someone_else()
    {
        var first = ScRadioClientListLayout.Order(
            new[] { new Row("g1", "Alfa", false), new Row("g2", "Alfa", true) },
            r => r.Name, r => r.IsSelf, r => r.Guid).First();
        Assert.AreEqual("g2", first.Guid);
    }

    [TestMethod]
    public void The_rest_is_alphabetical_ignoring_case_and_stable_on_ties()
    {
        var rows = new[]
        {
            new Row("g9", "delta", false), new Row("g2", "Bravo", false), new Row("g1", "bravo", false),
            new Row("g5", "Charlie", false), new Row("g0", "Yo", true), new Row("g7", "ALFA", false)
        };
        var order = ScRadioClientListLayout.Order(rows, r => r.Name, r => r.IsSelf, r => r.Guid).Select(r => r.Guid).ToArray();
        CollectionAssert.AreEqual(new[] { "g0", "g7", "g1", "g2", "g5", "g9" }, order);

        // El orden de entrada no cambia el resultado.
        var reversed = ScRadioClientListLayout.Order(rows.Reverse(), r => r.Name, r => r.IsSelf, r => r.Guid).Select(r => r.Guid).ToArray();
        CollectionAssert.AreEqual(order, reversed);
    }

    [TestMethod]
    public void Without_your_row_in_the_list_it_is_just_alphabetical_and_empty_is_empty()
    {
        CollectionAssert.AreEqual(new[] { "Alfa", "Bravo" }, Ordered(new Row("g2", "Bravo", false), new Row("g1", "Alfa", false)));
        Assert.AreEqual(0, Ordered().Length);
    }

    [TestMethod]
    public void Rows_hidden_below_follow_the_scroll_and_reach_zero_at_the_end()
    {
        // 30 jugadores: 540 de alto, 14 filas a la vista (252).
        const double extent = 30 * ScRadioClientListLayout.RowHeight;
        const double viewport = ScRadioClientListLayout.MaxVisibleRows * ScRadioClientListLayout.RowHeight;
        Assert.AreEqual(16, ScRadioClientListLayout.HiddenBelow(extent, viewport, 0));
        Assert.AreEqual(15, ScRadioClientListLayout.HiddenBelow(extent, viewport, 18));
        Assert.AreEqual(8, ScRadioClientListLayout.HiddenBelow(extent, viewport, 144));
        Assert.AreEqual(1, ScRadioClientListLayout.HiddenBelow(extent, viewport, extent - viewport - 18));
        Assert.AreEqual(0, ScRadioClientListLayout.HiddenBelow(extent, viewport, extent - viewport));
    }

    [TestMethod]
    public void A_half_visible_row_counts_as_hidden_and_pixel_rounding_does_not()
    {
        const double extent = 540, viewport = 252;
        Assert.AreEqual(1, ScRadioClientListLayout.HiddenBelow(extent, viewport, 288 - 9));
        Assert.AreEqual(1, ScRadioClientListLayout.HiddenBelow(extent, viewport, 288 - 1));
        Assert.AreEqual(0, ScRadioClientListLayout.HiddenBelow(extent, viewport, 288 - 0.3));
        Assert.AreEqual(0, ScRadioClientListLayout.HiddenBelow(extent, viewport, 300));
    }

    [TestMethod]
    public void Nothing_hidden_when_everything_fits()
    {
        Assert.AreEqual(0, ScRadioClientListLayout.HiddenBelow(36, 36, 0));
        Assert.AreEqual(0, ScRadioClientListLayout.HiddenBelow(252, 252, 0));
        Assert.AreEqual(0, ScRadioClientListLayout.HiddenBelow(0, 0, 0));
    }

    [TestMethod]
    public void More_below_text_uses_the_Spanish_resource_and_is_empty_at_the_end()
    {
        var format = ReadEs()["ClientListMoreBelow"];
        Assert.AreEqual("{0} más abajo", format);
        Assert.AreEqual("16 más abajo", ScRadioClientListLayout.MoreBelowText(16, format));
        Assert.AreEqual("1 más abajo", ScRadioClientListLayout.MoreBelowText(1, format));
        Assert.AreEqual("", ScRadioClientListLayout.MoreBelowText(0, format));
    }

    [TestMethod]
    public void Layout_constants_match_the_XAML()
    {
        var xaml = File.ReadAllText(Path.Combine(ClientDir(), @"UI/ClientWindow/AwacsRadioOverlayWindow/ScRadioClientList.xaml"));
        Assert.Contains("<Grid Height=\"18\">", xaml);
        Assert.Contains("MaxHeight=\"252\"", xaml);
        Assert.Contains("Width=\"180\"", xaml);
        Assert.AreEqual(252d, ScRadioClientListLayout.MaxVisibleRows * ScRadioClientListLayout.RowHeight);
    }

    // SC-Radio: la lista general cuelga del arbol del overlay (Popup de AwacsOverlay.xaml) y WPF ya la escala con el
    // LayoutTransform de containerPanel; un ScaleTransform propio la escalaba dos veces (a 1,25 salia a 1,56, el 25 % mas grande
    // que la lista por radio, que es un Popup creado en codigo y si lleva el suyo).
    [TestMethod]
    public void General_list_popup_is_not_scaled_twice()
    {
        var xaml = File.ReadAllText(Path.Combine(ClientDir(), @"UI/ClientWindow/AwacsRadioOverlayWindow/AwacsOverlay.xaml"));
        var start = xaml.IndexOf("<Popup x:Name=\"ScRadioClientListPopup\"", StringComparison.Ordinal);
        Assert.IsGreaterThan(0, start);
        var end = xaml.IndexOf("</Popup>", start, StringComparison.Ordinal);
        Assert.IsGreaterThan(start, end);
        var popup = xaml.Substring(start, end - start);
        Assert.DoesNotContain("ScaleTransform", popup);
        Assert.DoesNotContain("LayoutTransform", popup);
    }

    private static string ClientDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DCS-SR-Client", "Properties", "Resources.resx")))
                return Path.Combine(dir.FullName, "DCS-SR-Client");
            dir = dir.Parent;
        }

        throw new InvalidOperationException("No se encuentra la carpeta DCS-SR-Client del repo");
    }

    private static Dictionary<string, string> ReadEs()
    {
        var doc = XDocument.Load(Path.Combine(ClientDir(), @"Properties/ScRadio.es.resx"));
        return doc.Root!.Elements("data").ToDictionary(e => (string)e.Attribute("name")!, e => (string)e.Element("value") ?? "");
    }
}
