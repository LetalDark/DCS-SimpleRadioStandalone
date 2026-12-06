using System.Linq;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

[TestClass]
public class ScRadioChannelPickerTests
{
    // ---- clave de cifrado escrita (campo de la pestana Cif.) ----

    [TestMethod]
    public void Typed_key_77_is_valid()
    {
        Assert.IsTrue(ScRadioChannelPicker.TryParseKey("77", out var key));
        Assert.AreEqual(77, key);
        Assert.AreEqual(77, ScRadioChannelPicker.KeyAfterTyping("77", 5));
    }

    [TestMethod]
    public void Typed_key_limits_are_1_and_252()
    {
        Assert.AreEqual(1, ScRadioChannelPicker.KeyAfterTyping("1", 9));
        Assert.AreEqual(252, ScRadioChannelPicker.KeyAfterTyping("252", 9));
        Assert.AreEqual(7, ScRadioChannelPicker.KeyAfterTyping("007", 9)); // ceros delante
    }

    [TestMethod]
    [DataRow("0")]
    [DataRow("000")]
    [DataRow("253")]
    [DataRow("999")]
    [DataRow("99999999999999")]
    [DataRow("")]
    [DataRow(null)]
    [DataRow("  ")]
    [DataRow("a")]
    [DataRow("7a")]
    [DataRow("-5")]
    [DataRow("+5")]
    [DataRow("7 7")]
    [DataRow(" 77")]
    [DataRow("7.5")]
    [DataRow("٧٧")] // cifras arabes: solo valen 0-9
    public void Typed_key_invalid_goes_back_to_the_previous_one(string text)
    {
        Assert.IsFalse(ScRadioChannelPicker.TryParseKey(text, out var key));
        Assert.AreEqual(0, key);
        Assert.AreEqual(41, ScRadioChannelPicker.KeyAfterTyping(text, 41));
    }

    // ---- flechas de la clave de cifrado (1-252, da la vuelta) ----

    [TestMethod]
    public void Key_range_is_1_to_252()
    {
        Assert.AreEqual((1, 252), (ScRadioChannelPicker.KeyMin, ScRadioChannelPicker.KeyMax));
    }

    [TestMethod]
    public void Key_steps_by_one()
    {
        Assert.AreEqual(6, ScRadioChannelPicker.StepKey(5, 1));
        Assert.AreEqual(4, ScRadioChannelPicker.StepKey(5, -1));
        Assert.AreEqual(252, ScRadioChannelPicker.StepKey(251, 1));
        Assert.AreEqual(2, ScRadioChannelPicker.StepKey(1, 1));
    }

    [TestMethod]
    public void Key_wraps_around_at_both_ends()
    {
        Assert.AreEqual(1, ScRadioChannelPicker.StepKey(252, 1));
        Assert.AreEqual(252, ScRadioChannelPicker.StepKey(1, -1));
    }

    [TestMethod]
    public void Key_out_of_range_comes_back_into_range()
    {
        Assert.AreEqual(1, ScRadioChannelPicker.StepKey(0, 1)); // sin clave: la primera
        Assert.AreEqual(252, ScRadioChannelPicker.StepKey(0, -1));
        Assert.AreEqual(252, ScRadioChannelPicker.StepKey(300, 1));
        Assert.AreEqual(252, ScRadioChannelPicker.StepKey(300, -1));
    }

    [TestMethod]
    public void A_full_lap_of_the_key_returns_to_the_start()
    {
        var key = 17;
        for (var i = 0; i < ScRadioChannelPicker.KeyMax; i++) key = ScRadioChannelPicker.StepKey(key, 1);
        Assert.AreEqual(17, key);
        for (var i = 0; i < ScRadioChannelPicker.KeyMax; i++) key = ScRadioChannelPicker.StepKey(key, -1);
        Assert.AreEqual(17, key);
    }

    // ---- flechas del canal (1 a n, da la vuelta) ----

    [TestMethod]
    public void Channel_steps_to_next_and_previous()
    {
        Assert.AreEqual(4, ScRadioChannelPicker.StepChannel(3, 10, 1));
        Assert.AreEqual(2, ScRadioChannelPicker.StepChannel(3, 10, -1));
    }

    [TestMethod]
    public void Channel_wraps_around_at_both_ends()
    {
        Assert.AreEqual(1, ScRadioChannelPicker.StepChannel(10, 10, 1));
        Assert.AreEqual(10, ScRadioChannelPicker.StepChannel(1, 10, -1));
        Assert.AreEqual(1, ScRadioChannelPicker.StepChannel(1, 1, 1));
        Assert.AreEqual(1, ScRadioChannelPicker.StepChannel(1, 1, -1));
    }

    [TestMethod]
    public void Channel_without_a_current_one_starts_from_the_first_or_the_last()
    {
        Assert.AreEqual(1, ScRadioChannelPicker.StepChannel(-1, 10, 1));
        Assert.AreEqual(10, ScRadioChannelPicker.StepChannel(-1, 10, -1));
        Assert.AreEqual(1, ScRadioChannelPicker.StepChannel(0, 10, 1));
        Assert.AreEqual(1, ScRadioChannelPicker.StepChannel(11, 10, 1)); // la lista cambio y quedo fuera
        Assert.AreEqual(10, ScRadioChannelPicker.StepChannel(11, 10, -1));
    }

    [TestMethod]
    public void Channel_with_an_empty_list_is_zero()
    {
        Assert.AreEqual(0, ScRadioChannelPicker.StepChannel(-1, 0, 1));
        Assert.AreEqual(0, ScRadioChannelPicker.StepChannel(3, 0, -1));
    }

    // ---- agrupacion de nombres de canal (los nombres de abajo son de prueba, no los del grupo) ----

    private static string[] Names(params string[] names) => names;

    [TestMethod]
    public void Names_following_the_pattern_are_grouped_and_the_rest_go_on_top()
    {
        var layout = ScRadioChannelPicker.Build(Names("RADIO", "ALFA-1", "ALFA-2", "ALFA-3", "BRAVO-1", "BRAVO-2"));

        Assert.IsTrue(layout.Grouped);
        CollectionAssert.AreEqual(new[] { "RADIO" }, layout.Singles.Select(e => e.Label).ToArray());
        Assert.AreEqual(1, layout.Singles[0].Channel);
        CollectionAssert.AreEqual(new[] { "ALFA", "BRAVO" }, layout.Groups.Select(g => g.Name).ToArray());
        CollectionAssert.AreEqual(new[] { "1", "2", "3" }, layout.Groups[0].Numbers.Select(e => e.Label).ToArray());
        CollectionAssert.AreEqual(new[] { 2, 3, 4 }, layout.Groups[0].Numbers.Select(e => e.Channel).ToArray());
        CollectionAssert.AreEqual(new[] { 5, 6 }, layout.Groups[1].Numbers.Select(e => e.Channel).ToArray());
    }

    [TestMethod]
    public void Every_channel_appears_exactly_once_in_the_grid()
    {
        var layout = ScRadioChannelPicker.Build(Names("RADIO", "ALFA-1", "ALFA-2", "BRAVO-1", "BRAVO-2", "SOLO", "SUELTO-9"));

        var all = layout.Singles.Select(e => e.Channel).Concat(layout.Groups.SelectMany(g => g.Numbers.Select(e => e.Channel)))
            .OrderBy(c => c).ToArray();
        CollectionAssert.AreEqual(Enumerable.Range(1, 7).ToArray(), all);
    }

    [TestMethod]
    public void A_numbered_name_alone_in_its_group_stays_a_plain_name()
    {
        // "SUELTO-9" no tiene pareja: un nombre suelto, no un grupo de un solo boton
        var layout = ScRadioChannelPicker.Build(Names("ALFA-1", "ALFA-2", "SUELTO-9"));

        Assert.IsTrue(layout.Grouped);
        CollectionAssert.AreEqual(new[] { "SUELTO-9" }, layout.Singles.Select(e => e.Label).ToArray());
        Assert.AreEqual(3, layout.Singles[0].Channel);
        Assert.AreEqual(1, layout.Groups.Count);
    }

    [TestMethod]
    public void Group_names_ignore_case_and_spaces_around_the_dash()
    {
        var layout = ScRadioChannelPicker.Build(Names("Alfa-1", "ALFA - 2", " alfa-3 "));

        Assert.IsTrue(layout.Grouped);
        Assert.AreEqual(1, layout.Groups.Count);
        Assert.AreEqual("Alfa", layout.Groups[0].Name); // el primero que aparece
        CollectionAssert.AreEqual(new[] { "1", "2", "3" }, layout.Groups[0].Numbers.Select(e => e.Label).ToArray());
    }

    [TestMethod]
    public void Groups_keep_file_order_and_numbers_are_not_sorted()
    {
        var layout = ScRadioChannelPicker.Build(Names("BRAVO-2", "ALFA-1", "BRAVO-1", "ALFA-2"));

        CollectionAssert.AreEqual(new[] { "BRAVO", "ALFA" }, layout.Groups.Select(g => g.Name).ToArray());
        CollectionAssert.AreEqual(new[] { "2", "1" }, layout.Groups[0].Numbers.Select(e => e.Label).ToArray());
        CollectionAssert.AreEqual(new[] { 1, 3 }, layout.Groups[0].Numbers.Select(e => e.Channel).ToArray());
    }

    [TestMethod]
    public void Names_without_the_pattern_give_the_usual_list()
    {
        var layout = ScRadioChannelPicker.Build(Names("RADIO", "PATRULLA", "BASE"));

        Assert.IsFalse(layout.Grouped);
        CollectionAssert.AreEqual(new[] { "1: RADIO", "2: PATRULLA", "3: BASE" }, layout.List.Select(e => e.Label).ToArray());
        CollectionAssert.AreEqual(new[] { 1, 2, 3 }, layout.List.Select(e => e.Channel).ToArray());
        Assert.AreEqual(0, layout.Groups.Count);
    }

    [TestMethod]
    public void Frequencies_and_names_with_a_dash_but_no_pair_are_the_usual_list()
    {
        // sin nombre, el archivo da la frecuencia como texto; "F-16" y "UH-60" no forman grupo
        var layout = ScRadioChannelPicker.Build(Names("251.500", "F-16", "UH-60"));

        Assert.IsFalse(layout.Grouped);
        Assert.AreEqual(3, layout.List.Count);
    }

    [TestMethod]
    public void Only_digits_after_the_last_dash_make_a_number()
    {
        var layout = ScRadioChannelPicker.Build(Names("ALFA-UNO", "ALFA-DOS", "ALFA-1A", "ALFA-"));

        Assert.IsFalse(layout.Grouped);
    }

    [TestMethod]
    public void The_list_always_has_one_entry_per_channel_numbered_from_one()
    {
        var layout = ScRadioChannelPicker.Build(Names("RADIO", "ALFA-1", "ALFA-2"));

        // tambien con rejilla se dispone de la lista (la lista de siempre es el plan B de la interfaz)
        CollectionAssert.AreEqual(new[] { "1: RADIO", "2: ALFA-1", "3: ALFA-2" }, layout.List.Select(e => e.Label).ToArray());
    }

    [TestMethod]
    public void No_channels_gives_an_empty_list()
    {
        var layout = ScRadioChannelPicker.Build(Names());

        Assert.IsFalse(layout.Grouped);
        Assert.AreEqual(0, layout.List.Count);
    }

    [TestMethod]
    public void Null_names_do_not_break_it()
    {
        var layout = ScRadioChannelPicker.Build(new string[] { null, "ALFA-1", "ALFA-2" });

        Assert.IsTrue(layout.Grouped);
        Assert.AreEqual("", layout.Singles[0].Label);
    }
}
