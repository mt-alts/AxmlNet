using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AxmlNet.Internal
{
    internal static class XmlPayloadDecoder
    {
        private const ushort RES_XML_TYPE = 0x0003;
        private const ushort RES_CHUNK_HEADER_SIZE = 0x0008;

        /// <summary>
        /// Determines if the provided data is an Android Binary XML by validating the
        /// ResChunk_header (type, header size, and total size metadata).
        /// </summary>
        /// <param name="data">The byte span to analyze.</param>
        /// <returns>True if the signature matches the AXML specification; otherwise, false.</returns>
        public static bool LooksLikeBinaryAxml(ReadOnlySpan<byte> data)
        {
            if (data.Length < 8)
                return false;

            ushort type = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(0, 2));
            ushort headerSize = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(2, 2));
            uint totalSize = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4, 4));

            return type == RES_XML_TYPE
                && headerSize == RES_CHUNK_HEADER_SIZE
                && totalSize > 0
                && totalSize <= data.Length;
        }

        /// <summary>
        /// Decodes the payload by sniffing its format. If the data is identified as Binary AXML,
        /// it invokes the converter; otherwise, it treats it as Plain Text XML.
        /// </summary>
        /// <param name="data">The raw bytes of the XML file.</param>
        /// <param name="axmlToXml">Optional custom delegate for AXML to XML transformation.</param>
        /// <returns>A <see cref="DecodedXmlPayload"/> containing the kind and the decoded string.</returns>
        public static DecodedXmlPayload DecodeSmart(
            byte[] data,
            Func<byte[], string>? axmlToXml = null
        )
        {
            if (LooksLikeBinaryAxml(data))
            {
                try
                {
                    string xml;
                    if (axmlToXml != null)
                    {
                        xml = axmlToXml(data);
                    }
                    else
                    {
                        using var ms = new MemoryStream(data, writable: false);
                        xml = AxmlConverter.ConvertToXmlString(ms);
                    }
                    return new DecodedXmlPayload(XmlPayloadKind.BinaryAxml, xml, data);
                }
                catch
                {
                    // Fallback in case of parsing errors despite a valid signature
                    return new DecodedXmlPayload(XmlPayloadKind.Unknown, null, data);
                }
            }

            // Handle non-binary XML as text
            string text = DecodeTextBestEffort(data);
            return new DecodedXmlPayload(XmlPayloadKind.TextXml, text, data);
        }

        /// <summary>
        /// Attempts to detect the encoding and decode the byte array into a string.
        /// Supports BOM-based detection and fallback heuristics for UTF-16 and UTF-8.
        /// </summary>
        /// <param name="data">The raw text bytes.</param>
        /// <returns>The decoded string content.</returns>
        private static string DecodeTextBestEffort(byte[] data)
        {
            if (data.Length >= 2)
            {
                // UTF-16 Little Endian BOM
                if (data[0] == 0xFF && data[1] == 0xFE)
                    return Encoding.Unicode.GetString(data);

                // UTF-16 Big Endian BOM
                if (data[0] == 0xFE && data[1] == 0xFF)
                    return Encoding.BigEndianUnicode.GetString(data);
            }

            // UTF-8 BOM
            if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
                return Encoding.UTF8.GetString(data);

            // Heuristic: Check for high frequency of null bytes to guess UTF-16 LE
            int zeros = 0;
            int checkLen = Math.Min(data.Length, 512);
            for (int i = 0; i < checkLen; i++)
                if (data[i] == 0)
                    zeros++;

            // If more than 10% are null bytes, assume UTF-16 LE
            return (zeros > (checkLen / 10))
                ? Encoding.Unicode.GetString(data)
                : Encoding.UTF8.GetString(data);
        }
    }
}
