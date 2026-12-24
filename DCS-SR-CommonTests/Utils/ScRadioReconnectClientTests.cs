using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

// SC-Radio: lo que el cliente hace mientras reconecta (audio, micro, voz y nick). Es codigo de WPF y dispositivos de audio,
// que las pruebas no referencian: se comprueba sobre las fuentes.
[TestClass]
public class ScRadioReconnectClientTests
{
    [TestMethod]
    public void AnAutomaticAttemptNeverReachesTheDialogsThatCloseTheProgram()
    {
        var start = Between(Read("DCS-SR-Client/Audio/Managers/AudioManager.cs"),
            "public void StartEncoding(", "InitVox();");

        var exits = Regex.Matches(start, @"Environment\.Exit").Count;
        Assert.AreEqual(3, exits, "upstream changed the ways StartEncoding can end the program: review them");
        Assert.AreEqual(exits, Regex.Matches(start, @"catch \(Exception ex\) when \(!scRadioAutomatic\)").Count);
        Assert.AreEqual(exits, Regex.Matches(start, @"catch \(").Count, "a catch without the filter");
    }

    [TestMethod]
    public void AnAutomaticAttemptStopsAndOnlyWritesInTheStatusBar()
    {
        var viewModel = Read("DCS-SR-Client/UI/ClientWindow/MainWindowViewModel.cs");
        var startAudio = Between(viewModel, "private bool StartAudio(", "private void SingleRadioStackOverlay");
        StringAssert.Contains(startAudio, "InputManager, endPoint, scRadioAutomatic)");
        var automatic = Between(startAudio, "if (scRadioAutomatic)", "return;");
        StringAssert.Contains(automatic, "ScRadioReconnectOnAudioError();");
        Assert.IsTrue(startAudio.IndexOf("if (scRadioAutomatic)", StringComparison.Ordinal) <
                      startAudio.IndexOf("TaskDialog", StringComparison.Ordinal), "dialog before the automatic case");
        // nothing else of the connection is started afterwards
        StringAssert.Contains(viewModel, "if (!StartAudio(obj.Address)) return;");

        var glue = Between(Read("DCS-SR-Client/UI/ClientWindow/MainWindowViewModel.ScRadioReconnect.cs"),
            "private void ScRadioReconnectOnAudioError()", "\n    }");
        var steps = new[]
        {
            "ScRadioReconnectLogic.Stop(ScRadioReconnectStop.AudioError);", "Stop();",
            "_scRadioAutoAttempt = false;", "ScRadioShowAudioError();"
        };
        var at = 0;
        foreach (var step in steps)
        {
            // each one on its own line, after the previous one
            var found = glue.IndexOf("\n        " + step, at, StringComparison.Ordinal);
            if (found < 0) found = glue.IndexOf(step, at, StringComparison.Ordinal);
            Assert.IsTrue(found >= 0, $"missing or out of order: {step}");
            at = found + 1;
        }

        Assert.IsFalse(glue.Contains("Dialog") || glue.Contains("Exit") || glue.Contains("MessageBox"));
    }

    [TestMethod]
    public void AConnectionCancelledBeforeItsNoticeArrivesStartsNothing()
    {
        var viewModel = Read("DCS-SR-Client/UI/ClientWindow/MainWindowViewModel.cs");

        // the notice itself: nothing is marked as connected
        var connected = Between(viewModel, "if (obj.Connected)", "StartAudio(obj.Address)");
        Assert.IsTrue(connected.IndexOf("if (_client == null) return;", StringComparison.Ordinal) >= 0);
        Assert.IsTrue(connected.IndexOf("if (_client == null) return;", StringComparison.Ordinal) <
                      connected.IndexOf("IsConnected = true;", StringComparison.Ordinal));

        // and again on the interface thread, where the user cancels: before the audio and before any dialog
        var startAudio = Between(viewModel, "private bool StartAudio(", "private void SingleRadioStackOverlay");
        var check = startAudio.IndexOf("if (_client == null)", StringComparison.Ordinal);
        Assert.IsTrue(check > startAudio.IndexOf("Dispatcher.Invoke", StringComparison.Ordinal));
        Assert.IsTrue(check < startAudio.IndexOf("_scRadioAutoAttempt", StringComparison.Ordinal));
        Assert.IsTrue(check < startAudio.IndexOf("StartEncoding(", StringComparison.Ordinal));
    }

    [TestMethod]
    public void ACutBeforeEamAnswersStillComesBackWithEam()
    {
        var connect = Read("DCS-SR-Client/UI/ClientWindow/MainWindowViewModel.ScRadio.cs");
        var enter = Between(connect, "private async Task<ScRadioConnectResult> ScRadioEnterEamAsync(",
            "new ScRadioEamReplyWatcher()");
        // noted as soon as there is a password, before waiting for the server
        var noted = enter.IndexOf("ScRadioReconnectWantsEam(password);", StringComparison.Ordinal);
        Assert.IsTrue(noted >= 0 && noted < enter.IndexOf("Task.Delay", StringComparison.Ordinal));
        StringAssert.Contains(enter, "if (IsConnected) ScRadioReconnectWantsNoEam();");
        // the old wait for the reply ends with the connection, and the panel leaves it to the reconnection
        StringAssert.Contains(connect, "_scRadioServerNotice == null && IsConnected; i++)");

        var overlay = Between(Read("DCS-SR-Client/UI/ClientWindow/AwacsRadioOverlayWindow/AwacsOverlay.xaml.cs"),
            "result = await vm.ScRadioConnectAsync();", "switch (result)");
        StringAssert.Contains(overlay, "if (vm.ScRadioReconnecting) return;");

        var glue = Read("DCS-SR-Client/UI/ClientWindow/MainWindowViewModel.ScRadioReconnect.cs");
        StringAssert.Contains(glue, "(_scRadioConnectAddress, _scRadioEamWanted, _scRadioEamRequestPassword)");
    }

    [TestMethod]
    public void AnAutomaticAttemptLeavesTheAudioPreviewAndTheAddressBoxAsTheyAre()
    {
        var viewModel = Read("DCS-SR-Client/UI/ClientWindow/MainWindowViewModel.cs");
        var connect = Between(viewModel, "public async Task ConnectAsync()", "private void Stop(");
        var preview = Between(connect, "if (!_scRadioAutoAttempt)", "IsConnected = true;");
        StringAssert.Contains(preview, "_audioPreview?.StopEncoding();");
        Assert.AreEqual(1, Regex.Matches(connect, @"_audioPreview\?\.StopEncoding").Count);
        // host and port come from the address of the lost connection, not from the box
        Assert.AreEqual(2, Regex.Matches(viewModel, @"var addr = ScRadioAddressToConnect\.Trim\(\);").Count);

        var glue = Read("DCS-SR-Client/UI/ClientWindow/MainWindowViewModel.ScRadioReconnect.cs");
        Assert.IsFalse(glue.Contains("ServerAddress ="), "an attempt writes the address box");
        // choosing another server while reconnecting ends it
        StringAssert.Contains(viewModel, "ScRadioReconnectOnAddressChosen(value);");
        var chosen = Between(glue, "private void ScRadioReconnectOnAddressChosen(", "\n    }");
        StringAssert.Contains(chosen, "ScRadioSameAddress(address, _scRadioReconnectTarget.Address)");
        StringAssert.Contains(chosen, "ScRadioReconnectCancel(ScRadioReconnectStop.UserAction);");
    }

    [TestMethod]
    public void AnAutomaticAttemptLeavesTheMicrophoneMuteAsItIs()
    {
        var audio = Read("DCS-SR-Client/Audio/Managers/AudioManager.cs");
        StringAssert.Contains(audio, "InitMicInput(!scRadioAutomatic);");

        var init = Between(audio, "public void InitMicInput(bool scRadioUnmute", "public void StartEncoding(");
        Assert.AreEqual(1, Regex.Matches(init, @"Mute = false").Count);
        StringAssert.Contains(init, "if (scRadioUnmute && !WineDetector.IsRunningUnderWine())");
        Assert.AreEqual(1, Regex.Matches(audio, @"Mute = false").Count, "another place unmutes the microphone");
    }

    [TestMethod]
    public void StoppingTheAudioStopsTheVoiceConnectionFirst()
    {
        var stop = Between(Read("DCS-SR-Client/Audio/Managers/AudioManager.cs"), "public void StopEncoding()",
            "public void AddClientAudio(");
        var first = Regex.Match(Between(stop, "lock (lockObj)", "_udpClientAudioProcessor?.Stop();"),
            @"^\s*(?!//)(\S.*;)", RegexOptions.Multiline);
        Assert.AreEqual("_udpVoiceHandler?.RequestStop();", first.Groups[1].Value.Split("//")[0].Trim());
    }

    [TestMethod]
    public void TheAudioNoticeExistsInBothLanguages()
    {
        foreach (var file in new[] { "ScRadio.resx", "ScRadio.es.resx" })
            StringAssert.Contains(Read("DCS-SR-Client/Properties/" + file), "name=\"ErrorAudio\"");
        StringAssert.Contains(Read("DCS-SR-Client/Properties/ScRadio.Designer.cs"), "string ErrorAudio =>");
    }

    [TestMethod]
    public void TheNickCannotBeEditedWhileReconnecting()
    {
        var overlay = Read("DCS-SR-Client/UI/ClientWindow/AwacsRadioOverlayWindow/AwacsOverlay.xaml.cs");
        StringAssert.Contains(overlay,
            "if (_scRadioEditingNick && (wantsConnection || serverConnected || reconnecting || _scRadioBusy))");
        var click = Between(overlay, "private void ScRadioNickButton_Click(", "_scRadioEditingNick = true;");
        StringAssert.Contains(click, "ScRadioViewModel?.ScRadioReconnecting == true");
    }

    private static string Between(string text, string from, string to)
    {
        var start = text.IndexOf(from, StringComparison.Ordinal);
        Assert.IsTrue(start >= 0, $"not found: {from}");
        var end = text.IndexOf(to, start, StringComparison.Ordinal);
        Assert.IsTrue(end >= 0, $"not found: {to}");
        return text[start..end];
    }

    private static string Read(string relative, [CallerFilePath] string here = "")
        => File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative)))
            .Replace("\r\n", "\n");
}
