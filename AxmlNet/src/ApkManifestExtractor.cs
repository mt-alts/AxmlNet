using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace AxmlNet
{
    /// <summary>
    /// Specialized extractor for AndroidManifest.xml files within APK or APKS (Split APK) containers.
    /// </summary>
    public static class ApkManifestExtractor
    {
        private const string ManifestPath = "AndroidManifest.xml";

        /// <summary>
        /// Extracts the raw AndroidManifest.xml bytes from a standard APK file path.
        /// </summary>
        public static byte[] ExtractBinaryManifestFromApk(string apkPath)
        {
            if (apkPath == null)
                throw new ArgumentNullException(nameof(apkPath));
            using var fs = File.OpenRead(apkPath);
            return ExtractBinaryManifestFromApk(fs);
        }

        /// <summary>
        /// Extracts the raw AndroidManifest.xml bytes from an active APK stream (ZIP).
        /// </summary>
        public static byte[] ExtractBinaryManifestFromApk(Stream apkStream)
        {
            if (apkStream == null)
                throw new ArgumentNullException(nameof(apkStream));

            using var zip = new ZipArchive(apkStream, ZipArchiveMode.Read, leaveOpen: true);
            var entry = zip.GetEntry(ManifestPath) ?? FindEntryCaseInsensitive(zip, ManifestPath);

            if (entry == null)
                throw new InvalidDataException("AndroidManifest.xml not found in APK.");

            using var es = entry.Open();
            using var ms = new MemoryStream((int)Math.Max(0, entry.Length));
            es.CopyTo(ms);
            return ms.ToArray();
        }

        /// <summary>
        /// Processes the input path and returns a list of <see cref="ExtractedBinaryXml"/>.
        /// Handles .apk, .apks, and raw binary manifest files.
        /// </summary>
        public static IReadOnlyList<ExtractedBinaryXml> ExtractBinaryManifests(string path)
        {
            if (path == null)
                throw new ArgumentNullException(nameof(path));
            if (!File.Exists(path))
                throw new FileNotFoundException("Input file not found.", path);

            var ext = Path.GetExtension(path).ToLowerInvariant();

            if (ext == ".apk")
            {
                var bytes = ExtractBinaryManifestFromApk(path);
                return new[]
                {
                    new ExtractedBinaryXml(Path.GetFileName(path), ManifestPath, bytes),
                };
            }

            if (ext == ".apks")
            {
                return ExtractFromApks(path);
            }

            // Treat as a raw binary manifest file already extracted to disk
            return new[]
            {
                new ExtractedBinaryXml(
                    Path.GetFileName(path),
                    ManifestPath,
                    File.ReadAllBytes(path)
                ),
            };
        }

        /// <summary>
        /// Extracts and converts the first manifest found in the container to a readable XML string.
        /// </summary>
        public static string ConvertManifestToXml(
            string path,
            AxmlConverterOptions? options = null,
            Encoding? encoding = null
        )
        {
            var list = ExtractBinaryManifests(path);
            if (list.Count == 0)
                throw new InvalidDataException("No manifest found.");
            return list[0].ConvertToXml(options, encoding);
        }

        /// <summary>
        /// Internal helper to traverse .apks containers and find manifests in each split APK.
        /// </summary>
        private static IReadOnlyList<ExtractedBinaryXml> ExtractFromApks(string apksPath)
        {
            using var fs = File.OpenRead(apksPath);
            using var apksZip = new ZipArchive(fs, ZipArchiveMode.Read);
            var results = new List<ExtractedBinaryXml>();

            foreach (var entry in apksZip.Entries)
            {
                if (!entry.FullName.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
                    continue;

                using var innerApkStream = entry.Open();
                using var innerMs = new MemoryStream((int)Math.Max(0, entry.Length));
                innerApkStream.CopyTo(innerMs);
                innerMs.Position = 0;

                try
                {
                    byte[] manifestBytes = ExtractBinaryManifestFromApk(innerMs);
                    results.Add(
                        new ExtractedBinaryXml(entry.FullName, ManifestPath, manifestBytes)
                    );
                }
                catch (InvalidDataException)
                {
                    continue;
                }
            }

            if (results.Count == 0)
                throw new InvalidDataException("No inner APK manifests found in .apks container.");

            return results;
        }

        private static ZipArchiveEntry? FindEntryCaseInsensitive(ZipArchive zip, string name)
        {
            return zip.Entries.FirstOrDefault(e =>
                string.Equals(e.FullName, name, StringComparison.OrdinalIgnoreCase)
            );
        }
    }
}
