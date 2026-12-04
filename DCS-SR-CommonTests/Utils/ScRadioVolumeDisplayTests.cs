using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

[TestClass]
public class ScRadioVolumeDisplayTests
{
    [TestMethod]
    public void Volume_to_whole_percent()
    {
        Assert.AreEqual(0, ScRadioVolumeDisplay.FromVolume(0.0));
        Assert.AreEqual(90, ScRadioVolumeDisplay.FromVolume(0.9f));
        Assert.AreEqual(100, ScRadioVolumeDisplay.FromVolume(1.0));
        Assert.AreEqual(50, ScRadioVolumeDisplay.FromVolume(0.5));
        Assert.AreEqual(1, ScRadioVolumeDisplay.FromVolume(0.01));
    }

    [TestMethod]
    public void Slider_value_rounds_like_the_user_sees_it()
    {
        Assert.AreEqual(0, ScRadioVolumeDisplay.ToPercent(0.4));
        Assert.AreEqual(1, ScRadioVolumeDisplay.ToPercent(0.5));
        Assert.AreEqual(90, ScRadioVolumeDisplay.ToPercent(89.6));
        Assert.AreEqual(91, ScRadioVolumeDisplay.ToPercent(90.5));
    }

    [TestMethod]
    public void Out_of_range_and_nan_are_clamped()
    {
        Assert.AreEqual(0, ScRadioVolumeDisplay.ToPercent(-5));
        Assert.AreEqual(100, ScRadioVolumeDisplay.ToPercent(250));
        Assert.AreEqual(0, ScRadioVolumeDisplay.ToPercent(double.NaN));
        Assert.AreEqual(100, ScRadioVolumeDisplay.FromVolume(1.7));
    }

    [TestMethod]
    public void Icon_is_muted_at_zero_low_below_half_and_high_from_half()
    {
        Assert.AreEqual(ScRadioVolumeIcon.Muted, ScRadioVolumeDisplay.IconFor(0));
        Assert.AreEqual(ScRadioVolumeIcon.Low, ScRadioVolumeDisplay.IconFor(1));
        Assert.AreEqual(ScRadioVolumeIcon.Low, ScRadioVolumeDisplay.IconFor(25));
        Assert.AreEqual(ScRadioVolumeIcon.Low, ScRadioVolumeDisplay.IconFor(49));
        Assert.AreEqual(ScRadioVolumeIcon.High, ScRadioVolumeDisplay.IconFor(50));
        Assert.AreEqual(ScRadioVolumeIcon.High, ScRadioVolumeDisplay.IconFor(100));
    }

    [TestMethod]
    public void A_tiny_volume_that_shows_as_zero_percent_is_muted()
    {
        // 0,3 % se enseña como 0%: tachado, igual que la regla de "Hablan en" para volumen 0
        var percent = ScRadioVolumeDisplay.FromVolume(0.003);
        Assert.AreEqual(0, percent);
        Assert.AreEqual(ScRadioVolumeIcon.Muted, ScRadioVolumeDisplay.IconFor(percent));
    }

    [TestMethod]
    public void Each_level_has_its_own_glyph()
    {
        var muted = ScRadioVolumeDisplay.GlyphFor(ScRadioVolumeIcon.Muted);
        var low = ScRadioVolumeDisplay.GlyphFor(ScRadioVolumeIcon.Low);
        var high = ScRadioVolumeDisplay.GlyphFor(ScRadioVolumeIcon.High);
        Assert.AreEqual(3, new System.Collections.Generic.HashSet<string> { muted, low, high }.Count);
        Assert.AreEqual("", muted);
    }

    [TestMethod]
    public void Percent_text_has_no_decimals_and_no_space()
    {
        Assert.AreEqual("90%", ScRadioVolumeDisplay.PercentText(ScRadioVolumeDisplay.FromVolume(0.9)));
        Assert.AreEqual("0%", ScRadioVolumeDisplay.PercentText(0));
        Assert.AreEqual("100%", ScRadioVolumeDisplay.PercentText(100));
    }
}
