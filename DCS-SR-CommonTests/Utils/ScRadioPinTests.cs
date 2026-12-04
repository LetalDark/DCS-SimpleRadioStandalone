using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

[TestClass]
public class ScRadioPinTests
{
    // Imita RadioHelper.SelectRadio: pedir una radio la selecciona salvo que haya otra fijada.
    private sealed class Panel
    {
        public readonly ScRadioPinState Pin = new();
        public int Selected = 1;

        public bool Select(int radioId)
        {
            if (!Pin.AllowsSelect(radioId)) return false;
            Selected = radioId;
            return true;
        }

        // Imita el atajo "Fijar radio": fija la seleccionada ahora, o la suelta.
        public void PressPin() => Pin.Toggle(Selected);
    }

    [TestMethod]
    public void Starts_released_and_every_selection_works()
    {
        var panel = new Panel();
        Assert.IsFalse(panel.Pin.IsPinned);
        Assert.AreEqual(-1, panel.Pin.PinnedId);

        for (var id = 0; id <= 10; id++)
        {
            Assert.IsTrue(panel.Select(id));
            Assert.AreEqual(id, panel.Selected);
        }
    }

    [TestMethod]
    public void Pressing_pins_the_radio_selected_at_that_moment()
    {
        var panel = new Panel();
        panel.Select(4);
        panel.PressPin();

        Assert.IsTrue(panel.Pin.IsPinned);
        Assert.AreEqual(4, panel.Pin.PinnedId);
        Assert.IsTrue(panel.Pin.IsPinnedRadio(4));
        Assert.IsFalse(panel.Pin.IsPinnedRadio(3));
    }

    [TestMethod]
    public void While_pinned_selecting_another_radio_changes_nothing()
    {
        var panel = new Panel();
        panel.Select(4);
        panel.PressPin();

        // atajos de seleccionar radio 1..10, intercom y clic en el panel: todo pasa por Select
        for (var id = 0; id <= 10; id++)
        {
            if (id == 4) continue;
            Assert.IsFalse(panel.Select(id), "radio " + id);
            Assert.AreEqual(4, panel.Selected, "radio " + id);
        }

        // elegir la propia radio fijada no cambia nada tampoco
        Assert.IsTrue(panel.Select(4));
        Assert.AreEqual(4, panel.Selected);
        Assert.AreEqual(4, panel.Pin.PinnedId);
    }

    [TestMethod]
    public void Releasing_makes_selection_work_again()
    {
        var panel = new Panel();
        panel.Select(4);
        panel.PressPin();
        Assert.IsFalse(panel.Select(7));

        panel.PressPin(); // otra vez: se suelta
        Assert.IsFalse(panel.Pin.IsPinned);
        Assert.IsTrue(panel.Select(7));
        Assert.AreEqual(7, panel.Selected);

        // y se puede fijar de nuevo la nueva
        panel.PressPin();
        Assert.AreEqual(7, panel.Pin.PinnedId);
        Assert.IsFalse(panel.Select(2));
        Assert.AreEqual(7, panel.Selected);
    }

    [TestMethod]
    public void Intercom_can_be_the_pinned_radio()
    {
        var panel = new Panel();
        panel.Select(0);
        panel.PressPin();
        Assert.IsTrue(panel.Pin.IsPinnedRadio(0));
        Assert.IsFalse(panel.Select(1));
        Assert.AreEqual(0, panel.Selected);
    }

    [TestMethod]
    public void Pressing_without_a_selected_radio_pins_nothing()
    {
        var state = new ScRadioPinState();
        Assert.IsFalse(state.Toggle(-1)); // desconectado
        Assert.IsFalse(state.IsPinned);
        Assert.IsTrue(state.AllowsSelect(3));
    }

    [TestMethod]
    public void Pressing_while_pinned_releases_whatever_is_selected_now()
    {
        var state = new ScRadioPinState();
        Assert.IsTrue(state.Toggle(3));
        Assert.IsFalse(state.Toggle(-1)); // suelta aunque ya no haya seleccion
        Assert.IsFalse(state.IsPinned);
    }

    [TestMethod]
    public void Release_clears_the_pin_and_a_new_state_starts_released()
    {
        var state = new ScRadioPinState();
        state.Toggle(5);
        state.Release();
        Assert.IsFalse(state.IsPinned);
        Assert.IsTrue(state.AllowsSelect(2));

        // "no se recuerda al reabrir": un estado nuevo arranca suelto
        state.Toggle(5);
        Assert.IsFalse(new ScRadioPinState().IsPinned);
    }

    [TestMethod]
    public void ResolveSelection_keeps_the_current_radio_while_pinned()
    {
        var state = new ScRadioPinState();
        Assert.AreEqual(6, state.ResolveSelection(2, 6));
        state.Toggle(2);
        Assert.AreEqual(2, state.ResolveSelection(2, 6));
        Assert.AreEqual(2, state.ResolveSelection(2, 2));
        state.Toggle(2);
        Assert.AreEqual(6, state.ResolveSelection(2, 6));
    }
}
