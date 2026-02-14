using System;
using System.IO;
using System.Text;
using System.Xml;
using AxmlNet.Internal;

namespace AxmlNet
{
    public static class AxmlConverter
    {
        internal static void Convert(
            Stream axmlStream,
            XmlWriter xmlWriter,
            AxmlConverterOptions? options = null
        )
        {
            if (axmlStream == null)
                throw new ArgumentNullException(nameof(axmlStream));
            if (xmlWriter == null)
                throw new ArgumentNullException(nameof(xmlWriter));

            options ??= new AxmlConverterOptions();
            using var seekable = StreamUtil.EnsureSeekable(axmlStream, options.BufferIfNotSeekable);

            AxmlParser.Convert(seekable, xmlWriter);
        }

        public static string ConvertToXmlString(
            Stream axmlStream,
            AxmlConverterOptions? options = null,
            Encoding? encoding = null
        )
        {
            if (axmlStream == null)
                throw new ArgumentNullException(nameof(axmlStream));
            options ??= new AxmlConverterOptions();

            var sb = new StringBuilder(capacity: 64 * 1024);
            using (var sw = new StringWriter(sb))
            using (var xw = XmlWriter.Create(sw, options.CreateWriterSettings(encoding)))
            {
                Convert(axmlStream, xw, options);
                xw.Flush();
            }
            return sb.ToString();
        }

        public static void ConvertToFile(
            Stream axmlStream,
            string outputXmlPath,
            AxmlConverterOptions? options = null,
            Encoding? encoding = null
        )
        {
            if (axmlStream == null)
                throw new ArgumentNullException(nameof(axmlStream));
            if (outputXmlPath == null)
                throw new ArgumentNullException(nameof(outputXmlPath));

            options ??= new AxmlConverterOptions();
            using var fs = File.Create(outputXmlPath);
            using var xw = XmlWriter.Create(fs, options.CreateWriterSettings(encoding));
            Convert(axmlStream, xw, options);
            xw.Flush();
        }
    }
}
