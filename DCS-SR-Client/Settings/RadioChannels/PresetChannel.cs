namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Settings.RadioChannels;

public class PresetChannel
{
    public string Text { get; set; }
    public object Value { get; set; }
    public int Channel { get; set; }
    
    public int MidsChannel { get; set; }

    // SC-Radio: el nombre tal como esta en el archivo, sin el "N: " que le pone PresetChannelsViewModel.NameChannel (la rejilla del panel agrupa por nombre)
    public string ScRadioName { get; set; }

    public override string ToString()
    {
        return Text;
    }
}