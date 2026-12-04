using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

[TestClass]
public class ScRadioStepperTests
{
    private static readonly int Min = ScRadioStepper.IntercomMin;
    private static readonly int Max = ScRadioStepper.IntercomMax;

    [TestMethod]
    public void Intercom_range_is_1_to_30_like_before()
    {
        Assert.AreEqual((1, 30), (Min, Max));
    }

    [TestMethod]
    public void Step_moves_one_and_stops_at_the_limits()
    {
        Assert.AreEqual(6, ScRadioStepper.Step(5, 1, Min, Max));
        Assert.AreEqual(4, ScRadioStepper.Step(5, -1, Min, Max));
        Assert.AreEqual(Max, ScRadioStepper.Step(Max, 1, Min, Max));
        Assert.AreEqual(Min, ScRadioStepper.Step(Min, -1, Min, Max));
    }

    [TestMethod]
    public void Clamp_pulls_out_of_range_values_in()
    {
        Assert.AreEqual(Min, ScRadioStepper.Clamp(0, Min, Max));
        Assert.AreEqual(Min, ScRadioStepper.Clamp(-7, Min, Max));
        Assert.AreEqual(Max, ScRadioStepper.Clamp(31, Min, Max));
        Assert.AreEqual(12, ScRadioStepper.Clamp(12, Min, Max));
    }

    [TestMethod]
    public void Left_arrow_is_off_only_at_the_minimum()
    {
        Assert.IsFalse(ScRadioStepper.CanDecrease(Min, Min));
        Assert.IsTrue(ScRadioStepper.CanDecrease(Min + 1, Min));
        Assert.IsTrue(ScRadioStepper.CanDecrease(Max, Min));
    }

    [TestMethod]
    public void Right_arrow_is_off_only_at_the_maximum()
    {
        Assert.IsFalse(ScRadioStepper.CanIncrease(Max, Max));
        Assert.IsTrue(ScRadioStepper.CanIncrease(Max - 1, Max));
        Assert.IsTrue(ScRadioStepper.CanIncrease(Min, Max));
    }
}
