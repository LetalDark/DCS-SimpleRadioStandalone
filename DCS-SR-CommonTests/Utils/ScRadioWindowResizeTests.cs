using Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow.AwacsRadioOverlayWindow;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

[TestClass]
public class ScRadioWindowResizeTests
{
    private static ScRadioOverlayLayout Radios(int count)
    {
        var visible = new bool[ScRadioOverlayLayout.MaxRadios];
        for (var i = 0; i < count; i++) visible[i] = true;
        return new ScRadioOverlayLayout(visible);
    }

    private static double HeightAt(ScRadioOverlayLayout layout) => layout.Height * ScRadioOverlayLayout.DefaultScale;

    [TestMethod]
    public void Same_height_keeps_the_original_path()
    {
        // 10 -> 8 radios (2 filas en los dos casos, 225 de alto) y 5 -> 8: como la sc.8, sin tocar nada
        Assert.IsFalse(ScRadioWindowResize.NeedsExactSize(HeightAt(Radios(10)), HeightAt(Radios(8)), false));
        Assert.IsFalse(ScRadioWindowResize.NeedsExactSize(HeightAt(Radios(5)), HeightAt(Radios(8)), false));
        // el alto inicial de la ventana (281) frente a 225 * 1,25 = 281,25
        Assert.IsFalse(ScRadioWindowResize.NeedsExactSize(281, HeightAt(Radios(10)), false));
    }

    [TestMethod]
    public void A_different_height_needs_the_exact_size()
    {
        // de 2 filas a 1 (y al reves): el caso que dejaba la ventana en 1405 x 281 y luego en 1405 x 452
        foreach (var few in new[] { 1, 2, 3, 4 })
        foreach (var many in new[] { 5, 8, 10 })
        {
            Assert.IsTrue(ScRadioWindowResize.NeedsExactSize(HeightAt(Radios(many)), HeightAt(Radios(few)), false), $"{many} -> {few}");
            Assert.IsTrue(ScRadioWindowResize.NeedsExactSize(HeightAt(Radios(few)), HeightAt(Radios(many)), false), $"{few} -> {many}");
        }
    }

    [TestMethod]
    public void Compact_and_unknown_heights_need_the_exact_size()
    {
        Assert.IsTrue(ScRadioWindowResize.NeedsExactSize(281, 281, true));
        Assert.IsTrue(ScRadioWindowResize.NeedsExactSize(double.NaN, 281, false));
        Assert.IsTrue(ScRadioWindowResize.NeedsExactSize(0, 281, false));
    }

    [TestMethod]
    public void Scale_is_kept_between_layouts_and_never_doubles()
    {
        // arranque (escala por defecto) y luego 10 -> 3 -> 8 radios con tamanos exactos: la escala sigue en 1,25
        var logical = Radios(10).Width;
        var scale = ScRadioWindowResize.KeepScale(true, double.NaN, 0);
        Assert.AreEqual(ScRadioOverlayLayout.DefaultScale, scale);
        var width = logical * scale;

        foreach (var count in new[] { 3, 8, 1, 5, 10, 4, 8 })
        {
            scale = ScRadioWindowResize.KeepScale(false, width, logical);
            var layout = Radios(count);
            Assert.AreEqual(ScRadioOverlayLayout.DefaultScale, scale, 1e-9, $"antes de {count} radios");
            logical = layout.Width;
            width = layout.Width * scale;
        }
    }

    [TestMethod]
    public void Scale_falls_back_to_the_default_without_valid_data()
    {
        Assert.AreEqual(ScRadioOverlayLayout.DefaultScale, ScRadioWindowResize.KeepScale(false, 0, 815));
        Assert.AreEqual(ScRadioOverlayLayout.DefaultScale, ScRadioWindowResize.KeepScale(false, double.NaN, 815));
        Assert.AreEqual(ScRadioOverlayLayout.DefaultScale, ScRadioWindowResize.KeepScale(false, 1000, 0));
        // nunca por debajo de 1
        Assert.AreEqual(1.0, ScRadioWindowResize.KeepScale(false, 400, 815));
        // el tamano que puso el usuario se respeta (2x)
        Assert.AreEqual(2.0, ScRadioWindowResize.KeepScale(false, 1630, 815), 1e-9);
    }
}
