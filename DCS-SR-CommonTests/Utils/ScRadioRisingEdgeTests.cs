using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

[TestClass]
public class ScRadioRisingEdgeTests
{
    // Cada elemento es un sondeo (cada 40 ms); devuelve cuantas veces se actua.
    private static int Actions(params bool[] polls)
    {
        var edge = new ScRadioRisingEdge();
        var n = 0;
        foreach (var p in polls)
            if (edge.Update(p))
                n++;
        return n;
    }

    [TestMethod]
    public void Idle_key_never_acts()
    {
        Assert.AreEqual(0, Actions(false, false, false, false));
    }

    [TestMethod]
    public void Short_press_acts_once()
    {
        Assert.AreEqual(1, Actions(false, true, false, false));
    }

    [TestMethod]
    public void Held_key_acts_once_however_long_it_is_held()
    {
        // 2 s mantenida = 50 sondeos: antes alternaba de nuevo a los 500 ms
        var polls = new bool[60];
        for (var i = 5; i < 55; i++) polls[i] = true;
        Assert.AreEqual(1, Actions(polls));
    }

    [TestMethod]
    public void Two_quick_presses_act_twice_with_no_time_filter()
    {
        // pulsar, soltar y pulsar otra vez en 80 ms
        Assert.AreEqual(2, Actions(true, false, true, false));
        Assert.AreEqual(3, Actions(true, false, true, false, true, false));
    }

    [TestMethod]
    public void Key_already_down_at_start_acts_once_when_polling_begins()
    {
        Assert.AreEqual(1, Actions(true, true, true));
    }
}
