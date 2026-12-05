using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

// SC-Radio: memoria de radios entre conexiones EAM (logica pura: que se guarda, que se restaura y que no, y el archivo).
[TestClass]
public class ScRadioRadioMemoryTests
{
    private string _dir;

    [TestInitialize]
    public void Setup()
    {
        _dir = Path.Combine(Path.GetTempPath(), "scradio-radios-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    [TestCleanup]
    public void Cleanup()
    {
        try
        {
            Directory.Delete(_dir, true);
        }
        catch (IOException)
        {
        }
    }

    private string File1 => Path.Combine(_dir, ScRadioRadioMemory.FileName);

    private static readonly ScRadioDefinition GlobalDef =
        new("Global", (int)Modulation.FM, 101000000, 101999999, 1, 1);

    private static readonly IReadOnlyList<ScRadioChannel> Channels = new[]
    {
        new ScRadioChannel(1, 101000000, "1: Radio"),
        new ScRadioChannel(2, 101500000, "2: Mision"),
        new ScRadioChannel(3, 101750000, "3: Guardia")
    };

    private static ScRadioLiveRadio Live(
        int index = 1, ScRadioDefinition def = null, double freq = 101000000, int channel = 1, bool enc = false,
        int encKey = 1, float volume = 1f, bool muted = false, int liveEncMode = 1, int liveVolMode = 1,
        IReadOnlyList<ScRadioChannel> channels = null) =>
        new(index, def ?? GlobalDef, freq, channel, enc, encKey, volume, muted, liveEncMode, liveVolMode,
            channels ?? Channels);

    // ----------------------------------------------------------- guardar y restaurar

    [TestMethod]
    public void A_radio_on_a_channel_goes_back_to_that_channel()
    {
        var live = Live(freq: 101500000, channel: 2, enc: true, encKey: 17, volume: 0.4f);
        var entry = ScRadioRadioMemory.Capture(live, null);

        Assert.AreEqual("Mision", entry.ChannelText); // sin el numero
        // al reconectar la radio vuelve a estar como la define el archivo (canal 1)
        var plan = ScRadioRadioMemory.Plan(entry, Live());

        Assert.IsTrue(plan.ApplyFrequency);
        Assert.AreEqual(2, plan.Channel);
        Assert.AreEqual(101500000, plan.Freq);
        Assert.IsTrue(plan.ApplyEncryption);
        Assert.IsTrue(plan.Enc);
        Assert.AreEqual(17, plan.EncKey);
        Assert.IsTrue(plan.ApplyVolume);
        Assert.AreEqual(0.4f, plan.Volume);
        Assert.IsFalse(plan.Muted);
    }

    [TestMethod]
    public void A_channel_that_changed_number_but_not_text_or_frequency_is_still_found()
    {
        var entry = ScRadioRadioMemory.Capture(Live(freq: 101500000, channel: 2), null);
        var renumbered = new[]
        {
            new ScRadioChannel(1, 101500000, "1: Mision"),
            new ScRadioChannel(2, 101000000, "2: Radio")
        };

        var plan = ScRadioRadioMemory.Plan(entry, Live(channels: renumbered));

        Assert.IsTrue(plan.ApplyFrequency);
        Assert.AreEqual(1, plan.Channel);
    }

    [TestMethod]
    public void A_channel_no_longer_in_the_list_is_not_restored_but_the_rest_is()
    {
        var entry = ScRadioRadioMemory.Capture(Live(freq: 101500000, channel: 2, enc: true, encKey: 9, volume: 0.3f), null);
        var withoutIt = new[] { new ScRadioChannel(1, 101000000, "1: Radio") };

        var plan = ScRadioRadioMemory.Plan(entry, Live(channels: withoutIt));

        Assert.IsFalse(plan.ApplyFrequency);
        Assert.IsTrue(plan.ApplyEncryption);
        Assert.IsTrue(plan.ApplyVolume);
    }

    [TestMethod]
    public void A_channel_with_the_same_text_but_another_frequency_is_not_restored()
    {
        var entry = ScRadioRadioMemory.Capture(Live(freq: 101500000, channel: 2), null);
        var moved = new[] { new ScRadioChannel(2, 101600000, "2: Mision") };

        Assert.IsFalse(ScRadioRadioMemory.Plan(entry, Live(channels: moved)).ApplyFrequency);
    }

    [TestMethod]
    public void A_channel_with_the_same_frequency_but_another_text_is_not_restored()
    {
        var entry = ScRadioRadioMemory.Capture(Live(freq: 101500000, channel: 2), null);
        var renamed = new[] { new ScRadioChannel(2, 101500000, "2: Otra cosa") };

        Assert.IsFalse(ScRadioRadioMemory.Plan(entry, Live(channels: renamed)).ApplyFrequency);
    }

    [TestMethod]
    public void A_free_frequency_is_restored_inside_the_limits_only()
    {
        var entry = ScRadioRadioMemory.Capture(Live(freq: 101234000, channel: -1), null);
        Assert.AreEqual(-1, entry.Channel);

        var plan = ScRadioRadioMemory.Plan(entry, Live());
        Assert.IsTrue(plan.ApplyFrequency);
        Assert.AreEqual(-1, plan.Channel);
        Assert.AreEqual(101234000, plan.Freq);

        // mismo nombre y limites pero el archivo guardado trae una frecuencia fuera (se estropeo): no se aplica
        var outside = entry with { Freq = 150000000 };
        Assert.IsFalse(ScRadioRadioMemory.Plan(outside, Live()).ApplyFrequency);
    }

    [TestMethod]
    public void A_channel_that_cannot_be_named_is_kept_as_a_free_frequency()
    {
        var entry = ScRadioRadioMemory.Capture(Live(freq: 101500000, channel: 2, channels: new List<ScRadioChannel>()), null);
        Assert.AreEqual(-1, entry.Channel);
        Assert.AreEqual(101500000, entry.Freq);
    }

    [TestMethod]
    public void While_the_channel_list_is_not_available_the_known_channel_is_kept()
    {
        var first = ScRadioRadioMemory.Capture(Live(freq: 101500000, channel: 2), null);
        var again = ScRadioRadioMemory.Capture(Live(freq: 101500000, channel: 2, channels: new List<ScRadioChannel>()), first);

        Assert.AreEqual(first, again);
    }

    [TestMethod]
    [DataRow("name")]
    [DataRow("modulation")]
    [DataRow("min")]
    [DataRow("max")]
    [DataRow("freqMode")]
    [DataRow("encMode")]
    public void A_radio_whose_definition_changed_gets_nothing_back(string what)
    {
        var entry = ScRadioRadioMemory.Capture(Live(freq: 101500000, channel: 2, enc: true, encKey: 5, volume: 0.2f), null);
        var changed = what switch
        {
            "name" => GlobalDef with { Name = "Global 2" },
            "modulation" => GlobalDef with { Modulation = (int)Modulation.AM },
            "min" => GlobalDef with { FreqMin = 100000000 },
            "max" => GlobalDef with { FreqMax = 109999999 },
            "freqMode" => GlobalDef with { FreqMode = 0 },
            _ => GlobalDef with { EncMode = 0 }
        };

        Assert.IsTrue(ScRadioRadioMemory.Plan(entry, Live(def: changed)).IsEmpty);
    }

    [TestMethod]
    public void The_radio_in_another_position_gets_nothing_back()
    {
        var entry = ScRadioRadioMemory.Capture(Live(index: 2, volume: 0.2f), null);
        Assert.IsTrue(ScRadioRadioMemory.Plan(entry, Live(index: 3, volume: 1f)).IsEmpty);
    }

    [TestMethod]
    public void Encryption_is_restored_only_while_the_radio_encrypts_from_the_panel()
    {
        var entry = ScRadioRadioMemory.Capture(Live(enc: true, encKey: 40), null);

        // el servidor no deja cifrar (encMode vivo 0) o la radio ya no cifra desde el panel (3 = cabina): nada de cifrado
        Assert.IsFalse(ScRadioRadioMemory.Plan(entry, Live(liveEncMode: 0)).ApplyEncryption);
        Assert.IsFalse(ScRadioRadioMemory.Plan(entry, Live(liveEncMode: 3)).ApplyEncryption);
        Assert.IsTrue(ScRadioRadioMemory.Plan(entry, Live(liveEncMode: 1)).ApplyEncryption);
        // pero el volumen sigue
        Assert.IsTrue(ScRadioRadioMemory.Plan(entry, Live(liveEncMode: 0)).ApplyVolume);
    }

    [TestMethod]
    public void A_server_that_does_not_allow_encryption_does_not_erase_what_was_remembered()
    {
        var entry = ScRadioRadioMemory.Capture(Live(enc: true, encKey: 40), null);

        // conectado a un servidor sin cifrado: la radio va sin cifrar, pero lo recordado se conserva
        var offline = ScRadioRadioMemory.Capture(Live(enc: false, encKey: 1, liveEncMode: 0, volume: 0.5f), entry);

        Assert.IsTrue(offline.Enc);
        Assert.AreEqual(40, offline.EncKey);
        Assert.AreEqual(0.5f, offline.Volume);
    }

    [TestMethod]
    public void The_encryption_key_is_kept_inside_what_the_panel_allows()
    {
        var entry = ScRadioRadioMemory.Capture(Live(enc: true, encKey: 40), null) with { EncKey = 0 };
        Assert.AreEqual(1, ScRadioRadioMemory.Plan(entry, Live()).EncKey);

        entry = entry with { EncKey = 255 };
        Assert.AreEqual(252, ScRadioRadioMemory.Plan(entry, Live()).EncKey);
    }

    [TestMethod]
    public void Volume_and_mute_go_together()
    {
        var entry = ScRadioRadioMemory.Capture(Live(volume: 0.7f, muted: true), null);
        Assert.IsTrue(entry.Muted);
        Assert.AreEqual(0.7f, entry.Volume);

        var plan = ScRadioRadioMemory.Plan(entry, Live(volume: 0f));
        Assert.IsTrue(plan.ApplyVolume);
        Assert.AreEqual(0.7f, plan.Volume);
        Assert.IsTrue(plan.Muted);
    }

    [TestMethod]
    public void A_radio_at_zero_is_never_remembered_as_muted()
    {
        Assert.IsFalse(ScRadioRadioMemory.Capture(Live(volume: 0f, muted: true), null).Muted);
        var entry = ScRadioRadioMemory.Capture(Live(volume: 0.5f, muted: true), null) with { Volume = 0f };
        Assert.IsFalse(ScRadioRadioMemory.Plan(entry, Live()).Muted);
    }

    [TestMethod]
    public void Volume_driven_by_the_cockpit_is_left_alone()
    {
        var entry = ScRadioRadioMemory.Capture(Live(volume: 0.7f, liveVolMode: 0), null);
        Assert.IsFalse(ScRadioRadioMemory.Plan(entry, Live(liveVolMode: 0)).ApplyVolume);
        Assert.IsFalse(entry.Muted);
    }

    [TestMethod]
    public void Frequency_driven_by_the_file_is_left_alone()
    {
        var cockpit = GlobalDef with { FreqMode = 0 };
        var entry = ScRadioRadioMemory.Capture(Live(def: cockpit, freq: 101300000, channel: -1), null);

        Assert.IsFalse(ScRadioRadioMemory.Plan(entry, Live(def: cockpit)).ApplyFrequency);
    }

    [TestMethod]
    public void Out_of_range_volume_is_clamped()
    {
        var entry = ScRadioRadioMemory.Capture(Live(volume: 3f), null);
        Assert.AreEqual(1f, entry.Volume);
        Assert.AreEqual(0.25f, ScRadioRadioMemory.Plan(entry with { Volume = 0.25f }, Live()).Volume);
        Assert.AreEqual(0f, ScRadioRadioMemory.Plan(entry with { Volume = -4f }, Live()).Volume);
    }

    [TestMethod]
    public void Values_that_cannot_be_stored_are_not_remembered()
    {
        Assert.IsNull(ScRadioRadioMemory.Capture(Live(freq: double.NaN), null));
        Assert.IsNull(ScRadioRadioMemory.Capture(Live(volume: float.NaN), null));
        Assert.IsNull(ScRadioRadioMemory.Capture(Live(freq: double.PositiveInfinity), null));
    }

    [TestMethod]
    [DataRow(0, (int)Modulation.FM)] // el intercom (posicion 0)
    [DataRow(1, (int)Modulation.DISABLED)]
    [DataRow(1, (int)Modulation.INTERCOM)]
    [DataRow(1, (int)Modulation.MIDS)]
    public void Radios_that_are_not_real_radios_are_not_remembered(int index, int modulation)
    {
        var live = Live(index: index, def: GlobalDef with { Modulation = modulation });

        Assert.IsNull(ScRadioRadioMemory.Capture(live, null));
        var fake = new ScRadioRadioEntry { Index = index, Name = "Global", Modulation = modulation, FreqMin = 101000000, FreqMax = 101999999, FreqMode = 1, EncMode = 1, Freq = 101200000 };
        Assert.IsTrue(ScRadioRadioMemory.Plan(fake, live).IsEmpty);
    }

    [TestMethod]
    public void Nothing_saved_restores_nothing()
    {
        Assert.IsTrue(ScRadioRadioMemory.Plan(null, Live()).IsEmpty);
        Assert.IsTrue(ScRadioRadioMemory.Plan(new ScRadioRadioEntry { Index = 1 }, Live()).IsEmpty);
    }

    [TestMethod]
    public void StripNumber_removes_only_the_channel_prefix()
    {
        Assert.AreEqual("Radio", ScRadioRadioMemory.StripNumber("3: Radio", 3));
        Assert.AreEqual("3: Radio", ScRadioRadioMemory.StripNumber("3: Radio", 4));
        Assert.AreEqual("", ScRadioRadioMemory.StripNumber(null, 1));
    }

    // -------------------------------------------------------------------- archivo

    [TestMethod]
    public void A_missing_file_is_the_same_as_nothing_saved()
    {
        Assert.AreEqual(0, ScRadioRadioMemory.Load(File1).Radios.Count);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow("esto no es json")]
    [DataRow("{\"Version\": 1, \"Radios\": [ {")]
    [DataRow("[1,2,3]")]
    [DataRow("null")]
    [DataRow("{\"Version\": 99, \"Radios\": [{\"Index\":1,\"Name\":\"Global\"}]}")]
    [DataRow("{\"Version\": 1, \"Radios\": [{\"Index\":1,\"Freq\":\"mucha\"}]}")]
    public void A_corrupt_or_foreign_file_is_the_same_as_nothing_saved(string content)
    {
        File.WriteAllText(File1, content);

        var file = ScRadioRadioMemory.Load(File1);

        Assert.AreEqual(0, file.Radios.Count);
        // y se puede seguir guardando encima
        var session = new ScRadioRadioMemorySession(File1, TimeSpan.Zero);
        session.Remember(new[] { Live() }, DateTime.UtcNow);
        session.Flush();
        Assert.AreEqual(1, ScRadioRadioMemory.Load(File1).Radios.Count);
    }

    [TestMethod]
    public void A_file_with_unusable_entries_keeps_only_the_good_ones()
    {
        var file = new ScRadioRadioFile();
        file.Radios.Add(new ScRadioRadioEntry { Index = 0, Name = "intercom" });
        file.Radios.Add(new ScRadioRadioEntry { Index = -3, Name = "raro" });
        file.Radios.Add(new ScRadioRadioEntry { Index = 2, Name = "vieja" });
        file.Radios.Add(new ScRadioRadioEntry { Index = 2, Name = "nueva" });
        Assert.IsTrue(ScRadioRadioMemory.Save(File1, file));

        var loaded = ScRadioRadioMemory.Load(File1);

        Assert.AreEqual(1, loaded.Radios.Count);
        Assert.AreEqual("nueva", loaded.Radios[0].Name);
    }

    [TestMethod]
    public void What_is_saved_is_read_back_the_same_and_no_temporary_file_is_left()
    {
        var file = new ScRadioRadioFile();
        file.Radios.Add(ScRadioRadioMemory.Capture(Live(index: 1, freq: 101500000, channel: 2, enc: true, encKey: 8, volume: 0.35f, muted: true), null));
        file.Radios.Add(ScRadioRadioMemory.Capture(Live(index: 2, freq: 101200000, channel: -1), null));

        Assert.IsTrue(ScRadioRadioMemory.Save(File1, file));

        CollectionAssert.AreEqual(file.Radios, ScRadioRadioMemory.Load(File1).Radios);
        Assert.AreEqual(1, Directory.GetFiles(_dir).Length);
    }

    [TestMethod]
    public void Saving_over_an_existing_file_replaces_it_whole()
    {
        File.WriteAllText(File1, new string('x', 5000));
        var file = new ScRadioRadioFile();
        file.Radios.Add(ScRadioRadioMemory.Capture(Live(), null));

        Assert.IsTrue(ScRadioRadioMemory.Save(File1, file));

        Assert.AreEqual(1, ScRadioRadioMemory.Load(File1).Radios.Count);
    }

    [TestMethod]
    public void A_folder_that_cannot_be_written_is_a_failed_save_not_an_exception()
    {
        var blocker = Path.Combine(_dir, "bloqueo");
        File.WriteAllText(blocker, "soy un archivo");

        Assert.IsFalse(ScRadioRadioMemory.Save(Path.Combine(blocker, ScRadioRadioMemory.FileName), new ScRadioRadioFile()));
    }

    [TestMethod]
    public void The_file_sits_next_to_the_settings_file()
    {
        Assert.AreEqual(@"C:\datos\sc-radio-radios.json", ScRadioRadioMemory.FilePath(@"C:\datos\"));
        Assert.AreEqual("sc-radio-radios.json", ScRadioRadioMemory.FilePath(""));
        Assert.AreEqual("sc-radio-radios.json", ScRadioRadioMemory.FilePath(null));
    }

    // ------------------------------------------------------------ guardado con retardo

    private static readonly DateTime T0 = new(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);

    [TestMethod]
    public void Changes_are_written_only_after_the_delay_without_more_changes()
    {
        var session = new ScRadioRadioMemorySession(File1, TimeSpan.FromSeconds(2));

        session.Remember(new[] { Live(volume: 0.5f) }, T0);
        session.Tick(T0.AddSeconds(1));
        Assert.IsFalse(File.Exists(File1));
        Assert.IsTrue(session.IsDirty);

        // otro cambio (arrastrando la barra): el plazo empieza de nuevo
        session.Remember(new[] { Live(volume: 0.6f) }, T0.AddSeconds(1.5));
        session.Tick(T0.AddSeconds(3));
        Assert.IsFalse(File.Exists(File1));

        session.Tick(T0.AddSeconds(3.5));
        Assert.IsTrue(File.Exists(File1));
        Assert.IsFalse(session.IsDirty);
        Assert.AreEqual(0.6f, ScRadioRadioMemory.Load(File1).Radios.Single().Volume);
    }

    [TestMethod]
    public void The_same_state_again_is_not_a_change()
    {
        var session = new ScRadioRadioMemorySession(File1, TimeSpan.FromSeconds(2));
        session.Remember(new[] { Live() }, T0);
        session.Tick(T0.AddSeconds(2));
        File.Delete(File1);

        session.Remember(new[] { Live() }, T0.AddSeconds(5));
        session.Tick(T0.AddSeconds(10));

        Assert.IsFalse(session.IsDirty);
        Assert.IsFalse(File.Exists(File1)); // no se reescribe sin cambios
    }

    [TestMethod]
    public void Nothing_remembered_writes_nothing()
    {
        var session = new ScRadioRadioMemorySession(File1, TimeSpan.Zero);
        session.Remember(new[] { Live(index: 0), Live(def: GlobalDef with { Modulation = (int)Modulation.DISABLED }) }, T0);
        session.Flush();
        session.Tick(T0.AddMinutes(1));

        Assert.IsFalse(File.Exists(File1));
    }

    [TestMethod]
    public void Flush_writes_what_is_pending_now()
    {
        var session = new ScRadioRadioMemorySession(File1, TimeSpan.FromSeconds(2));
        session.Remember(new[] { Live(volume: 0.2f) }, T0);

        session.Flush();

        Assert.AreEqual(0.2f, ScRadioRadioMemory.Load(File1).Radios.Single().Volume);
        Assert.IsFalse(session.IsDirty);
    }

    [TestMethod]
    public void A_new_session_starts_from_what_the_last_one_saved()
    {
        var first = new ScRadioRadioMemorySession(File1, TimeSpan.Zero);
        first.Remember(new[] { Live(index: 3, freq: 101500000, channel: 2, volume: 0.8f) }, T0);
        first.Flush();

        var second = new ScRadioRadioMemorySession(File1, TimeSpan.Zero);

        Assert.AreEqual(0.8f, second.Get(3).Volume);
        Assert.IsNull(second.Get(1));
    }

    [TestMethod]
    public void Radios_not_present_this_time_keep_what_was_remembered()
    {
        var first = new ScRadioRadioMemorySession(File1, TimeSpan.Zero);
        first.Remember(new[] { Live(index: 1, volume: 0.1f), Live(index: 5, volume: 0.9f) }, T0);
        first.Flush();

        // esta vez la lista solo tiene la radio 1
        var second = new ScRadioRadioMemorySession(File1, TimeSpan.Zero);
        second.Remember(new[] { Live(index: 1, volume: 0.3f) }, T0.AddMinutes(1));
        second.Flush();

        var saved = ScRadioRadioMemory.Load(File1).Radios;
        Assert.AreEqual(0.3f, saved.Single(e => e.Index == 1).Volume);
        Assert.AreEqual(0.9f, saved.Single(e => e.Index == 5).Volume);
    }

    [TestMethod]
    public void A_failed_save_reports_once_per_try_and_stays_pending()
    {
        var blocker = Path.Combine(_dir, "bloqueo");
        File.WriteAllText(blocker, "soy un archivo");
        var errors = new List<string>();
        var session = new ScRadioRadioMemorySession(Path.Combine(blocker, "radios.json"), TimeSpan.FromSeconds(2), errors.Add);

        session.Remember(new[] { Live() }, T0);
        session.Tick(T0.AddSeconds(2));
        Assert.AreEqual(1, errors.Count);
        Assert.IsTrue(session.IsDirty);

        // no se reintenta en cada vuelta: espera otro plazo
        session.Tick(T0.AddSeconds(3));
        Assert.AreEqual(1, errors.Count);
        session.Tick(T0.AddSeconds(4));
        Assert.AreEqual(2, errors.Count);
    }

    [TestMethod]
    public void Restoring_what_a_session_remembered_gives_back_the_same_state()
    {
        // vuelta completa: se usa la radio, se guarda, se reconecta (radios como las define el archivo) y se restaura
        var session = new ScRadioRadioMemorySession(File1, TimeSpan.Zero);
        session.Remember(new[]
        {
            Live(index: 1, freq: 101750000, channel: 3, enc: true, encKey: 12, volume: 0.45f),
            Live(index: 2, freq: 101300000, channel: -1, volume: 0f)
        }, T0);
        session.Flush();

        var reconnected = new ScRadioRadioMemorySession(File1, TimeSpan.Zero);
        var one = ScRadioRadioMemory.Plan(reconnected.Get(1), Live(index: 1));
        var two = ScRadioRadioMemory.Plan(reconnected.Get(2), Live(index: 2));

        Assert.AreEqual(3, one.Channel);
        Assert.IsTrue(one.Enc);
        Assert.AreEqual(12, one.EncKey);
        Assert.AreEqual(0.45f, one.Volume);
        Assert.AreEqual(-1, two.Channel);
        Assert.AreEqual(101300000, two.Freq);
        Assert.AreEqual(0f, two.Volume);
    }
    // ------------------------------------------------ radio seleccionada y fijada

    private ScRadioRadioFile SavedSelection(int selected, bool pinned, params int[] radios)
    {
        var session = new ScRadioRadioMemorySession(File1, TimeSpan.Zero);
        session.Remember(radios.Select(i => Live(index: i)), T0);
        session.RememberSelection(selected, pinned, T0);
        session.Flush();
        var file = ScRadioRadioMemory.Load(File1);
        return file;
    }

    private static ScRadioRadioEntry EntryOf(ScRadioRadioFile file, int index) => file.Radios.FirstOrDefault(e => e.Index == index);

    [TestMethod]
    public void The_selected_radio_and_the_pin_survive_the_file()
    {
        var file = SavedSelection(3, true, 1, 2, 3);

        Assert.AreEqual(3, file.Selected);
        Assert.IsTrue(file.Pinned);
        var plan = ScRadioRadioMemory.PlanSelection(file, EntryOf(file, 3), Live(index: 3), (int)Modulation.INTERCOM, false);
        Assert.IsTrue(plan.Apply);
        Assert.AreEqual(3, plan.Selected);
        Assert.IsTrue(plan.Pin);
    }

    [TestMethod]
    public void A_selected_radio_that_was_not_pinned_comes_back_unpinned()
    {
        var file = SavedSelection(2, false, 1, 2);
        var plan = ScRadioRadioMemory.PlanSelection(file, EntryOf(file, 2), Live(index: 2), (int)Modulation.INTERCOM, false);
        Assert.IsTrue(plan.Apply);
        Assert.AreEqual(2, plan.Selected);
        Assert.IsFalse(plan.Pin);
    }

    [TestMethod]
    public void The_intercom_can_be_the_selected_radio()
    {
        var file = SavedSelection(0, true, 1);
        var plan = ScRadioRadioMemory.PlanSelection(file, null, null, (int)Modulation.INTERCOM, false);
        Assert.IsTrue(plan.Apply);
        Assert.AreEqual(0, plan.Selected);
        Assert.IsTrue(plan.Pin);

        // la radio 0 ya no es el intercom: no se toca
        Assert.IsFalse(ScRadioRadioMemory.PlanSelection(file, null, null, (int)Modulation.FM, false).Apply);
    }

    [TestMethod]
    public void A_missing_disabled_or_changed_radio_is_not_selected_nor_pinned()
    {
        var file = SavedSelection(3, true, 1, 2, 3);
        var entry = EntryOf(file, 3);

        // la radio 3 ya no existe en la lista de radios
        Assert.IsFalse(ScRadioRadioMemory.PlanSelection(file, entry, null, (int)Modulation.INTERCOM, false).Apply);

        // desactivada
        var disabled = Live(index: 3, def: GlobalDef with { Modulation = (int)Modulation.DISABLED });
        Assert.IsFalse(ScRadioRadioMemory.PlanSelection(file, entry, disabled, (int)Modulation.INTERCOM, false).Apply);

        // definicion cambiada (otro nombre, otros limites)
        var renamed = Live(index: 3, def: GlobalDef with { Name = "Otra" });
        Assert.IsFalse(ScRadioRadioMemory.PlanSelection(file, entry, renamed, (int)Modulation.INTERCOM, false).Apply);
        var moved = Live(index: 3, def: GlobalDef with { FreqMax = 150000000 });
        Assert.IsFalse(ScRadioRadioMemory.PlanSelection(file, entry, moved, (int)Modulation.INTERCOM, false).Apply);

        // sin lo recordado de esa radio
        Assert.IsFalse(ScRadioRadioMemory.PlanSelection(file, null, Live(index: 3), (int)Modulation.INTERCOM, false).Apply);
    }

    [TestMethod]
    public void A_pin_already_active_is_left_alone()
    {
        var file = SavedSelection(3, true, 1, 3);
        var plan = ScRadioRadioMemory.PlanSelection(file, EntryOf(file, 3), Live(index: 3), (int)Modulation.INTERCOM, true);
        Assert.IsFalse(plan.Apply);
    }

    [TestMethod]
    public void Nothing_saved_about_the_selection_changes_nothing()
    {
        // archivo sin esos campos (o sin archivo): Selected -1
        var file = new ScRadioRadioFile();
        Assert.AreEqual(-1, file.Selected);
        Assert.IsFalse(ScRadioRadioMemory.PlanSelection(file, null, Live(), (int)Modulation.INTERCOM, false).Apply);

        File.WriteAllText(File1, "{ \"Version\": 1, \"Radios\": [] }");
        var loaded = ScRadioRadioMemory.Load(File1);
        Assert.AreEqual(-1, loaded.Selected);
        Assert.IsFalse(loaded.Pinned);
    }

    [TestMethod]
    public void A_selection_that_cannot_be_remembered_is_ignored()
    {
        int Mod(int i) => i == 2 ? (int)Modulation.DISABLED : (int)Modulation.FM;
        Assert.IsTrue(ScRadioRadioMemory.CanRememberSelection(0, 4, Mod));
        Assert.IsTrue(ScRadioRadioMemory.CanRememberSelection(3, 4, Mod));
        Assert.IsFalse(ScRadioRadioMemory.CanRememberSelection(2, 4, Mod)); // desactivada
        Assert.IsFalse(ScRadioRadioMemory.CanRememberSelection(4, 4, Mod)); // fuera de la lista
        Assert.IsFalse(ScRadioRadioMemory.CanRememberSelection(-1, 4, Mod));

        var session = new ScRadioRadioMemorySession(File1, TimeSpan.Zero);
        session.RememberSelection(3, true, T0);
        session.RememberSelection(-1, false, T0); // se ignora
        Assert.AreEqual((3, true), session.GetSelection());
    }

    [TestMethod]
    public void Changing_only_the_selection_or_the_pin_is_written_after_the_delay()
    {
        var session = new ScRadioRadioMemorySession(File1, TimeSpan.FromSeconds(2));
        session.RememberSelection(1, false, T0);
        session.Tick(T0.AddSeconds(2.1));
        Assert.IsFalse(session.IsDirty);

        session.RememberSelection(1, false, T0.AddSeconds(3)); // igual: nada
        Assert.IsFalse(session.IsDirty);

        session.RememberSelection(1, true, T0.AddSeconds(4)); // solo se fija
        Assert.IsTrue(session.IsDirty);
        session.Tick(T0.AddSeconds(5));
        Assert.IsTrue(session.IsDirty);
        session.Tick(T0.AddSeconds(6.1));
        Assert.IsFalse(session.IsDirty);
        Assert.IsTrue(ScRadioRadioMemory.Load(File1).Pinned);
    }

    [TestMethod]
    public void Selection_and_pin_are_kept_when_the_radios_of_a_later_session_change()
    {
        SavedSelection(2, true, 1, 2);
        var second = new ScRadioRadioMemorySession(File1, TimeSpan.Zero);
        second.Remember(new[] { Live(index: 1, volume: 0.2f) }, T0.AddMinutes(1));
        second.Flush();

        var file = ScRadioRadioMemory.Load(File1);
        Assert.AreEqual(2, file.Selected);
        Assert.IsTrue(file.Pinned);
    }
}
