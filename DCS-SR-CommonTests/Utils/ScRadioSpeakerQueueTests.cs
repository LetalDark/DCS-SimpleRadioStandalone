using System.Linq;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

[TestClass]
public class ScRadioSpeakerQueueTests
{
    // Reloj a mano y medida de "1 de ancho por letra": el ancho de los ejemplos se cuenta en letras (nicks inventados).
    private sealed class Radio
    {
        public long Now;
        public readonly ScRadioSpeakerQueue Queue;

        public Radio()
        {
            Queue = new ScRadioSpeakerQueue(() => Now, text => text.Length);
        }

        // Pasa a ese instante y dice quien suena en el.
        public string At(long ms, double width, params string[] speaking)
        {
            Now = ms;
            return Queue.Update(speaking.Select(n => new ScRadioSpeaker(n, n, false)), width);
        }
    }

    private const double Width = 14; // "Alder, Brisa" (12) cabe; "Alder, Brisa, Cobra" (19) no

    [TestMethod]
    public void Nobody_speaking_shows_nothing_so_the_frequency_stays()
    {
        var radio = new Radio();
        Assert.AreEqual("", radio.At(0, Width));
        Assert.AreEqual(0, radio.Queue.Shown.Count);
    }

    [TestMethod]
    public void One_speaker_shows_the_nick()
    {
        var radio = new Radio();
        Assert.AreEqual("Alder", radio.At(0, Width, "Alder"));
    }

    [TestMethod]
    public void Several_speakers_are_separated_by_commas_and_the_newest_is_on_the_right()
    {
        var radio = new Radio();
        Assert.AreEqual("Alder", radio.At(0, Width, "Alder"));
        Assert.AreEqual("Alder, Brisa", radio.At(80, Width, "Alder", "Brisa"));
        Assert.AreEqual("Alder, Brisa", radio.At(160, Width, "Brisa", "Alder"), "the order does not depend on how they come");
    }

    [TestMethod]
    public void The_order_is_when_each_one_started_not_alphabetical()
    {
        var radio = new Radio();
        radio.At(0, 30, "Brisa");
        Assert.AreEqual("Brisa, Cobra", radio.At(80, 30, "Brisa", "Cobra"));
        Assert.AreEqual("Brisa, Cobra, Alder", radio.At(160, 30, "Alder", "Cobra", "Brisa"));
    }

    [TestMethod]
    public void When_a_new_one_does_not_fit_the_oldest_leaves()
    {
        var radio = new Radio();
        radio.At(0, Width, "Alder");
        radio.At(100, Width, "Alder", "Brisa");
        Assert.AreEqual("Alder, Brisa", radio.At(2000, Width, "Alder", "Brisa"));
        Assert.AreEqual("Brisa, Cobra", radio.At(2080, Width, "Alder", "Brisa", "Cobra"));
    }

    [TestMethod]
    public void Someone_who_speaks_again_counts_as_new_and_pushes_the_oldest_out()
    {
        var radio = new Radio();
        radio.At(0, Width, "Alder");
        radio.At(100, Width, "Alder", "Brisa");
        radio.At(2000, Width, "Alder", "Brisa", "Cobra"); // "Brisa, Cobra"
        // Alder se calla (ya no estaba en pantalla) y vuelve a hablar mas tarde
        radio.At(2200, Width, "Brisa", "Cobra");
        Assert.AreEqual("Brisa, Cobra", radio.At(3000, Width, "Brisa", "Cobra"));
        Assert.AreEqual("Cobra, Alder", radio.At(3600, Width, "Brisa", "Cobra", "Alder"));
    }

    [TestMethod]
    public void Someone_who_was_pushed_out_but_keeps_talking_does_not_come_back_over_the_others()
    {
        var radio = new Radio();
        radio.At(0, Width, "Alder");
        radio.At(100, Width, "Alder", "Brisa");
        var text = radio.At(2000, Width, "Alder", "Brisa", "Cobra");
        Assert.AreEqual("Brisa, Cobra", text);
        Assert.AreEqual("Brisa, Cobra", radio.At(5000, Width, "Alder", "Brisa", "Cobra"), "Alder is older: he cannot push anybody out");
    }

    [TestMethod]
    public void Someone_who_was_pushed_out_but_keeps_talking_takes_a_free_place_by_his_start_time()
    {
        var radio = new Radio();
        radio.At(0, Width, "Alder");
        radio.At(100, Width, "Alder", "Brisa");
        radio.At(2000, Width, "Alder", "Brisa", "Cobra"); // "Brisa, Cobra"
        radio.At(2500, Width, "Alder", "Cobra");          // Brisa se calla: sigue 1,5 s en pantalla desde 100, ya cumplido
        Assert.AreEqual("Alder, Cobra", radio.At(2580, Width, "Alder", "Cobra"));
    }

    [TestMethod]
    public void If_the_one_who_should_leave_has_not_had_1_5_s_the_new_one_waits()
    {
        var radio = new Radio();
        radio.At(0, Width, "Alder", "Brisa");
        Assert.AreEqual("Alder, Brisa", radio.At(500, Width, "Alder", "Brisa", "Cobra"));
        Assert.AreEqual("Alder, Brisa", radio.At(1499, Width, "Alder", "Brisa", "Cobra"));
        Assert.AreEqual("Brisa, Cobra", radio.At(1500, Width, "Alder", "Brisa", "Cobra"));
    }

    [TestMethod]
    public void A_new_one_that_goes_quiet_before_getting_a_place_never_shows()
    {
        var radio = new Radio();
        radio.At(0, Width, "Alder", "Brisa");
        radio.At(500, Width, "Alder", "Brisa", "Cobra");
        Assert.AreEqual("Alder, Brisa", radio.At(900, Width, "Alder", "Brisa"));
        Assert.AreEqual("Alder, Brisa", radio.At(2000, Width, "Alder", "Brisa"));
    }

    [TestMethod]
    public void When_someone_goes_quiet_the_nick_goes_after_1_5_s_and_the_others_stay()
    {
        var radio = new Radio();
        radio.At(0, Width, "Alder", "Brisa");
        Assert.AreEqual("Alder, Brisa", radio.At(300, Width, "Brisa"), "quiet at 0,3 s: still there");
        Assert.AreEqual("Alder, Brisa", radio.At(1499, Width, "Brisa"));
        Assert.AreEqual("Brisa", radio.At(1500, Width, "Brisa"));
    }

    [TestMethod]
    public void The_1_5_s_counts_from_when_the_nick_appeared_so_a_long_talker_goes_as_soon_as_he_is_quiet()
    {
        var radio = new Radio();
        radio.At(0, Width, "Alder");
        Assert.AreEqual("Alder", radio.At(3000, Width, "Alder")); // lleva 3 s hablando
        Assert.AreEqual("", radio.At(3080, Width));               // se calla: ya cumplio su tiempo
    }

    [TestMethod]
    public void Without_anyone_the_text_is_empty_again_so_the_frequency_comes_back()
    {
        var radio = new Radio();
        radio.At(0, Width, "Alder", "Brisa");
        Assert.AreEqual("Alder, Brisa", radio.At(100, Width));
        Assert.AreEqual("Alder, Brisa", radio.At(1499, Width));
        Assert.AreEqual("", radio.At(1500, Width));
        Assert.AreEqual(0, radio.Queue.Shown.Count);
    }

    [TestMethod]
    public void A_short_transmission_stays_1_5_s_on_screen()
    {
        var radio = new Radio();
        Assert.AreEqual("Alder", radio.At(0, Width, "Alder"));
        Assert.AreEqual("Alder", radio.At(80, Width));
        Assert.AreEqual("Alder", radio.At(1000, Width));
        Assert.AreEqual("", radio.At(1500, Width));
    }

    [TestMethod]
    public void Speaking_again_while_still_on_screen_moves_to_the_right()
    {
        var radio = new Radio();
        radio.At(0, Width, "Alder", "Brisa");
        radio.At(200, Width, "Brisa");                 // Alder se calla
        Assert.AreEqual("Alder, Brisa", radio.At(300, Width, "Brisa"));
        Assert.AreEqual("Brisa, Alder", radio.At(600, Width, "Brisa", "Alder"));
    }

    [TestMethod]
    public void A_single_nick_that_does_not_fit_is_cut_with_an_ellipsis()
    {
        var radio = new Radio();
        var text = radio.At(0, 10, "Aaaaaaaaaaaaaaaa"); // 16 letras en 10
        Assert.AreEqual("Aaaaaaaaa…", text);
        Assert.IsTrue(text.Length <= 10);
    }

    [TestMethod]
    public void A_nick_that_fits_alone_is_not_cut_even_if_it_fills_the_width()
    {
        var radio = new Radio();
        Assert.AreEqual("Aaaaaaaaaa", radio.At(0, 10, "Aaaaaaaaaa"));
    }

    [TestMethod]
    public void A_long_nick_alone_makes_room_for_a_short_one_only_by_the_same_rules()
    {
        var radio = new Radio();
        radio.At(0, 10, "Aaaaaaaaaaaaaaaa");
        // el largo (cortado) no ha cumplido 1,5 s: el nuevo espera
        Assert.AreEqual("Aaaaaaaaa…", radio.At(500, 10, "Aaaaaaaaaaaaaaaa", "Alder"));
        Assert.AreEqual("Alder", radio.At(1500, 10, "Aaaaaaaaaaaaaaaa", "Alder"));
    }

    [TestMethod]
    public void Each_radio_has_its_own_list()
    {
        var one = new Radio();
        var two = new Radio();
        one.At(0, Width, "Alder");
        two.At(0, Width, "Brisa");
        Assert.AreEqual("Alder", one.At(80, Width, "Alder"));
        Assert.AreEqual("Brisa", two.At(80, Width, "Brisa"));
        Assert.AreEqual("Brisa", two.Queue.Shown.Single());
    }

    [TestMethod]
    public void The_same_player_twice_or_without_a_nick_is_ignored()
    {
        var radio = new Radio();
        radio.Now = 0;
        var text = radio.Queue.Update(new[]
        {
            new ScRadioSpeaker("a", "Alder", false), new ScRadioSpeaker("a", "Alder", false),
            new ScRadioSpeaker("b", "", false), new ScRadioSpeaker(null, "Fantasma", false)
        }, Width);
        Assert.AreEqual("Alder", text);
    }

    [TestMethod]
    public void Two_players_with_the_same_nick_are_two_entries()
    {
        var radio = new Radio();
        var text = radio.Queue.Update(new[] { new ScRadioSpeaker("a", "Alder", false), new ScRadioSpeaker("b", "Alder", false) }, Width);
        Assert.AreEqual("Alder, Alder", text);
    }

    [TestMethod]
    public void If_the_width_shrinks_the_oldest_leaves_at_once()
    {
        var radio = new Radio();
        radio.At(0, 30, "Alder", "Brisa", "Cobra");
        Assert.AreEqual("Brisa, Cobra", radio.At(80, 14, "Alder", "Brisa", "Cobra"));
    }

    [TestMethod]
    public void The_color_flag_follows_the_newest_nick()
    {
        var radio = new Radio();
        radio.Now = 0;
        radio.Queue.Update(new[] { new ScRadioSpeaker("a", "Alder", true) }, Width);
        Assert.IsTrue(radio.Queue.Secondary);
        radio.Now = 100;
        radio.Queue.Update(new[] { new ScRadioSpeaker("a", "Alder", true), new ScRadioSpeaker("b", "Brisa", false) }, Width);
        Assert.IsFalse(radio.Queue.Secondary);
    }

    [TestMethod]
    public void Reset_empties_the_list()
    {
        var radio = new Radio();
        radio.At(0, Width, "Alder");
        radio.Queue.Reset();
        Assert.AreEqual("", radio.At(10, Width));
    }
}
