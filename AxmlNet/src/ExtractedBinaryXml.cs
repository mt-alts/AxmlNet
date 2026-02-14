using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using AxmlNet.Internal;

namespace AxmlNet
{
    /// <summary>
    /// Represents an extracted XML resource from an Android package.
    /// Handles the transformation from raw binary (AXML) or plain text to a string.
    /// </summary>
    public sealed class ExtractedBinaryXml
    {
        public ExtractedBinaryXml(string sourceName, string entryPath, byte[] rawData)
        {
            SourceName = sourceName ?? throw new ArgumentNullException(nameof(sourceName));
            EntryPath = entryPath ?? throw new ArgumentNullException(nameof(entryPath));
            RawData = rawData ?? throw new ArgumentNullException(nameof(rawData));
        }

        /// <summary>The name of the source container (e.g., "base.apk" or "app.apks").</summary>
        public string SourceName { get; }

        /// <summary>The internal ZIP path of the resource (e.g., "res/xml/config.xml").</summary>
        public string EntryPath { get; }

        /// <summary>The raw content bytes, which could be either Binary AXML or Plain Text XML.</summary>
        public byte[] RawData { get; }

        /// <summary>
        /// Automatically detects the format of <see cref="RawData"/> and converts it to a string.
        /// If the content is Binary AXML, it uses the <see cref="AxmlConverter"/>.
        /// If the content is already text, it decodes it using the appropriate encoding.
        /// </summary>
        /// <param name="options">Conversion options for the AXML engine.</param>
        /// <param name="encoding">Fallback encoding for plain text decoding.</param>
        /// <returns>The decoded XML string.</returns>
        public string ConvertToXml(AxmlConverterOptions? options = null, Encoding? encoding = null)
        {
            // The smart decoder determines if we should call the AXML parser or treat as string
            var decoded = XmlPayloadDecoder.DecodeSmart(
                RawData,
                axmlToXml: bytes =>
                {
                    using var ms = new MemoryStream(bytes, writable: false);
                    return AxmlConverter.ConvertToXmlString(ms, options, encoding);
                }
            );
            return decoded.XmlText
                ?? throw new InvalidDataException(
                    $"Failed to decode XML content for '{EntryPath}'."
                );
        }
    }
}
