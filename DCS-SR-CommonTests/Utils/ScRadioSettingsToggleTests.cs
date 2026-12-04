using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

[TestClass]
public class ScRadioSettingsToggleTests
{
    [TestMethod]
    public void Hidden_or_minimized_settings_are_shown()
    {
        Assert.AreEqual(ScRadioSettingsAction.Show, ScRadioSettingsToggle.Decide(false, false, false));
        Assert.AreEqual(ScRadioSettingsAction.Show, ScRadioSettingsToggle.Decide(false, false, true));
        Assert.AreEqual(ScRadioSettingsAction.Show, ScRadioSettingsToggle.Decide(true, true, true));
    }

    [TestMethod]
    public void Open_but_not_in_front_is_brought_to_front()
    {
        Assert.AreEqual(ScRadioSettingsAction.Show, ScRadioSettingsToggle.Decide(true, false, false));
    }

    [TestMethod]
    public void Open_and_in_front_is_hidden()
    {
        Assert.AreEqual(ScRadioSettingsAction.Hide, ScRadioSettingsToggle.Decide(true, false, true));
    }
}
