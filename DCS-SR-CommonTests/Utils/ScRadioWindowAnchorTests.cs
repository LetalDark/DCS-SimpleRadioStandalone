using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

[TestClass]
public class ScRadioWindowAnchorTests
{
    // Monitor 1920 x 1080 con la barra de tareas abajo (40): zona de trabajo 1920 x 1040.
    private static readonly ScRadioArea Bounds = new(0, 0, 1920, 1080);
    private static readonly ScRadioArea Work = new(0, 0, 1920, 1040);

    private static (double Left, double Top) Resize(ScRadioArea old, double w, double h) =>
        ScRadioWindowAnchor.Resize(old, w, h, Bounds, Work);

    [TestMethod]
    public void A_window_in_the_middle_keeps_its_top_left_corner()
    {
        var (l, t) = Resize(new ScRadioArea(300, 200, 700, 281), 1018, 281);
        Assert.AreEqual(300, l);
        Assert.AreEqual(200, t);
    }

    [TestMethod]
    public void Growing_at_the_right_edge_keeps_the_right_edge()
    {
        // 875 de ancho pegada a la derecha (1045..1920) pasa a 1018: sigue pegada
        var (l, t) = Resize(new ScRadioArea(1045, 300, 875, 281), 1018, 281);
        Assert.AreEqual(1920 - 1018, l);
        Assert.AreEqual(300, t);
    }

    [TestMethod]
    public void Shrinking_at_the_right_edge_keeps_the_right_edge()
    {
        var (l, _) = Resize(new ScRadioArea(902, 300, 1018, 281), 875, 281);
        Assert.AreEqual(1920 - 875, l);
    }

    [TestMethod]
    public void Growing_at_the_bottom_keeps_the_bottom_edge()
    {
        // pegada a la zona de trabajo (abajo = 1040)
        var (l, t) = Resize(new ScRadioArea(300, 1040 - 175, 875, 175), 875, 281);
        Assert.AreEqual(300, l);
        Assert.AreEqual(1040 - 281, t);
    }

    [TestMethod]
    public void Near_but_not_touching_the_edge_still_counts_as_stuck()
    {
        // conserva su hueco de 5 con el borde
        var (l, _) = Resize(new ScRadioArea(1920 - 875 - 5, 300, 875, 281), 1018, 281);
        Assert.AreEqual(1920 - 5 - 1018, l);
    }

    [TestMethod]
    public void Far_from_the_edge_is_not_stuck()
    {
        // a 40 del borde derecho: se queda la izquierda (la ventana ensanchada aun cabe)
        var (l, _) = Resize(new ScRadioArea(900, 300, 875, 281), 1000, 281);
        Assert.AreEqual(900, l);
    }

    [TestMethod]
    public void A_window_that_would_leave_the_screen_is_moved_back_in()
    {
        // lejos del borde pero el nuevo tamano ya no cabe: queda dentro
        var (l, t) = Resize(new ScRadioArea(1800, 900, 100, 100), 400, 300);
        Assert.AreEqual(1920 - 400, l);
        Assert.AreEqual(1040 - 300, t);
    }

    [TestMethod]
    public void Stuck_to_the_left_edge_stays_there()
    {
        var (l, _) = Resize(new ScRadioArea(0, 300, 875, 281), 1018, 281);
        Assert.AreEqual(0, l);
        var (l2, _) = Resize(new ScRadioArea(4, 300, 875, 281), 700, 281);
        Assert.AreEqual(4, l2);
    }

    [TestMethod]
    public void A_window_as_wide_as_the_screen_keeps_the_left_edge()
    {
        var (l, _) = Resize(new ScRadioArea(0, 300, 1920, 281), 1800, 281);
        Assert.AreEqual(0, l);
    }

    [TestMethod]
    public void A_window_bigger_than_the_screen_goes_to_its_top_left_corner()
    {
        var (l, t) = Resize(new ScRadioArea(500, 500, 700, 281), 2500, 1500);
        Assert.AreEqual(0, l);
        Assert.AreEqual(0, t);
    }

    [TestMethod]
    public void An_axis_whose_size_does_not_change_is_not_touched()
    {
        // solo cambia el ancho (10 -> 8 radios): el alto y la posicion vertical, aunque este algo fuera, no se tocan
        var (l, t) = Resize(new ScRadioArea(300, 950, 1018, 281), 875, 281);
        Assert.AreEqual(300, l);
        Assert.AreEqual(950, t);
    }

    [TestMethod]
    public void A_window_on_the_taskbar_uses_the_whole_monitor()
    {
        // ya estaba encima de la barra de tareas (hasta 1080): pegada abajo de verdad
        var (_, t) = Resize(new ScRadioArea(300, 1080 - 175, 875, 175), 875, 281);
        Assert.AreEqual(1080 - 281, t);
    }

    [TestMethod]
    public void Second_monitor_to_the_right_uses_its_own_edges()
    {
        var bounds = new ScRadioArea(1920, 0, 1920, 1080);
        var work = new ScRadioArea(1920, 0, 1920, 1040);
        var (l, _) = ScRadioWindowAnchor.Resize(new ScRadioArea(3840 - 875, 300, 875, 281), 1018, 281, bounds, work);
        Assert.AreEqual(3840 - 1018, l);
    }
}
