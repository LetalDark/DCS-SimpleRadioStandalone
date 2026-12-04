using Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow.AwacsRadioOverlayWindow;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

[TestClass]
public class ScRadioViewMemoryTests
{
    private static ScRadioViewMemory Empty() => new(new ScRadioViewMemory.ViewSlot(null, null, null),
        new ScRadioViewMemory.ViewSlot(null, null, null));

    [TestMethod]
    public void First_time_in_a_view_keeps_corner_and_scale_of_the_one_being_left()
    {
        var memory = Empty();
        var target = memory.SwitchTo(true, 769, 621, 1.25);
        Assert.AreEqual((769.0, 621.0, 1.25), target);
        // y lo que se dejo queda recordado
        Assert.AreEqual(769.0, memory.Normal.Left);
        Assert.AreEqual(1.25, memory.Normal.Scale);
    }

    [TestMethod]
    public void Each_view_goes_back_to_its_own_position()
    {
        var memory = Empty();
        memory.Remember(false, 300, 300, 1.25);

        // completa en (300,300) -> compacta, que se arrastra abajo a la derecha
        var compact = memory.SwitchTo(true, 300, 300, 1.25);
        Assert.AreEqual((300.0, 300.0), (compact.Left, compact.Top));

        // compacta (1500, 800) -> completa: vuelve a (300,300), no se queda en la esquina de la compacta
        var normal = memory.SwitchTo(false, 1500, 800, 1.25);
        Assert.AreEqual((300.0, 300.0), (normal.Left, normal.Top));

        // completa movida a (100, 50) -> compacta: vuelve a (1500, 800)
        compact = memory.SwitchTo(true, 100, 50, 1.25);
        Assert.AreEqual((1500.0, 800.0), (compact.Left, compact.Top));

        // y la completa recuerda (100, 50)
        normal = memory.SwitchTo(false, 1500, 800, 1.25);
        Assert.AreEqual((100.0, 50.0), (normal.Left, normal.Top));
    }

    [TestMethod]
    public void Each_view_keeps_its_own_scale()
    {
        var memory = Empty();
        memory.Remember(false, 0, 0, 1.6);
        // compacta nueva: hereda 1,6; el usuario la deja a 1,25
        var compact = memory.SwitchTo(true, 0, 0, 1.6);
        Assert.AreEqual(1.6, compact.Scale);
        // vuelve a la completa: sigue a 1,6 aunque la compacta midiera 1,25
        var normal = memory.SwitchTo(false, 10, 10, 1.25);
        Assert.AreEqual(1.6, normal.Scale);
        Assert.AreEqual(1.25, memory.Compact.Scale);
    }

    [TestMethod]
    public void Many_switches_never_change_what_each_view_remembered()
    {
        var memory = Empty();
        memory.Remember(false, 300, 300, 1.25);
        // la completa esta en (300,300) y la compacta, tras la primera vez, en (1500,800)
        var first = memory.SwitchTo(true, 300, 300, 1.25);
        Assert.AreEqual((300.0, 300.0), (first.Left, first.Top)); // primera vez: misma esquina
        var toNormal = memory.SwitchTo(false, 1500, 800, 1.25);
        Assert.AreEqual((300.0, 300.0), (toNormal.Left, toNormal.Top));

        var toCompact = true;
        for (var i = 0; i < 100; i++)
        {
            // el usuario no mueve nada: la ventana esta donde la dejo la vista anterior
            var leaving = toCompact ? (300.0, 300.0) : (1500.0, 800.0);
            var t = memory.SwitchTo(toCompact, leaving.Item1, leaving.Item2, 1.25);
            Assert.AreEqual(toCompact ? (1500.0, 800.0) : (300.0, 300.0), (t.Left, t.Top));
            Assert.AreEqual(1.25, t.Scale);
            toCompact = !toCompact;
        }
    }

    [TestMethod]
    public void Start_uses_what_was_saved_and_falls_back_to_the_given_values()
    {
        var memory = new ScRadioViewMemory(new ScRadioViewMemory.ViewSlot(300, 200, 1.5),
            new ScRadioViewMemory.ViewSlot(null, null, null));
        Assert.AreEqual((300.0, 200.0, 1.5), memory.Start(false, 1, 2, 1.25));
        Assert.AreEqual((1.0, 2.0, 1.25), memory.Start(true, 1, 2, 1.25));
    }

    [TestMethod]
    public void A_half_corner_or_a_bad_scale_is_not_remembered()
    {
        var slot = new ScRadioViewMemory.ViewSlot(100, null, 0.5);
        Assert.IsNull(slot.Left);
        Assert.IsNull(slot.Top);
        Assert.IsNull(slot.Scale);
    }

    [TestMethod]
    public void Saved_values_are_parsed_with_the_invariant_culture()
    {
        Assert.AreEqual(769.5, ScRadioViewMemory.ParseSaved("769.5"));
        Assert.AreEqual(-1920.0, ScRadioViewMemory.ParseSaved(" -1920 "));
        Assert.IsNull(ScRadioViewMemory.ParseSaved(""));
        Assert.IsNull(ScRadioViewMemory.ParseSaved(null));
        Assert.IsNull(ScRadioViewMemory.ParseSaved("abc"));
        Assert.IsNull(ScRadioViewMemory.ParseSaved("NaN"));
        Assert.IsNull(ScRadioViewMemory.ParseSaved("Infinity"));
    }

    [TestMethod]
    public void Clamp_brings_an_off_screen_window_back_inside()
    {
        // pantalla 1920 x 1080 en (0,0), ventana compacta de 231 x 152
        Assert.AreEqual((1920.0 - 231, 1080.0 - 152), ScRadioViewMemory.Clamp(5000, 5000, 231, 152, 0, 0, 1920, 1080));
        Assert.AreEqual((0.0, 0.0), ScRadioViewMemory.Clamp(-300, -20, 231, 152, 0, 0, 1920, 1080));
        // ya dentro: no se mueve
        Assert.AreEqual((769.0, 621.0), ScRadioViewMemory.Clamp(769, 621, 231, 152, 0, 0, 1920, 1080));
        // la completa pegada al borde derecho se mete lo justo
        Assert.AreEqual((1920.0 - 1018, 621.0), ScRadioViewMemory.Clamp(1500, 621, 1018, 281, 0, 0, 1920, 1080));
        // pantalla virtual con origen negativo (monitor a la izquierda)
        Assert.AreEqual((-1920.0, 0.0), ScRadioViewMemory.Clamp(-5000, 0, 231, 152, -1920, 0, 3840, 1080));
        // mas grande que la pantalla: pegada a la esquina
        Assert.AreEqual((0.0, 0.0), ScRadioViewMemory.Clamp(400, 400, 3000, 2000, 0, 0, 1920, 1080));
    }

    [TestMethod]
    public void FitScale_keeps_a_valid_scale_and_limits_the_rest()
    {
        var w = ScRadioOverlayLayout.AllVisible();
        var full = new ScRadioOverlayLayout(w);
        Assert.AreEqual(1.25, ScRadioViewMemory.FitScale(1.25, full.Width, full.Height, 1920, 1080));
        Assert.AreEqual(1.25, ScRadioViewMemory.FitScale(double.NaN, full.Width, full.Height, 1920, 1080));
        Assert.AreEqual(1.25, ScRadioViewMemory.FitScale(-3, full.Width, full.Height, 1920, 1080));
        // no cabe en la pantalla: se baja a lo que cabe (1920 / 815), nunca por debajo de 1
        Assert.AreEqual(1920.0 / full.Width, ScRadioViewMemory.FitScale(5, full.Width, full.Height, 1920, 1080), 1e-9);
        Assert.AreEqual(1.0, ScRadioViewMemory.FitScale(1.1, full.Width, full.Height, 600, 600));
    }
}
