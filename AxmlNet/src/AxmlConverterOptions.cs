using System;
using System.Collections.Generic;
using System.Text;
using System.Xml;

namespace AxmlNet
{
    public sealed class AxmlConverterOptions
    {
        /// <summary>If input stream is not seekable, converter will buffer it into memory.</summary>
        public bool BufferIfNotSeekable { get; set; } = true;

        /// <summary>Write XML declaration (<?xml ...?>).</summary>
        public bool WriteXmlDeclaration { get; set; } = true;

        /// <summary>Pretty print output.</summary>
        public bool Indent { get; set; } = true;

        /// <summary>XmlWriter NewLineHandling</summary>
        public NewLineHandling NewLineHandling { get; set; } = NewLineHandling.Entitize;

        internal XmlWriterSettings CreateWriterSettings(Encoding? encoding = null)
        {
            return new XmlWriterSettings
            {
                Encoding = encoding ?? new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                Indent = Indent,
                OmitXmlDeclaration = !WriteXmlDeclaration,
                NewLineHandling = NewLineHandling,
            };
        }
    }
}
