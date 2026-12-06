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

    private const string OldFile = @"{
  ""Version"": 1,
  ""Radios"": [
    { ""Index"": 1, ""Name"": ""Global"", ""Modulation"": 1, ""FreqMin"": 101000000, ""FreqMax"": 101999999,
      ""FreqMode"": 1, ""EncMode"": 1, ""Freq"": 101500000, ""Channel"": 2, ""ChannelText"": ""Mision"",
      ""Enc"": true, ""EncKey"": 17, ""Volume"": 0.4, ""Muted"": false },
    { ""Index"": 2, ""Name"": ""Global"", ""Modulation"": 1, ""FreqMin"": 101000000, ""FreqMax"": 101999999,
      ""FreqMode"": 1, ""EncMode"": 1, ""Freq"": 101000000, ""Channel"": -1, ""Volume"": 1 },
    { ""Index"": 3, ""Name"": ""Global"", ""Modulation"": 1, ""FreqMin"": 101000000, ""FreqMax"": 101999999,
      ""FreqMode"": 1, ""EncMode"": 1, ""Freq"": 101000000, ""Channel"": -1, ""Volume"": 1 }
  ],
  ""Selected"": 3,
  ""Pinned"": false
}";

    [TestMethod]
    public void An_old_file_without_Off_is_migrated_to_the_default_start()
    {
        File.WriteAllText(File1, OldFile);

        var loaded = ScRadioRadioMemory.Load(File1);

        Assert.AreEqual(3, loaded.Radios.Count);
        Assert.IsFalse(loaded.Radios.Single(r => r.Index == 1).Off); // la 1 encendida
        Assert.IsTrue(loaded.Radios.Single(r => r.Index == 2).Off);  // el resto apagadas
        Assert.IsFalse(loaded.Radios.Single(r => r.Index == 3).Off); // salvo la seleccionada guardada
        Assert.AreEqual(17, loaded.Radios[0].EncKey);                // lo demas se lee igual
        Assert.AreEqual(3, loaded.Selected);
        Assert.AreEqual(ScRadioRadioFile.CurrentVersion, loaded.Version);
        Assert.IsTrue(loaded.Migrated);
    }

    [TestMethod]
    public void The_migration_happens_once_and_what_is_saved_afterwards_is_respected()
    {
        File.WriteAllText(File1, OldFile);

        // primer arranque: migra y escribe ya el archivo en la version actual (aunque no cambie nada mas)
        var first = new ScRadioRadioMemorySession(File1, TimeSpan.FromSeconds(2));
        Assert.IsTrue(first.IsDirty);
        first.Tick(DateTime.UtcNow);
        Assert.IsFalse(first.IsDirty);
        StringAssert.Contains(File.ReadAllText(File1), "\"Version\": " + ScRadioRadioFile.CurrentVersion);

        // el usuario enciende la 2 y apaga la 1
        first.Remember(new[] { Live(1, off: true), Live(2, off: false), Live(3, off: false) }, DateTime.UtcNow);
        first.Flush();

        // segundo arranque: ya no migra, respeta lo guardado
        var second = new ScRadioRadioMemorySession(File1, TimeSpan.FromSeconds(2));
        Assert.IsFalse(second.IsDirty);
        Assert.IsTrue(second.Get(1).Off);
        Assert.IsFalse(second.Get(2).Off);
        Assert.IsFalse(ScRadioRadioMemory.Load(File1).Migrated);
    }

    [TestMethod]
    public void A_file_with_the_current_version_is_not_migrated()
    {
        var file = new ScRadioRadioFile();
        file.Radios.Add(ScRadioRadioMemory.Capture(Live(2, off: false), null));
        Assert.IsTrue(ScRadioRadioMemory.Save(File1, file));

        var loaded = ScRadioRadioMemory.Load(File1);

        Assert.IsFalse(loaded.Migrated);
        Assert.IsFalse(loaded.Radios.Single().Off); // la 2 encendida a proposito: se respeta
        Assert.IsFalse(File.ReadAllText(File1).Contains("Migrated"));
    }

    [TestMethod]
    public void The_file_version_is_two_and_an_unknown_one_is_ignored()
    {
        Assert.AreEqual(2, new ScRadioRadioFile().Version);

        File.WriteAllText(File1, "{ \"Version\": 3, \"Radios\": [{\"Index\":2,\"Name\":\"Global\"}] }");
        Assert.AreEqual(0, ScRadioRadioMemory.Load(File1).Radios.Count);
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
    }

    // ------------------------------------------------------- arranque por defecto: solo la radio 1 encendida

    [TestMethod]
    public void With_nothing_saved_only_radio_1_starts_on()
    {
        // instalacion nueva, archivo ausente o lista del servidor sin memoria: saved = null
        Assert.IsFalse(ScRadioRadioMemory.PlanOff(null, Live(1), selectedId: 1, pinnedId: -1));
        Assert.IsFalse(ScRadioRadioMemory.PlanOff(null, Live(1), selectedId: 4, pinnedId: -1)); // la 1 siempre encendida
        for (var i = 2; i <= 8; i++)
            Assert.IsTrue(ScRadioRadioMemory.PlanOff(null, Live(i), selectedId: 1, pinnedId: -1), "radio " + i);
    }

    [TestMethod]
    public void A_radio_without_an_entry_is_off_even_if_the_file_knows_other_radios()
    {
        var saved = ScRadioRadioMemory.Capture(Live(2, off: false), null); // solo la 2 tiene entrada

        Assert.IsFalse(ScRadioRadioMemory.PlanOff(saved, Live(2), 1, -1));  // la suya, encendida
        Assert.IsTrue(ScRadioRadioMemory.PlanOff(saved, Live(3), 1, -1));   // otra radio con la entrada de la 2: no vale
        Assert.IsTrue(ScRadioRadioMemory.PlanOff(null, Live(3), 1, -1));    // sin entrada: por defecto apagada
    }

    [TestMethod]
    public void With_nothing_saved_the_selected_or_pinned_radio_starts_on_even_if_it_is_not_radio_1()
    {
        Assert.IsFalse(ScRadioRadioMemory.PlanOff(null, Live(4), selectedId: 4, pinnedId: -1));
        Assert.IsFalse(ScRadioRadioMemory.PlanOff(null, Live(4), selectedId: 1, pinnedId: 4));
        Assert.IsTrue(ScRadioRadioMemory.PlanOff(null, Live(5), selectedId: 4, pinnedId: 4));
    }

    [TestMethod]
    public void A_radio_saved_as_on_that_is_not_radio_1_is_respected()
    {
        var saved = ScRadioRadioMemory.Capture(Live(5, off: false), null);

        Assert.IsFalse(ScRadioRadioMemory.PlanOff(saved, Live(5), 1, -1));
    }

    [TestMethod]
    public void The_selected_or_pinned_radio_is_restored_as_it_was_saved_even_if_off()
    {
        // una radio seleccionada puede estar apagada: lo recordado manda (ya no hay excepcion para la seleccionada/fijada)
        Assert.IsTrue(ScRadioRadioMemory.PlanOff(SavedOff(), Live(2), selectedId: 2, pinnedId: -1));
        Assert.IsTrue(ScRadioRadioMemory.PlanOff(SavedOff(), Live(2), selectedId: 1, pinnedId: 2));
        var savedOn = ScRadioRadioMemory.Capture(Live(2, off: false), null);
        Assert.IsFalse(ScRadioRadioMemory.PlanOff(savedOn, Live(2), selectedId: 2, pinnedId: 2));
    }

    [TestMethod]
    public void A_radio_whose_definition_changed_gets_the_default_start_not_what_was_saved()
    {
        var other = new ScRadioDefinition("Global", (int)Modulation.FM, 101000000, 150000000, 1, 1);

        var savedOn = ScRadioRadioMemory.Capture(Live(2, off: false), null);

        Assert.IsTrue(ScRadioRadioMemory.PlanOff(savedOn, Live(2, def: other), 1, -1));  // la 2 por defecto: apagada
        Assert.IsTrue(ScRadioRadioMemory.PlanOff(SavedOff(), Live(2, def: other), 1, -1));
        Assert.IsFalse(ScRadioRadioMemory.PlanOff(SavedOff(1), Live(1, def: other), 1, -1)); // la 1 por defecto: encendida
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
