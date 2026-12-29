using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Themes;
using Path = System.IO.Path;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

// SC-Radio: el panel se repinta cada 80 ms y solo debe tocar lo que cambia (ScRadioMfd.Paint / Write), con y sin el tema puesto.
[TestClass]
public class ScRadioRepaintTests
{
    private static readonly Color LcdGreen = Color.FromRgb(0x00, 0xFF, 0x00);
    private static readonly Color LcdCyan = Color.FromRgb(0x5C, 0xF2, 0xFF);
    private static readonly Color LedGreen = Color.FromRgb(0x2B, 0xE0, 0x6B);

    private static void Sta(Action test)
    {
        ExceptionDispatchInfo failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                test();
            }
            catch (Exception e)
            {
                failure = ExceptionDispatchInfo.Capture(e);
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }

    // El tema aplica sus cambios aplazados: se deja que corran
    private static void Pump()
    {
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
    }

    private static Func<int> CountChanges(DependencyObject d, DependencyProperty property)
    {
        var changes = 0;
        DependencyPropertyDescriptor.FromProperty(property, d.GetType()).AddValueChanged(d, (_, _) => changes++);
        return () => changes;
    }

    private static Color ColorOf(Brush brush)
    {
        return ((SolidColorBrush)brush).Color;
    }

    [TestMethod]
    public void PaintOnlyAssignsWhenTheColourChanges()
    {
        Sta(() =>
        {
            var dot = new Ellipse();
            var changes = CountChanges(dot, Shape.FillProperty);

            for (var i = 0; i < 20; i++) ScRadioMfd.Paint(dot, Shape.FillProperty, Colors.Red);
            Assert.AreEqual(1, changes());

            ScRadioMfd.Paint(dot, Shape.FillProperty, Colors.Orange);
            ScRadioMfd.Paint(dot, Shape.FillProperty, Colors.Red);
            Assert.AreEqual(3, changes());
            Assert.AreEqual(Colors.Red, ColorOf(dot.Fill));
        });
    }

    [TestMethod]
    public void PaintLeavesTheThemedLedAlone()
    {
        Sta(() =>
        {
            var dot = new Ellipse();
            ScRadioMfd.SetLed(dot, true);
            ScRadioMfd.Paint(dot, Shape.FillProperty, Colors.Green);
            Pump();
            Assert.AreEqual(LedGreen, ColorOf(dot.Fill));

            var changes = CountChanges(dot, Shape.FillProperty);
            for (var i = 0; i < 20; i++) ScRadioMfd.Paint(dot, Shape.FillProperty, Colors.Green);
            Pump();
            Assert.AreEqual(0, changes());

            ScRadioMfd.Paint(dot, Shape.FillProperty, Colors.DarkBlue);
            Pump();
            ScRadioMfd.Paint(dot, Shape.FillProperty, Colors.Green);
            Pump();
            Assert.AreEqual(LedGreen, ColorOf(dot.Fill));
        });
    }

    [TestMethod]
    public void PaintLeavesTheThemedDisplayAlone()
    {
        Sta(() =>
        {
            var text = new TextBlock();
            ScRadioMfd.SetLcdText(text, true);
            ScRadioMfd.Paint(text, TextBlock.ForegroundProperty, LcdGreen);
            Pump();
            Assert.AreEqual(LcdCyan, ColorOf(text.Foreground));

            var changes = CountChanges(text, TextBlock.ForegroundProperty);
            for (var i = 0; i < 20; i++) ScRadioMfd.Paint(text, TextBlock.ForegroundProperty, LcdGreen);
            Pump();
            Assert.AreEqual(0, changes());

            ScRadioMfd.Paint(text, TextBlock.ForegroundProperty, Colors.White);
            Assert.AreEqual(Colors.White, ColorOf(text.Foreground));
            ScRadioMfd.Paint(text, TextBlock.ForegroundProperty, LcdGreen);
            Pump();
            Assert.AreEqual(LcdCyan, ColorOf(text.Foreground));
        });
    }

    [TestMethod]
    public void PaintRestoresAColourChangedElsewhere()
    {
        Sta(() =>
        {
            var button = new Button();
            ScRadioMfd.Paint(button, Control.ForegroundProperty, Colors.Orange);
            button.Foreground = Brushes.White;

            ScRadioMfd.Paint(button, Control.ForegroundProperty, Colors.Orange);

            Assert.AreEqual(Colors.Orange, ColorOf(button.Foreground));
        });
    }

    [TestMethod]
    public void PaintPinsTheColourOverAStyle()
    {
        Sta(() =>
        {
            var style = new Style(typeof(Button));
            style.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.Gray));
            style.Triggers.Add(disabled);
            var button = new Button { Style = style };

            ScRadioMfd.Paint(button, Control.ForegroundProperty, Colors.White);
            button.IsEnabled = false;

            Assert.AreEqual(Colors.White, ColorOf(button.Foreground));
        });
    }

    [TestMethod]
    public void WriteKeepsTheUpperCaseOfTheTheme()
    {
        Sta(() =>
        {
            var label = new TextBlock();
            ScRadioMfd.SetUpperCase(label, true);
            ScRadioMfd.Write(label, "Global");
            Pump();
            Assert.AreEqual("GLOBAL", label.Text);

            var changes = CountChanges(label, TextBlock.TextProperty);
            for (var i = 0; i < 20; i++) ScRadioMfd.Write(label, "Global");
            Pump();
            Assert.AreEqual(0, changes());

            ScRadioMfd.Write(label, "Naves");
            Pump();
            Assert.AreEqual("NAVES", label.Text);

            label.Text = "otra cosa";
            Pump();
            ScRadioMfd.Write(label, "Naves");
            Pump();
            Assert.AreEqual("NAVES", label.Text);
        });
    }

    [TestMethod]
    public void WriteWithoutUpperCaseSeesACaseChange()
    {
        Sta(() =>
        {
            var label = new TextBlock();
            ScRadioMfd.Write(label, "Flota");
            ScRadioMfd.Write(label, "FLOTA");
            Assert.AreEqual("FLOTA", label.Text);

            ScRadioMfd.Write(label, null);
            Assert.AreEqual("", label.Text);
        });
    }

    // --------------------------------------------------------- el codigo del panel (texto)

    // SC-Radio: lo que no se ve probando Paint y Write sueltos: que el refresco del panel no vuelva a asignar a mano
    [TestMethod]
    public void ThePanelCodeDoesNotGoBackToAssigningOnEveryRefresh()
    {
        var files = new[] { "AwacsIntercomControlGroup", "AwacsOverlay", "AwacsRadioControlGroup" };
        var brushes = new List<string>();
        var forbidden = new List<string>();

        foreach (var name in files)
        {
            var lines = File.ReadAllLines(Find(
                $"DCS-SR-Client/UI/ClientWindow/AwacsRadioOverlayWindow/{name}.xaml.cs"));
            for (var i = 0; i < lines.Length; i++)
            {
                var code = lines[i].Trim();
                if (code.StartsWith("//", StringComparison.Ordinal)) continue;

                var where = $"{name}.xaml.cs:{i + 1}: {code}";
                if (Regex.IsMatch(code, @"new\s+[\w.]*SolidColorBrush\b")) brushes.Add(where);
                if (Regex.IsMatch(code, @"\.Fill\s*=(?!=)|\bRadioLabel\.Text\s*=(?!=)|Text\s*\+="))
                    forbidden.Add(where);
            }
        }

        Assert.AreEqual(0, forbidden.Count,
            "usar ScRadioMfd.Paint / Write y asignar el texto entero una vez:\n" + string.Join("\n", forbidden));
        Assert.AreEqual(1, brushes.Count,
            "un pincel nuevo se dibuja aunque el color no cambie; solo vale el de CreateOffGray:\n" + string.Join("\n", brushes));

        var control = File.ReadAllText(Find(
            "DCS-SR-Client/UI/ClientWindow/AwacsRadioOverlayWindow/AwacsRadioControlGroup.xaml.cs"));
        Assert.IsTrue(Regex.IsMatch(control, @"CreateOffGray\(\)\s*\{\s*var brush = new SolidColorBrush\b"),
            "el unico pincel nuevo tiene que ser el de CreateOffGray");
    }

    private static string Find(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, relative)))
            dir = dir.Parent;
        Assert.IsNotNull(dir, "no se encuentra " + relative);
        return Path.Combine(dir.FullName, relative);
    }
}
