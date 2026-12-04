using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Input;

// SC-Radio: textos de la pestana Controls para joystick, seta y mando Xbox. Los textos se leen de los .resx reales
// del cliente (ScRadio.resx y ScRadio.es.resx), asi que se prueba tambien lo que ve el usuario.
[TestClass]
public class ScRadioInputNamesTests
{
    private static readonly string[] ResxKeys =
    {
        "InputButton", "InputPov", "InputDpad", "InputDirUp", "InputDirDown", "InputDirLeft", "InputDirRight",
        "InputDirCentre", "InputStickLeft", "InputStickRight", "InputBack", "InputStart"
    };

    // Mascaras XInput (GamepadButtonFlags)
    private const int DPadUp = 1, DPadDown = 2, DPadLeft = 4, DPadRight = 8, Start = 16, Back = 32,
        LeftThumb = 64, RightThumb = 128, LeftShoulder = 256, RightShoulder = 512, A = 4096, B = 8192, X = 16384,
        Y = 32768;

    private static Dictionary<string, string> ReadResx(string file, [CallerFilePath] string here = "")
    {
        var dir = Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "DCS-SR-Client", "Properties");
        var doc = XDocument.Load(Path.Combine(dir, file));
        var result = new Dictionary<string, string>();
        foreach (var d in doc.Root!.Elements("data"))
            result[(string)d.Attribute("name")!] = (string)d.Element("value")!;
        return result;
    }

    private static ScRadioInputLabels Labels(string file)
    {
        var r = ReadResx(file);
        return new ScRadioInputLabels
        {
            Button = r["InputButton"], Pov = r["InputPov"], Dpad = r["InputDpad"], Up = r["InputDirUp"],
            Down = r["InputDirDown"], Left = r["InputDirLeft"], Right = r["InputDirRight"],
            Centre = r["InputDirCentre"], StickLeft = r["InputStickLeft"], StickRight = r["InputStickRight"],
            Back = r["InputBack"], Start = r["InputStart"]
        };
    }

    private static ScRadioInputLabels En => Labels("ScRadio.resx");
    private static ScRadioInputLabels Es => Labels("ScRadio.es.resx");

    private static string Joy(int button, int value, ScRadioInputLabels l) =>
        ScRadioInputNames.Describe(button, value, false, l);

    private static string Xbox(int mask, ScRadioInputLabels l) => ScRadioInputNames.Describe(mask, 1, true, l);

    [TestMethod]
    public void LasClavesExistenEnLosDosIdiomas()
    {
        foreach (var file in new[] { "ScRadio.resx", "ScRadio.es.resx" })
        {
            var r = ReadResx(file);
            foreach (var key in ResxKeys)
            {
                Assert.IsTrue(r.ContainsKey(key), $"{file}: falta {key}");
                Assert.IsFalse(string.IsNullOrWhiteSpace(r[key]), $"{file}: {key} vacia");
            }
        }
    }

    [TestMethod]
    public void BotonDeJoystickEs1Based()
    {
        Assert.AreEqual("Botón 1", Joy(0, 1, Es));
        Assert.AreEqual("Botón 5", Joy(4, 1, Es));
        Assert.AreEqual("Botón 128", Joy(127, 1, Es));
        Assert.AreEqual("Button 5", Joy(4, 1, En));
    }

    [TestMethod]
    public void SetaCuatroDirecciones()
    {
        Assert.AreEqual("POV 1 arriba", Joy(128, 0, Es));
        Assert.AreEqual("POV 1 dcha.", Joy(128, 9000, Es));
        Assert.AreEqual("POV 1 abajo", Joy(128, 18000, Es));
        Assert.AreEqual("POV 1 izq.", Joy(128, 27000, Es));
        Assert.AreEqual("POV 1 up", Joy(128, 0, En));
        Assert.AreEqual("POV 1 right", Joy(128, 9000, En));
        Assert.AreEqual("POV 1 down", Joy(128, 18000, En));
        Assert.AreEqual("POV 1 left", Joy(128, 27000, En));
    }

    [TestMethod]
    public void SetaDiagonales()
    {
        Assert.AreEqual("POV 1 arriba dcha.", Joy(128, 4500, Es));
        Assert.AreEqual("POV 1 abajo dcha.", Joy(128, 13500, Es));
        Assert.AreEqual("POV 1 abajo izq.", Joy(128, 22500, Es));
        Assert.AreEqual("POV 1 arriba izq.", Joy(128, 31500, Es));
        Assert.AreEqual("POV 1 up right", Joy(128, 4500, En));
        Assert.AreEqual("POV 1 down left", Joy(128, 22500, En));
    }

    [TestMethod]
    public void SetaNumeroSale_DelIndice()
    {
        Assert.AreEqual("POV 2 arriba", Joy(129, 0, Es));
        Assert.AreEqual("POV 4 izq.", Joy(131, 27000, Es));
    }

    [TestMethod]
    public void SetaCentradaYValoresRaros()
    {
        Assert.AreEqual("POV 1 centro", Joy(128, -1, Es));
        Assert.AreEqual("POV 1 centro", Joy(128, 65535, Es));
        Assert.AreEqual("POV 1 centre", Joy(128, -1, En));
        // no es multiplo de 45 grados: se muestra en grados, sin inventar una direccion
        Assert.AreEqual("POV 1 20°", Joy(128, 2000, Es));
        Assert.AreEqual("POV 1 22.5°", Joy(128, 2250, Es));
    }

    [TestMethod]
    public void XboxLetrasYHombros()
    {
        Assert.AreEqual("A", Xbox(A, Es));
        Assert.AreEqual("B", Xbox(B, Es));
        Assert.AreEqual("X", Xbox(X, Es));
        Assert.AreEqual("Y", Xbox(Y, Es));
        Assert.AreEqual("LB", Xbox(LeftShoulder, Es));
        Assert.AreEqual("RB", Xbox(RightShoulder, Es));
        Assert.AreEqual("Atrás", Xbox(Back, Es));
        Assert.AreEqual("Back", Xbox(Back, En));
        Assert.AreEqual("Inicio", Xbox(Start, Es));
        Assert.AreEqual("Start", Xbox(Start, En));
    }

    [TestMethod]
    public void XboxSticksYCruceta()
    {
        Assert.AreEqual("Stick izq.", Xbox(LeftThumb, Es));
        Assert.AreEqual("Stick dcha.", Xbox(RightThumb, Es));
        Assert.AreEqual("Left stick", Xbox(LeftThumb, En));
        Assert.AreEqual("Right stick", Xbox(RightThumb, En));
        Assert.AreEqual("Cruceta arriba", Xbox(DPadUp, Es));
        Assert.AreEqual("Cruceta abajo", Xbox(DPadDown, Es));
        Assert.AreEqual("Cruceta izq.", Xbox(DPadLeft, Es));
        Assert.AreEqual("Cruceta dcha.", Xbox(DPadRight, Es));
        Assert.AreEqual("D-pad up", Xbox(DPadUp, En));
        Assert.AreEqual("D-pad right", Xbox(DPadRight, En));
    }

    [TestMethod]
    public void XboxNoSeConfundeConJoystickNiPov()
    {
        // 128 (RightThumb) y 256 (LB) serian "POV n" si se tratasen como joystick; 2 y 4 serian "Boton 3" y "Boton 5"
        Assert.AreEqual("Stick dcha.", Xbox(128, Es));
        Assert.AreEqual("LB", Xbox(256, Es));
        Assert.AreEqual("Cruceta abajo", Xbox(2, Es));
        Assert.AreEqual("Botón 3", Joy(2, 1, Es));
    }

    [TestMethod]
    public void XboxMascaraDesconocidaEnHexadecimal()
    {
        Assert.AreEqual("0x0400", Xbox(0x0400, Es));
        Assert.AreEqual("0x0000", Xbox(0, Es));
    }
}
