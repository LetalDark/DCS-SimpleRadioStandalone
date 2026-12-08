using System;
using System.Collections.Generic;
using System.Text.Json.Serialization.Metadata;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;

internal class JsonNetworkPropertiesResolver
{
    /// <summary>
    ///     For what goes over the TCP connection between client and server: SRClientBase.ClientVersion is something the
    ///     server keeps about a client (it is shown in the client list and the connection log), not part of what clients
    ///     tell each other. The client's own version travels in NetworkMessage.ClientVersion instead.
    /// </summary>
    public static void StripClientVersion(JsonTypeInfo jsonTypeInfo)
    {
        if (jsonTypeInfo.Kind != JsonTypeInfoKind.Object ||
            !typeof(Models.Player.SRClientBase).IsAssignableFrom(jsonTypeInfo.Type))
            return;

        for (var i = jsonTypeInfo.Properties.Count - 1; i >= 0; i--)
            if (jsonTypeInfo.Properties[i].Name == nameof(Models.Player.SRClientBase.ClientVersion))
                jsonTypeInfo.Properties.RemoveAt(i);
    }

    public static void StripNetworkIgnored(JsonTypeInfo jsonTypeInfo)
    {
        if (jsonTypeInfo.Kind != JsonTypeInfoKind.Object)
            return;

        if (jsonTypeInfo.Properties is List<JsonPropertyInfo>)
        {
            (jsonTypeInfo.Properties as List<JsonPropertyInfo>).RemoveAll(prop => Attribute.IsDefined(prop.PropertyType, typeof(JsonNetworkIgnoreSerializationAttribute)));
        }
        else
        {
            int i = jsonTypeInfo.Properties.Count - 1;
            while (i > -1)
            {
                var prop = jsonTypeInfo.Properties[i];
                if (Attribute.IsDefined(prop.PropertyType, typeof(JsonNetworkIgnoreSerializationAttribute)))
                {
                    jsonTypeInfo.Properties.RemoveAt(i);
                }
                else
                {
                    i--;
                }
            }
        }
    }
}