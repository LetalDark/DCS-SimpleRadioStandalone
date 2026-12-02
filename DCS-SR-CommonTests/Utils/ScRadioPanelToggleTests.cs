using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

[TestClass]
public class ScRadioPanelToggleTests
{
    [TestMethod]
    public void Without_panel_it_is_created()
    {
        Assert.AreEqual(ScRadioPanelAction.Create, ScRadioPanelToggle.Decide(false, false, false));
        Assert.AreEqual(ScRadioPanelAction.Create, ScRadioPanelToggle.Decide(false, true, true));
    }

    [TestMethod]
    public void Visible_panel_is_hidden_never_closed_or_recreated()
    {
        Assert.AreEqual(ScRadioPanelAction.Hide, ScRadioPanelToggle.Decide(true, true, false));
    }

    [TestMethod]
    public void Minimised_or_hidden_panel_is_shown_again_not_recreated()
    {
        // minimizada (su boton en la barra de tareas sigue ahi)
        Assert.AreEqual(ScRadioPanelAction.Show, ScRadioPanelToggle.Decide(true, true, true));
        // oculta (sin boton en la barra de tareas)
        Assert.AreEqual(ScRadioPanelAction.Show, ScRadioPanelToggle.Decide(true, false, false));
        Assert.AreEqual(ScRadioPanelAction.Show, ScRadioPanelToggle.Decide(true, false, true));
    }

    [TestMethod]
    public void Two_presses_return_to_the_start()
    {
        // oculta -> mostrar -> ocultar: nunca crea otro panel
        var visible = true;
        for (var i = 0; i < 6; i++)
        {
            var action = ScRadioPanelToggle.Decide(true, visible, !visible);
            Assert.AreEqual(visible ? ScRadioPanelAction.Hide : ScRadioPanelAction.Show, action);
            visible = !visible;
        }
    }
}
