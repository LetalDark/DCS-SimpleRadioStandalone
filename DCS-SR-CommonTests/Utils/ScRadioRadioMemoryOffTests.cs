using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

// SC-Radio: la memoria de radios recuerda tambien cuales estan apagadas (boton ON/OFF).
[TestClass]
public class ScRadioRadioMemoryOffTests
{
    private string _dir;

    [TestInitialize]
    public void Setup()
    {
        _dir = Path.Combine(Path.GetTempPath(), "scradio-off-" + Guid.NewGuid().ToString("N"));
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

    private static readonly ScRadioDefinition Def = new("Global", (int)Modulation.FM, 101000000, 101999999, 1, 1);

    private static readonly IReadOnlyList<ScRadioChannel> Channels = new[]
    {
        new ScRadioChannel(1, 101000000, "1: Radio"),
        new ScRadioChannel(2, 101500000, "2: Mision")
    };

    private static ScRadioLiveRadio Live(int index = 2, bool off = false, ScRadioDefinition def = null) =>
        new(index, def ?? Def, 101000000, 1, false, 1, 1f, false, 1, 1, Channels, off);

    [TestMethod]
    public void A_radio_that_is_off_is_remembered_as_off()
    {
        var entry = ScRadioRadioMemory.Capture(Live(off: true), null);

        Assert.IsTrue(entry.Off);
        Assert.IsFalse(ScRadioRadioMemory.Capture(Live(off: false), null).Off);
    }

    [TestMethod]
    public void The_off_state_survives_saving_and_loading()
    {
        var file = new ScRadioRadioFile();
        file.Radios.Add(ScRadioRadioMemory.Capture(Live(2, off: true), null));
        file.Radios.Add(ScRadioRadioMemory.Capture(Live(3, off: false), null));
        Assert.IsTrue(ScRadioRadioMemory.Save(File1, file));

        var loaded = ScRadioRadioMemory.Load(File1);

        Assert.IsTrue(loaded.Radios.Single(r => r.Index == 2).Off);
        Assert.IsFalse(loaded.Radios.Single(r => r.Index == 3).Off);
    }

    [TestMethod]
    public void An_old_file_without_Off_loads_with_every_radio_on()
    {
        File.WriteAllText(File1, @"{
  ""Version"": 1,
  ""Radios"": [
    { ""Index"": 1, ""Name"": ""Global"", ""Modulation"": 1, ""FreqMin"": 101000000, ""FreqMax"": 101999999,
      ""FreqMode"": 1, ""EncMode"": 1, ""Freq"": 101500000, ""Channel"": 2, ""ChannelText"": ""Mision"",
      ""Enc"": true, ""EncKey"": 17, ""Volume"": 0.4, ""Muted"": false }
  ],
  ""Selected"": 1,
  ""Pinned"": false
}");

        var loaded = ScRadioRadioMemory.Load(File1);

        Assert.AreEqual(1, loaded.Radios.Count);
        Assert.IsFalse(loaded.Radios[0].Off);
        Assert.AreEqual(17, loaded.Radios[0].EncKey); // lo demas se lee igual
        Assert.AreEqual(1, loaded.Version);
    }

    [TestMethod]
    public void The_file_version_does_not_change()
    {
        var version = ScRadioRadioFile.CurrentVersion;
        Assert.AreEqual(1, new ScRadioRadioFile { Version = version }.Version);
        Assert.AreEqual(1, new ScRadioRadioFile().Version);
    }

    [TestMethod]
    public void A_session_writes_the_off_state_and_a_new_one_reads_it_back()
    {
        var now = DateTime.UtcNow;
        var session = new ScRadioRadioMemorySession(File1, TimeSpan.FromSeconds(2));
        session.Remember(new[] { Live(2, off: true) }, now);
        session.Flush();

        var reopened = new ScRadioRadioMemorySession(File1, TimeSpan.FromSeconds(2));

        Assert.IsTrue(reopened.Get(2).Off);
    }

    [TestMethod]
    public void Switching_a_radio_back_on_is_written_too()
    {
        var now = DateTime.UtcNow;
        var session = new ScRadioRadioMemorySession(File1, TimeSpan.FromSeconds(2));
        session.Remember(new[] { Live(2, off: true) }, now);
        session.Flush();

        session.Remember(new[] { Live(2, off: false) }, now.AddSeconds(5));

        Assert.IsTrue(session.IsDirty);
        session.Flush();
        Assert.IsFalse(new ScRadioRadioMemorySession(File1, TimeSpan.FromSeconds(2)).Get(2).Off);
    }

    // ------------------------------------------------------- volver a apagar al restaurar

    private static ScRadioRadioEntry SavedOff(int index = 2) => ScRadioRadioMemory.Capture(Live(index, off: true), null);

    [TestMethod]
    public void A_saved_off_radio_is_switched_off_again()
    {
        Assert.IsTrue(ScRadioRadioMemory.PlanOff(SavedOff(), Live(2), selectedId: 1, pinnedId: -1));
    }

    [TestMethod]
    public void A_radio_saved_as_on_is_left_alone()
    {
        var saved = ScRadioRadioMemory.Capture(Live(2, off: false), null);

        Assert.IsFalse(ScRadioRadioMemory.PlanOff(saved, Live(2), 1, -1));
        Assert.IsFalse(ScRadioRadioMemory.PlanOff(null, Live(2), 1, -1));
    }

    [TestMethod]
    public void The_selected_or_pinned_radio_is_never_restored_as_off()
    {
        Assert.IsFalse(ScRadioRadioMemory.PlanOff(SavedOff(), Live(2), selectedId: 2, pinnedId: -1));
        Assert.IsFalse(ScRadioRadioMemory.PlanOff(SavedOff(), Live(2), selectedId: 1, pinnedId: 2));
    }

    [TestMethod]
    public void A_radio_whose_definition_changed_is_not_restored_as_off()
    {
        var other = new ScRadioDefinition("Global", (int)Modulation.FM, 101000000, 150000000, 1, 1);

        Assert.IsFalse(ScRadioRadioMemory.PlanOff(SavedOff(), Live(2, def: other), 1, -1));
    }

    [TestMethod]
    public void The_intercom_and_missing_radios_are_not_restored_as_off()
    {
        var intercom = new ScRadioDefinition("Intercom", (int)Modulation.INTERCOM, 1, 1, 0, 0);
        var disabled = new ScRadioDefinition("No Radio", (int)Modulation.DISABLED, 1, 1, 0, 0);

        Assert.IsFalse(ScRadioRadioMemory.PlanOff(SavedOff(0), Live(0, def: intercom), 1, -1));
        Assert.IsFalse(ScRadioRadioMemory.PlanOff(SavedOff(5), Live(5, def: disabled), 1, -1));
    }

    [TestMethod]
    public void Changing_the_intercom_keeps_the_radio_off()
    {
        // El cambio de intercom resetea frecuencia, cifrado y volumen de todas las radios (lo restaura la memoria) pero no
        // toca el ON/OFF: lo que se recuerda de una radio apagada sigue pidiendo apagarla, y el plan de restauracion no
        // pisa nada mas por ello.
        var saved = SavedOff();
        var afterReset = Live(2, off: true); // la radio sigue apagada tras el cambio

        var plan = ScRadioRadioMemory.Plan(saved, afterReset);

        Assert.IsTrue(plan.ApplyFrequency);
        Assert.IsTrue(ScRadioRadioMemory.PlanOff(saved, afterReset, selectedId: 1, pinnedId: -1));
    }
}
