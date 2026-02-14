using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace AxmlNet
{
    /// <summary>
    /// Provides utility methods to extract and decode XML files from Android APK and APKS containers.
    /// </summary>
    public static class ApkBinaryXmlExtractor
    {
        private const ushort RES_XML_TYPE = 0x0003;

        /// <summary>
        /// Reads an entry from an APK or APKS container.
        /// Automatically converts binary AXML to text XML using AxmlConverter, or returns the raw text if already in XML format.
        /// </summary>
        /// <param name="containerPath">The physical path to the .apk or .apks file.</param>
        /// <param name="entryPath">The internal path of the file (e.g., "res/xml/network_security_config.xml").</param>
        /// <param name="options">Optional converter settings for indentation and XML declaration.</param>
        /// <returns>The decoded XML content as a string.</returns>
        public static string GetXmlContent(
            string containerPath,
            string entryPath,
            AxmlConverterOptions? options = null
        )
        {
            using var stream = File.OpenRead(containerPath);
            return GetXmlContent(stream, entryPath, options);
        }

        /// <summary>
        /// Reads an entry from an APK or APKS stream.
        /// </summary>
        public static string GetXmlContent(
            Stream containerStream,
            string entryPath,
            AxmlConverterOptions? options = null
        )
        {
            using var zip = new ZipArchive(containerStream, ZipArchiveMode.Read, leaveOpen: true);
            // 1. APKS (Split APK set) Handling
            var firstApk = zip.Entries.FirstOrDefault(e =>
                e.FullName.EndsWith(".apk", StringComparison.OrdinalIgnoreCase)
            );

            if (firstApk != null)
            {
                using var apkStream = firstApk.Open();
                return ExtractFromZipStream(apkStream, entryPath, options);
            }
            // 2. Standard APK Handling
            if (containerStream.CanSeek)
                containerStream.Position = 0;
            return ExtractFromZipStream(containerStream, entryPath, options);
        }

        private static string ExtractFromZipStream(
            Stream zipStream,
            string entryPath,
            AxmlConverterOptions? options
        )
        {
            // ZipArchive requires a seekable stream.
            // We use MemoryStream to ensure we can parse the APK structure.
            using var msZip = new MemoryStream();
            zipStream.CopyTo(msZip);
            msZip.Position = 0;
            using var zip = new ZipArchive(msZip, ZipArchiveMode.Read);

            var entry = zip.Entries.FirstOrDefault(e =>
                e.FullName.Equals(entryPath, StringComparison.OrdinalIgnoreCase)
            );
            if (entry == null)
                throw new FileNotFoundException(
                    $"The entry '{entryPath}' was not found in the package."
                );
            using var entryStream = entry.Open();

            // We need to peek at the first 2 bytes to check if it is Binary AXML.
            // We buffer the entry to a MemoryStream to allow multiple reads (sniffing + conversion).
            using var msEntry = new MemoryStream();
            entryStream.CopyTo(msEntry);
            msEntry.Position = 0;
            if (IsBinaryAxml(msEntry))
            {
                msEntry.Position = 0; // Reset for converter
                return AxmlConverter.ConvertToXmlString(msEntry, options);
            }
            // Fallback: Return as plain text (UTF-8)
            msEntry.Position = 0;
            using var reader = new StreamReader(msEntry, Encoding.UTF8);
            return reader.ReadToEnd();
        }

        /// <summary>
        /// Sniffs the stream to check for the ResXMLChunk header type (0x0003).
        /// </summary>
        private static bool IsBinaryAxml(Stream stream)
        {
            if (stream.Length < 2)
                return false;
            Span<byte> buffer = stackalloc byte[2];
            int read = stream.Read(buffer);
            if (read < 2)
                return false;
            ushort type = BinaryPrimitives.ReadUInt16LittleEndian(buffer);
            return type == RES_XML_TYPE;
        }
    }
}
