using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

[TestClass]
public class ScRadioMuteTests
{
    // Estado de una radio tal como lo lleva el panel: volumen de la barra (0..1) y si esta silenciada.
    private struct Radio
    {
        public float Volume;
        public bool Muted;

        public void Speaker() => (Volume, Muted) = ScRadioMute.Toggle(Volume, Muted);
        public void MoveBar(float v) => (Volume, Muted) = ScRadioMute.MoveBar(v);
        public float Heard => ScRadioMute.Effective(Volume, Muted);
        public int Percent => ScRadioMute.Percent(Volume * 100.0, Muted);
    }

    [TestMethod]
    public void A_radio_that_was_not_muted_is_audible_at_its_bar_volume()
    {
        var radio = new Radio { Volume = 0.6f };
        Assert.AreEqual(0.6f, radio.Heard);
        Assert.AreEqual(60, radio.Percent);
    }

    [TestMethod]
    public void Pressing_the_speaker_mutes_without_moving_the_bar()
    {
        var radio = new Radio { Volume = 0.6f };
        radio.Speaker();

        Assert.IsTrue(radio.Muted);
        Assert.AreEqual(0.6f, radio.Volume); // la barra se queda donde estaba
        Assert.AreEqual(0f, radio.Heard);
        Assert.AreEqual(0, radio.Percent);
    }

    [TestMethod]
    public void Pressing_the_speaker_again_gives_back_the_bar_volume()
    {
        var radio = new Radio { Volume = 0.35f };
        radio.Speaker();
        radio.Speaker();

        Assert.IsFalse(radio.Muted);
        Assert.AreEqual(0.35f, radio.Volume);
        Assert.AreEqual(0.35f, radio.Heard);
        Assert.AreEqual(35, radio.Percent);
    }

    [TestMethod]
    public void Mute_and_unmute_can_be_repeated_without_losing_the_volume()
    {
        var radio = new Radio { Volume = 0.8f };
        for (var i = 0; i < 5; i++)
        {
            radio.Speaker();
            Assert.AreEqual(0f, radio.Heard);
            radio.Speaker();
            Assert.AreEqual(0.8f, radio.Heard);
        }
    }

    [TestMethod]
    public void Pressing_the_speaker_on_a_radio_at_zero_raises_it_to_100()
    {
        var radio = new Radio { Volume = 0f };
        radio.Speaker();

        Assert.IsFalse(radio.Muted);
        Assert.AreEqual(1f, radio.Volume);
        Assert.AreEqual(100, radio.Percent);
    }

    [TestMethod]
    public void A_bar_that_shows_zero_percent_counts_as_zero()
    {
        // 0,4 % se ve como 0 %: no hay nada que silenciar, sube al 100 %
        var radio = new Radio { Volume = 0.004f };
        radio.Speaker();

        Assert.IsFalse(radio.Muted);
        Assert.AreEqual(1f, radio.Volume);
    }

    [TestMethod]
    public void A_muted_radio_with_the_bar_at_zero_comes_back_at_100()
    {
        // no deberia pasar (silenciar al 0 % no silencia), pero no puede dejar la radio sorda al quitar el silencio
        var radio = new Radio { Volume = 0f, Muted = true };
        radio.Speaker();

        Assert.IsFalse(radio.Muted);
        Assert.AreEqual(1f, radio.Volume);
    }

    [TestMethod]
    public void Moving_the_bar_while_muted_removes_the_mute()
    {
        var radio = new Radio { Volume = 0.6f };
        radio.Speaker();
        radio.MoveBar(0.3f);

        Assert.IsFalse(radio.Muted);
        Assert.AreEqual(0.3f, radio.Volume);
        Assert.AreEqual(0.3f, radio.Heard);
        Assert.AreEqual(30, radio.Percent);
    }

    [TestMethod]
    public void Moving_the_bar_to_zero_while_muted_leaves_it_unmuted_at_zero()
    {
        var radio = new Radio { Volume = 0.6f };
        radio.Speaker();
        radio.MoveBar(0f);

        Assert.IsFalse(radio.Muted);
        Assert.AreEqual(0f, radio.Volume);
        Assert.AreEqual(0, radio.Percent);
    }

    [TestMethod]
    public void Moving_the_bar_without_mute_just_sets_the_volume()
    {
        var radio = new Radio { Volume = 1f };
        radio.MoveBar(0.5f);

        Assert.IsFalse(radio.Muted);
        Assert.AreEqual(0.5f, radio.Volume);
    }

    [TestMethod]
    public void The_bar_volume_is_kept_between_zero_and_one()
    {
        Assert.AreEqual(1f, ScRadioMute.MoveBar(1.7f).Volume);
        Assert.AreEqual(0f, ScRadioMute.MoveBar(-3f).Volume);
        Assert.AreEqual(0f, ScRadioMute.MoveBar(float.NaN).Volume);
    }

    [TestMethod]
    public void Percent_shows_zero_only_while_muted_and_follows_the_bar_otherwise()
    {
        Assert.AreEqual(0, ScRadioMute.Percent(73, true));
        Assert.AreEqual(73, ScRadioMute.Percent(73, false));
        Assert.AreEqual(0, ScRadioMute.Percent(0, false));
    }

    [TestMethod]
    public void The_speaker_icon_is_crossed_out_while_muted()
    {
        var muted = ScRadioVolumeDisplay.IconFor(ScRadioMute.Percent(90, true));
        var normal = ScRadioVolumeDisplay.IconFor(ScRadioMute.Percent(90, false));

        Assert.AreEqual(ScRadioVolumeIcon.Muted, muted);
        Assert.AreEqual(ScRadioVolumeIcon.High, normal);
    }

    [TestMethod]
    public void Effective_volume_of_a_muted_radio_is_zero_whatever_the_bar_says()
    {
        Assert.AreEqual(0f, ScRadioMute.Effective(1f, true));
        Assert.AreEqual(0f, ScRadioMute.Effective(0f, true));
        Assert.AreEqual(0.25f, ScRadioMute.Effective(0.25f, false));
    }
}
