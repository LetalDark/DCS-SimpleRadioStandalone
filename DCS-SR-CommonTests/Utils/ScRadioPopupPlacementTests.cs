using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

[TestClass]
public class ScRadioPopupPlacementTests
{
    // Monitor de 1000 x 800 (area de trabajo 0,0 - 1000,800); el objetivo mide 20 de alto.
    private const double Gap = 2;

    [TestMethod]
    public void Place_goes_below_when_it_fits()
    {
        var (x, y) = ScRadioPopupPlacement.Place(100, 100, 120, 200, 300, 0, 0, 1000, 800, Gap);
        Assert.AreEqual((100d, 122d), (x, y));
    }

    [TestMethod]
    public void Place_goes_above_when_below_does_not_fit_but_above_does()
    {
        var (x, y) = ScRadioPopupPlacement.Place(100, 600, 620, 200, 300, 0, 0, 1000, 800, Gap);
        Assert.AreEqual((100d, 298d), (x, y)); // 600 - 2 - 300
    }

    [TestMethod]
    public void Place_with_room_in_neither_side_sticks_to_the_edge_of_the_bigger_side_and_stays_inside()
    {
        // objetivo a media pantalla y rejilla de 500: no cabe debajo (378) ni encima (378)
        var (_, y) = ScRadioPopupPlacement.Place(100, 380, 400, 200, 500, 0, 0, 1000, 800, Gap);
        Assert.IsTrue(y >= 0 && y + 500 <= 800, "y=" + y);
    }

    [TestMethod]
    public void Place_never_leaves_the_area_even_when_the_popup_is_taller_than_it()
    {
        var (_, y) = ScRadioPopupPlacement.Place(100, 100, 120, 200, 900, 0, 0, 1000, 800, Gap);
        Assert.AreEqual(0d, y); // se pega arriba; no se sale por arriba
    }

    [TestMethod]
    public void Place_keeps_the_popup_inside_horizontally()
    {
        var (x, _) = ScRadioPopupPlacement.Place(900, 100, 120, 300, 100, 0, 0, 1000, 800, Gap);
        Assert.AreEqual(700d, x);
        var (x2, _) = ScRadioPopupPlacement.Place(-50, 100, 120, 300, 100, 0, 0, 1000, 800, Gap);
        Assert.AreEqual(0d, x2);
    }

    [TestMethod]
    public void Place_respects_a_monitor_that_does_not_start_at_zero()
    {
        // segundo monitor a la derecha y mas arriba: area 1000..2000 x -300..500
        var (x, y) = ScRadioPopupPlacement.Place(1900, 440, 460, 300, 200, 1000, -300, 2000, 500, Gap);
        Assert.AreEqual(1700d, x);
        Assert.AreEqual(238d, y); // encima: 440 - 2 - 200
    }

    [TestMethod]
    public void FitHeight_keeps_the_desired_height_when_it_fits_below()
    {
        Assert.AreEqual(300d, ScRadioPopupPlacement.FitHeight(300, 100, 120, 0, 800, Gap));
    }

    [TestMethod]
    public void FitHeight_keeps_the_desired_height_when_it_fits_above()
    {
        Assert.AreEqual(300d, ScRadioPopupPlacement.FitHeight(300, 600, 620, 0, 800, Gap));
    }

    [TestMethod]
    public void FitHeight_shortens_to_the_bigger_side_when_it_fits_in_neither()
    {
        // debajo: 800 - 402 = 398; encima: 380 - 2 = 378 -> 398
        Assert.AreEqual(398d, ScRadioPopupPlacement.FitHeight(500, 380, 400, 0, 800, Gap));
    }

    [TestMethod]
    public void FitHeight_never_goes_below_the_minimum_unless_less_is_asked()
    {
        // casi sin sitio a ningun lado
        Assert.AreEqual(ScRadioPopupPlacement.MinHeight, ScRadioPopupPlacement.FitHeight(500, 30, 770, 0, 800, Gap));
        Assert.AreEqual(100d, ScRadioPopupPlacement.FitHeight(100, 30, 770, 0, 800, Gap));
    }

    [TestMethod]
    public void FitHeight_never_exceeds_the_area()
    {
        Assert.AreEqual(100d, ScRadioPopupPlacement.FitHeight(500, 30, 770, 0, 100, Gap));
    }

    [TestMethod]
    public void Fitted_popup_placed_is_always_inside_the_area()
    {
        foreach (var top in new[] { 0d, 50, 200, 380, 600, 780 })
        foreach (var desired in new[] { 100d, 300, 500, 790 })
        {
            var h = ScRadioPopupPlacement.FitHeight(desired, top, top + 20, 0, 800, Gap);
            var (_, y) = ScRadioPopupPlacement.Place(100, top, top + 20, 200, h, 0, 0, 1000, 800, Gap);
            Assert.IsTrue(y >= 0 && y + h <= 800 + 0.001, $"top={top} desired={desired} h={h} y={y}");
        }
    }
}
