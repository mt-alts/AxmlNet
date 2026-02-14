using System;
using System.Collections.Generic;
using System.Text;

namespace AxmlNet.Internal
{
    internal sealed record DecodedXmlPayload(XmlPayloadKind Kind, string? XmlText, byte[]? RawData);
}
