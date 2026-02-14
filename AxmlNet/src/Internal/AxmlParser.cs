using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;

namespace AxmlNet.Internal
{
    internal static class AxmlParser
    {
        // Resource chunk types
        private const ushort RES_STRING_POOL_TYPE = 0x0001;
        private const ushort RES_XML_TYPE = 0x0003;
        private const ushort RES_XML_RESOURCE_MAP_TYPE = 0x0180;

        private const ushort RES_XML_START_NAMESPACE_TYPE = 0x0100;
        private const ushort RES_XML_END_NAMESPACE_TYPE = 0x0101;
        private const ushort RES_XML_START_ELEMENT_TYPE = 0x0102;
        private const ushort RES_XML_END_ELEMENT_TYPE = 0x0103;
        private const ushort RES_XML_CDATA_TYPE = 0x0104;

        internal static void Convert(Stream axmlStream, XmlWriter writer)
        {
            if (axmlStream == null)
                throw new ArgumentNullException(nameof(axmlStream));
            if (writer == null)
                throw new ArgumentNullException(nameof(writer));
            if (!axmlStream.CanRead)
                throw new ArgumentException("Stream must be readable.", nameof(axmlStream));
            if (!axmlStream.CanSeek)
                throw new ArgumentException(
                    "Stream must be seekable (buffer it first).",
                    nameof(axmlStream)
                );

            using var br = new BinaryReader(axmlStream, Encoding.UTF8, leaveOpen: true);

            var first = ReadChunkHeader(br);
            if (first.Type != RES_XML_TYPE)
                throw new InvalidDataException(
                    $"Not a binary Android XML (AXML). First chunk type was 0x{first.Type:X4}."
                );

            StringPool? stringPool = null;

            // Optional resource map (not required for manifest)
            var resourceMap = new List<uint>();

            // Namespace management: binary XML contains start/end namespace events.
            var pendingNsDecls = new List<NamespaceDecl>();
            var nsStack = new Stack<NamespaceDecl>();
            var uriToPrefixStack = new Dictionary<string, Stack<string>>(StringComparer.Ordinal);
            int generatedPrefixCounter = 0;

            // Element stack for well-formed output
            var elementStack = new Stack<ElementName>();

            writer.WriteStartDocument();

            long endOfDoc = first.ChunkStart + first.Size;
            while (br.BaseStream.Position < endOfDoc)
            {
                if (endOfDoc - br.BaseStream.Position < 8)
                    break;

                var chunk = ReadChunkHeader(br);
                long chunkEnd = chunk.ChunkStart + chunk.Size;

                switch (chunk.Type)
                {
                    case RES_STRING_POOL_TYPE:
                        stringPool = StringPool.ReadFrom(br, chunk);
                        break;

                    case RES_XML_RESOURCE_MAP_TYPE:
                        ReadResourceMap(br, chunk, resourceMap);
                        break;

                    case RES_XML_START_NAMESPACE_TYPE:
                        RequireStringPool(stringPool);
                        ReadStartNamespace(
                            br,
                            stringPool!,
                            pendingNsDecls,
                            nsStack,
                            uriToPrefixStack,
                            ref generatedPrefixCounter
                        );
                        break;

                    case RES_XML_END_NAMESPACE_TYPE:
                        RequireStringPool(stringPool);
                        ReadEndNamespace(br, nsStack, uriToPrefixStack);
                        break;

                    case RES_XML_START_ELEMENT_TYPE:
                        RequireStringPool(stringPool);
                        ReadStartElement(
                            br,
                            stringPool!,
                            pendingNsDecls,
                            uriToPrefixStack,
                            writer,
                            elementStack
                        );
                        break;

                    case RES_XML_END_ELEMENT_TYPE:
                        RequireStringPool(stringPool);
                        ReadEndElement(br, writer, elementStack);
                        break;

                    case RES_XML_CDATA_TYPE:
                        RequireStringPool(stringPool);
                        ReadCData(br, stringPool!, writer);
                        break;

                    default:
                        // Unknown chunk: skip
                        break;
                }

                // Jump to chunk end (defensive)
                if (br.BaseStream.Position != chunkEnd)
                    br.BaseStream.Position = chunkEnd;
            }

            while (elementStack.Count > 0)
            {
                writer.WriteEndElement();
                elementStack.Pop();
            }

            writer.WriteEndDocument();
        }

        private static void RequireStringPool(StringPool? sp)
        {
            if (sp == null)
                throw new InvalidDataException("AXML string pool not found before XML events.");
        }

        private static void ReadResourceMap(
            BinaryReader br,
            ChunkHeader chunk,
            List<uint> resourceMap
        )
        {
            long bytes = chunk.Size - chunk.HeaderSize;
            if (bytes < 0)
                throw new InvalidDataException("Invalid resource map chunk size.");

            int count = (int)(bytes / 4);
            resourceMap.Clear();
            resourceMap.Capacity = Math.Max(resourceMap.Capacity, count);

            for (int i = 0; i < count; i++)
                resourceMap.Add(br.ReadUInt32());
        }

        private static void ReadStartNamespace(
            BinaryReader br,
            StringPool sp,
            List<NamespaceDecl> pendingNsDecls,
            Stack<NamespaceDecl> nsStack,
            Dictionary<string, Stack<string>> uriToPrefixStack,
            ref int generatedPrefixCounter
        )
        {
            _ = br.ReadUInt32(); // lineNumber
            _ = br.ReadUInt32(); // comment

            int prefixIdx = br.ReadInt32();
            int uriIdx = br.ReadInt32();

            string? prefix = sp.GetString(prefixIdx);
            string? uri = sp.GetString(uriIdx);

            if (string.IsNullOrEmpty(uri))
                return;

            if (string.IsNullOrEmpty(prefix))
                prefix = "ns" + (generatedPrefixCounter++).ToString(CultureInfo.InvariantCulture);

            var decl = new NamespaceDecl(prefix!, uri!);

            pendingNsDecls.Add(decl);
            nsStack.Push(decl);

            if (!uriToPrefixStack.TryGetValue(uri!, out var stack))
            {
                stack = new Stack<string>();
                uriToPrefixStack[uri!] = stack;
            }
            stack.Push(prefix!);
        }

        private static void ReadEndNamespace(
            BinaryReader br,
            Stack<NamespaceDecl> nsStack,
            Dictionary<string, Stack<string>> uriToPrefixStack
        )
        {
            _ = br.ReadUInt32(); // lineNumber
            _ = br.ReadUInt32(); // comment
            _ = br.ReadInt32(); // prefixIdx
            _ = br.ReadInt32(); // uriIdx

            if (nsStack.Count == 0)
                return;
            var decl = nsStack.Pop();

            if (uriToPrefixStack.TryGetValue(decl.Uri, out var stack) && stack.Count > 0)
            {
                // Pop one level (best-effort)
                stack.Pop();
                if (stack.Count == 0)
                    uriToPrefixStack.Remove(decl.Uri);
            }
        }

        private static void ReadStartElement(
            BinaryReader br,
            StringPool sp,
            List<NamespaceDecl> pendingNsDecls,
            Dictionary<string, Stack<string>> uriToPrefixStack,
            XmlWriter writer,
            Stack<ElementName> elementStack
        )
        {
            _ = br.ReadUInt32(); // lineNumber
            _ = br.ReadUInt32(); // comment

            int nsIdx = br.ReadInt32();
            int nameIdx = br.ReadInt32();

            // ResXMLTree_attrExt
            _ = br.ReadUInt16(); // attributeStart
            _ = br.ReadUInt16(); // attributeSize
            ushort attributeCount = br.ReadUInt16();
            _ = br.ReadUInt16(); // idIndex
            _ = br.ReadUInt16(); // classIndex
            _ = br.ReadUInt16(); // styleIndex

            string? nsUri = sp.GetString(nsIdx);
            string? name = sp.GetString(nameIdx);

            if (string.IsNullOrEmpty(name))
                name = "unknown";

            SplitName(name!, out var embeddedPrefix, out var localName);

            string prefixToUse = "";
            string namespaceToUse = "";

            if (!string.IsNullOrEmpty(nsUri))
            {
                namespaceToUse = nsUri!;
                prefixToUse = ResolvePrefixForUri(nsUri!, uriToPrefixStack) ?? embeddedPrefix ?? "";
            }

            writer.WriteStartElement(prefixToUse, localName, namespaceToUse);

            // Write pending xmlns declarations onto this element
            if (pendingNsDecls.Count > 0)
            {
                foreach (var decl in pendingNsDecls)
                {
                    if (string.IsNullOrEmpty(decl.Prefix))
                        writer.WriteAttributeString("xmlns", null, null, decl.Uri);
                    else
                        writer.WriteAttributeString("xmlns", decl.Prefix, null, decl.Uri);
                }
                pendingNsDecls.Clear();
            }

            for (int i = 0; i < attributeCount; i++)
            {
                int attrNsIdx = br.ReadInt32();
                int attrNameIdx = br.ReadInt32();
                int attrRawValueIdx = br.ReadInt32();

                var tv = TypedValue.ReadFrom(br);

                string? attrNsUri = sp.GetString(attrNsIdx);
                string? attrName = sp.GetString(attrNameIdx);

                if (string.IsNullOrEmpty(attrName))
                    continue;

                SplitName(attrName!, out var attrEmbeddedPrefix, out var attrLocal);

                string attrPrefix = "";
                string attrNs = "";

                if (!string.IsNullOrEmpty(attrNsUri))
                {
                    attrNs = attrNsUri!;
                    attrPrefix =
                        ResolvePrefixForUri(attrNsUri!, uriToPrefixStack)
                        ?? attrEmbeddedPrefix
                        ?? "";
                }

                string attrValue =
                    attrRawValueIdx >= 0
                        ? (sp.GetString(attrRawValueIdx) ?? "")
                        : tv.ToXmlString(sp);

                if (!string.IsNullOrEmpty(attrNs))
                    writer.WriteAttributeString(attrPrefix, attrLocal, attrNs, attrValue);
                else
                    writer.WriteAttributeString(attrLocal, attrValue);
            }

            elementStack.Push(new ElementName(prefixToUse, localName, namespaceToUse));
        }

        private static void ReadEndElement(
            BinaryReader br,
            XmlWriter writer,
            Stack<ElementName> elementStack
        )
        {
            _ = br.ReadUInt32(); // lineNumber
            _ = br.ReadUInt32(); // comment
            _ = br.ReadInt32(); // ns
            _ = br.ReadInt32(); // name

            writer.WriteEndElement();
            if (elementStack.Count > 0)
                elementStack.Pop();
        }

        private static void ReadCData(BinaryReader br, StringPool sp, XmlWriter writer)
        {
            _ = br.ReadUInt32(); // lineNumber
            _ = br.ReadUInt32(); // comment
            int dataIdx = br.ReadInt32();
            _ = TypedValue.ReadFrom(br); // typed value

            string text = sp.GetString(dataIdx) ?? "";
            writer.WriteString(text);
        }

        private static string? ResolvePrefixForUri(
            string uri,
            Dictionary<string, Stack<string>> uriToPrefixStack
        )
        {
            if (uriToPrefixStack.TryGetValue(uri, out var stack) && stack.Count > 0)
                return stack.Peek();
            return null;
        }

        private static void SplitName(string name, out string? prefix, out string local)
        {
            int colon = name.IndexOf(':');
            if (colon > 0 && colon < name.Length - 1)
            {
                prefix = name.Substring(0, colon);
                local = name.Substring(colon + 1);
            }
            else
            {
                prefix = null;
                local = name;
            }
        }

        private readonly struct NamespaceDecl
        {
            public NamespaceDecl(string prefix, string uri)
            {
                Prefix = prefix;
                Uri = uri;
            }

            public string Prefix { get; }
            public string Uri { get; }
        }

        private readonly struct ElementName
        {
            public ElementName(string prefix, string local, string ns)
            {
                Prefix = prefix;
                LocalName = local;
                NamespaceUri = ns;
            }

            public string Prefix { get; }
            public string LocalName { get; }
            public string NamespaceUri { get; }
        }

        internal readonly struct ChunkHeader
        {
            public ChunkHeader(ushort type, ushort headerSize, uint size, long chunkStart)
            {
                Type = type;
                HeaderSize = headerSize;
                Size = size;
                ChunkStart = chunkStart;
            }

            public ushort Type { get; }
            public ushort HeaderSize { get; }
            public uint Size { get; }
            public long ChunkStart { get; }
        }

        private static ChunkHeader ReadChunkHeader(BinaryReader br)
        {
            long start = br.BaseStream.Position;
            ushort type = br.ReadUInt16();
            ushort headerSize = br.ReadUInt16();
            uint size = br.ReadUInt32();

            if (headerSize < 8)
                throw new InvalidDataException(
                    $"Invalid chunk headerSize={headerSize} for type=0x{type:X4}."
                );

            if (size < headerSize)
                throw new InvalidDataException(
                    $"Invalid chunk size={size} < headerSize={headerSize} for type=0x{type:X4}."
                );

            return new ChunkHeader(type, headerSize, size, start);
        }
    }

    internal sealed class StringPool
    {
        private const uint UTF8_FLAG = 1u << 8;
        private readonly string?[] _strings;

        private StringPool(string?[] strings) => _strings = strings;

        public string? GetString(int index)
        {
            if (index < 0 || index >= _strings.Length)
                return null;
            return _strings[index];
        }

        public static StringPool ReadFrom(BinaryReader br, object chunkHeaderObj)
        {
            var chunk = (AxmlNet.Internal.AxmlParser.ChunkHeader)chunkHeaderObj; // internal-only usage; keeps call sites small
            long chunkStart = chunk.ChunkStart;
            uint chunkSize = chunk.Size;
            ushort headerSize = chunk.HeaderSize;

            // ResStringPool_header (after ResChunk_header)
            uint stringCount = br.ReadUInt32();
            uint styleCount = br.ReadUInt32();
            uint flags = br.ReadUInt32();
            uint stringsStart = br.ReadUInt32();
            uint stylesStart = br.ReadUInt32();

            bool isUtf8 = (flags & UTF8_FLAG) != 0;

            var stringOffsets = new uint[stringCount];
            for (int i = 0; i < stringCount; i++)
                stringOffsets[i] = br.ReadUInt32();

            // Skip style offsets
            for (int i = 0; i < styleCount; i++)
                _ = br.ReadUInt32();

            long chunkEnd = chunkStart + chunkSize;
            long stringsBase = chunkStart + stringsStart;

            if (stringsBase < chunkStart || stringsBase > chunkEnd)
                throw new InvalidDataException("Invalid string pool stringsStart.");

            var strings = new string?[stringCount];

            long savedPos = br.BaseStream.Position;

            for (int i = 0; i < stringCount; i++)
            {
                long pos = stringsBase + stringOffsets[i];
                if (pos < chunkStart || pos >= chunkEnd)
                {
                    strings[i] = null;
                    continue;
                }

                br.BaseStream.Position = pos;
                strings[i] = isUtf8 ? ReadUtf8String(br, chunkEnd) : ReadUtf16String(br, chunkEnd);
            }

            br.BaseStream.Position = savedPos;
            return new StringPool(strings);
        }

        private static string ReadUtf8String(BinaryReader br, long chunkEnd)
        {
            _ = ReadVarintU8(br, chunkEnd); // char count
            int byteCount = ReadVarintU8(br, chunkEnd);
            if (byteCount < 0 || br.BaseStream.Position + byteCount > chunkEnd)
                return "";

            var bytes = br.ReadBytes(byteCount);
            if (br.BaseStream.Position < chunkEnd)
                _ = br.ReadByte(); // terminator (best-effort)
            return Encoding.UTF8.GetString(bytes);
        }

        private static string ReadUtf16String(BinaryReader br, long chunkEnd)
        {
            int u16len = ReadVarintU16(br, chunkEnd);
            int byteCount = checked(u16len * 2);
            if (byteCount < 0 || br.BaseStream.Position + byteCount > chunkEnd)
                return "";

            byte[] bytes = br.ReadBytes(byteCount);
            if (br.BaseStream.Position + 2 <= chunkEnd)
                _ = br.ReadUInt16(); // terminator
            return Encoding.Unicode.GetString(bytes);
        }

        private static int ReadVarintU8(BinaryReader br, long chunkEnd)
        {
            if (br.BaseStream.Position + 1 > chunkEnd)
                return 0;
            byte b = br.ReadByte();
            if ((b & 0x80) == 0)
                return b;

            if (br.BaseStream.Position + 1 > chunkEnd)
                return (b & 0x7F) << 8;
            byte b2 = br.ReadByte();
            return ((b & 0x7F) << 8) | b2;
        }

        private static int ReadVarintU16(BinaryReader br, long chunkEnd)
        {
            if (br.BaseStream.Position + 2 > chunkEnd)
                return 0;
            ushort s = br.ReadUInt16();
            if ((s & 0x8000) == 0)
                return s;

            if (br.BaseStream.Position + 2 > chunkEnd)
                return (s & 0x7FFF) << 16;
            ushort s2 = br.ReadUInt16();
            return ((s & 0x7FFF) << 16) | s2;
        }
    }

    internal readonly struct TypedValue
    {
        public readonly ushort Size;
        public readonly byte Res0;
        public readonly byte DataType;
        public readonly uint Data;

        public TypedValue(ushort size, byte res0, byte dataType, uint data)
        {
            Size = size;
            Res0 = res0;
            DataType = dataType;
            Data = data;
        }

        public static TypedValue ReadFrom(BinaryReader br)
        {
            ushort size = br.ReadUInt16();
            byte res0 = br.ReadByte();
            byte dataType = br.ReadByte();
            uint data = br.ReadUInt32();
            return new TypedValue(size, res0, dataType, data);
        }

        private const byte TYPE_NULL = 0x00;
        private const byte TYPE_REFERENCE = 0x01;
        private const byte TYPE_ATTRIBUTE = 0x02;
        private const byte TYPE_STRING = 0x03;
        private const byte TYPE_FLOAT = 0x04;
        private const byte TYPE_DIMENSION = 0x05;
        private const byte TYPE_FRACTION = 0x06;

        private const byte TYPE_INT_DEC = 0x10;
        private const byte TYPE_INT_HEX = 0x11;
        private const byte TYPE_INT_BOOLEAN = 0x12;

        private const byte TYPE_INT_COLOR_ARGB8 = 0x1c;
        private const byte TYPE_INT_COLOR_RGB8 = 0x1d;
        private const byte TYPE_INT_COLOR_ARGB4 = 0x1e;
        private const byte TYPE_INT_COLOR_RGB4 = 0x1f;

        public string ToXmlString(StringPool sp)
        {
            switch (DataType)
            {
                case TYPE_NULL:
                    return "";

                case TYPE_STRING:
                    return sp.GetString(unchecked((int)Data)) ?? "";

                case TYPE_REFERENCE:
                    return "@" + FormatResId(Data);

                case TYPE_ATTRIBUTE:
                    return "?" + FormatResId(Data);

                case TYPE_FLOAT:
                    return BitConverter
                        .Int32BitsToSingle(unchecked((int)Data))
                        .ToString("R", CultureInfo.InvariantCulture);

                case TYPE_INT_DEC:
                    return unchecked((int)Data).ToString(CultureInfo.InvariantCulture);

                case TYPE_INT_HEX:
                    return "0x" + Data.ToString("x", CultureInfo.InvariantCulture);

                case TYPE_INT_BOOLEAN:
                    return Data != 0 ? "true" : "false";

                case TYPE_DIMENSION:
                    return ComplexToDimension(Data);

                case TYPE_FRACTION:
                    return ComplexToFraction(Data);

                case TYPE_INT_COLOR_ARGB8:
                case TYPE_INT_COLOR_RGB8:
                case TYPE_INT_COLOR_ARGB4:
                case TYPE_INT_COLOR_RGB4:
                    return "#" + Data.ToString("x8", CultureInfo.InvariantCulture);

                default:
                    return "0x" + Data.ToString("x", CultureInfo.InvariantCulture);
            }
        }

        private static string FormatResId(uint id) =>
            "0x" + id.ToString("x8", CultureInfo.InvariantCulture);

        private static readonly float[] RADIX_MULTS = new[]
        {
            1.0f / (1 << 23),
            1.0f / (1 << 16),
            1.0f / (1 << 8),
            1.0f / (1 << 0),
        };

        private static readonly string[] DIMENSION_UNITS = { "px", "dp", "sp", "pt", "in", "mm" };
        private static readonly string[] FRACTION_UNITS = { "%", "%p" };

        private static float ComplexToFloat(uint complex)
        {
            int mantissa = unchecked((int)(complex & 0xFFFFFF00)) >> 8;
            int radix = (int)((complex >> 4) & 0x3);
            return mantissa * RADIX_MULTS[radix];
        }

        private static string ComplexToDimension(uint complex)
        {
            int unit = (int)(complex & 0xF);
            float value = ComplexToFloat(complex);
            string unitStr =
                unit >= 0 && unit < DIMENSION_UNITS.Length ? DIMENSION_UNITS[unit] : "unknown";
            return value.ToString("0.######", CultureInfo.InvariantCulture) + unitStr;
        }

        private static string ComplexToFraction(uint complex)
        {
            int unit = (int)(complex & 0xF);
            float value = ComplexToFloat(complex) * 100.0f;
            string unitStr = unit >= 0 && unit < FRACTION_UNITS.Length ? FRACTION_UNITS[unit] : "%";
            return value.ToString("0.######", CultureInfo.InvariantCulture) + unitStr;
        }
    }
}
