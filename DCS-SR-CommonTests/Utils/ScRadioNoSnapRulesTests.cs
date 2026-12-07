using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

[TestClass]
public class ScRadioNoSnapRulesTests
{
    private const uint WS_THICKFRAME = 0x00040000;
    private const uint WS_MINIMIZEBOX = 0x00020000;
    private const uint WS_POPUP = 0x80000000;

    [TestMethod]
    public void Strip_removes_only_the_maximize_box()
    {
        var style = WS_POPUP | WS_THICKFRAME | WS_MINIMIZEBOX | ScRadioNoSnapRules.WS_MAXIMIZEBOX;

        var stripped = ScRadioNoSnapRules.StripMaximizeBox(style);

        Assert.AreEqual(WS_POPUP | WS_THICKFRAME | WS_MINIMIZEBOX, stripped);
    }

    [TestMethod]
    public void Strip_keeps_resizing_frame()
    {
        Assert.AreNotEqual(0u, ScRadioNoSnapRules.StripMaximizeBox(WS_THICKFRAME | ScRadioNoSnapRules.WS_MAXIMIZEBOX) & WS_THICKFRAME);
    }

    [TestMethod]
    public void Strip_is_idempotent_and_leaves_styles_without_the_bit_alone()
    {
        Assert.AreEqual(WS_POPUP | WS_THICKFRAME, ScRadioNoSnapRules.StripMaximizeBox(WS_POPUP | WS_THICKFRAME));
        Assert.AreEqual(0u, ScRadioNoSnapRules.StripMaximizeBox(0u));
    }

    [TestMethod]
    public void Maximize_command_is_recognised_ignoring_the_low_bits_the_system_uses()
    {
        Assert.IsTrue(ScRadioNoSnapRules.IsMaximizeCommand(0xF030));
        Assert.IsTrue(ScRadioNoSnapRules.IsMaximizeCommand(0xF032)); // el sistema mete bits propios en los 4 bajos
    }

    [TestMethod]
    public void Move_size_minimize_and_restore_commands_are_not_blocked()
    {
        Assert.IsFalse(ScRadioNoSnapRules.IsMaximizeCommand(0xF010)); // SC_MOVE (arrastrar)
        Assert.IsFalse(ScRadioNoSnapRules.IsMaximizeCommand(0xF000)); // SC_SIZE (redimensionar)
        Assert.IsFalse(ScRadioNoSnapRules.IsMaximizeCommand(0xF020)); // SC_MINIMIZE
        Assert.IsFalse(ScRadioNoSnapRules.IsMaximizeCommand(0xF120)); // SC_RESTORE
        Assert.IsFalse(ScRadioNoSnapRules.IsMaximizeCommand(0xF060)); // SC_CLOSE
    }

    [TestMethod]
    public void Only_style_changes_and_caption_double_clicks_are_matched()
    {
        Assert.IsTrue(ScRadioNoSnapRules.IsStyleChange(-16)); // GWL_STYLE
        Assert.IsFalse(ScRadioNoSnapRules.IsStyleChange(-20)); // GWL_EXSTYLE
        Assert.IsTrue(ScRadioNoSnapRules.IsCaptionDoubleClick(2)); // HTCAPTION
        Assert.IsFalse(ScRadioNoSnapRules.IsCaptionDoubleClick(1)); // HTCLIENT
    }
}
