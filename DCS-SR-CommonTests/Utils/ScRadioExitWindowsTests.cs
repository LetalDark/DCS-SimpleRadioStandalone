using System;
using System.IO;
using System.Runtime.CompilerServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

// SC-Radio: error al salir (Window.VerifyNotClosing). Es codigo de ventanas WPF, que las pruebas no referencian: se
// comprueba sobre las fuentes.
[TestClass]
public class ScRadioExitWindowsTests
{
    [TestMethod]
    public void ThePanelReleasesSettingsAlsoWhileExiting()
    {
        var source = File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..",
            "DCS-SR-Client/UI/ClientWindow/MainWindow.ScRadioWindows.cs"))).Replace("\r\n", "\n");
        var from = source.IndexOf("public void ScRadioDetachFromPanel(", StringComparison.Ordinal);
        var detach = source.Substring(from, source.IndexOf("\n    }", from, StringComparison.Ordinal) - from);

        // first statement and unconditional: the "exiting" flag cannot skip it
        StringAssert.Contains(detach, "{\n        if (ReferenceEquals(Owner, panel)) Owner = null;");
        Assert.IsFalse(detach.Contains("_scRadioExitRequested"));
    }

    private static string Here([CallerFilePath] string file = "") => file;
}
