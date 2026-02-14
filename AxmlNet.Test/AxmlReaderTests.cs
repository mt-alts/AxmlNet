using System.Diagnostics;
using Xunit.Abstractions;

namespace AxmlNet.Test
{
    public class AxmlReaderTests
    {
        private readonly ITestOutputHelper _output;

        public AxmlReaderTests(ITestOutputHelper output)
        {
            _output = output;
        }

        [Fact]
        public void Read()
        {
            var manifest = ReadManifest(@"apk\test.apk");
            _output.WriteLine($"{manifest}");

            var axml = ReadAxml(@"apk\test.apk", @"res/layout/activity_main.xml");
            _output.WriteLine($"{axml}");
        }

        public string ReadAxml(string apkPath, string axml)
        {
            var xml = AxmlNet.ApkBinaryXmlExtractor.GetXmlContent(@"apk\test.apk", axml);
            return xml;
        }

        public string ReadManifest(string apkPath)
        {
            var manifest = AxmlNet.ApkManifestExtractor.ExtractBinaryManifestFromApk(
                @"apk\test.apk"
            );
            var xml = ApkManifestExtractor.ConvertManifestToXml(@"apk\test.apk");
            return xml;
        }
    }
}
